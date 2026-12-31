// ORE - Other Route Editor
// File: Orts/Viewer3D/Terrain.cs
// Copied from Open Rails unstable source (commit 8ba3dde, 2026-12-14), Source/RunActivity. GPL-3.0-or-later.
//
// Change history:
//   2026-12-15 18:30 UTC  Copied unmodified from the Open Rails unstable source.
//   2026-12-15 23:17 UTC  Renamed: ORE = Other Route Editor.
//   2026-12-17 22:47 UTC  ORE editor: TerrainDrawer.PrepareFrame draws nothing while View > Hide terrain is on (TerrainGrid).
//   2026-12-21 16:44 UTC  ORE P5 terrain: EditorRefresh queue. Load (loader thread) reloads edited tiles and rebuilds them and
//                         the tiles whose patches read their edge samples (west, north, north-west), plus the material
//                         library after it changed, so the 3D view follows the terrain tools.
//   2026-12-22 20:47 UTC  Live painting (EditorPaint queue); edited tiles stay on screen until their new version is ready, so no flash.
//   2026-12-22 21:19 UTC  EditorTextures: terrain textures written again by a save are read again.
//   2026-12-27 14:02 UTC  User: memory grows after many terrain updates and updates seem to stop after 20 to 25 minutes. Every update built 1024 patches anew and the old ones stayed in graphics memory for ever: they are freed now (EditorFree).
//   2026-12-27 14:02 UTC  Patches that look the same are taken over from the older version of the tile, so an update builds a few patches only. An edit that can't be shown is tried again instead of ending the 3D view (EditorProblem).
//   2026-12-29 16:49 UTC  EditorWaits, for objects that stand on changed ground.
//   2026-12-30 04:49 UTC  EditorReload gets the camera's tile.
//   2026-12-31 21:14 UTC  User: the ground is redrawn late. Changed heights go into the patches on screen in the next frame (EditorHeights, updater
//                         thread), those nearest to the brush or selection first; the files and the loader follow later.

// COPYRIGHT 2009, 2010, 2011, 2012, 2013, 2014 by the Open Rails project.
// 
// This file is part of Open Rails.
// 
// Open Rails is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
// 
// Open Rails is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
// 
// You should have received a copy of the GNU General Public License
// along with Open Rails.  If not, see <http://www.gnu.org/licenses/>.

// This file is the responsibility of the 3D & Environment Team. 

//#define SUPERSMOOTHNORMALS

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Orts.Formats.Msts;
using Orts.Viewer3D.Common;
using ORTS.Common;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.IO;

namespace Orts.Viewer3D
{
    [DebuggerDisplay("Count = {TerrainTiles.Count}")]
    [CallOnThread("Loader")]
    public class TerrainViewer
    {
        readonly Viewer Viewer;

        // THREAD SAFETY:
        //   All accesses must be done in local variables. No modifications to the objects are allowed except by
        //   assignment of a new instance (possibly cloned and then modified).
        List<TerrainTile> TerrainTiles = new List<TerrainTile>();
        int TileX;
        int TileZ;
        int VisibleTileX;
        int VisibleTileZ;
        TerrainMaterialFile TerrainMaterialLibrary;
        bool TerrainMaterialLibraryLoaded;
        List<TerrainTile> RetiredProceduralTerrainTiles;

        [CallOnThread("Render")]
        public TerrainViewer(Viewer viewer)
        {
            Viewer = viewer;
        }

        /// <summary>ORE editor: tiles edited since the last load (any thread adds; the loader drains).</summary>
        public static readonly System.Collections.Concurrent.ConcurrentQueue<(int X, int Z)> EditorRefresh = new System.Collections.Concurrent.ConcurrentQueue<(int X, int Z)>();
        /// <summary>ORE editor: set when route\terrainmaterials.dat changed (read again on the next load).</summary>
        public static volatile bool EditorMaterialsChanged;
        /// <summary>ORE editor: live copy of terrainmaterials.dat while materials added in the editor are unsaved, else null.</summary>
        public static Func<string> EditorMaterialsFile;

        /// <summary>ORE editor: terrain textures written again by a save (names in TERRTEX); add before EditorRefresh.</summary>
        public static readonly System.Collections.Concurrent.ConcurrentQueue<string> EditorTextures = new System.Collections.Concurrent.ConcurrentQueue<string>();

        List<TerrainTile> EditorDropped;
        /// <summary>The edited tiles being shown; asked for again when that fails.</summary>
        HashSet<(int X, int Z)> EditorEdited;
        /// <summary>Patches of a dropped tile that look the same as before go into its new version.</summary>
        bool EditorKeepPatches;
        int EditorFailures;
        long EditorNotBefore;
        /// <summary>ORE editor: tiles that are drawn no more, and the frame at which that was so.</summary>
        readonly List<(TerrainTile Tile, long Frame)> EditorOld = new List<(TerrainTile, long)>();
        /// <summary>ORE editor: textures replaced by a newer file.</summary>
        readonly List<(Texture2D Texture, long Frame)> EditorOldTextures = new List<(Texture2D, long)>();
        /// <summary>ORE editor: the 3D view could not show an edit (called once until it works again).</summary>
        public static Action<string> EditorProblem;

        /// <summary>ORE editor: true when a change of the ground of one of these tiles, or beside it, is still to be loaded.</summary>
        public bool EditorWaits(IEnumerable<(int X, int Z)> tiles) =>
            EditorRefresh.Any(e => tiles.Any(t => Math.Abs(e.X - t.X) <= 1 && Math.Abs(e.Z - t.Z) <= 1));

        /// <summary>ORE editor: tiles whose heights changed in memory (any thread adds; the updater drains every frame).</summary>
        public static readonly System.Collections.Concurrent.ConcurrentQueue<(int X, int Z)> EditorHeights = new System.Collections.Concurrent.ConcurrentQueue<(int X, int Z)>();
        /// <summary>ORE editor: passes the edited heights (samples, samples per side, floor, scale) of a tile on. False = busy, ask again; a tile
        /// that is not there is not passed on.</summary>
        public static Func<int, int, Action<ushort[], int, float, float>, bool> EditorRawHeights;
        /// <summary>ORE editor, updater thread: where the user works (world metres), drawn first; null = the camera.</summary>
        public static (double X, double Z)? EditorFocus;
        /// <summary>Time per frame for changed patches, ms. One patch is done in any case.</summary>
        const double EditorBudget = 8;

        List<TerrainTile> EditorSeen;
        readonly HashSet<(int X, int Z)> EditorLive = new HashSet<(int X, int Z)>();
        readonly HashSet<(int X, int Z)> EditorCheck = new HashSet<(int X, int Z)>();
        readonly HashSet<(int X, int Z, int PX, int PZ)> EditorChanged = new HashSet<(int X, int Z, int PX, int PZ)>();
        /// <summary>When patches changed: a version of their tile that was being built then may not have it.</summary>
        readonly Dictionary<(int X, int Z, int PX, int PZ), long> EditorWhen = new Dictionary<(int X, int Z, int PX, int PZ), long>();
        /// <summary>When the loader began the tiles that TerrainTiles has now.</summary>
        long EditorBegan;
        /// <summary>ORE editor: patches changed on screen so far, and those still waiting.</summary>
        internal long EditorPatchesFollowed;
        internal int EditorPatchesWaiting => EditorChanged.Count;

