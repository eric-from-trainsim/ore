// ORE - Other Route Editor
// File: Orts/Viewer3D/ProceduralTerrain.cs
// Copied from Open Rails unstable source (commit 8ba3dde, 2026-12-14), Source/RunActivity. GPL-3.0-or-later.
//
// Change history:
//   2026-12-15 18:30 UTC  Copied unmodified from the Open Rails unstable source.
//   2026-12-15 23:17 UTC  Renamed: ORE = Other Route Editor.
//   2026-12-22 20:47 UTC  EditorPaint: painted texels and new layers go into a tile on screen (live painting).
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-27 14:02 UTC  ORE: the live copy of a material map is never read while it is being written.

// Licensed under the GNU General Public License, version 3 or later.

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

namespace Orts.Viewer3D
{
    [CallOnThread("Loader")]
    sealed class ProceduralTerrainTile
    {
        // Keep these limits explicit until representative routes have been benchmarked.
        internal const int MaximumDetailedMaterialsPerPatch = 5;
        internal const int MaximumDetailedSourceTexturesPerTile = 32;
        // Direct rendering exposes the categorical scatter grid without the
        // filtering of a generated 512-pixel patch texture. Use a finer
        // grid so transition cells remain unobtrusive at close range.
        const int NoiseSide = 2048;

        internal sealed class Layer
        {
            public readonly byte Id;
            public readonly Texture2D Texture;
            public readonly Texture2D DetailTexture;
            public readonly float DetailScale;

            public Layer(byte id, Texture2D texture, Texture2D detailTexture,
                float detailScale)
            {
                Id = id;
                Texture = texture;
                DetailTexture = detailTexture;
                DetailScale = detailScale;
            }
        }

        internal sealed class Patch
        {
            public readonly Layer[] Layers;
            public readonly bool UseBakedBase;

            public Patch(Layer[] layers, bool useBakedBase)
            {
                Layers = layers;
                UseBakedBase = useBakedBase;
            }
        }

        public readonly Texture2D MaterialMapTexture;
        public readonly Texture2D NoiseTexture;
        public readonly Patch[] Patches;
        public readonly int PatchCount;
        // ORE editor: kept so paint can go into the live tile without rebuilding it.
        readonly Dictionary<byte, Layer> Sources;
        readonly TerrainMaterialFile Library;

        ProceduralTerrainTile(Texture2D materialMapTexture, Texture2D noiseTexture,
            Patch[] patches, int patchCount, Dictionary<byte, Layer> sources, TerrainMaterialFile library)
        {
            Sources = sources;
            Library = library;
            MaterialMapTexture = materialMapTexture;
            NoiseTexture = noiseTexture;
            Patches = patches;
            PatchCount = patchCount;
        }

