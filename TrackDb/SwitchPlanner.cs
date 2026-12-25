// ORE - Other Route Editor
// File: TrackDb/SwitchPlanner.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-24 19:03 UTC  Created (EXPERIMENTAL, user: Create dynamic switch on a standard static track piece: take its
//                         geometry, split it, dynamic track for the parts, then the new path). The layout work of a dynamic
//                         switch, moved out of Viewport/SpikeSwitchTool.cs so it can be tested without the 3D view:
//                         - CanSplit: which pieces can be cut (dynamic track; static track with one path or parallel paths).
//                         - Plan: parts before / after the junction, other parallel paths, junction paths, rest of the new path.
//                         Fixed on the way: each part takes the grade the track has where it starts (it was the grade at the
//                         start of the whole piece, wrong after a curve on a grade) and ends at the height of the old end; the
//                         rest of the new path still reaches the height of its end when the junction's grade differs from the
//                         spikes'; parts shorter than 0.5 m are not made (the junction takes them); more sections than one
//                         dynamic track may hold is a message.
//   2026-12-24 19:11 UTC  User: 20 m is no requirement, a switch can be as short as 5 m: it takes the set length, or less where the
//                         piece or the new path is shorter.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ORE.TrackDb
{
    /// <summary>What a dynamic switch puts in place of a track piece.</summary>
    public sealed class SwitchLayout
    {
        /// <summary>The old track before and after the junction (in the track database).</summary>
        public readonly List<DynObjectPlan> Parts = new List<DynObjectPlan>();
        /// <summary>The other parallel paths of a static piece, whole (in the track database).</summary>
        public readonly List<DynObjectPlan> Others = new List<DynObjectPlan>();
        /// <summary>The junction's paths: the old track over the switch, and the new path's first metres.</summary>
        public DynObjectPlan Main, Diverging;
        public List<DynSection> MainSections, DivergingSections;
        /// <summary>The new path after the junction.</summary>
        public List<DynObjectPlan> Rest = new List<DynObjectPlan>();
        /// <summary>Metres of the junction's main path.</summary>
        public float Length;
        /// <summary>Largest distance between an old end and the new track's end there, metres.</summary>
        public float EndError;
    }

    public static class SwitchPlanner
    {
        /// <summary>A sever point this near an end of the piece is that end, and no part shorter than this is made.</summary>
        public const float EndSnap = 0.5f;
        /// <summary>User: a switch can be as short as 5 m.</summary>
        public const float MinLength = 5f;
        const float MinParallel = 2f;
        const float MaxEndError = 0.1f;

        static string F(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

        /// <summary>null when a dynamic switch can cut this piece (layout filled), else why not.</summary>
        public static string CanSplit(TrackPiece piece, TsectionCatalog catalog, out PieceLayout layout)
        {
            layout = null;
            if (piece == null || catalog == null) return "it is not a track piece";
            if (piece.IsRoad) return "it is road, not track";
            var shape = piece.IsDynamic ? null : catalog.Shape(piece.ShapeIndex);
            if (shape != null && shape.TunnelShape) return "it is a tunnel piece (dynamic track has no tunnel)";
            if (shape != null && shape.RackShape) return "it is rack track";
            var found = TrackPieces.Layout(piece, catalog);
            if (found.Problem != null) return found.Problem;
            if (found.Paths.Count == 0 || found.Paths.Any(p => p.Count == 0 || Total(p) < 0.01f)) return "it has a path without track sections";
            if (found.Junctions.Count > 0) return "it is a switch itself";
            if (found.Paths.Count > 4) return "it has more than 4 paths";
            if (found.Paths.Count > 1)
            {
                var points = found.Paths.Select(Points).ToList();
                for (var i = 0; i < points.Count; i++)
                    for (var j = i + 1; j < points.Count; j++)
                        if (points[i].Any(a => points[j].Any(b => TrackGeometry.Distance(a, b) < MinParallel)))
                            return "its tracks cross or join";
            }
            layout = found;
            return null;
        }

        static List<TrackPose> Points(List<PieceSegment> path)
        {
            var list = new List<TrackPose>();
            foreach (var seg in path)
            {
                var steps = Math.Max(1, (int)Math.Ceiling(seg.Length));
                for (var i = 0; i <= steps; i++) list.Add(TrackGeometry.Advance(seg.Start, seg.Geom, seg.Length * i / steps));
            }
            return list;
        }

        public static float Total(IEnumerable<PieceSegment> path) => path.Sum(s => s.Length);

        public static TrackPose PoseAlong(IList<PieceSegment> path, float distance)
        {
            var start = 0f;
            foreach (var seg in path)
            {
                if (distance <= start + seg.Length + 1e-4f)
                    return TrackGeometry.Advance(seg.Start, seg.Geom, Math.Max(0f, distance - start));
                start += seg.Length;
            }
            return path[path.Count - 1].End;
        }

        /// <summary>The path and the distance along it where measure is smallest (0.25 m steps), and that value.</summary>
        public static (int Path, float Along, float Value) Nearest(PieceLayout layout, Func<TrackPose, float> measure)
        {
            var best = (Path: 0, Along: 0f, Value: float.MaxValue);
            for (var p = 0; p < layout.Paths.Count; p++)
            {
                var start = 0f;
                foreach (var seg in layout.Paths[p])
                {
                    var steps = Math.Max(1, (int)Math.Ceiling(seg.Length / 0.25f));
                    for (var i = 0; i <= steps; i++)
                    {
                        var s = seg.Length * i / steps;
                        var v = measure(TrackGeometry.Advance(seg.Start, seg.Geom, s));
                        if (v < best.Value) best = (p, start + s, v);
                    }
                    start += seg.Length;
                }
            }
            return best;
        }

        /// <summary>A distance near an end of the path is that end.</summary>
        public static float SnapToEnd(IList<PieceSegment> path, float along)
        {
            var total = Total(path);
            if (along < EndSnap) return 0;
            return total - along < EndSnap ? total : along;
        }

        /// <summary>Is there track for the shortest switch on this side of the sever point?</summary>
        public static bool Room(IList<PieceSegment> path, float along, bool forward) =>
            (forward ? Total(path) - along : along) >= MinLength - 0.01f;

        /// <summary>Dynamic track from start (its heading and grade) over these sections, ending at the height of end.</summary>
        static List<DynObjectPlan> Lay(TrackPose start, List<DynSection> sections, TrackPose end, TsectionCatalog catalog)
        {
            var length = sections.Sum(s => s.Length);
            var rise = TrackGrade.RiseOfAx(start.AX);
            List<DynObjectPlan> result = null;
            for (var round = 0; round < 5; round++)
            {
                result = new List<DynObjectPlan>();
                var at = start;
                var r = rise;
                var max = DynamicTrackBlocks.MaxSections > 0 ? DynamicTrackBlocks.MaxSections : int.MaxValue;
                for (var i = 0; i < sections.Count;)
                {
                    var some = sections.Skip(i).Take(max).ToList();
                    var plan = DynamicTrackPlan.Place(at, some, r, catalog, false);
                    if (plan == null) return null;
                    result.Add(plan);
                    at = plan.End;
                    r = TrackGrade.RiseOfAx(at.AX);
                    i += some.Count;
                }
                var miss = TrackGeometry.Delta(at, end).Y;
                if (Math.Abs(miss) < 0.0005f) break;
                rise += miss / length;
            }
            return result;
        }

        /// <summary>
        /// The switch: path of layout is cut at along; start is the sever point facing the way the new path leaves; run is
        /// the new path from there (sections with their rise per metre), pathEnd where it was planned to end (endFixed: joined
        /// to other track there). length is the longest switch wanted: a short piece or path gets a shorter one, down to
        /// MinLength. Null with the reason when it can't be made.
        /// </summary>
        public static SwitchLayout Plan(PieceLayout layout, int path, float along, TrackPose start, IList<(DynSection Section, float Rise)> run,
            TrackPose pathEnd, bool endFixed, float length, TsectionCatalog catalog, out string problem)
        {
            problem = null;
            var pathLength = run.Sum(r => r.Section.Length);
            if (pathLength < MinLength + EndSnap)
            {
                problem = F($"the switch path must be at least {MinLength + EndSnap:0.#} m long");
                return null;
            }
            var track = layout.Paths[path];
            var total = Total(track);
            along = SnapToEnd(track, along);
            var here = PoseAlong(track, along);
            var forward = Math.Cos(here.AY - start.AY) >= 0;
            var room = forward ? total - along : along;
            if (!Room(track, along, forward))
            {
                problem = F($"a switch needs at least {MinLength:0.#} m of the same track piece {(forward ? "after" : "before")} the sever point, only {room:0.#} m is there");
                return null;
            }
            length = Math.Min(Math.Max(length, MinLength), Math.Min(room, pathLength - EndSnap));
            // The junction takes [a, b] of the old track; what would be shorter than 0.5 m goes into it.
            var a = forward ? along : along - length;
            var b = forward ? along + length : along;
            if (a < EndSnap) a = 0;
            if (total - b < EndSnap) b = total;
            var sections = track.Select(s => DynSection.From(s.Geom)).ToList();
            var first = track[0].Start;
            var last = track[track.Count - 1].End;
            var result = new SwitchLayout { Length = b - a };
            var mainPart = SwitchGeometry.Cut(sections, a, b);
            result.MainSections = forward ? mainPart : SwitchGeometry.Reverse(mainPart);
            var divergingPart = SwitchGeometry.Cut(run.Select(r => r.Section).ToList(), 0, length);
            result.DivergingSections = divergingPart;
            if (DynamicTrackBlocks.TooMany(result.MainSections.Count) || DynamicTrackBlocks.TooMany(divergingPart.Count))
            {
                problem = F($"the first {length:0.#} m hold more than {DynamicTrackBlocks.MaxSections} track sections: put the first spikes further apart");
                return null;
            }
            // Both junction paths start at the sever point with the grade the track has there.
            var junction = forward ? here : TrackGeometry.Reverse(here);
            var farOld = forward ? PoseAlong(track, b) : TrackGeometry.Reverse(PoseAlong(track, a));
            var mainLaid = Lay(junction, result.MainSections, farOld, catalog);
            result.Main = mainLaid?.Count == 1 ? mainLaid[0] : null;
            if (result.Main != null)
                result.Diverging = DynamicTrackPlan.Place(junction, divergingPart, result.Main.Rise, catalog, false);
            if (result.Main == null || result.Diverging == null)
            {
                problem = "the switch pieces could not be worked out";
                return null;
            }
            // The old track on either side: each part starts at a real end and runs to the other.
            var mainEnd = forward ? result.Main.End : TrackGeometry.Reverse(result.Main.End);
            var error = 0f;
            bool Part(float from, float to, TrackPose at, TrackPose target)
            {
                var cut = SwitchGeometry.Cut(sections, from, to);
                if (cut.Count == 0)
                {
                    error = Math.Max(error, TrackGeometry.Distance(at, target));
                    return true;
                }
                var laid = Lay(at, cut, target, catalog);
                if (laid == null) return false;
                error = Math.Max(error, TrackGeometry.Distance(laid[laid.Count - 1].End, target));
                result.Parts.AddRange(laid);
                return true;
            }
            if (!Part(0, a, first, forward ? here : mainEnd) || !Part(b, total, forward ? mainEnd : here, last))
            {
                problem = "the parts of the old track could not be laid";
                return null;
            }
            // Other tracks of a double (triple...) piece become dynamic track as they are.
            for (var p = 0; p < layout.Paths.Count; p++)
            {
                if (p == path) continue;
                var other = layout.Paths[p];
                var laid = Lay(other[0].Start, other.Select(s => DynSection.From(s.Geom)).ToList(), other[other.Count - 1].End, catalog);
                if (laid == null)
                {
                    problem = "the piece's other track could not be laid";
                    return null;
                }
                error = Math.Max(error, TrackGeometry.Distance(laid[laid.Count - 1].End, other[other.Count - 1].End));
                result.Others.AddRange(laid);
            }
            result.EndError = error;
            if (error > MaxEndError)
            {
                problem = F($"the parts would miss the old track by {error:0.00} m");
                return null;
            }
            // The rest of the new path, from the diverging end, with its own grades.
            var rest = new List<(DynSection Section, float Rise)>();
            var done = 0f;
            foreach (var r in run)
            {
                var len = r.Section.Length;
                if (done + len > length + 0.001f)
                    foreach (var part in SwitchGeometry.Cut(new[] { r.Section }, Math.Max(0, length - done), len))
                        rest.Add((part, r.Rise));
                done += len;
            }
            // The junction has one grade, so the new path starts its rest at another height than the spikes gave: spread the
            // difference, so the path still ends where it was planned (and joins the track it was snapped to).
            var restLength = rest.Sum(r => r.Section.Length);
            var extra = 0f;
            for (var round = 0; round < 5; round++)
            {
                var laid = DynamicTrackPlan.Split(result.Diverging.End, rest.Select(r => (r.Section, r.Rise + extra)).ToList(), catalog, false, out var why);
                if (laid == null || laid.Count == 0)
                {
                    problem = "the rest of the switch path could not be laid" + (why != null ? " (" + why + ")" : "");
                    return null;
                }
                result.Rest = laid;
                var miss = TrackGeometry.Delta(laid[laid.Count - 1].End, pathEnd).Y;
                if (Math.Abs(miss) < 0.0005f) break;
                var next = extra + miss / restLength;
                // Loose end: at most 1 % more or less than the spikes asked for.
                if (!endFixed) next = Math.Max(-0.01f, Math.Min(0.01f, next));
                if (next == extra) break;
                extra = next;
            }
            return result;
        }
    }
}
