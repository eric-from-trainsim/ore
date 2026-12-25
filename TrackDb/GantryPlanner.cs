// ORE - Other Route Editor
// File: TrackDb/GantryPlanner.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-22 18:15 UTC  Created (user, 12-22: gantries on the selected track, a tile or all tiles). Works out where
//                         gantries go, with no window or viewer code: every Separation metres along each track, the
//                         tracks alongside (within 20 degrees and 3 m of height, no more than TrackGap apart) are found
//                         on a line square to the track; the shape is chosen by their width (outer tracks + 5 m, so
//                         about 5, 10, 15, 20 m for 1 to 4 tracks) and centred over them. A track already covered by a
//                         gantry within 0.6 of the separation gets no second one, so runs can be repeated or joined up.
//   2026-12-22 21:13 UTC  User (12-22): gantries are not placed on existing track or road. The legs (read from the shape near rail
//                         height) stay 1.6 m from every track centre line and 2.5 m from every road path of the RDB, and the beam out of
//                         bridges up to 8 m above the rails. A blocked gantry moves along the track by up to 0.35 of the separation,
//                         else its place is left out (LeftOut, Moved).

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using ORE.Formats;

namespace ORE.TrackDb
{
    /// <summary>How single-track gantries stand.</summary>
    public enum GantrySingles
    {
        /// <summary>gantry.dat Style: 2 = pairs, 1 = one.</summary>
        AsFile,
        One,
        Pairs,
        /// <summary>One, its pole on the outside of curves; on straight track it stays on the side of the last curve.</summary>
        OutsideOfCurves,
    }

    public struct PlannedGantry
    {
        public string FileName;
        /// <summary>Place of the shape's origin; heading in AY (radians), level.</summary>
        public TrackPose Pose;
        /// <summary>Number of tracks it stands over, and their width as compared with gantry.dat.</summary>
        public int Tracks;
        public float Width;
    }

    /// <summary>A gantry already standing: place, heading and half the width it covers.</summary>
    public struct StandingGantry
    {
        public TrackPose Pose;
        public float HalfWidth;
    }

    /// <summary>Where a leg stands, or how far the whole shape reaches: metres right of and ahead of the shape's origin,
    /// as it faces.</summary>
    public struct GantryFoot
    {
        public float Left, Right, Back, Front;

        /// <summary>The legs of a shape (triangles in XNA axes, three points each), found between 1 m below and 3.5 m above
        /// the rails, and its whole width at the same places along the track. Null when nothing comes that low.</summary>
        public static (List<GantryFoot> Legs, GantryFoot Beam)? Of(IList<Vector3> triangles, float height)
        {
            if (triangles == null || triangles.Count < 3) return null;
            float low = GantryPlanner.LegLow - height, high = GantryPlanner.LegHigh - height;
            var pieces = new List<GantryFoot>();
            for (var i = 0; i + 2 < triangles.Count; i += 3)
            {
                var part = Clip(Clip(new List<Vector3> { triangles[i], triangles[i + 1], triangles[i + 2] }, low, 1), high, -1);
                if (part.Count > 0)
                    pieces.Add(new GantryFoot { Left = part.Min(p => p.X), Right = part.Max(p => p.X), Back = part.Min(p => -p.Z), Front = part.Max(p => -p.Z) });
            }
            if (pieces.Count == 0) return null;
            var legs = new List<GantryFoot>();
            foreach (var p in pieces.OrderBy(p => p.Left))
            {
                if (legs.Count == 0 || p.Left > legs[legs.Count - 1].Right + 0.5f) { legs.Add(p); continue; }
                var leg = legs[legs.Count - 1];
                legs[legs.Count - 1] = new GantryFoot { Left = leg.Left, Right = Math.Max(leg.Right, p.Right), Back = Math.Min(leg.Back, p.Back), Front = Math.Max(leg.Front, p.Front) };
            }
            return (legs, new GantryFoot { Left = triangles.Min(p => p.X), Right = triangles.Max(p => p.X), Back = legs.Min(l => l.Back), Front = legs.Max(l => l.Front) });
        }

