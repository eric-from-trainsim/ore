// ORE - Other Route Editor
// File: TrackDb/TrackRun.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-25 22:53 UTC  Created (user). Join: selected pieces put in order as one line, also when a joint between them is open, out of
//                         line or overlaps (Smooth curve / Smooth angle refused those). Next: the piece that follows another one, the
//                         way the camera looks when there is a choice (Select next track piece).
//   2026-12-26 01:53 UTC  User: Ctrl+N selects the other way. Side: the two open sides of the run the selected pieces make, ahead or back as the
//                         camera looks; Next: the piece that follows one side.
//   2026-12-29 05:16 UTC  User: two tracks beside each other became a circle (the end of one was bridged back to the start of the other). Join bridges an
//                         open joint only to a line that lies ahead.
//   2026-12-29 06:00 UTC  User: Smooth curve and Straighten track on several tracks. Lines: which of the selected pieces follow each other as one line;
//                         Rows: tracks that run beside each other at one spacing, with the one that leads and how many lie left and right of it.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;

namespace ORE.TrackDb
{
    public sealed class TrackRun
    {
        /// <summary>Ends this close are a joint; anything further is bridged.</summary>
        public const float Joint = 0.5f;
        /// <summary>The longest gap that is bridged, metres.</summary>
        public const float LongestGap = 100;
        /// <summary>Ends further out of line than this do not follow each other, radians.</summary>
        static readonly float MostTurn = MathHelper.ToRadians(60);

        /// <summary>The whole line, each place facing along it.</summary>
        public readonly List<TrackPose> Points = new List<TrackPose>();
        /// <summary>Indexes in Points of the first place after a joint that was bridged.</summary>
        public readonly List<int> Bridged = new List<int>();
        /// <summary>The largest gap that was bridged.</summary>
        public float LargestGap;
        /// <summary>Why the pieces can't be one line, or null.</summary>
        public string Problem;

        static float OutOfLine(in TrackPose outwardA, in TrackPose outwardB) => Math.Abs(TrackGeometry.HeadingDifference(outwardA.AY, TrackGeometry.Reverse(outwardB).AY));

        /// <summary>Which end of a line follows which: the partner of each end (-1 = none), the line each piece belongs to, and whether all of
        /// them close a loop. End 2 i is the start of piece i, end 2 i + 1 its end.</summary>
        static (int[] Partner, int[] Group, bool Loop) Pair(IList<List<TrackPose>> chains)
        {
            TrackPose Outward(int end) => end % 2 == 0 ? TrackGeometry.Reverse(chains[end / 2][0]) : chains[end / 2][chains[end / 2].Count - 1];
            var ends = Enumerable.Range(0, chains.Count * 2).Select(Outward).ToList();
            var pairs = new List<(float Cost, float Gap, int A, int B)>();
            for (var a = 0; a < ends.Count; a++)
                for (var b = a + 1; b < ends.Count; b++)
                {
                    if (a / 2 == b / 2) continue;
                    var gap = TrackGeometry.Distance(ends[a], ends[b]);
                    if (gap > LongestGap) continue;
                    var turn = OutOfLine(ends[a], ends[b]);
                    if (turn > MostTurn) continue;
                    // The other line must go on ahead. The far end of the track beside this one faces it too, but lies back or to the side.
                    if (Elsewhere(ends[a], ends[b]) || Elsewhere(ends[b], ends[a])) continue;
                    pairs.Add((gap + 10 * turn, gap, a, b));
                }
            var partner = Enumerable.Repeat(-1, ends.Count).ToArray();
            var group = Enumerable.Range(0, chains.Count).ToArray();
            var joints = 0;
            foreach (var p in pairs.OrderBy(p => p.Gap <= Joint ? 0 : 1).ThenBy(p => p.Cost))
            {
                if (partner[p.A] >= 0 || partner[p.B] >= 0) continue;
                int from = group[p.A / 2], to = group[p.B / 2];
                if (from == to)
                {
                    if (p.Gap <= Joint && joints == chains.Count - 1) return (partner, group, true);
                    continue;
                }
                partner[p.A] = p.B; partner[p.B] = p.A; joints++;
                for (var i = 0; i < group.Length; i++) if (group[i] == from) group[i] = to;
            }
            return (partner, group, false);
        }

        /// <summary>The most tracks on one side of a spike path (user).</summary>
        public const int MostAside = 20;

