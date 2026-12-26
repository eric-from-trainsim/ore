// ORE - Other Route Editor
// File: TrackDb/JointSmoother.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-26 15:54 UTC  Created (user 2026-12-26: where two adjoining track pieces lie up to 15 cm apart, average out the angle in the
//                         database so that it is no abrupt transition).

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;

namespace ORE.TrackDb
{
    /// <summary>
    /// Takes the sideways (and up / down) step out of the joints of a vector node. Both sides are led to a point between the two
    /// ends, along whole sections of at least Ramp metres, so the correction is one small, even turn. Half of the angle at the joint is spread over
    /// the same sections. The ends of the node (switch points, open ends) stay. Section lengths come from tsection.dat and
    /// can't change, so the part of a gap that runs along the track stays.
    /// </summary>
    public static class JointSmoother
    {
        /// <summary>Shortest run on each side of a joint that takes up the correction, metres (less where the node ends).</summary>
        const float Ramp = 10;
        /// <summary>Smaller steps are left alone, metres.</summary>
        const float Smallest = 0.005f;
        /// <summary>Steepest turn a correction may add, radians: a step on a very short node would only become a sharp bend.</summary>
        const float MostTurn = 0.0175f;

        /// <summary>Returns the number of joints smoothed. isNew: a joint is looked at when one of its two sides is new, so track
        /// smoothed earlier is not smoothed again by each save.</summary>
        public static int Smooth(TdbModel model, TdbNode node, TsectionCatalog catalog, float limit, Func<TdbSection, bool> isNew, Func<TdbNode, bool> isNewJunction)
        {
            var n = node.Sections.Count;
            if (n == 0 || limit <= 0) return 0;
            var geoms = node.Sections.Select(s => catalog.Section(s.SectionIndex)).ToArray();
            var starts = node.Sections.Select(s => s.Start).ToArray();
            var ends = starts.Select((s, i) => geoms[i] == null ? s : TrackGeometry.Advance(s, geoms[i])).ToArray();
            // Shift of the start and the end of every section.
            var atStart = new Vector3[n];
            var atEnd = new Vector3[n];
            var count = 0;

            // Joint j lies before section j; 0 and n are the joints with a switch.
            for (var j = 0; j <= n; j++)
            {
                TrackPose before, after;
                if (j == 0 || j == n)
                {
                    var other = node.Pins.Count > 1 ? model.Node(node.Pins[j == 0 ? 0 : 1].Link) : null;
                    if (other == null || other.Kind != TdbNodeKind.Junction) continue;
                    if (!isNew(node.Sections[j == 0 ? 0 : n - 1]) && !isNewJunction(other)) continue;
                    before = j == 0 ? other.Pose : ends[n - 1];
                    after = j == 0 ? starts[0] : other.Pose;
                }
                else
                {
                    if (!isNew(node.Sections[j - 1]) && !isNew(node.Sections[j])) continue;
                    before = ends[j - 1];
                    after = starts[j];
                }
                var gap = TrackGeometry.Delta(before, after);
                if (gap.Length() < Smallest || gap.Length() > limit) continue;

                // The sections on each side that take the correction.
                int first = j, last = j;
                float left = 0, right = 0;
                while (first > 0 && left < Ramp && geoms[first - 1] != null) left += geoms[--first].Length;
                while (last < n && right < Ramp && geoms[last] != null) right += geoms[last++].Length;
                if (left + right <= 0) continue;

                var forwardBefore = TrackGeometry.Forward(j == 0 ? starts[0] : ends[j - 1]);
                var forwardAfter = TrackGeometry.Forward(j == n ? ends[n - 1] : starts[j]);
                var along = Vector3.Normalize(forwardBefore + forwardAfter);
                var side = gap - along * Vector3.Dot(gap, along);
                if (side.Length() / (left + right) > MostTurn) continue;

                // Half of the angle: the joint moves sideways, so the pieces beside it take a share of the turn.
                var spread = Vector3.Zero;
                if (left > 0 && right > 0)
                {
                    var turn = forwardAfter - forwardBefore;
                    turn -= along * Vector3.Dot(turn, along);
                    spread = turn / 2 / (1 / left + 1 / right);
                    if (spread.Length() > limit / 2) spread *= limit / 2 / spread.Length();
                }
                if (side.Length() < Smallest && spread.Length() < 0.001f) continue;

                var leftShift = side * (left / (left + right)) + spread;
                var rightShift = -side * (right / (left + right)) + spread;
                var run = 0f;
                for (var i = j - 1; i >= first; i--)
                {
                    atEnd[i] += leftShift * (1 - run / left);
                    run += geoms[i].Length;
                    atStart[i] += leftShift * Math.Max(0, 1 - run / left);
                }
                run = 0;
                for (var i = j; i < last; i++)
                {
                    atStart[i] += rightShift * (1 - run / right);
                    run += geoms[i].Length;
                    atEnd[i] += rightShift * Math.Max(0, 1 - run / right);
                }
                count++;
            }
            if (count == 0) return 0;

            for (var i = 0; i < n; i++)
            {
                if (atStart[i].LengthSquared() < 1e-8f && atEnd[i].LengthSquared() < 1e-8f) continue;
                // A copy: the old section may still be in an undo step.
                var section = node.Sections[i].Clone();
                section.Raw = null;
                section.Start = Turned(starts[i], geoms[i], ends[i], atStart[i], atEnd[i]);
                node.Sections[i] = section;
            }
            return count;
        }

        /// <summary>The start of a section whose two ends are moved: the place moves, heading and pitch turn with the line from end to end.</summary>
        static TrackPose Turned(TrackPose start, SectionGeom geom, in TrackPose end, Vector3 atStart, Vector3 atEnd)
        {
            var chord = TrackGeometry.Delta(start, end);
            var length = chord.Length();
            start.P += atStart;
            if (geom != null && length > 0.01f)
            {
                TrackGeometry.FromForward(chord, out var ax, out var ay);
                TrackGeometry.FromForward(chord + atEnd - atStart, out var newAx, out var newAy);
                start.AX += newAx - ax;
                start.AY += TrackGeometry.HeadingDifference(newAy, ay);
            }
            return TrackGeometry.Normalize(start);
        }
    }
}