        /// <summary>The part of a flat outline above (sign 1) or below (-1) a height.</summary>
        static List<Vector3> Clip(List<Vector3> outline, float y, int sign)
        {
            var result = new List<Vector3>();
            for (var i = 0; i < outline.Count; i++)
            {
                Vector3 a = outline[i], b = outline[(i + 1) % outline.Count];
                float da = (a.Y - y) * sign, db = (b.Y - y) * sign;
                if (da >= 0) result.Add(a);
                if (da * db < 0) result.Add(Vector3.Lerp(a, b, da / (da - db)));
            }
            return result;
        }
    }

    public sealed class GantryPlanner
    {
        /// <summary>Legs stay this far from the centre line of any track, and of any road path (metres).</summary>
        public const float TrackClear = 1.6f, RoadClear = 2.5f;
        /// <summary>Heights above the rails: legs are looked for between Low and High, the beam reaches up to BeamHigh.</summary>
        public const float LegLow = -1f, LegHigh = 3.5f, BeamHigh = 8f;
        /// <summary>How far a gantry may move along the track to get clear, as a part of the separation.</summary>
        const float SlideShare = 0.35f, SlideStep = 1f, LineStep = 6f;
        struct Line { public double X, Z, X2, Z2; public float Y, Clear; }
        readonly List<Line> Lines = new List<Line>();
        readonly Dictionary<(int, int), List<int>> LineGrid = new Dictionary<(int, int), List<int>>();
        readonly List<NodePath> RoadPaths = new List<NodePath>();

        /// <summary>Places of the last Plan that got no gantry, because a leg would stand on track or road anywhere near.</summary>
        public int LeftOut { get; private set; }
        /// <summary>Places of the last Plan where the gantry moved along the track to get clear.</summary>
        public int Moved { get; private set; }

        /// <summary>Tracks further apart than this are not covered by one gantry, metres.</summary>
        public const float TrackGap = 7.5f;
        /// <summary>Added to the distance between the outer track centres.</summary>
        public const float SideRoom = 5f;
        const float Step = 1.5f, Reach = 45f, LevelGap = 3f, Cell = 24f;
        static readonly float AngleLimit = MathHelper.ToRadians(20);

        struct Sample { public int Path; public float Along; public double X, Z; public float Y, Heading; }

        readonly List<NodePath> Paths = new List<NodePath>();
        readonly List<Sample> Samples = new List<Sample>();
        readonly Dictionary<(int, int), List<int>> Grid = new Dictionary<(int, int), List<int>>();

        /// <summary>Copies what it needs of the track database (hold its lock for the constructor only).</summary>
        public GantryPlanner(TdbModel tdb, TsectionCatalog catalog, TdbModel roads = null)
        {
            if (roads != null)
                foreach (var node in roads.AllNodes)
                    if (node.Kind == TdbNodeKind.Vector && node.Sections.Count > 0) RoadPaths.Add(new NodePath(node, catalog));
            foreach (var node in tdb.AllNodes)
                if (node.Kind == TdbNodeKind.Vector && node.Sections.Count > 0)
                {
                    var path = new NodePath(node, catalog);
                    if (path.Length > 0.5f) Paths.Add(path);
                }
        }

        /// <summary>Measure the tracks (the slow part; no lock needed).</summary>
        void Prepare()
        {
            if (Samples.Count > 0) return;
            for (var p = 0; p < Paths.Count; p++)
            {
                var n = Math.Max(1, (int)Math.Ceiling(Paths[p].Length / Step));
                for (var i = 0; i <= n; i++)
                {
                    var along = Paths[p].Length * i / n;
                    var pose = Paths[p].At(along);
                    var s = new Sample { Path = p, Along = along, X = WorldX(pose), Z = WorldZ(pose), Y = pose.P.Y, Heading = pose.AY };
                    var cell = ((int)Math.Floor(s.X / Cell), (int)Math.Floor(s.Z / Cell));
                    if (!Grid.TryGetValue(cell, out var list)) Grid.Add(cell, list = new List<int>());
                    list.Add(Samples.Count);
                    Samples.Add(s);
                }
            }
        }

