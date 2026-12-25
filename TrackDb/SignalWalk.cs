// ORE - Other Route Editor
// File: TrackDb/SignalWalk.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-19 19:45 UTC  Created (P4). Walking a track database ahead of a signal, the way trains run past it: a tree
//                         of runs split at facing junctions (route index = junction out-pin, as Open Rails reads
//                         TrSignalDir LinkLRPath), each run stopping at the next signal facing the same way, at an end
//                         node, or the search distance past the last junction. Used for head 0's automatic link (first
//                         facing junction, main route), the Signal links lane grid and the auto-placement of signals.
//   2026-12-19 22:26 UTC  User: signal links schematic walked behind the signal. Open Rails reads SignalItem direction 0 as protecting
//                         trains running in the node's direction (Signals.cs: traveller = 1 - Direction; direction 1 measured
//                         from the node end); ORE had it the other way round. Now TdbModel.SignalProtectsForward.
//   2026-12-20 02:22 UTC  User: the walk goes the full link search distance (1000 m) beyond the signal, counted from the signal
//                         through every junction (it was counted per run, and 3x for the first run).

//   2026-12-20 15:16 UTC  User (UB_MidDivision junction 684): the tree stopped at CONTROL / INFO heads (DRGW_Ctrl_Sig = CONTROL2) just
//                         past the points. As in Open Rails, only NORMAL heads end a run now (IsNormalSignalType, set from
//                         sigcfg.dat by the viewport; unknown types count as normal).
using System;
using System.Collections.Generic;
using System.Linq;

namespace ORE.TrackDb
{
    /// <summary>One run of the walk: from the signal or a junction to the next junction, signal or end.</summary>
    public sealed class WalkRun
    {
        /// <summary>The junction this run leaves from (0 for the first run), and its route index there.</summary>
        public int FromJunction;
        public int Route;
        /// <summary>Vector nodes crossed, each with the direction of travel (true = the node's own direction).</summary>
        public readonly List<(int Node, bool Forward)> Nodes = new List<(int, bool)>();
        public float Length;
        /// <summary>How the run ends: a junction (Children filled), "signal", "end" or "limit".</summary>
        public int ToJunction;
        public string StopReason = "";
        public int StopSignalItem = -1;
        public readonly List<WalkRun> Children = new List<WalkRun>();
        public WalkRun Parent;
        public int Depth;
        /// <summary>The main route at its start junction (tsection MainRoute).</summary>
        public bool IsMain = true;
        /// <summary>Turn of this run against its parent at the junction (+ right, - left), radians; 0 for the first run.</summary>
        public float Turn;
        public float StartDistance;
    }

    public static class SignalWalk
    {
        /// <summary>sigcfg.dat lookup: is this signal type a NORMAL head (ends a block)? Null = every head counts.</summary>
        public static Func<string, bool> IsNormalSignalType;

        /// <summary>Is item a signal head facing the direction of travel (forward = the node's direction)?</summary>
        static bool FacingSignal(TdbModel model, int itemId, bool forward)
        {
            if (itemId < 0 || itemId >= model.Items.Count) return false;
            var item = model.Items[itemId];
            if (item == null || !item.Name.Equals("SignalItem", StringComparison.OrdinalIgnoreCase)) return false;
            if (TdbModel.SignalDirection(item) < 0 || TdbModel.SignalProtectsForward(item) != forward) return false;
            // Only NORMAL heads end a block in Open Rails; distant, repeater, info, speed and custom (CONTROL...) heads don't.
            var check = IsNormalSignalType;
            var type = TdbItems.SignalType(item);
            return check == null || string.IsNullOrEmpty(type) || check(type);
        }

        /// <summary>Walk ahead from (node, along) in a direction. ignoreItems are the signal's own heads.</summary>
        public static WalkRun Walk(TdbModel model, TsectionCatalog catalog, int nodeId, float along, bool forward, float searchPastJunction, ICollection<int> ignoreItems, int maxRuns = 400)
        {
            var root = new WalkRun();
            var runs = 0;
            WalkFrom(model, catalog, root, nodeId, along, forward, 0, searchPastJunction, ignoreItems, ref runs, maxRuns, new HashSet<int>());
            return root;
        }

