// ORE - Other Route Editor
// File: TrackDb/TrainPath.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-26 19:08 UTC  Created (user: create train paths in the plan view, UB_MidDivision's .pat files as the model).
//                         PathGraph: a copy of the track database for walking and finding places. TrainPath: a start, a direction
//                         and the choices made after it (switch legs, reverse points, waiting points, passing paths, end);
//                         Walk() works out the way from them. ToPat / FromPat: Open Rails' .pat nodes and places.
//                         No window code here, so Tests/PathTests can run it.
//   2026-12-26 20:23 UTC  The point named in a message is never beyond the last.
//   2026-12-29 03:36 UTC  Every point can be taken out again: TakeOut for reverse, waiting and end points, passing paths and switch settings; MoveStart for
//                         the start. Snapshot holds the start too. Removing a reverse point leaves the way before it alone.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Xna.Framework;
using Orts.Formats.Msts;

namespace ORE.TrackDb
{
    /// <summary>The track nodes, copied out of a TdbModel (nothing here changes when the model is edited later).</summary>
    public sealed class PathGraph
    {
        public sealed class Piece { public TrackPose Start; public SectionGeom Geom; public float From; }
        public sealed class Node
        {
            public int Id;
            public TdbNodeKind Kind;
            public TdbPin[] Pins;
            public int InPins;
            public TrackPose Pose;
            /// <summary>Junction: the leg tsection.dat calls the main route.</summary>
            public int MainLeg;
            public List<Piece> Pieces;
            public float Length;
            /// <summary>Platform and siding names on this track, with their distance from its start.</summary>
            public List<(string Name, float At)> Names;
        }

        readonly Dictionary<int, Node> nodes = new Dictionary<int, Node>();
        readonly Dictionary<(int, int), int> links = new Dictionary<(int, int), int>();
        public IEnumerable<Node> Nodes => nodes.Values;
        public Node this[int id] => nodes.TryGetValue(id, out var n) ? n : null;

        /// <summary>Copies the model (the caller holds the lock on it).</summary>
        public PathGraph(TdbModel model, TsectionCatalog catalog)
        {
            foreach (var source in model.AllNodes)
            {
                var node = new Node { Id = source.Id, Kind = source.Kind, Pins = source.Pins.ToArray(), InPins = source.InPins, Pose = source.Pose };
                if (source.Kind == TdbNodeKind.Junction) node.MainLeg = (int)(catalog.Shape(source.ShapeIndex)?.MainRoute ?? 0);
                if (source.Kind == TdbNodeKind.Vector)
                {
                    node.Pieces = new List<Piece>();
                    foreach (var section in source.Sections)
                    {
                        var geom = catalog.Section(section.SectionIndex);
                        if (geom == null) continue;
                        node.Pieces.Add(new Piece { Start = section.Start, Geom = geom, From = node.Length });
                        node.Length += geom.Length;
                    }
                    if (node.Pins.Length == 2)
                    {
                        var key = Key(node.Pins[0].Link, node.Pins[1].Link);
                        links[key] = links.TryGetValue(key, out var n) ? n + 1 : 1;
                    }
                    foreach (var id in source.ItemRefs)
                    {
                        var item = id >= 0 && id < model.Items.Count ? model.Items[id] : null;
                        if (item == null) continue;
                        var name = item.Name.Equals("PlatformItem", StringComparison.OrdinalIgnoreCase) ? TdbItems.Text(item, "Station")
                            : item.Name.Equals("SidingItem", StringComparison.OrdinalIgnoreCase) ? TdbItems.Text(item, "SidingName") : null;
                        if (string.IsNullOrWhiteSpace(name)) continue;
                        (node.Names = node.Names ?? new List<(string, float)>()).Add((name.Trim().Trim('"'), TdbModel.ItemDistance(item)));
                    }
                }
                nodes[node.Id] = node;
            }
        }

        static (int, int) Key(int a, int b) => a < b ? (a, b) : (b, a);

        /// <summary>Several tracks lead from one of these switches to the other, so the two names don't say which one is meant.</summary>
        public bool Ambiguous(int nodeA, int nodeB) => nodeA == nodeB || links.TryGetValue(Key(nodeA, nodeB), out var n) && n > 1;

        public TrackPose At(int vector, float offset)
        {
            var pieces = this[vector].Pieces;
            var i = pieces.Count - 1;
            while (i > 0 && pieces[i].From > offset) i--;
            return TrackGeometry.Advance(pieces[i].Start, pieces[i].Geom, Math.Max(0, Math.Min(pieces[i].Geom.Length, offset - pieces[i].From)));
        }

        static double East(in TrackPose p) => p.TileX * 2048.0 + p.P.X;
        static double North(in TrackPose p) => p.TileZ * 2048.0 + p.P.Z;

        static double Flat(in TrackPose p, double east, double north)
        {
            var e = East(p) - east; var n = North(p) - north;
            return Math.Sqrt(e * e + n * n);
        }

