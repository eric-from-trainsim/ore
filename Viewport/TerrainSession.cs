// ORE - Other Route Editor
// File: Viewport/TerrainSession.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-21 16:44 UTC  Created (P5 terrain, build steps 2-3). The editor's terrain state: terrain mode (View > Terrain),
//                         the chosen tool (Height, Samples, Paint, Materials, Holes, Water), brush / cut and fill / track
//                         lock settings from Settings > Terrain, the route's terrain store and material library, the live
//                         copies of edited tiles (written to %TEMP%\ORE-live\<process>, which Open Rails' TileManager reads
//                         for those tiles until they are saved, and queued for TerrainViewer to rebuild), undo / redo steps
//                         (one per stroke or tool action) and Ctrl+S (edited tiles, TD index, terrainmaterials.dat, with
//                         .bak backups).
//   2026-12-21 17:22 UTC  P7 height import: ImportPreview (the plan drawn as coloured posts until applied or dropped),
//   2026-12-22 02:46 UTC  Open loads the route's imagery offset (ImageryOffset.Load).
//                         TrackCorridorAll(reach) (every TDB line, whatever the track lock setting), HeightsFolders() (the
//                         heights folder setting or %AppData%\Open Rails\ORE\Heights, plus geoPath) and the import settings.
//   2026-12-22 17:48 UTC  PaintBrush: material brush type (Solid / Airbrush), start value from Settings > Terrain (terrainPaintBrush).
//   2026-12-22 20:47 UTC  Hands the painted texels to the 3D view (EditorMapTexels).
//   2026-12-22 21:19 UTC  Save merges material paint into the terrain textures (Store.Merge); the 3D view then shows the saved tiles.
//                         Edited tiles keep the merged textures of patches whose paint has not changed.
//   2026-12-23 11:59 UTC  Open takes the route's grid origin.
//   2026-12-23 17:05 UTC  User: the Paint tool is called Patch.
//   2026-12-23 22:36 UTC  User: ORE writes to UserData beside ORE.exe, not to AppData\Roaming (ProgramFolders).
//   2026-12-23 22:56 UTC  Settings changed while a route is open: only the changed starting values are taken over.
//   2026-12-27 04:36 UTC  A tile taken out of the route is not drawn; the files that leave the route (TileFileList) count as unsaved and go
//                         with the save, after the tiles were written.
//   2026-12-27 14:03 UTC  User: memory and stopped updates. Undo data goes to files (UndoStore) in the temporary folder, folders left by a run that did not end properly are removed, a live copy that can't be written is tried again (RetryFailed), and the save looks up the pictures in use once.
//   2026-12-27 19:16 UTC  The files of removed tiles are deleted after the tiles are written, outside the lock, with a progress window for many of them (user:
//                         the save froze for 98 seconds).
//   2026-12-29 03:36 UTC  Eraser, PaintShape and PaintUid: taking paint off with the Materials brush, square brush.
//   2026-12-29 14:26 UTC  Open takes over the route's choice of topo sheets (TopoMaps.Open).
//   2026-12-29 18:18 UTC  User: PaintLine (the line tool); a line that is not painted yet counts as unsaved and is painted before the save.
//   2026-12-30 04:48 UTC  An empty .w file waiting to be deleted stays when it has got objects.
//   2026-12-31 14:11 UTC  User: the ballast depth may be negative (ground above the rail). FalloffOf, shared with the presets.
//   2026-12-31 14:31 UTC  User: PaintMatch, PaintTurn and PaintSize, direction and size of the texture for Paint along.
//   2026-12-31 21:14 UTC  User: the ground is redrawn late. Changed heights go to the 3D view from memory first (TerrainViewer.EditorHeights).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using ORE.Terrain;
using TerrainTile = ORE.Terrain.TerrainTile;
using Orts.Viewer3D;

namespace ORE
{
    public enum TerrainToolKind { Height, Samples, Patch, Materials, Holes, Water }

    public static class TerrainSession
    {
        public static readonly object Lock = new object();
        public static MstsTerrainStore Store { get; private set; }
        public static MaterialLibrary Materials { get; private set; }
        public static string RoutePath { get; private set; }