        /// <summary>ORE editor: puts changed heights straight into the patches on screen.</summary>
        [CallOnThread("Updater")]
        internal void EditorFollow()
        {
            while (EditorHeights.TryDequeue(out var t)) { EditorCheck.Add(t); EditorLive.Add(t); }
            var tiles = TerrainTiles;
            if (tiles != EditorSeen)
            {
                // New versions of tiles, perhaps from files that are older than the last change.
                EditorSeen = tiles;
                EditorCheck.UnionWith(EditorLive);
                var began = System.Threading.Interlocked.Read(ref EditorBegan);
                foreach (var entry in EditorWhen.ToList())
                    if (entry.Value >= began) EditorChanged.Add(entry.Key); else EditorWhen.Remove(entry.Key);
            }
            if (EditorCheck.Count == 0 && EditorChanged.Count == 0) return;
            var shown = new Dictionary<(int X, int Z), TerrainTile>();
            foreach (var tile in tiles) if (tile.Size == 1) shown[(tile.TileX, tile.TileZ)] = tile;
            var now = Stopwatch.GetTimestamp();
            foreach (var (x, z) in EditorCheck.ToList())
            {
                shown.TryGetValue((x, z), out var tile);
                var newest = Viewer.Tiles.GetTile(x, z);
                if (newest != null && newest.Size != 1) newest = null;
                var done = EditorRawHeights == null || EditorRawHeights(x, z, (raw, count, floor, scale) =>
                {
                    // The loader may have read the tile again already, while the older one is still on screen.
                    foreach (var source in new[] { tile?.EditorSource, newest }.Where(s => s != null).Distinct())
                    {
                        var n = count / source.PatchCount;
                        var last = source.PatchCount - 1;
                        source.EditorHeights(raw, count, floor, scale, (row, px, first, end) =>
                        {
                            // A patch also reads one sample past its last row and column, and one more all round for the light.
                            for (var pz = (row + n - 2) / n - 1; pz <= (row + 1) / n; pz++)
                                for (var p = first ? px - 1 : px; p <= (end ? px + 1 : px); p++)
                                    EditorMark(x, z, p, pz, last, shown, now);
                        });
                    }
                });
                if (done) EditorCheck.Remove((x, z));
            }
            if (EditorChanged.Count == 0) return;
            var focus = EditorFocus ?? (Viewer.Camera.TileX * 2048.0 + Viewer.Camera.CameraWorldLocation.Location.X, Viewer.Camera.TileZ * 2048.0 + Viewer.Camera.CameraWorldLocation.Location.Z);
            double Away((int X, int Z, int PX, int PZ) p)
            {
                var size = 2048.0 / (shown.TryGetValue((p.X, p.Z), out var t) ? t.PatchCount : 16);
                double dx = p.X * 2048.0 - 1024 + (p.PX + 0.5) * size - focus.X, dz = p.Z * 2048.0 + 1024 - (p.PZ + 0.5) * size - focus.Z;
                return dx * dx + dz * dz;
            }
            var any = false;
            var from = Stopwatch.GetTimestamp();
            foreach (var p in EditorChanged.OrderBy(Away).ToList())
            {
                if (any && (Stopwatch.GetTimestamp() - from) * 1000.0 / Stopwatch.Frequency > EditorBudget) break;
                EditorChanged.Remove(p);
                if (shown.TryGetValue((p.X, p.Z), out var tile) && tile.EditorFollow(Viewer.Tiles, p.PX, p.PZ)) { EditorPatchesFollowed++; any = true; }
            }
        }

        void EditorMark(int x, int z, int px, int pz, int last, Dictionary<(int X, int Z), TerrainTile> shown, long now)
        {
            int nx = px < 0 ? x - 1 : px > last ? x + 1 : x, nz = pz < 0 ? z + 1 : pz > last ? z - 1 : z;
            if ((nx != x || nz != z) && (!shown.TryGetValue((nx, nz), out var next) || next.PatchCount != last + 1)) return;
            var key = (nx, nz, (px + last + 1) % (last + 1), (pz + last + 1) % (last + 1));
            EditorChanged.Add(key);
            EditorWhen[key] = now;
        }

        void EditorApplyRefresh()
        {
            var edited = new HashSet<(int X, int Z)>();
            while (EditorRefresh.TryDequeue(out var t)) edited.Add(t);
            if (edited.Count == 0 && !EditorMaterialsChanged) return;
            EditorKeepPatches = !EditorMaterialsChanged;
            if (EditorMaterialsChanged)
            {
                EditorMaterialsChanged = false;
                TerrainMaterialLibraryLoaded = false;
                TerrainMaterialLibrary = null;
                foreach (var t in TerrainTiles) if (t.ProceduralTerrainEligible) edited.Add((t.TileX, t.TileZ));
            }
            var textures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (EditorTextures.TryDequeue(out var name)) textures.Add(System.IO.Path.GetFileNameWithoutExtension(name));
            if (textures.Count > 0)
            {
                EditorKeepPatches = false;
                foreach (var texture in Viewer.TextureManager.EditorForget(textures)) EditorOldTextures.Add((texture, GraphicsLeftovers.Frame));
                Viewer.MaterialManager.EditorForget(textures);
            }
            EditorEdited = edited;
            Viewer.Tiles.EditorReload(edited, Viewer.Camera.TileX, Viewer.Camera.TileZ);
            var rebuild = new HashSet<(int X, int Z)>();
            foreach (var (x, z) in edited)
            {
                rebuild.Add((x, z)); rebuild.Add((x - 1, z)); rebuild.Add((x, z + 1)); rebuild.Add((x - 1, z + 1));
            }
            EditorDropped = TerrainTiles.Where(t => t.Size == 1 && rebuild.Contains((t.TileX, t.TileZ))).ToList();
            // The old ones stay on screen until the new ones are ready (no gap or flash).
            TileX = int.MinValue;   // the block below makes the dropped tiles again
        }

        /// <summary>ORE editor: paint since the last load (any thread adds; the loader drains).</summary>
        public static readonly System.Collections.Concurrent.ConcurrentQueue<TerrainPaintRegion> EditorPaint = new System.Collections.Concurrent.ConcurrentQueue<TerrainPaintRegion>();
        /// <summary>ORE editor: painted tiles the live path could not serve; they need a full refresh.</summary>
        public static readonly System.Collections.Concurrent.ConcurrentQueue<(int X, int Z)> EditorPaintMissed = new System.Collections.Concurrent.ConcurrentQueue<(int X, int Z)>();
        /// <summary>ORE editor: the newest texels of a region for a map of the given side, or null when the tile has no map.</summary>
        public static Func<TerrainPaintRegion, Rectangle, int, byte[]> EditorMapTexels;

        /// <summary>Loader thread, after the tiles are up to date: paint straight into the map textures on the graphics card.</summary>
        void EditorApplyPaint()
        {
            var tiles = TerrainTiles;
            while (EditorPaint.TryDequeue(out var region))
            {
                var tile = tiles.FirstOrDefault(t => t.Size == 1 && t.TileX == region.TileX && t.TileZ == region.TileZ);
                if (tile == null) continue;
                var done = false;
                try { done = tile.EditorPaint(Viewer, region); }
                catch (Exception error) { Trace.TraceWarning("ORE live paint: {0}", error); }
                if (!done) EditorPaintMissed.Enqueue((region.TileX, region.TileZ));
            }
        }

        public void Load()
        {
            if (!Program.EditorMode) { LoadTiles(); return; }
            EditorFree();
            if (Environment.TickCount64 < EditorNotBefore) return;
            try
            {
                EditorApplyRefresh();
                LoadTiles();
                EditorEdited = null;
                EditorFailures = 0;
            }
            catch (Exception error) when (EditorEdited != null && !Viewer.LoaderProcess.CancellationToken.IsCancellationRequested)
            {
                // An edit that can't be shown right now (a file or the memory of the graphics card) must not end the 3D view, nor be
                // forgotten: the tiles on screen stay, and the edited ones are asked for again.
                EditorFailures++;
                foreach (var tile in EditorEdited) EditorRefresh.Enqueue(tile);
                EditorNotBefore = Environment.TickCount64 + Math.Min(30000, 1000 * EditorFailures);
                GraphicsLeftovers.Sweep(true);
                Trace.TraceWarning("ORE terrain: the 3D view could not show the last edit, trying again: {0}", error);
                if (EditorFailures == 1) EditorProblem?.Invoke(error.Message);
            }
            EditorApplyPaint();
        }