        /// <summary>Tracks beside each other that a spike path can stand for: the line that leads, and the tracks left and right of it, all
        /// Spacing apart. One line alone has none.</summary>
        public sealed class Rows
        {
            public TrackRun Lead;
            public int Left, Right;
            public float Spacing;
            /// <summary>How far the end of a track is from its even place, at most.</summary>
            public float Off;
            public string Problem;
        }

        /// <summary>Sorts pieces into lines beside each other. path: pieces (any of them) of a spike path with tracks beside it, as an index into
        /// chains, and its tracks left and right of the way that piece runs; its own track leads again when all its tracks are there. Else
        /// the middle one leads.</summary>
        public static Rows Abreast(IList<List<TrackPose>> chains, (int Piece, int Left, int Right)? path = null)
        {
            const float Even = 0.1f;
            var rows = new Rows();
            if (chains.Count == 0) { rows.Lead = Join(chains); rows.Problem = rows.Lead.Problem; return rows; }
            var (_, group, _) = Pair(chains);
            var lines = Enumerable.Range(0, chains.Count).GroupBy(i => group[i]).Select(g => Join(g.Select(i => chains[i]).ToList())).ToList();
            rows.Problem = lines.Select(l => l.Problem).FirstOrDefault(p => p != null);
            if (rows.Problem != null) return rows;
            rows.Lead = lines[0];
            if (lines.Count == 1) return rows;
            if (lines.Count > 2 * MostAside + 1) { rows.Problem = "More than " + (2 * MostAside + 1) + " tracks side by side, or the selected pieces are not joined."; return rows; }
            // All the same way as the first.
            var from = lines[0].Points[0];
            var to = lines[0].Points[lines[0].Points.Count - 1];
            foreach (var l in lines.Skip(1))
                if (TrackGeometry.Distance(l.Points[0], from) + TrackGeometry.Distance(l.Points[l.Points.Count - 1], to) > TrackGeometry.Distance(l.Points[0], to) + TrackGeometry.Distance(l.Points[l.Points.Count - 1], from))
                    l.TurnRound();
            (float Along, float Aside, float Up) Off(in TrackPose of, in TrackPose at)
            {
                var d = TrackGeometry.Delta(at, of);
                float sin = (float)Math.Sin(at.AY), cos = (float)Math.Cos(at.AY);
                return (d.X * sin + d.Z * cos, d.X * cos - d.Z * sin, d.Y);
            }
            lines = lines.OrderBy(l => Off(l.Points[0], from).Aside).ToList();
            var width = Off(lines[lines.Count - 1].Points[0], lines[0].Points[0]).Aside;
            rows.Spacing = (float)Math.Round(width / (lines.Count - 1), 3);
            if (rows.Spacing < 1) { rows.Problem = "The selected pieces lie on each other or are parts of lines that don't follow each other."; return rows; }
            foreach (var atEnd in new[] { false, true })
                for (var i = 1; i < lines.Count; i++)
                {
                    TrackPose End(TrackRun l) => l.Points[atEnd ? l.Points.Count - 1 : 0];
                    var off = Off(End(lines[i]), End(lines[0]));
                    var aside = Math.Abs(off.Aside - i * rows.Spacing);
                    if (Math.Abs(off.Along) > 0.25f || Math.Abs(TrackGeometry.HeadingDifference(End(lines[i]).AY, End(lines[0]).AY)) > 0.02f) { rows.Problem = "Tracks side by side have to begin and end beside each other: select the same stretch of each track."; return rows; }
                    if (aside > Even) { rows.Problem = "The selected tracks are not the same distance apart (" + rows.Spacing.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " m on average); select those that are."; return rows; }
                    if (Math.Abs(off.Up) > Even) { rows.Problem = "The selected tracks are not at the same height at both ends."; return rows; }
                    rows.Off = Math.Max(rows.Off, Math.Max(aside, Math.Max(Math.Abs(off.Along), Math.Abs(off.Up))));
                }
            var lead = (lines.Count - 1) / 2;
            if (path is var (piece, left, right) && left + right + 1 == lines.Count)
            {
                // The piece runs along the path; the lines may have been put together the other way.
                var own = chains[piece];
                var near = lines[0].Points.OrderBy(p => TrackGeometry.Distance(p, own[own.Count / 2])).First();
                lead = Math.Abs(TrackGeometry.HeadingDifference(own[own.Count / 2].AY, near.AY)) < MathHelper.PiOver2 ? left : right;
            }
            if (Math.Max(lead, lines.Count - 1 - lead) > MostAside) lead = (lines.Count - 1) / 2;
            rows.Lead = lines[lead];
            rows.Left = lead;
            rows.Right = lines.Count - 1 - lead;
            return rows;
        }

