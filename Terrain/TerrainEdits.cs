// ORE - Other Route Editor
// File: Terrain/TerrainEdits.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-21 16:40 UTC  Created (P5 terrain, build steps 2-7). The terrain edits, all working on MstsTerrainStore and
//                         recording every tile they touch in an undo Snapshot (one snapshot = one undo step):
//                         height brush (raise, lower, raise to limit, set height, flatten, smooth; linear / smooth / flat
//                         falloff; track lock; "Keep 8 m heights" on finer grids), cut and fill to track (formation width,
//                         separate cut and fill slopes as H:V, reach with steepening past it, ballast depth; whole piece
//                         over tile edges) and terrain to track, holes (nearest corner of the clicked triangle, the
//                         triangles it hides for the preview, restore all), water (patch flags + corner levels), patch
//                         texture operations (put, rotate, mirror, tiling, error bias), grid resample (8 / 4 / 2 / 1 m,
//                         planar fill from the old triangles) and new tiles (blended from neighbour edges, TD index).
//   2026-12-21 16:43 UTC  Cut and fill split into PlanCutFill (preview: before / after per sample, steepened flag) and
//   2026-12-22 02:45 UTC  Cut and fill formation covers the formation strip plus half a sample cell diagonal (no patchy
//                         formation on the 8 m grid); status warns when the grid is coarser than the formation.
//                         ApplyCutFill (F again or Apply).
//   2026-12-25 01:59 UTC  Painting over imagery without microtex uses the tile's detail texture again.
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-26 03:32 UTC  User: water on or off for every patch of a tile (SetTileWater).
//   2026-12-31 14:11 UTC  User: the ballast depth may be negative: the ground lies above the rail.
//   2026-12-31 14:31 UTC  TrackCorridor.Nearest also tells which line piece it was.
//   2026-12-31 21:15 UTC  User: cut and fill inside the brush. TrackCorridor.Inside, the part of a line that lies in a circle.

using System;
using System.Collections.Generic;
using System.Linq;

namespace ORE.Terrain
{
    public enum BrushMode { Raise, Lower, RaiseToLimit, SetHeight, Flatten, Smooth }
    public enum BrushFalloff { Smooth, Linear, Flat }

    public sealed class BrushSettings
    {
        public BrushMode Mode = BrushMode.Raise;
        public BrushFalloff Falloff = BrushFalloff.Smooth;
        /// <summary>Brush radius, metres.</summary>
        public float Radius = 20f;
        /// <summary>Metres per dab for raise / lower; 0..1 strength for set height, flatten and smooth (values above 1 count as 1).</summary>
        public float Intensity = 0.5f;
        /// <summary>Set height target, metres.</summary>
        public float Target;
        /// <summary>On a grid finer than 8 m, leave the samples that sit on the 8 m grid alone.</summary>
        public bool Keep8mHeights;
        /// <summary>Track lock: samples within this corridor are never changed (null = off).</summary>
        public TrackCorridor Lock;

        public float Weight(double distance)
        {
            if (distance > Radius) return 0f;
            var t = Radius <= 0 ? 0 : distance / Radius;
            switch (Falloff)
            {
                case BrushFalloff.Flat: return 1f;
                case BrushFalloff.Linear: return (float)(1 - t);
                default: return (float)(0.5 * (1 + Math.Cos(Math.PI * t)));
            }
        }
    }

    /// <summary>One brush stroke: the heights at its start fix the flatten / raise-to-limit targets.</summary>
    public sealed class BrushStroke
    {
        public readonly BrushSettings Settings;
        public readonly MstsTerrainStore.Snapshot Undo;
        public float StartHeight = float.NaN;
        public int Changed;
        public BrushStroke(MstsTerrainStore store, BrushSettings settings) { Settings = settings; Undo = new MstsTerrainStore.Snapshot(store); }
    }

    /// <summary>A track corridor: centre line points with rail heights, searched through a coarse grid.</summary>
    public sealed class TrackCorridor
    {
        public struct Point { public double X, Z; public float Y; public Point(double x, double z, float y) { X = x; Z = z; Y = y; } }

        readonly List<(Point A, Point B)> Segments = new List<(Point, Point)>();
        readonly Dictionary<(int, int), List<int>> Grid = new Dictionary<(int, int), List<int>>();
        const double Cell = 32;
        public double MaxReach { get; private set; }

        public TrackCorridor(double maxReach) { MaxReach = maxReach; }

        public int Count => Segments.Count;
        public IEnumerable<(Point A, Point B)> All => Segments;

