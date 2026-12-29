// ORE - Other Route Editor
// File: TrackDb/SplinePath.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-18 14:16 UTC  Created (P3 splines, user design). The geometry behind Spike path and Smooth:
//                           Spike          a clicked point (tile, position; Y = height, so track can be lofted)
//                           InsertIndex    where a new spike joins the path: the place that lengthens it least (start,
//                                          end, or between two spikes) (user: spike N may go between existing spikes)
//                           Problem        the path may not cross itself or double back, nor pass the length limit
//                           Curve          a smooth line through the spikes (centripetal Catmull-Rom), with the start /
//                                          end direction fixed when the path starts or ends on an open track end
//                           March          the line turned into equal steps of dynamic track: each step a straight or a
//                                          curve aimed at the line (a circular arc whose chord meets the line one step on),
//                                          the change of curve angle per step capped (easements, "Smooth curve"),
//                                          grade per group of 5 steps (one Dyntrack) capped in change ("Smooth angle");
//                                          with an end target the last steps are trimmed so the end lands on it.
//   2026-12-18 14:20 UTC  March aims by pure pursuit (a point a few steps ahead) so the curvature-change cap does not
//                         overshoot; the end target is reached by an equal-tangent biarc over the last ~40 m (lands within
//                         a few mm / 0.03 deg in the harness). SplineRun.LineLength (length of the spike line) so callers
//                         can warn when the limits make the track wander far off it.
//   2026-12-18 15:52 UTC  SmoothRun (user: Smooth made a new curve, not a flatter one): steps take the line's own heading
//                         change, eased by zero-phase averaging until no step changes curve angle by more than the cap (no
//                         chasing, so no lag); a constant + linear curvature correction and a length scale (damped Newton)
//                         land the end on the target; the last grade group meets the end height. March kept.
//   2026-12-18 23:28 UTC  User: spikes are points ON the track. ThroughSpikes: Bessel heading at each spike, an equal-tangent biarc per
//                         span on one grade, re-aimed per span until it lands on its spike (harness: all spikes within 1 mm).
//   2026-12-24 21:26 UTC  Smooth curve / Smooth angle: grade changes are spread over the whole run (EaseGrades). The limit on each change let the
//                         height fall behind the line, and the last piece made up all of it: grades of 15 % and more at the end.
//   2026-12-27 02:48 UTC  User: Straighten: a straight line between two ends with one curve at each end.
//   2026-12-27 02:57 UTC  User: consecutive spike paths as one: Together, and spikes that keep the direction of the track at a joint (Heading).
//   2026-12-27 02:59 UTC  Breaks: a new dynamic track at every spike.
//   2026-12-28 23:35 UTC  Smooth angle: grades are eased until none is over the ruling grade, where the length allows.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;

namespace ORE.TrackDb
{
    public sealed class Spike
    {
        public int TileX, TileZ;
        /// <summary>Position in the tile; Y is the absolute height of the track there.</summary>
        public Vector3 P;
        /// <summary>The direction the track has at this spike (radians, along the path), kept as it was built: the joint between two paths that
        /// are edited as one. It holds as long as this spike and its two neighbours (Before, After) stay where they are.</summary>
        public float? Heading;
        public Spike Before, After;
        public Spike Copy() => new Spike { TileX = TileX, TileZ = TileZ, P = P, Heading = Heading, Before = Before, After = After };
        public bool SameSpot(Spike o) => o != null && TileX == o.TileX && TileZ == o.TileZ && P == o.P;
        public override string ToString() => string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0} {1} {2:0.###} {3:0.###} {4:0.###}", TileX, TileZ, P.X, P.Y, P.Z);
    }

    /// <summary>The result of March.</summary>
    public sealed class SplineRun
    {
        public readonly List<(DynSection Section, float Rise)> Steps = new List<(DynSection, float)>();
        /// <summary>Steps that begin at a spike.</summary>
        public readonly List<int> Breaks = new List<int>();
        public TrackPose Start;
        /// <summary>Where the last step ends (horizontal pose, height from the grades).</summary>
        public TrackPose End;
        public float Length;
        /// <summary>Distance and heading error (degrees) from the end target, when there is one.</summary>
        public float EndErrorM, EndErrorDeg;
        public float MinRadius = float.MaxValue;
        public float MaxGradeChange;
        /// <summary>Horizontal length of the line through the spikes.</summary>
        public float LineLength;
    }

    public static class SplinePath
    {
        public static Vector3 Rel(int tileX, int tileZ, Vector3 p, int originX, int originZ) =>
            new Vector3((tileX - originX) * TrackGeometry.TileSize + p.X, p.Y, (tileZ - originZ) * TrackGeometry.TileSize + p.Z);

        static Vector3 Rel(Spike s, int ox, int oz) => Rel(s.TileX, s.TileZ, s.P, ox, oz);

        static float Flat(Vector3 a, Vector3 b) => (float)Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

        public static float Length(IList<Spike> spikes)
        {
            if (spikes.Count < 2) return 0;
            var o = spikes[0];
            var sum = 0f;
            for (var i = 0; i + 1 < spikes.Count; i++)
                sum += Flat(Rel(spikes[i], o.TileX, o.TileZ), Rel(spikes[i + 1], o.TileX, o.TileZ));
            return sum;
        }