        /// <summary>The nearest place on one track, seen from above (Open Rails looks for path points without their height too).</summary>
        public (float Offset, double Off) Nearest(Node node, double east, double north, double reach)
        {
            var best = (0f, double.MaxValue);
            foreach (var piece in node.Pieces)
            {
                var length = piece.Geom.Length;
                if (Flat(piece.Start, east, north) > length + Math.Min(reach, best.Item2) + 1) continue;
                float At(float s) => (float)Flat(TrackGeometry.Advance(piece.Start, piece.Geom, s), east, north);
                float lo = 0, hi = length;
                if (piece.Geom.IsCurve)
                {
                    // One lowest point in each 15 degrees; the best of a few steps, then closer.
                    var steps = Math.Max(2, (int)Math.Ceiling(Math.Abs(piece.Geom.AngleDegrees) / 15));
                    var k = Enumerable.Range(0, steps + 1).OrderBy(i => At(length * i / steps)).First();
                    lo = length * Math.Max(0, k - 1) / steps; hi = length * Math.Min(steps, k + 1) / steps;
                }
                for (var i = 0; i < 40; i++)
                {
                    var m1 = lo + (hi - lo) / 3; var m2 = hi - (hi - lo) / 3;
                    if (At(m1) < At(m2)) hi = m2; else lo = m1;
                }
                var at = (lo + hi) / 2;
                var off = Flat(TrackGeometry.Advance(piece.Start, piece.Geom, at), east, north);
                if (off < best.Item2) best = (piece.From + at, off);
            }
            return best;
        }

        public (int Vector, float Offset, double Off)? Locate(double east, double north, double reach)
        {
            (int, float, double)? best = null;
            foreach (var node in nodes.Values)
            {
                if (node.Kind != TdbNodeKind.Vector || node.Pieces.Count == 0) continue;
                var (offset, off) = Nearest(node, east, north, best?.Item3 ?? reach);
                if (off <= reach && (best == null || off < best.Value.Item3)) best = (node.Id, offset, off);
            }
            return best;
        }

        /// <summary>Open Rails reads back a path point as the nearest track, so near a switch or on a crossing it can land on the
        /// other track. How far the nearest other track is; 0 near the ends, where it takes tracks to be half a metre longer.</summary>
        public double Clearance(int vector, float offset)
        {
            if (offset < 0.55f || offset > this[vector].Length - 0.55f) return 0;
            var at = At(vector, offset);
            var clear = 5.0;
            foreach (var node in nodes.Values)
                if (node.Kind == TdbNodeKind.Vector && node.Id != vector && node.Pieces.Count > 0)
                    clear = Math.Min(clear, Nearest(node, East(at), North(at), clear).Off);
            return clear;
        }

        public const double NeededClearance = 0.2;

        /// <summary>The nearest place on the same track that can't be mistaken for another track.</summary>
        public float ClearOf(int vector, float offset)
        {
            var length = this[vector].Length;
            offset = Math.Max(Math.Min(1, length / 2), Math.Min(length - Math.Min(1, length / 2), offset));
            var best = (offset, Clearance(vector, offset));
            for (var step = 1f; step <= 60 && best.Item2 < NeededClearance; step++)
                foreach (var at in new[] { offset + step, offset - step })
                    if (at > 0 && at < length)
                    {
                        var clear = Clearance(vector, at);
                        if (clear > best.Item2) best = (at, clear);
                    }
            return best.Item1;
        }

        /// <summary>Off the end of a track. Junction = null at the end of the line. Pin = the junction's pin the track comes in on.</summary>
        public Node Next(int vector, bool forward, out int pin)
        {
            pin = -1;
            var pins = this[vector].Pins;
            if (pins.Length < 2) return null;
            var node = this[pins[forward ? 1 : 0].Link];
            if (node == null || node.Kind != TdbNodeKind.Junction) return null;
            for (var i = 0; i < node.Pins.Length; i++)
                if (node.Pins[i].Link == vector && (pin < 0 || node.Pins[i].Direction == (forward ? 0 : 1))) pin = i;
            return pin < 0 ? null : node;
        }

        /// <summary>From a junction onto the track at one of its pins; true = towards the end of that track.</summary>
        public bool Leaves(Node junction, int pin) => junction.Pins[pin].Direction == 1;

        /// <summary>The platform or siding name nearest to a place on this track, or null.</summary>
        public string NameAt(int vector, float offset) => this[vector]?.Names?.OrderBy(n => Math.Abs(n.At - offset)).First().Name;
    }

    /// <summary>What a train does at a waiting point: one number in the file, read by Open Rails in ranges.</summary>
    public enum PathWait { Seconds, UntilTime, KeepFront, KeepRear, Horn, HornCrossing, JoinTrain, PassSignal }

    public sealed class TrainPath
    {
        public enum StepKind { Switch, Reverse, Wait, End }

        /// <summary>One choice, in the order a train meets them.</summary>
        public sealed class Step
        {
            public StepKind Kind;
            /// <summary>Switch: the junction; otherwise the track.</summary>
            public int Node;
            public float Offset;
            public int Leg;
            /// <summary>Wait: the number in the file.</summary>
            public int Wait;
            /// <summary>Switch: the way of the passing path (tracks, one after the other), or null.</summary>
            public List<(int Vector, bool Forward)> Passing;
            public Step Copy() => (Step)MemberwiseClone();
        }

        public enum PointKind { Start, Switch, Reverse, Wait, End, Open }

        /// <summary>One point of the worked-out way; Vector / Forward: the track after it.</summary>
        public sealed class Point
        {
            public PointKind Kind;
            public int Node = -1;
            public float Offset;
            /// <summary>Switch met from the single-track side: the train takes the leg that is set.</summary>
            public bool Facing;
            public int Leg, Legs, MainLeg;
            /// <summary>The step this point comes from, or null.</summary>
            public Step Step;
            /// <summary>Where a new step at this point goes in the list.</summary>
            public int StepIndex;
            public int Vector; public bool Forward;
            /// <summary>Metres from the start.</summary>
            public double Distance;
        }

