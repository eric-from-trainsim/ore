// ORE - Other Route Editor
// File: TrackDb/ProfileRun.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-28 23:24 UTC  Created. User 2026-12-28: Smooth angle keeps fixed track pieces, and track can follow the terrain with the change of
//                         grade spread over the joints, no more than 1.5 % (the whole run together, not each joint).
//   2026-12-29 05:16 UTC  User: Smooth angle with double track. Make takes several lines at once, each on its own (tracks side by side, runs on both sides of a
//                         switch), and pieces with two or more tracks: one track leads, the piece carries the others; single pieces between them follow. The
//                         ground under tracks beside each other is averaged, so they stay level with each other.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;

namespace ORE.TrackDb
{
    /// <summary>
    /// A new height profile for a run of track whose pieces stay the pieces they are. A piece is stiff, so it has one grade; the grade
    /// can only change at the joints. The grades are chosen together: the line comes as near as it can to the wanted heights (the
    /// ground, or the heights it has) while the changes at the joints are small and within the limits. In plan every piece keeps its
    /// place and direction, so nothing adds up along the run; a tilted piece is a few millimetres shorter seen from above.
    /// </summary>
    public sealed class ProfileRun
    {
        public sealed class Options
        {
            /// <summary>The wanted height at a place (tile x, tile z, x, z), NaN = not known. Null = the heights the track has now.</summary>
            public Func<int, int, float, float, float> Ground;
            /// <summary>The track this far above the ground.</summary>
            public float Above;
            /// <summary>Most change of grade over the run as a whole: from its steepest climb to its steepest fall, the joined track at both ends
            /// counted too. 0 = no limit.</summary>
            public float MaxWhole;
            /// <summary>Most change of grade at one joint, and the steepest grade (rise per metre).</summary>
            public float MaxChange = 1, MaxGrade = 1 / 75f;
            /// <summary>Both ends stay at their height, also a loose one.</summary>
            public bool KeepEnds;
        }

        public const int MostPieces = 400;

        public string Problem;
        /// <summary>The result, to be carried out like a grade over a run.</summary>
        public GradeRun Plan;
        public int Count;
        public float Length;
        /// <summary>Largest change of grade at a joint (also to the track before and after), before and now; the steepest grade now.</summary>
        public float ChangeBefore, Change, Steepest;
        /// <summary>From the steepest climb to the steepest fall, joined track counted, before and now.</summary>
        public float WholeBefore, Whole;
        /// <summary>The most a joint goes up and down.</summary>
        public float Up, Down;
        /// <summary>Highest place above and deepest place below the wanted height that is left.</summary>
        public float Over, Under;
        public int FixedEnds;
        /// <summary>The ends can't be met within the limits: the result has the gentlest grade, or the smallest change, that does it.</summary>
        public bool GradeOver, ChangeOver;

        sealed class Link
        {
            public TrackPiece Piece;
            public PieceLayout Layout;
            public PieceEnd In, Out;
            /// <summary>The track of the piece that leads.</summary>
            public int Path;
            /// <summary>Climb for each unit of grade at the way in, and the part of that grade that is left at the way out.</summary>
            public float Climb, Left;
            /// <summary>Places along the piece: distance along the way in, wanted height, metres of track it stands for.</summary>
            public readonly List<(float Along, float Want, float Weight)> Samples = new List<(float, float, float)>();
        }

        static Vector3 Level(Vector3 v) { v.Y = 0; return v.LengthSquared() > 1e-9f ? Vector3.Normalize(v) : Vector3.UnitZ; }
        static float RiseOut(in PieceEnd end) => TrackGrade.RiseOfAx(end.Outward.AX);

        public const int MostAtOnce = 2000;

        /// <summary>Lines that were found among the pieces, and pieces left alone because nothing selected is joined to them.</summary>
        public int Lines, Alone;

        /// <summary>What an end is joined to: the grade out of the other piece there, and how much higher that piece lies now.</summary>
        struct Met { public float Rise, Lift; public bool Done; }

        static bool Fits(in TrackPose a, in TrackPose b, float gap, float turn) => TrackGeometry.Distance(a, b) <= gap
            && Math.Abs(TrackGeometry.HeadingDifference(a.AY, TrackGeometry.Reverse(b).AY)) < turn;

