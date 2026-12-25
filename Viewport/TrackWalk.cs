// ORE - Other Route Editor
// File: Viewport/TrackWalk.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-22 17:57 UTC  Created (user, 12-22: with the camera lock on, stop at the end of a TDB line).
//                         Moves a Traveller along the track and stops it at the end of the line. Open Rails' own
//                         Traveller.Move goes on in a straight line for ever once it has passed an end node. Shared by the
//                         camera lock and the consist on track.
//   2026-12-23 02:12 UTC  Move can report the junctions where the switch decided (facing), to find a stored consist's way back.

using System;
using System.Collections.Generic;
using Orts.Formats.Msts;
using Orts.Simulation;

namespace ORE
{
    public static class TrackWalk
    {
        /// <summary>
        /// Move along the track (negative = against the traveller's direction). Facing junctions follow the switch.
        /// Returns the distance moved, with the sign of "distance"; stopped = the line ended first.
        /// align: a junction entered from one of its branches is set to that branch, as a train passing over it needs.
        /// through: told every junction passed; facing: only those entered from the single-track side, where the switch decides.
        /// </summary>
        public static float Move(Traveller traveller, float distance, out bool stopped, bool align = false, Action<TrackNode> through = null, Action<TrackNode> facing = null)
        {
            stopped = false;
            if (float.IsNaN(distance) || distance == 0) return 0;
            var back = distance < 0;
            if (back) traveller.ReverseDirection();
            var total = Math.Abs(distance);
            var left = total;
            for (var guard = 0; guard < 1000000; guard++)
            {
                left = traveller.MoveInSection(left);
                if (left < 0.001f) { left = 0; break; }
                var next = new Traveller(traveller);
                if (!NextTrack(next, align, through, facing)) { stopped = true; break; }
                traveller.Copy(next);
            }
            if (back) traveller.ReverseDirection();
            return back ? left - total : total - left;
        }

        /// <summary>On to the next piece of track, over any junctions; false when the line ends.</summary>
        static bool NextTrack(Traveller next, bool align, Action<TrackNode> through, Action<TrackNode> facing)
        {
            var passed = new List<(TrackNode Node, int Branch)>();
            for (var hop = 0; hop < 8; hop++)
            {
                var from = next.TrackNodeIndex;
                if (!next.NextSection()) return false;
                if (next.IsTrack)
                {
                    foreach (var (node, branch) in passed)
                    {
                        if (align && branch >= 0) node.TrJunctionNode.SelectedRoute = branch;
                        through?.Invoke(node);
                        if (branch < 0) facing?.Invoke(node);
                    }
                    return true;
                }
                if (!next.IsJunction) return false;
                passed.Add((next.TN, next.Direction == Traveller.TravellerDirection.Backward ? BranchTo(next.TN, from) : -1));
            }
            return false;
        }

        static int BranchTo(TrackNode junction, int nodeIndex)
        {
            for (var i = (int)junction.Inpins; i < junction.TrPins.Length; i++)
                if (junction.TrPins[i].Link == nodeIndex) return i - (int)junction.Inpins;
            return -1;
        }
    }
}