        public string Id = "", Name = "", From = "", To = "";
        /// <summary>AI only: Open Rails' menu does not offer it for the player.</summary>
        public bool NotForPlayer;
        /// <summary>Read from a file: why its points don't fit the track, or null. The path then goes as far as they do.</summary>
        public string Problem;

        public int StartVector; public float StartOffset; public bool StartForward = true;
        public List<Step> Steps = new List<Step>();
        public List<Point> Points { get; private set; } = new List<Point>();
        public PathGraph Graph { get; private set; }

        public TrainPath(PathGraph graph) { Graph = graph; }

        /// <summary>Metres to any other track that a point needs at least.</summary>
        public const double LeastClearance = 0.05;

        public bool HasEnd => Points.Count > 0 && Points[Points.Count - 1].Kind == PointKind.End;
        public double Length => Points.Count == 0 ? 0 : Points[Points.Count - 1].Distance;

        // ---------------------------------------------------------------- the way

        /// <summary>Works out the way. Choices the train no longer meets are taken out; their names are returned.</summary>
        public List<string> Walk()
        {
            var gone = new List<string>();
            for (; ; )
            {
                var met = Follow();
                if (met == Steps.Count) break;
                var step = Steps[met];
                if (step.Kind != StepKind.Switch || step.Passing != null || Graph[step.Node] is PathGraph.Node j && step.Leg != j.MainLeg) gone.Add(NameOf(step));
                Steps.RemoveAt(met);
            }
            for (var i = 0; i < Points.Count; i++)
                if (Points[i].Step?.Passing != null && PassingEnd(i) < 0) { Points[i].Step.Passing = null; gone.Add("a passing path"); }
            return gone;
        }

        static string NameOf(Step step) => step.Kind == StepKind.Reverse ? "a reverse point" : step.Kind == StepKind.Wait ? "a waiting point" : step.Kind == StepKind.End ? "the end"
            : step.Passing != null ? "a passing path" : "a switch setting";

        int Follow()
        {
            Points = new List<Point>();
            var vector = StartVector; var offset = StartOffset; var forward = StartForward;
            var k = 0; var distance = 0.0;
            var seen = new HashSet<(int, bool, int)>();
            Points.Add(new Point { Kind = PointKind.Start, Offset = offset, Vector = vector, Forward = forward });
            for (; ; )
            {
                // Choices on this track, ahead of the train.
                while (k < Steps.Count && Steps[k].Kind != StepKind.Switch && Steps[k].Node == vector && (forward ? Steps[k].Offset >= offset - 0.01f : Steps[k].Offset <= offset + 0.01f))
                {
                    var step = Steps[k];
                    distance += Math.Abs(step.Offset - offset);
                    offset = step.Offset;
                    if (step.Kind == StepKind.Reverse) forward = !forward;
                    Points.Add(new Point { Kind = step.Kind == StepKind.Reverse ? PointKind.Reverse : step.Kind == StepKind.Wait ? PointKind.Wait : PointKind.End,
                        Offset = offset, Vector = vector, Forward = forward, Step = step, StepIndex = k, Distance = distance });
                    k++;
                    if (step.Kind == StepKind.End) return k;
                }
                var length = Graph[vector].Length;
                distance += forward ? length - offset : offset;
                var junction = Graph.Next(vector, forward, out var pin);
                if (junction == null || !seen.Add((vector, forward, k)))
                {
                    Points.Add(new Point { Kind = PointKind.Open, Offset = forward ? length : 0, Vector = vector, Forward = forward, StepIndex = k, Distance = distance });
                    return k;
                }
                var point = new Point { Kind = PointKind.Switch, Node = junction.Id, StepIndex = k, Distance = distance, MainLeg = junction.MainLeg, Legs = junction.Pins.Length - junction.InPins };
                int exit;
                if (pin < junction.InPins)
                {
                    point.Facing = true;
                    point.Leg = junction.MainLeg;
                    if (k < Steps.Count && Steps[k].Kind == StepKind.Switch && Steps[k].Node == junction.Id) { point.Step = Steps[k]; point.Leg = Steps[k].Leg; k++; }
                    if (point.Leg < 0 || point.Leg >= point.Legs) point.Leg = 0;
                    exit = junction.InPins + point.Leg;
                }
                else
                {
                    point.Leg = pin - junction.InPins;
                    exit = 0;
                }
                vector = junction.Pins[exit].Link;
                forward = Graph.Leaves(junction, exit);
                point.Vector = vector; point.Forward = forward;
                Points.Add(point);
                if (Graph[vector] == null || Graph[vector].Kind != TdbNodeKind.Vector || Graph[vector].Pieces.Count == 0)
                {
                    point.Kind = PointKind.Open; point.Vector = Points[Points.Count - 2].Vector; point.Forward = Points[Points.Count - 2].Forward;
                    point.Offset = point.Forward ? Graph[point.Vector].Length : 0;
                    return k;
                }
                offset = forward ? 0 : Graph[vector].Length;
            }
        }

        /// <summary>The stretch between point i and the next one: track, from, to.</summary>
        public (int Vector, float From, float To) Stretch(int i)
        {
            var a = Points[i]; var b = Points[i + 1]; var length = Graph[a.Vector].Length;
            return (a.Vector, a.Kind == PointKind.Switch ? (a.Forward ? 0 : length) : a.Offset, b.Kind == PointKind.Switch ? (a.Forward ? length : 0) : b.Offset);
        }

        // ---------------------------------------------------------------- changes