        /// <summary>All track and road centre lines as short straight lines.</summary>
        void PrepareLines()
        {
            if (Lines.Count > 0) return;
            foreach (var (path, clear) in Paths.Select(p => (p, TrackClear)).Concat(RoadPaths.Select(p => (p, RoadClear))))
            {
                var n = Math.Max(1, (int)Math.Ceiling(path.Length / LineStep));
                var from = path.At(0);
                for (var i = 1; i <= n; i++)
                {
                    var to = path.At(path.Length * i / n);
                    var line = new Line { X = WorldX(from), Z = WorldZ(from), X2 = WorldX(to), Z2 = WorldZ(to), Y = (from.P.Y + to.P.Y) / 2, Clear = clear };
                    var cell = ((int)Math.Floor((line.X + line.X2) / 2 / Cell), (int)Math.Floor((line.Z + line.Z2) / 2 / Cell));
                    if (!LineGrid.TryGetValue(cell, out var list)) LineGrid.Add(cell, list = new List<int>());
                    list.Add(Lines.Count);
                    Lines.Add(line);
                    from = to;
                }
            }
        }

        /// <summary>Would a gantry here have a leg on track or road, or its beam in a bridge?</summary>
        bool Blocked(in PlannedGantry gantry, float railY, (List<GantryFoot> Legs, GantryFoot Beam) foot)
        {
            PrepareLines();
            double x = WorldX(gantry.Pose), z = WorldZ(gantry.Pose);
            float sin = (float)Math.Sin(gantry.Pose.AY), cos = (float)Math.Cos(gantry.Pose.AY);
            var beam = foot.Beam;
            var reach = Math.Max(Math.Max(Math.Abs(beam.Left), Math.Abs(beam.Right)), Math.Max(Math.Abs(beam.Back), Math.Abs(beam.Front))) * 1.5f + RoadClear + LineStep;
            int x0 = (int)Math.Floor((x - reach) / Cell), x1 = (int)Math.Floor((x + reach) / Cell), z0 = (int)Math.Floor((z - reach) / Cell), z1 = (int)Math.Floor((z + reach) / Cell);
            for (var gx = x0; gx <= x1; gx++)
                for (var gz = z0; gz <= z1; gz++)
                {
                    if (!LineGrid.TryGetValue((gx, gz), out var list)) continue;
                    foreach (var index in list)
                    {
                        var line = Lines[index];
                        var up = line.Y - railY;
                        if (up < -LevelGap || up > BeamHigh) continue;
                        float ax = (float)(line.X - x), az = (float)(line.Z - z), bx = (float)(line.X2 - x), bz = (float)(line.Z2 - z);
                        var a = new Vector2(ax * cos - az * sin, ax * sin + az * cos);
                        var b = new Vector2(bx * cos - bz * sin, bx * sin + bz * cos);
                        if (up > LegHigh) { if (Meets(a, b, beam, line.Clear)) return true; }
                        else
                            foreach (var leg in foot.Legs)
                                if (Meets(a, b, leg, line.Clear)) return true;
                    }
                }
            return false;
        }

        /// <summary>Does a line come within a distance of a foot?</summary>
        static bool Meets(Vector2 a, Vector2 b, in GantryFoot foot, float clear)
        {
            float from = 0, to = 1;
            bool Cut(float start, float step, float low, float high)
            {
                if (Math.Abs(step) < 1e-6f) return start > low && start < high;
                float t = (low - start) / step, u = (high - start) / step;
                from = Math.Max(from, Math.Min(t, u)); to = Math.Min(to, Math.Max(t, u));
                return from < to;
            }
            return Cut(a.X, b.X - a.X, foot.Left - clear, foot.Right + clear) && Cut(a.Y, b.Y - a.Y, foot.Back - clear, foot.Front + clear);
        }

        static double WorldX(in TrackPose p) => p.TileX * 2048.0 + p.P.X;
        static double WorldZ(in TrackPose p) => p.TileZ * 2048.0 + p.P.Z;

