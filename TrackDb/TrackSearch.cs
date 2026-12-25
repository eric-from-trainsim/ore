// ORE - Other Route Editor
// File: TrackDb/TrackSearch.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-17 22:28 UTC  Created (P2 object placement). Places on the track and road lines of ORE's own database
//                         copy (TdbModel):
//                           NodePath        a vector node as one line: the place at any distance along it
//                           Nearest         the nearest point of any vector node to a place (stick to track/road,
//                                           align to track, auto-place start)
//                           PlacementPoints points every step metres from a start, along the node (auto-place
//                                           modes 0/1/2). Forward and back runs carry on across junctions (user,
//                                           P2 Q5): facing a switch they take the shape's main route when tsection.dat
//                                           names one, otherwise the straightest branch; trailing they take the
//                                           single way on. They stop at an end of line, at a node met twice, or
//                                           after maxLength.
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;

namespace ORE.TrackDb
{
    /// <summary>A vector node as one line in the direction it runs.</summary>
    public sealed class NodePath
    {
        public readonly TdbNode Node;
        readonly List<(TrackPose Start, SectionGeom Geom, float Cum)> parts = new List<(TrackPose, SectionGeom, float)>();
        public float Length { get; private set; }

        public NodePath(TdbNode node, TsectionCatalog catalog)
        {
            Node = node;
            float cum = 0;
            foreach (var s in node.Sections)
            {
                var geom = catalog.Section(s.SectionIndex);
                parts.Add((s.Start, geom, cum));
                cum += TrackGeometry.Length(geom);
            }
            Length = cum;
        }

        public int PartCount => parts.Count;

        /// <summary>The place at a distance from the node's start, heading in the node's direction.</summary>
        public TrackPose At(float distance)
        {
            if (parts.Count == 0) return default;
            distance = MathHelper.Clamp(distance, 0, Length);
            var i = parts.Count - 1;
            while (i > 0 && parts[i].Cum > distance) i--;
            return TrackGeometry.Advance(parts[i].Start, parts[i].Geom, distance - parts[i].Cum);
        }

        /// <summary>The place at a distance travelled in a direction: forward from the start, or back from the end
        /// (heading turned round).</summary>
        public TrackPose AtTravelled(float travelled, bool forward)
        {
            if (forward) return At(travelled);
            return TrackGeometry.Reverse(At(Length - travelled));
        }

        /// <summary>Nearest point to a place: distance along the node and distance off it (float.MaxValue when far).</summary>
        public void Project(in TrackPose place, float maxDistance, out float along, out float off)
        {
            along = 0;
            off = float.MaxValue;
            foreach (var (start, geom, cum) in parts)
            {
                var length = TrackGeometry.Length(geom);
                // Quick test: the section start is too far for any point of the section to be near.
                if (TrackGeometry.Distance(start, place) > length + maxDistance) continue;
                TrackGeometry.Project(start, geom, place, out var a, out var o);
                if (o < off)
                {
                    off = o;
                    along = cum + a;
                }
            }
        }
    }

    public static class TrackSearch
    {
        public struct Hit
        {
            public TdbModel Model;
            public NodePath Path;
            /// <summary>Distance from the node's start.</summary>
            public float Along;
            /// <summary>Distance from the place to the line.</summary>
            public float Off;
            /// <summary>The point on the line (heading in the node's direction).</summary>
            public TrackPose Pose;
        }

        /// <summary>Nearest point of any vector node of the model within maxDistance of a place, or null.</summary>
        public static Hit? Nearest(TdbModel model, TsectionCatalog catalog, TrackPose place, float maxDistance)
        {
            if (model == null || catalog == null) return null;
            Hit? best = null;
            foreach (var node in model.Nodes)
            {
                if (node == null || node.Kind != TdbNodeKind.Vector || node.Sections.Count == 0) continue;
                // Coarse test on the first section's tile: nodes rarely run longer than a few tiles.
                var first = node.Sections[0].Start;
                if (Math.Abs(first.TileX - place.TileX) > 4 || Math.Abs(first.TileZ - place.TileZ) > 4) continue;
                var path = new NodePath(node, catalog);
                path.Project(place, maxDistance, out var along, out var off);
                if (off <= maxDistance && (best == null || off < best.Value.Off))
                    best = new Hit { Model = model, Path = path, Along = along, Off = off, Pose = path.At(along) };
            }
            return best;
        }