        /// <summary>The same line the other way round.</summary>
        void TurnRound()
        {
            var turned = Enumerable.Reverse(Points).Select(TrackGeometry.Reverse).ToList();
            var bridged = Bridged.Select(b => Points.Count - b).Reverse().ToList();
            Points.Clear(); Points.AddRange(turned);
            Bridged.Clear(); Bridged.AddRange(bridged);
        }

        /// <summary>Puts the lines of the pieces (each with two places or more, facing along it) end to end. The nearest ends that face each
        /// other are joined first, so closed joints always win over open ones.</summary>
        public static TrackRun Join(IList<List<TrackPose>> chains)
        {
            var run = new TrackRun();
            if (chains.Count == 0) { run.Problem = "Nothing to join."; return run; }
            var (partner, group, loop) = Pair(chains);
            if (loop) { run.Problem = "The selected pieces make a closed loop; leave one out."; return run; }
            if (group.Distinct().Count() > 1)
            {
                run.Problem = "The selected pieces can't follow each other as one line: they lie side by side, turn back, or are more than " + LongestGap + " m apart.";
                return run;
            }
            var at = Enumerable.Range(0, partner.Length).First(e => partner[e] < 0);
            while (true)
            {
                var line = at % 2 == 0 ? chains[at / 2] : Enumerable.Reverse(chains[at / 2]).Select(TrackGeometry.Reverse).ToList();
                run.Append(line);
                at = partner[at ^ 1];
                if (at < 0) return run;
            }
        }

        /// <summary>More than 2 m to the side of the way an end goes, and more to the side than ahead.</summary>
        internal static bool Elsewhere(in TrackPose outward, in TrackPose other)
        {
            var way = TrackGeometry.Forward(outward);
            var to = TrackGeometry.Delta(outward, other);
            way.Y = to.Y = 0;
            if (way.LengthSquared() < 1e-6f) return false;
            way.Normalize();
            var ahead = Vector3.Dot(to, way);
            var aside = (to - way * ahead).Length();
            return aside > 2 && ahead < aside;
        }

        void Append(List<TrackPose> line)
        {
            if (Points.Count == 0) { Points.AddRange(line); return; }
            var tail = Points[Points.Count - 1];
            var gap = TrackGeometry.Distance(tail, line[0]);
            if (gap <= Joint) { Points.AddRange(line.Skip(1)); return; }
            LargestGap = Math.Max(LargestGap, gap);
            // Pieces that overlap: what lies behind the end of the line so far is left out, or the line would run back.
            var ahead = TrackGeometry.Forward(tail);
            var skip = 0;
            while (skip < line.Count - 1 && Vector3.Dot(TrackGeometry.Delta(tail, line[skip]), ahead) <= 0.1f) skip++;
            Bridged.Add(Points.Count);
            Points.AddRange(line.Skip(skip));
        }

        // ------------------------------------------------------------------ the next piece

        /// <summary>The ends of a piece that a train gets to when it comes in at end from (both legs from a switch's points, only the points from a leg).</summary>
        static List<PieceEnd> Through(PieceLayout layout, int from)
        {
            var reached = new HashSet<int>();
            foreach (var path in layout.Paths)
            {
                if (path.Count == 0) continue;
                int a = path[0].EndFrom, b = path[path.Count - 1].EndTo;
                if (a == from) reached.Add(b);
                if (b == from) reached.Add(a);
            }
            return TrackSnap.Ends(layout).Where(e => reached.Contains(e.End)).ToList();
        }

        static bool Usable(PieceLayout layout, bool road) => layout?.Piece != null && layout.Problem == null && layout.Piece.IsRoad == road;

        /// <summary>The pieces that follow one of the ends, with the end they are joined by.</summary>
        static List<(PieceLayout Layout, PieceEnd Joint, float Gap)> Following(List<PieceEnd> side, IEnumerable<PieceLayout> pieces, float reach)
        {
            var found = new List<(PieceLayout, PieceEnd, float)>();
            foreach (var layout in pieces)
            {
                if (!Usable(layout, side[0].IsRoad)) continue;
                foreach (var b in TrackSnap.Ends(layout))
                    foreach (var a in side)
                    {
                        if (a.Piece == b.Piece) continue;
                        var gap = TrackGeometry.Distance(a.Outward, b.Outward);
                        if (gap > reach || OutOfLine(a.Outward, b.Outward) > MostTurn) continue;
                        // Over a wider gap the other piece must lie ahead, not beside: that is another line.
                        if (gap > 3 && Math.Abs(Vector3.Dot(TrackGeometry.Delta(a.Outward, b.Outward), TrackGeometry.Forward(a.Outward))) < 0.7f * gap) continue;
                        found.Add((layout, b, gap));
                    }
            }
            return found;
        }