        public void AddLine(IList<Point> points)
        {
            for (var i = 0; i + 1 < points.Count; i++)
            {
                var a = points[i]; var b = points[i + 1];
                if (Math.Abs(a.X - b.X) < 1e-6 && Math.Abs(a.Z - b.Z) < 1e-6) continue;
                var index = Segments.Count;
                Segments.Add((a, b));
                int x0 = Key(Math.Min(a.X, b.X) - MaxReach), x1 = Key(Math.Max(a.X, b.X) + MaxReach);
                int z0 = Key(Math.Min(a.Z, b.Z) - MaxReach), z1 = Key(Math.Max(a.Z, b.Z) + MaxReach);
                for (var z = z0; z <= z1; z++)
                    for (var x = x0; x <= x1; x++)
                    {
                        if (!Grid.TryGetValue((x, z), out var list)) Grid[(x, z)] = list = new List<int>();
                        list.Add(index);
                    }
            }
        }

        /// <summary>The parts of a line inside a circle. Where the circle cuts the line, a part ends short of it by back metres (the formation
        /// goes on that far past the end of a line); something of every part is kept.</summary>
        public static List<List<Point>> Inside(IList<Point> line, double cx, double cz, double radius, double back)
        {
            var parts = new List<(List<Point> Points, bool CutStart, bool CutEnd)>();
            List<Point> part = null;
            var cutStart = false;
            for (var i = 0; i + 1 < line.Count; i++)
            {
                Point a = line[i], b = line[i + 1];
                double dx = b.X - a.X, dz = b.Z - a.Z, fx = a.X - cx, fz = a.Z - cz;
                double qa = dx * dx + dz * dz, qb = fx * dx + fz * dz, qc = fx * fx + fz * fz - radius * radius;
                if (qa < 1e-12) continue;
                var root = qb * qb - qa * qc;
                var from = root < 0 ? 1 : (-qb - Math.Sqrt(root)) / qa;
                var to = root < 0 ? 0 : (-qb + Math.Sqrt(root)) / qa;
                double t0 = Math.Max(0, from), t1 = Math.Min(1, to);
                if (t0 >= t1)
                {
                    if (part != null) parts.Add((part, cutStart, true));
                    part = null;
                    continue;
                }
                if (part == null) { part = new List<Point> { Between(a, b, t0) }; cutStart = t0 > 0 || i > 0; }
                part.Add(Between(a, b, t1));
                if (t1 < 1) { parts.Add((part, cutStart, true)); part = null; }
            }
            if (part != null) parts.Add((part, cutStart, false));
            return parts.Select(p =>
            {
                double length = 0;
                for (var i = 0; i + 1 < p.Points.Count; i++) length += Length(p.Points[i], p.Points[i + 1]);
                var ends = (p.CutStart ? 1 : 0) + (p.CutEnd ? 1 : 0);
                var off = ends == 0 ? 0 : Math.Min(back, Math.Max(0, length - 0.1) / ends);
                return Cut(p.Points, p.CutStart ? off : 0, length - (p.CutEnd ? off : 0));
            }).Where(p => p.Count > 1).ToList();
        }

