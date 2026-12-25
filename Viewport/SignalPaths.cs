// ORE - Other Route Editor
// File: Viewport/SignalPaths.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-16 02:28 UTC  Created. Arrows along the track a signal covers: for every normal signal (within 3 km of the camera)
//                         whose aspect is not Stop, a green arrow from the signal along the route set by the switches to
//                         the next normal signal in the same direction, and red arrows along the other branches of
//                         facing switches on that way (also to their next signal). Drawn 1.5 m above the rails, each
//                         walk limited to 3 km. Rebuilt when an aspect or a switch changes or the camera changes tile.
//                         Walks the TDB itself: vector nodes as polylines (tsection.dat curves), junction pins, and
//                         signal items on each node (direction 0 = facing travel along the node's own direction).
//                         At a switch named in a signal head's link (TrSignalDirs: junction node + route), each linked
//                         route is green when its head is not at Stop and red otherwise, whatever way the switch is set.
//                         Signal marker: at every normal signal's position a solid bar across the track at rail height
//                         with an arrow in the direction the signal protects (green: not at Stop, red: Stop).
//   2026-12-16 02:31 UTC  Signal marker is a solid symbol lying on the track (user's drawing): a bar across the rails
//                         with a stem and a filled arrow head pointing the way the signal protects.
//   2026-12-16 02:41 UTC  Track symbol 1.5 m long (was 3.4 m); bar still spans the rails.
//   2026-12-16 03:02 UTC  At a switch named in a head's link (TDB TrSignalDir ( junction node, ?, route, ? )), each linked
//                         route is drawn only along its onward vector node (junction TrPins[in-pins + route], the head's
//                         JunctionMainNode in Open Rails) and stops there with an arrow head, instead of running on to
//                         the next signal (user report).
//   2026-12-16 03:06 UTC  StopConflicting (absolute signals): clearing a signal sets to Stop every other cleared normal
//                         signal whose route shares a junction with it (linked switches plus the junctions on the set
//                         route to the next signal, facing or trailing). Caches locked (UI and updater threads).
//   2026-12-16 05:10 UTC  TrackBetween() for the track item markers; Triangles, Lines and World shared with them.
//   2026-12-16 21:18 UTC  RoadBetween(): the same along a road database (.rdb) node, for car spawner lines.
//   2026-12-20 00:53 UTC  User: signal arrows missing for new signals. The signal list and node lines were kept from the first
//                         read; now dropped when the track database is read again after Ctrl+S (TrackDbReload.Version).
//   2026-12-20 13:31 UTC  User: start marker didn't follow a moved signal. The marker now stands where the signal's item is in
//                         the editor's copy of the .tdb (moves live), not only where Open Rails read it at load / Ctrl+S.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Orts.Formats.Msts;
using Orts.Simulation.Signalling;
using ORTS.Common;

namespace Orts.Viewer3D
{
    public class SignalPaths
    {
        const double MaxWalkM = 3000;
        const double CameraRangeM = 3000;
        const float HeightM = 1.5f;
        const double ChevronEveryM = 25;
        const int MaxBranchDepth = 4;
        const float CurveStepRadians = (float)(2 * Math.PI / 180);
        static readonly Color Clear = new Color(40, 255, 40);
        static readonly Color Alternate = new Color(255, 40, 40);

        public bool Visible = true;
        // Guards the node and signal caches: the arrows build on the updater thread, conflict checks run on the UI thread.
        readonly object Sync = new object();

        readonly Viewer Viewer;
        readonly TrackLines.LineMaterial Material;
        readonly Dictionary<int, NodeLine> NodeLines = new Dictionary<int, NodeLine>();
        readonly Dictionary<int, NodeLine> RoadNodeLines = new Dictionary<int, NodeLine>();
        // Normal signals on each vector node: distance along the node and the direction they face.
        Dictionary<int, List<(double Distance, int Direction, SignalObject Signal)>> SignalsOnNode;
        int SeenReload = TrackDbReload.Version;
        int SeenTdbEdit = -1;
        int BuiltVersion = -1, BuiltTileX = int.MinValue, BuiltTileZ = int.MinValue;
        // World-space line list (metres, MSTS X/Y/Z) of the last build.
        List<(Vector3d A, Vector3d B, Color Color)> Built = new List<(Vector3d, Vector3d, Color)>();
        // Filled triangles (signal markers) of the last build.
        List<(Vector3d A, Vector3d B, Vector3d C, Color Color)> BuiltTriangles = new List<(Vector3d, Vector3d, Vector3d, Color)>();

