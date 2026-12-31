// ORE - Other Route Editor
// File: Terrain/TerrainPaintPath.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-22 16:52 UTC  New: paint along a path with the material brush.
//   2026-12-22 17:49 UTC  Rewritten. Each texel is painted once per pass from its distance to the path (not from a row of
//                         round dabs), so Solid gives a clean strip with an even edge and Airbrush a soft edge that builds
//                         up by the same amount everywhere, whatever the brush size. Works over tile edges. PaintLines finds
//                         the TDB / RDB vector nearest a ground point, by ground distance, with no limit on its length.
//   2026-12-29 18:18 UTC  User: Line, one straight strip between two places for the line tool, with round or cut off ends; Solid or Airbrush.
//   2026-12-31 14:31 UTC  Along: a material for each line piece (uids), for textures turned with the line.
//   2026-12-31 15:04 UTC  Along takes the whole TurnPlan: on a patch without room for a turn the nearest one is painted.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using ORE.TrackDb;

namespace ORE.Terrain
{
    /// <summary>Paints a material along lines on the ground.</summary>
    public static class TerrainPaintPath
    {
        /// <summary>Is a place within r of the line from the origin to (dx, dz)? With flat ends nothing beyond them counts. distance = to the line.</summary>
        public static bool OnLine(double x, double z, double dx, double dz, double r, bool flatEnds, out double distance)
        {
            var length = Math.Sqrt(dx * dx + dz * dz);
            var along = length <= 0 ? 0 : (x * dx + z * dz) / length;
            distance = length <= 0 ? Math.Sqrt(x * x + z * z) : Math.Abs(x * dz - z * dx) / length;
            var beyond = Math.Max(-along, along - length);
            if (beyond > 0)
            {
                if (flatEnds) return false;
                distance = Math.Sqrt(distance * distance + beyond * beyond);
            }
            return distance <= r;
        }

        /// <summary>One straight strip between two places (world x, z north), painted in one pass; uid 0 = restore imagery. Airbrush: the intensity is
        /// the cover at the centre line, soft to the edge. One snapshot = one undo step. Locked track is not painted.</summary>
        public static PaintResult Line(MstsTerrainStore store, MstsTerrainStore.Snapshot undo, (double X, double Z) a, (double X, double Z) b, float radius, uint uid, int newSide,
            PaintBrushType type, double intensity, bool flatEnds, TrackCorridor locked = null, Random random = null)
        {
            var result = new PaintResult();
            random = random ?? new Random();
            var r = (double)Math.Max(0.25f, radius);
            double dx = b.X - a.X, dz = b.Z - a.Z;
            // The stretch of the line that a row (or a tile) between two z values can be near: how far east and west it goes there.
            (double West, double East)? Reach(double south, double north)
            {
                double t0 = 0, t1 = 1;
                if (Math.Abs(dz) < 1e-9) { if (a.Z < south - r || a.Z > north + r) return null; }
                else
                {
                    double p = (south - r - a.Z) / dz, q = (north + r - a.Z) / dz;
                    t0 = Math.Max(0, Math.Min(p, q)); t1 = Math.Min(1, Math.Max(p, q));
                    if (t0 > t1) return null;
                }
                double x0 = a.X + t0 * dx, x1 = a.X + t1 * dx;
                return (Math.Min(x0, x1) - r, Math.Max(x0, x1) + r);
            }
            for (var tz = MstsTerrainStore.TileOf(Math.Min(a.Z, b.Z) - r); tz <= MstsTerrainStore.TileOf(Math.Max(a.Z, b.Z) + r); tz++)
            {
                double baseZ = MstsTerrainStore.WorldZ(tz, 1024f);
                var over = Reach(baseZ - TerrainTile.TileSize, baseZ);
                if (over == null) continue;
                for (var tx = MstsTerrainStore.TileOf(over.Value.West); tx <= MstsTerrainStore.TileOf(over.Value.East); tx++)
                {
                    var tile = store.Tile(tx, tz);
                    if (tile == null) continue;
                    if (!MaterialPaint.Prepare(undo, tile, uid, newSide, out var id, out var problem))
                    {
                        if (problem != null) result.Problems.Add(problem);
                        continue;
                    }
                    var side = tile.PmapSide;
                    double texel = TerrainTile.TileSize / side, baseX = MstsTerrainStore.WorldX(tx, -1024f);
                    var z0 = Math.Max(0, (int)Math.Floor((baseZ - Math.Max(a.Z, b.Z) - r) / texel));
                    var z1 = Math.Min(side - 1, (int)Math.Ceiling((baseZ - Math.Min(a.Z, b.Z) + r) / texel));
                    var count = 0;
                    for (var z = z0; z <= z1; z++)
                    {
                        var wz = baseZ - (z + 0.5) * texel;
                        var row = Reach(wz, wz);
                        if (row == null) continue;
                        var x0 = Math.Max(0, (int)Math.Floor((row.Value.West - baseX) / texel));
                        var x1 = Math.Min(side - 1, (int)Math.Ceiling((row.Value.East - baseX) / texel));
                        for (var x = x0; x <= x1; x++)
                        {
                            var i = z * side + x;
                            if (tile.PmapIds[i] == id) continue;
                            var wx = baseX + (x + 0.5) * texel;
                            if (!OnLine(wx - a.X, wz - a.Z, dx, dz, r, flatEnds, out var distance)) continue;
                            if (type == PaintBrushType.Airbrush && random.NextDouble() >= MaterialPaint.Coverage(type, distance, r, intensity)) continue;
                            if (locked != null && locked.Contains(wx, wz, locked.MaxReach)) continue;
                            tile.PmapIds[i] = id;
                            count++;
                        }
                    }
                    if (count > 0) { tile.PDirty = true; result.Texels += count; result.Tiles.Add((tx, tz)); }
                }
            }
            return result;
        }