        /// <summary>Terrain mode ("brush on", key B): clicks in the 3D view go to the terrain tool, not to object selection.</summary>
        public static volatile bool Active;
        public static volatile bool Wireframe;
        public static TerrainToolKind Tool = TerrainToolKind.Height;
        public static readonly BrushSettings Brush = new BrushSettings();
        public static readonly CutFillSettings CutFill = new CutFillSettings();
        public static bool TrackLock = true;
        public static float TrackLockMargin = 2f;
        public static int PmapSide = 4096;
        public static float NewTileGrid = 8f;
        public static float SampleStep = 0.1f;

        /// <summary>Paint tool: texture taken with Alt+click (shader and mapping), or a TERRTEX file chosen in the pane.</summary>
        public static TerrainEdits.PatchTexture Picked;
        public static string PutTexture;
        /// <summary>Materials tool: the material painted (0 = restore imagery / patch texture).</summary>
        public static uint Material;
        /// <summary>Material brush type: Solid or Airbrush (soft edge, builds up), for strokes and for Paint along.</summary>
        public static PaintBrushType PaintBrush = PaintBrushType.Solid;
        /// <summary>Round, or Square turned with the camera, for strokes.</summary>
        public static PaintBrushShape PaintShape = PaintBrushShape.Round;
        /// <summary>Materials tool: the brush takes paint off. The chosen material stays chosen.</summary>
        public static bool Eraser;
        /// <summary>Materials tool: straight lines between two clicks instead of freehand strokes (PaintLineTool.cs).</summary>
        public static bool PaintLine;
        /// <summary>A line with both ends that is not painted yet, and what paints it.</summary>
        public static volatile bool LinePending;
        public static volatile Action CommitLine;
        /// <summary>Paint along: the texture turns with the vector or the shape; turned further by PaintTurn (degrees clockwise); PaintSize in percent
        /// (100 = the texture once over 128 m, as Open Rails lays it).</summary>
        public static bool PaintMatch;
        public static int PaintTurn, PaintSize = 100;
        /// <summary>What the brush puts on the ground now: the material, or 0 with the eraser on.</summary>
        public static uint PaintUid => Eraser ? 0 : Material;

        /// <summary>Raised when the pane should show new values (tool, brush, picked texture).</summary>
        public static event Action Changed;

        /// <summary>P7: the height import being previewed (drawn as posts: red = higher, blue = lower), null when none.</summary>
        public static volatile ORE.Heights.ImportPlan ImportPreview;

        /// <summary>Folders searched for height files: the heights folder setting (default UserData\Heights), then geoPath.</summary>
        public static List<string> HeightsFolders()
        {
            var s = EditorSettings.Current;
            var list = new List<string>();
            var main = s.GetString("terrainHeightsFolder", "");
            list.Add(string.IsNullOrWhiteSpace(main) ? ORE.Heights.HeightLibrary.DefaultFolder : main);
            var geo = s.GetString("geoPath", "");
            if (!string.IsNullOrWhiteSpace(geo)) list.Add(geo);
            // Too large to move on its own (ProgramFolders.Prepare): still read.
            var earlier = System.IO.Path.Combine(ProgramFolders.Roaming, "Heights");
            if (System.IO.Directory.Exists(earlier)) list.Add(earlier);
            return list;
        }

        /// <summary>Every TDB track line as a corridor with the given reach (ignores the track lock setting).</summary>
        public static TrackCorridor TrackCorridorAll(double reach)
        {
            var corridor = new TrackCorridor(reach);
            try
            {
                var model = TdbSession.Tdb;
                var catalog = TdbSession.Catalog;
                if (model != null && catalog != null)
                    foreach (var node in model.AllNodes)
                        if (node.Kind == ORE.TrackDb.TdbNodeKind.Vector)
                            foreach (var section in node.Sections)
                                corridor.AddLine(SamplePose(section.Start, catalog.Section(section.SectionIndex), 4f));
            }
            catch (Exception e) { Trace.TraceWarning("ORE terrain: track lines for import: {0}", e.Message); }
            return corridor;
        }