        public List<string> Flip() { StartForward = !StartForward; return Walk(); }

        Step SwitchStep(int i)
        {
            var point = Points[i];
            if (point.Step != null) return point.Step;
            // Earlier passes over the same switch, with nothing chosen since, are written down first; the new choice would be taken there.
            var add = new List<Step>();
            for (var j = 0; j <= i; j++)
                if (Points[j].Kind == PointKind.Switch && Points[j].Facing && Points[j].Node == point.Node && Points[j].Step == null && Points[j].StepIndex == point.StepIndex)
                    add.Add(new Step { Kind = StepKind.Switch, Node = point.Node, Leg = Points[j].Leg });
            Steps.InsertRange(point.StepIndex, add);
            return add[add.Count - 1];
        }

        /// <summary>Sets a switch the train meets from the single-track side.</summary>
        public List<string> SetLeg(int i, int leg)
        {
            var step = SwitchStep(i);
            step.Leg = leg;
            step.Passing = null;
            return Walk();
        }

        /// <summary>Puts a reverse point, waiting point or the end on the stretch after point i. False = no place there that Open Rails would
        /// find back on this track.</summary>
        public bool Place(int i, float offset, StepKind kind, int wait, out List<string> gone)
        {
            gone = new List<string>();
            var (vector, from, to) = Stretch(i);
            offset = Graph.ClearOf(vector, offset);
            if (offset < Math.Min(from, to) || offset > Math.Max(from, to) || Graph.Clearance(vector, offset) < LeastClearance) return false;
            // The first point after the start tells Open Rails which way the train faces.
            if (Points[i].Kind == PointKind.Start && Math.Abs(offset - from) < 1) return false;
            var at = Points[i].StepIndex + (Points[i].Step != null ? 1 : 0);
            if (kind == StepKind.End) Steps.RemoveRange(at, Steps.Count - at);
            Steps.Insert(at, new Step { Kind = kind, Node = vector, Offset = offset, Wait = wait });
            gone = Walk();
            return true;
        }

        public List<string> Remove(Step step)
        {
            // A switch passed before the step with nothing chosen would otherwise take the choice made for a later pass over it.
            var at = Points.FindIndex(p => p.Step == step);
            for (var j = at - 1; j >= 0; j--)
                if (Points[j].Kind == PointKind.Switch && Points[j].Facing && Points[j].Step == null && Steps.Skip(Points[j].StepIndex).Any(s => s.Kind == StepKind.Switch && s.Node == Points[j].Node))
                    Steps.Insert(Points[j].StepIndex, new Step { Kind = StepKind.Switch, Node = Points[j].Node, Leg = Points[j].Leg });
            var later = new HashSet<Step>(Steps.Skip(Steps.IndexOf(step) + 1));
            Steps.Remove(step);
            // A later point on track the train passed before already would be met there now and cut the way short: it goes.
            for (var gone = new List<string>(); ; )
            {
                gone.AddRange(Walk());
                var early = Points.Take(at).FirstOrDefault(p => p.Step != null && later.Contains(p.Step));
                if (early == null) return gone;
                gone.Add(NameOf(early.Step));
                Steps.Remove(early.Step);
            }
        }

        /// <summary>What taking point i out would do, in a few words, or null when nothing was put there.</summary>
        public string Removable(int i)
        {
            var p = Points[i];
            switch (p.Kind)
            {
                case PointKind.Start: return "the start";
                case PointKind.Reverse: return "the reverse point";
                case PointKind.Wait: return "the waiting point";
                case PointKind.End: return "the end";
                case PointKind.Switch: return !p.Facing ? null : p.Step?.Passing != null ? "the passing path" : p.Leg != p.MainLeg ? "the switch setting" : null;
                default: return null;
            }
        }

        /// <summary>Takes out what was put at point i (not the start, see MoveStart). A switch goes back to its main leg.</summary>
        public List<string> TakeOut(int i)
        {
            var p = Points[i];
            if (Removable(i) == null || p.Kind == PointKind.Start) return new List<string>();
            if (p.Kind != PointKind.Switch) return Remove(p.Step);
            if (p.Step?.Passing == null) return SetLeg(i, p.MainLeg);
            p.Step.Passing = null;
            return Walk();
        }

        /// <summary>The path starts somewhere else. On the path (after point i) the way in front of the new start is dropped; elsewhere (i = -1)
        /// the train leaves the way that keeps most of the points, ahead decides when both keep the same.</summary>
        public List<string> MoveStart(int i, int vector, float offset, bool ahead)
        {
            if (i >= 0)
            {
                ahead = Points[i].Forward;
                Steps.RemoveRange(0, Points[i].StepIndex + (Points[i].Step != null ? 1 : 0));
            }
            StartVector = vector; StartOffset = offset; StartForward = ahead;
            if (i >= 0) return Walk();
            var all = Steps.Select(s => s.Copy()).ToList();
            var gone = Walk();
            if (gone.Count == 0) return gone;
            var kept = Steps;
            Steps = all; StartForward = !ahead;
            var other = Walk();
            if (Steps.Count > kept.Count) return other;
            Steps = kept; StartForward = ahead;
            Walk();
            return gone;
        }

        /// <summary>Point where the passing path that leaves at point i comes back, or -1.</summary>
        public int PassingEnd(int i)
        {
            var way = Points[i].Step?.Passing;
            if (way == null || way.Count == 0) return -1;
            var last = way[way.Count - 1];
            var node = Graph.Next(last.Vector, last.Forward, out var pin);
            if (node == null || pin < node.InPins) return -1;
            for (var j = i + 1; j < Points.Count; j++)
            {
                if (Points[j].Kind == PointKind.Reverse || Points[j].Step?.Passing != null && j > i) return -1;
                if (Points[j].Kind == PointKind.Switch && Points[j].Node == node.Id) return Points[j].Facing ? -1 : j;
            }
            return -1;
        }