        /// <summary>Loader thread: frees the graphics memory of older versions of edited tiles and of tiles out of view. Neither the
        /// graphics library nor the garbage collector does that by itself, so it grew with every edit.</summary>
        void EditorFree()
        {
            GraphicsLeftovers.Sweep();
            var frame = GraphicsLeftovers.Frame;
            if (!EditorOld.Any(o => frame - o.Frame >= GraphicsLeftovers.SafeFrames) && !EditorOldTextures.Any(o => frame - o.Frame >= GraphicsLeftovers.SafeFrames)) return;
            var due = EditorOld.Where(o => frame - o.Frame >= GraphicsLeftovers.SafeFrames).Select(o => o.Tile).ToList();
            EditorOld.RemoveAll(o => frame - o.Frame >= GraphicsLeftovers.SafeFrames);
            // A newer version can use the same patches and the same material map.
            var used = new HashSet<object>(ReferenceEqualityComparer.Instance);
            foreach (var tile in TerrainTiles.Concat(EditorOld.Select(o => o.Tile))) foreach (var resource in tile.EditorResources()) used.Add(resource);
            foreach (var resource in due.SelectMany(t => t.EditorResources()).Distinct().Where(o => !used.Contains(o)))
            {
                // Pictures and detail textures are shared; the texture manager keeps those.
                if (resource is Texture2D texture)
                {
                    if (!due.Any(t => ReferenceEquals(t.EditorMap, texture))) continue;
                    Viewer.TextureManager.EditorForget(texture);
                }
                GraphicsLeftovers.Free(resource);
            }
            foreach (var old in EditorOldTextures.Where(o => frame - o.Frame >= GraphicsLeftovers.SafeFrames && !used.Contains(o.Texture)).ToList())
            {
                EditorOldTextures.Remove(old);
                if (old.Texture != SharedMaterialManager.MissingTexture) GraphicsLeftovers.Free(old.Texture);
            }
        }

        void LoadTiles()
        {
            var cancellation = Viewer.LoaderProcess.CancellationToken;

            if (TileX != VisibleTileX || TileZ != VisibleTileZ)
            {
                TileX = VisibleTileX;
                TileZ = VisibleTileZ;
                LoadTerrainMaterialLibrary();
                var began = Stopwatch.GetTimestamp();
                var terrainTiles = EditorDropped == null ? TerrainTiles : TerrainTiles.Except(EditorDropped).ToList();
                var newTerrainTiles = new List<TerrainTile>();

                var tiles = new List<Tile>();
                var loTiles = new List<Tile>();
                var needed = (int)Math.Ceiling((float)Viewer.Settings.ViewingDistance / 2048);

                // First we establish the regular tiles we need to cover the current viewable area.
                for (var x = TileX - needed; x <= TileX + needed; x++)
                    for (var z = TileZ - needed; z <= TileZ + needed; z++)
                        if (!cancellation.IsCancellationRequested)
                            tiles.Add(Viewer.Tiles.LoadAndGetTile(x, z, x == TileX && z == TileZ));

                if (Viewer.Settings.DistantMountains)
                {
                    // Second we establish the distant mountain/lo-resolution tiles we need.
                    needed = (int)Math.Ceiling((float)Viewer.Settings.DistantMountainsViewingDistance / 2048);
                    for (var x = 8 * (int)((TileX - needed) / 8); x <= 8 * (int)((TileX + needed + 7) / 8); x += 8)
                        for (var z = 8 * (int)((TileZ - needed) / 8); z <= 8 * (int)((TileZ + needed + 7) / 8); z += 8)
                            if (!cancellation.IsCancellationRequested)
                                loTiles.Add(Viewer.LoTiles.LoadAndGetTile(x, z, false));
                }

                if (cancellation.IsCancellationRequested)
                    return;

                // Now we turn each unique (distinct) loaded tile in to a terrain tile.
                newTerrainTiles = tiles
                    .Where(t => t != null).Distinct()
                    .Select(tile =>
                    {
                        bool proceduralTerrainEligible = UsesProceduralTerrain(tile);
                        return terrainTiles.FirstOrDefault(tt => tt.TileX == tile.TileX &&
                            tt.TileZ == tile.TileZ && tt.Size == tile.Size &&
                            tt.ProceduralTerrainEligible == proceduralTerrainEligible) ??
                            new TerrainTile(Viewer, Viewer.Tiles, tile,
                                proceduralTerrainEligible ? TerrainMaterialLibrary : null,
                                EditorKeepPatches ? EditorDropped?.FirstOrDefault(old => old.TileX == tile.TileX && old.TileZ == tile.TileZ && old.Size == tile.Size) : null);
                    })
                    .Union(loTiles
                        .Where(t => t != null).Distinct()
                        .Select(tile => terrainTiles.FirstOrDefault(tt => tt.TileX == tile.TileX &&
                            tt.TileZ == tile.TileZ && tt.Size == tile.Size &&
                            !tt.ProceduralTerrainEligible) ??
                            new TerrainTile(Viewer, Viewer.LoTiles, tile, null))
                    ).ToList();

                // The render thread can still hold a frame prepared from the old
                // tile list. Keep outgoing procedural textures marked for this
                // sweep so they cannot be disposed underneath that frame. They
                // become eligible for collection at the next terrain transition.
                RetiredProceduralTerrainTiles = terrainTiles
                    .Where(tile => tile.ProceduralTerrainEligible &&
                        !newTerrainTiles.Contains(tile)).ToList();
                if (EditorDropped != null)
                {
                    // ORE: rebuilt tiles keep their old textures alive for a frame still in flight.
                    RetiredProceduralTerrainTiles.AddRange(EditorDropped.Where(tile => tile.ProceduralTerrainEligible));
                    EditorDropped = null;
                }
                var before = TerrainTiles;
                System.Threading.Interlocked.Exchange(ref EditorBegan, began);
                TerrainTiles = newTerrainTiles;
                if (Program.EditorMode)
                    foreach (var tile in before.Except(newTerrainTiles)) EditorOld.Add((tile, GraphicsLeftovers.Frame));
            }
        }

        void LoadTerrainMaterialLibrary()
        {
            if (TerrainMaterialLibraryLoaded)
                return;
            TerrainMaterialLibraryLoaded = true;
            string path = EditorMaterialsFile?.Invoke() ?? Path.Combine(Viewer.Simulator.RoutePath, "terrainmaterials.dat");
            if (!File.Exists(path))
                return;
            try
            {
                TerrainMaterialLibrary = new TerrainMaterialFile(path);
            }
            catch (Exception error)
            {
                Trace.TraceWarning("Ignoring procedural terrain material catalogue {0}: {1}",
                    path, error.Message);
            }
        }

        bool UsesProceduralTerrain(Tile tile)
        {
            // Nine 4096-square Alpha8 maps are already about 144 MiB. Keep the
            // first implementation to the current high-resolution 3 x 3 area.
            return TerrainMaterialLibrary != null && tile.TerrainMaterials != null &&
                tile.TerrainMaterials.IsValid && tile.Size == 1 &&
                Math.Abs(tile.TileX - TileX) <= 1 && Math.Abs(tile.TileZ - TileZ) <= 1;
        }

        [CallOnThread("Updater")]
        public void LoadPrep()
        {
            VisibleTileX = Viewer.Camera.TileX;
            VisibleTileZ = Viewer.Camera.TileZ;
        }

        [CallOnThread("Updater")]
        public void PrepareFrame(RenderFrame frame, ElapsedTime elapsedTime)
        {
            GraphicsLeftovers.NextFrame();
            if (Program.EditorMode) EditorFollow();
            if (Program.EditorMode && TerrainGrid.HideTerrain)
                return;
            var tiles = TerrainTiles;
            foreach (var tile in tiles)
                tile.PrepareFrame(frame, elapsedTime);
        }