        /// <summary>Tracks crossing the line square to a place: distance to the right of it, and height. One per track.</summary>
        List<(float Right, float Y, int Path)> Across(in TrackPose at, float reach, bool anyHeight = false)
        {
            Prepare();
            double x = WorldX(at), z = WorldZ(at);
            float sin = (float)Math.Sin(at.AY), cos = (float)Math.Cos(at.AY);
            var best = new Dictionary<int, (float Ahead, float Right, float Y)>();
            var r = (int)Math.Ceiling(reach / Cell);
            int cx = (int)Math.Floor(x / Cell), cz = (int)Math.Floor(z / Cell);
            for (var gx = cx - r; gx <= cx + r; gx++)
                for (var gz = cz - r; gz <= cz + r; gz++)
                {
                    if (!Grid.TryGetValue((gx, gz), out var list)) continue;
                    foreach (var index in list)
                    {
                        var s = Samples[index];
                        float dx = (float)(s.X - x), dz = (float)(s.Z - z);
                        var ahead = Math.Abs(dx * sin + dz * cos);
                        if (ahead > Step * 0.75f) continue;
                        var right = dx * cos - dz * sin;
                        if (Math.Abs(right) > reach || !anyHeight && Math.Abs(s.Y - at.P.Y) > LevelGap) continue;
                        var turn = Math.Abs(MathHelper.WrapAngle(s.Heading - at.AY));
                        if (Math.Min(turn, MathHelper.Pi - turn) > AngleLimit) continue;
                        if (!best.TryGetValue(s.Path, out var old) || ahead < old.Ahead) best[s.Path] = (ahead, right, s.Y);
                    }
                }
            return best.Select(b => (b.Value.Right, b.Value.Y, b.Key)).ToList();
        }

        /// <summary>The tracks one gantry covers at a place on a track.</summary>
        struct Span { public float Middle, Width, Y; public int Tracks; }

        Span SpanAt(in TrackPose at, int own, float widest)
        {
            var across = Across(at, Reach).Where(t => t.Path != own).ToList();
            across.Add((0, at.P.Y, own));
            // Both directions of travel must split a wide group at the same tracks: count from the west (or south) side.
            var heading = TrackGeometry.WrapPositive(at.AY);
            var sign = heading >= Math.PI ? -1f : 1f;
            var line = across.OrderBy(t => t.Right * sign).ToList();
            var me = line.FindIndex(t => t.Path == own);
            var from = me;
            while (from > 0 && Math.Abs(line[from].Right - line[from - 1].Right) <= TrackGap) from--;
            var to = me;
            while (to < line.Count - 1 && Math.Abs(line[to + 1].Right - line[to].Right) <= TrackGap) to++;
            // Too many tracks for the widest shape: fill gantries from one side.
            for (var start = from; start <= to;)
            {
                var end = start;
                while (end < to && Math.Abs(line[end + 1].Right - line[start].Right) + SideRoom <= widest + GantrySet.WidthTolerance) end++;
                if (me >= start && me <= end) { from = start; to = end; break; }
                start = end + 1;
            }
            var group = line.GetRange(from, to - from + 1);
            var tracks = 1;
            for (var i = 1; i < group.Count; i++)
                if (Math.Abs(group[i].Right - group[i - 1].Right) > 1.5f) tracks++; // the two legs of a switch start as one
            return new Span
            {
                Middle = (group.First().Right + group.Last().Right) / 2,
                Width = Math.Abs(group.Last().Right - group.First().Right) + SideRoom,
                Y = group.Average(t => t.Y),
                Tracks = tracks,
            };
        }

        /// <summary>Legs of a shape that could not be read: one at each edge of the width, or with a side offset one
        /// pole at its origin.</summary>
        static (List<GantryFoot> Legs, GantryFoot Beam) EdgeFoot(float width, float side)
        {
            if (Math.Abs(side) >= 1)
            {
                var pole = new GantryFoot { Left = -0.2f, Right = 0.2f, Back = -0.2f, Front = 0.2f };
                return (new List<GantryFoot> { pole }, pole);
            }
            var half = width / 2;
            return (new List<GantryFoot> { new GantryFoot { Left = -half - 0.2f, Right = -half + 0.2f, Back = -0.2f, Front = 0.2f }, new GantryFoot { Left = half - 0.2f, Right = half + 0.2f, Back = -0.2f, Front = 0.2f } },
                new GantryFoot { Left = -half, Right = half, Back = -0.2f, Front = 0.2f });
        }

        static TrackPose Shift(TrackPose at, float right, float y, float heading)
        {
            var p = at;
            p.P.X += (float)Math.Cos(at.AY) * right;
            p.P.Z -= (float)Math.Sin(at.AY) * right;
            p.P.Y = y;
            p.AX = 0; p.AZ = 0; p.AY = heading;
            return TrackGeometry.Normalize(p);
        }

