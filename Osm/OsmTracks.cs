// ORE - Other Route Editor
// File: Osm/OsmTracks.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// EXPERIMENTAL-OSM: OpenStreetMap track and forests.
//
// Change history:
//   2026-12-27 05:04 UTC  Created (user: could map lines become spike paths with rails and dynamic switches). Pure geometry, no route is changed here:
//                         OsmTracks   the railways of a map file as through lines: at a place where three or more meet, the two that go on
//                                     straightest are one line, the others end there (a switch is proposed)
//                         Fit         the smoothest line that stays close to the map's points (they are up to a few metres off and
//                                     far apart in curves), with its directions
//                         Heights     from the ground, smoothed, kept under a steepest grade, straight over bridges
//                         Spikes      as few spikes as the line needs

using System;
using System.Collections.Generic;
using System.Linq;

namespace ORE.Osm
{
    /// <summary>A railway line of the map from one end to the other, through the switches on it.</summary>
    public sealed class OsmTrack
    {
        public List<MapPoint> Points = new List<MapPoint>();
        public List<long> Nodes = new List<long>();
        /// <summary>Per piece between two points: on a bridge or in a tunnel, where the ground says nothing about the track.</summary>
        public List<bool> OffGround = new List<bool>();
        public string Name = "";
        /// <summary>The switches it ends in at its start and end, or null.</summary>
        public OsmSwitch From, To;
        /// <summary>The switches where other lines leave it.</summary>
        public List<OsmSwitch> Switches = new List<OsmSwitch>();
        FittedLine fitted;
        public FittedLine Line => fitted ??= FittedLine.Fit(this);
    }

    /// <summary>A place where a line ends on another one.</summary>
    public sealed class OsmSwitch
    {
        public MapPoint At;
        public long Node;
        public OsmTrack Through, Branch;
        /// <summary>Direction the branch leaves in (radians, 0 = north, clockwise), seen some 40 m away from the switch.</summary>
        public double Heading;
        /// <summary>The angle between the branch and the through line there, degrees.</summary>
        public double Angle;
    }

    /// <summary>A line with a point, a direction and a radius at every StepM metres.</summary>
    public sealed class FittedLine
    {
        public const double StepM = 5;
        public MapPoint[] Points;
        public bool[] OffGround;
        public double Length => (Points.Length - 1) * Step;
        /// <summary>The real distance between two points: about StepM.</summary>
        public double Step;
        /// <summary>Largest distance from a point of the map to the line.</summary>
        public double WorstOff;

        public double Heading(int i)
        {
            var a = Points[Math.Max(0, i - 1)]; var b = Points[Math.Min(Points.Length - 1, i + 1)];
            return Math.Atan2(b.E - a.E, b.N - a.N);
        }

        /// <summary>Radius over about 40 m at a point.</summary>
        public double Radius(int i)
        {
            var from = Math.Max(0, i - 4); var to = Math.Min(Points.Length - 1, i + 4);
            var turn = Math.Abs(Math.IEEERemainder(Heading(to) - Heading(from), 2 * Math.PI));
            return turn < 1e-7 ? 1e7 : (to - from) * Step / turn;
        }

        /// <summary>The point nearest to a place: its number and the distance.</summary>
        public (int Index, double Off) Nearest(MapPoint p)
        {
            var best = 0; var off = double.MaxValue;
            for (var i = 0; i < Points.Length; i++) { var d = Points[i].DistanceTo(p); if (d < off) { off = d; best = i; } }
            for (var i = Math.Max(0, best - 1); i < Math.Min(Points.Length - 1, best + 1); i++) off = Math.Min(off, OsmTracks.Off(p, Points[i], Points[i + 1], out _));
            return (best, off);
        }

        /// <summary>
        /// The smoothest line (least change of curvature) that stays near the map's points. The map has points only where a curve needs one, so the
        /// line is held at the points, and along the straight between two that are far apart. It is held looser until a point is ToleranceM off.
        /// </summary>
        public const double ToleranceM = 1.0;