        internal void Mark()
        {
            var tiles = TerrainTiles;
            foreach (var tile in tiles)
            {
                tile.Mark();
                if (Viewer.LoaderProcess.CancellationToken.IsCancellationRequested) break;
            }

            var retiredTiles = RetiredProceduralTerrainTiles;
            RetiredProceduralTerrainTiles = null;
            if (retiredTiles == null)
                return;
            foreach (var tile in retiredTiles)
            {
                tile.Mark();
                if (Viewer.LoaderProcess.CancellationToken.IsCancellationRequested) break;
            }
        }

        [CallOnThread("Updater")]
        public string GetStatus()
        {
            return Viewer.Catalog.GetPluralStringFmt("{0:F0} tile", "{0:F0} tiles", TerrainTiles.Count);
        }
    }

    [DebuggerDisplay("TileX = {TileX}, TileZ = {TileZ}, Size = {Size}")]
    [CallOnThread("Loader")]
    public class TerrainTile
    {
        public readonly int TileX, TileZ, Size, PatchCount;
        public readonly bool ProceduralTerrainEligible;

        readonly TerrainPrimitive[,] TerrainPatches;
        readonly WaterPrimitive WaterTile;
        readonly ProceduralTerrainTile EditorProcedural;   // ORE editor: null outside the editor

        /// <summary>ORE editor, loader thread: false when the tile has to be made again to show the paint.</summary>
        internal bool EditorPaint(Viewer viewer, TerrainPaintRegion region)
        {
            if (EditorProcedural == null) return false;
            var side = EditorProcedural.MaterialMapTexture.Width;
            if (side > region.Side) return false;
            var target = region.On(side);
            var texels = TerrainViewer.EditorMapTexels?.Invoke(region, target, side);
            if (texels == null) return false;
            var changed = EditorProcedural.EditorPaint(viewer, region, texels, target);
            if (changed == null) return false;
            foreach (var (x, z) in changed)
                TerrainPatches[x, z]?.EditorSetLayers(EditorProcedural);
            return true;
        }

        /// <summary>ORE editor: what this version of the tile was built from; null outside the editor.</summary>
        internal readonly Tile EditorSource;

        /// <summary>ORE editor, updater thread: the patch on screen takes the present heights. False when it is not drawn.</summary>
        internal bool EditorFollow(TileManager tileManager, int x, int z)
        {
            var patch = x < PatchCount && z < PatchCount ? TerrainPatches[x, z] : null;
            if (patch == null || EditorSource == null) return false;
            patch.EditorFollow(EditorSource, EditorLookOf(tileManager, x, z));
            return true;
        }

        ulong EditorLookOf(TileManager tileManager, int x, int z) => TerrainPrimitive.EditorLookOf(tileManager, EditorSource, x, z);

        /// <summary>ORE editor: the material map this version of the tile was built with, or null.</summary>
        internal Texture2D EditorMap => EditorProcedural?.MaterialMapTexture;

        /// <summary>ORE editor: everything on the graphics card that this tile draws with (some of it shared with others).</summary>
        internal IEnumerable<GraphicsResource> EditorResources()
        {
            foreach (var patch in TerrainPatches)
                if (patch != null) foreach (var resource in patch.EditorResources) yield return resource;
            if (WaterTile != null) foreach (var resource in WaterTile.EditorResources) yield return resource;
            if (EditorMap != null) yield return EditorMap;
        }

        /// <summary>ORE editor: patches taken over from the older version of a tile, and patches built, so far.</summary>
        internal static long EditorPatchesKept, EditorPatchesBuilt;

        public TerrainTile(Viewer viewer, TileManager tileManager, Tile tile,
            TerrainMaterialFile terrainMaterialLibrary, TerrainTile older = null)
        {
            TileX = tile.TileX;
            TileZ = tile.TileZ;
            Size = tile.Size;
            PatchCount = tile.PatchCount;
            ProceduralTerrainEligible = terrainMaterialLibrary != null;

            // Terrain needs the next tiles over from its east (X+) and south (Z-) edges.
            viewer.Tiles.Load(TileX + tile.Size, TileZ, false);
            viewer.Tiles.Load(TileX + tile.Size, TileZ - 1, false);
            viewer.Tiles.Load(TileX, TileZ - 1, false);

            ProceduralTerrainTile proceduralTerrain = terrainMaterialLibrary == null ? null :
                ProceduralTerrainTile.TryCreate(viewer, tile, terrainMaterialLibrary);
            if (Program.EditorMode)
                EditorProcedural = proceduralTerrain;
            if (Program.EditorMode)
                EditorSource = tile;
            TerrainPatches = new TerrainPrimitive[PatchCount, PatchCount];
            for (var x = 0; x < PatchCount; ++x)
                for (var z = 0; z < PatchCount; ++z)
                    if (tile.GetPatch(x, z).DrawingEnabled)
                    {
                        // ORE editor: a patch that looks the same as in the older version is taken over (a brush changes a few of 256).
                        var look = Program.EditorMode ? TerrainPrimitive.EditorLookOf(tileManager, tile, x, z) : 0;
                        var same = proceduralTerrain == null && older != null && older.EditorProcedural == null && older.PatchCount == PatchCount ? older.TerrainPatches[x, z] : null;
                        if (same != null && same.EditorLook == look) { TerrainPatches[x, z] = same; ++EditorPatchesKept; continue; }
                        TerrainPatches[x, z] = new TerrainPrimitive(viewer, tileManager, tile,
                            x, z, proceduralTerrain) { EditorLook = look };
                        ++EditorPatchesBuilt;
                    }

            if (tile.ContainsWater)
                WaterTile = new WaterPrimitive(viewer, tile);
        }

        [CallOnThread("Updater")]
        public void PrepareFrame(RenderFrame frame, ElapsedTime elapsedTime)
        {
            if (WaterTile != null)
                WaterTile.PrepareFrame(frame);

            for (var x = 0; x < PatchCount; ++x)
                for (var z = 0; z < PatchCount; ++z)
                    if (TerrainPatches[x, z] != null)
                        TerrainPatches[x, z].PrepareFrame(frame);
        }

        [CallOnThread("Loader")]
        internal void Mark()
        {
            if (WaterTile != null)
                WaterPrimitive.Mark();

            for (var x = 0; x < PatchCount; ++x)
                for (var z = 0; z < PatchCount; ++z)
                    if (TerrainPatches[x, z] != null)
                        TerrainPatches[x, z].Mark();
        }
    }

    [DebuggerDisplay("TileX = {TileX}, TileZ = {TileZ}, Size = {Size}, PatchX = {PatchX}, PatchZ = {PatchZ}")]
    [CallOnThread("Loader")]
    public class TerrainPrimitive : RenderPrimitive
    {
        readonly Viewer Viewer;
        readonly int TileX, TileZ, Size, PatchX, PatchZ, PatchSize, PatchSampleCount;
        float AverageElevation;

        readonly Vector3 PatchLocation;        // In MSTS world coordinates relative to the center of the tile
        readonly VertexBuffer PatchVertexBuffer;  // Separate vertex buffer for each patch
        readonly IndexBuffer PatchIndexBuffer;    // Separate index buffer for each patch (if there are tunnels)
        readonly int PatchPrimitiveCount;
        Material PatchMaterial;
        readonly VertexBufferBinding[] VertexBufferBindings;
        // ORE editor: to change the material layers of a patch that is on screen.
        readonly string TerrainTextures;
        readonly int TilePatchCount;

        /// <summary>ORE editor: a number made from everything the patch is built from.</summary>
        internal ulong EditorLook;

        internal IEnumerable<GraphicsResource> EditorResources
        {
            get
            {
                yield return PatchVertexBuffer;
                if (PatchIndexBuffer != null) yield return PatchIndexBuffer;
                if (PatchMaterial is TerrainMaterial material) foreach (var texture in material.EditorTextures) yield return texture;
            }
        }

