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
        /// <summary>One pass along the lines (world x, z north). uid 0 = restore imagery. One snapshot = one undo step.</summary>
        public static PaintResult Along(MstsTerrainStore store, MstsTerrainStore.Snapshot undo, IEnumerable<IList<TrackCorridor.Point>> lines,
            float radius, uint uid, int newSide, PaintBrushType type, double intensity, Random random = null)
        {
            var result = new PaintResult();
            random = random ?? new Random();
            radius = Math.Max(0.25f, radius);
            var corridor = new TrackCorridor(radius);
            foreach (var line in lines)
            {
                if (line == null || line.Count == 0) continue;
                // A place without length (a sign, a sound source) is a line too short to see.
                var first = line[0];
                if (line.All(p => Math.Abs(p.X - first.X) < 0.01 && Math.Abs(p.Z - first.Z) < 0.01))
                    corridor.AddLine(new[] { first, new TrackCorridor.Point(first.X + 0.01, first.Z, first.Y) });
                else
                    corridor.AddLine(line);
            }
            if (corridor.Count == 0) return result;

            // The line pieces that reach each tile.
            var tiles = new Dictionary<(int X, int Z), List<(TrackCorridor.Point A, TrackCorridor.Point B)>>();
            foreach (var s in corridor.All)
                for (var tz = MstsTerrainStore.TileOf(Math.Min(s.A.Z, s.B.Z) - radius); tz <= MstsTerrainStore.TileOf(Math.Max(s.A.Z, s.B.Z) + radius); tz++)
                    for (var tx = MstsTerrainStore.TileOf(Math.Min(s.A.X, s.B.X) - radius); tx <= MstsTerrainStore.TileOf(Math.Max(s.A.X, s.B.X) + radius); tx++)
                    {
                        if (!tiles.TryGetValue((tx, tz), out var list)) tiles[(tx, tz)] = list = new List<(TrackCorridor.Point, TrackCorridor.Point)>();
                        list.Add(s);
                    }

            foreach (var pair in tiles)
            {
                var tile = store.Tile(pair.Key.X, pair.Key.Z);
                if (tile == null) continue;
                if (!MaterialPaint.Prepare(undo, tile, uid, newSide, out var id, out var problem))
                {
                    if (problem != null) result.Problems.Add(problem);
                    continue;
                }
                var side = tile.PmapSide;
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
                            if (tile.PmapIds[i] == id) continue;
                            if (!corridor.Nearest(baseX + (x + 0.5) * texel, wz, out var distance, out _, out _, out _)) continue;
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