        public static FittedLine Fit(OsmTrack track)
        {
            var from = track.Points;
            var at = new double[from.Count];
            for (var i = 1; i < from.Count; i++) at[i] = at[i - 1] + from[i].DistanceTo(from[i - 1]);
            var total = at[at.Length - 1];
            var n = Math.Max(2, (int)Math.Round(total / StepM) + 1);
            var step = total / (n - 1);
            var weight = new double[n]; var e = new double[n]; var no = new double[n];
            // Counted from the first point: the far away numbers of world metres would cost digits in a long line.
            void Hold(double s, MapPoint p, double w)
            {
                var i = Math.Min(n - 1, Math.Max(0, (int)Math.Round(s / step)));
                // The point is moved along its piece to the nearest step.
                weight[i] += w; e[i] += w * (p.E - from[0].E); no[i] += w * (p.N - from[0].N);
            }
            MapPoint OnMap(double s)
            {
                var i = Array.BinarySearch(at, s); if (i < 0) i = ~i;
                if (i <= 0) return from[0]; if (i >= from.Count) return from[from.Count - 1];
                return from[i - 1] + (from[i] - from[i - 1]) * ((s - at[i - 1]) / Math.Max(1e-9, at[i] - at[i - 1]));
            }
            var held = new List<int>();
            for (var i = 0; i < from.Count; i++)
            {
                var k = Math.Min(n - 1, Math.Max(0, (int)Math.Round(at[i] / step)));
                // The ends stay: a switch, or where the map stops.
                Hold(at[i], i == 0 || i == from.Count - 1 ? from[i] : OnMap(k * step), i == 0 || i == from.Count - 1 ? 1e4 : 1); held.Add(k);
                if (i == 0) continue;
                var gap = at[i] - at[i - 1];
                if (gap > 120) for (var s = at[i - 1] + 40; s < at[i] - 40; s += 20) { var j = (int)Math.Round(s / step); Hold(s, OnMap(j * step), 0.5); held.Add(j); }
            }
            var off = new bool[n];
            for (var i = 0; i < n; i++) { var k = Array.BinarySearch(at, i * step); if (k < 0) k = ~k; off[i] = track.OffGround[Math.Min(track.OffGround.Count - 1, Math.Max(0, k - 1))]; }
            MapPoint[] Smooth(double stiff)
            {
                var x = Whittaker(weight, e, stiff, 3); var y = Whittaker(weight, no, stiff, 3);
                return x.Select((v, i) => new MapPoint(v + from[0].E, y[i] + from[0].N)).ToArray();
            }
            double Worst(MapPoint[] line) => held.Max(i => line[i].DistanceTo(OnMap(i * step)));
            // From very loose to stiff: the stiffest that is close enough.
            double low = 0, high = 9; var best = Smooth(1);
            for (var i = 0; i < 12; i++)
            {
                var middle = (low + high) / 2; var line = Smooth(Math.Pow(10, middle));
                if (Worst(line) <= ToleranceM) { low = middle; best = line; } else high = middle;
            }
            return new FittedLine { Points = best, Step = step, OffGround = off, WorstOff = Worst(best) };
        }

        /// <summary>The series z with the least sum of weight (z - y)^2 + stiff (order-th difference of z)^2; y comes multiplied by its weight.</summary>
        internal static double[] Whittaker(double[] weight, double[] weighted, double stiff, int order)
        {
            var n = weight.Length;
            order = Math.Min(order, n - 1);
            var binomial = new double[order + 1]; binomial[0] = 1;
            for (var i = 0; i < order; i++) { for (var j = i + 1; j > 0; j--) binomial[j] = binomial[j - 1] - binomial[j]; binomial[0] = -binomial[0]; }
            // Banded matrix (upper half), solved as L D L'.
            var band = new double[n, order + 1];
            for (var i = 0; i < n; i++) band[i, 0] = weight[i] + 1e-9;
            for (var i = 0; i + order < n; i++) for (var a = 0; a <= order; a++) for (var b = a; b <= order; b++) band[i + a, b - a] += stiff * binomial[a] * binomial[b];
            var z = (double[])weighted.Clone();
            for (var i = 0; i < n; i++)
            {
                var d = band[i, 0];
                for (var j = 1; j <= order && i + j < n; j++)
                {
                    var f = band[i, j] / d;
                    for (var k = j; k <= order && i + k < n; k++) band[i + j, k - j] -= f * band[i, k];
                    z[i + j] -= f * z[i];
                }
            }
            for (var i = n - 1; i >= 0; i--)
            {
                for (var j = 1; j <= order && i + j < n; j++) z[i] -= band[i, j] * z[i + j];
                z[i] /= band[i, 0];
            }
            return z;
        }
    }

    /// <summary>A spike the map proposes.</summary>
    public struct OsmSpike { public MapPoint At; public double Height; public double Heading; }

    /// <summary>Part of a line as spikes, ready to be edited.</summary>
    public sealed class OsmSpikePath
    {
        public OsmTrack Track;
        public List<OsmSpike> Spikes = new List<OsmSpike>();
        public double Length, SteepestGrade, SmallestRadius = double.MaxValue;
        /// <summary>Most that the track lies above and below the ground, metres, bridges left out.</summary>
        public double Fill, Cut;
        /// <summary>Set when the ground is not known somewhere along it.</summary>
        public bool NoGround;
    }