        /// <summary>The track lines (TDB, not roads) that come within radius metres of a point, one for each run of sections without a gap.</summary>
        public static List<List<TrackCorridor.Point>> TrackLinesNear(double x, double z, double radius)
        {
            var lines = new List<List<TrackCorridor.Point>>();
            var model = TdbSession.Tdb;
            var catalog = TdbSession.Catalog;
            if (model == null || catalog == null) return lines;
            foreach (var node in model.AllNodes)
            {
                if (node.Kind != ORE.TrackDb.TdbNodeKind.Vector) continue;
                List<TrackCorridor.Point> line = null;
                foreach (var section in node.Sections)
                {
                    var geom = catalog.Section(section.SectionIndex);
                    double dx = section.Start.TileX * 2048.0 + section.Start.P.X - x, dz = section.Start.TileZ * 2048.0 + section.Start.P.Z - z;
                    var far = geom == null ? 0 : radius + geom.Length + 1;
                    if (geom == null || dx * dx + dz * dz > far * far) { line = null; continue; }
                    var points = SamplePose(section.Start, geom, 2f);
                    if (line != null && Math.Abs(line[line.Count - 1].X - points[0].X) < 0.5 && Math.Abs(line[line.Count - 1].Z - points[0].Z) < 0.5)
                    {
                        points.RemoveAt(0);
                        line.AddRange(points);
                    }
                    else lines.Add(line = points);
                }
            }
            return lines;
        }

        public static void NotifyChanged() { try { Changed?.Invoke(); } catch (Exception e) { Trace.TraceWarning("ORE terrain pane: {0}", e.Message); } }

        public static void Open(string routePath)
        {
            RoutePath = routePath;
            Eraser = false;
            LinePending = false;
            CommitLine = null;
            ORE.Geo.GridOrigin.Use(routePath);
            ORE.Imagery.ImageryOffset.Load(routePath);
            ORE.Imagery.TopoMaps.Open(routePath);
            Store = new MstsTerrainStore(routePath);
            try { Materials = MaterialLibrary.Load(routePath); }
            catch (Exception e) { Materials = new MaterialLibrary(); Trace.TraceWarning("ORE terrain: terrainmaterials.dat not read: {0}", e.Message); }
            LoadDefaults();
            TileFileList.Reset();
            TileTags.Set(null);
            Store.Merge.Library = () => Materials;
            try { if (Directory.Exists(LiveFolder)) Directory.Delete(LiveFolder, true); } catch (Exception) { }
            lock (Live) { Failed.Clear(); told = false; }
            CleanEarlier();
            UndoStore.Open(Path.Combine(LiveFolder, "undo"));
            TerrainViewer.EditorMapTexels = (region, target, side) =>
            {
                lock (Lock)
                {
                    var tile = Store?.Tile(region.TileX, region.TileZ);
                    return tile?.PmapIds == null || tile.PmapSide < side ? null : TerrainPaintRegion.Read(tile.PmapIds, tile.PmapSide, target, side);
                }
            };
            TerrainViewer.EditorRawHeights = (x, z, use) =>
            {
                // A long calculation has the ground: the next frame asks again.
                if (!System.Threading.Monitor.TryEnter(Lock)) return false;
                try
                {
                    var tile = Store?.Loaded(x, z);
                    if (tile != null) use(tile.Raw, tile.SampleCount, tile.Floor, tile.Scale);
                    return true;
                }
                finally { System.Threading.Monitor.Exit(Lock); }
            };
            TileManager.EditorTileFolder = (x, z) => { lock (Live) return Live.Contains((x, z)) ? LiveFolder + Path.DirectorySeparatorChar : null; };
        }