        public SignalPaths(Viewer viewer)
        {
            Viewer = viewer;
            Material = new TrackLines.LineMaterial(viewer);
        }

        public struct Vector3d
        {
            public double X, Y, Z;
            public Vector3d(double x, double y, double z) { X = x; Y = y; Z = z; }
            public static Vector3d Lerp(Vector3d a, Vector3d b, double t) => new Vector3d(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);
            public double DistanceTo(Vector3d o) => Math.Sqrt((X - o.X) * (X - o.X) + (Y - o.Y) * (Y - o.Y) + (Z - o.Z) * (Z - o.Z));
        }

        /// <summary>A vector node's centre line in its own direction, world metres, with distance along it.</summary>
        class NodeLine
        {
            public readonly List<Vector3d> Points = new List<Vector3d>();
            public readonly List<double> Distances = new List<double>();
            public double Length => Distances.Count > 0 ? Distances[Distances.Count - 1] : 0;

            public void Add(Vector3d p)
            {
                Distances.Add(Points.Count == 0 ? 0 : Distances[Distances.Count - 1] + Points[Points.Count - 1].DistanceTo(p));
                Points.Add(p);
            }

            public Vector3d At(double d)
            {
                if (Points.Count == 0)
                    return new Vector3d();
                if (d <= 0)
                    return Points[0];
                for (var i = 1; i < Points.Count; i++)
                    if (Distances[i] >= d)
                    {
                        var span = Distances[i] - Distances[i - 1];
                        return Vector3d.Lerp(Points[i - 1], Points[i], span > 0 ? (d - Distances[i - 1]) / span : 0);
                    }
                return Points[Points.Count - 1];
            }

            /// <summary>Distance along the line of the point nearest to p (horizontal).</summary>
            public double Project(Vector3d p)
            {
                var best = 0.0;
                var bestDistance = double.MaxValue;
                for (var i = 1; i < Points.Count; i++)
                {
                    var a = Points[i - 1];
                    var b = Points[i];
                    var dx = b.X - a.X;
                    var dz = b.Z - a.Z;
                    var length2 = dx * dx + dz * dz;
                    var t = length2 > 0 ? Math.Max(0, Math.Min(1, ((p.X - a.X) * dx + (p.Z - a.Z) * dz) / length2)) : 0;
                    var x = a.X + dx * t - p.X;
                    var z = a.Z + dz * t - p.Z;
                    var distance = x * x + z * z;
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        best = Distances[i - 1] + (Distances[i] - Distances[i - 1]) * t;
                    }
                }
                return best;
            }

            /// <summary>The points between two distances (either order), in the order from -> to.</summary>
            public IEnumerable<Vector3d> Between(double from, double to)
            {
                yield return At(from);
                if (from < to)
                {
                    for (var i = 0; i < Points.Count; i++)
                        if (Distances[i] > from && Distances[i] < to)
                            yield return Points[i];
                }
                else
                {
                    for (var i = Points.Count - 1; i >= 0; i--)
                        if (Distances[i] < from && Distances[i] > to)
                            yield return Points[i];
                }
                yield return At(to);
            }
        }

        internal static Vector3d World(int tileX, int tileZ, float x, float y, float z) => new Vector3d(tileX * 2048.0 + x, y, tileZ * 2048.0 + z);

        NodeLine LineOf(int nodeIndex)
        {
            if (NodeLines.TryGetValue(nodeIndex, out var line))
                return line;
            line = BuildLine(Viewer.Simulator.TDB.TrackDB.TrackNodes[nodeIndex]);
            NodeLines.Add(nodeIndex, line);
            return line;
        }

        NodeLine RoadLineOf(int nodeIndex)
        {
            if (RoadNodeLines.TryGetValue(nodeIndex, out var line))
                return line;
            line = BuildLine(Viewer.Simulator.RDB.RoadTrackDB.TrackNodes[nodeIndex]);
            RoadNodeLines.Add(nodeIndex, line);
            return line;
        }

