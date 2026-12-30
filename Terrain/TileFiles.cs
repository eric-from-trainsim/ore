// ORE - Other Route Editor
// File: Terrain/TileFiles.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-27 04:35 UTC  Created. User: a tile's map pictures, or the whole tile, can be taken out of the route from the plan view.
//                         TileFiles finds the files that belong to one tile and puts ground texture back where a map picture was.
//                         TileFileList keeps the files that go at the next save: until then undo keeps them. No backups are
//                         made of them (user: the point is to use less space), and the .w file of a tile stays (user).
//   2026-12-27 14:03 UTC  A save with many cleared or removed tiles stood still for minutes: the pictures still in use are looked up once (UsedPictures), not for every file.
//   2026-12-27 19:16 UTC  Delete() works on several files at a time, tells how far it is and no longer keeps the list locked meanwhile (user: the save
//                         froze). A file written again since is kept. WaitingTiles for the plan view.
//   2026-12-30 04:48 UTC  User: tile cleanup. Empty .w files can leave with a tile (IsWorld); long lists are added and taken back without searching them each time.
//   2026-12-30 05:31 UTC  Changes and WaitingWorlds: the plan view follows .w files that leave the route.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ORE.Terrain
{
    /// <summary>The files of one 2 km tile, and its map pictures.</summary>
    public static class TileFiles
    {
        static readonly Regex PictureName = new Regex("^[-_][0-9a-f]{8,}_", RegexOptions.IgnoreCase);

        /// <summary>A texture made for one tile (by any program), other than the ones ORE merges paint into.</summary>
        public static bool IsAnyPicture(string texture)
        {
            var name = Path.GetFileName((texture ?? "").Replace('\\', '/'));
            return PictureName.IsMatch(name) && name.IndexOf(TerrainPaintMerge.Mark, StringComparison.OrdinalIgnoreCase) < 0 || ORE.Imagery.ImageryPatches.IsImagery(name);
        }

        static string Folder(string routePath, string name) => Directory.Exists(routePath)
            ? Directory.GetDirectories(routePath).FirstOrDefault(d => string.Equals(Path.GetFileName(d), name, StringComparison.OrdinalIgnoreCase)) : null;

        /// <summary>"tile" matches tile.t and tile_y.raw, not another tile whose name only starts the same way. Backups don't count.</summary>
        static bool BelongsTo(string file, string baseName)
        {
            var name = Path.GetFileName(file);
            if (name.Length <= baseName.Length || !name.StartsWith(baseName, StringComparison.OrdinalIgnoreCase)) return false;
            if (name[baseName.Length] != '.' && name[baseName.Length] != '_') return false;
            return !name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase);
        }

        static IEnumerable<string> In(string folder, string baseName) =>
            folder == null || !Directory.Exists(folder) ? Enumerable.Empty<string>() : Directory.EnumerateFiles(folder).Where(f => BelongsTo(f, baseName));

        /// <summary>TILES: the tile's .t, heights, flags and material map.</summary>
        public static List<string> Terrain(string routePath, int tileX, int tileZ) =>
            In(TerrainTile.FindTilesFolder(routePath), TerrainTile.NameOf(tileX, tileZ)).ToList();

        /// <summary>TERRTEX and its season folders: the pictures made for this tile. merged = also the textures ORE merged paint into.</summary>
        public static List<string> Pictures(string routePath, int tileX, int tileZ, bool merged)
        {
            var folder = Folder(routePath, "TERRTEX");
            if (folder == null) return new List<string>();
            var name = TerrainTile.NameOf(tileX, tileZ);
            return new[] { folder }.Concat(Directory.GetDirectories(folder)).SelectMany(f => In(f, name))
                .Where(f => merged || !Path.GetFileName(f).StartsWith(name + TerrainPaintMerge.Mark, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        static readonly (int X, int Z)[] Round = { (0, 0), (0, 1), (0, -1), (1, 0), (-1, 0), (1, 1), (-1, 1), (1, -1), (-1, -1) };

        /// <summary>The ground texture used most on the tile, else on a tile beside it; null when all of them show map pictures.</summary>
        static TerrainEdits.PatchTexture Ground(MstsTerrainStore store, int tileX, int tileZ)
        {
            foreach (var (dx, dz) in Round)
            {
                var tile = store.Tile(tileX + dx, tileZ + dz);
                if (tile == null) continue;
                var n = tile.PatchCount;
                var most = Enumerable.Range(0, n * n).Select(i => TerrainEdits.Pick(tile, i % n, i / n))
                    .Where(p => !string.IsNullOrEmpty(p.Texture) && !IsAnyPicture(p.Texture))
                    .GroupBy(p => p.Texture, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).FirstOrDefault();
                if (most != null) return most.First();
            }
            return null;
        }

        /// <summary>Puts ground texture on every patch that shows a map picture. Returns the patches changed.</summary>
        public static int ClearPictures(MstsTerrainStore store, MstsTerrainStore.Snapshot undo, TerrainTile tile, Func<string> fallback)
        {
            var n = tile.PatchCount;
            var patches = Enumerable.Range(0, n * n).Where(i => IsAnyPicture(TerrainEdits.Pick(tile, i % n, i / n).Texture)).ToList();
            if (patches.Count == 0) return 0;
            var ground = Ground(store, tile.TileX, tile.TileZ);
            var file = ground == null ? fallback() : null;
            if (ground == null && file == null) throw new InvalidOperationException("the route has no ground texture to put there");
            foreach (var i in patches)
            {
                int px = i % n, pz = i / n;
                if (ground != null) { TerrainEdits.Put(undo, tile, px, pz, ground); continue; }
                TerrainEdits.PutTexture(undo, tile, px, pz, file);
                // The whole texture once per patch, as on a new tile; a map picture spreads over the tile.
                var p = tile.GetPatch(px, pz);
                var m = tile.SampleCount / n;
                p.U0 = 0.0001f; p.V0 = 0.0001f;
                p.DUX = 1f / m; p.DUZ = 0; p.DVX = 0; p.DVZ = 1f / m;
                tile.SetPatch(px, pz, p);
                var shaders = tile.Shaders();
                var shader = shaders[p.ShaderIndex].Clone();
                if (shader.UvCalcs.Count > 1)
                {
                    var c = shader.UvCalcs[1];
                    shader.UvCalcs[1] = (c.A, c.B, c.C, BitConverter.SingleToInt32Bits(ORE.Imagery.ImageryPatches.DetailPerPatch));
                    p.ShaderIndex = tile.UseShader(shader);
                    tile.SetPatch(px, pz, p);
                }
            }
            return patches.Count;
        }
    }

    /// <summary>A file that goes at the next save.</summary>
    public sealed class LeavingFile
    {
        public string Path;
        public int TileX, TileZ;
        /// <summary>The save has deleted it.</summary>
        public bool Gone;
        /// <summary>An empty .w file (Tile cleanup).</summary>
        public bool IsWorld => string.Equals(System.IO.Path.GetExtension(Path), ".w", StringComparison.OrdinalIgnoreCase);
        public bool IsPicture => !IsWorld && !string.Equals(System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(Path)), "TILES", StringComparison.OrdinalIgnoreCase);
    }

    public static class TileFileList
    {
        static readonly object Lock = new object();
        static readonly List<LeavingFile> List = new List<LeavingFile>();
        static readonly HashSet<(int, int)> Removed = new HashSet<(int, int)>();

        /// <summary>A route was opened: nothing waits.</summary>
        public static void Reset()
        {
            lock (Lock) { List.Clear(); Removed.Clear(); }
        }

        /// <summary>The whole tile is out of the route (its files go, or went, with a save).</summary>
        public static bool IsRemoved(int tileX, int tileZ) { lock (Lock) return Removed.Contains((tileX, tileZ)); }
        public static List<(int X, int Z)> RemovedTiles { get { lock (Lock) return Removed.ToList(); } }
        public static void SetRemoved(int tileX, int tileZ, bool removed) { lock (Lock) { if (removed) Removed.Add((tileX, tileZ)); else Removed.Remove((tileX, tileZ)); } }

        /// <summary>Counts every change of the list of waiting files, the save's too.</summary>
        public static int Changes => Volatile.Read(ref changes);
        static int changes;
        /// <summary>Tiles whose .w file goes at the next save.</summary>
        public static HashSet<(int X, int Z)> WaitingWorlds { get { lock (Lock) return new HashSet<(int X, int Z)>(List.Where(f => f.IsWorld).Select(f => (f.TileX, f.TileZ))); } }

        public static int Waiting { get { lock (Lock) return List.Count; } }
        public static bool IsWaiting(int tileX, int tileZ) { lock (Lock) return List.Any(f => f.TileX == tileX && f.TileZ == tileZ); }
        public static List<string> WaitingFiles { get { lock (Lock) return List.Select(f => f.Path).ToList(); } }

        public static void Add(IEnumerable<LeavingFile> files)
        {
            lock (Lock)
            {
                var there = new HashSet<string>(List.Select(x => x.Path), StringComparer.OrdinalIgnoreCase);
                foreach (var f in files)
                    if (there.Add(f.Path)) { f.Gone = false; List.Add(f); }
            }
            Interlocked.Increment(ref changes);
        }

        /// <summary>Undo: the files stay. Returns how many of them a save has deleted already.</summary>
        public static int TakeBack(IEnumerable<LeavingFile> files)
        {
            lock (Lock)
            {
                var back = new HashSet<LeavingFile>(files);
                var waited = new HashSet<LeavingFile>(List.Where(back.Contains));
                List.RemoveAll(waited.Contains);
                Interlocked.Increment(ref changes);
                return back.Count(f => !waited.Contains(f) && f.Gone && !File.Exists(f.Path));
            }
        }

        /// <summary>The tiles with files that wait, for the plan view.</summary>
        public static HashSet<(int X, int Z)> WaitingTiles { get { lock (Lock) return new HashSet<(int X, int Z)>(List.Select(f => (f.TileX, f.TileZ))); } }

        /// <summary>The save: the waiting files that go now. inUse = the route uses the file again, so it stays and no longer waits.</summary>
        public static List<LeavingFile> ToDelete(Func<LeavingFile, bool> inUse)
        {
            List<LeavingFile> all;
            lock (Lock) all = List.ToList();
            var stay = new HashSet<LeavingFile>(all.Where(inUse));
            if (stay.Count > 0) lock (Lock) List.RemoveAll(stay.Contains);
            return all.Where(f => !stay.Contains(f)).ToList();
        }

        /// <summary>Deletes these files, without backups, several at a time. A file that can't be deleted goes on waiting.</summary>
        public static (int Gone, List<string> Problems) Delete(List<LeavingFile> files, Action<int> progress = null)
        {
            int gone = 0, looked = 0;
            var problems = new List<string>();
            var done = new HashSet<LeavingFile>();
            var start = DateTime.UtcNow;
            bool Between(DateTime t) => t >= start && t <= DateTime.UtcNow.AddSeconds(2);
            Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = 4 }, f =>
            {
                try
                {
                    var file = new FileInfo(f.Path);
                    // Written after the save began: it is a new file, not the one that was taken out.
                    if (file.Exists && !Between(file.LastWriteTimeUtc) && !Between(file.CreationTimeUtc))
                    {
                        ORE.Formats.RouteAccess.Demand(f.Path);
                        file.Delete();
                        f.Gone = true;
                        Interlocked.Increment(ref gone);
                    }
                    lock (done) done.Add(f);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { lock (problems) problems.Add(Path.GetFileName(f.Path) + ": " + e.Message); }
                progress?.Invoke(Interlocked.Increment(ref looked));
            });
            lock (Lock) List.RemoveAll(done.Contains);
            Interlocked.Increment(ref changes);
            return (gone, problems);
        }
    }
}