        /// <summary>ORE editor: heights and holes of the patch and one sample round it (also from the next tiles), place, texture and mapping.</summary>
        internal static ulong EditorLookOf(TileManager tileManager, Tile tile, int patchX, int patchZ)
        {
            var hash = 14695981039346656037UL;
            void Add(int value) { unchecked { hash = (hash ^ (uint)value) * 1099511628211UL; hash ^= hash >> 29; } }
            void AddFloat(float value) => Add(BitConverter.SingleToInt32Bits(value));
            var n = tile.SampleCount / tile.PatchCount;
            for (var z = -1; z <= n + 1; z++)
                for (var x = -1; x <= n + 1; x++)
                {
                    AddFloat(tileManager.GetElevation(tile, patchX * n + x, patchZ * n + z));
                    if (x >= 0 && z >= 0 && tileManager.IsVertexHidden(tile, patchX * n + x, patchZ * n + z)) Add(1 + x + z * 1000);
                }
            Add(n); Add(tile.PatchCount); Add(tile.Size); AddFloat(tile.SampleSize); AddFloat(tile.Floor);
            var patch = tile.GetPatch(patchX, patchZ);
            foreach (var value in new[] { patch.CenterX, patch.CenterZ, patch.RadiusM, patch.X, patch.Y, patch.W, patch.B, patch.C, patch.H }) AddFloat(value);
            var shader = tile.Shaders[patch.ShaderIndex];
            foreach (var slot in shader.terrain_texslots) { foreach (var c in slot.Filename) Add(c); Add(-1); }
            foreach (var uv in shader.terrain_uvcalcs) Add(uv.D);
            Add(tile.TerrainMaterials != null && tile.TerrainMaterials.IsValid ? 1 : 0);
            return hash;
        }

        /// <summary>ORE editor, loader thread: the patch draws with its present layers from the next frame on.</summary>
        internal void EditorSetLayers(ProceduralTerrainTile proceduralTerrain)
        {
            var patch = proceduralTerrain.GetPatch(PatchX, PatchZ);
            if (patch.Layers.Length > 0)
                PatchMaterial = CreateProceduralMaterial(proceduralTerrain, patch);
        }

        Material CreateProceduralMaterial(ProceduralTerrainTile proceduralTerrain, ProceduralTerrainTile.Patch patch)
        {
            Texture2D defaultTexture = PatchIndexBuffer == null && Helpers.IsSnow(Viewer.Simulator) ?
                SharedMaterialManager.DefaultSnowTexture : SharedMaterialManager.MissingTexture;
            return new ProceduralTerrainMaterial(Viewer, TerrainTextures, defaultTexture,
                proceduralTerrain.MaterialMapTexture, proceduralTerrain.NoiseTexture,
                patch, PatchSize, PatchX, PatchZ, TilePatchCount);
        }

        // These can be shared since they are the same for all patches
        static readonly Dictionary<int, IndexBuffer> SharedPatchIndexBuffers = new Dictionary<int, IndexBuffer>();

        // These are only used while the contructor runs and are discarded after.
        readonly TileManager TileManager;
        Tile Tile;
        terrain_patchset_patch Patch;

        internal TerrainPrimitive(Viewer viewer, TileManager tileManager, Tile tile, int x, int z,
            ProceduralTerrainTile proceduralTerrain)
        {
            Viewer = viewer;
            TileX = tile.TileX;
            TileZ = tile.TileZ;
            Size = tile.Size;

            PatchX = x;
            PatchZ = z;
            PatchSize = tile.Size * 2048 / tile.PatchCount;
            PatchSampleCount = tile.SampleCount / tile.PatchCount;

            TileManager = tileManager;
            Tile = tile;
            Patch = Tile.GetPatch(x, z);

            var cx = Patch.CenterX - 1024;
            var cz = Patch.CenterZ - 1024 + 2048 * tile.Size;
            PatchLocation = new Vector3(cx, Tile.Floor, cz);
            PatchVertexBuffer = GetVertexBuffer(out AverageElevation);
            PatchIndexBuffer = GetIndexBuffer(out PatchPrimitiveCount);

            var terrainMaterial = tile.Size > 2 ? "TerrainSharedDistantMountain" : PatchIndexBuffer == null ? "TerrainShared" : "Terrain";
            var ts = Tile.Shaders[Patch.ShaderIndex].terrain_texslots;
            var uv = Tile.Shaders[Patch.ShaderIndex].terrain_uvcalcs;
            bool hasProceduralTerrainData = tile.TerrainMaterials != null &&
                tile.TerrainMaterials.IsValid;
            Func<string, string> resolveTerrainTexture = name =>
                Helpers.GetTerrainTextureFile(viewer.Simulator, name);
            if (hasProceduralTerrainData)
                resolveTerrainTexture = name => Helpers.GetProceduralTerrainTextureFile(
                    viewer.Simulator, name);
            string terrainTextures;
            if (ts.Length > 1)
                terrainTextures = resolveTerrainTexture(ts[0].Filename) + "\0" +
                    resolveTerrainTexture(ts[1].Filename) +
                    (uv[1].D != 0 && uv[1].D != 32 ? "\0" + uv[1].D.ToString() : "");
            else
                terrainTextures = resolveTerrainTexture(ts[0].Filename) + "\0" +
                    resolveTerrainTexture("microtex.ace");

            TerrainTextures = terrainTextures;
            TilePatchCount = tile.PatchCount;
            ProceduralTerrainTile.Patch proceduralPatch = proceduralTerrain?.GetPatch(x, z);
            if (proceduralPatch != null && proceduralPatch.Layers.Length > 0)
                PatchMaterial = CreateProceduralMaterial(proceduralTerrain, proceduralPatch);
            else
                PatchMaterial = viewer.MaterialManager.Load(terrainMaterial, terrainTextures);

            if (!SharedPatchIndexBuffers.ContainsKey(PatchSampleCount))
                SetupSharedData(Viewer.GraphicsDevice, PatchSampleCount);

            Tile = null;
            Patch = null;

            VertexBufferBindings = new[] { new VertexBufferBinding(PatchVertexBuffer), new VertexBufferBinding(GetDummyVertexBuffer(viewer.GraphicsDevice)) };
        }

        /// <summary>ORE editor: changed vertices, for the next time the patch is drawn. The render thread uploads them: another thread would wait
        /// for the graphics card at every patch.</summary>
        VertexPositionNormalTexture[] EditorVertices;

        [CallOnThread("Render")]
        internal void EditorUpload()
        {
            var vertices = System.Threading.Interlocked.Exchange(ref EditorVertices, null);
            if (vertices != null) PatchVertexBuffer.SetData(vertices);
        }

        /// <summary>ORE editor: heights and light again, from the present heights of the tile. The rest of the patch stays.</summary>
        [CallOnThread("Updater")]
        internal void EditorFollow(Tile tile, ulong look)
        {
            Tile = tile;
            Patch = tile.GetPatch(PatchX, PatchZ);
            EditorVertices = GetVertices(out AverageElevation);
            EditorLook = look;
            Tile = null;
            Patch = null;
        }

        [CallOnThread("Updater")]
        public void PrepareFrame(RenderFrame frame)
        {
            var dTileX = TileX - Viewer.Camera.TileX;
            var dTileZ = TileZ - Viewer.Camera.TileZ;
            var mstsLocation = new Vector3(PatchLocation.X + dTileX * 2048, PatchLocation.Y, PatchLocation.Z + dTileZ * 2048);
            var xnaPatchMatrix = Matrix.CreateTranslation(mstsLocation.X, mstsLocation.Y, -mstsLocation.Z);
            mstsLocation.Y += AverageElevation; // Try to keep testing point somewhere useful within the patch's altitude.
            // Low-resolution terrain (Size > 2) should always be drawn (PositiveInfinity), while high-resolution terrain should only be drawn within the viewing distance (MaxValue).
            frame.AddAutoPrimitive(mstsLocation, PatchSize * 0.7071F, Size > 2 ? float.PositiveInfinity : float.MaxValue, PatchMaterial, this, RenderPrimitiveGroup.World, ref xnaPatchMatrix, Size <= 2 ? ShapeFlags.ShadowCaster : ShapeFlags.None);
        }