        /// <summary>Is point i inside a passing path that starts earlier?</summary>
        bool InsidePassing(int i)
        {
            for (var j = 0; j < i; j++) if (Points[j].Step?.Passing != null && PassingEnd(j) > i) return true;
            return false;
        }

        /// <summary>Adds the shortest way round from the other leg of the switch at point i back to the path. Null = done, or why not.</summary>
        public string AddPassing(int i)
        {
            var point = Points[i];
            if (point.Kind != PointKind.Switch || !point.Facing) return "A passing path starts at a switch where the path can go two ways.";
            if (InsidePassing(i)) return "This switch lies inside another passing path.";
            // Switches ahead where the other track can come back in, up to a reverse point or the next passing path.
            var back = new HashSet<int>();
            for (var j = i + 1; j < Points.Count && Points[j].Kind != PointKind.Reverse; j++)
            {
                if (Points[j].Kind != PointKind.Switch) continue;
                if (!Points[j].Facing) back.Add(Points[j].Node);
                if (Points[j].Step?.Passing != null) break;
            }
            var junction = Graph[point.Node];
            var queue = new SortedSet<(float Length, int Vector, bool Forward)>();
            var from = new Dictionary<(int, bool), (int, bool)?>();
            var length = new Dictionary<(int, bool), float>();
            void Add(PathGraph.Node node, int pin, (int, bool)? before, float so_far)
            {
                var key = (node.Pins[pin].Link, Graph.Leaves(node, pin));
                var track = Graph[key.Item1];
                if (track == null || track.Kind != TdbNodeKind.Vector || so_far > 50000) return;
                var total = so_far + track.Length;
                if (length.TryGetValue(key, out var had) && had <= total) return;
                if (length.ContainsKey(key)) queue.Remove((had, key.Item1, key.Item2));
                length[key] = total; from[key] = before;
                queue.Add((total, key.Item1, key.Item2));
            }
            for (var leg = 0; leg < point.Legs; leg++) if (leg != point.Leg) Add(junction, junction.InPins + leg, null, 0);
            while (queue.Count > 0)
            {
                var (total, vector, forward) = queue.Min;
                queue.Remove(queue.Min);
                var node = Graph.Next(vector, forward, out var pin);
                if (node == null) continue;
                if (pin >= node.InPins)
                {
                    if (back.Contains(node.Id))
                    {
                        var way = new List<(int, bool)>();
                        for ((int, bool)? at = (vector, forward); at != null; at = from[at.Value]) way.Insert(0, at.Value);
                        SwitchStep(i).Passing = way;
                        Walk();
                        return Points[i].Step?.Passing != null ? null : "The other track comes back to the path in the wrong direction.";
                    }
                    Add(node, 0, (vector, forward), total);
                }
                else for (var p = node.InPins; p < node.Pins.Length; p++) Add(node, p, (vector, forward), total);
            }
            return "The other track does not come back to the path before the next reverse point, passing path or the end.";
        }

        // ---------------------------------------------------------------- the file

        public const uint None = 0xffffffff;
        const uint AiOnly = 0x20;

        public sealed class PatNode { public uint Flags, Main = None, Siding = None; public int Pdp; }
        public sealed class Pat { public readonly List<(TrackPose At, int Kind, int Flag)> Places = new List<(TrackPose, int, int)>(); public readonly List<PatNode> Nodes = new List<PatNode>(); }

        /// <summary>The nodes and places of the .pat file. Every switch passed is a node; a point in between is added where two tracks join
        /// the same two switches; passing path nodes follow the switch where they leave.</summary>
        public Pat ToPat()
        {
            var pat = new Pat();
            var places = new Dictionary<int, int>();
            PatNode Junction(int id)
            {
                if (!places.TryGetValue(id, out var place)) { places[id] = place = pat.Places.Count; pat.Places.Add((Graph[id].Pose, 2, 0)); }
                return new PatNode { Pdp = place };
            }
            PatNode OnTrack(int vector, float offset, uint flags, bool end)
            {
                pat.Places.Add((Graph.At(vector, offset), 1, end ? 0 : 1));
                return new PatNode { Pdp = pat.Places.Count - 1, Flags = flags };
            }
            PatNode Between(int vector, float share = 0.5f) => OnTrack(vector, Graph.ClearOf(vector, Graph[vector].Length * share), 4, false);

            var joins = new Dictionary<int, PatNode>();   // point where a passing path comes back -> its last node
            PatNode before = null;
            void AddMain(PatNode node)
            {
                if (before != null) before.Main = (uint)pat.Nodes.Count;
                pat.Nodes.Add(node);
                before = node;
            }
            for (var i = 0; i < Points.Count; i++)
            {
                var p = Points[i];
                var node = p.Kind == PointKind.Switch ? Junction(p.Node)
                    : OnTrack(p.Kind == PointKind.Start ? StartVector : p.Vector, p.Offset, p.Kind == PointKind.Reverse ? 1u : p.Kind == PointKind.Wait ? (uint)p.Step.Wait << 16 | 2 : 0, p.Kind == PointKind.Start || p.Kind == PointKind.End || p.Kind == PointKind.Open);
                if (joins.TryGetValue(i, out var last)) last.Siding = (uint)pat.Nodes.Count;
                AddMain(node);
                if (i == Points.Count - 1) break;
                if (p.Step?.Passing != null)
                {
                    var side = node; var at = p.Node;
                    foreach (var (vector, forward) in p.Step.Passing)
                    {
                        void AddSide(PatNode n) { side.Siding = (uint)pat.Nodes.Count; pat.Nodes.Add(n); side = n; }
                        var next = Graph.Next(vector, forward, out _).Id;
                        if (Graph.Ambiguous(at, next)) AddSide(Between(vector));
                        at = next;
                        if (vector != p.Step.Passing[p.Step.Passing.Count - 1].Vector) AddSide(Junction(next));
                    }
                    joins[PassingEnd(i)] = side;
                }
                var q = Points[i + 1];
                if (p.Kind == PointKind.Switch && q.Kind == PointKind.Switch && Graph.Ambiguous(p.Node, q.Node)) AddMain(Between(p.Vector));
                else if (p.Kind == PointKind.Start && q.Kind == PointKind.Switch && Graph[p.Vector].Pins[0].Link == Graph[p.Vector].Pins[1].Link)
                {
                    // A loop: the next switch lies both ways, a point just ahead says which way the train starts.
                    var (vector, a, b) = Stretch(i);
                    AddMain(OnTrack(vector, a + (b - a) / 4, 4, false));
                }
            }
            return pat;
        }