    public sealed class OsmTracks
    {
        public readonly List<OsmTrack> Tracks = new List<OsmTrack>();
        public readonly List<OsmSwitch> Switches = new List<OsmSwitch>();

        /// <summary>Distance from a place to a straight piece, and where along it (0 to 1).</summary>
        public static double Off(MapPoint p, MapPoint a, MapPoint b, out double along)
        {
            var d = b - a; var l = d.E * d.E + d.N * d.N;
            along = l <= 0 ? 0 : Math.Max(0, Math.Min(1, ((p.E - a.E) * d.E + (p.N - a.N) * d.N) / l));
            return p.DistanceTo(a + d * along);
        }

        sealed class Leg { public OsmLine Line; public bool Forward; public Leg Other; public Leg On; public bool Used; public MapPoint Away; }

        public OsmTracks(OsmFile file)
        {
            // The railways cut at every node that more than two pieces meet in.
            var meet = new Dictionary<long, int>();
            var rails = file.Lines.Where(l => l.Kind == OsmKind.Rail).ToList();
            foreach (var line in rails) for (var i = 0; i < line.Nodes.Length; i++) { meet.TryGetValue(line.Nodes[i], out var c); meet[line.Nodes[i]] = c + (i == 0 || i == line.Nodes.Length - 1 ? 1 : 2); }
            var ends = new Dictionary<long, List<Leg>>();
            var legs = new List<Leg>();
            foreach (var line in rails)
            {
                var start = 0;
                for (var i = 1; i < line.Nodes.Length; i++)
                {
                    if (i < line.Nodes.Length - 1 && meet[line.Nodes[i]] <= 2) continue;
                    var part = new OsmLine { Kind = line.Kind, Name = line.Name, Bridge = line.Bridge, Tunnel = line.Tunnel, Nodes = line.Nodes.Skip(start).Take(i - start + 1).ToArray(), Points = line.Points.Skip(start).Take(i - start + 1).ToArray() };
                    start = i;
                    var a = new Leg { Line = part, Forward = true }; var b = new Leg { Line = part, Other = a }; a.Other = b;
                    foreach (var (leg, node) in new[] { (a, part.Nodes[0]), (b, part.Nodes[part.Nodes.Length - 1]) })
                    {
                        leg.Away = Along(part, leg.Forward, 30);
                        legs.Add(leg);
                        if (!ends.TryGetValue(node, out var list)) ends[node] = list = new List<Leg>();
                        list.Add(leg);
                    }
                }
            }
            // The two that go on straightest belong together, then the next two (a crossing).
            foreach (var (node, list) in ends)
            {
                var place = list[0].Forward ? list[0].Line.Points[0] : list[0].Line.Points[list[0].Line.Points.Length - 1];
                var free = list.ToList();
                while (free.Count > 1)
                {
                    var best = (A: (Leg)null, B: (Leg)null, Bend: double.MaxValue);
                    for (var i = 0; i < free.Count; i++) for (var j = i + 1; j < free.Count; j++) { var bend = Bend(free[i].Away - place, free[j].Away - place); if (bend < best.Bend) best = (free[i], free[j], bend); }
                    if (best.Bend > 60 * Math.PI / 180) break;
                    best.A.On = best.B; best.B.On = best.A;
                    free.Remove(best.A); free.Remove(best.B);
                }
            }
            foreach (var seed in legs)
            {
                if (seed.Used) continue;
                var first = seed; var turns = 0;
                while (first.On != null && first.On.Other != seed && turns++ < 100000) first = first.On.Other;
                var track = new OsmTrack();
                for (var leg = first; leg != null && !leg.Used; leg = leg.Other.On)
                {
                    leg.Used = leg.Other.Used = true;
                    var points = leg.Forward ? leg.Line.Points : leg.Line.Points.Reverse().ToArray();
                    var nodes = leg.Forward ? leg.Line.Nodes : leg.Line.Nodes.Reverse().ToArray();
                    for (var i = track.Points.Count == 0 ? 0 : 1; i < points.Length; i++)
                    {
                        if (track.Points.Count > 0) track.OffGround.Add(leg.Line.Bridge || leg.Line.Tunnel);
                        track.Points.Add(points[i]); track.Nodes.Add(nodes[i]);
                    }
                    if (track.Name.Length == 0) track.Name = leg.Line.Name;
                }
                if (track.Points.Count > 1) Tracks.Add(track);
            }
            // A line that ends on another one: a switch.
            var on = new Dictionary<long, List<OsmTrack>>();
            foreach (var track in Tracks) for (var i = 1; i < track.Nodes.Count - 1; i++) if (meet[track.Nodes[i]] > 2) { if (!on.TryGetValue(track.Nodes[i], out var list)) on[track.Nodes[i]] = list = new List<OsmTrack>(); list.Add(track); }
            foreach (var track in Tracks)
                foreach (var end in new[] { false, true })
                {
                    var node = track.Nodes[end ? track.Nodes.Count - 1 : 0];
                    if (!on.TryGetValue(node, out var list)) continue;
                    var place = track.Points[end ? track.Points.Count - 1 : 0];
                    var away = Along(track.Points, !end, 40) - place;
                    var made = new OsmSwitch { At = place, Node = node, Branch = track, Heading = Math.Atan2(away.E, away.N), Angle = 180 };
                    foreach (var through in list)
                    {
                        var k = through.Nodes.IndexOf(node);
                        foreach (var next in new[] { Ahead(through.Points, k, 1, 40), Ahead(through.Points, k, -1, 40) })
                        {
                            var angle = (Math.PI - Bend(next - place, away)) * 180 / Math.PI;
                            if (angle < made.Angle) { made.Angle = angle; made.Through = through; }
                        }
                    }
                    if (made.Through == null) continue;
                    if (end) track.To = made; else track.From = made;
                    made.Through.Switches.Add(made); Switches.Add(made);
                }
        }