        /// <summary>Points along one vector node (track or road), section by section.</summary>
        NodeLine BuildLine(TrackNode node)
        {
            var line = new NodeLine();
            var tsection = Viewer.Simulator.TSectionDat;
            var sections = node?.TrVectorNode?.TrVectorSections;
            if (sections != null)
            {
                foreach (var section in sections)
                {
                    var start = World(section.TileX, section.TileZ, section.X, section.Y, section.Z);
                    if (line.Points.Count == 0 || line.Points[line.Points.Count - 1].DistanceTo(start) > 0.01)
                        line.Add(start);
                    var trackSection = tsection.TrackSections.Get(section.SectionIndex);
                    if (trackSection == null)
                        continue;
                    var orientation = Matrix.CreateFromYawPitchRoll(section.AY, section.AX, section.AZ);
                    if (trackSection.SectionCurve != null)
                    {
                        // Same curve maths as TrackLines (Open Rails Traveller).
                        var sign = Math.Sign(trackSection.SectionCurve.Angle);
                        var totalRadians = Math.Abs(MathHelper.ToRadians(trackSection.SectionCurve.Angle));
                        var steps = Math.Max(1, (int)Math.Ceiling(totalRadians / CurveStepRadians));
                        var startToCentre = Vector3.Right * trackSection.SectionCurve.Radius * sign;
                        for (var i = 1; i <= steps; i++)
                        {
                            var displacement = Matrix.Identity;
                            displacement.Translation = -startToCentre;
                            displacement *= Matrix.CreateRotationY(totalRadians * i / steps * sign);
                            displacement.Translation += startToCentre;
                            displacement *= orientation;
                            var d = displacement.Translation;
                            line.Add(new Vector3d(start.X + d.X, start.Y + d.Y, start.Z + d.Z));
                        }
                    }
                    else if (trackSection.SectionSize != null)
                    {
                        var d = Vector3.Transform(new Vector3(0, 0, trackSection.SectionSize.Length), orientation);
                        line.Add(new Vector3d(start.X + d.X, start.Y + d.Y, start.Z + d.Z));
                    }
                }
            }
            return line;
        }

        void FindSignals()
        {
            SignalsOnNode = new Dictionary<int, List<(double, int, SignalObject)>>();
            var signals = Viewer.Simulator.Signals?.SignalObjects;
            var items = Viewer.Simulator.TDB?.TrackDB?.TrItemTable;
            if (signals == null || items == null)
                return;
            foreach (var signal in signals)
            {
                if (signal == null || !signal.isSignalNormal() || signal.trackNode <= 0 || signal.SignalHeads.Count == 0)
                    continue;
                var index = signal.SignalHeads[0].TDBIndex;
                if (index < 0 || index >= items.Length || items[index] == null)
                    continue;
                var item = items[index];
                var distance = EditorDistance(index, signal.trackNode, out var edited)
                    ? edited
                    : LineOf(signal.trackNode).Project(World(item.TileX, item.TileZ, item.X, item.Y, item.Z));
                if (!SignalsOnNode.TryGetValue(signal.trackNode, out var list))
                    SignalsOnNode.Add(signal.trackNode, list = new List<(double, int, SignalObject)>());
                list.Add((distance, signal.direction, signal));
            }
        }

        /// <summary>Where the item is in the editor's copy of the .tdb (it moves as soon as its signal is moved), as a distance
        /// along the node line; false when the copy is busy or the item is on another node there.</summary>
        bool EditorDistance(int itemId, int nodeId, out double distance)
        {
            distance = 0;
            if (!TdbSession.Ready || TdbSession.Catalog == null) return false;
            if (!System.Threading.Monitor.TryEnter(TdbSession.Lock)) return false;
            try
            {
                var tdb = TdbSession.Tdb;
                if (tdb == null || itemId < 0 || itemId >= tdb.Items.Count || tdb.Items[itemId] == null) return false;
                var node = ORE.TrackDb.TdbItems.NodeOf(tdb, itemId);
                if (node == null || node.Id != nodeId) return false;
                var pose = new ORE.TrackDb.NodePath(node, TdbSession.Catalog).At(ORE.TrackDb.TdbModel.ItemDistance(tdb.Items[itemId]));
                distance = LineOf(nodeId).Project(World(pose.TileX, pose.TileZ, pose.P.X, pose.P.Y, pose.P.Z));
                return true;
            }
            catch (Exception) { return false; }
            finally { System.Threading.Monitor.Exit(TdbSession.Lock); }
        }

        static bool ShowsClear(SignalObject signal) => signal.SignalHeads.Any(h => h.state != MstsSignalAspect.STOP);