        public static void LoadDefaults(ICollection<string> changed = null)
        {
            var s = EditorSettings.Current;
            bool Use(string key) => changed == null || changed.Contains(key);
            if (Use("terrainBrushRadius")) Brush.Radius = Clamp(s.GetFloat("terrainBrushRadius", 20f), 1f, 500f);
            if (Use("terrainBrushIntensity")) Brush.Intensity = Clamp(s.GetFloat("terrainBrushIntensity", 0.5f), 0.01f, 50f);
            if (Use("terrainBrushFalloff")) Brush.Falloff = FalloffOf(s.GetString("terrainBrushFalloff", "smooth"));
            if (Use("terrainPaintBrush")) PaintBrush = string.Equals(s.GetString("terrainPaintBrush", "solid"), "airbrush", StringComparison.OrdinalIgnoreCase) ? PaintBrushType.Airbrush : PaintBrushType.Solid;
            if (Use("terrainPaintShape")) PaintShape = string.Equals(s.GetString("terrainPaintShape", "round"), "square", StringComparison.OrdinalIgnoreCase) ? PaintBrushShape.Square : PaintBrushShape.Round;
            if (Use("terrainTrackLock")) TrackLock = s.GetBool("terrainTrackLock", true);
            if (Use("terrainTrackLockMargin")) TrackLockMargin = Clamp(s.GetFloat("terrainTrackLockMargin", 2f), 0f, 20f);
            if (Use("terrainFormationWidth")) CutFill.FormationHalfWidth = Clamp(s.GetFloat("terrainFormationWidth", 3f), 0.5f, 30f);
            if (Use("terrainCutSlope")) CutFill.CutSlope = Clamp(ParseFloat(s.GetString("terrainCutSlope", "1"), 1f), 0.25f, 2f);
            if (Use("terrainFillSlope")) CutFill.FillSlope = Clamp(ParseFloat(s.GetString("terrainFillSlope", "1.5"), 1.5f), 0.25f, 2f);
            if (Use("terrainReach")) CutFill.Reach = Clamp(s.GetFloat("terrainReach", 40f), 2f, 200f);
            if (Use("terrainBallast")) CutFill.Ballast = Clamp(s.GetFloat("terrainBallast", 0.5f), -CutFillSettings.BallastLimit, CutFillSettings.BallastLimit);
            if (Use("terrainMaterialMapSize")) PmapSide = (int)ParseFloat(s.GetString("terrainMaterialMapSize", "4096"), 4096f);
            if (Use("terrainNewTileGrid")) NewTileGrid = ParseFloat(s.GetString("terrainNewTileGrid", "8"), 8f);
            if (Use("terrainSampleStep")) SampleStep = Clamp(s.GetFloat("terrainSampleStep", 0.1f), 0.01f, 10f);
        }

        internal static BrushFalloff FalloffOf(string text) => string.Equals(text, "linear", StringComparison.OrdinalIgnoreCase) ? BrushFalloff.Linear
            : string.Equals(text, "flat", StringComparison.OrdinalIgnoreCase) ? BrushFalloff.Flat : BrushFalloff.Smooth;