        /// <summary>tile gives the pieces of a tile, for the track that is joined to the run. The pieces may make several lines; each keeps to the
        /// limits by itself.</summary>
        public static ProfileRun Make(IList<TrackPiece> run, Options options, Func<int, int, IEnumerable<TrackPiece>> tile, TsectionCatalog catalog)
        {
            var total = new ProfileRun();
            ProfileRun No(string why) { total.Problem = why; return total; }
            if (run.Count < 2) return No("select two or more joined pieces: one piece can't bend");
            if (run.Count > MostAtOnce) return No("more than " + MostAtOnce + " pieces; take a shorter part at a time");
            var all = new Dictionary<PieceKey, (PieceLayout Layout, List<PieceEnd> Ends)>();
            foreach (var p in run)
            {
                var layout = TrackPieces.Layout(p, catalog);
                if (layout.Problem != null) return No("a selected piece's layout can't be worked out (" + layout.Problem + ")");
                if (!TrackSnap.PlainTrack(layout)) return No("junctions and crossings have to stay as they are; select the plain track between them (UiD " + p.Key.UiD + ")");
                all[p.Key] = (layout, TrackSnap.Ends(layout));
            }

            // Which selected end meets which.
            (long, long) Cell(in TrackPose p) => ((long)Math.Floor((p.TileX * 2048.0 + p.P.X) / 8), (long)Math.Floor((p.TileZ * 2048.0 + p.P.Z) / 8));
            var cells = all.Values.SelectMany(v => v.Ends).GroupBy(e => Cell(e.Outward)).ToDictionary(g => g.Key, g => g.ToList());
            IEnumerable<PieceEnd> Close(PieceEnd e)
            {
                var (x, z) = Cell(e.Outward);
                for (var dx = -1; dx <= 1; dx++) for (var dz = -1; dz <= 1; dz++)
                    if (cells.TryGetValue((x + dx, z + dz), out var list)) foreach (var o in list) if (o.Piece != e.Piece) yield return o;
            }
            var partner = new Dictionary<(PieceKey, int), PieceEnd>();
            foreach (var e in all.Values.SelectMany(v => v.Ends))
                foreach (var o in Close(e).Where(o => Fits(e.Outward, o.Outward, TrackRun.Joint, 0.35f)))
                {
                    if (partner.ContainsKey((e.Piece, e.End))) return No("more than one selected piece starts at a joint; select one line");
                    partner[(e.Piece, e.End)] = o;
                }

            // What is joined to an end from outside the line: track that is not selected, or a selected line that has its new heights already.
            var around = new Dictionary<(int, int), List<PieceEnd>>();
            var road = run[0].IsRoad;
            Met? Outside(PieceEnd end)
            {
                if (partner.TryGetValue((end.Piece, end.End), out var other))
                {
                    if (!total.Plan.Pieces.TryGetValue(other.Piece, out var moved)) return null;
                    var now = TrackSnap.Ends(moved.NewLayout).First(e => e.End == other.End);
                    return new Met { Rise = RiseOut(now), Lift = now.Outward.P.Y - other.Outward.P.Y, Done = true };
                }
                for (var x = end.Outward.TileX - 1; x <= end.Outward.TileX + 1; x++)
                    for (var z = end.Outward.TileZ - 1; z <= end.Outward.TileZ + 1; z++)
                    {
                        if (!around.TryGetValue((x, z), out var list))
                            around[(x, z)] = list = tile(x, z).Where(p => p.IsRoad == road && !all.ContainsKey(p.Key)).Select(p => TrackPieces.Layout(p, catalog)).Where(l => l.Problem == null).SelectMany(TrackSnap.Ends).ToList();
                        foreach (var e in list) if (Fits(e.Outward, end.Outward, 0.25f, 0.2f)) return new Met { Rise = RiseOut(e) };
                    }
                return null;
            }

            total.Plan = new GradeRun();
            // Two ends that nearly meet: one line with an open joint, not two lines.
            foreach (var e in all.Values.SelectMany(v => v.Ends).Where(e => !partner.ContainsKey((e.Piece, e.End))))
                if (Close(e).Any(o => !partner.ContainsKey((o.Piece, o.End)) && Fits(e.Outward, o.Outward, 5, 1.05f) && !TrackRun.Elsewhere(e.Outward, o.Outward) && !TrackRun.Elsewhere(o.Outward, e.Outward) && Outside(e) == null && Outside(o) == null))
                    return No("the selected pieces are not all joined to each other (open joint at UiD " + e.Piece.UiD + "). Smooth curve closes open joints of single track");

            var level = options.Ground == null ? null : Shared(all.Values.Select(v => v.Layout), options.Ground);

            // The pieces joined to one another, line by line. The longest way through leads; what is left between its pieces follows it.
            var waiting = new Queue<HashSet<PieceKey>>();
            void Split(IEnumerable<PieceKey> keys)
            {
                var left = new HashSet<PieceKey>(keys);
                while (left.Count > 0)
                {
                    var group = new HashSet<PieceKey>();
                    var next = new Stack<PieceKey>();
                    next.Push(left.First());
                    while (next.Count > 0)
                    {
                        var key = next.Pop();
                        if (!left.Remove(key)) continue;
                        group.Add(key);
                        foreach (var e in all[key].Ends) if (partner.TryGetValue((key, e.End), out var o) && left.Contains(o.Piece)) next.Push(o.Piece);
                    }
                    waiting.Enqueue(group);
                }
            }
            Split(all.Keys);
            while (waiting.Count > 0)
            {
                var group = waiting.Dequeue();
                if (group.Count == 1 && !all[group.First()].Ends.Any(e => Outside(e)?.Done == true)) { total.Alone++; continue; }
                List<Link> chain = null;
                foreach (var start in group.SelectMany(k => all[k].Ends).Where(e => !partner.TryGetValue((e.Piece, e.End), out var o) || !group.Contains(o.Piece)))
                {
                    var way = new List<Link>();
                    var seen = new HashSet<PieceKey>();
                    var at = start;
                    while (seen.Add(at.Piece))
                    {
                        var (layout, ends) = all[at.Piece];
                        var index = ends.FindIndex(e => e.End == at.End);
                        var exit = ends[index ^ 1];      // both ends of a track of the piece stand next to each other in the list
                        way.Add(new Link { Piece = layout.Piece, Layout = layout, In = at, Out = exit, Path = index / 2 });
                        if (!partner.TryGetValue((exit.Piece, exit.End), out at) || !group.Contains(at.Piece)) break;
                    }
                    if (chain == null || way.Count > chain.Count) chain = way;
                    if (chain.Count == group.Count) break;
                }
                if (chain == null) return No("the selected pieces form a loop; leave one out");
                if (chain.Count > MostPieces) return No("a line of more than " + MostPieces + " pieces; take a shorter part at a time");
                // The tracks beside the leading one go where the piece goes, so nothing may hold them elsewhere.
                var free = new HashSet<(PieceKey, int)>(TrackSnap.SameSide(all[chain[0].Piece.Key].Ends, chain[0].In).Concat(TrackSnap.SameSide(all[chain[chain.Count - 1].Piece.Key].Ends, chain[chain.Count - 1].Out)).Select(e => (e.Piece, e.End)));
                foreach (var l in chain)
                    foreach (var e in all[l.Piece.Key].Ends)
                        if (e.End != l.In.End && e.End != l.Out.End && !free.Contains((e.Piece, e.End)) && Outside(e) is Met held)
                            return No(held.Done ? "the tracks beside each other can't be worked out together; select a shorter part (UiD " + e.Piece.UiD + ")"
                                : "one track of a piece with several tracks is joined to track that is not selected (UiD " + e.Piece.UiD + "); select that too, or end the selection there");
                Met? Side(PieceEnd end)
                {
                    Met? found = null;
                    foreach (var e in TrackSnap.SameSide(all[end.Piece].Ends, end))
                        if (Outside(e) is Met m && (found == null || m.Done && !found.Value.Done)) found = m;
                    return found;
                }
                var line = OfLine(chain, options, level, Side(chain[0].In), Side(chain[chain.Count - 1].Out), catalog);
                if (line.Problem != null) return No(line.Problem);
                total.Take(line);
                var taken = new HashSet<PieceKey>(chain.Select(l => l.Piece.Key));
                Split(group.Where(k => !taken.Contains(k)).ToList());
            }
            if (total.Lines == 0) return No("select two or more joined pieces: one piece can't bend");
            return total;
        }