        public override void Draw(GraphicsDevice graphicsDevice)
        {
            if (EditorVertices != null) EditorUpload();
            graphicsDevice.SetVertexBuffers(VertexBufferBindings);
            graphicsDevice.Indices = PatchIndexBuffer ?? SharedPatchIndexBuffers[PatchSampleCount];
            graphicsDevice.DrawIndexedPrimitives(PrimitiveType.TriangleList, baseVertex: 0, startIndex: 0, PatchPrimitiveCount);
        }

        float Elevation(int x, int z)
        {
            return TileManager.GetElevation(Tile, PatchX * PatchSampleCount + x, PatchZ * PatchSampleCount + z);
        }

        bool IsVertexHidden(int x, int z)
        {
            return TileManager.IsVertexHidden(Tile, PatchX * PatchSampleCount + x, PatchZ * PatchSampleCount + z);
        }

        Vector3 TerrainNormal(int x, int z)
        {
#if !SUPERSMOOTHNORMALS
            return SpecificTerrainNormal(x, z);
#else           
            var ourNormal = SpecificTerrainNormal(x, z);
            var centerWeight = 0.4f;

            var n = SpecificTerrainNormal(x, z - 1);
            var e = SpecificTerrainNormal(x + 1, z);
            var s = SpecificTerrainNormal(x, z + 1);
            var w = SpecificTerrainNormal(x - 1, z);
            
            if (x % 2 == z % 2)
            {                
                var ne = SpecificTerrainNormal(x + 1, z - 1);                
                var se = SpecificTerrainNormal(x + 1, z + 1);                
                var sw = SpecificTerrainNormal(x - 1, z + 1);                
                var nw = SpecificTerrainNormal(x - 1, z - 1);

                var restWeight = 1 - centerWeight;
                var neswWeight = restWeight * 0.66f;

                var neswAverage = Vector3.Normalize(n + e + s + w) * neswWeight;
                var othersAverage = Vector3.Normalize(ne + se + sw + nw) * (restWeight - neswWeight);
                return Vector3.Normalize((ourNormal * centerWeight) + neswAverage + othersAverage);
            }
            else
            {
                var restWeight = 1 - centerWeight;
                var neswAverage = Vector3.Normalize(n + e + s + w) * restWeight;
                return Vector3.Normalize((ourNormal * centerWeight) + neswAverage);
            }
#endif
        }

        Vector3 SpecificTerrainNormal(int x, int z)
        {
            // TODO, decode this from the _N.RAW TILE
            // until I figure out this file, I'll compute normals from the terrain

            var d = Size * 8;
            var center = new Vector3(x, Elevation(x, z), z);

            var n = new Vector3(x + 0, Elevation(x + 0, z - 1), z - d); var toN = Vector3.Normalize(n - center);
            var e = new Vector3(x + d, Elevation(x + 1, z - 0), z - 0); var toE = Vector3.Normalize(e - center);
            var s = new Vector3(x - 0, Elevation(x - 0, z + 1), z + d); var toS = Vector3.Normalize(s - center);
            var w = new Vector3(x - d, Elevation(x - 1, z + 0), z + 0); var toW = Vector3.Normalize(w - center);

            if ((z & 1) == (x & 1))  // Triangles alternate
            {
                var ne = new Vector3(x + d, Elevation(x + 1, z - 1), z - d); var toNE = Vector3.Normalize(ne - center);
                var se = new Vector3(x + d, Elevation(x + 1, z + 1), z + d); var toSE = Vector3.Normalize(se - center);
                var sw = new Vector3(x - d, Elevation(x - 1, z + 1), z + d); var toSW = Vector3.Normalize(sw - center);
                var nw = new Vector3(x - d, Elevation(x - 1, z - 1), z - d); var toNW = Vector3.Normalize(nw - center);

                var nneFaceNormal = Vector3.Normalize(Vector3.Cross(toNE, toN));
                var eneFaceNormal = Vector3.Normalize(Vector3.Cross(toE, toNE));
                var eseFaceNormal = Vector3.Normalize(Vector3.Cross(toSE, toE));
                var sseFaceNormal = Vector3.Normalize(Vector3.Cross(toS, toSE));
                var sswFaceNormal = Vector3.Normalize(Vector3.Cross(toSW, toS));
                var wswFaceNormal = Vector3.Normalize(Vector3.Cross(toW, toSW));
                var wnwFaceNormal = Vector3.Normalize(Vector3.Cross(toNW, toW));
                var nnwFaceNormal = Vector3.Normalize(Vector3.Cross(toN, toNW));

                return Vector3.Normalize(nneFaceNormal + eneFaceNormal + eseFaceNormal + sseFaceNormal + sswFaceNormal + wswFaceNormal + wnwFaceNormal + nnwFaceNormal);
            }
            else
            {
                var neFaceNormal = Vector3.Normalize(Vector3.Cross(toE, toN));
                var seFaceNormal = Vector3.Normalize(Vector3.Cross(toS, toE));
                var swFaceNormal = Vector3.Normalize(Vector3.Cross(toW, toS));
                var nwFaceNormal = Vector3.Normalize(Vector3.Cross(toN, toW));

                return Vector3.Normalize(neFaceNormal + seFaceNormal + swFaceNormal + nwFaceNormal);
            }
        }

        IndexBuffer GetIndexBuffer(out int primitiveCount)
        {
            // 16 x 16 squares (or more...) * 2 triangles per square * 3 indices per triangle
            var indexData = new List<short>(PatchSampleCount * PatchSampleCount * 2 * 3);

            // For each 8 meter rectangle
            for (var z = 0; z < PatchSampleCount; ++z)
            {
                for (var x = 0; x < PatchSampleCount; ++x)
                {
                    var nw = (short)(z * (1 + PatchSampleCount) + x);  // Vertex index in the north west corner
                    var ne = (short)(nw + 1);
                    var sw = (short)(nw + (1 + PatchSampleCount));
                    var se = (short)(sw + 1);

                    if ((z & 1) == (x & 1))  // Triangles alternate
                    {
                        if (!IsVertexHidden(x, z) && !IsVertexHidden(x + 1, z + 1) && !IsVertexHidden(x, z + 1))
                        {
                            indexData.Add(nw);
                            indexData.Add(se);
                            indexData.Add(sw);
                        }
                        if (!IsVertexHidden(x, z) && !IsVertexHidden(x + 1, z) && !IsVertexHidden(x + 1, z + 1))
                        {
                            indexData.Add(nw);
                            indexData.Add(ne);
                            indexData.Add(se);
                        }
                    }
                    else
                    {
                        if (!IsVertexHidden(x + 1, z) && !IsVertexHidden(x + 1, z + 1) && !IsVertexHidden(x, z + 1))
                        {
                            indexData.Add(ne);
                            indexData.Add(se);
                            indexData.Add(sw);
                        }
                        if (!IsVertexHidden(x, z) && !IsVertexHidden(x + 1, z) && !IsVertexHidden(x, z + 1))
                        {
                            indexData.Add(nw);
                            indexData.Add(ne);
                            indexData.Add(sw);
                        }
                    }
                }
            }

            primitiveCount = indexData.Count / 3;

            // If this patch has no holes, use the shared IndexBuffer for better performance.
            if (indexData.Count == PatchSampleCount * PatchSampleCount * 6)
                return null;

            var indexBuffer = new IndexBuffer(Viewer.GraphicsDevice, typeof(short), indexData.Count, BufferUsage.WriteOnly);
            indexBuffer.SetData(indexData.ToArray());
            return indexBuffer;
        }