        static Point Between(Point a, Point b, double t) => new Point(a.X + t * (b.X - a.X), a.Z + t * (b.Z - a.Z), (float)(a.Y + t * (b.Y - a.Y)));
        static double Length(Point a, Point b) => Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Z - a.Z) * (b.Z - a.Z));

        static List<Point> Cut(List<Point> points, double from, double to)
        {
            var made = new List<Point>();
            double at = 0;
            for (var i = 0; i + 1 < points.Count; i++)
            {
                var length = Length(points[i], points[i + 1]);
                double t0 = length <= 0 ? 0 : Math.Max(0, (from - at) / length), t1 = length <= 0 ? 0 : Math.Min(1, (to - at) / length);
                if (t0 < t1)
                {
                    if (made.Count == 0) made.Add(Between(points[i], points[i + 1], t0));
                    made.Add(Between(points[i], points[i + 1], t1));
                }
                at += length;
            }
            return made;
        }

        static int Key(double v) => (int)Math.Floor(v / Cell);

        /// <summary>Nearest centre line point: distance, rail height there, the point and the unit direction away from the line.</summary>
        public bool Nearest(double x, double z, out double distance, out float railY, out double px, out double pz) => Nearest(x, z, out distance, out railY, out px, out pz, out _);

        /// <param name="piece">The line piece, counted in the order of All; -1 = none.</param>
        public bool Nearest(double x, double z, out double distance, out float railY, out double px, out double pz, out int piece)
        {
            piece = -1;
            distance = double.MaxValue; railY = 0; px = pz = 0;
            if (!Grid.TryGetValue((Key(x), Key(z)), out var list)) return false;
            foreach (var i in list)
            {
                var (a, b) = Segments[i];
                double dx = b.X - a.X, dz = b.Z - a.Z;
                var t = ((x - a.X) * dx + (z - a.Z) * dz) / (dx * dx + dz * dz);
                t = Math.Max(0, Math.Min(1, t));
                double cx = a.X + t * dx, cz = a.Z + t * dz;
                var d = Math.Sqrt((x - cx) * (x - cx) + (z - cz) * (z - cz));
                if (d < distance) { distance = d; railY = (float)(a.Y + t * (b.Y - a.Y)); px = cx; pz = cz; piece = i; }
            }
            return distance <= MaxReach;
        }

        public bool Contains(double x, double z, double halfWidth) => Nearest(x, z, out var d, out _, out _, out _) && d <= halfWidth;

        public (double MinX, double MinZ, double MaxX, double MaxZ) Bounds()
        {
            var pts = Segments.SelectMany(s => new[] { s.A, s.B }).ToList();
            return (pts.Min(p => p.X) - MaxReach, pts.Min(p => p.Z) - MaxReach, pts.Max(p => p.X) + MaxReach, pts.Max(p => p.Z) + MaxReach);
        }
    }

    public sealed class CutFillSettings
    {
        /// <summary>Formation half width each side of the centre line, metres.</summary>
        public float FormationHalfWidth = 3f;
        /// <summary>Cut slope as H:V (1 = 1:1).</summary>
        public float CutSlope = 1f;
        /// <summary>Fill slope as H:V (1.5 = 1.5:1).</summary>
        public float FillSlope = 1.5f;
        /// <summary>Furthest distance from the centre line that is changed, metres.</summary>
        public float Reach = 40f;
        /// <summary>Ballast depth: the formation sits this far below the rail top, metres; negative = above it.</summary>
        public float Ballast = 0.5f;
        /// <summary>Largest ballast depth, below or above the rail, metres.</summary>
        public const float BallastLimit = 3f;
        /// <summary>Only set the formation (terrain to track): no slopes.</summary>
        public bool FormationOnly;
    }

    public sealed class CutFillResult
    {
        public int Cut, Filled, Formation, Steepened, Locked;
        public float MaxCut, MaxFill;
        /// <summary>Largest sample spacing used by the planned samples (m); a spacing wider than the formation makes it patchy.</summary>
        public float GridSize;
        public float FormationHalfWidth;
        public HashSet<(int, int)> Tiles = new HashSet<(int, int)>();
        /// <summary>Every sample the edit changes: before and after heights (the preview draws these).</summary>
        public List<(TerrainSampleRef S, float Before, float After, bool Steep)> Planned = new List<(TerrainSampleRef, float, float, bool)>();
        public bool Applied;
        public int Changed => Cut + Filled + Formation;
        public override string ToString()
        {
            var s = $"{Changed} samples changed on {Tiles.Count} tile(s): {Formation} formation, {Cut} cut (deepest {MaxCut:0.0} m), {Filled} filled (highest {MaxFill:0.0} m).";
            if (Steepened > 0) s += $" {Steepened} samples steepened to meet the ground at the reach.";
            if (GridSize > 0 && GridSize > 2 * FormationHalfWidth)
                s += $" The {GridSize:0} m grid is coarser than the formation ({2 * FormationHalfWidth:0} m wide): use a 2 m grid (Tools > Terrain grid) for a clean formation.";
            return s;
        }
    }

    public static class TerrainEdits
    {
        // ================================================================ height brush

        /// <summary>One brush dab at world (cx, cz). Returns the samples changed.</summary>
        public static int Brush(MstsTerrainStore store, BrushStroke stroke, double cx, double cz)
        {
            var b = stroke.Settings;
            if (float.IsNaN(stroke.StartHeight)) stroke.StartHeight = store.Elevation(cx, cz) ?? 0f;
            var refs = store.Samples(cx - b.Radius, cz - b.Radius, cx + b.Radius, cz + b.Radius).ToList();
            var changes = new List<(TerrainSampleRef S, float H)>();
            var strength = Math.Min(1f, Math.Max(0f, b.Intensity));
            foreach (var s in refs)
            {
                var d = Math.Sqrt((s.WX - cx) * (s.WX - cx) + (s.WZ - cz) * (s.WZ - cz));
                var w = b.Weight(d);
                if (w <= 0) continue;
                if (b.Lock != null && b.Lock.Contains(s.WX, s.WZ, b.Lock.MaxReach)) continue;
                if (b.Keep8mHeights && OnCoarseGrid(s.Tile, s.X, s.Z)) continue;
                var h = s.Tile.Height(s.X, s.Z);
                float n;
                switch (b.Mode)
                {
                    case BrushMode.Raise: n = h + b.Intensity * w; break;
                    case BrushMode.Lower: n = h - b.Intensity * w; break;
                    case BrushMode.RaiseToLimit:
                        var limit = stroke.StartHeight + b.Intensity;
                        n = h >= limit ? h : Math.Min(limit, h + b.Intensity * w);
                        break;
                    case BrushMode.SetHeight: n = h + (b.Target - h) * w * strength; break;
                    case BrushMode.Flatten: n = h + (stroke.StartHeight - h) * w * strength; break;
                    default:
                        float sum = 0; var count = 0;
                        for (var dz = -1; dz <= 1; dz++)
                            for (var dx = -1; dx <= 1; dx++)
                            {
                                var v = store.SampleHeight(s.Tile, s.X + dx, s.Z + dz);
                                if (v.HasValue) { sum += v.Value; count++; }
                            }
                        n = h + (sum / count - h) * w * strength;
                        break;
                }
                if (Math.Abs(n - h) >= s.Tile.Scale * 0.5f) changes.Add((s, n));
            }
            foreach (var (s, h) in changes)
            {
                stroke.Undo.Keep(s.Tile);
                s.Tile.SetHeight(s.X, s.Z, h);
            }
            stroke.Changed += changes.Count;
            return changes.Count;
        }

        static bool OnCoarseGrid(TerrainTile tile, int x, int z)
        {
            if (tile.SampleSize >= 8f) return false;
            var step = (int)Math.Round(8f / tile.SampleSize);
            return x % step == 0 && z % step == 0;
        }

        /// <summary>Samples mode: sets one sample.</summary>
        public static void SetSample(MstsTerrainStore.Snapshot undo, TerrainTile tile, int x, int z, float height)
        {
            undo.Keep(tile);
            tile.SetHeight(x, z, height);
        }

        /// <summary>The sample nearest a world point.</summary>
        public static bool NearestSample(MstsTerrainStore store, double wx, double wz, out TerrainSampleRef sample)
        {
            sample = default;
            var tx = MstsTerrainStore.TileOf(wx);
            var tz = MstsTerrainStore.TileOf(wz);
            var tile = store.Tile(tx, tz);
            if (tile == null) return false;
            var n = tile.SampleCount;
            var sx = (int)Math.Round((MstsTerrainStore.LocalOf(wx, tx) + 1024f) / tile.SampleSize);
            var sz = (int)Math.Round((1024f - MstsTerrainStore.LocalOf(wz, tz)) / tile.SampleSize);
            sx = Math.Max(0, Math.Min(n - 1, sx));
            sz = Math.Max(0, Math.Min(n - 1, sz));
            tile.SampleLocal(sx, sz, out var lx, out var lz);
            sample = new TerrainSampleRef { Tile = tile, X = sx, Z = sz, WX = MstsTerrainStore.WorldX(tx, lx), WZ = MstsTerrainStore.WorldZ(tz, lz) };
            return true;
        }

        // ================================================================ cut and fill

        /// <summary>Cut and fill (or terrain to track) along every line of the corridor. Heights are worked out from the
        /// ground as it was before the edit, then written, so the result does not depend on the order of the samples.</summary>
        public static CutFillResult CutFill(MstsTerrainStore store, MstsTerrainStore.Snapshot undo, TrackCorridor track, CutFillSettings c, TrackCorridor locked = null)
        {
            var plan = PlanCutFill(store, track, c, locked);
            ApplyCutFill(undo, plan);
            return plan;
        }

        /// <summary>Writes a planned cut and fill (preview accepted).</summary>
        public static void ApplyCutFill(MstsTerrainStore.Snapshot undo, CutFillResult plan)
        {
            if (plan.Applied) return;
            foreach (var (s, _, h, _) in plan.Planned)
            {
                undo.Keep(s.Tile);
                s.Tile.SetHeight(s.X, s.Z, h);
                plan.Tiles.Add((s.Tile.TileX, s.Tile.TileZ));
            }
            plan.Applied = true;
        }

        /// <summary>Works out a cut and fill without changing anything.</summary>
        public static CutFillResult PlanCutFill(MstsTerrainStore store, TrackCorridor track, CutFillSettings c, TrackCorridor locked = null)
        {
            var result = new CutFillResult();
            if (track.Count == 0) return result;
            var W = c.FormationHalfWidth;
            var R = c.FormationOnly ? W : Math.Max(c.Reach, W + 0.5f);
            result.FormationHalfWidth = W;
            var (minX, minZ, maxX, maxZ) = track.Bounds();
            foreach (var s in store.Samples(minX, minZ, maxX, maxZ))
            {
                var steep = false;
                if (!track.Nearest(s.WX, s.WZ, out var d, out var railY, out var px, out var pz) || d > R) continue;
                // A sample counts as formation when it lies within the formation strip plus half a cell diagonal, so a
                // coarse grid lowers every cell the strip touches (not only the samples that happen to sit within W).
                var cover = (float)(s.Tile.SampleSize * 0.7071);
                result.GridSize = Math.Max(result.GridSize, (float)s.Tile.SampleSize);
                var inFormation = d <= W + cover;
                if (locked != null && locked.Contains(s.WX, s.WZ, locked.MaxReach)) { result.Locked++; continue; }
                var g = s.Tile.Height(s.X, s.Z);
                var f = railY - c.Ballast;
                float n;
                if (inFormation)
                {
                    n = f;
                    if (Math.Abs(n - g) < 0.01f) continue;
                    result.Formation++;
                }
                else
                {
                    var run = (float)(d - W);
                    var span = R - W;
                    // Ground at the reach along the same line away from the track.
                    double ux = (s.WX - px) / d, uz = (s.WZ - pz) / d;
                    var gR = store.Elevation(px + ux * R, pz + uz * R) ?? g;
                    if (g >= f)
                    {
                        var target = f + run / c.CutSlope;
                        var meetsAtReach = f + span / c.CutSlope >= gR;
                        if (!meetsAtReach) { target = f + (gR - f) * run / span; }
                        n = Math.Min(g, target);
                        if (g - n < 0.01f) continue;
                        if (!meetsAtReach) { result.Steepened++; steep = true; }
                        result.Cut++;
                        result.MaxCut = Math.Max(result.MaxCut, g - n);
                    }
                    else
                    {
                        var target = f - run / c.FillSlope;
                        var meetsAtReach = f - span / c.FillSlope <= gR;
                        if (!meetsAtReach) { target = f + (gR - f) * run / span; }
                        n = Math.Max(g, target);
                        if (n - g < 0.01f) continue;
                        if (!meetsAtReach) { result.Steepened++; steep = true; }
                        result.Filled++;
                        result.MaxFill = Math.Max(result.MaxFill, n - g);
                    }
                }
                if (inFormation && n < g) result.MaxCut = Math.Max(result.MaxCut, g - n);
                if (inFormation && n > g) result.MaxFill = Math.Max(result.MaxFill, n - g);
                result.Planned.Add((s, g, n, steep));
                result.Tiles.Add((s.Tile.TileX, s.Tile.TileZ));
            }
            return result;
        }

        // ================================================================ holes

        /// <summary>The cell triangles of ORTS (Terrain.cs GetIndexBuffer) as sample corners.</summary>
        public static IEnumerable<(int X, int Z)[]> CellTriangles(int ux, int uz)
        {
            if ((ux & 1) == (uz & 1))
            {
                yield return new[] { (ux, uz), (ux + 1, uz + 1), (ux, uz + 1) };
                yield return new[] { (ux, uz), (ux + 1, uz), (ux + 1, uz + 1) };
            }
            else
            {
                yield return new[] { (ux + 1, uz), (ux + 1, uz + 1), (ux, uz + 1) };
                yield return new[] { (ux, uz), (ux + 1, uz), (ux, uz + 1) };
            }
        }

        /// <summary>The triangle under a world point and the corner of it nearest the point (the sample a hole flags).</summary>
        public static bool HoleCorner(MstsTerrainStore store, double wx, double wz, out TerrainTile tile, out int sx, out int sz, out (int X, int Z)[] triangle)
        {
            tile = null; sx = sz = 0; triangle = null;
            var tx = MstsTerrainStore.TileOf(wx);
            var tz = MstsTerrainStore.TileOf(wz);
            tile = store.Tile(tx, tz);
            if (tile == null) return false;
            var x = (MstsTerrainStore.LocalOf(wx, tx) + 1024f) / tile.SampleSize;
            var z = (1024f - MstsTerrainStore.LocalOf(wz, tz)) / tile.SampleSize;
            int ux = (int)Math.Floor(x), uz = (int)Math.Floor(z);
            float fx = x - ux, fz = z - uz;
            var tris = CellTriangles(ux, uz).ToList();
            bool first;
            if ((ux & 1) == (uz & 1)) first = fz >= fx;     // nw-se-sw is below the NW-SE diagonal
            else first = fx + fz >= 1;                     // ne-se-sw is past the NE-SW diagonal
            triangle = first ? tris[0] : tris[1];
            var best = double.MaxValue;
            var n = tile.SampleCount;
            foreach (var (cx, cz) in triangle)
            {
                var d = (cx - x) * (cx - x) + (cz - z) * (cz - z);
                if (d < best) { best = d; sx = Math.Min(n - 1, cx); sz = Math.Min(n - 1, cz); }
            }
            return true;
        }

        /// <summary>Every triangle that flagging (sx, sz) hides: the preview shows these.</summary>
        public static List<(int X, int Z)[]> TrianglesHiddenBy(int sx, int sz)
        {
            var list = new List<(int X, int Z)[]>();
            for (var uz = sz - 1; uz <= sz; uz++)
                for (var ux = sx - 1; ux <= sx; ux++)
                    foreach (var t in CellTriangles(ux, uz))
                        if (t.Any(p => p.X == sx && p.Z == sz)) list.Add(t);
            return list;
        }

        public static void SetHole(MstsTerrainStore.Snapshot undo, TerrainTile tile, int sx, int sz, bool hidden)
        {
            if (tile.IsHidden(sx, sz) == hidden) return;
            undo.Keep(tile);
            tile.SetHidden(sx, sz, hidden);
        }

        public static int RestoreAllHoles(MstsTerrainStore.Snapshot undo, TerrainTile tile)
        {
            var n = tile.SampleCount;
            var count = 0;
            if (tile.Flags == null) return 0;
            for (var z = 0; z < n; z++)
                for (var x = 0; x < n; x++)
                    if (tile.IsHidden(x, z)) { if (count == 0) undo.Keep(tile); tile.SetHidden(x, z, false); count++; }
            return count;
        }

        // ================================================================ water

        public static void SetPatchWater(MstsTerrainStore.Snapshot undo, TerrainTile tile, int px, int pz, bool water)
        {
            var p = tile.GetPatch(px, pz);
            if (p.Water == water) return;
            undo.Keep(tile);
            p.Water = water;
            tile.SetPatch(px, pz, p);
        }

        /// <summary>Water on or off for every patch of the tile. Returns how many patches changed.</summary>
        public static int SetTileWater(MstsTerrainStore.Snapshot undo, TerrainTile tile, bool water)
        {
            var changed = 0;
            for (var px = 0; px < tile.PatchCount; px++)
                for (var pz = 0; pz < tile.PatchCount; pz++)
                {
                    if (tile.GetPatch(px, pz).Water != water) changed++;
                    SetPatchWater(undo, tile, px, pz, water);
                }
            return changed;
        }

        public static void SetWaterLevels(MstsTerrainStore.Snapshot undo, TerrainTile tile, float sw, float se, float ne, float nw)
        {
            undo.Keep(tile);
            tile.SetWaterLevels(sw, se, ne, nw);
        }

        // ================================================================ patch textures

        /// <summary>Patch (px east, pz south) under a world point.</summary>
        public static bool PatchAt(MstsTerrainStore store, double wx, double wz, out TerrainTile tile, out int px, out int pz)
        {
            px = pz = 0;
            var tx = MstsTerrainStore.TileOf(wx);
            var tz = MstsTerrainStore.TileOf(wz);
            tile = store.Tile(tx, tz);
            if (tile == null) return false;
            var size = TerrainTile.TileSize / tile.PatchCount;
            px = Math.Max(0, Math.Min(tile.PatchCount - 1, (int)Math.Floor((MstsTerrainStore.LocalOf(wx, tx) + 1024f) / size)));
            pz = Math.Max(0, Math.Min(tile.PatchCount - 1, (int)Math.Floor((1024f - MstsTerrainStore.LocalOf(wz, tz)) / size)));
            return true;
        }

        /// <summary>What Pick takes from a patch and Put lays on another.</summary>
        public sealed class PatchTexture
        {
            public TerrainShader Shader;
            public TerrainPatch Patch;
            public string Texture => Shader?.MainTexture;
        }

        public static PatchTexture Pick(TerrainTile tile, int px, int pz)
        {
            var p = tile.GetPatch(px, pz);
            var shaders = tile.Shaders();
            return new PatchTexture { Patch = p, Shader = p.ShaderIndex >= 0 && p.ShaderIndex < shaders.Count ? shaders[p.ShaderIndex].Clone() : null };
        }

        /// <summary>Puts a picked texture (shader and its uv mapping) on a patch; the patch keeps its place and water flags.</summary>
        public static void Put(MstsTerrainStore.Snapshot undo, TerrainTile tile, int px, int pz, PatchTexture picked, bool withMapping = true)
        {
            if (picked?.Shader == null) return;
            undo.Keep(tile);
            var index = tile.UseShader(picked.Shader);
            var p = tile.GetPatch(px, pz);
            p.ShaderIndex = index;
            if (withMapping)
            {
                p.U0 = picked.Patch.U0; p.V0 = picked.Patch.V0;
                p.DUX = picked.Patch.DUX; p.DUZ = picked.Patch.DUZ; p.DVX = picked.Patch.DVX; p.DVZ = picked.Patch.DVZ;
            }
            tile.SetPatch(px, pz, p);
        }

        /// <summary>Puts a texture file on a patch, with the first shader of the tile as the pattern (detail texture kept).</summary>
        public static void PutTexture(MstsTerrainStore.Snapshot undo, TerrainTile tile, int px, int pz, string textureFile)
        {
            var shaders = tile.Shaders();
            var p = tile.GetPatch(px, pz);
            var pattern = (p.ShaderIndex >= 0 && p.ShaderIndex < shaders.Count ? shaders[p.ShaderIndex] : shaders.FirstOrDefault())?.Clone()
                ?? new TerrainShader { Name = "DetailTerrain", TexSlots = { ("", 1, 0), ("microtex.ace", 1, 1) }, UvCalcs = { (1, 0, 0, 0), (1, 0, 0, 0) } };
            if (pattern.TexSlots.Count == 0) pattern.TexSlots.Add((textureFile, 1, 0));
            else pattern.TexSlots[0] = (textureFile, pattern.TexSlots[0].A, pattern.TexSlots[0].B);
            // Imagery laid without microtex: a ground texture painted over it gets its detail texture back.
            if (pattern.HasFlatDetail) pattern.TexSlots[1] = (tile.DetailTexture(), pattern.TexSlots[1].A, pattern.TexSlots[1].B);
            Put(undo, tile, px, pz, new PatchTexture { Shader = pattern, Patch = p }, withMapping: false);
        }

        static int SamplesPerPatch(TerrainTile tile) => tile.SampleCount / tile.PatchCount;

        /// <summary>Turns the texture a quarter turn on the patch.</summary>
        public static void Rotate(MstsTerrainStore.Snapshot undo, TerrainTile tile, int px, int pz)
        {
            undo.Keep(tile);
            var p = tile.GetPatch(px, pz);
            var m = SamplesPerPatch(tile);
            float w = p.DUX, b = p.DUZ, c = p.DVX, h = p.DVZ;
            p.U0 += m * b; p.V0 += m * h;
            p.DUX = -b; p.DUZ = w; p.DVX = -h; p.DVZ = c;
            tile.SetPatch(px, pz, p);
        }

        /// <summary>Mirrors the texture east-west (x) or north-south (y).</summary>
        public static void Mirror(MstsTerrainStore.Snapshot undo, TerrainTile tile, int px, int pz, bool northSouth)
        {
            undo.Keep(tile);
            var p = tile.GetPatch(px, pz);
            var m = SamplesPerPatch(tile);
            if (!northSouth) { p.U0 += m * p.DUX; p.DUX = -p.DUX; p.V0 += m * p.DVX; p.DVX = -p.DVX; }
            else { p.U0 += m * p.DUZ; p.DUZ = -p.DUZ; p.V0 += m * p.DVZ; p.DVZ = -p.DVZ; }
            tile.SetPatch(px, pz, p);
        }

        /// <summary>Repeats the texture this many times across the patch (relative to once across).</summary>
        public static void SetTiling(MstsTerrainStore.Snapshot undo, TerrainTile tile, int px, int pz, float repeats)
        {
            if (repeats <= 0) return;
            undo.Keep(tile);
            var p = tile.GetPatch(px, pz);
            var m = SamplesPerPatch(tile);
            var now = Math.Max(Math.Sqrt(p.DUX * p.DUX + p.DUZ * p.DUZ), Math.Sqrt(p.DVX * p.DVX + p.DVZ * p.DVZ)) * m;
            if (now <= 0) return;
            var k = (float)(repeats / now);
            p.DUX *= k; p.DUZ *= k; p.DVX *= k; p.DVZ *= k;
            tile.SetPatch(px, pz, p);
        }

        /// <summary>The current repeats across the patch.</summary>
        public static float Tiling(TerrainTile tile, int px, int pz)
        {
            var p = tile.GetPatch(px, pz);
            return (float)(Math.Max(Math.Sqrt(p.DUX * p.DUX + p.DUZ * p.DUZ), Math.Sqrt(p.DVX * p.DVX + p.DVZ * p.DVZ)) * SamplesPerPatch(tile));
        }

        public static void SetErrorBias(MstsTerrainStore.Snapshot undo, TerrainTile tile, int px, int pz, float bias)
        {
            undo.Keep(tile);
            var p = tile.GetPatch(px, pz);
            p.ErrorBias = bias;
            tile.SetPatch(px, pz, p);
        }

        public static void SetPatchHidden(MstsTerrainStore.Snapshot undo, TerrainTile tile, int px, int pz, bool hidden)
        {
            undo.Keep(tile);
            var p = tile.GetPatch(px, pz);
            p.Hidden = hidden;
            tile.SetPatch(px, pz, p);
        }

        // ================================================================ grid resample

        /// <summary>Resamples a tile to a new sample spacing (8, 4, 2 or 1 m). Finer samples are filled planar from the old
        /// triangles, so the ground keeps its shape; coarser picks the matching samples. Holes follow the nearest old sample.
        /// Patch uv steps are scaled so textures stay the same size.</summary>
        public static string Resample(MstsTerrainStore store, MstsTerrainStore.Snapshot undo, TerrainTile tile, float newSize)
        {
            var oldSize = tile.SampleSize;
            var oldCount = tile.SampleCount;
            var newCount = (int)Math.Round(TerrainTile.TileSize / newSize);
            if (newCount == oldCount) return "The tile already has " + newSize + " m samples.";
            if (newCount % tile.PatchCount != 0 || newCount < tile.PatchCount) return "A " + newSize + " m grid does not divide into " + tile.PatchCount + " patches.";
            if (newCount / tile.PatchCount > 180) return "A " + newSize + " m grid gives more than 180 samples per patch (Open Rails' 16-bit index limit).";
            undo.Keep(tile);
            var raw = new ushort[newCount * newCount];
            var heights = new float[newCount * newCount];
            byte[] flags = null;
            float lo = float.MaxValue, hi = float.MinValue;
            for (var z = 0; z < newCount; z++)
                for (var x = 0; x < newCount; x++)
                {
                    var lx = -1024f + x * newSize;
                    var lz = 1024f - z * newSize;
                    var h = store.Elevation(MstsTerrainStore.WorldX(tile.TileX, lx), MstsTerrainStore.WorldZ(tile.TileZ, lz)) ?? tile.Floor;
                    heights[z * newCount + x] = h;
                    lo = Math.Min(lo, h); hi = Math.Max(hi, h);
                    if (tile.Flags != null)
                    {
                        var ox = Math.Min(oldCount - 1, (int)Math.Round(x * newSize / oldSize));
                        var oz = Math.Min(oldCount - 1, (int)Math.Round(z * newSize / oldSize));
                        if (tile.IsHidden(ox, oz)) (flags = flags ?? new byte[newCount * newCount])[z * newCount + x] = 0x04;
                    }
                }
            tile.ChangeGrid(newCount, newSize, raw, flags);
            tile.Reencode(lo, hi);
            for (var i = 0; i < raw.Length; i++)
                tile.Raw[i] = (ushort)Math.Max(0, Math.Min(ushort.MaxValue, Math.Round((heights[i] - (double)tile.Floor) / tile.Scale)));
            var k = (float)oldCount / newCount;
            for (var pz = 0; pz < tile.PatchCount; pz++)
                for (var px = 0; px < tile.PatchCount; px++)
                {
                    var p = tile.GetPatch(px, pz);
                    p.DUX *= k; p.DUZ *= k; p.DVX *= k; p.DVZ *= k;
                    tile.SetPatch(px, pz, p);
                }
            return $"Tile resampled from {oldSize:0.##} m to {newSize:0.##} m ({oldCount} -> {newCount} samples a side).";
        }

        // ================================================================ new tiles

        /// <summary>Makes a tile where there is none. Its .t follows a neighbour (shaders, patch layout) with CreateLike's
        /// patch mapping; heights blend the neighbours' facing edges (flat at the neighbour average when only one side
        /// has a neighbour, flat at 0 m with none). The TD index is updated. Saved with Ctrl+S.</summary>
        public static TerrainTile NewTile(MstsTerrainStore store, MstsTerrainStore.Snapshot undo, int tileX, int tileZ, float sampleSize = 8f)
        {
            if (store.Tile(tileX, tileZ) != null) return null;
            var north = store.Tile(tileX, tileZ + 1);
            var south = store.Tile(tileX, tileZ - 1);
            var east = store.Tile(tileX + 1, tileZ);
            var west = store.Tile(tileX - 1, tileZ);
            var pattern = north ?? south ?? east ?? west ?? store.LoadedTiles.FirstOrDefault() ?? store.AnyTile();
            if (pattern == null) throw new InvalidOperationException("The route has no terrain tile to copy the layout from.");
            var n = (int)Math.Round(TerrainTile.TileSize / sampleSize);

            // Edge heights along the new tile's sides, from the neighbours (world positions), or null.
            float? Edge(TerrainTile t, double wx, double wz) => t == null ? (float?)null : store.Elevation(wx, wz);
            var heights = new float[n * n];
            var baseX = MstsTerrainStore.WorldX(tileX, -1024f);
            var baseZ = MstsTerrainStore.WorldZ(tileZ, 1024f);
            var known = new List<float>();
            float?[] nEdge = new float?[n], sEdge = new float?[n], eEdge = new float?[n], wEdge = new float?[n];
            for (var i = 0; i < n; i++)
            {
                nEdge[i] = Edge(north, baseX + i * sampleSize, baseZ + 0.01);
                sEdge[i] = Edge(south, baseX + i * sampleSize, baseZ - TerrainTile.TileSize - 0.01);
                wEdge[i] = Edge(west, baseX - 0.01, baseZ - i * sampleSize);
                eEdge[i] = Edge(east, baseX + TerrainTile.TileSize + 0.01, baseZ - i * sampleSize);
                foreach (var v in new[] { nEdge[i], sEdge[i], wEdge[i], eEdge[i] }) if (v.HasValue) known.Add(v.Value);
            }
            var flat = known.Count > 0 ? known.Average() : 0f;
            for (var z = 0; z < n; z++)
                for (var x = 0; x < n; x++)
                {
                    // Inverse distance blend of the four edges.
                    double sum = 0, wsum = 0;
                    void Add(float? v, double dist) { if (!v.HasValue) return; var w = 1.0 / Math.Max(0.5, dist); w *= w; sum += v.Value * w; wsum += w; }
                    Add(nEdge[x], z + 1);
                    Add(sEdge[x], n - z);
                    Add(wEdge[z], x + 1);
                    Add(eEdge[z], n - x);
                    heights[z * n + x] = wsum > 0 ? (float)(sum / wsum) : flat;
                }

            var tile = TerrainTile.CreateLike(pattern, tileX, tileZ, n, sampleSize, store.TilesFolder);
            var lo = heights.Min(); var hi = heights.Max();
            tile.Reencode(lo, hi);
            for (var i = 0; i < heights.Length; i++)
                tile.Raw[i] = (ushort)Math.Max(0, Math.Min(ushort.MaxValue, Math.Round((heights[i] - (double)tile.Floor) / tile.Scale)));
            store.AddNew(tile);
            undo.KeepCreated(tileX, tileZ);
            return tile;
        }
    }
}