        [CallOnThread("Updater")]
        public void PrepareFrame(RenderFrame frame)
        {
            if (!Visible || Viewer.Simulator.TDB?.TrackDB?.TrackNodes == null)
                return;
            var camera = Viewer.Camera;
            if (SeenReload != TrackDbReload.Version)
            {
                // The track database was read again (Ctrl+S): new signals, new node lines.
                SeenReload = TrackDbReload.Version;
                lock (Sync)
                {
                    SignalsOnNode = null;
                    NodeLines.Clear();
                    RoadNodeLines.Clear();
                }
                BuiltVersion = -1;
            }
            if (SeenTdbEdit != TdbSession.Version)
            {
                // An item was moved in the editor's copy of the .tdb: markers stand where the items are now.
                SeenTdbEdit = TdbSession.Version;
                lock (Sync) SignalsOnNode = null;
                BuiltVersion = -1;
            }
            var version = SignalControl.Version * 7919 + Switches.Version;
            if (version != BuiltVersion || camera.TileX != BuiltTileX || camera.TileZ != BuiltTileZ)
            {
                BuiltVersion = version;
                BuiltTileX = camera.TileX;
                BuiltTileZ = camera.TileZ;
                try
                {
                    lock (Sync)
                        Build(camera.TileX, camera.TileZ);
                }
                catch (Exception error)
                {
                    System.Diagnostics.Trace.TraceWarning("ORE signal arrows: {0}", error.Message);
                    Built = new List<(Vector3d, Vector3d, Color)>();
                    BuiltTriangles = new List<(Vector3d, Vector3d, Vector3d, Color)>();
                }
            }
            var originX0 = camera.TileX * 2048.0;
            var originZ0 = camera.TileZ * 2048.0;
            Vector3 Xna(Vector3d p) => new Vector3((float)(p.X - originX0), (float)p.Y, -(float)(p.Z - originZ0));
            if (BuiltTriangles.Count > 0)
            {
                // Both windings, so the symbol shows whatever the culling state.
                var triangles = new VertexPositionColor[BuiltTriangles.Count * 6];
                for (var i = 0; i < BuiltTriangles.Count; i++)
                {
                    var (a, b, c, color) = BuiltTriangles[i];
                    triangles[i * 6] = new VertexPositionColor(Xna(a), color);
                    triangles[i * 6 + 1] = new VertexPositionColor(Xna(b), color);
                    triangles[i * 6 + 2] = new VertexPositionColor(Xna(c), color);
                    triangles[i * 6 + 3] = new VertexPositionColor(Xna(a), color);
                    triangles[i * 6 + 4] = new VertexPositionColor(Xna(c), color);
                    triangles[i * 6 + 5] = new VertexPositionColor(Xna(b), color);
                }
                var identity0 = Matrix.Identity;
                frame.AddPrimitive(Material, new Triangles(triangles), RenderPrimitiveGroup.World, ref identity0);
            }
            if (Built.Count == 0)
                return;
            var vertices = new VertexPositionColor[Built.Count * 2];
            var originX = camera.TileX * 2048.0;
            var originZ = camera.TileZ * 2048.0;
            for (var i = 0; i < Built.Count; i++)
            {
                var (a, b, color) = Built[i];
                vertices[i * 2] = new VertexPositionColor(new Vector3((float)(a.X - originX), (float)a.Y, -(float)(a.Z - originZ)), color);
                vertices[i * 2 + 1] = new VertexPositionColor(new Vector3((float)(b.X - originX), (float)b.Y, -(float)(b.Z - originZ)), color);
            }
            var identity = Matrix.Identity;
            frame.AddPrimitive(Material, new Lines(vertices), RenderPrimitiveGroup.World, ref identity);
        }

        void Build(int tileX, int tileZ)
        {
            if (SignalsOnNode == null)
                FindSignals();
            var built = new List<(Vector3d, Vector3d, Color)>();
            var triangles = new List<(Vector3d, Vector3d, Vector3d, Color)>();
            var centre = new Vector3d(tileX * 2048.0 + 1024, 0, tileZ * 2048.0 + 1024);
            foreach (var pair in SignalsOnNode)
            {
                var line = LineOf(pair.Key);
                foreach (var (distance, direction, signal) in pair.Value)
                {
                    var at = line.At(distance);
                    if (Math.Abs(at.X - centre.X) > CameraRangeM || Math.Abs(at.Z - centre.Z) > CameraRangeM)
                        continue;
                    var clear = ShowsClear(signal);
                    AddSignalMarker(line, distance, direction == 0, clear ? Clear : Alternate, triangles);
                    if (clear)
                        Walk(pair.Key, distance, direction == 0, MaxWalkM, Clear, 0, built, signal);
                }
            }
            Built = built;
            BuiltTriangles = triangles;
        }