        VertexBuffer GetVertexBuffer(out float averageElevation)
        {
            var vertices = GetVertices(out averageElevation);
            var patchVertexBuffer = new VertexBuffer(Viewer.GraphicsDevice, typeof(VertexPositionNormalTexture), vertices.Length, BufferUsage.WriteOnly);
            patchVertexBuffer.SetData(vertices);
            return patchVertexBuffer;
        }

        VertexPositionNormalTexture[] GetVertices(out float averageElevation)
        {
            var totalElevation = 0f;
            var patchSampleCountPlus = 1 + PatchSampleCount;
            var vertexData = new List<VertexPositionNormalTexture>(patchSampleCountPlus * patchSampleCountPlus);
            var step = Tile.SampleSize;
            for (var z = 0; z < patchSampleCountPlus; ++z)
            {
                for (var x = 0; x < patchSampleCountPlus; ++x)
                {
                    var e = -Patch.RadiusM + x * step;
                    var n = -Patch.RadiusM + z * step;

                    var u = (float)x;
                    var v = (float)z;

                    // Rotate, Flip, and stretch the texture using the matrix coordinates stored in terrain_patchset_patch 
                    // transform uv by the 2x3 matrix made up of X,Y  W,B  C,H
                    var U = u * Patch.W + v * Patch.B + Patch.X;
                    var V = u * Patch.C + v * Patch.H + Patch.Y;

                    // V represents the north/south shift

                    var y = Elevation(x, z) - Tile.Floor;
                    totalElevation += y;
                    vertexData.Add(new VertexPositionNormalTexture(new Vector3(e, y, n), TerrainNormal(x, z), new Vector2(U, V)));
                }
            }

            averageElevation = totalElevation / vertexData.Count;
            return vertexData.ToArray();
        }

        [CallOnThread("Loader")]
        internal void Mark()
        {
            PatchMaterial.Mark();
        }

        static void SetupSharedData(GraphicsDevice graphicsDevice, int patchSampleCount)
        {
            // 16 x 16 squares (or more...) * 2 triangles per square * 3 indices per triangle
            var indexData = new List<short>(patchSampleCount * patchSampleCount * 2 * 3);

            // For each 8 meter rectangle
            for (var z = 0; z < patchSampleCount; ++z)
            {
                for (var x = 0; x < patchSampleCount; ++x)
                {
                    var nw = (short)(z * (1 + patchSampleCount) + x);  // Vertex index in the north west corner
                    var ne = (short)(nw + 1);
                    var sw = (short)(nw + (1 + patchSampleCount));
                    var se = (short)(sw + 1);

                    if ((z & 1) == (x & 1))  // Triangles alternate
                    {
                        indexData.Add(nw);
                        indexData.Add(se);
                        indexData.Add(sw);
                        indexData.Add(nw);
                        indexData.Add(ne);
                        indexData.Add(se);
                    }
                    else
                    {
                        indexData.Add(ne);
                        indexData.Add(se);
                        indexData.Add(sw);
                        indexData.Add(nw);
                        indexData.Add(ne);
                        indexData.Add(sw);
                    }
                }
            }

            SharedPatchIndexBuffers[patchSampleCount] = new IndexBuffer(graphicsDevice, typeof(short), indexData.Count, BufferUsage.WriteOnly);
            SharedPatchIndexBuffers[patchSampleCount].SetData(indexData.ToArray());
        }
    }

    public class TerrainMaterial : Material
    {
        EffectTechnique Technique;
        protected readonly Texture2D PatchTexture;
        protected readonly Texture2D PatchTextureOverlay;
        protected readonly float OverlayScale;
        readonly PixelShaderOptions PixelShaderOptions;
        protected static readonly SamplerState OverlaySamplerState = new SamplerState
        {
            AddressU = TextureAddressMode.Wrap,
            AddressV = TextureAddressMode.Wrap,
            Filter = TextureFilter.Linear,
            MipMapLevelOfDetailBias = 0
        };

        /// <summary>ORE editor: the textures it draws with.</summary>
        internal virtual IEnumerable<Texture2D> EditorTextures
        {
            get
            {
                if (PatchTexture != null) yield return PatchTexture;
                if (PatchTextureOverlay != null) yield return PatchTextureOverlay;
            }
        }

        public TerrainMaterial(Viewer viewer, string terrainTexture, Texture2D defaultTexture)
            : base(viewer, terrainTexture)
        {
            var textures = terrainTexture.Split('\0');

            if (!SharedTextureManager.MstsExtensionFilter.Contains(Path.GetExtension(textures[0]).ToLowerInvariant()))
                PatchTexture = defaultTexture;
            else
                PatchTexture = Viewer.TextureManager.Get(textures[0], defaultTexture);

            PatchTextureOverlay = textures.Length > 1 ? Viewer.TextureManager.Get(textures[1]) : null;
            var converted = textures.Length > 2 && float.TryParse(textures[2], out OverlayScale);
            OverlayScale = OverlayScale != 0 && converted ?  OverlayScale : 32;
            Technique = Viewer.MaterialManager.SceneryShader.Techniques["Terrain"];
            PixelShaderOptions |= PixelShaderOptions.HasNormals;

            SetSortingEffectId(Technique);
            SetSortingBlendStateId(BlendState.NonPremultiplied);
            SetSortingRasterizerStateId(RasterizerState.CullCounterClockwise);
            SetSortingTextureId(PatchTexture);
        }

        public override void SetState(GraphicsDevice graphicsDevice, Material previousMaterial)
        {
            var shader = Viewer.MaterialManager.SceneryShader;
            shader.CurrentTechnique = Technique;
            shader.ImageTexture = PatchTexture;
            shader.OverlayTexture = PatchTextureOverlay;
            shader.OverlayScale = OverlayScale;
            shader.PixelShaderOptions = (uint)PixelShaderOptions;

            graphicsDevice.BlendState = BlendState.NonPremultiplied;
            graphicsDevice.DepthStencilState = DepthStencilState.Default;
            graphicsDevice.RasterizerState = RasterizerState.CullCounterClockwise;
            graphicsDevice.SamplerStates[(int)SceneryShader.Samplers.BaseColor] = SamplerState.LinearWrap;
            graphicsDevice.SamplerStates[(int)SceneryShader.Samplers.Overlay] = OverlaySamplerState;
        }

        public override void Render(GraphicsDevice graphicsDevice, IEnumerable<RenderItem> renderItems, ref Matrix XNAViewMatrix, ref Matrix XNAProjectionMatrix)
        {
            var shader = Viewer.MaterialManager.SceneryShader;
            var passes = shader.CurrentTechnique.Passes;
            for (int i = 0; i < passes.Count; i++)
            {
                foreach (var item in renderItems)
                {
                    shader.SetMatrix(item.XNAMatrix);
                    shader.ZBias = item.RenderPrimitive.ZBias;
                    passes[i].Apply();
                    item.RenderPrimitive.Draw(graphicsDevice);
                }
            }
        }

        public override void ResetState(GraphicsDevice graphicsDevice)
        {
            graphicsDevice.BlendState = BlendState.Opaque;
        }

        public override void Mark()
        {
            MarkTerrainTextures();
            base.Mark();
        }

        protected void MarkTerrainTextures()
        {
            Viewer.TextureManager.Mark(PatchTexture);
            Viewer.TextureManager.Mark(PatchTextureOverlay);
        }
    }

    /// <summary>
    /// Draws a bounded number of source terrain textures through a categorical
    /// material-ID mask. If any possible material is unavailable or omitted, the
    /// saved MSTS terrain texture is drawn first and remains visible in those pixels.
    /// </summary>
    sealed class ProceduralTerrainMaterial : TerrainMaterial
    {
        const float ProceduralTerrainViewingDistance = 1000f;

