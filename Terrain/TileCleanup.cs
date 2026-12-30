// ORE - Other Route Editor
// File: Terrain/TileCleanup.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-30 04:49 UTC  Created. User: clean up tiles that are not within 5000 m (a setting, 3000 m or more) of a tile with track, with their TERRTEX
//                         pictures and empty .w files, and mark tiles within that distance that are not in the quadtree.
//                         Read collects the facts once, Judge sorts them for a distance. TileTags = what the plan view marks.
//   2026-12-30 05:50 UTC  Fixed: an empty .w file whose name is not that of a tile (blank.w) was taken for tile 0 0 and removed with the far tiles.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ORE.TrackDb;
using Orts.Viewer3D;
using TerrainTile = ORE.Terrain.TerrainTile;

namespace ORE.Terrain
{
    /// <summary>What the route has on one 2 km tile.</summary>
    public sealed class TileFacts
    {
        public int X, Z;
        /// <summary>TILES: .t, heights, flags, material map.</summary>
        public readonly List<FileInfo> Terrain = new List<FileInfo>();
        /// <summary>TERRTEX and its season folders: pictures made for this tile that no other tile shows.</summary>
        public readonly List<FileInfo> Pictures = new List<FileInfo>();
        /// <summary>Its .w file, null when there is none.</summary>
        public WorldFileFacts World;
        public bool HasTile => Terrain.Any(f => f.Extension.Equals(".t", StringComparison.OrdinalIgnoreCase));
        public bool EmptyWorld => World != null && World.Objects == 0;
        public long Bytes => Terrain.Sum(f => f.Length) + Pictures.Sum(f => f.Length) + (EmptyWorld ? World.Size : 0);
        public int Files => Terrain.Count + Pictures.Count + (EmptyWorld ? 1 : 0);
        /// <summary>Metres to the nearest tile with track (int.MaxValue = more than was looked at).</summary>
        public int Distance;
        public bool OnTrack;
        /// <summary>The files that go when the tile is removed.</summary>
        public IEnumerable<string> Paths => Terrain.Concat(Pictures).Select(f => f.FullName).Concat(EmptyWorld ? new[] { World.Path } : new string[0]);
    }

    public sealed class TileCleanup
    {
        public const float DefaultDistance = 5000, LeastDistance = 3000, MostDistance = 50000;

        public static float Allowed(float metres) => Math.Max(LeastDistance, Math.Min(MostDistance, metres));
        public static float DistanceSetting => Allowed(EditorSettings.Current.GetFloat("tileCleanupDistance", DefaultDistance));
        public static bool RoadSetting => EditorSettings.Current.GetBool("tileCleanupRoads", false);

        // ---------------------------------------------------------------- the facts