        static string Clean(string text) => new string((text ?? "").Select(c => c == '"' ? '\'' : char.IsControl(c) ? ' ' : c).ToArray()).Trim();

        public string ToText()
        {
            var inv = CultureInfo.InvariantCulture;
            var pat = ToPat();
            var b = new StringBuilder();
            void L(string line) => b.Append(line).Append("\r\n");
            L("SIMISA@@@@@@@@@@JINX0P0t______");
            L("");
            L("Serial ( 1 )");
            L("TrackPDPs (");
            foreach (var (at, kind, flag) in pat.Places)
                L(string.Format(inv, "\tTrackPDP ( {0,6:D} {1,6:D} {2,9:F3} {3,9:F3} {4,9:F3} {5} {6} )", at.TileX, at.TileZ, at.P.X, at.P.Y, at.P.Z, kind, flag));
            L(")");
            L("TrackPath (");
            L("\tTrPathName ( \"" + Clean(Id) + "\" )");
            L("\tTrPathFlags ( " + (NotForPlayer ? AiOnly : 0).ToString("x8", inv) + " )");
            L("\tName ( \"" + Clean(Name) + "\" )");
            L("\tTrPathStart ( \"" + Clean(From) + "\" )");
            L("\tTrPathEnd ( \"" + Clean(To) + "\" )");
            L("\tTrPathNodes ( " + pat.Nodes.Count.ToString(inv));
            foreach (var n in pat.Nodes)
                L(string.Format(inv, "\t\tTrPathNode ( {0:x8} {1} {2} {3} )", n.Flags, n.Main, n.Siding, n.Pdp));
            L("\t)");
            L(")");
            return b.ToString();
        }

        /// <summary>UTF-16 with its mark, as the files of the original editor.</summary>
        public byte[] ToBytes() => Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(ToText())).ToArray();

        /// <summary>A name that can be a file name.</summary>
        public static string FileName(string name)
        {
            var bad = "\\/:*?\"<>|";
            return new string((name ?? "").Where(c => c >= ' ' && bad.IndexOf(c) < 0).ToArray()).Trim().TrimEnd('.');
        }

        /// <summary>Reads a .pat file onto the track. Points that don't lie on the track any more end it there (Problem); without a start
        /// it throws InvalidDataException.</summary>
        public static TrainPath FromFile(string file, PathGraph graph)
        {
            var source = new PathFile(file);
            var pat = new Pat();
            foreach (var p in source.TrackPDPs) pat.Places.Add((new TrackPose(p.TileX, p.TileZ, new Vector3(p.X, p.Y, p.Z), 0, 0, 0), p.junctionFlag, p.invalidFlag));
            foreach (var n in source.TrPathNodes) pat.Nodes.Add(new PatNode { Flags = n.pathFlags, Main = n.nextMainNode, Siding = n.nextSidingNode, Pdp = (int)n.fromPDP });
            var path = FromPat(pat, graph);
            path.Id = Path.GetFileNameWithoutExtension(file);
            path.Name = source.Name ?? ""; path.From = source.Start ?? ""; path.To = source.End ?? "";
            path.NotForPlayer = !source.IsPlayerPath;
            return path;
        }