        readonly EffectTechnique TerrainTechnique;
        readonly EffectTechnique ProceduralTechnique;
        readonly Texture2D MaterialMapTexture;
        readonly Texture2D NoiseTexture;
        readonly ProceduralTerrainTile.Patch Patch;
        readonly float PatchRadius;
        readonly float InversePatchSize;
        readonly float MapScale;
        readonly float MapOffsetX;
        readonly float MapOffsetZ;

        internal override IEnumerable<Texture2D> EditorTextures => base.EditorTextures
            .Concat(Patch.Layers.SelectMany(l => new[] { l.Texture, l.DetailTexture }).Where(t => t != null));

        public ProceduralTerrainMaterial(Viewer viewer, string terrainTexture,
            Texture2D defaultTexture, Texture2D materialMapTexture, Texture2D noiseTexture,
            ProceduralTerrainTile.Patch patch, int patchSize, int patchX, int patchZ,
            int patchCount)
            : base(viewer, terrainTexture, defaultTexture)
        {
            MaterialMapTexture = materialMapTexture;
            NoiseTexture = noiseTexture;
            Patch = patch;
            TerrainTechnique = Viewer.MaterialManager.SceneryShader.Techniques["Terrain"];
            ProceduralTechnique = Viewer.MaterialManager.SceneryShader.Techniques["ProceduralTerrain"];
            PatchRadius = patchSize * 0.7071f;
            InversePatchSize = 1f / patchSize;
            MapScale = 1f / patchCount;
            MapOffsetX = (float)patchX / patchCount;
            MapOffsetZ = (float)patchZ / patchCount;

            SetSortingEffectId(ProceduralTechnique);
        }

        // Rendering is ordered per patch in Render(), so no common state belongs here.
        public override void SetState(GraphicsDevice graphicsDevice, Material previousMaterial)
        {
        }

        public override void Render(GraphicsDevice graphicsDevice,
            IEnumerable<RenderItem> renderItems, ref Matrix xnaViewMatrix,
            ref Matrix xnaProjectionMatrix)
        {
            var shader = Viewer.MaterialManager.SceneryShader;
            graphicsDevice.RasterizerState = RasterizerState.CullCounterClockwise;
            graphicsDevice.SamplerStates[(int)SceneryShader.Samplers.BaseColor] = SamplerState.LinearWrap;
            graphicsDevice.SamplerStates[(int)SceneryShader.Samplers.Overlay] = OverlaySamplerState;
            graphicsDevice.SamplerStates[(int)SceneryShader.Samplers.TerrainMaterialMap] = SamplerState.PointClamp;
            graphicsDevice.SamplerStates[(int)SceneryShader.Samplers.TerrainMaterialNoise] = SamplerState.PointWrap;

            foreach (RenderItem item in renderItems)
            {
                shader.SetMatrix(item.XNAMatrix);
                shader.ZBias = item.RenderPrimitive.ZBias;
                shader.OverlayTexture = PatchTextureOverlay;
                shader.OverlayScale = OverlayScale;
                shader.PixelShaderOptions = (uint)PixelShaderOptions.HasNormals;

                Vector3 xnaLocation = item.XNAMatrix.Translation;
                var mstsLocation = new Vector3(xnaLocation.X, xnaLocation.Y, -xnaLocation.Z);
                bool useProceduralTerrain = Viewer.Camera.InRange(mstsLocation, PatchRadius,
                    ProceduralTerrainViewingDistance);

                // Keep the 3 x 3 procedural maps resident, but outside the close
                // viewing radius draw only the saved patch texture. Testing the
                // patch's bounding circle avoids switching while part of the patch
                // is still within the detailed area.
                if (!useProceduralTerrain || Patch.UseBakedBase)
                {
                    shader.CurrentTechnique = TerrainTechnique;
                    shader.ImageTexture = PatchTexture;
                    graphicsDevice.BlendState = BlendState.NonPremultiplied;
                    graphicsDevice.DepthStencilState = DepthStencilState.Default;
                    DrawPasses(shader, item, graphicsDevice);
                }

                if (!useProceduralTerrain)
                    continue;

                shader.CurrentTechnique = ProceduralTechnique;
                shader.TerrainMaterialMapTexture = MaterialMapTexture;
                shader.TerrainMaterialNoiseTexture = NoiseTexture;
                shader.SetTerrainMaterialData(InversePatchSize, MapScale,
                    MapOffsetX, MapOffsetZ, MaterialMapTexture.Width);
                graphicsDevice.BlendState = BlendState.Opaque;
                // The material masks are disjoint, so every visible procedural
                // pixel must write terrain depth. Leaving later layers read-only
                // lets subsequently drawn terrain show through those pixels.
                // The baked and procedural passes use identical geometry and the
                // default LessEqual comparison accepts their equal depth values.
                graphicsDevice.DepthStencilState = DepthStencilState.Default;
                for (int i = 0; i < Patch.Layers.Length; ++i)
                {
                    ProceduralTerrainTile.Layer layer = Patch.Layers[i];
                    shader.ImageTexture = layer.Texture;
                    shader.OverlayTexture = layer.DetailTexture ?? PatchTextureOverlay;
                    shader.OverlayScale = layer.DetailScale;
                    shader.ReferenceAlpha = layer.Id / 255f;
                    DrawPasses(shader, item, graphicsDevice);
                }
            }
        }

        static void DrawPasses(SceneryShader shader, RenderItem item,
            GraphicsDevice graphicsDevice)
        {
            foreach (EffectPass pass in shader.CurrentTechnique.Passes)
            {
                pass.Apply();
                item.RenderPrimitive.Draw(graphicsDevice);
            }
        }

        public override void ResetState(GraphicsDevice graphicsDevice)
        {
            graphicsDevice.BlendState = BlendState.Opaque;
            graphicsDevice.DepthStencilState = DepthStencilState.Default;
        }

        public override void Mark()
        {
            MarkTerrainTextures();
            Viewer.TextureManager.Mark(MaterialMapTexture);
            Viewer.TextureManager.Mark(NoiseTexture);
            foreach (ProceduralTerrainTile.Layer layer in Patch.Layers)
            {
                Viewer.TextureManager.Mark(layer.Texture);
                if (layer.DetailTexture != null)
                    Viewer.TextureManager.Mark(layer.DetailTexture);
            }
        }
    }

    public class TerrainSharedMaterial : TerrainMaterial
    {
        public TerrainSharedMaterial(Viewer viewer, string terrainTexture)
            : base(viewer, terrainTexture, Helpers.IsSnow(viewer.Simulator) ? SharedMaterialManager.DefaultSnowTexture : SharedMaterialManager.MissingTexture)
        {
        }

        public override void SetState(GraphicsDevice graphicsDevice, Material previousMaterial)
        {
            base.SetState(graphicsDevice, previousMaterial);
        }
    }

    public class TerrainSharedDistantMountain : TerrainMaterial
    {
        public TerrainSharedDistantMountain(Viewer viewer, string terrainTexture)
            : base(viewer, terrainTexture, Helpers.IsSnow(viewer.Simulator) ? SharedMaterialManager.DefaultDMSnowTexture : SharedMaterialManager.MissingTexture)
        {
            SetSortingBlendStateId(BlendState.Opaque);
            SetSortingRasterizerStateId(RasterizerState.CullNone);
        }

        public override void SetState(GraphicsDevice graphicsDevice, Material previousMaterial)
        {
            base.SetState(graphicsDevice, previousMaterial);

            graphicsDevice.BlendState = BlendState.Opaque; // Override the normal terrain blending!
            graphicsDevice.RasterizerState = RasterizerState.CullNone;
        }

        public override void ResetState(GraphicsDevice graphicsDevice)
        {
            base.ResetState(graphicsDevice);

            graphicsDevice.RasterizerState = RasterizerState.CullCounterClockwise;
        }
    }
}