        public readonly Dictionary<(int X, int Z), TileFacts> Tiles = new Dictionary<(int X, int Z), TileFacts>();
        public readonly HashSet<(int X, int Z)> TrackTiles = new HashSet<(int X, int Z)>(), RoadTiles = new HashSet<(int X, int Z)>();
        /// <summary>Files that could not be read. A .w file among them counts as one with track.</summary>
        public readonly List<string> Problems = new List<string>();
        public string RoutePath;
        static readonly System.Text.RegularExpressions.Regex SoundWord = new System.Text.RegularExpressions.Regex(@"\bSound(source|region)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>Metres between the edges of two tiles; 0 for a tile and its neighbours.</summary>
        public static double Gap((int X, int Z) a, (int X, int Z) b)
        {
            double Along(int d) => Math.Max(0, Math.Abs(d) - 1) * 2048.0;
            double x = Along(a.X - b.X), z = Along(a.Z - b.Z);
            return Math.Sqrt(x * x + z * z);
        }

        /// <summary>Every tile within the distance of one of these, with the distance to the nearest.</summary>
        public static Dictionary<(int X, int Z), int> Near(IEnumerable<(int X, int Z)> from, double metres)
        {
            var reach = (int)Math.Floor(metres / 2048.0) + 1;
            var steps = new List<(int X, int Z, int Gap)>();
            for (var x = -reach; x <= reach; x++) for (var z = -reach; z <= reach; z++) { var gap = Gap((0, 0), (x, z)); if (gap <= metres) steps.Add((x, z, (int)Math.Round(gap))); }
            var near = new Dictionary<(int X, int Z), int>();
            foreach (var t in from) foreach (var s in steps) { var key = (t.X + s.X, t.Z + s.Z); if (!near.TryGetValue(key, out var was) || s.Gap < was) near[key] = s.Gap; }
            return near;
        }

        /// <summary>The tiles a section of the track or road database lies on.</summary>
        static IEnumerable<(int X, int Z)> TilesOf(TdbSection section, TsectionCatalog catalog)
        {
            yield return (section.Start.TileX, section.Start.TileZ);
            yield return (section.Piece.TileX, section.Piece.TileZ);
            var geom = catalog?.Section(section.SectionIndex);
            if (geom == null) yield break;
            var steps = Math.Max(1, (int)Math.Ceiling(geom.Length / 50));
            for (var i = 1; i <= steps; i++)
            {
                var pose = TrackGeometry.Normalize(TrackGeometry.Advance(section.Start, geom, geom.Length * i / steps));
                yield return (pose.TileX, pose.TileZ);
            }
        }

        /// <summary>Reads what the route has on disk. gate is held while the databases are looked at.</summary>
        public static TileCleanup Read(string routePath, TdbModel tdb, TdbModel rdb, TsectionCatalog catalog, object gate)
        {
            var r = new TileCleanup { RoutePath = routePath };
            TileFacts At(int x, int z) => r.Tiles.TryGetValue((x, z), out var t) ? t : r.Tiles[(x, z)] = new TileFacts { X = x, Z = z };

            WorkProgress.Part(0, 0.6);
            var unread = new List<string>();
            foreach (var w in WorldFileFacts.ReadRoute(routePath, catalog.IsRoadShape, unread))
            {
                if (w.OfTile && w.Track) r.TrackTiles.Add((w.X, w.Z));
                if (w.OfTile && w.Road) r.RoadTiles.Add((w.X, w.Z));
                // A template (blank.w) or a copy with a longer name is not the file of a tile: it always stays.
                if (!w.OfTile) continue;
                // An addition for Open Rails counts with the file it belongs to.
                var tile = At(w.X, w.Z);
                if (tile.World == null) tile.World = w;
                else { if (w.Objects > 0 && tile.World.Objects == 0) { w.Objects = 0; tile.World.Objects = 1; } if (Path.GetFileName(Path.GetDirectoryName(tile.World.Path)).Equals("OpenRails", StringComparison.OrdinalIgnoreCase)) { w.Objects = Math.Max(w.Objects, tile.World.Objects); tile.World = w; } }
            }
            foreach (var text in unread)
            {
                r.Problems.Add(text);
                if (TrackPieces.TileOf(text.Substring(0, text.IndexOf(':')), out var x, out var z)) { r.TrackTiles.Add((x, z)); At(x, z).World = new WorldFileFacts { X = x, Z = z, Objects = 1 }; }
            }
            lock (gate)
                foreach (var (model, tiles) in new[] { (tdb, r.TrackTiles), (rdb, r.RoadTiles) })
                    if (model != null)
                        foreach (var node in model.AllNodes) foreach (var section in node.Sections) foreach (var t in TilesOf(section, catalog)) tiles.Add(t);

            // Sounds of a tile need its .w file, even when that has no object.
            foreach (var t in r.Tiles.Values.Where(t => t.EmptyWorld).ToList())
            {
                var sounds = Path.ChangeExtension(t.World.Path, ".ws");
                if (!File.Exists(sounds)) continue;
                try { if (!WorldFileWriter.TryDecode(File.ReadAllBytes(sounds), out var text, out _, out _) || SoundWord.IsMatch(text)) t.World.Objects = 1; }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { t.World.Objects = 1; }
            }

            // TILES and TERRTEX: each folder is listed once.
            WorkProgress.Part(0.6, 1);
            string Base(string file) { var name = Path.GetFileName(file); return name.Length > 9 && name[0] == '-' && (name[9] == '.' || name[9] == '_') ? name.Substring(0, 9) : null; }
            bool Backup(string file) => file.EndsWith(".bak", StringComparison.OrdinalIgnoreCase);
            var tilesFolder = TerrainTile.FindTilesFolder(routePath);
            var tileFiles = new List<FileInfo>();
            if (Directory.Exists(tilesFolder))
                foreach (var f in new DirectoryInfo(tilesFolder).EnumerateFiles())
                {
                    if (f.Extension.Equals(".t", StringComparison.OrdinalIgnoreCase)) tileFiles.Add(f);
                    if (!Backup(f.Name) && Base(f.Name) is string name && TerrainTile.TryParseName(name + ".t", out var x, out var z)) At(x, z).Terrain.Add(f);
                }
            var textures = Directory.GetDirectories(routePath).FirstOrDefault(d => Path.GetFileName(d).Equals("TERRTEX", StringComparison.OrdinalIgnoreCase));
            var pictures = new List<(FileInfo File, int X, int Z)>();
            if (textures != null)
                foreach (var folder in new[] { textures }.Concat(Directory.GetDirectories(textures)))
                    foreach (var f in new DirectoryInfo(folder).EnumerateFiles())
                        if (!Backup(f.Name) && Base(f.Name) is string name && TerrainTile.TryParseName(name + ".t", out var x, out var z)) pictures.Add((f, x, z));
            // A picture that another tile shows too stays.
            var shown = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            if (pictures.Count > 0)
            {
                WorkProgress.Step("Reading the terrain tiles", 0, 1, tileFiles.Count);
                var done = 0;
                var work = Task.Run(() => Parallel.ForEach(tileFiles, new ParallelOptions { MaxDegreeOfParallelism = 4 }, f =>
                {
                    try
                    {
                        var tile = new TerrainTile(0, 0) { TFile = SimisFile.Read(f.FullName, TerrainTile.Containers) };
                        var own = Path.GetFileNameWithoutExtension(f.Name);
                        foreach (var name in tile.Shaders().SelectMany(s => s.TexSlots).Select(t => Path.GetFileNameWithoutExtension((t.File ?? "").Replace('\\', '/'))))
                            if (Base(name + ".") is string of && !of.Equals(own, StringComparison.OrdinalIgnoreCase))
                                lock (shown) { if (!shown.TryGetValue(name, out var by)) shown[name] = by = new HashSet<string>(StringComparer.OrdinalIgnoreCase); by.Add(own); }
                    }
                    catch (Exception e) { lock (r.Problems) r.Problems.Add(f.Name + ": " + e.Message); }
                    Interlocked.Increment(ref done);
                }));
                while (!work.Wait(50)) WorkProgress.At(Volatile.Read(ref done));
            }
            foreach (var (f, x, z) in pictures) if (!shown.ContainsKey(Path.GetFileNameWithoutExtension(f.Name))) At(x, z).Pictures.Add(f);
            return r;
        }

        // ---------------------------------------------------------------- sorted for a distance

        public sealed class Result
        {
            /// <summary>Too far from track, with something to remove.</summary>
            public readonly List<TileFacts> Far = new List<TileFacts>();
            /// <summary>Near track, but not in the quadtree: with a .t file (only the entry is missing) or without terrain.</summary>
            public readonly List<TileFacts> Missing = new List<TileFacts>();
            /// <summary>Near track, with a .w file that has no object.</summary>
            public readonly List<TileFacts> EmptyWorlds = new List<TileFacts>();
            public int TilesWithTrack;
            public bool NoIndex;
        }

        public Result Judge(double metres, bool roads)
        {
            var result = new Result();
            var from = roads ? TrackTiles.Union(RoadTiles).ToList() : TrackTiles.ToList();
            result.TilesWithTrack = from.Count;
            // Without any track there is nothing to measure from: nothing is too far.
            if (from.Count == 0) return result;
            var near = Near(from, metres);
            var index = TdIndex.Load(RoutePath);
            result.NoIndex = !File.Exists(index.IndexPath);
            var listed = new HashSet<(int X, int Z)>();
            foreach (var t in index.Tiles()) for (var x = t.X; x < t.X + t.Level; x++) for (var z = t.Z; z < t.Z + t.Level; z++) listed.Add((x, z));
            var track = new HashSet<(int X, int Z)>(from);
            // What waits for the save, or went with one, is dealt with.
            var waiting = new HashSet<string>(TileFileList.WaitingFiles, StringComparer.OrdinalIgnoreCase);
            bool Dealt(IEnumerable<string> files) => files.All(f => waiting.Contains(f) || !File.Exists(f));
            foreach (var t in Tiles.Values)
            {
                if (TileFileList.IsRemoved(t.X, t.Z)) continue;
                t.OnTrack = track.Contains((t.X, t.Z));
                if (near.TryGetValue((t.X, t.Z), out var gap)) { t.Distance = gap; if (t.EmptyWorld && !Dealt(new[] { t.World.Path })) result.EmptyWorlds.Add(t); }
                else if (t.Files > 0 && !Dealt(t.Paths)) { t.Distance = (int)Math.Round(from.Min(f => Gap(f, (t.X, t.Z)))); result.Far.Add(t); }
            }
            foreach (var n in near)
                if (!listed.Contains(n.Key))
                {
                    var t = Tiles.TryGetValue(n.Key, out var there) ? there : new TileFacts { X = n.Key.X, Z = n.Key.Z, OnTrack = track.Contains(n.Key) };
                    t.Distance = n.Value;
                    result.Missing.Add(t);
                }
            result.Far.Sort((a, b) => b.Distance.CompareTo(a.Distance));
            result.Missing.Sort((a, b) => a.OnTrack != b.OnTrack ? (a.OnTrack ? -1 : 1) : a.Distance != b.Distance ? a.Distance.CompareTo(b.Distance) : a.X != b.X ? a.X.CompareTo(b.X) : a.Z.CompareTo(b.Z));
            result.EmptyWorlds.Sort((a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Z.CompareTo(b.Z));
            return result;
        }

        /// <summary>The files that go with these tiles.</summary>
        public static List<LeavingFile> Leaving(IEnumerable<TileFacts> tiles) => tiles.SelectMany(t =>
            t.Paths.Select(f => new LeavingFile { Path = f, TileX = t.X, TileZ = t.Z })).ToList();
    }

    /// <summary>Tiles the plan view marks after a look of Tools > Tile cleanup.</summary>
    public static class TileTags
    {
        static readonly HashSet<(int X, int Z)> None = new HashSet<(int X, int Z)>();
        public static volatile HashSet<(int X, int Z)> Far = None, NoTerrain = None, NotListed = None;
        public static volatile int Version;
        public static bool Any => Far.Count + NoTerrain.Count + NotListed.Count > 0;

        public static void Set(TileCleanup.Result result)
        {
            HashSet<(int X, int Z)> Of(IEnumerable<TileFacts> tiles) => new HashSet<(int X, int Z)>(tiles.Select(t => (t.X, t.Z)));
            Far = result == null ? None : Of(result.Far);
            NoTerrain = result == null ? None : Of(result.Missing.Where(t => !t.HasTile));
            NotListed = result == null ? None : Of(result.Missing.Where(t => t.HasTile));
            Version++;
        }

        /// <summary>After a save: marks of tiles that are in the quadtree now, or gone, are taken off.</summary>
        public static void AfterSave(string routePath)
        {
            if (!Any) return;
            var folder = TerrainTile.FindTilesFolder(routePath);
            var index = TdIndex.Load(routePath);
            Far = new HashSet<(int X, int Z)>(Far.Where(t => !TileFileList.IsRemoved(t.X, t.Z)));
            var listed = new HashSet<(int X, int Z)>();
            foreach (var t in index.Tiles()) for (var x = t.X; x < t.X + t.Level; x++) for (var z = t.Z; z < t.Z + t.Level; z++) listed.Add((x, z));
            var open = NoTerrain.Concat(NotListed).Where(t => !listed.Contains(t)).ToList();
            NotListed = new HashSet<(int X, int Z)>(open.Where(t => TerrainTile.Exists(folder, t.X, t.Z)));
            NoTerrain = new HashSet<(int X, int Z)>(open.Except(NotListed));
            Version++;
        }
    }
}