        /// <summary>How much a line bends that comes in along one direction and leaves along the other, both seen from the middle: 0 = straight on.</summary>
        static double Bend(MapPoint a, MapPoint b)
        {
            var cos = (a.E * b.E + a.N * b.N) / Math.Max(1e-9, a.Length * b.Length);
            return Math.PI - Math.Acos(Math.Max(-1, Math.Min(1, cos)));
        }

        static MapPoint Along(OsmLine line, bool forward, double metres) => Along(line.Points, forward, metres);
        static MapPoint Along(IList<MapPoint> points, bool forward, double metres) => Ahead(points, forward ? 0 : points.Count - 1, forward ? 1 : -1, metres);

        /// <summary>The place some way along a line from one of its points.</summary>
        static MapPoint Ahead(IList<MapPoint> points, int from, int way, double metres)
        {
            var i = from;
            while (i + way >= 0 && i + way < points.Count)
            {
                var d = points[i].DistanceTo(points[i + way]);
                if (d >= metres) return points[i] + (points[i + way] - points[i]) * (metres / d);
                metres -= d; i += way;
            }
            return points[i];
        }

        /// <summary>The line nearest to a place, or null when none is within reach.</summary>
        public (OsmTrack Track, int Index, double Off)? At(MapPoint p, double reach)
        {
            OsmTrack best = null; var off = reach;
            foreach (var track in Tracks) for (var i = 0; i + 1 < track.Points.Count; i++) { var d = Off(p, track.Points[i], track.Points[i + 1], out _); if (d < off) { off = d; best = track; } }
            if (best == null) return null;
            var (index, _) = best.Line.Nearest(p);
            return (best, index, off);
        }

        /// <summary>The part of a line through one of its points that lies in that point's tile, no longer than most.</summary>
        public static (int From, int To) InTile(OsmTrack track, int index, double most)
        {
            var line = track.Line; var p = line.Points[index]; var from = index; var to = index;
            bool Same(int i) => line.Points[i].TileX == p.TileX && line.Points[i].TileZ == p.TileZ;
            var steps = (int)(most / line.Step);
            while (true)
            {
                var more = false;
                if (from > 0 && Same(from - 1) && to - from < steps) { from--; more = true; }
                if (to < line.Points.Length - 1 && Same(to + 1) && to - from < steps) { to++; more = true; }
                if (!more) return (from, to);
            }
        }

        /// <summary>Bumps of the ground shorter than about twice this are smoothed out.</summary>
        public static double HeightSmoothM = 400;