        /// <summary>Follow the track from a point until the next normal signal facing the same way, a buffer, or the length limit.</summary>
        void Walk(int nodeIndex, double from, bool forward, double remaining, Color color, int depth, List<(Vector3d, Vector3d, Color)> output, SignalObject origin)
        {
            var nodes = Viewer.Simulator.TDB.TrackDB.TrackNodes;
            var visited = 0;
            while (remaining > 0 && visited++ < 200)
            {
                var line = LineOf(nodeIndex);
                var end = forward ? line.Length : 0;
                var stopped = false;
                if (SignalsOnNode.TryGetValue(nodeIndex, out var signals))
                {
                    // Nearest signal ahead on this node facing this way.
                    var wanted = forward ? 0 : 1;
                    foreach (var (distance, direction, signal) in signals)
                    {
                        if (direction != wanted || signal == origin)
                            continue;
                        if (forward ? distance > from + 0.5 && distance < end : distance < from - 0.5 && distance > end)
                        {
                            end = distance;
                            stopped = true;
                        }
                    }
                }
                var travel = Math.Abs(end - from);
                if (travel > remaining)
                {
                    end = forward ? from + remaining : from - remaining;
                    stopped = true;
                }
                AddArrowLine(line.Between(from, end).Select(p => new Vector3d(p.X, p.Y + HeightM, p.Z)).ToList(), color, output, stopped);
                remaining -= travel;
                if (stopped)
                    return;

                // On to the junction or end node at this end of the node.
                var node = nodes[nodeIndex];
                if (node?.TrPins == null || node.TrPins.Length < 2)
                    return;
                var nextIndex = forward ? node.TrPins[1].Link : node.TrPins[0].Link;
                if (nextIndex <= 0 || nextIndex >= nodes.Length || nodes[nextIndex] == null)
                    return;
                var next = nodes[nextIndex];
                if (next.TrJunctionNode == null || next.TrPins == null)
                    return; // end of track
                var inCount = (int)next.Inpins;
                var arrivedOnInSide = false;
                for (var i = 0; i < inCount && i < next.TrPins.Length; i++)
                    if (next.TrPins[i].Link == nodeIndex)
                        arrivedOnInSide = true;
                int continueOn;
                var links = LinkedRoutes(origin, nextIndex);
                if (arrivedOnInSide && links.Count > 0 && depth == 0)
                {
                    // Switch named in the signal's head links: each linked route green when its head is clear, else red.
                    for (var route = 0; route < next.Outpins && inCount + route < next.TrPins.Length; route++)
                    {
                        var link = next.TrPins[inCount + route].Link;
                        var routeClear = links.TryGetValue(route, out var headClear) && headClear;
                        OnwardNode(nextIndex, link, remaining, routeClear ? Clear : Alternate, output);
                    }
                    return;
                }
                if (arrivedOnInSide)
                {
                    // Facing switch: the set route goes on in this colour, the others red.
                    var selected = next.TrJunctionNode.SelectedRoute;
                    continueOn = -1;
                    for (var route = 0; route < next.Outpins && inCount + route < next.TrPins.Length; route++)
                    {
                        var link = next.TrPins[inCount + route].Link;
                        if (route == selected)
                            continueOn = link;
                        else if (depth < MaxBranchDepth)
                            Enter(nextIndex, link, remaining, Alternate, depth + 1, output, origin);
                    }
                    if (continueOn < 0)
                        return;
                }
                else
                {
                    // Trailing switch: back onto the single side.
                    if (inCount < 1)
                        return;
                    continueOn = next.TrPins[0].Link;
                }
                if (!EnterNode(nextIndex, continueOn, out nodeIndex, out from, out forward))
                    return;
            }
        }