        /// <summary>Nearest of the track and the road database (either may be null).</summary>
        public static Hit? Nearest(TdbModel track, TdbModel road, TsectionCatalog catalog, TrackPose place, float maxDistance)
        {
            var a = Nearest(track, catalog, place, maxDistance);
            var b = Nearest(road, catalog, place, maxDistance);
            if (a == null) return b;
            if (b == null) return a;
            return a.Value.Off <= b.Value.Off ? a : b;
        }

        /// <summary>
        /// Auto-placement points from a hit. mode 0 = the whole node under the hit, 1 = from the hit forward (node
        /// direction), 2 = from the hit back. Modes 1 and 2 continue across junctions until maxLength.
        /// The first point is at the hit (or the node start for mode 0); headings point the way of travel.
        /// </summary>
        public static List<TrackPose> PlacementPoints(TsectionCatalog catalog, Hit hit, int mode, float step, float maxLength)
        {
            var points = new List<TrackPose>();
            if (step < 0.1f) step = 0.1f;
            if (mode == 0)
            {
                for (float d = 0; d <= hit.Path.Length + 0.001f; d += step)
                    points.Add(hit.Path.At(d));
                return points;
            }
            var forward = mode == 1;
            var path = hit.Path;
            var travelled = forward ? hit.Along : path.Length - hit.Along;   // distance from this node's entry end
            var nextAt = 0f;                                                    // total distance of the next point
            var total = 0f;                                                     // total distance at `travelled`
            var visited = new HashSet<int>();
            while (path != null && visited.Add(path.Node.Id))
            {
                var remaining = path.Length - travelled;
                while (nextAt <= total + remaining + 0.001f && nextAt <= maxLength + 0.001f)
                {
                    points.Add(path.AtTravelled(travelled + (nextAt - total), forward));
                    nextAt += step;
                }
                total += remaining;
                if (total >= maxLength) break;
                // On to the next node.
                var exitPin = forward ? 1 : 0;
                if (path.Node.Pins.Count <= exitPin) break;
                var junction = Get(hit.Model, path.Node.Pins[exitPin].Link);
                if (junction == null || junction.Kind != TdbNodeKind.Junction) break;
                var heading = path.AtTravelled(path.Length, forward);
                var next = NextFromJunction(hit.Model, catalog, junction, path.Node.Id, heading);
                if (next == null) break;
                path = new NodePath(next.Value.Node, catalog);
                forward = next.Value.Forward;
                travelled = 0;
            }
            return points;
        }

        static TdbNode Get(TdbModel model, int id) => id > 0 && id < model.Nodes.Count ? model.Nodes[id] : null;

        /// <summary>The vector node to carry on along after arriving at a junction from node `from`.</summary>
        static (TdbNode Node, bool Forward)? NextFromJunction(TdbModel model, TsectionCatalog catalog, TdbNode junction, int from, TrackPose arriving)
        {
            var pins = junction.Pins;
            var inPins = Math.Max(0, Math.Min(junction.InPins, pins.Count));
            var arrivedAt = pins.FindIndex(p => p.Link == from);
            if (arrivedAt < 0) return null;
            List<int> candidates;
            if (arrivedAt < inPins)
            {
                // Facing the switch: choose among the out pins.
                candidates = Enumerable.Range(inPins, pins.Count - inPins).ToList();
                var shape = catalog.Shape(junction.ShapeIndex);
                var main = shape != null ? (int)shape.MainRoute : -1;
                if (candidates.Count > 1 && main >= 0 && main < candidates.Count)
                    candidates = new List<int> { candidates[main] };
            }
            else
                candidates = Enumerable.Range(0, inPins).ToList();

            (TdbNode, bool)? best = null;
            var bestTurn = float.MaxValue;
            foreach (var pinIndex in candidates)
            {
                var node = Get(model, pins[pinIndex].Link);
                if (node == null || node.Kind != TdbNodeKind.Vector || node.Sections.Count == 0 || node.Id == from) continue;
                var forward = node.Pins.Count > 0 && node.Pins[0].Link == junction.Id;
                var path = new NodePath(node, catalog);
                var leaving = path.AtTravelled(Math.Min(5f, path.Length), forward);
                var turn = Math.Abs(TrackGeometry.HeadingDifference(leaving.AY, arriving.AY));
                if (turn < bestTurn)
                {
                    bestTurn = turn;
                    best = (node, forward);
                }
            }
            return best;
        }
    }
}