        /// <summary>Where a new spike goes: 0 = before the first, Count = after the last, i = between i-1 and i;
        /// the place that adds the least length. A fixed start (the path begins on an open end) keeps index 0 out.</summary>
        public static int InsertIndex(IList<Spike> spikes, Spike s, bool fixedStart, bool fixedEnd)
        {
            if (spikes.Count == 0) return 0;
            if (spikes.Count == 1) return 1;
            var o = spikes[0];
            var p = Rel(s, o.TileX, o.TileZ);
            var pts = spikes.Select(x => Rel(x, o.TileX, o.TileZ)).ToList();
            var best = fixedEnd ? -1 : spikes.Count;
            var bestAdd = fixedEnd ? float.MaxValue : Flat(pts[pts.Count - 1], p);
            if (!fixedStart)
            {
                var add = Flat(pts[0], p);
                if (add < bestAdd) { bestAdd = add; best = 0; }
            }
            for (var i = 1; i < pts.Count; i++)
            {
                var add = Flat(pts[i - 1], p) + Flat(p, pts[i]) - Flat(pts[i - 1], pts[i]);
                if (add < bestAdd) { bestAdd = add; best = i; }
            }
            return best < 0 ? spikes.Count - 1 : best;
        }

        static bool SegmentsCross(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            float Cross(Vector3 o, Vector3 p, Vector3 q) => (p.X - o.X) * (q.Z - o.Z) - (p.Z - o.Z) * (q.X - o.X);
            var d1 = Cross(c, d, a); var d2 = Cross(c, d, b); var d3 = Cross(a, b, c); var d4 = Cross(a, b, d);
            return (d1 > 0 && d2 < 0 || d1 < 0 && d2 > 0) && (d3 > 0 && d4 < 0 || d3 < 0 && d4 > 0);
        }