        void Enter(int junctionIndex, int vectorIndex, double remaining, Color color, int depth, List<(Vector3d, Vector3d, Color)> output, SignalObject origin, bool keepLinks = false)
        {
            if (EnterNode(junctionIndex, vectorIndex, out var node, out var from, out var forward))
                Walk(node, from, forward, remaining, color, keepLinks ? depth : Math.Max(depth, 1), output, origin);
        }

        /// <summary>The centre line of a vector node between the points nearest a and b (world metres), or null.</summary>
        public List<Vector3d> TrackBetween(int nodeIndex, Vector3d a, Vector3d b)
        {
            var nodes = Viewer.Simulator.TDB?.TrackDB?.TrackNodes;
            if (nodes == null || nodeIndex <= 0 || nodeIndex >= nodes.Length || nodes[nodeIndex]?.TrVectorNode == null)
                return null;
            lock (Sync)
            {
                var line = LineOf(nodeIndex);
                if (line.Length <= 0)
                    return null;
                return line.Between(line.Project(a), line.Project(b)).ToList();
            }
        }

        /// <summary>Points along road database node nodeIndex from the point nearest a to the point nearest b, or null.</summary>
        public List<Vector3d> RoadBetween(int nodeIndex, Vector3d a, Vector3d b)
        {
            var nodes = Viewer.Simulator.RDB?.RoadTrackDB?.TrackNodes;
            if (nodes == null || nodeIndex <= 0 || nodeIndex >= nodes.Length || nodes[nodeIndex]?.TrVectorNode == null)
                return null;
            lock (Sync)
            {
                var line = RoadLineOf(nodeIndex);
                if (line.Length <= 0)
                    return null;
                return line.Between(line.Project(a), line.Project(b)).ToList();
            }
        }

        /// <summary>
        /// Absolute signals: after a signal is cleared, every other cleared normal signal whose route passes any of the
        /// same junctions (facing or trailing, either direction) is set to its most restrictive aspect. Returns the
        /// number of signals set to Stop.
        /// </summary>
        public int StopConflicting(SignalObject cleared)
        {
            var signals = Viewer.Simulator.Signals?.SignalObjects;
            if (cleared == null || signals == null || Viewer.Simulator.TDB?.TrackDB?.TrackNodes == null)
                return 0;
            var count = 0;
            lock (Sync)
            {
                var mine = JunctionsOf(cleared);
                if (mine.Count == 0)
                    return 0;
                foreach (var other in signals)
                {
                    if (other == null || other == cleared || !other.isSignalNormal() || other.SignalHeads.Count == 0 || !ShowsClear(other))
                        continue;
                    if (!JunctionsOf(other).Overlaps(mine))
                        continue;
                    foreach (var head in other.SignalHeads)
                    {
                        var defined = head.signalType?.Aspects?.Select(a => a.Aspect).ToList();
                        if (defined != null && defined.Count > 0)
                            SignalControl.SetAspect(head, defined.Min());
                    }
                    count++;
                }
            }
            return count;
        }

