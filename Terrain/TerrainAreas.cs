// ORE - Other Route Editor
// File: Terrain/TerrainAreas.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-22 20:04 UTC  Created (MSTS guide gaps). Footprint lines so cut and fill fits the ground to a building or platform (G16),
//                         sloping water over tiles (G17), smoothing chosen samples (G20), patch blocks: copy, paste, random
//                         turns, one texture instead of another on the whole route (G21).
//   2026-12-26 03:27 UTC  User: water did not show, its level lay under the ground. WaterBelowGround finds that; FirstWaterLevel gives new water a level
//                         that shows.
//   2026-12-26 03:33 UTC  The first water level goes by the lowest tenth of the ground, so one deep spot does not leave the rest dry.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ORE.Terrain
{
    public static class TerrainAreas
    {
        /// <summary>Lines that cover a flat footprint for PlanCutFill: strips no further apart than the formation is wide.
        /// p = the corner, a and b = its two sides (east, north, up); the ground is wanted at the footprint's own height (y0 is added, for the ballast).</summary>
        public static List<List<TrackCorridor.Point>> Footprint((double X, double Z, float Y) p, (double X, double Z, float Y) a, (double X, double Z, float Y) b, float halfWidth, float y0)
        {
            double Len((double X, double Z, float Y) v) => Math.Sqrt(v.X * v.X + v.Z * v.Z);
            if (Len(b) > Len(a)) (a, b) = (b, a);
            double la = Len(a), lb = Len(b);
            // The strip's edge, not its line, is on the outline.
            double inA = la > 2 * halfWidth ? halfWidth / la : 0.5, inB = lb > 2 * halfWidth ? halfWidth / lb : 0.5;
            var rows = lb > 2 * halfWidth ? Math.Max(2, (int)Math.Ceiling((lb - 2 * halfWidth) / halfWidth) + 1) : 1;
            var lines = new List<List<TrackCorridor.Point>>();
            for (var i = 0; i < rows; i++)
            {
                var v = rows == 1 ? 0.5 : inB + (1 - 2 * inB) * i / (rows - 1);
                TrackCorridor.Point At(double u) => new TrackCorridor.Point(p.X + a.X * u + b.X * v, p.Z + a.Z * u + b.Z * v, (float)(p.Y + a.Y * u + b.Y * v) + y0);
                var u0 = inA; var u1 = Math.Max(1 - inA, inA + 0.001);
                lines.Add(new List<TrackCorridor.Point> { At(u0), At(u1) });
            }
            return lines;
        }

        /// <summary>Each sample gets the mean of itself and its eight neighbours, all read before any is written.</summary>
        public static int Smooth(MstsTerrainStore store, MstsTerrainStore.Snapshot undo, IList<TerrainSampleRef> samples)
        {
            var heights = samples.Select(s =>
            {
                float sum = 0; var n = 0;
                for (var dx = -1; dx <= 1; dx++)
                    for (var dz = -1; dz <= 1; dz++)
                    {
                        var h = store.SampleHeight(s.Tile, s.X + dx, s.Z + dz);
                        if (h.HasValue) { sum += h.Value; n++; }
                    }
                return n > 0 ? sum / n : s.Tile.Height(s.X, s.Z);
            }).ToList();
            for (var i = 0; i < samples.Count; i++) TerrainEdits.SetSample(undo, samples[i].Tile, samples[i].X, samples[i].Z, heights[i]);
            return samples.Count;
        }

        /// <summary>Water of every tile between two places that has water on a patch: the level runs evenly from level a at place a to
        /// level b at place b (flat beyond them). Corners shared by two tiles get the same level.</summary>
        public static List<TerrainTile> SlopeWater(MstsTerrainStore store, MstsTerrainStore.Snapshot undo, (double X, double Z) a, float levelA, (double X, double Z) b, float levelB)
        {
            var changed = new List<TerrainTile>();
            double dx = b.X - a.X, dz = b.Z - a.Z, d2 = dx * dx + dz * dz;
            if (d2 < 1) return changed;
            float Level(double x, double z) => (float)(levelA + (levelB - levelA) * Math.Max(0, Math.Min(1, ((x - a.X) * dx + (z - a.Z) * dz) / d2)));
            int TileOf(double w) => MstsTerrainStore.TileOf(w);
            for (var tx = TileOf(Math.Min(a.X, b.X)); tx <= TileOf(Math.Max(a.X, b.X)); tx++)
                for (var tz = TileOf(Math.Min(a.Z, b.Z)); tz <= TileOf(Math.Max(a.Z, b.Z)); tz++)
                {
                    var t = store.Tile(tx, tz);
                    if (t == null || !HasWater(t)) continue;
                    double w = tx * 2048.0 - 1024, e = w + 2048, s = tz * 2048.0 - 1024, n = s + 2048;
                    TerrainEdits.SetWaterLevels(undo, t, Level(w, s), Level(e, s), Level(e, n), Level(w, n));
                    changed.Add(t);
                }
            return changed;
        }

        /// <summary>How far the water of a tile lies under the ground of all its water patches, so that none of it shows; null when some shows
        /// or the tile has no water.</summary>
        public static float? WaterBelowGround(TerrainTile t)
        {
            var heights = WetGround(t);
            if (heights.Count == 0) return null;
            var ground = heights[0];
            var w = t.WaterLevels() ?? new float[4];
            // As Open Rails reads it: a corner at 0 takes the south-west one.
            var top = w.Max(v => v != 0 ? v : w[0]);
            return top <= ground ? ground - top : (float?)null;
        }

        /// <summary>The ground heights of the water patches of a tile, lowest first.</summary>
        static List<float> WetGround(TerrainTile t)
        {
            var heights = new List<float>();
            var k = t.SampleCount / t.PatchCount;
            for (var px = 0; px < t.PatchCount; px++)
                for (var pz = 0; pz < t.PatchCount; pz++)
                {
                    if (!t.GetPatch(px, pz).Water) continue;
                    for (var x = px * k; x < (px + 1) * k; x++)
                        for (var z = pz * k; z < (pz + 1) * k; z++)
                            heights.Add(t.Height(x, z));
                }
            heights.Sort();
            return heights;
        }

        /// <summary>Water was turned on in a tile that never had a level: the level of a neighbour whose water would show here too, else
        /// half a metre over the lowest tenth of the ground of the water patches (one deep spot does not count). Null when the tile has a level or its water shows.</summary>
        public static float? FirstWaterLevel(MstsTerrainStore store, TerrainTile t)
        {
            if (t.WaterLevels()?.Any(v => v != 0) == true || WaterBelowGround(t) == null) return null;
            var heights = WetGround(t);
            var ground = heights[heights.Count / 10];
            foreach (var (dx, dz) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) })
            {
                var n = store.Tile(t.TileX + dx, t.TileZ + dz);
                if (n == null || !HasWater(n) || WaterBelowGround(n) != null) continue;
                var level = n.WaterLevels()?.Max() ?? 0;
                if (level > ground && level < ground + 10) return level;
            }
            return ground + 0.5f;
        }

        public static bool HasWater(TerrainTile t)
        {
            for (var x = 0; x < t.PatchCount; x++) for (var z = 0; z < t.PatchCount; z++) if (t.GetPatch(x, z).Water) return true;
            return false;
        }

        /// <summary>A copied square of patches: texture, mapping and error bias (not water, holes or heights).</summary>
        public sealed class Block
        {
            public int Size;
            public TerrainEdits.PatchTexture[,] Patches;
            public int Count => Patches.Cast<TerrainEdits.PatchTexture>().Count(p => p?.Shader != null);
        }

        /// <summary>The patch dx east and dz south of a patch, on the next tile when needed (same patch count only).</summary>
        static bool Neighbour(MstsTerrainStore store, TerrainTile tile, int px, int pz, out TerrainTile t, out int x, out int z)
        {
            var n = tile.PatchCount;
            int tx = tile.TileX + (int)Math.Floor(px / (double)n), tz = tile.TileZ - (int)Math.Floor(pz / (double)n);
            x = ((px % n) + n) % n; z = ((pz % n) + n) % n;
            t = tx == tile.TileX && tz == tile.TileZ ? tile : store.Tile(tx, tz);
            return t != null && t.PatchCount == n;
        }

        /// <summary>Copies size x size patches; the given patch is the north-west one.</summary>
        public static Block Copy(MstsTerrainStore store, TerrainTile tile, int px, int pz, int size)
        {
            var block = new Block { Size = size, Patches = new TerrainEdits.PatchTexture[size, size] };
            for (var i = 0; i < size; i++)
                for (var j = 0; j < size; j++)
                    if (Neighbour(store, tile, px + i, pz + j, out var t, out var x, out var z)) block.Patches[i, j] = TerrainEdits.Pick(t, x, z);
            return block;
        }

        public static int Paste(MstsTerrainStore store, MstsTerrainStore.Snapshot undo, TerrainTile tile, int px, int pz, Block block)
        {
            var n = 0;
            for (var i = 0; i < block.Size; i++)
                for (var j = 0; j < block.Size; j++)
                {
                    var p = block.Patches[i, j];
                    if (p?.Shader == null || !Neighbour(store, tile, px + i, pz + j, out var t, out var x, out var z)) continue;
                    TerrainEdits.Put(undo, t, x, z, p);
                    n++;
                }
            return n;
        }

        /// <summary>Each patch turned by 0 to 3 quarter turns, and mirrored or not, by chance: hides the repeats of a texture.</summary>
        public static int Randomize(MstsTerrainStore.Snapshot undo, IEnumerable<(TerrainTile Tile, int PX, int PZ)> patches, Random random)
        {
            var n = 0;
            foreach (var (t, x, z) in patches)
            {
                for (var k = random.Next(4); k > 0; k--) TerrainEdits.Rotate(undo, t, x, z);
                if (random.Next(2) == 1) TerrainEdits.Mirror(undo, t, x, z, false);
                n++;
            }
            return n;
        }

        /// <summary>One texture instead of another (null = instead of any) on every patch of the tiles. Returns the patches changed.</summary>
        public static int ReplaceTexture(MstsTerrainStore store, MstsTerrainStore.Snapshot undo, IEnumerable<(int X, int Z)> tiles, string old, string texture)
        {
            var n = 0;
            foreach (var (tx, tz) in tiles)
            {
                var t = store.Tile(tx, tz);
                if (t == null) continue;
                for (var x = 0; x < t.PatchCount; x++)
                    for (var z = 0; z < t.PatchCount; z++)
                    {
                        var now = TerrainEdits.Pick(t, x, z).Texture;
                        if (old != null && !string.Equals(now, old, StringComparison.OrdinalIgnoreCase) || string.Equals(now, texture, StringComparison.OrdinalIgnoreCase)) continue;
                        TerrainEdits.PutTexture(undo, t, x, z, texture);
                        n++;
                    }
            }
            return n;
        }

        /// <summary>Tiles with terrain that have a .w file, or lie next to one that has.</summary>
        public static List<(int X, int Z)> RouteTiles(string routePath, string tilesFolder)
        {
            var world = Path.Combine(routePath, "WORLD");
            var result = new HashSet<(int, int)>();
            if (!Directory.Exists(world) || !Directory.Exists(tilesFolder)) return result.ToList();
            var names = new HashSet<string>(Directory.EnumerateFiles(tilesFolder, "*.t").Select(Path.GetFileNameWithoutExtension), StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.EnumerateFiles(world, "w*.w"))
                if (ORE.TrackDb.TrackPieces.TileOf(Path.GetFileName(f), out var x, out var z))
                    for (var dx = -1; dx <= 1; dx++)
                        for (var dz = -1; dz <= 1; dz++)
                            if (names.Contains(TerrainTile.NameOf(x + dx, z + dz))) result.Add((x + dx, z + dz));
            return result.OrderBy(t => t.Item1).ThenBy(t => t.Item2).ToList();
        }
    }
}
