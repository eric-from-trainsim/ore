// ORE - Other Route Editor
// File: TrackDb/ProfileRun.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-28 23:24 UTC  Created. User 2026-12-28: Smooth angle keeps fixed track pieces, and track can follow the terrain with the change of
//                         grade spread over the joints, no more than 1.5 % (the whole run together, not each joint).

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
            /// <summary>Climb for each unit of grade at the way in, and the part of that grade that is left at the way out.</summary>
            public float Climb, Left;
            /// <summary>Places along the piece: distance along the way in, wanted height, metres of track it stands for.</summary>
            public readonly List<(float Along, float Want, float Weight)> Samples = new List<(float, float, float)>();
        }

        static Vector3 Level(Vector3 v) { v.Y = 0; return v.LengthSquared() > 1e-9f ? Vector3.Normalize(v) : Vector3.UnitZ; }
        static float RiseOut(in PieceEnd end) => TrackGrade.RiseOfAx(end.Outward.AX);

        /// <summary>The pieces in order, each with the end it is entered by; null with the reason.</summary>
        static List<Link> Chain(IList<TrackPiece> run, TsectionCatalog catalog, out string problem)
        {
            problem = null;
            var all = new Dictionary<PieceKey, (PieceLayout Layout, List<PieceEnd> Ends)>();
            foreach (var p in run)
            {
                var layout = TrackPieces.Layout(p, catalog);
                if (layout.Problem != null) { problem = "a selected piece's layout can't be worked out (" + layout.Problem + ")"; return null; }
                var ends = TrackSnap.Ends(layout);
                if (layout.Paths.Count != 1 || ends.Count != 2) { problem = "junctions and crossings have to stay as they are; select the plain track between them"; return null; }
                all[p.Key] = (layout, ends);
            }
            bool Meets(PieceEnd a, PieceEnd b) => a.Piece != b.Piece && TrackGeometry.Distance(a.Outward, b.Outward) <= TrackRun.Joint
                && Math.Abs(TrackGeometry.HeadingDifference(a.Outward.AY, TrackGeometry.Reverse(b.Outward).AY)) < 0.35f;
            var ends2 = all.Values.SelectMany(v => v.Ends).ToList();
            var partner = new Dictionary<(PieceKey, int), PieceEnd>();
            foreach (var cell in ends2)
                foreach (var other in ends2.Where(o => Math.Abs(o.Outward.TileX - cell.Outward.TileX) <= 1 && Math.Abs(o.Outward.TileZ - cell.Outward.TileZ) <= 1 && Meets(cell, o)))
                {
                    if (partner.ContainsKey((cell.Piece, cell.End))) { problem = "more than one selected piece starts at a joint; select one line"; return null; }
                    partner[(cell.Piece, cell.End)] = other;
                }
            var open = ends2.Where(e => !partner.ContainsKey((e.Piece, e.End))).ToList();
            if (open.Count == 0) { problem = "the selected pieces form a loop; leave one out"; return null; }
            if (open.Count > 2) { problem = "the selected pieces are not all joined to each other. Smooth curve closes open joints"; return null; }
            var chain = new List<Link>();
            var at = open[0];
            while (true)
            {
                var (layout, ends) = all[at.Piece];
                var exit = ends.First(e => e.End != at.End);
                chain.Add(new Link { Piece = layout.Piece, Layout = layout, In = at, Out = exit });
                if (!partner.TryGetValue((exit.Piece, exit.End), out at)) return chain;
            }
        }

        /// <summary>tile gives the pieces of a tile, for the track that is joined to the run.</summary>
        public static ProfileRun Make(IList<TrackPiece> run, Options options, Func<int, int, IEnumerable<TrackPiece>> tile, TsectionCatalog catalog)
        {
            var result = new ProfileRun { Count = run.Count };
            if (run.Count < 2) { result.Problem = "select two or more joined pieces: one piece can't bend"; return result; }
            if (run.Count > MostPieces) { result.Problem = "more than " + MostPieces + " pieces; take a shorter part at a time"; return result; }
            var chain = Chain(run, catalog, out result.Problem);
            if (chain == null) return result;
            var n = chain.Count;
            var ground = options.Ground;

            // The track joined at each end keeps that end where it is, and its grade counts at the joint.
            var own = new HashSet<PieceKey>(run.Select(p => p.Key));
            float? Joined(PieceEnd end)
            {
                PieceEnd? found = null;
                for (var x = end.Outward.TileX - 1; x <= end.Outward.TileX + 1; x++)
                    for (var z = end.Outward.TileZ - 1; z <= end.Outward.TileZ + 1; z++)
                        foreach (var p in tile(x, z))
                        {
                            if (own.Contains(p.Key) || p.IsRoad != run[0].IsRoad) continue;
                            var layout = TrackPieces.Layout(p, catalog);
                            if (layout.Problem != null) continue;
                            foreach (var e in TrackSnap.Ends(layout))
                                if (TrackGeometry.Distance(e.Outward, end.Outward) <= 0.25f && Math.Abs(TrackGeometry.HeadingDifference(e.Outward.AY, TrackGeometry.Reverse(end.Outward).AY)) < 0.2f)
                                    found = e;
                        }
                return found.HasValue ? RiseOut(found.Value) : (float?)null;
            }
            var before = Joined(chain[0].In);                   // its end looks along the run
            var after = Joined(chain[n - 1].Out);
            if (after.HasValue) after = -after.Value;           // its end looks back
            var keepStart = options.KeepEnds || before.HasValue;
            var keepEnd = options.KeepEnds || after.HasValue;
            result.FixedEnds = (keepStart ? 1 : 0) + (keepEnd ? 1 : 0);

            // Places along the run and the heights wanted there.
            var known = 0;
            float fromY = chain[0].In.Outward.P.Y, toY = chain[n - 1].Out.Outward.P.Y;
            foreach (var l in chain)
            {
                var way = Level(TrackGeometry.Forward(TrackGeometry.Reverse(l.In.Outward)));
                var exit = TrackGeometry.Delta(l.In.Outward, l.Out.Outward);
                l.Climb = Vector3.Dot(new Vector3(exit.X, 0, exit.Z), way);
                l.Left = Vector3.Dot(Level(TrackGeometry.Forward(l.Out.Outward)), way);
                if (l.Left < 0.2f || l.Climb < 0.01f) { result.Problem = "a piece turns too far to be tilted as one (UiD " + l.Piece.Key.UiD + ")"; return result; }
                foreach (var s in l.Layout.Paths[0])
                {
                    var parts = Math.Max(1, (int)Math.Ceiling(s.Length / 10f));
                    result.Length += s.Length;
                    for (var i = 0; i < parts; i++)
                    {
                        var p = TrackGeometry.Advance(s.Start, s.Geom, s.Length * (i + 0.5f) / parts);
                        var want = ground == null ? p.P.Y : ground(p.TileX, p.TileZ, p.P.X, p.P.Z) + options.Above;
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
            var limit = (whole ? options.MaxWhole : options.MaxChange) * 100 * 0.998f;
            var steep = options.MaxGrade * 100 * 0.9995f;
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
                if (keepStart) Row(0, 0, (0, 1));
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