        public static TrainPath FromPat(Pat pat, PathGraph graph)
        {
            if (pat.Nodes.Count < 2) throw new InvalidDataException("the path has fewer than two points");
            Exception Broken(int n) => new InvalidDataException("the track does not run on at point " + Math.Min(n + 1, pat.Nodes.Count) + " of " + pat.Nodes.Count);
            var spots = new Dictionary<int, (int Junction, int Vector, float Offset)>();
            var junctions = graph.Nodes.Where(n => n.Kind == TdbNodeKind.Junction).ToList();
            (int Junction, int Vector, float Offset) Spot(int n)
            {
                var pdp = pat.Nodes[n].Pdp;
                if (spots.TryGetValue(pdp, out var spot)) return spot;
                if (pdp < 0 || pdp >= pat.Places.Count) throw Broken(n);
                var at = pat.Places[pdp];
                var east = at.At.TileX * 2048.0 + at.At.P.X; var north = at.At.TileZ * 2048.0 + at.At.P.Z;
                if (at.Kind == 2)
                {
                    var best = junctions.Select(j => (j.Id, D: Math.Abs(j.Pose.TileX * 2048.0 + j.Pose.P.X - east) + Math.Abs(j.Pose.TileZ * 2048.0 + j.Pose.P.Z - north) + Math.Abs(j.Pose.P.Y - at.At.P.Y) / 100)).OrderBy(x => x.D).FirstOrDefault();
                    if (best.Id == 0 || best.D > 5) throw Broken(n);
                    spot = (best.Id, 0, 0);
                }
                else
                {
                    var found = graph.Locate(east, north, 2.5);
                    if (found == null) throw Broken(n);
                    spot = (0, found.Value.Vector, found.Value.Offset);
                }
                return spots[pdp] = spot;
            }
            // Two tracks lie side by side at this point: the one that joins the other point is meant.
            bool Joins(int n, Func<PathGraph.Node, bool> wanted)
            {
                var pdp = pat.Nodes[n].Pdp;
                var at = pat.Places[pdp].At;
                var near = graph.Nodes.Where(v => v.Kind == TdbNodeKind.Vector && v.Pieces.Count > 0 && v.Pins.Length == 2 && wanted(v))
                    .Select(v => (v.Id, P: graph.Nearest(v, at.TileX * 2048.0 + at.P.X, at.TileZ * 2048.0 + at.P.Z, 2.5))).Where(x => x.P.Off <= 2.5).OrderBy(x => x.P.Off).ToList();
                if (near.Count == 0) return false;
                spots[pdp] = (0, near[0].Id, near[0].P.Offset);
                return true;
            }
            // The track between two points that follow each other, and which way along it.
            (int Vector, bool Forward) Between(int a, int b)
            {
                var x = Spot(a); var y = Spot(b);
                if (x.Junction == 0 && y.Junction == 0)
                {
                    if (x.Vector != y.Vector && !Joins(b, v => v.Id == x.Vector)) throw Broken(a);
                    y = Spot(b);
                    return (x.Vector, y.Offset >= x.Offset);
                }
                if (y.Junction == 0)
                {
                    var j = graph[x.Junction];
                    if (!j.Pins.Any(p => p.Link == y.Vector) && !Joins(b, v => j.Pins.Any(p => p.Link == v.Id))) throw Broken(a);
                    y = Spot(b);
                    for (var p = 0; p < j.Pins.Length; p++) if (j.Pins[p].Link == y.Vector) return (y.Vector, graph.Leaves(j, p));
                    throw Broken(a);
                }
                if (x.Junction == 0)
                {
                    if (!graph[x.Vector].Pins.Any(p => p.Link == y.Junction) && !Joins(a, v => v.Pins.Any(p => p.Link == y.Junction))) throw Broken(a);
                    x = Spot(a);
                    var pins = graph[x.Vector].Pins;
                    if (pins[0].Link == y.Junction && pins[1].Link == y.Junction) return (x.Vector, x.Offset > graph[x.Vector].Length / 2);
                    if (pins[1].Link == y.Junction) return (x.Vector, true);
                    if (pins[0].Link == y.Junction) return (x.Vector, false);
                    throw Broken(a);
                }
                var from = graph[x.Junction];
                for (var p = 0; p < from.Pins.Length; p++)
                {
                    var track = graph[from.Pins[p].Link];
                    if (track == null || track.Kind != TdbNodeKind.Vector) continue;
                    var forward = graph.Leaves(from, p);
                    if (track.Pins[forward ? 1 : 0].Link == y.Junction) return (track.Id, forward);
                }
                throw Broken(a);
            }
            int LegOf(int junction, int vector, bool forward)
            {
                var j = graph[junction];
                for (var p = j.InPins; p < j.Pins.Length; p++) if (j.Pins[p].Link == vector && graph.Leaves(j, p) == forward) return p - j.InPins;
                return -1;
            }

            var order = new List<int>();
            for (uint n = 0; n != None && order.Count <= pat.Nodes.Count; n = pat.Nodes[(int)n].Main)
            {
                if (n >= pat.Nodes.Count) throw Broken(order.Count);
                order.Add((int)n);
            }
            Between(order[0], order[1]);
            var first = Spot(order[0]);
            if (first.Junction != 0)
            {
                // Starts right on a switch: a little further along the track that follows.
                var (vector, forward) = Between(order[0], order[1]);
                first = (0, vector, forward ? Math.Min(1, graph[vector].Length / 2) : graph[vector].Length - Math.Min(1, graph[vector].Length / 2));
                spots[pat.Nodes[order[0]].Pdp] = first;
            }
            var path = new TrainPath(graph) { StartVector = first.Vector, StartOffset = first.Offset, StartForward = Between(order[0], order[1]).Forward };
            try { for (var i = 1; i < order.Count; i++) ReadPoint(i); }
            catch (InvalidDataException error) { path.Problem = error.Message; }
            void ReadPoint(int i)
            {
                var spot = Spot(order[i]); var node = pat.Nodes[order[i]];
                var last = i == order.Count - 1;
                if (spot.Junction == 0)
                {
                    Between(order[i - 1], order[i]);
                    spot = Spot(order[i]);
                    if (last) path.Steps.Add(new Step { Kind = StepKind.End, Node = spot.Vector, Offset = spot.Offset });
                    else if ((node.Flags & 1) != 0) path.Steps.Add(new Step { Kind = StepKind.Reverse, Node = spot.Vector, Offset = spot.Offset });
                    else if ((node.Flags & 2) != 0) path.Steps.Add(new Step { Kind = StepKind.Wait, Node = spot.Vector, Offset = spot.Offset, Wait = (int)(node.Flags >> 16) });
                    return;
                }
                if (last)
                {
                    var (vector, forward) = Between(order[i - 1], order[i]);
                    path.Steps.Add(new Step { Kind = StepKind.End, Node = vector, Offset = forward ? graph[vector].Length : 0 });
                    return;
                }
                var next = Between(order[i], order[i + 1]);
                var leg = LegOf(spot.Junction, next.Vector, next.Forward);
                if (leg < 0) return;   // passed from a leg towards the single track
                var step = new Step { Kind = StepKind.Switch, Node = spot.Junction, Leg = leg };
                if (node.Siding != None)
                {
                    step.Passing = new List<(int, bool)>();
                    var at = order[i];
                    for (var n = node.Siding; n != None && step.Passing.Count < pat.Nodes.Count; n = pat.Nodes[(int)n].Siding)
                    {
                        if (n >= pat.Nodes.Count) throw Broken(at);
                        var way = Between(at, (int)n);
                        if (step.Passing.Count == 0 || step.Passing[step.Passing.Count - 1] != way) step.Passing.Add(way);
                        at = (int)n;
                        if (pat.Nodes[at].Main != None) break;   // back on the main path
                    }
                }
                path.Steps.Add(step);
            }
            path.Walk();
            if (path.Problem == null)
            {
                var wanted = order.Select(n => Spot(n).Junction).Where(j => j != 0).ToList();
                var got = path.Points.Where(p => p.Kind == PointKind.Switch).Select(p => p.Node).ToList();
                var same = wanted.Zip(got, (a, b) => a == b).TakeWhile(x => x).Count();
                if (same < wanted.Count - 1 || !path.HasEnd) path.Problem = "the path does not follow the track after switch " + same + " of " + wanted.Count;
            }
            return path;
        }