        public static ProceduralTerrainTile TryCreate(Viewer viewer, Tile tile,
            TerrainMaterialFile library)
        {
            terrain_materials extension = tile.TerrainMaterials;
            if (library == null || extension == null || !extension.IsValid ||
                !TerrainMaterialFile.IsSafeRelativePath(extension.MaterialBuffer))
                return null;

            try
            {
                string directory = Path.GetDirectoryName(tile.TerrainFilePath);
                string mapPath = Path.GetFullPath(Path.Combine(directory,
                    extension.MaterialBuffer.Replace('/', Path.DirectorySeparatorChar)));
                string directoryPrefix = Path.GetFullPath(directory) + Path.DirectorySeparatorChar;
                if (!mapPath.StartsWith(directoryPrefix, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Procedural terrain map is outside the tile directory");

                TerrainMaterialMapFile nativeMap;
                lock (TileManager.EditorTileFiles) nativeMap = new TerrainMaterialMapFile(mapPath);

                int maximumMapSide = MaximumRuntimeMapSide(viewer);
                var map = nativeMap.WithMaximumSide(maximumMapSide);

                TerrainMaterialMapFile.PatchCoverage[] coverage = map.AnalyzePatches(tile.PatchCount);

                var globalCounts = new long[256];
                foreach (TerrainMaterialMapFile.PatchCoverage patch in coverage)
                    foreach (KeyValuePair<byte, int> material in patch.Materials)
                        globalCounts[material.Key] += material.Value;

                var sources = new Dictionary<byte, Layer>();
                foreach (int id in Enumerable.Range(0, globalCounts.Length)
                    .Where(id => globalCounts[id] > 0)
                    .OrderByDescending(id => globalCounts[id]).ThenBy(id => id))
                {
                    uint uid;
                    TerrainMaterialDefinition definition;
                    if (!extension.MaterialUids.TryGetValue((byte)id, out uid) ||
                        !library.Materials.TryGetValue(uid, out definition))
                        continue;

                    Layer layer = CreateLayer(viewer, (byte)id, definition);
                    if (layer == null)
                        continue;
                    sources.Add((byte)id, layer);
                    if (sources.Count == MaximumDetailedSourceTexturesPerTile)
                        break;
                }
                if (sources.Count == 0)
                    return null;

                var patches = new Patch[coverage.Length];
                bool anyDetailedPatch = false;
                for (int i = 0; i < coverage.Length; ++i)
                {
                    Layer[] layers = coverage[i].Materials
                        .Where(item => sources.ContainsKey(item.Key))
                        .Take(MaximumDetailedMaterialsPerPatch)
                        .Select(item => sources[item.Key]).ToArray();
                    bool useBakedBase = layers.Length != coverage[i].Materials.Count;
                    patches[i] = new Patch(layers, useBakedBase);
                    anyDetailedPatch |= layers.Length > 0;
                }
                if (!anyDetailedPatch)
                    return null;

                var info = new FileInfo(mapPath);
                string mapKey = String.Format("generated:terrain-map:{0}:{1}:{2}:{3}",
                    info.FullName, info.Length, info.LastWriteTimeUtc.Ticks, map.Side);
                Texture2D mapTexture = viewer.TextureManager.GetGenerated(mapKey, device =>
                {
                    var texture = new Texture2D(device, map.Side,
                        map.Side, false, SurfaceFormat.Alpha8);
                    texture.SetData(map.MaterialIds);
                    return texture;
                });
                Texture2D noiseTexture = viewer.TextureManager.GetGenerated(
                    "generated:terrain-material-noise:v3", CreateNoiseTexture);

                return new ProceduralTerrainTile(mapTexture, noiseTexture, patches, tile.PatchCount, sources, library);
            }
            catch (Exception error)
            {
                Trace.TraceWarning("Ignoring procedural terrain for {0}: {1}",
                    tile.TerrainFilePath, error.Message);
                return null;
            }
        }

        static Layer CreateLayer(Viewer viewer, byte id, TerrainMaterialDefinition definition)
        {
            string texturePath = Helpers.GetProceduralTerrainTextureFile(
                viewer.Simulator, definition.Texture);
            Texture2D texture = viewer.TextureManager.Get(texturePath,
                SharedMaterialManager.MissingTexture, true);
            if (texture == SharedMaterialManager.MissingTexture)
                return null;

            string detailTexturePath = Helpers.GetProceduralTerrainTextureFile(
                viewer.Simulator, definition.DetailTexture);
            Texture2D detailTexture = viewer.TextureManager.Get(detailTexturePath,
                SharedMaterialManager.MissingTexture, true);
            if (detailTexture == SharedMaterialManager.MissingTexture)
                detailTexture = null;
            return new Layer(id, texture, detailTexture, definition.DetailScale);
        }

        /// <summary>ORE editor, loader thread: painted texels go into the map texture on the graphics card, and patches that
        /// get a material they did not have get its layer. region is in texels of a map of side mapSide. Returns the patches
        /// whose layers changed (x, z), or null when this tile can't take the paint and has to be made again.</summary>
        internal List<(int X, int Z)> EditorPaint(Viewer viewer, TerrainPaintRegion region, byte[] texels, Rectangle target)
        {
            Layer layer = null;
            if (region.Id != 0 && !Sources.TryGetValue(region.Id, out layer))
            {
                TerrainMaterialDefinition definition;
                if (Sources.Count >= MaximumDetailedSourceTexturesPerTile || !Library.Materials.TryGetValue(region.Uid, out definition))
                    return null;
                layer = CreateLayer(viewer, region.Id, definition);
                if (layer == null)
                    return null;
                Sources.Add(region.Id, layer);
            }
            MaterialMapTexture.SetData(0, target, texels, 0, texels.Length);
            var changed = new List<(int X, int Z)>();
            foreach (var (x, z) in TerrainPaintRegion.PatchesOf(target, MaterialMapTexture.Width, PatchCount))
            {
                var now = Patches[z * PatchCount + x];
                var next = layer == null ? (now.UseBakedBase ? now : new Patch(now.Layers, true))
                    : now.Layers.Any(l => l.Id == region.Id) ? now
                    : now.Layers.Length < MaximumDetailedMaterialsPerPatch ? new Patch(now.Layers.Concat(new[] { layer }).ToArray(), now.UseBakedBase)
                    : now.UseBakedBase ? now : new Patch(now.Layers, true);
                if (ReferenceEquals(next, now)) continue;
                Patches[z * PatchCount + x] = next;
                changed.Add((x, z));
            }
            return changed;
        }

        internal Patch GetPatch(int x, int z)
        {
            return Patches[z * PatchCount + x];
        }

        static int MaximumRuntimeMapSide(Viewer viewer)
        {
            if (viewer.RenderProcess.GraphicsDevice.GraphicsProfile == GraphicsProfile.Reach)
                return TerrainMaterialMapFile.MinimumSide;
            if (viewer.Settings.IsDirectXFeatureLevelIncluded(
                ORTS.Settings.UserSettings.DirectXFeature.Level10_0))
                return TerrainMaterialMapFile.MaximumSide;
            if (viewer.Settings.IsDirectXFeatureLevelIncluded(
                ORTS.Settings.UserSettings.DirectXFeature.Level9_3))
                return TerrainMaterialMapFile.DefaultSide;
            return TerrainMaterialMapFile.MinimumSide;
        }

        static Texture2D CreateNoiseTexture(GraphicsDevice device)
        {
            var noise = new byte[NoiseSide * NoiseSide];
            for (int row = 0; row < NoiseSide; ++row)
            {
                for (int column = 0; column < NoiseSide; ++column)
                {
                    uint seed = unchecked((uint)column * 0x9e3779b9u ^
                        (uint)row * 0x85ebca6bu ^ 0x73518u);
                    noise[row * NoiseSide + column] = (byte)(ScatterHash(seed) >> 24);
                }
            }
            var texture = new Texture2D(device, NoiseSide, NoiseSide, false, SurfaceFormat.Alpha8);
            texture.SetData(noise);
            return texture;
        }

        static uint ScatterHash(uint value)
        {
            unchecked
            {
                value ^= value >> 16;
                value *= 0x7feb352du;
                value ^= value >> 15;
                value *= 0x846ca68bu;
                return value ^ (value >> 16);
            }
        }
    }

    /// <summary>ORE editor: a rectangle of a tile's material map painted with one material (0 = imagery back).</summary>
    public struct TerrainPaintRegion
    {
        public int TileX, TileZ, Side;
        /// <summary>Texels of a map of Side x Side.</summary>
        public Rectangle Texels;
        public byte Id;
        public uint Uid;

        /// <summary>The rectangle on a map of another (smaller) side, grown to whole texels.</summary>
        public Rectangle On(int side)
        {
            if (side >= Side) return Texels;
            var f = Side / side;
            int x0 = Texels.X / f, z0 = Texels.Y / f, x1 = (Texels.Right - 1) / f, z1 = (Texels.Bottom - 1) / f;
            return new Rectangle(x0, z0, x1 - x0 + 1, z1 - z0 + 1);
        }

        /// <summary>The patches a rectangle touches, with the one texel round it that the shader also reads.</summary>
        public static IEnumerable<(int X, int Z)> PatchesOf(Rectangle r, int side, int patchCount)
        {
            var size = side / patchCount;
            for (var z = Math.Max(0, r.Y - 1) / size; z <= Math.Min(side - 1, r.Bottom) / size; z++)
                for (var x = Math.Max(0, r.X - 1) / size; x <= Math.Min(side - 1, r.Right) / size; x++)
                    yield return (x, z);
        }

        /// <summary>The texels of a target rectangle from the full map, picked as Open Rails reduces a map (ReduceNearest).</summary>
        public static byte[] Read(byte[] ids, int side, Rectangle target, int targetSide)
        {
            var f = side / targetSide;
            var result = new byte[target.Width * target.Height];
            for (var z = 0; z < target.Height; z++)
            {
                var from = ((target.Y + z) * f + f / 2) * side + target.X * f + f / 2;
                if (f == 1) { Buffer.BlockCopy(ids, from, result, z * target.Width, target.Width); continue; }
                for (var x = 0; x < target.Width; x++) result[z * target.Width + x] = ids[from + x * f];
            }
            return result;
        }
    }
}