        void Take(ProfileRun line)
        {
            foreach (var m in line.Plan.Pieces) Plan.Pieces[m.Key] = m.Value;
            Plan.RunLength += line.Plan.RunLength;
            FixedEnds = Lines == 0 ? line.FixedEnds : Math.Min(FixedEnds, line.FixedEnds);
            Lines++;
            Count += line.Count;
            Length += line.Length;
            ChangeBefore = Math.Max(ChangeBefore, line.ChangeBefore);
            Change = Math.Max(Change, line.Change);
            Steepest = Math.Max(Steepest, line.Steepest);
            WholeBefore = Math.Max(WholeBefore, line.WholeBefore);
            Whole = Math.Max(Whole, line.Whole);
            Up = Math.Max(Up, line.Up);
            Down = Math.Max(Down, line.Down);
            Over = Math.Max(Over, line.Over);
            Under = Math.Max(Under, line.Under);
            GradeOver |= line.GradeOver;
            ChangeOver |= line.ChangeOver;
        }

        /// <summary>The ground at a place on the track, averaged with the ground under the tracks beside it (each up to 15 m
        /// from the next, about as high): a piece can be nine tracks wide.</summary>
        static Func<TrackPose, float> Shared(IEnumerable<PieceLayout> layouts, Func<int, int, float, float, float> ground)
        {
            const float Aside = 60, Next = 15, Step = 5;
            var cells = new Dictionary<(long, long), List<(TrackPose Pose, float Ground)>>();
            (long, long) Cell(in TrackPose p) => ((long)Math.Floor((p.TileX * 2048.0 + p.P.X) / (Aside + Step)), (long)Math.Floor((p.TileZ * 2048.0 + p.P.Z) / (Aside + Step)));
            foreach (var s in layouts.SelectMany(l => l.Segments))
            {
                var parts = Math.Max(1, (int)Math.Ceiling(s.Length / Step));
                for (var i = 0; i < parts; i++)
                {
                    var p = TrackGeometry.Advance(s.Start, s.Geom, s.Length * (i + 0.5f) / parts);
                    var g = ground(p.TileX, p.TileZ, p.P.X, p.P.Z);
                    if (float.IsNaN(g) || float.IsInfinity(g)) continue;
                    if (!cells.TryGetValue(Cell(p), out var list)) cells[Cell(p)] = list = new List<(TrackPose, float)>();
                    list.Add((p, g));
                }
            }
            return p =>
            {
                var own = ground(p.TileX, p.TileZ, p.P.X, p.P.Z);
                if (float.IsNaN(own) || float.IsInfinity(own)) return own;
                var way = Level(TrackGeometry.Forward(p));
                var right = new Vector3(way.Z, 0, -way.X);
                var beside = new List<(float Aside, float Along, float Ground)>();
                var (cx, cz) = Cell(p);
                for (var dx = -1; dx <= 1; dx++) for (var dz = -1; dz <= 1; dz++)
                    if (cells.TryGetValue((cx + dx, cz + dz), out var list))
                        foreach (var o in list)
                        {
                            var to = TrackGeometry.Delta(p, o.Pose);
                            float along = Math.Abs(Vector3.Dot(to, way)), aside = Vector3.Dot(to, right);
                            if (along <= Step && Math.Abs(aside) > 1.5f && Math.Abs(aside) <= Aside && Math.Abs(to.Y) < 3 && Math.Abs(Vector3.Dot(way, Level(TrackGeometry.Forward(o.Pose)))) > 0.9f)
                                {
                                    // The ground exactly abreast, so both tracks reckon with the same places.
                                    var q = TrackGeometry.Normalize(new TrackPose(p.TileX, p.TileZ, p.P + right * aside, 0, 0, 0));
                                    var there = ground(q.TileX, q.TileZ, q.P.X, q.P.Z);
                                    beside.Add((aside, along, float.IsNaN(there) || float.IsInfinity(there) ? o.Ground : there));
                                }
                        }
                // One place for each track, the nearest along; to each side as far as the tracks follow each other.
                float sum = own;
                var count = 1;
                foreach (var side in new[] { beside.Where(b => b.Aside > 0), beside.Where(b => b.Aside < 0) })
                {
                    float last = 0, best = 0, nearest = float.MaxValue;
                    var any = false;
                    foreach (var b in side.OrderBy(b => Math.Abs(b.Aside)))
                    {
                        var far = Math.Abs(b.Aside);
                        if (far - last > Next) break;
                        if (far - last > 1.5f && any) { sum += best; count++; nearest = float.MaxValue; }
                        any = true;
                        if (b.Along < nearest) { nearest = b.Along; best = b.Ground; }
                        last = far;
                    }
                    if (any) { sum += best; count++; }
                }
                return sum / count;
            };
        }