        /// <summary>The same path on a newer copy of the track, found again by its places.</summary>
        public TrainPath MoveTo(PathGraph graph)
        {
            var moved = FromPat(ToPat(), graph);
            moved.Id = Id; moved.Name = Name; moved.From = From; moved.To = To; moved.NotForPlayer = NotForPlayer;
            if (!HasEnd) { moved.Steps.RemoveAll(s => s.Kind == StepKind.End); moved.Walk(); }
            return moved;
        }

        /// <summary>A copy of the choices, for undo.</summary>
        public (int Vector, float Offset, bool Forward, List<Step> Steps) Snapshot() => (StartVector, StartOffset, StartForward, Steps.Select(s => s.Copy()).ToList());
        public void Restore((int Vector, float Offset, bool Forward, List<Step> Steps) from) { StartVector = from.Vector; StartOffset = from.Offset; StartForward = from.Forward; Steps = from.Steps.Select(s => s.Copy()).ToList(); Walk(); }

        // ---------------------------------------------------------------- waiting points

        public static (PathWait Kind, int A, int B) ReadWait(int value)
        {
            if (value >= 30000 && value < 40000) return (PathWait.UntilTime, value / 100 % 100, value % 100);
            if (value > 40000 && value < 50000) return (PathWait.KeepFront, value / 100 % 100, value % 100);
            if (value > 50000 && value < 60000) return (PathWait.KeepRear, value / 100 % 100, value % 100);
            if (value == 60001) return (PathWait.JoinTrain, 0, 0);
            if (value == 60002) return (PathWait.PassSignal, 0, 0);
            if (value == 60021) return (PathWait.HornCrossing, 0, 0);
            if (value >= 60011 && value <= 60020) return (PathWait.Horn, value - 60010, 0);
            return (PathWait.Seconds, value, 0);
        }

        /// <summary>A: seconds, hour, or cars to keep; B: minute, or seconds after uncoupling.</summary>
        public static int WaitNumber(PathWait kind, int a, int b)
        {
            int In(int v, int low, int high) => Math.Max(low, Math.Min(high, v));
            switch (kind)
            {
                case PathWait.UntilTime: return 30000 + In(a, 0, 23) * 100 + In(b, 0, 59);
                case PathWait.KeepFront: return 40000 + In(a, 1, 99) * 100 + In(b, 0, 99);
                case PathWait.KeepRear: return 50000 + In(a, 1, 99) * 100 + In(b, 0, 99);
                case PathWait.JoinTrain: return 60001;
                case PathWait.PassSignal: return 60002;
                case PathWait.HornCrossing: return 60021;
                case PathWait.Horn: return 60010 + In(a, 1, 10);
                default: return In(a, 1, 29999);
            }
        }

        public static string WaitText(int value)
        {
            var (kind, a, b) = ReadWait(value);
            switch (kind)
            {
                case PathWait.UntilTime: return "until " + a.ToString("00") + ":" + b.ToString("00");
                case PathWait.KeepFront: return "uncouple, keep first " + a + ", " + b + " s";
                case PathWait.KeepRear: return "uncouple, keep last " + a + ", " + b + " s";
                case PathWait.JoinTrain: return "join train";
                case PathWait.PassSignal: return "pass signal";
                case PathWait.HornCrossing: return "horn, crossing";
                case PathWait.Horn: return "horn " + a + " s";
                default: return a >= 60 ? a / 60 + " min" + (a % 60 > 0 ? " " + a % 60 + " s" : "") : a + " s";
            }
        }
    }
}