        /// <param name="nodeId">Only this track node, or null.</param>
        /// <param name="tile">Only this tile, or null.</param>
        /// <param name="standing">Gantries already there.</param>
        /// <param name="poleSide">Where a shape's pole is, metres right of its origin (0 or null = on both sides or not known).</param>
        /// <param name="footOf">A shape's legs and beam; null (or a null answer) = a leg at each edge of the width.</param>
        public List<PlannedGantry> Plan(GantrySet set, GantryShapes offsets, GantrySingles singles, int? nodeId, (int X, int Z)? tile,
            IEnumerable<StandingGantry> standing = null, Func<string, float> poleSide = null,
            Func<string, (List<GantryFoot> Legs, GantryFoot Beam)?> footOf = null)
        {
            LeftOut = Moved = 0;
            var plan = new List<PlannedGantry>();
            if (set == null || set.Table.Count == 0) return plan;
            Prepare();
            var separation = Math.Max(5f, set.Separation);
            var widest = set.Table.Max(e => e.Distance);
            var covered = new Dictionary<(int, int), List<StandingGantry>>();
            var near = 0.6f * separation;
            void Cover(StandingGantry g)
            {
                var cell = ((int)Math.Floor(WorldX(g.Pose) / separation), (int)Math.Floor(WorldZ(g.Pose) / separation));
                if (!covered.TryGetValue(cell, out var list)) covered.Add(cell, list = new List<StandingGantry>());
                list.Add(g);
            }
            bool Covered(in TrackPose at)
            {
                double x = WorldX(at), z = WorldZ(at);
                int cx = (int)Math.Floor(x / separation), cz = (int)Math.Floor(z / separation);
                var r = (int)Math.Ceiling((near + Reach) / separation);
                for (var gx = cx - r; gx <= cx + r; gx++)
                    for (var gz = cz - r; gz <= cz + r; gz++)
                        if (covered.TryGetValue((gx, gz), out var list))
                            foreach (var g in list)
                            {
                                float dx = (float)(x - WorldX(g.Pose)), dz = (float)(z - WorldZ(g.Pose));
                                float sin = (float)Math.Sin(g.Pose.AY), cos = (float)Math.Cos(g.Pose.AY);
                                if (Math.Abs(dx * sin + dz * cos) < near && Math.Abs(dx * cos - dz * sin) <= g.HalfWidth) return true;
                            }
                return false;
            }
            foreach (var g in standing ?? Enumerable.Empty<StandingGantry>()) Cover(g);

            var pairs = singles == GantrySingles.Pairs || singles == GantrySingles.AsFile && set.Style == 2;
            foreach (var p in Enumerable.Range(0, Paths.Count).Where(i => nodeId == null || Paths[i].Node.Id == nodeId)
                .OrderByDescending(i => Paths[i].Length).ThenBy(i => Paths[i].Node.Id))
            {
                var path = Paths[p];
                if (path.Length < separation / 2) continue;
                var n = Math.Max(1, (int)Math.Round(path.Length / separation));
                var side = 1f;
                for (var i = 0; i < n; i++)
                {
                    var along = path.Length * (i + 0.5f) / n;
                    var at = path.At(along);
                    if (singles == GantrySingles.OutsideOfCurves)
                    {
                        var bend = MathHelper.WrapAngle(path.At(Math.Min(path.Length, along + 10)).AY - path.At(Math.Max(0, along - 10)).AY);
                        if (Math.Abs(bend) > 0.004f) side = bend > 0 ? -1 : 1; // a right curve has its outside on the left
                    }
                    if (tile != null && (at.TileX, at.TileZ) != tile.Value) continue;
                    if (Covered(at)) continue;
                    // Legs must not stand on any track or road: when they would, move along the track, nearest place first.
                    var nominal = at;
                    var done = false;
                    for (var step = 0; !done && step * SlideStep <= SlideShare * separation; step++)
                        foreach (var way in step == 0 ? new[] { 0 } : new[] { 1, -1 })
                        {
                            var place = along + way * step * SlideStep;
                            if (place < 0 || place > path.Length) continue;
                            at = path.At(place);
                            if (step > 0 && Covered(at)) continue;
                            var span = SpanAt(at, p, widest);
                            var found = GantriesAt(at, span, set.For(span.Width).FileName, side);
                            var foot = footOf?.Invoke(found[0].FileName) ?? EdgeFoot(span.Width, offsets?[found[0].FileName].Side ?? 0);
                            if (found.Any(g => Blocked(g, span.Y, foot))) continue;
                            plan.AddRange(found);
                            Cover(new StandingGantry { Pose = Shift(at, span.Middle, at.P.Y, at.AY), HalfWidth = (span.Width - SideRoom) / 2 + 1.5f });
                            if (step > 0) Moved++;
                            done = true;
                            break;
                        }
                    if (done) continue;
                    LeftOut++;
                    // The other tracks of the group would only find the same.
                    var none = SpanAt(nominal, p, widest);
                    Cover(new StandingGantry { Pose = Shift(nominal, none.Middle, nominal.P.Y, nominal.AY), HalfWidth = (none.Width - SideRoom) / 2 + 1.5f });
                }
            }

            List<PlannedGantry> GantriesAt(TrackPose at, Span span, string fileName, float side)
            {
                var result = new List<PlannedGantry>();
                var offset = offsets?[fileName] ?? default;
                void Add(float heading)
                {
                    // Side offset to the right as the shape faces; heading is the track's or the reverse.
                    var way = Math.Cos(heading - at.AY) >= 0 ? 1 : -1;
                    result.Add(new PlannedGantry
                    {
                        FileName = fileName, Tracks = span.Tracks, Width = span.Width,
                        Pose = Shift(at, span.Middle + way * offset.Side, span.Y + offset.Height, TrackGeometry.WrapPositive(heading)),
                    });
                }
                if (span.Tracks > 1 || !pairs && singles != GantrySingles.OutsideOfCurves)
                    Add(at.AY);
                else if (pairs)
                {
                    Add(at.AY);
                    Add(at.AY + MathHelper.Pi);
                }
                else
                {
                    var pole = offset.Side + (poleSide?.Invoke(fileName) ?? 0);
                    Add(Math.Abs(pole) < 0.5f || pole * side > 0 ? at.AY : at.AY + MathHelper.Pi);
                }
                return result;
            }
            return plan;
        }