        internal static float Clamp(float v, float lo, float hi) => Math.Max(lo, Math.Min(hi, v));
        static float ParseFloat(string text, float fallback) =>
            float.TryParse((text ?? "").Split(':')[0].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : fallback;

        // ------------------------------------------------------------------ track lock

        static TrackCorridor lockCorridor;
        static int lockVersion = -1;

        /// <summary>The corridor under every TDB track line (rebuilt when the track database changes); null when the lock is off.</summary>
        public static TrackCorridor LockCorridor()
        {
            if (!TrackLock) return null;
            if (lockCorridor != null && lockVersion == TdbSession.Version) return lockCorridor;
            var corridor = new TrackCorridor(1.5 + TrackLockMargin);
            try
            {
                var model = TdbSession.Tdb;
                var catalog = TdbSession.Catalog;
                if (model != null && catalog != null)
                    foreach (var node in model.AllNodes)
                        if (node.Kind == ORE.TrackDb.TdbNodeKind.Vector)
                            foreach (var section in node.Sections)
                                corridor.AddLine(SamplePose(section.Start, catalog.Section(section.SectionIndex), 4f));
            }
            catch (Exception e) { Trace.TraceWarning("ORE terrain: track lock lines: {0}", e.Message); }
            lockCorridor = corridor;
            lockVersion = TdbSession.Version;
            return corridor;
        }

        /// <summary>Centre line points of one section (world x, z north, track height), every step metres.</summary>
        public static List<TrackCorridor.Point> SamplePose(ORE.TrackDb.TrackPose start, ORE.TrackDb.SectionGeom geom, float step)
        {
            var points = new List<TrackCorridor.Point>();
            if (geom == null) return points;
            var length = geom.Length;
            var steps = Math.Max(1, (int)Math.Ceiling(length / step));
            for (var i = 0; i <= steps; i++)
            {
                var pose = ORE.TrackDb.TrackGeometry.Advance(start, geom, length * i / steps);
                points.Add(new TrackCorridor.Point(pose.TileX * 2048.0 + pose.P.X, pose.TileZ * 2048.0 + pose.P.Z, pose.P.Y));
            }
            return points;
        }

        // ------------------------------------------------------------------ live copies and refresh

        static readonly string LiveFolder = Path.Combine(Path.GetTempPath(), "ORE-live", Process.GetCurrentProcess().Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        static readonly HashSet<(int, int)> Live = new HashSet<(int, int)>();

        /// <summary>Writes live copies of these tiles and asks the 3D view to redraw them (and their neighbours' edges).</summary>
        /// <param name="unmerged">Leave out all merged paint (erasing: what is under it must show at once).</param>
        public static void Refresh(IEnumerable<(int X, int Z)> tiles, bool withMaterialMap = false, bool unmerged = false)
        {
            var list = tiles.Distinct().ToList();
            // The heights show in the next frame; what follows here can take longer.
            foreach (var t in list) TerrainViewer.EditorHeights.Enqueue(t);
            foreach (var (x, z) in list)
            {
                bool map, plain;
                lock (Live)
                {
                    // What a failed attempt before this one asked for still counts.
                    Failed.TryGetValue((x, z), out var before);
                    map = withMaterialMap || before.Map; plain = unmerged || before.Unmerged;
                }
                try
                {
                    TerrainTile tile;
                    lock (Lock) tile = Store?.Tile(x, z);
                    if (tile == null)
                    {
                        // An undone new tile: its live copy goes, so nothing is drawn there again.
                        // One taken out of the route is looked for in the live folder too, where it is not, until the save removes its files.
                        lock (Live) { if (TileFileList.IsRemoved(x, z)) Live.Add((x, z)); else Live.Remove((x, z)); }
                        var name = TerrainTile.NameOf(x, z);
                        lock (TileManager.EditorTileFiles)
                            foreach (var f in Directory.Exists(LiveFolder) ? Directory.GetFiles(LiveFolder, name + "*") : new string[0]) File.Delete(f);
                    }
                    else
                    {
                        lock (Lock) lock (TileManager.EditorTileFiles) tile.WriteCopy(LiveFolder, map, plain || !Store.Merge.HasMerged(x, z) ? (Action<TerrainTile>)null : t => Store.Merge.Point(t, true));
                        lock (Live) Live.Add((x, z));
                    }
                    TerrainViewer.EditorRefresh.Enqueue((x, z));
                    lock (Live) if (Failed.Remove((x, z)) && Failed.Count == 0) told = false;
                }
                catch (Exception e)
                {
                    bool tell;
                    lock (Live) { Failed[(x, z)] = (map, plain); tell = !told; told = true; retryAt = Environment.TickCount64 + 2000; }
                    if (tell) TerrainViewer.EditorProblem?.Invoke(e.Message);
                    Trace.TraceWarning("ORE terrain: live copy of {0} failed: {1}", TerrainTile.NameOf(x, z), e.Message);
                }
            }
        }

        /// <summary>Many tiles were taken out of the route, or came back (Tile cleanup).</summary>
        public static void RefreshGone(ICollection<(int X, int Z)> tiles)
        {
            var loaded = tiles.Where(t => Store?.Loaded(t.X, t.Z) != null).ToList();
            Refresh(loaded);
            foreach (var t in tiles.Except(loaded))
            {
                lock (Live) { if (TileFileList.IsRemoved(t.X, t.Z)) Live.Add(t); else Live.Remove(t); }
                var name = TerrainTile.NameOf(t.X, t.Z);
                lock (TileManager.EditorTileFiles)
                    if (File.Exists(Path.Combine(LiveFolder, name + ".t"))) foreach (var f in Directory.GetFiles(LiveFolder, name + "*")) File.Delete(f);
                TerrainViewer.EditorRefresh.Enqueue(t);
            }
        }

        /// <summary>Tiles whose live copy could not be written: tried again until it works.</summary>
        static readonly Dictionary<(int X, int Z), (bool Map, bool Unmerged)> Failed = new Dictionary<(int X, int Z), (bool Map, bool Unmerged)>();
        static bool told;
        static long retryAt;

        /// <summary>Every frame: tiles the 3D view could not follow are tried again every two seconds.</summary>
        public static void RetryFailed()
        {
            List<(int X, int Z)> again;
            lock (Live)
            {
                if (Failed.Count == 0 || Environment.TickCount64 < retryAt) return;
                retryAt = Environment.TickCount64 + 2000;
                again = Failed.Keys.ToList();
            }
            Refresh(again);
        }

        /// <summary>Folders of earlier runs that ended without cleaning up.</summary>
        static void CleanEarlier()
        {
            try
            {
                foreach (var folder in Directory.GetDirectories(Path.GetDirectoryName(LiveFolder)))
                {
                    if (!int.TryParse(Path.GetFileName(folder), out var id) || string.Equals(folder, LiveFolder, StringComparison.OrdinalIgnoreCase)) continue;
                    try { using (var p = Process.GetProcessById(id)) if (!p.HasExited) continue; } catch (ArgumentException) { }
                    try { Directory.Delete(folder, true); } catch (Exception) { }
                }
            }
            catch (Exception) { }   // no such folder yet
        }

        /// <summary>After a material was added: a live copy of terrainmaterials.dat for the 3D view until Ctrl+S.</summary>
        public static void MaterialsChanged()
        {
            try
            {
                Directory.CreateDirectory(LiveFolder);
                var path = Path.Combine(LiveFolder, "terrainmaterials.dat");
                File.WriteAllBytes(path, new byte[] { 0xFF, 0xFE }.Concat(System.Text.Encoding.Unicode.GetBytes(Materials.Text())).ToArray());
                TerrainViewer.EditorMaterialsFile = () => path;
                TerrainViewer.EditorMaterialsChanged = true;
            }
            catch (Exception e) { Trace.TraceWarning("ORE terrain: live terrainmaterials.dat: {0}", e.Message); }
        }

        public static void Cleanup()
        {
            UndoStore.Close();
            try { if (Directory.Exists(LiveFolder)) Directory.Delete(LiveFolder, true); } catch (Exception) { }
        }

        // ------------------------------------------------------------------ undo

        /// <summary>Records a finished edit as one undo step and redraws its tiles. False when it changed nothing.</summary>
        public static bool Done(MstsTerrainStore.Snapshot before, string description, bool withMaterialMap = false)
        {
            if (before == null || before.Empty) return false;
            TerrainEditAction action;
            lock (Lock) action = new TerrainEditAction(before, description);
            Refresh(before.Tiles, withMaterialMap);
            EditHistory.Done(action);
            Edits++;
            return true;
        }

        /// <summary>Edits since the last save (any change counts once for Save's question).</summary>
        public static int Edits;
        public static int UnsavedCount => (Store != null && Store.Dirty) || (Materials?.Dirty ?? false) || TileFileList.Waiting > 0 || LinePending ? Math.Max(1, Edits) : 0;

        sealed class TerrainEditAction : IEditAction
        {
            readonly MstsTerrainStore.Snapshot Before, After;
            readonly List<TerrainTile> CreatedTiles;
            readonly bool Material;
            public string Description { get; }

            public TerrainEditAction(MstsTerrainStore.Snapshot before, string description)
            {
                Before = before;
                After = before.TakeAfter();
                CreatedTiles = before.CreatedKeys.Select(k => Store.Tile(k.Item1, k.Item2)).Where(t => t != null).ToList();
                Description = description;
                Material = description.IndexOf("material", StringComparison.OrdinalIgnoreCase) >= 0;
            }

            public void Undo()
            {
                lock (Lock) Before.Restore();
                Edits++;
                Refresh(Before.Tiles, Material);
            }

            public void Redo()
            {
                lock (Lock)
                {
                    After.Restore();
                    foreach (var t in CreatedTiles) Store.AddNew(t);
                }
                Edits++;
                Refresh(Before.Tiles, Material);
            }
        }

        // ------------------------------------------------------------------ save

        /// <summary>For the save message: what the last save merged, or could not.</summary>
        public static string MergeNote
        {
            get
            {
                var merge = Store?.Merge;
                var count = merge?.Written.Distinct().Count() ?? 0;
                return (count > 0 ? "; paint merged into " + count + (count == 1 ? " patch texture" : " patch textures") : "")
                    + (merge?.Problems.Count > 0 ? "; some paint was not merged (details in F10)" : "");
            }
        }

        /// <summary>After a save: the 3D view reads the merged textures written, and these tiles from the route again.</summary>
        static void ShowMerged()
        {
            var merge = Store.Merge;
            foreach (var problem in merge.Problems) Trace.TraceWarning("ORE paint merge: {0}", problem);
            if (merge.Written.Count > 0) OreLog.Step("Save: paint merged into " + merge.Written.Distinct().Count() + " patch textures");
            foreach (var name in merge.Written.Distinct()) TerrainViewer.EditorTextures.Enqueue(name);
            foreach (var tile in merge.Tiles)
            {
                lock (Live) Live.Remove(tile);
                TerrainViewer.EditorRefresh.Enqueue(tile);
            }
        }

        /// <summary>A file on its way out that the route shows again: the tile is back, or a patch has the picture.</summary>
        static bool InUse(LeavingFile file, HashSet<string> pictures)
        {
            if (file.IsWorld) return WorldEdits.Snapshot().TryGetValue((file.TileX, file.TileZ), out var edits) && edits.Count > 0 || !WorldFileFacts.IsEmpty(file.Path);
            var name = Path.GetFileNameWithoutExtension(file.Path);
            if (!file.IsPicture)
            {
                var tile = Store.Tile(file.TileX, file.TileZ);
                if (tile == null) return false;
                if (name.EndsWith("_f", StringComparison.OrdinalIgnoreCase)) return tile.Flags != null;
                if (file.Path.EndsWith(".pmap", StringComparison.OrdinalIgnoreCase)) return tile.PmapIds != null;
                return true;
            }
            return pictures.Contains(name);
        }

        /// <summary>Names (no extension) of the textures the loaded tiles show.</summary>
        static HashSet<string> UsedPictures()
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in Store.LoadedTiles)
            {
                var shaders = t.Shaders();
                foreach (var index in Enumerable.Range(0, t.PatchCount * t.PatchCount).Select(i => t.GetPatch(i % t.PatchCount, i / t.PatchCount).ShaderIndex).Distinct())
                    if (index >= 0 && index < shaders.Count)
                        names.Add(Path.GetFileNameWithoutExtension(new TerrainEdits.PatchTexture { Shader = shaders[index] }.Texture ?? ""));
            }
            return names;
        }