        /// <summary>
        /// Junctions a normal signal's route passes: the switches named in its heads' links, then every junction on the
        /// way from the signal along the set route to the next normal signal facing the same way (or 3 km).
        /// </summary>
        HashSet<int> JunctionsOf(SignalObject signal)
        {
            var result = new HashSet<int>();
            if (SignalsOnNode == null)
                FindSignals();
            var nodes = Viewer.Simulator.TDB.TrackDB.TrackNodes;
            var items = Viewer.Simulator.TDB.TrackDB.TrItemTable;
            foreach (var head in signal.SignalHeads)
                if (head.TDBIndex >= 0 && head.TDBIndex < items.Length && items[head.TDBIndex] is SignalItem item && item.TrSignalDirs != null)
                    foreach (var dir in item.TrSignalDirs)
                        result.Add((int)dir.TrackNode);
            if (!SignalsOnNode.TryGetValue(signal.trackNode, out var here))
                return result;
            var start = here.FirstOrDefault(s => s.Signal == signal);
            if (start.Signal == null)
                return result;
            var nodeIndex = signal.trackNode;
            var from = start.Distance;
            var forward = start.Direction == 0;
            var remaining = MaxWalkM;
            var visited = 0;
            while (remaining > 0 && visited++ < 200)
            {
                var line = LineOf(nodeIndex);
                var end = forward ? line.Length : 0;
                if (SignalsOnNode.TryGetValue(nodeIndex, out var onNode))
                {
                    var wanted = forward ? 0 : 1;
                    foreach (var (distance, direction, other) in onNode)
                        if (direction == wanted && other != signal && (forward ? distance > from + 0.5 && distance < end : distance < from - 0.5 && distance > end))
                            return result; // next signal reached before the end of this node
                }
                remaining -= Math.Abs(end - from);
                if (remaining <= 0)
                    return result;
                var node = nodes[nodeIndex];
                if (node?.TrPins == null || node.TrPins.Length < 2)
                    return result;
                var nextIndex = forward ? node.TrPins[1].Link : node.TrPins[0].Link;
                if (nextIndex <= 0 || nextIndex >= nodes.Length || nodes[nextIndex]?.TrJunctionNode == null || nodes[nextIndex].TrPins == null)
                    return result;
                var next = nodes[nextIndex];
                result.Add(nextIndex);
                var inCount = (int)next.Inpins;
                var arrivedOnInSide = false;
                for (var i = 0; i < inCount && i < next.TrPins.Length; i++)
                    if (next.TrPins[i].Link == nodeIndex)
                        arrivedOnInSide = true;
                int continueOn;
                if (arrivedOnInSide)
                {
                    var pin = inCount + next.TrJunctionNode.SelectedRoute;
                    if (pin < inCount || pin >= next.TrPins.Length)
                        return result;
                    continueOn = next.TrPins[pin].Link;
                }
                else
                {
                    if (inCount < 1)
                        return result;
                    continueOn = next.TrPins[0].Link;
                }
                if (!EnterNode(nextIndex, continueOn, out nodeIndex, out from, out forward))
                    return result;
            }
            return result;
        }

        /// <summary>
        /// A linked route covers only the onward vector node of the junction (the head's JunctionMainNode in Open Rails:
        /// the junction's TrPins[in-pins + route]), ending with an arrow head at the end of that node.
        /// </summary>
        void OnwardNode(int junctionIndex, int vectorIndex, double remaining, Color color, List<(Vector3d, Vector3d, Color)> output)
        {
            if (!EnterNode(junctionIndex, vectorIndex, out var node, out var from, out var forward))
                return;
            var line = LineOf(node);
            var end = forward ? line.Length : 0;
            if (Math.Abs(end - from) > remaining)
                end = forward ? from + remaining : from - remaining;
            AddArrowLine(line.Between(from, end).Select(p => new Vector3d(p.X, p.Y + HeightM, p.Z)).ToList(), color, output, true);
        }

        /// <summary>Routes of a junction named in the signal's head links (TrSignalDirs), with whether that head is clear.</summary>
        Dictionary<int, bool> LinkedRoutes(SignalObject signal, int junctionIndex)
        {
            var result = new Dictionary<int, bool>();
            var items = Viewer.Simulator.TDB.TrackDB.TrItemTable;
            foreach (var head in signal.SignalHeads)
            {
                if (head.TDBIndex < 0 || head.TDBIndex >= items.Length || !(items[head.TDBIndex] is SignalItem item) || item.TrSignalDirs == null)
                    continue;
                foreach (var dir in item.TrSignalDirs)
                {
                    if ((int)dir.TrackNode != junctionIndex)
                        continue;
                    var route = (int)dir.LinkLRPath;
                    var clear = head.state != MstsSignalAspect.STOP;
                    result[route] = result.TryGetValue(route, out var already) ? already || clear : clear;
                }
            }
            return result;
        }

        /// <summary>
        /// Solid symbol on the track at the signal: a bar across the rails, a stem and an arrow head pointing the way
        /// the signal protects (as the user's drawing).
        /// </summary>
        static void AddSignalMarker(NodeLine line, double distance, bool forward, Color color, List<(Vector3d, Vector3d, Vector3d, Color)> output)
        {
            var a = line.At(Math.Max(0, distance - 1));
            var b = line.At(Math.Min(line.Length, distance + 1));
            var dx = b.X - a.X;
            var dz = b.Z - a.Z;
            var length = Math.Sqrt(dx * dx + dz * dz);
            if (length < 0.001)
                return;
            dx /= length;
            dz /= length;
            if (!forward)
            {
                dx = -dx;
                dz = -dz;
            }
            var at = line.At(distance);
            var y = at.Y + 0.25; // just above the rail heads
            // Local frame: u along the protected direction, v across the track.
            Vector3d P(double u, double v) => new Vector3d(at.X + dx * u + dz * v, y, at.Z + dz * u - dx * v);
            void Quad(double u0, double v0, double u1, double v1)
            {
                output.Add((P(u0, v0), P(u1, v0), P(u1, v1), color));
                output.Add((P(u0, v0), P(u1, v1), P(u0, v1), color));
            }
            // 1.5 m long; the bar still spans the rails.
            const double halfBar = 0.8, barDepth = 0.2, halfStem = 0.12, stemEnd = 0.95, halfHead = 0.4, headEnd = 1.5;
            Quad(0, -halfBar, barDepth, halfBar);              // bar across the rails
            Quad(barDepth, -halfStem, stemEnd, halfStem);      // stem
            output.Add((P(stemEnd, -halfHead), P(headEnd, 0), P(stemEnd, halfHead), color)); // arrow head
        }