        /// <summary>
        /// Spikes for part of a line. The ground gives the heights (null = not known there): smoothed, nowhere steeper than maxGrade (0.01 = 1 %).
        /// An end that joins track has its height fixed. first / last are left out near a switch (skipStart / skipEnd metres), where the switch gives the line.
        /// </summary>
        public static OsmSpikePath Spikes(OsmTrack track, int from, int to, Func<MapPoint, double?> ground, double maxGrade, double? startHeight = null, double? endHeight = null, double skipStart = 0, double skipEnd = 0)
        {
            var line = track.Line; var path = new OsmSpikePath { Track = track };
            var n = to - from + 1; if (n < 2) return path;
            // Smoothed from further out, so that two neighbouring parts have the same height where they meet.
            var out1 = Math.Min(from, (int)(3 * HeightSmoothM / line.Step)); var out2 = Math.Min(line.Points.Length - 1 - to, (int)(3 * HeightSmoothM / line.Step));
            var all = n + out1 + out2; var weight = new double[all]; var weighted = new double[all]; var bare = new double?[all];
            for (var i = 0; i < all; i++)
            {
                var k = from - out1 + i; bare[i] = ground(line.Points[k]);
                if (bare[i] == null && k >= from && k <= to) path.NoGround = true;
                if (bare[i] == null || line.OffGround[k]) continue;
                weight[i] = 1; weighted[i] = bare[i].Value;
            }
            if (weight.All(w => w == 0)) { for (var i = 0; i < all; i++) { weight[i] = 1e-3; weighted[i] = 1e-3 * (startHeight ?? endHeight ?? 0); } }
            var h = FittedLine.Whittaker(weight, weighted, Math.Pow(HeightSmoothM / line.Step / Math.PI, 4), 2);
            void Fix(int i, double? to2) { if (to2.HasValue) { var add = to2.Value - h[i]; for (var j = 0; j < all; j++) h[j] += add * Math.Exp(-Math.Abs(j - i) * line.Step / 150); } }
            Fix(out1, startHeight); Fix(out1 + n - 1, endHeight);
            // Halfway between the lowest line over it and the highest line under it that keep the grade.
            var g = maxGrade * line.Step; var over = (double[])h.Clone(); var under = (double[])h.Clone();
            for (var i = 1; i < all; i++) { over[i] = Math.Max(over[i], over[i - 1] - g); under[i] = Math.Min(under[i], under[i - 1] + g); }
            for (var i = all - 2; i >= 0; i--) { over[i] = Math.Max(over[i], over[i + 1] - g); under[i] = Math.Min(under[i], under[i + 1] + g); }
            for (var i = 0; i < all; i++) h[i] = (over[i] + under[i]) / 2;
            h = h.Skip(out1).Take(n).ToArray();
            if (startHeight.HasValue) for (var i = 0; i < n; i++) h[i] = Math.Max(startHeight.Value - g * i, Math.Min(startHeight.Value + g * i, h[i]));
            if (endHeight.HasValue && !startHeight.HasValue) for (var i = 0; i < n; i++) h[i] = Math.Max(endHeight.Value - g * (n - 1 - i), Math.Min(endHeight.Value + g * (n - 1 - i), h[i]));

            // A spike where the line has turned 6 degrees, the grade line would be 5 cm off, or after 150 m.
            var begin = Math.Min(n - 1, (int)Math.Round(skipStart / line.Step)); var finish = Math.Max(begin, n - 1 - (int)Math.Round(skipEnd / line.Step));
            var chosen = new List<int> { begin }; var last = begin;
            for (var i = begin + 1; i <= finish; i++)
            {
                var turn = Math.Abs(Math.IEEERemainder(line.Heading(from + i) - line.Heading(from + last), 2 * Math.PI)) * 180 / Math.PI;
                var bad = turn > 6 || (i - last) * line.Step > 150;
                for (var k = last + 1; k < i && !bad; k++) bad = Math.Abs(h[last] + (h[i] - h[last]) * (k - last) / (i - last) - h[k]) > 0.05;
                if (bad && (i - 1 - last) * line.Step >= 15 || i == finish) { var at = i == finish ? i : i - 1; if (at > last) { chosen.Add(at); last = at; } }
            }
            // No short piece at the end.
            if (chosen.Count > 2 && (chosen[chosen.Count - 1] - chosen[chosen.Count - 2]) * line.Step < 15) chosen.RemoveAt(chosen.Count - 2);
            foreach (var i in chosen) path.Spikes.Add(new OsmSpike { At = line.Points[from + i], Height = h[i], Heading = line.Heading(from + i) });
            for (var i = begin; i <= finish; i++)
            {
                path.SmallestRadius = Math.Min(path.SmallestRadius, line.Radius(from + i));
                if (i > begin) path.SteepestGrade = Math.Max(path.SteepestGrade, Math.Abs(h[i] - h[i - 1]) / line.Step);
                var b = bare[out1 + i]; if (b == null || line.OffGround[from + i]) continue;
                path.Fill = Math.Max(path.Fill, h[i] - b.Value); path.Cut = Math.Max(path.Cut, b.Value - h[i]);
            }
            path.Length = (finish - begin) * line.Step;
            return path;
        }
    }
}