        /// <summary>Ctrl+S: edited tiles, TD index and terrainmaterials.dat (backups first).</summary>
        /// <param name="wait">Shows progress while many files are deleted: gets their number and the work, comes back at its end.</param>
        public static (bool Ok, List<string> Backups, string Problem) Save(Action<int, Action<Action<int>>> wait = null)
        {
            var backups = new List<string>();
            if (LinePending) CommitLine?.Invoke();
            if (UnsavedCount == 0) return (true, backups, null);
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmm", System.Globalization.CultureInfo.InvariantCulture);
            List<LeavingFile> leaving;
            try
            {
                lock (Lock)
                {
                    if (Materials != null && Materials.Dirty)
                    {
                        backups.AddRange(Materials.Save(stamp));
                        TerrainViewer.EditorMaterialsFile = null;
                        TerrainViewer.EditorMaterialsChanged = true;
                    }
                    var s = EditorSettings.Current;
                    Store.Merge.Enabled = s.GetBool("terrainMergePaint", true);
                    Store.Merge.Size = int.TryParse(s.GetString("terrainMergeSize", "512"), out var side) && (side == 256 || side == 1024) ? side : 512;
                    Store.Merge.Ace = string.Equals(s.GetString("imageryFormat", "dds"), "ace", StringComparison.OrdinalIgnoreCase);
                    backups.AddRange(Store.Save(stamp));
                    ShowMerged();
                    HashSet<string> pictures = null;
                    leaving = TileFileList.ToDelete(f => InUse(f, pictures ??= UsedPictures()));
                }
                if (leaving.Count > 0)
                {
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    var result = (Gone: 0, Problems: new List<string>());
                    if (wait == null || leaving.Count < 100) result = TileFileList.Delete(leaving);
                    else wait(leaving.Count, progress => result = TileFileList.Delete(leaving, progress));
                    if (result.Gone > 0) OreLog.Step("Save: " + result.Gone + " file(s) of cleared or removed tiles deleted in " + (clock.ElapsedMilliseconds / 1000.0).ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " s");
                    if (result.Problems.Count > 0) return (false, backups, "The terrain is saved, but these files could not be removed. The next save tries again: " + string.Join("; ", result.Problems.Take(10)));
                }
                Edits = 0;
                return (true, backups, null);
            }
            catch (Exception e)
            {
                return (false, backups, "The terrain was not saved: " + e.Message);
            }
        }
    }
}