        /// <summary>The lines as a corridor, with the turn of every line piece in it (turns: TurnPlan.Turns; null = none).</summary>
        internal static TrackCorridor Corridor(IEnumerable<IList<TrackCorridor.Point>> lines, float radius, IList<int[]> turns, int none, out List<int> pieces)
        {
            var corridor = new TrackCorridor(radius);
            pieces = new List<int>();
            var number = -1;
            foreach (var line in lines)
            {
                number++;
                if (line == null || line.Count == 0) continue;
                // A place without length (a sign, a sound source) is a line too short to see.
                var first = line[0];
                if (line.All(p => Math.Abs(p.X - first.X) < 0.01 && Math.Abs(p.Z - first.Z) < 0.01))
                {
                    corridor.AddLine(new[] { first, new TrackCorridor.Point(first.X + 0.01, first.Z, first.Y) });
                    pieces.Add(turns == null ? none : turns[number][0]);
                }
                else
                    for (var i = 0; i + 1 < line.Count; i++)
                    {
                        corridor.AddLine(new[] { line[i], line[i + 1] });
                        while (pieces.Count < corridor.Count) pieces.Add(turns == null ? none : turns[number][i]);
                    }
            }
            return corridor;
        }

        /// <summary>The line pieces that reach each tile.</summary>
        internal static Dictionary<(int X, int Z), List<(TrackCorridor.Point A, TrackCorridor.Point B)>> TilesOf(TrackCorridor corridor, float radius)
        {
            var tiles = new Dictionary<(int X, int Z), List<(TrackCorridor.Point A, TrackCorridor.Point B)>>();
            foreach (var s in corridor.All)
                for (var tz = MstsTerrainStore.TileOf(Math.Min(s.A.Z, s.B.Z) - radius); tz <= MstsTerrainStore.TileOf(Math.Max(s.A.Z, s.B.Z) + radius); tz++)
                    for (var tx = MstsTerrainStore.TileOf(Math.Min(s.A.X, s.B.X) - radius); tx <= MstsTerrainStore.TileOf(Math.Max(s.A.X, s.B.X) + radius); tx++)
                    {
                        if (!tiles.TryGetValue((tx, tz), out var list)) tiles[(tx, tz)] = list = new List<(TrackCorridor.Point, TrackCorridor.Point)>();
                        list.Add(s);
                    }
            return tiles;
        }

        /// <summary>One pass along the lines (world x, z north). uid 0 = restore imagery. One snapshot = one undo step.</summary>
        /// <param name="plan">When given (from TurnPlan.Fit): the turn of each line piece on each patch, painted with the material uidOf has for it.</param>
        public static PaintResult Along(MstsTerrainStore store, MstsTerrainStore.Snapshot undo, IEnumerable<IList<TrackCorridor.Point>> lines,
            float radius, uint uid, int newSide, PaintBrushType type, double intensity, Random random = null, TurnPlan plan = null, IReadOnlyDictionary<int, uint> uidOf = null)
        {
            var result = new PaintResult();
            random = random ?? new Random();
            radius = Math.Max(0.25f, radius);
            var corridor = Corridor(lines, radius, plan?.Turns, 0, out var pieces);
            if (corridor.Count == 0) return result;

            foreach (var pair in TilesOf(corridor, radius))
            {
                var tile = store.Tile(pair.Key.X, pair.Key.Z);
                if (tile == null) continue;
                var idOf = new Dictionary<int, byte>();   // by turn
                HashSet<int> turns = null;
                if (plan != null && !plan.OnTile.TryGetValue(pair.Key, out turns)) continue;
                foreach (var turn in turns ?? new HashSet<int> { 0 })
                    if (MaterialPaint.Prepare(undo, tile, plan == null ? uid : uidOf[turn], newSide, out var its, out var problem)) idOf[turn] = its;
                    else if (problem != null) result.Problems.Add(problem);
                if (idOf.Count == 0) continue;
                int side = tile.PmapSide, patch = side / tile.PatchCount;
                double texel = TerrainTile.TileSize / side;
                double baseX = MstsTerrainStore.WorldX(pair.Key.X, -1024f), baseZ = MstsTerrainStore.WorldZ(pair.Key.Z, 1024f);
                var seen = new BitArray(side * side);     // each texel is looked at once, however many line pieces pass it
                var count = 0;
                foreach (var (a, b) in pair.Value)
                {
                    var x0 = Math.Max(0, (int)Math.Floor((Math.Min(a.X, b.X) - radius - baseX) / texel));
                    var x1 = Math.Min(side - 1, (int)Math.Ceiling((Math.Max(a.X, b.X) + radius - baseX) / texel));
                    var z0 = Math.Max(0, (int)Math.Floor((baseZ - Math.Max(a.Z, b.Z) - radius) / texel));
                    var z1 = Math.Min(side - 1, (int)Math.Ceiling((baseZ - Math.Min(a.Z, b.Z) + radius) / texel));
                    for (var z = z0; z <= z1; z++)
                    {
                        var wz = baseZ - (z + 0.5) * texel;
                        for (var x = x0; x <= x1; x++)
                        {
                            var i = z * side + x;
                            if (seen[i]) continue;
                            seen[i] = true;
                            if (plan == null && tile.PmapIds[i] == idOf[0]) continue;
                            if (!corridor.Nearest(baseX + (x + 0.5) * texel, wz, out var distance, out _, out _, out _, out var piece)) continue;
                            var turn = pieces[piece];
                            if (plan != null && plan.Swaps.TryGetValue((pair.Key.X, pair.Key.Z, x / patch, z / patch), out var swap) && swap.TryGetValue(turn, out var other)) turn = other;
                            if (!idOf.TryGetValue(turn, out var id) || tile.PmapIds[i] == id) continue;
                            if (type == PaintBrushType.Airbrush && random.NextDouble() >= MaterialPaint.Coverage(type, distance, radius, intensity)) continue;
                            tile.PmapIds[i] = id;
                            count++;
                        }
                    }
                }
                if (count > 0) { tile.PDirty = true; result.Texels += count; result.Tiles.Add(pair.Key); }
            }
            return result;
        }
    }