        /// <summary>Start along a vector node from the junction it is linked to.</summary>
        bool EnterNode(int junctionIndex, int vectorIndex, out int nodeIndex, out double from, out bool forward)
        {
            var nodes = Viewer.Simulator.TDB.TrackDB.TrackNodes;
            nodeIndex = vectorIndex;
            from = 0;
            forward = true;
            if (vectorIndex <= 0 || vectorIndex >= nodes.Length || nodes[vectorIndex]?.TrVectorNode == null || nodes[vectorIndex].TrPins == null || nodes[vectorIndex].TrPins.Length < 2)
                return false;
            var pins = nodes[vectorIndex].TrPins;
            if (pins[0].Link == junctionIndex)
                return true; // enter at its start, go forward
            forward = false;
            from = LineOf(vectorIndex).Length;
            return pins[1].Link == junctionIndex;
        }

        /// <summary>The polyline as lines, with a chevron every 25 m and an arrow head at the end when it stops.</summary>
        static void AddArrowLine(List<Vector3d> points, Color color, List<(Vector3d, Vector3d, Color)> output, bool arrowHead)
        {
            var sinceChevron = ChevronEveryM / 2;
            for (var i = 1; i < points.Count; i++)
            {
                var a = points[i - 1];
                var b = points[i];
                var length = a.DistanceTo(b);
                if (length < 0.001)
                    continue;
                output.Add((a, b, color));
                var travelled = 0.0;
                while (sinceChevron + (length - travelled) >= ChevronEveryM)
                {
                    travelled += ChevronEveryM - sinceChevron;
                    sinceChevron = 0;
                    Chevron(Vector3d.Lerp(a, b, travelled / length), a, b, color, output, 1.5);
                }
                sinceChevron += length - travelled;
            }
            if (arrowHead && points.Count >= 2)
                Chevron(points[points.Count - 1], points[points.Count - 2], points[points.Count - 1], color, output, 3);
        }

        static void Chevron(Vector3d tip, Vector3d a, Vector3d b, Color color, List<(Vector3d, Vector3d, Color)> output, double size)
        {
            var dx = b.X - a.X;
            var dz = b.Z - a.Z;
            var length = Math.Sqrt(dx * dx + dz * dz);
            if (length < 0.001)
                return;
            dx /= length;
            dz /= length;
            var left = new Vector3d(tip.X - dx * size - dz * size * 0.6, tip.Y, tip.Z - dz * size + dx * size * 0.6);
            var right = new Vector3d(tip.X - dx * size + dz * size * 0.6, tip.Y, tip.Z - dz * size - dx * size * 0.6);
            output.Add((left, tip, color));
            output.Add((right, tip, color));
        }

        internal class Triangles : RenderPrimitive
        {
            readonly VertexPositionColor[] Vertices;
            public Triangles(VertexPositionColor[] vertices) { Vertices = vertices; }
            public override void Draw(GraphicsDevice graphicsDevice)
            {
                if (Vertices.Length >= 3)
                    graphicsDevice.DrawUserPrimitives(PrimitiveType.TriangleList, Vertices, 0, Vertices.Length / 3);
            }
        }

        internal class Lines : RenderPrimitive
        {
            readonly VertexPositionColor[] Vertices;
            public Lines(VertexPositionColor[] vertices) { Vertices = vertices; }
            public override void Draw(GraphicsDevice graphicsDevice)
            {
                if (Vertices.Length >= 2)
                    graphicsDevice.DrawUserPrimitives(PrimitiveType.LineList, Vertices, 0, Vertices.Length / 2);
            }
        }
    }
}