        /// <summary>One line. start, end: what its two ends are joined to.</summary>
        static ProfileRun OfLine(List<Link> chain, Options options, Func<TrackPose, float> ground, Met? start, Met? end, TsectionCatalog catalog)
        {
            var result = new ProfileRun { Count = chain.Count };
            var n = chain.Count;

            // The track joined at each end keeps that end where it is, and its grade counts at the joint.
            var before = start?.Rise;                           // its end looks along the run
            var after = end.HasValue ? -end.Value.Rise : (float?)null;   // its end looks back
            // Between pieces that have their new heights the grade is given; a hair over the limit there is no new question.
            var given = start?.Done == true && end?.Done == true;
            var keepStart = options.KeepEnds || before.HasValue;
            var keepEnd = options.KeepEnds || after.HasValue;
            result.FixedEnds = (keepStart ? 1 : 0) + (keepEnd ? 1 : 0);

            // Places along the run and the heights wanted there.
            var known = 0;
            float fromY = chain[0].In.Outward.P.Y, toY = chain[n - 1].Out.Outward.P.Y + (end?.Lift ?? 0), startLift = start?.Lift ?? 0;
            foreach (var l in chain)
            {
                var way = Level(TrackGeometry.Forward(TrackGeometry.Reverse(l.In.Outward)));
                var exit = TrackGeometry.Delta(l.In.Outward, l.Out.Outward);
                l.Climb = Vector3.Dot(new Vector3(exit.X, 0, exit.Z), way);
                l.Left = Vector3.Dot(Level(TrackGeometry.Forward(l.Out.Outward)), way);
                if (l.Left < 0.2f || l.Climb < 0.01f) { result.Problem = "a piece turns too far to be tilted as one (UiD " + l.Piece.Key.UiD + ")"; return result; }
                foreach (var s in l.Layout.Paths[l.Path])
                {
                    var parts = Math.Max(1, (int)Math.Ceiling(s.Length / 10f));
                    result.Length += s.Length;
                    for (var i = 0; i < parts; i++)
                    {
                        var p = TrackGeometry.Advance(s.Start, s.Geom, s.Length * (i + 0.5f) / parts);
                        var want = ground == null ? p.P.Y : ground(p) + options.Above;
                        if (float.IsNaN(want) || float.IsInfinity(want)) continue;
                        known++;
                        var d = TrackGeometry.Delta(l.In.Outward, p);
                        l.Samples.Add((Vector3.Dot(new Vector3(d.X, 0, d.Z), way), want, s.Length / parts));
                    }
                }
            }
            if (known == 0) { result.Problem = "no terrain under the selected track"; return result; }

            float lowest = float.MaxValue, highest = float.MinValue;
            float RiseIn(Link l) => -RiseOut(l.In);
            for (var i = 0; i <= n; i++)
            {
                var a = i == 0 ? before : RiseOut(chain[i - 1].Out);
                var b = i == n ? after : RiseIn(chain[i]);
                foreach (var g in new[] { a, b }) if (g.HasValue) { lowest = Math.Min(lowest, g.Value); highest = Math.Max(highest, g.Value); }
                if (a.HasValue && b.HasValue) result.ChangeBefore = Math.Max(result.ChangeBefore, Math.Abs(b.Value - a.Value));
            }

            result.WholeBefore = highest - lowest;

            // Heights in metres, grades in percent: numbers of the same size for the solver.
            // The limit that can turn out too tight: the one for the whole run, or else the one for a joint.
            var whole = options.MaxWhole > 0;
            var limit = (whole ? options.MaxWhole : options.MaxChange) * 100 * (given ? 1.005f : 0.998f);
            var steep = options.MaxGrade * 100 * (given ? 1.03f : 0.9995f);
            // Unknowns: the height of each joint (from the start's height now) and the middle of the band all grades are in. A piece only knows
            // its own two heights, so the equations are a narrow band and long runs stay quick.
            var size = n + 2;
            var perGrade = chain.Select(l => 100.0 / l.Climb).ToArray();     // height difference in metres -> grade in percent
            // Height of the start, then the grades: what Lay wants.
            double[] Find(double change, double climb, out double miss)
            {
                var rows = new List<((int At, double By)[] Parts, double Low, double High, bool Exact)>();
                void Row(double low, double high, params (int At, double By)[] parts) => rows.Add((parts, low, high, high - low < 1e-9));
                (int, double)[] Grade(int i, double part) => new[] { (i, -perGrade[i] * part), (i + 1, perGrade[i] * part) };
                if (keepStart) Row(startLift, startLift, (0, 1));
                if (keepEnd) Row(climb, climb, (n, 1));
                for (var i = 0; i < n; i++) Row(-steep, steep, Grade(i, 1));
                if (whole)
                {
                    void Band(int i, double part) { var g = Grade(i, part); Row(-change / 2, change / 2, g[0], g[1], (n + 1, -1)); }
                    for (var i = 0; i < n; i++) { Band(i, 1); if (chain[i].Left < 0.9999f) Band(i, chain[i].Left); }
                    if (before.HasValue) Row(before.Value * 100 - change / 2, before.Value * 100 + change / 2, (n + 1, 1));
                    if (after.HasValue) Row(after.Value * 100 - change / 2, after.Value * 100 + change / 2, (n + 1, 1));
                }
                else
                {
                    for (var i = 0; i + 1 < n; i++) Row(-change, change, Turn(i));
                    if (before.HasValue) Row(before.Value * 100 - change, before.Value * 100 + change, Grade(0, 1));
                    if (after.HasValue) Row(after.Value * 100 - change, after.Value * 100 + change, Grade(n - 1, chain[n - 1].Left));
                }
                var heights = Solve(rows, out miss);
                var x = new double[n + 1];
                x[0] = heights[0];
                for (var i = 0; i < n; i++) x[i + 1] = (heights[i + 1] - heights[i]) * perGrade[i];
                return x;
            }

            // The change of grade at the joint after piece i.
            (int, double)[] Turn(int i) => new[] { (i, perGrade[i] * chain[i].Left), (i + 1, -perGrade[i] * chain[i].Left - perGrade[i + 1]), (i + 2, perGrade[i + 1]) };

            // What is made small: the squares of these, each a weight and a target.
            var P = new double[size, size];
            var q = new double[size];
            void Aim(double weight, double target, params (int At, double By)[] parts)
            {
                foreach (var a in parts)
                {
                    q[a.At] -= weight * a.By * target;
                    foreach (var b in parts) if (b.At <= a.At) P[a.At, b.At] += weight * a.By * b.By;
                }
            }
            for (var i = 0; i < n; i++)
                foreach (var a in chain[i].Samples)
                    Aim(a.Weight, a.Want - fromY, (i, 1 - a.Along / chain[i].Climb), (i + 1, a.Along / chain[i].Climb));
            // How much a change of grade weighs against being off the wanted height: 1 % at a joint as much as 1.6 m over 100 m of track on
            // terrain, as one metre when the present heights are eased. This spreads the change over the joints.
            var bend = ground != null ? 250.0 : 100.0;
            for (var i = 0; i + 1 < n; i++) Aim(bend, 0, Turn(i));
            if (before.HasValue) Aim(bend, before.Value * 100, (0, -perGrade[0]), (1, perGrade[0]));
            if (after.HasValue) Aim(bend, after.Value * 100, (n - 1, -perGrade[n - 1] * chain[n - 1].Left), (n, perGrade[n - 1] * chain[n - 1].Left));

            // minimize x'Px/2 + q'x with low <= Ax <= high, by the alternating direction method (as OSQP does it).
            double[] Solve(List<((int At, double By)[] Parts, double Low, double High, bool Exact)> rows, out double miss)
            {
                int First(int a) => a == n + 1 ? 0 : Math.Max(0, a - 2);
                var x = new double[size];
                var z = new double[rows.Count];
                var y = new double[rows.Count];
                double rho = 1;
                double[,] factor = null;
                void Factor()
                {
                    var m = (double[,])P.Clone();
                    for (var a = 0; a < size; a++) m[a, a] += 1e-6;
                    foreach (var r in rows)
                    {
                        var weight = r.Exact ? rho * 1000 : rho;
                        foreach (var a in r.Parts) foreach (var b in r.Parts) if (b.At <= a.At) m[a.At, b.At] += weight * a.By * b.By;
                    }
                    for (var a = 0; a < size; a++)
                        for (var b = First(a); b <= a; b++)
                        {
                            var sum = m[a, b];
                            for (var c = Math.Max(First(a), First(b)); c < b; c++) sum -= m[a, c] * m[b, c];
                            m[a, b] = a == b ? Math.Sqrt(Math.Max(sum, 1e-12)) : sum / m[b, b];
                        }
                    factor = m;
                }
                Factor();
                miss = double.MaxValue;
                for (var iteration = 1; iteration <= 6000; iteration++)
                {
                    var next = new double[size];
                    for (var a = 0; a < size; a++) next[a] = 1e-6 * x[a] - q[a];
                    for (var i = 0; i < rows.Count; i++)
                    {
                        var v = (rows[i].Exact ? rho * 1000 : rho) * z[i] - y[i];
                        foreach (var p in rows[i].Parts) next[p.At] += p.By * v;
                    }
                    for (var a = 0; a < size; a++) { var sum = next[a]; for (var c = First(a); c < a; c++) sum -= factor[a, c] * next[c]; next[a] = sum / factor[a, a]; }
                    for (var a = size - 1; a >= 0; a--) { next[a] /= factor[a, a]; for (var c = First(a); c < a; c++) next[c] -= factor[a, c] * next[a]; }
                    x = next;
                    double off = 0, moved = 0;
                    for (var i = 0; i < rows.Count; i++)
                    {
                        var weight = rows[i].Exact ? rho * 1000 : rho;
                        double sum = 0;
                        foreach (var p in rows[i].Parts) sum += p.By * x[p.At];
                        var to = Math.Max(rows[i].Low, Math.Min(rows[i].High, sum + y[i] / weight));
                        moved = Math.Max(moved, weight * Math.Abs(to - z[i]));
                        z[i] = to;
                        y[i] += weight * (sum - to);
                        off = Math.Max(off, Math.Abs(sum - to));
                    }
                    miss = off;
                    if (off < 2e-4 && moved < 1e-2) break;
                    if (iteration % 200 != 0) continue;
                    // Keep both kinds of error in step.
                    var scale = Math.Sqrt(off / 2e-4 / Math.Max(1e-9, moved / 1e-2));
                    if (scale > 3 || scale < 0.33) { rho = Math.Max(1e-4, Math.Min(1e6, rho * Math.Max(0.05, Math.Min(20, scale)))); Factor(); }
                }
                return x;
            }

            const double Fine = 0.003;   // percent and metres
            double[] best = null;
            double used = limit, climbWanted = toY - fromY;
            best = Find(used, climbWanted, out var missed);
            if (missed > Fine)
            {
                // Something has to give way: the change of grade alone, then the grade alone, then both by the same factor. The least that does it.
                float ruling = steep;
                double[] With(double change, double grade) { steep = (float)grade; var t = Find(change, climbWanted, out var off); return off <= Fine ? t : null; }
                double[] Least(double low, double high, Func<double, double[]> attempt, out double value)
                {
                    value = high;
                    var fits = attempt(high);
                    if (fits == null) return null;
                    for (var i = 0; i < 12 && high - low > 0.01 * low; i++)
                    {
                        var mid = Math.Sqrt(low * high);
                        var t = attempt(mid);
                        if (t == null) low = mid; else { high = mid; value = mid; fits = t; }
                    }
                    return fits;
                }
                best = Least(limit, Math.Max(100, limit * 2), c => With(c, ruling), out var need);
                if (best != null) { used = need; steep = ruling; result.ChangeOver = true; }
                else if ((best = Least(ruling, 100, g => With(limit, g), out need)) != null) { steep = (float)need; result.GradeOver = true; }
                else if ((best = Least(1, 100 / Math.Min(limit, ruling), f => With(limit * f, Math.Min(100, ruling * f)), out need)) != null)
                {
                    used = limit * need; steep = (float)Math.Min(100, ruling * need);
                    result.GradeOver = result.ChangeOver = true;
                }
                else { result.Problem = "no grades found between the fixed ends. Select a longer run"; return result; }
            }

            // The pieces themselves: tilted, in their place in plan, each starting at the height where the one before ends.
            List<GradeRun.Moved> Lay(double[] x, out float endY)
            {
                var list = new List<GradeRun.Moved>();
                var height = fromY + (float)x[0];
                foreach (var (l, i) in chain.Select((l, i) => (l, i)))
                {
                    var entry = TrackGeometry.Reverse(l.In.Outward);
                    entry.P.Y = height;
                    var index = TrackSnap.Ends(l.Layout).FindIndex(e => e.End == l.In.End);
                    if (!TrackSnap.Solve(l.Piece, catalog, index, entry, false, out var snap, TrackGrade.AxOfRise((float)x[i + 1] / 100)) || snap.ErrorM > 0.02f) { endY = height; return null; }
                    TrackPiece At(Vector3 shift) => GradeRun.Copy(l.Piece, snap.Position + new Vector3((snap.TileX - l.Piece.Key.TileX) * 2048f, 0, (snap.TileZ - l.Piece.Key.TileZ) * 2048f) + shift, TrackSnap.MstsRotation(snap.Hpr));
                    var ends = TrackSnap.Ends(TrackPieces.Layout(At(Vector3.Zero), catalog));
                    var middle = (TrackGeometry.Delta(l.In.Outward, ends.First(e => e.End == l.In.End).Outward) + TrackGeometry.Delta(l.Out.Outward, ends.First(e => e.End == l.Out.End).Outward)) / 2;
                    var now = At(new Vector3(-middle.X, 0, -middle.Z));
                    var layout = TrackPieces.Layout(now, catalog);
                    list.Add(new GradeRun.Moved { Old = l.Piece, New = now, OldLayout = l.Layout, NewLayout = layout, InRun = true, Shift = now.Position - l.Piece.Position });
                    height = TrackSnap.Ends(layout).First(e => e.End == l.Out.End).Outward.P.Y;
                }
                endY = height;
                return list;
            }
            var laid = Lay(best, out var reached);
            // A steep or curved piece climbs a little less than reckoned: aim that much higher.
            for (var i = 0; i < 4 && laid != null && keepEnd && Math.Abs(reached - toY) > 0.0005f; i++)
            {
                climbWanted += toY - reached;
                best = Find(used, climbWanted, out missed);
                laid = Lay(best, out reached);
            }
            if (laid == null) { result.Problem = "no pose found for a piece"; return result; }

            result.Plan = new GradeRun { RunLength = result.Length };
            float? last = before;
            lowest = float.MaxValue; highest = float.MinValue;
            void Seen(float? g) { if (g.HasValue) { lowest = Math.Min(lowest, g.Value); highest = Math.Max(highest, g.Value); } }
            Seen(before); Seen(after);
            for (var i = 0; i < n; i++)
            {
                var m = laid[i];
                result.Plan.Pieces[m.Old.Key] = m;
                var ends = TrackSnap.Ends(m.NewLayout);
                var enter = ends.First(e => e.End == chain[i].In.End);
                var leave = ends.First(e => e.End == chain[i].Out.End);
                float rise = -RiseOut(enter), rest = RiseOut(leave);
                if (last.HasValue) result.Change = Math.Max(result.Change, Math.Abs(rise - last.Value));
                last = rest;
                Seen(rise); Seen(rest);
                result.Steepest = Math.Max(result.Steepest, Math.Max(Math.Abs(rise), Math.Abs(rest)));
                foreach (var (a, b) in new[] { (chain[i].In, enter), (chain[i].Out, leave) })
                {
                    var by = b.Outward.P.Y - a.Outward.P.Y;
                    result.Up = Math.Max(result.Up, by);
                    result.Down = Math.Max(result.Down, -by);
                }
                foreach (var s in chain[i].Samples)
                {
                    var by = enter.Outward.P.Y + s.Along * rise - s.Want;
                    result.Over = Math.Max(result.Over, by);
                    result.Under = Math.Max(result.Under, -by);
                }
            }
            result.Whole = highest - lowest;
            if (after.HasValue && last.HasValue) result.Change = Math.Max(result.Change, Math.Abs(after.Value - last.Value));
            return result;
        }
    }
}