        /// <summary>The offsets of a gantry someone has put right by hand: its height above the rails and its distance to the
        /// right (as it faces) of the middle of the tracks it stands over. Null when no track is within 15 m.</summary>
        public GantryShapes.Offset? Measure(in TrackPose gantry, float distance)
        {
            var facing = gantry;
            // Tall shapes stand far below or above the rails, so look for the track at any height.
            Prepare();
            double x = WorldX(gantry), z = WorldZ(gantry);
            var found = Samples.Where(s => Math.Abs(s.X - x) < 15 && Math.Abs(s.Z - z) < 15)
                .Where(s => { var t = Math.Abs(MathHelper.WrapAngle(s.Heading - facing.AY)); return Math.Min(t, MathHelper.Pi - t) <= AngleLimit; })
                .Select(s => (Sample: s, Off: Math.Sqrt((s.X - x) * (s.X - x) + (s.Z - z) * (s.Z - z)))).OrderBy(s => s.Off).ToList();
            if (found.Count == 0 || found[0].Off > 15) return null;
            var at = Paths[found[0].Sample.Path].At(found[0].Sample.Along);
            var span = SpanAt(at, found[0].Sample.Path, distance);
            var middle = Shift(at, span.Middle, span.Y, at.AY);
            float dx = (float)(x - WorldX(middle)), dz = (float)(z - WorldZ(middle));
            return new GantryShapes.Offset
            {
                Height = gantry.P.Y - span.Y,
                Side = dx * (float)Math.Cos(gantry.AY) - dz * (float)Math.Sin(gantry.AY),
            };
        }

        /// <summary>Does a gantry stand over a track node (at any height; for "Selected track")?</summary>
        public bool StandsOver(int nodeId, in StandingGantry gantry)
        {
            foreach (var t in Across(new TrackPose(gantry.Pose.TileX, gantry.Pose.TileZ, gantry.Pose.P, 0, gantry.Pose.AY, 0), gantry.HalfWidth + 1, true))
                if (Paths[t.Path].Node.Id == nodeId) return true;
            return false;
        }
    }
}
