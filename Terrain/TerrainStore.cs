// ORE - Other Route Editor
// File: Terrain/TerrainStore.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-21 16:30 UTC  Created (P5 terrain, build step 1 / 4). ITerrainStore and its MSTS implementation: the route's
//                         terrain tiles loaded on demand (tiles off the view too, for cut and fill), heights in world terms
//                         (ORTS's triangle rule, reading across into the next tile at the far edges as Tiles.cs does),
//                         sample walks over a world rectangle, per-tile undo snapshots and Save of every changed tile plus
//                         TD\td_idx.dat. World coordinates: x = tileX * 2048 + local x, z = tileZ * 2048 + local z (MSTS, z
//                         north); sample (sx, sz) of a tile sits at local (-1024 + sx * size, 1024 - sz * size).
//   2026-12-21 16:44 UTC  Snapshot.CreatedKeys / Empty (redo of new tiles, skipping empty strokes).
//   2026-12-21 16:44 UTC  AnyTile: a route tile to copy the layout from when a new tile has no loaded neighbour.
//   2026-12-22 21:19 UTC  Save merges the material paint into the terrain textures (TerrainPaintMerge).
//   2026-12-23 18:42 UTC  User: the quad tree follows the tile files on every save when Settings > Use quad tree is ticked.
//   2026-12-27 14:03 UTC  User: undo data on disk instead of in memory. A snapshot keeps the tiles through UndoStore.
//   2026-12-30 04:48 UTC  LookAgain: a tile that was taken out unread is read again when it is asked for (undo of Tile cleanup).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace ORE.Terrain
{
    /// <summary>One terrain sample found by a world walk.</summary>
    public struct TerrainSampleRef
    {
        public TerrainTile Tile;
        public int X, Z;
        public double WX, WZ;
    }

    public interface ITerrainStore
    {
        string RoutePath { get; }
        TerrainTile Tile(int tileX, int tileZ);
        IEnumerable<TerrainTile> LoadedTiles { get; }
        float? Elevation(double wx, double wz);
        IEnumerable<TerrainSampleRef> Samples(double minX, double minZ, double maxX, double maxZ);
        TdIndex Index { get; }
        void AddNew(TerrainTile tile);
        List<string> Save(string stamp = null);
        bool Dirty { get; }
    }

    public sealed class MstsTerrainStore : ITerrainStore
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public string RoutePath { get; }
        public string TilesFolder { get; }
        readonly Dictionary<(int, int), TerrainTile> Tiles = new Dictionary<(int, int), TerrainTile>();
        readonly HashSet<(int, int)> Missing = new HashSet<(int, int)>();
        TdIndex index;
        public readonly List<string> Problems = new List<string>();

        /// <summary>Paint merged into the terrain textures: tiles read here show their original patch textures.</summary>
        public readonly TerrainPaintMerge Merge;

        public MstsTerrainStore(string routePath)
        {
            RoutePath = routePath;
            TilesFolder = TerrainTile.FindTilesFolder(routePath);
            Merge = new TerrainPaintMerge(routePath);
        }

        public TdIndex Index => index ?? (index = TdIndex.Load(RoutePath));
        public IEnumerable<TerrainTile> LoadedTiles { get { lock (Tiles) return Tiles.Values.ToList(); } }
        public bool Dirty => LoadedTiles.Any(t => t.Dirty || t.IsNew);

        public static double WorldX(int tileX, float localX) => tileX * (double)TerrainTile.TileSize + localX;
        public static double WorldZ(int tileZ, float localZ) => tileZ * (double)TerrainTile.TileSize + localZ;
        public static int TileOf(double w) => (int)Math.Floor((w + 1024) / TerrainTile.TileSize);
        public static float LocalOf(double w, int tile) => (float)(w - tile * (double)TerrainTile.TileSize);

        public TerrainTile Tile(int tileX, int tileZ)
        {
            lock (Tiles)
            {
                if (Tiles.TryGetValue((tileX, tileZ), out var t)) return t;
                if (Missing.Contains((tileX, tileZ))) return null;
                try
                {
                    if (!TerrainTile.Exists(TilesFolder, tileX, tileZ)) { Missing.Add((tileX, tileZ)); return null; }
                    t = TerrainTile.Load(TilesFolder, tileX, tileZ);
                    Merge.Unmerge(t);
                    Tiles[(tileX, tileZ)] = t;
                    return t;
                }
                catch (Exception e)
                {
                    Problems.Add(TerrainTile.NameOf(tileX, tileZ) + ": " + e.Message);
                    Missing.Add((tileX, tileZ));
                    return null;
                }
            }
        }

        public void AddNew(TerrainTile tile)
        {
            lock (Tiles)
            {
                Tiles[(tile.TileX, tile.TileZ)] = tile;
                Missing.Remove((tile.TileX, tile.TileZ));
            }
        }

        /// <summary>Any terrain tile of the route (the pattern for a new tile when none is loaded); null when there is none.</summary>
        public TerrainTile AnyTile()
        {
            if (!Directory.Exists(TilesFolder)) return null;
            foreach (var f in Directory.EnumerateFiles(TilesFolder, "*.t"))
                if (TerrainTile.TryParseName(f, out var x, out var z) && Tile(x, z) != null) return Tile(x, z);
            return null;
        }

        /// <summary>Forget a tile (undo of a new tile).</summary>
        public void Remove(int tileX, int tileZ)
        {
            lock (Tiles) { Tiles.Remove((tileX, tileZ)); Missing.Add((tileX, tileZ)); }
        }

        /// <summary>The tile's files are there again: it is read when it is asked for.</summary>
        public void LookAgain(int tileX, int tileZ) { lock (Tiles) Missing.Remove((tileX, tileZ)); }

        /// <summary>The tile when it is in memory already; nothing is read.</summary>
        public TerrainTile Loaded(int tileX, int tileZ) { lock (Tiles) return Tiles.TryGetValue((tileX, tileZ), out var t) ? t : null; }

        /// <summary>Sample height with ORTS's edge rule: past the last row / column the neighbour tile is read.</summary>
        public float? SampleHeight(TerrainTile tile, int sx, int sz)
        {
            var n = tile.SampleCount;
            if (sx >= 0 && sx < n && sz >= 0 && sz < n) return tile.Height(sx, sz);
            tile.SampleLocal(sx, sz, out var lx, out var lz);
            var wx = WorldX(tile.TileX, lx);
            var wz = WorldZ(tile.TileZ, lz);
            var tx = TileOf(wx);
            var tz = TileOf(wz - 0.001);
            var other = Tile(tx, tz);
            if (other == null) return tile.Height(Math.Max(0, Math.Min(n - 1, sx)), Math.Max(0, Math.Min(n - 1, sz)));
            var ox = (int)Math.Round((LocalOf(wx, tx) + 1024f) / other.SampleSize);
            var oz = (int)Math.Round((1024f - LocalOf(wz, tz)) / other.SampleSize);
            return other.Height(Math.Max(0, Math.Min(other.SampleCount - 1, ox)), Math.Max(0, Math.Min(other.SampleCount - 1, oz)));
        }

        /// <summary>Ground height at a world point (ORTS Tiles.GetElevation triangles); null where there is no tile.</summary>
        public float? Elevation(double wx, double wz)
        {
            var tx = TileOf(wx);
            var tz = TileOf(wz);
            var tile = Tile(tx, tz);
            if (tile == null) return null;
            var x = (LocalOf(wx, tx) + 1024f) / tile.SampleSize;
            var z = (1024f - LocalOf(wz, tz)) / tile.SampleSize;
            var ux = (int)Math.Floor(x);
            var uz = (int)Math.Floor(z);
            float H(int a, int b) => SampleHeight(tile, a, b) ?? 0f;
            var nw = H(ux, uz); var ne = H(ux + 1, uz); var sw = H(ux, uz + 1); var se = H(ux + 1, uz + 1);
            float fx = x - ux, fz = z - uz;
            if ((ux & 1) == (uz & 1))
            {
                if (fx > fz) return nw + (ne - nw) * fx + (se - ne) * fz;
                return nw + (se - sw) * fx + (sw - nw) * fz;
            }
            if (fx + fz < 1) return nw + (ne - nw) * fx + (sw - nw) * fz;
            return se + (sw - se) * (1 - fx) + (ne - se) * (1 - fz);
        }

        /// <summary>Every sample of every loaded / existing tile inside a world rectangle (each world point once).</summary>
        public IEnumerable<TerrainSampleRef> Samples(double minX, double minZ, double maxX, double maxZ)
        {
            for (var tz = TileOf(minZ); tz <= TileOf(maxZ); tz++)
                for (var tx = TileOf(minX); tx <= TileOf(maxX); tx++)
                {
                    var tile = Tile(tx, tz);
                    if (tile == null) continue;
                    var n = tile.SampleCount;
                    var size = tile.SampleSize;
                    var baseX = WorldX(tx, -1024f);
                    var baseZ = WorldZ(tz, 1024f);
                    var x0 = Math.Max(0, (int)Math.Ceiling((minX - baseX) / size));
                    var x1 = Math.Min(n - 1, (int)Math.Floor((maxX - baseX) / size));
                    var z0 = Math.Max(0, (int)Math.Ceiling((baseZ - maxZ) / size));
                    var z1 = Math.Min(n - 1, (int)Math.Floor((baseZ - minZ) / size));
                    for (var sz = z0; sz <= z1; sz++)
                        for (var sx = x0; sx <= x1; sx++)
                            yield return new TerrainSampleRef { Tile = tile, X = sx, Z = sz, WX = baseX + sx * size, WZ = baseZ - sz * size };
                }
        }

        /// <summary>Writes every changed tile and the quadtree index. Returns the backups made.</summary>
        public List<string> Save(string stamp = null)
        {
            stamp = stamp ?? DateTime.Now.ToString("yyyyMMdd-HHmm", Inv);
            var backups = new List<string>();
            var changed = LoadedTiles.Where(t => t.Dirty || t.IsNew).ToList();
            Merge.BeginSave();
            foreach (var t in changed) Merge.Prepare(t);
            var list = Merge.SaveList(stamp);
            if (list != null) backups.Add(list);
            foreach (var t in changed)
                backups.AddRange(t.Save(stamp, x => Merge.Point(x, false)));
            index = null; // read again when asked for
            try { backups.AddRange(TdIndex.Keep(RoutePath, stamp).Backups); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Problems.Add("TD: " + e.Message); } // the tiles are saved
            return backups;
        }

        // ---------------------------------------------------------------- undo

        /// <summary>Copies of tiles before an edit; Restore puts them back (one undo step).</summary>
        public sealed class Snapshot
        {
            readonly MstsTerrainStore Store;
            readonly Dictionary<(int, int), TerrainTile.Kept> Before = new Dictionary<(int, int), TerrainTile.Kept>();
            readonly HashSet<(int, int)> Created = new HashSet<(int, int)>();
            public Snapshot(MstsTerrainStore store) { Store = store; }
            public void Keep(TerrainTile tile)
            {
                if (tile.IsNew && !Before.ContainsKey((tile.TileX, tile.TileZ))) { Created.Add((tile.TileX, tile.TileZ)); return; }
                if (!Before.ContainsKey((tile.TileX, tile.TileZ))) Before[(tile.TileX, tile.TileZ)] = new TerrainTile.Kept(tile);
            }
            public void KeepCreated(int tileX, int tileZ) => Created.Add((tileX, tileZ));
            public IEnumerable<(int, int)> CreatedKeys => Created;
            public bool Empty => Before.Count == 0 && Created.Count == 0;
            public IEnumerable<(int, int)> Tiles => Before.Keys.Concat(Created);
            public Snapshot TakeAfter()
            {
                var after = new Snapshot(Store);
                foreach (var key in Before.Keys) { var t = Store.Tile(key.Item1, key.Item2); if (t != null) after.Before[key] = new TerrainTile.Kept(t); }
                return after;
            }
            public void Restore()
            {
                foreach (var kv in Before)
                {
                    var tile = Store.Tile(kv.Key.Item1, kv.Key.Item2);
                    if (tile != null) kv.Value.Restore(tile);
                }
                foreach (var c in Created) Store.Remove(c.Item1, c.Item2);
            }
        }
    }
}