        static void WalkFrom(TdbModel model, TsectionCatalog catalog, WalkRun run, int nodeId, float along, bool forward, float distanceAtStart,
            float searchPastJunction, ICollection<int> ignore, ref int runs, int maxRuns, HashSet<int> visitedJunctions)
        {
            run.StartDistance = distanceAtStart;
            var node = model.Node(nodeId);
            var first = true;
            var travelled = 0f;
            while (node != null && node.Kind == TdbNodeKind.Vector)
            {
                run.Nodes.Add((node.Id, forward));
                var path = new NodePath(node, catalog);
                var startAlong = first ? Math.Max(0f, Math.Min(along, path.Length)) : (forward ? 0 : path.Length);
                // A facing signal ahead on this node ends the run.
                var signalAt = float.MaxValue;
                var signalId = -1;
                foreach (var r in node.ItemRefs)
                {
                    if (ignore != null && ignore.Contains(r)) continue;
                    if (!FacingSignal(model, r, forward)) continue;
                    var d = TdbModel.ItemDistance(model.Items[r]);
                    var ahead = forward ? d - startAlong : startAlong - d;
                    if (ahead > 0.01f && ahead < signalAt) { signalAt = ahead; signalId = r; }
                }
                var remaining = forward ? path.Length - startAlong : startAlong;
                if (signalId >= 0)
                {
                    run.Length = travelled + signalAt;
                    run.StopReason = "signal";
                    run.StopSignalItem = signalId;
                    return;
                }
                travelled += remaining;
                // User: look the full search distance beyond the signal itself (not per run).
                if (distanceAtStart + travelled > searchPastJunction)
                {
                    run.Length = Math.Max(0f, searchPastJunction - distanceAtStart);
                    run.StopReason = "limit";
                    return;
                }
                first = false;
                // Next node through the pin at our exit end.
                var pinIndex = forward ? 1 : 0;
                if (node.Pins.Count <= pinIndex) { run.Length = travelled; run.StopReason = "end"; return; }
                var next = model.Node(node.Pins[pinIndex].Link);
                if (next == null || next.Kind == TdbNodeKind.End) { run.Length = travelled; run.StopReason = "end"; return; }
                if (next.Kind == TdbNodeKind.Junction)
                {
                    var trunk = next.Pins.Count > 0 ? next.Pins[0].Link : -1;
                    if (trunk == node.Id && next.Pins.Count >= 3)
                    {
                        // Facing junction: the run ends, one child per route.
                        run.Length = travelled;
                        run.ToJunction = next.Id;
                        run.StopReason = "junction";
                        if (!visitedJunctions.Add(next.Id)) { run.StopReason = "loop"; return; }
                        var main = (int)(catalog.Shape(next.ShapeIndex)?.MainRoute ?? 0);
                        var arrive = path.AtTravelled(path.Length, forward);
                        for (var k = 0; k < next.Pins.Count - 1; k++)
                        {
                            if (++runs > maxRuns) return;
                            var childNode = model.Node(next.Pins[1 + k].Link);
                            if (childNode == null) continue;
                            var child = new WalkRun { FromJunction = next.Id, Route = k, Parent = run, Depth = run.Depth + 1, IsMain = k == main };
                            var childForward = childNode.Pins.Count > 0 && childNode.Pins[0].Link == next.Id;
                            // Turn: heading a little way down the branch against the arrival heading.
                            if (childNode.Kind == TdbNodeKind.Vector)
                            {
                                var cp = new NodePath(childNode, catalog);
                                var probe = cp.AtTravelled(Math.Min(20f, cp.Length), childForward);
                                var dx = (probe.TileX - arrive.TileX) * TrackGeometry.TileSize + probe.P.X - arrive.P.X;
                                var dz = (probe.TileZ - arrive.TileZ) * TrackGeometry.TileSize + probe.P.Z - arrive.P.Z;
                                var heading = (float)Math.Atan2(dx, dz);
                                child.Turn = Microsoft.Xna.Framework.MathHelper.WrapAngle(heading - arrive.AY);
                            }
                            run.Children.Add(child);
                            WalkFrom(model, catalog, child, childNode.Id, childForward ? 0 : float.MaxValue, childForward, distanceAtStart + travelled,
                                searchPastJunction, ignore, ref runs, maxRuns, new HashSet<int>(visitedJunctions));
                        }
                        return;
                    }
                    // Trailing junction: carry on to the trunk.
                    var onward = model.Node(trunk);
                    if (onward == null || onward.Kind != TdbNodeKind.Vector) { run.Length = travelled; run.StopReason = "end"; return; }
                    forward = onward.Pins.Count > 0 && onward.Pins[0].Link == next.Id;
                    node = onward;
                    continue;
                }
                // Vector to vector (rare): carry on.
                forward = next.Pins.Count > 0 && next.Pins[0].Link == node.Id;
                node = next;
            }
            run.Length = travelled;
            if (run.StopReason.Length == 0) run.StopReason = "end";
        }

        /// <summary>Head 0's automatic link: the first facing junction ahead and its main route, or null.</summary>
        public static (int Junction, int Route)? FirstJunctionMain(TdbModel model, TsectionCatalog catalog, int nodeId, float along, bool forward, ICollection<int> ignore)
        {
            var root = Walk(model, catalog, nodeId, along, forward, ItemSearchDefault, ignore, 8);
            if (root.ToJunction <= 0 || root.Children.Count == 0) return null;
            var main = root.Children.FirstOrDefault(c => c.IsMain) ?? root.Children[0];
            return (root.ToJunction, main.Route);
        }

        public const float ItemSearchDefault = 1000f;

        /// <summary>All runs of a walk, depth first.</summary>
        public static IEnumerable<WalkRun> All(WalkRun root)
        {
            yield return root;
            foreach (var c in root.Children)
                foreach (var r in All(c))
                    yield return r;
        }
    }
}