        /// <summary>Why the spikes can't make a path (crosses itself, doubles back, too long), or null.</summary>
        public static string Problem(IList<Spike> spikes, float maxLength)
        {
            if (spikes.Count < 2) return null;
            var o = spikes[0];
            var pts = spikes.Select(x => Rel(x, o.TileX, o.TileZ)).ToList();
            for (var i = 0; i + 1 < pts.Count; i++)
                if (Flat(pts[i], pts[i + 1]) < 0.5f) return "two spikes are on top of each other";
            for (var i = 1; i + 1 < pts.Count; i++)
            {
                var a = pts[i] - pts[i - 1]; var b = pts[i + 1] - pts[i];
                a.Y = b.Y = 0;
                if (a.LengthSquared() > 0 && b.LengthSquared() > 0 && Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b)) < -0.5f)
                    return "the path doubles back at spike " + (i + 1);
            }
            for (var i = 0; i + 1 < pts.Count; i++)
                for (var j = i + 2; j + 1 < pts.Count; j++)
                    if (SegmentsCross(pts[i], pts[i + 1], pts[j], pts[j + 1]))
                        return "the path crosses itself";
            var length = Length(spikes);
            if (length > maxLength) return string.Format(System.Globalization.CultureInfo.InvariantCulture, "the path is {0:0} m, longer than {1:0} m", length, maxLength);
            return null;
        }

        /// <summary>
        /// Spike path (user): the track runs exactly through every spike. Each spike gets a heading (Bessel: the chords to
        /// its neighbours weighted by the opposite chord's length; a free end mirrors its neighbour so the first / last span
        /// is one arc; a fixed end keeps the open end's heading), and each span between two spikes is an equal-tangent biarc
        /// on one grade from spike height to spike height. Headings match at every spike, so the joins are seamless.
        /// pts are relative to (tileX, tileZ); startAY / endAY = fixed leaving / arriving headings. Null with a reason.
        /// With a catalog each span is laid from where the previous one really ends and re-aimed until it lands on its
        /// spike (grades bend the plan a little), so the spikes are met within a few mm.
        /// </summary>
        public static SplineRun ThroughSpikes(int tileX, int tileZ, IList<Vector3> pts, float? startAY, float? endAY, out string problem, TsectionCatalog catalog = null, bool road = false, IList<float?> headings = null)
        {
            problem = null;
            var run = new SplineRun();
            var n = pts.Count;
            if (n < 2) return run;
            var p = pts.Select(v => new Vector2(v.X, v.Z)).ToList();
            var u = new Vector2[n - 1];
            var len = new float[n - 1];
            for (var i = 0; i + 1 < n; i++)
            {
                var c = p[i + 1] - p[i];
                len[i] = c.Length();
                if (len[i] < 0.05f) { problem = "spikes " + (i + 1) + " and " + (i + 2) + " are on top of each other"; return null; }
                u[i] = c / len[i];
            }
            float Heading(Vector2 d) => (float)Math.Atan2(d.X, d.Y);
            Vector2 Dir(float ay) => new Vector2((float)Math.Sin(ay), (float)Math.Cos(ay));
            Vector2 Mirror(Vector2 t, Vector2 chord) => 2 * Vector2.Dot(chord, t) * chord - t;
            var h = new float[n];
            for (var i = 1; i + 1 < n; i++)
            {
                var t = u[i - 1] * len[i] + u[i] * len[i - 1];
                h[i] = t.LengthSquared() > 1e-10f ? Heading(t) : Heading(u[i]);
            }
            if (headings != null) for (var i = 1; i + 1 < n; i++) h[i] = headings[i] ?? h[i];
            if (n == 2)
            {
                if (startAY.HasValue && endAY.HasValue) { h[0] = startAY.Value; h[1] = endAY.Value; }
                else if (startAY.HasValue) { h[0] = startAY.Value; h[1] = Heading(Mirror(Dir(h[0]), u[0])); }
                else if (endAY.HasValue) { h[1] = endAY.Value; h[0] = Heading(Mirror(Dir(h[1]), u[0])); }
                else h[0] = h[1] = Heading(u[0]);
            }
            else
            {
                h[0] = startAY ?? Heading(Mirror(Dir(h[1]), u[0]));
                h[n - 1] = endAY ?? Heading(Mirror(Dir(h[n - 2]), u[n - 2]));
            }
            if (headings != null) { h[0] = headings[0] ?? h[0]; h[n - 1] = headings[n - 1] ?? h[n - 1]; }
            float? lastRise = null;
            run.Start = new TrackPose(tileX, tileZ, pts[0], 0, h[0], 0);
            var at = run.Start;
            for (var i = 0; i + 1 < n; i++)
            {
                var spike = new TrackPose(tileX, tileZ, pts[i + 1], 0, 0, 0);
                var aim = spike;
                List<DynSection> chosen = null;
                var rise = 0f;
                for (var iteration = 0; iteration < (catalog == null ? 1 : 6); iteration++)
                {
                    var d3 = TrackGeometry.Delta(at, aim);
                    var sections = DynamicTrackPlan.BiarcSections(at.AY, new Vector2(d3.X, d3.Z), h[i + 1], out var why);
                    if (sections == null)
                    {
                        if (why != null && why.Contains("behind")) why = "the track would have to turn back";
                        problem = "between spikes " + (i + 1) + " and " + (i + 2) + ": " + why + " (move or add a spike)";
                        return null;
                    }
                    var horizontal = sections.Sum(x => x.Length);
                    var pitch = (float)Math.Atan2(d3.Y, horizontal);
                    var scale = 1 / (float)Math.Cos(pitch);
                    rise = (float)Math.Sin(pitch);
                    chosen = sections.Select(x => x.Curve ? DynSection.Arc(x.A, x.R * scale) : DynSection.Straight(x.A * scale)).ToList();
                    if (catalog == null) break;
                    var placed = DynamicTrackPlan.Place(at, chosen, rise, catalog, road);
                    if (placed == null) break;
                    var miss = TrackGeometry.Delta(placed.End, spike);
                    if (miss.Length() < 0.002f || iteration == 5) { at = placed.End; break; }
                    aim.P += miss;
                }
                if (catalog == null)
                    at = new TrackPose(tileX, tileZ, pts[i + 1], 0, h[i + 1], 0);
                run.Breaks.Add(run.Steps.Count);
                foreach (var scaled in chosen)
                {
                    run.Steps.Add((scaled, rise));
                    run.Length += scaled.Length;
                    if (scaled.Curve) run.MinRadius = Math.Min(run.MinRadius, scaled.R);
                }
                if (lastRise.HasValue) run.MaxGradeChange = Math.Max(run.MaxGradeChange, Math.Abs(rise - lastRise.Value));
                lastRise = rise;
                run.LineLength += len[i];
            }
            run.Start.AX = TrackGrade.AxOfRise(run.Steps.Count > 0 ? run.Steps[0].Rise : 0);
            run.End = at;
            return run;
        }

        /// <summary>From now on the kept directions depend on the neighbours the spikes have now.</summary>
        public static void KeepHeadings(IList<Spike> spikes)
        {
            for (var i = 1; i + 1 < spikes.Count; i++)
                if (spikes[i].Heading.HasValue) { spikes[i].Before = spikes[i - 1].Copy(); spikes[i].After = spikes[i + 1].Copy(); }
        }

        /// <summary>The kept directions that still hold, null for the other spikes.</summary>
        public static float?[] Headings(IList<Spike> spikes)
        {
            var result = new float?[spikes.Count];
            for (var i = 1; i + 1 < spikes.Count; i++)
                if (spikes[i].Heading.HasValue && (spikes[i].Before == null || spikes[i].Before.SameSpot(spikes[i - 1])) && (spikes[i].After == null || spikes[i].After.SameSpot(spikes[i + 1])))
                    result[i] = spikes[i].Heading;
            return result;
        }

        /// <summary>
        /// Paths that join end to end, as one (user). Each has its spikes, its fixed ends and the places where its track starts and ends now
        /// (all facing along it), and Reversed when it runs the other way. The spike at a joint keeps the direction of the track there, so
        /// the line stays as it is until a spike near it is changed.
        /// </summary>
        public static (List<Spike> Spikes, TrackPose? Start, TrackPose? End) Together(IList<(IList<Spike> Spikes, TrackPose? Start, TrackPose? End, TrackPose From, TrackPose To, bool Reversed)> paths)
        {
            var spikes = new List<Spike>();
            TrackPose? start = null, end = null;
            TrackPose? Turned(TrackPose? pose) => pose.HasValue ? TrackGeometry.Reverse(pose.Value) : (TrackPose?)null;
            var joint = default(TrackPose);
            for (var i = 0; i < paths.Count; i++)
            {
                var path = paths[i];
                var own = path.Spikes.Select(s => { var c = s.Copy(); c.Before = c.After = null; if (path.Reversed && c.Heading.HasValue) c.Heading = MathHelper.WrapAngle(c.Heading.Value + MathHelper.Pi); return c; });
                if (path.Reversed) own = own.Reverse();
                if (i == 0) start = path.Reversed ? Turned(path.End) : path.Start;
                else
                {
                    spikes[spikes.Count - 1] = new Spike { TileX = joint.TileX, TileZ = joint.TileZ, P = joint.P, Heading = joint.AY };
                    own = own.Skip(1);
                }
                spikes.AddRange(own);
                end = path.Reversed ? Turned(path.Start) : path.End;
                joint = path.Reversed ? TrackGeometry.Reverse(path.From) : path.To;
            }
            KeepHeadings(spikes);
            return (spikes, start, end);
        }

        /// <summary>
        /// Straighten track (user): a straight line between two ends, with one curve at each end that turns from the direction of the
        /// joining track into the line. The curves have the given radius; where the line would then be less than a third of the
        /// whole, a smaller one that fits (used). One even grade from end to end. An end without a direction gets no curve.
        /// </summary>
        public static SplineRun Straighten(int tileX, int tileZ, Vector3 start, float? startAY, Vector3 end, float? endAY, float radius, out float used, out string problem, TsectionCatalog catalog = null, bool road = false)
        {
            used = Math.Max(SmallestEndRadius, radius);
            problem = null;
            var way = new Vector2(end.X - start.X, end.Z - start.Z);
            if (way.Length() < 1) { problem = "the ends are too close together"; return null; }
            // A curve: its turn, length and the way across it. One that hardly turns is made wider, so that it is not shorter than 2 m.
            (float Turn, float Length, Vector2 Across) Bend(float from, float to, float r)
            {
                var turn = MathHelper.WrapAngle(to - from);
                if (Math.Abs(turn) < 1e-4f) return (0, 0, Vector2.Zero);
                r = Math.Max(r, 2 / Math.Abs(turn));
                var middle = from + turn / 2;
                return (turn, r * Math.Abs(turn), new Vector2((float)Math.Sin(middle), (float)Math.Cos(middle)) * (2 * r * (float)Math.Sin(Math.Abs(turn) / 2)));
            }
            for (; ; used = Math.Max(SmallestEndRadius, used * 0.9f))
            {
                // The line's heading: what is left of the way when both curves are taken off.
                var heading = (float)Math.Atan2(way.X, way.Y);
                var straight = way;
                var steady = false;
                (float Turn, float Length, Vector2 Across) first = default, last = default;
                for (var i = 0; i < 60 && !steady; i++)
                {
                    first = Bend(startAY ?? heading, heading, used);
                    last = Bend(heading, endAY ?? heading, used);
                    straight = way - first.Across - last.Across;
                    var next = (float)Math.Atan2(straight.X, straight.Y);
                    var off = Math.Abs(MathHelper.WrapAngle(next - heading));
                    if (off > 1.5f) break;
                    heading = next;
                    steady = off < 1e-6f;
                }
                var length = straight.Length();
                var total = first.Length + length + last.Length;
                if (steady && Math.Abs(first.Turn) < 1.6f && Math.Abs(last.Turn) < 1.6f && Vector2.Dot(straight, way) > 0 && length >= total / 3)
                {
                    var points = new List<Vector3> { start };
                    var headings = new List<float?> { startAY ?? heading };
                    Vector3 On(Vector2 off, float along) => new Vector3(start.X + off.X, start.Y + (end.Y - start.Y) * along / total, start.Z + off.Y);
                    if (first.Turn != 0) { points.Add(On(first.Across, first.Length)); headings.Add(heading); }
                    if (last.Turn != 0) { points.Add(On(first.Across + straight, first.Length + length)); headings.Add(heading); }
                    points.Add(end);
                    headings.Add(endAY ?? heading);
                    return ThroughSpikes(tileX, tileZ, points, startAY, endAY, out problem, catalog, road, headings);
                }
                if (used <= SmallestEndRadius) { problem = "the ends point too far away from the straight line between them"; return null; }
            }
        }

        const float SmallestEndRadius = 20;

        /// <summary>Dense points (about every spacing metres) on a centripetal Catmull-Rom line through pts (relative
        /// coordinates). startDir / endDir (horizontal, unit) fix the direction at the ends.</summary>
        public static List<Vector3> Curve(IList<Vector3> pts, Vector3? startDir, Vector3? endDir, float spacing = 0.5f)
        {
            var result = new List<Vector3>();
            if (pts.Count == 0) return result;
            if (pts.Count == 1) { result.Add(pts[0]); return result; }
            var list = new List<Vector3>(pts);
            var first = Flat(pts[0], pts[1]);
            var last = Flat(pts[pts.Count - 2], pts[pts.Count - 1]);
            list.Insert(0, startDir.HasValue ? pts[0] - startDir.Value * first : pts[0] * 2 - pts[1]);
            list.Add(endDir.HasValue ? pts[pts.Count - 1] + endDir.Value * last : pts[pts.Count - 1] * 2 - pts[pts.Count - 2]);
            for (var i = 1; i + 2 < list.Count; i++)
            {
                var p0 = list[i - 1]; var p1 = list[i]; var p2 = list[i + 1]; var p3 = list[i + 2];
                float T(Vector3 a, Vector3 b) => Math.Max(1e-3f, (float)Math.Sqrt(Vector3.Distance(a, b)));
                var t0 = 0f; var t1 = t0 + T(p0, p1); var t2 = t1 + T(p1, p2); var t3 = t2 + T(p2, p3);
                var n = Math.Max(2, (int)Math.Ceiling(Flat(p1, p2) / spacing));
                for (var k = i == 1 ? 0 : 1; k <= n; k++)
                {
                    var t = t1 + (t2 - t1) * k / n;
                    var a1 = (t1 - t) / (t1 - t0) * p0 + (t - t0) / (t1 - t0) * p1;
                    var a2 = (t2 - t) / (t2 - t1) * p1 + (t - t1) / (t2 - t1) * p2;
                    var a3 = (t3 - t) / (t3 - t2) * p2 + (t - t2) / (t3 - t2) * p3;
                    var b1 = (t2 - t) / (t2 - t0) * a1 + (t - t0) / (t2 - t0) * a2;
                    var b2 = (t3 - t) / (t3 - t1) * a2 + (t - t1) / (t3 - t1) * a3;
                    result.Add((t2 - t) / (t2 - t1) * b1 + (t - t1) / (t2 - t1) * b2);
                }
            }
            return result;
        }

        /// <summary>Unit horizontal direction of a track pose (relative coordinates).</summary>
        public static Vector3 Direction(in TrackPose pose)
        {
            var flat = new TrackPose(pose.TileX, pose.TileZ, pose.P, 0, pose.AY, 0);
            var d = TrackGeometry.Delta(flat, TrackGeometry.Advance(flat, UnitStraight, 1));
            d.Y = 0;
            return d.LengthSquared() > 0 ? Vector3.Normalize(d) : Vector3.UnitZ;
        }

        static readonly SectionGeom UnitStraight = new SectionGeom { StraightLength = 1 };

        /// <summary>Point at arc length s on a polyline with cumulative lengths.</summary>
        static Vector3 At(List<Vector3> dense, float[] cumulative, float s)
        {
            if (s <= 0) return dense[0];
            var total = cumulative[cumulative.Length - 1];
            if (s >= total) return dense[dense.Count - 1];
            var i = Array.BinarySearch(cumulative, s);
            if (i >= 0) return dense[i];
            i = ~i;
            var f = (s - cumulative[i - 1]) / Math.Max(1e-6f, cumulative[i] - cumulative[i - 1]);
            return Vector3.Lerp(dense[i - 1], dense[i], f);
        }

        /// <summary>
        /// Steps of dynamic track following dense (relative to start's tile) from start (its heading; height = start.P.Y).
        /// step = section length; maxTurnChangeRad caps the change of curve angle from one step to the next; group steps
        /// share a grade whose change is capped by maxRiseChange (rise per metre). endTarget: the pose the run must end
        /// on, facing along it (the reverse of an open end's outward pose); the last steps are trimmed to land on it.
        /// </summary>
        /// <summary>
        /// Smooth curve / Smooth angle: steps of dynamic track that reproduce the line's own curvature (no chasing, so
        /// no lag), with the curvature eased (smoothCurve: repeated zero-phase averaging until no step changes the curve
        /// angle by more than maxTurnChangeRad) and the grade per group capped by maxRiseChange. With an end target, a
        /// small constant + linear curvature correction and a length scale (Newton) land the end on it; the last group's
        /// grade meets its height.
        /// </summary>
        public static SplineRun SmoothRun(TrackPose start, List<Vector3> dense, float step, float maxTurnChangeRad, bool smoothCurve, float maxRiseChange, int group, TrackPose? endTarget, float startRise = 0, float steepest = 0)
        {
            var run = new SplineRun { Start = start };
            if (dense.Count < 2 || step <= 0.1f) return run;
            var cumulative = new float[dense.Count];
            for (var i = 1; i < dense.Count; i++) cumulative[i] = cumulative[i - 1] + Flat(dense[i - 1], dense[i]);
            var total = cumulative[cumulative.Length - 1];
            run.LineLength = total;
            if (total < 0.2f) return run;
            var count = Math.Max(1, (int)Math.Round(total / step));
            var stepLength = total / count;
            float HeadingAt(float s)
            {
                var a = At(dense, cumulative, Math.Max(0, s - 1));
                var b = At(dense, cumulative, Math.Min(total, s + 1));
                var d = b - a;
                return (float)Math.Atan2(d.X, d.Z);
            }
            // Heading convention of the poses (0 = north, clockwise), checked once.
            var startDir = Direction(start);
            var poseHeading = (float)Math.Atan2(startDir.X, startDir.Z);
            var headingOffset = MathHelper.WrapAngle(start.AY - poseHeading);   // AY = heading + offset
            var headings = new float[count + 1];
            for (var k = 0; k <= count; k++) headings[k] = HeadingAt(k * stepLength);
            headings[0] = poseHeading;
            if (endTarget.HasValue)
            {
                var endDir = Direction(endTarget.Value);
                headings[count] = (float)Math.Atan2(endDir.X, endDir.Z);
            }
            // Turn per step = heading change across the step (the chord of a circular arc turns half as much at its start,
            // so a step's arc turns the full heading change).
            var turns = new float[count];
            for (var i = 0; i < count; i++) turns[i] = MathHelper.WrapAngle(headings[i + 1] - headings[i]);
            if (smoothCurve && count > 2)
            {
                var work = new float[count];
                for (var iteration = 0; iteration < 20000; iteration++)
                {
                    var worst = 0f;
                    for (var i = 0; i + 1 < count; i++) worst = Math.Max(worst, Math.Abs(turns[i + 1] - turns[i]));
                    if (worst <= maxTurnChangeRad) break;
                    for (var i = 0; i < count; i++)
                    {
                        var before = turns[Math.Max(0, i - 1)];
                        var after = turns[Math.Min(count - 1, i + 1)];
                        work[i] = 0.25f * before + 0.5f * turns[i] + 0.25f * after;
                    }
                    Array.Copy(work, turns, count);
                }
            }
            // The side a positive curve angle turns to, in heading terms.
            var probe = TrackGeometry.Advance(new TrackPose(start.TileX, start.TileZ, start.P, 0, start.AY, 0), DynSection.Arc(0.1f, 10).Geom(0));
            var probeDir = Direction(probe);
            var positiveTurnsHeading = Math.Sign(MathHelper.WrapAngle((float)Math.Atan2(probeDir.X, probeDir.Z) - poseHeading));
            DynSection Section(float turn, float length) => Math.Abs(turn) < 1e-7f ? DynSection.Straight(length) : DynSection.Arc(Math.Sign(turn) * positiveTurnsHeading * Math.Abs(turn), length / Math.Abs(turn));
            TrackPose Flatten(TrackPose p) => new TrackPose(p.TileX, p.TileZ, new Vector3(p.P.X, 0, p.P.Z), 0, p.AY, 0);
            TrackPose Simulate(float a, float b, float c)
            {
                var pose = Flatten(start);
                for (var i = 0; i < count; i++)
                {
                    var t = turns[i] + a + b * ((count > 1 ? (float)i / (count - 1) : 0) - 0.5f);
                    pose = TrackGeometry.Advance(pose, Section(t, stepLength * c).Geom(0));
                }
                return pose;
            }
            float pa = 0, pb = 0, pc = 1;
            if (endTarget.HasValue)
            {
                var target = Flatten(endTarget.Value);
                const float headingWeight = 50f;
                Vector3 Error(float a, float b, float c)
                {
                    var e = Simulate(a, b, c);
                    var d = TrackGeometry.Delta(target, e);
                    return new Vector3(d.X, d.Z, headingWeight * MathHelper.WrapAngle(e.AY - target.AY));
                }
                for (var iteration = 0; iteration < 12; iteration++)
                {
                    var e0 = Error(pa, pb, pc);
                    if (e0.Length() < 1e-4f) break;
                    const float h = 1e-4f;
                    var ja = (Error(pa + h, pb, pc) - e0) / h;
                    var jb = (Error(pa, pb + h, pc) - e0) / h;
                    var jc = (Error(pa, pb, pc + h) - e0) / h;
                    var det = Vector3.Dot(ja, Vector3.Cross(jb, jc));
                    if (Math.Abs(det) < 1e-12f) break;
                    // Cramer: solve J * d = -e0.
                    var rhs = -e0;
                    var da = Vector3.Dot(rhs, Vector3.Cross(jb, jc)) / det;
                    var db = Vector3.Dot(ja, Vector3.Cross(rhs, jc)) / det;
                    var dc = Vector3.Dot(ja, Vector3.Cross(jb, rhs)) / det;
                    // Damped, so a far-off start can't throw it away.
                    var scale = 1f;
                    var limit = Math.Max(Math.Abs(da) / 0.05f, Math.Max(Math.Abs(db) / 0.1f, Math.Abs(dc) / 0.2f));
                    if (limit > 1) scale = 1 / limit;
                    pa += da * scale; pb += db * scale; pc += dc * scale;
                }
            }
            // Build with grades.
            var result = new List<(DynSection, float)>();
            var poseG = new TrackPose(start.TileX, start.TileZ, start.P, 0, start.AY, 0);
            var rise = startRise;
            var endY = endTarget.HasValue ? endTarget.Value.P.Y : dense[dense.Count - 1].Y;
            var hStep = stepLength * pc;
            DynSection StepSection(int i, float grade) =>
                Section(turns[i] + pa + pb * ((count > 1 ? (float)i / (count - 1) : 0) - 0.5f), hStep * (float)Math.Sqrt(1 + grade * grade));
            // One grade per group of steps (a Dyntrack has one grade).
            var groups = (count + group - 1) / group;
            var lengths = new float[groups];
            var grades = new float[groups];
            var fromY = start.P.Y;
            for (var k = 0; k < groups; k++)
            {
                var groupEnd = Math.Min(count, (k + 1) * group);
                lengths[k] = (groupEnd - k * group) * hStep;
                var toY = groupEnd == count ? endY : At(dense, cumulative, groupEnd * stepLength).Y;
                grades[k] = (toY - fromY) / lengths[k];
                fromY = toY;
            }
            EaseGrades(grades, lengths, endY - start.P.Y, startRise, endTarget.HasValue ? TrackGrade.RiseOfAx(endTarget.Value.AX) : (float?)null, maxRiseChange, steepest);
            for (var i = 0; i < count; i++)
            {
                if (i % group == 0)
                {
                    // Aimed again from where the track is, so rounding does not add up to a step at the end.
                    var k = i / group;
                    rise = k == groups - 1 ? (endY - poseG.P.Y) / lengths[k] : grades[k];
                    // A curve climbs a little less than its length says (its height follows the way straight on): make up for it.
                    var probeG = new TrackPose(poseG.TileX, poseG.TileZ, poseG.P, TrackGrade.AxOfRise(rise), poseG.AY, 0);
                    for (var n = i; n < Math.Min(count, i + group); n++)
                        probeG = TrackGeometry.Advance(probeG, StepSection(n, rise).Geom(0));
                    var climbed = probeG.P.Y - poseG.P.Y;
                    if (Math.Abs(climbed) > 1e-4f && Math.Abs(rise * lengths[k] / climbed - 1) < 0.2f) rise *= rise * lengths[k] / climbed;
                    poseG = new TrackPose(poseG.TileX, poseG.TileZ, poseG.P, TrackGrade.AxOfRise(rise), poseG.AY, 0);
                }
                var section = StepSection(i, rise);
                result.Add((section, rise));
                poseG = TrackGeometry.Advance(poseG, section.Geom(0));
            }
            if (endTarget.HasValue)
            {
                var t = endTarget.Value;
                run.EndErrorM = TrackGeometry.Distance(Flatten(poseG), Flatten(t));
                run.EndErrorDeg = Math.Abs(MathHelper.ToDegrees(MathHelper.WrapAngle(poseG.AY - t.AY)));
            }
            run.Steps.AddRange(result);
            run.End = poseG;
            run.Length = result.Sum(r => r.Item1.Length);
            var previousRise = startRise;
            foreach (var (section, stepRise) in result)
            {
                if (section.Curve) run.MinRadius = Math.Min(run.MinRadius, section.R);
                run.MaxGradeChange = Math.Max(run.MaxGradeChange, Math.Abs(stepRise - previousRise));
                previousRise = stepRise;
            }
            _ = headingOffset;
            return run;
        }

        /// <summary>Spread grade changes over the whole run until none is more than max (rise per metre), or as even as the length
        /// allows; the total climb stays exact. steepest: goes on until no grade is over it (0 = any). startRise / endRise = the grades of the track before and after.</summary>
        public static void EaseGrades(float[] grades, float[] lengths, float climb, float startRise, float? endRise, float max, float steepest = 0)
        {
            var n = grades.Length;
            if (max <= 0 && steepest <= 0 || n < 2) return;
            var total = lengths.Sum();
            var work = new float[n];
            for (var iteration = 0; iteration < 5000; iteration++)
            {
                var worst = Math.Abs(grades[0] - startRise);
                for (var i = 0; i + 1 < n; i++) worst = Math.Max(worst, Math.Abs(grades[i + 1] - grades[i]));
                if (endRise.HasValue) worst = Math.Max(worst, Math.Abs(endRise.Value - grades[n - 1]));
                if ((max <= 0 || worst <= max) && (steepest <= 0 || grades.All(g => Math.Abs(g) <= steepest))) return;
                double got = 0;
                for (var i = 0; i < n; i++)
                {
                    var before = i > 0 ? grades[i - 1] : startRise;
                    var after = i + 1 < n ? grades[i + 1] : endRise ?? grades[i];
                    work[i] = 0.25f * before + 0.5f * grades[i] + 0.25f * after;
                    got += (double)work[i] * lengths[i];
                }
                var fix = (float)((climb - got) / total);
                for (var i = 0; i < n; i++) grades[i] = work[i] + fix;
            }
        }

        public static SplineRun March(TrackPose start, List<Vector3> dense, float step, float maxTurnChangeRad, float maxRiseChange, int group, TrackPose? endTarget, float startRise = 0)
        {
            var run = new SplineRun { Start = start };
            if (dense.Count < 2 || step <= 0.1f) return run;
            var cumulative = new float[dense.Count];
            for (var i = 1; i < dense.Count; i++) cumulative[i] = cumulative[i - 1] + Flat(dense[i - 1], dense[i]);
            var total = cumulative[cumulative.Length - 1];
            run.LineLength = total;
            if (total < 0.2f) return run;
            var count = Math.Max(1, (int)Math.Round(total / step));
            var stepLength = total / count;   // equal steps that fill the line exactly
            // With an end target the last stretch is a biarc (two arcs meeting tangentially) that lands exactly on the
            // target's place and heading; the steps before it follow the line.
            var connectSteps = endTarget.HasValue ? Math.Min(count, Math.Max(4, (int)Math.Ceiling(40f / stepLength))) : 0;
            var marchSteps = count - connectSteps;
            var result = new List<(DynSection, float)>();
            var pose = new TrackPose(start.TileX, start.TileZ, start.P, 0, start.AY, 0);
            var previousTurn = 0f;
            var rise = startRise;
            int PlusSide(in TrackPose at)
            {
                var c0 = SplinePath.Rel(at.TileX, at.TileZ, at.P, start.TileX, start.TileZ);
                var dir0 = Direction(at);
                var probe = TrackGeometry.Advance(new TrackPose(at.TileX, at.TileZ, at.P, 0, at.AY, 0), DynSection.Arc(0.1f, 10).Geom(0));
                var pr = SplinePath.Rel(probe.TileX, probe.TileZ, probe.P, start.TileX, start.TileZ) - c0;
                return Math.Sign(dir0.X * pr.Z - dir0.Z * pr.X);   // the side a positive curve angle turns to
            }
            for (var i = 0; i < marchSteps; i++)
            {
                var c = SplinePath.Rel(pose.TileX, pose.TileZ, pose.P, start.TileX, start.TileZ);
                // Pure pursuit: aim at a point a few steps ahead on the line (smooth, does not overshoot under the
                // curvature-change cap), turn = step length x curvature of the arc through that point.
                var lookahead = Math.Max(3 * stepLength, 15f);
                var target = At(dense, cumulative, i * stepLength + lookahead);
                var dir = Direction(pose);
                var chord = target - c;
                chord.Y = 0;
                var turn = 0f;
                var chordLength = chord.Length();
                if (chordLength > 1e-3f)
                {
                    chord /= chordLength;
                    var cross = dir.X * chord.Z - dir.Z * chord.X;
                    var dot = MathHelper.Clamp(Vector3.Dot(dir, chord), -1f, 1f);
                    var alpha = (float)Math.Atan2(cross, dot);
                    turn = 2 * (float)Math.Sin(alpha) / chordLength * stepLength;   // positive = towards +cross side
                    if (Math.Abs(alpha) > MathHelper.PiOver2) turn = Math.Sign(alpha) * 2 * stepLength / chordLength;
                }
                turn = MathHelper.Clamp(turn, previousTurn - maxTurnChangeRad, previousTurn + maxTurnChangeRad);
                previousTurn = turn;
                if (i % group == 0)
                {
                    var groupEnd = Math.Min(marchSteps, i + group);
                    var wanted = (At(dense, cumulative, groupEnd * stepLength).Y - pose.P.Y) / ((groupEnd - i) * stepLength);
                    rise = maxRiseChange <= 0 ? wanted : MathHelper.Clamp(wanted, rise - maxRiseChange, rise + maxRiseChange);
                    pose = new TrackPose(pose.TileX, pose.TileZ, pose.P, TrackGrade.AxOfRise(rise), pose.AY, 0);
                }
                var slope = (float)Math.Sqrt(1 + rise * rise);   // keeps the horizontal step length on a grade
                var angle = Math.Sign(turn) == PlusSide(pose) ? Math.Abs(turn) : -Math.Abs(turn);
                var section = Math.Abs(turn) < 1e-6f ? DynSection.Straight(stepLength * slope) : DynSection.Arc(angle, stepLength * slope / Math.Abs(turn));
                result.Add((section, rise));
                pose = TrackGeometry.Advance(pose, section.Geom(0));
            }
            if (endTarget.HasValue)
            {
                var t = endTarget.Value;
                var p0 = SplinePath.Rel(pose.TileX, pose.TileZ, pose.P, start.TileX, start.TileZ);
                var p1 = SplinePath.Rel(t.TileX, t.TileZ, t.P, start.TileX, start.TileZ);
                var t0 = Direction(pose);
                var t1 = Direction(t);
                var v = p1 - p0; v.Y = 0;
                var flatP0 = new Vector3(p0.X, 0, p0.Z);
                var flatP1 = new Vector3(p1.X, 0, p1.Z);
                // Equal-tangent biarc: Q0 = P0 + d t0, Q1 = P1 - d t1 with |Q1 - Q0| = 2d; the arcs meet at (Q0 + Q1) / 2.
                var tt = Vector3.Dot(t0, t1);
                var vt = Vector3.Dot(v, t0 + t1);
                var vv = Vector3.Dot(v, v);
                float d;
                if (1 - tt < 1e-6f)
                    d = Math.Abs(vt) > 1e-6f ? vv / (2 * vt) : 0;
                else
                {
                    var aa = 2 * (1 - tt);
                    d = (-vt + (float)Math.Sqrt(Math.Max(0, vt * vt + aa * vv))) / aa;
                }
                var q0 = flatP0 + d * t0;
                var q1 = flatP1 - d * t1;
                var mid = (q0 + q1) / 2;
                var midDir = (q1 - q0).LengthSquared() > 1e-8f ? Vector3.Normalize(q1 - q0) : t0;
                var connectorLength = 0f;
                var arcs = new List<(float Angle, float Chord)>();
                foreach (var (from, dirFrom, to) in new[] { (flatP0, t0, mid), (mid, midDir, flatP1) })
                {
                    var chordVec = to - from;
                    var chordLength = chordVec.Length();
                    if (chordLength < 1e-4f) { arcs.Add((0, 0)); continue; }
                    var cv = chordVec / chordLength;
                    var theta = 2 * (float)Math.Atan2(dirFrom.X * cv.Z - dirFrom.Z * cv.X, MathHelper.Clamp(Vector3.Dot(dirFrom, cv), -1, 1));
                    arcs.Add((theta, chordLength));
                    connectorLength += Math.Abs(theta) < 1e-6f ? chordLength : chordLength * Math.Abs(theta) / (2 * (float)Math.Sin(Math.Abs(theta) / 2));
                }
                var finalRise = connectorLength > 0.1f ? (p1.Y - p0.Y) / connectorLength : 0;
                pose = new TrackPose(pose.TileX, pose.TileZ, pose.P, TrackGrade.AxOfRise(finalRise), pose.AY, 0);
                var slopeEnd = (float)Math.Sqrt(1 + finalRise * finalRise);
                foreach (var (theta, chordLength) in arcs)
                {
                    if (chordLength < 1e-4f) continue;
                    var arcLength = Math.Abs(theta) < 1e-6f ? chordLength : chordLength * Math.Abs(theta) / (2 * (float)Math.Sin(Math.Abs(theta) / 2));
                    var pieces = Math.Max(1, (int)Math.Round(arcLength / stepLength));
                    for (var k = 0; k < pieces; k++)
                    {
                        var part = theta / pieces;
                        var length = arcLength / pieces * slopeEnd;
                        var angle = Math.Sign(part) == PlusSide(pose) ? Math.Abs(part) : -Math.Abs(part);
                        var section = Math.Abs(part) < 1e-6f ? DynSection.Straight(length) : DynSection.Arc(angle, length / Math.Abs(part));
                        result.Add((section, finalRise));
                        pose = TrackGeometry.Advance(pose, section.Geom(0));
                    }
                }
                run.EndErrorM = TrackGeometry.Distance(new TrackPose(pose.TileX, pose.TileZ, new Vector3(pose.P.X, 0, pose.P.Z), 0, 0, 0),
                    new TrackPose(t.TileX, t.TileZ, new Vector3(t.P.X, 0, t.P.Z), 0, 0, 0));
                run.EndErrorDeg = Math.Abs(MathHelper.ToDegrees(MathHelper.WrapAngle(pose.AY - t.AY)));
            }
            var endPose = pose;
            run.Steps.AddRange(result);
            run.End = endPose;
            run.Length = result.Sum(r => r.Item1.Length);
            var previousRise = startRise;
            foreach (var (section, stepRise) in result)
            {
                if (section.Curve) run.MinRadius = Math.Min(run.MinRadius, section.R);
                run.MaxGradeChange = Math.Max(run.MaxGradeChange, Math.Abs(stepRise - previousRise));
                previousRise = stepRise;
            }
            return run;
        }
    }
}