        /// <summary>Where the run of selected pieces that holds last ends, ahead (the way look goes) or back: the open ends there, empty when
        /// it has none. known: the end pieces from the call before; while they are still the ends, ahead stays ahead, also when
        /// the line has turned or the camera looks elsewhere. ends: the pieces at both ends now.</summary>
        public static List<PieceEnd> Side(PieceLayout last, IList<PieceLayout> selected, Vector3 look, bool back, (PieceKey Ahead, PieceKey Back)? known, out (PieceKey Ahead, PieceKey Back) ends)
        {
            ends = (last.Piece.Key, last.Piece.Key);
            var own = TrackSnap.Ends(last);
            if (last.Problem != null || own.Count == 0) return new List<PieceEnd>();
            // One side: what the end that lies best along the look leads to; the other: what leads there.
            var first = own.OrderByDescending(e => Math.Abs(Ahead(TrackGeometry.Forward(e.Outward), look))).First();
            var sideB = Through(last, first.End);
            var sideA = sideB.SelectMany(e => Through(last, e.End)).GroupBy(e => e.End).Select(g => g.First()).ToList();
            if (sideA.Count == 0) sideA.Add(first);

            List<PieceEnd> Walk(List<PieceEnd> side)
            {
                var seen = new HashSet<PieceKey> { last.Piece.Key };
                while (side.Count > 0)
                {
                    var on = Following(side, selected.Where(l => l?.Piece != null && !seen.Contains(l.Piece.Key)), 25);
                    if (on.Count == 0) break;
                    var next = on.OrderBy(f => f.Gap).First();
                    seen.Add(next.Layout.Piece.Key);
                    var through = Through(next.Layout, next.Joint.End);
                    if (through.Count == 0) break;
                    side = through;
                }
                return side;
            }
            sideA = Walk(sideA);
            sideB = Walk(sideB);
            PieceKey a = sideA[0].Piece, b = sideB.Count > 0 ? sideB[0].Piece : last.Piece.Key;
            bool aIsAhead;
            if (a != b && known.HasValue && known.Value.Ahead == a && known.Value.Back == b) aIsAhead = true;
            else if (a != b && known.HasValue && known.Value.Ahead == b && known.Value.Back == a) aIsAhead = false;
            else aIsAhead = sideB.Count == 0 || sideA.Max(x => sideB.Max(y => Vector3.Dot(Level(TrackGeometry.Delta(y.Outward, x.Outward)), Level(look)))) >= 0;
            ends = aIsAhead ? (a, b) : (b, a);
            return aIsAhead != back ? sideA : sideB;
        }

        /// <summary>The piece that follows these ends (see Side), or null. The nearest counts; behind a switch the leg that lies best along look.</summary>
        public static PieceKey? Next(List<PieceEnd> side, IEnumerable<PieceLayout> pieces, Vector3 look, float reach = 25)
        {
            if (side.Count == 0) return null;
            var found = Following(side, pieces, reach);
            if (found.Count == 0) return null;
            // A piece far away is no choice beside one that is joined or nearly so.
            var nearest = found.Min(f => f.Gap);
            float Way((PieceLayout Layout, PieceEnd Joint, float Gap) f) =>
                Through(f.Layout, f.Joint.End).Select(e => Ahead(TrackGeometry.Delta(f.Joint.Outward, e.Outward), look)).DefaultIfEmpty(-1).Max();
            return found.Where(f => f.Gap <= nearest + 5).OrderByDescending(f => Math.Round(Way(f), 3)).ThenBy(f => f.Gap).First().Layout.Piece.Key;
        }

        static Vector3 Level(Vector3 v) => new Vector3(v.X, 0, v.Z);

        static float Ahead(Vector3 way, Vector3 look)
        {
            way.Y = look.Y = 0;
            return way.LengthSquared() < 1e-6f || look.LengthSquared() < 1e-6f ? 0 : Vector3.Dot(Vector3.Normalize(way), Vector3.Normalize(look));
        }
    }
}