    /// <summary>Track and road database vectors as lines to paint along.</summary>
    public static class PaintLines
    {
        /// <summary>The whole vector as one line, a point at least every step metres.</summary>
        public static List<TrackCorridor.Point> OfNode(TdbNode node, TsectionCatalog catalog, float step)
        {
            var points = new List<TrackCorridor.Point>();
            foreach (var section in node.Sections)
                points.AddRange(OfSection(section.Start, catalog.Section(section.SectionIndex), step));
            return points;
        }

        public static List<TrackCorridor.Point> OfSection(TrackPose start, SectionGeom geom, float step)
        {
            var points = new List<TrackCorridor.Point>();
            if (geom == null) return points;
            var steps = Math.Max(1, (int)Math.Ceiling(geom.Length / Math.Max(0.5f, step)));
            // A curve also needs a point every 4 degrees, whatever the brush size.
            if (geom.IsCurve) steps = Math.Max(steps, (int)Math.Ceiling(Math.Abs(geom.AngleDegrees) / 4));
            for (var i = 0; i <= steps; i++)
            {
                var pose = TrackGeometry.Advance(start, geom, geom.Length * i / steps);
                points.Add(new TrackCorridor.Point(pose.TileX * 2048.0 + pose.P.X, pose.TileZ * 2048.0 + pose.P.Z, pose.P.Y));
            }
            return points;
        }

        /// <summary>The vector whose line passes nearest a ground point within maxDistance metres (ground distance), or null.</summary>
        public static (TdbNode Node, double Distance)? Nearest(TdbModel model, TsectionCatalog catalog, double x, double z, double maxDistance)
        {
            if (model == null || catalog == null) return null;
            (TdbNode, double)? best = null;
            var limit = maxDistance;
            foreach (var node in model.AllNodes)
            {
                if (node.Kind != TdbNodeKind.Vector) continue;
                foreach (var section in node.Sections)
                {
                    var geom = catalog.Section(section.SectionIndex);
                    if (geom == null) continue;
                    double sx = section.Start.TileX * 2048.0 + section.Start.P.X - x, sz = section.Start.TileZ * 2048.0 + section.Start.P.Z - z;
                    if (Math.Sqrt(sx * sx + sz * sz) > geom.Length + limit) continue;
                    var points = OfSection(section.Start, geom, 10f);
                    for (var i = 0; i + 1 < points.Count; i++)
                    {
                        var d = Distance(points[i], points[i + 1], x, z);
                        if (d <= limit) { limit = d; best = (node, d); }
                    }
                }
            }
            return best;
        }

        static double Distance(TrackCorridor.Point a, TrackCorridor.Point b, double x, double z)
        {
            double dx = b.X - a.X, dz = b.Z - a.Z, l2 = dx * dx + dz * dz;
            var t = l2 <= 0 ? 0 : Math.Max(0, Math.Min(1, ((x - a.X) * dx + (z - a.Z) * dz) / l2));
            double ex = a.X + t * dx - x, ez = a.Z + t * dz - z;
            return Math.Sqrt(ex * ex + ez * ez);
        }

        public static double Length(IList<TrackCorridor.Point> line)
        {
            double sum = 0;
            for (var i = 0; i + 1 < line.Count; i++) sum += Math.Sqrt(Math.Pow(line[i + 1].X - line[i].X, 2) + Math.Pow(line[i + 1].Z - line[i].Z, 2));
            return sum;
        }
    }
}
