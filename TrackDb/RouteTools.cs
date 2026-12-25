// ORE - Other Route Editor
// File: TrackDb/RouteTools.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-22 20:02 UTC  Created (MSTS guide gaps). TrackGraph: way through junctions as a train runs, distance along the
//                         track between two places (G5 measuring), sound region stretches (C1) and platform / siding pairs
//                         (C2). PieceSwap: another shape with the same paths in a piece's place, with its TDB sections (G14).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;

namespace ORE.TrackDb
{
    public static class TrackGraph
    {
        /// <summary>The vector nodes a train can run on to after leaving a node at its end (forward) or start, and the way it runs on them.</summary>
        public static IEnumerable<(TdbNode Node, bool Forward)> Next(TdbModel model, TdbNode node, bool forward)
        {
            var pin = forward ? 1 : 0;
            if (node.Pins.Count <= pin) yield break;
            var junction = model.Node(node.Pins[pin].Link);
            if (junction == null || junction.Kind != TdbNodeKind.Junction) yield break;
            // A node joined to the same junction with both ends (a loop): the pin direction tells which end this is.
            var arrived = junction.Pins.FindIndex(p => p.Link == node.Id);
            if (arrived < 0) yield break;
            var inPins = Math.Max(0, Math.Min(junction.InPins, junction.Pins.Count));
            var from = arrived < inPins ? inPins : 0;
            var to = arrived < inPins ? junction.Pins.Count : inPins;
            for (var i = from; i < to; i++)
            {
                var next = model.Node(junction.Pins[i].Link);
                if (next == null || next.Kind != TdbNodeKind.Vector || next.Sections.Count == 0) continue;
                yield return (next, next.Pins.Count > 0 && next.Pins[0].Link == junction.Id);
            }
        }

        /// <summary>Shortest distance along the track between two places on it, as a train can run, or null when no such way is found within max metres.</summary>
        public static float? AlongDistance(TdbModel model, TsectionCatalog catalog, TrackSearch.Hit a, TrackSearch.Hit b, float max = 200000)
        {
            float? best = a.Path.Node.Id == b.Path.Node.Id ? Math.Abs(a.Along - b.Along) : (float?)null;
            var lengths = new Dictionary<int, float> { [a.Path.Node.Id] = a.Path.Length, [b.Path.Node.Id] = b.Path.Length };
            float LengthOf(TdbNode n)
            {
                if (!lengths.TryGetValue(n.Id, out var l)) lengths[n.Id] = l = new NodePath(n, catalog).Length;
                return l;
            }
            foreach (var forward in new[] { true, false })
            {
                var done = new HashSet<(int, bool)>();
                var queue = new PriorityQueue<(TdbNode Node, bool Forward), float>();   // distance at the node's far end
                queue.Enqueue((a.Path.Node, forward), forward ? a.Path.Length - a.Along : a.Along);
                while (queue.TryDequeue(out var at, out var d))
                {
                    if (d > max || best.HasValue && d >= best) break;
                    foreach (var next in Next(model, at.Node, at.Forward))
                    {
                        if (!done.Add((next.Node.Id, next.Forward))) continue;
                        if (next.Node.Id == b.Path.Node.Id)
                        {
                            var total = d + (next.Forward ? b.Along : b.Path.Length - b.Along);
                            if (total <= max && (!best.HasValue || total < best)) best = total;
                        }
                        queue.Enqueue(next, d + LengthOf(next.Node));
                    }
                }
            }
            return best;
        }

        /// <summary>A sound region for the check: its track type and the track items it has.</summary>
        public sealed class Region
        {
            public string Name;
            public int Type;
            public PieceKey Key;
            public List<int> Items = new List<int>();
        }

        /// <summary>C1: stretches longer than minGap between two neighbouring regions of different types (Open Rails plays a region's
        /// sound only between two regions of the same type), and regions on a switch.</summary>
        public static List<TdbFinding> SoundRegions(TdbModel model, TsectionCatalog catalog, IList<Region> regions, float minGap = 50)
        {
            var list = new List<TdbFinding>();
            TdbFinding Add(string group, string text, TrackPose at)
            {
                var f = new TdbFinding { Database = "TDB", Group = group, Text = text, HasPlace = true, Place = at, Fix = TdbFix.None };
                list.Add(f);
                return f;
            }
            var regionOf = new Dictionary<int, Region>();
            foreach (var r in regions) foreach (var id in r.Items) regionOf[id] = r;
            var paths = new Dictionary<int, NodePath>();
            NodePath PathOf(TdbNode n) { if (!paths.TryGetValue(n.Id, out var p)) paths[n.Id] = p = new NodePath(n, catalog); return p; }
            var marks = new Dictionary<int, List<(float Along, int Id)>>();
            foreach (var node in model.AllNodes.Where(n => n.Kind == TdbNodeKind.Vector && n.Sections.Count > 0))
            {
                var here = node.ItemRefs.Where(i => regionOf.ContainsKey(i) && i >= 0 && i < model.Items.Count && model.Items[i] != null)
                    .Select(i => (TdbModel.ItemDistance(model.Items[i]), i)).OrderBy(m => m.Item1).ToList();
                if (here.Count == 0) continue;
                marks[node.Id] = here;
                foreach (var (along, id) in here)
                {
                    // On a switch: the section under the item belongs to a piece that is a junction.
                    float cum = 0;
                    foreach (var s in node.Sections)
                    {
                        var length = TrackGeometry.Length(catalog.Section(s.SectionIndex));
                        if (along <= cum + length + 0.01f)
                        {
                            if (node.Pins.Any(p => model.Node(p.Link) is TdbNode j && j.Kind == TdbNodeKind.Junction && j.Piece == s.Piece))
                                Add("Sound region on a switch", regionOf[id].Name + " stands on the switch " + s.Piece + ": move it off, or the track sound is confused there", PathOf(node).At(along));
                            break;
                        }
                        cum += length;
                    }
                }
            }
            var seen = new HashSet<(int, int)>();
            void Pair(int a, int b, float distance, TrackPose at)
            {
                var ra = regionOf[a]; var rb = regionOf[b];
                if (ra == rb || ra.Type == rb.Type || distance < minGap || !seen.Add((Math.Min(a, b), Math.Max(a, b)))) return;
                Add("Sound region not closed", string.Format(CultureInfo.InvariantCulture, "{0} (type {1}) and {2} (type {3}) are neighbours with {4:0} m of track between them: no region covers it. Close one with a second region of its type",
                    ra.Name, ra.Type, rb.Name, rb.Type, distance), at);
            }
            foreach (var entry in marks)
            {
                var node = model.Node(entry.Key);
                var path = PathOf(node);
                for (var i = 1; i < entry.Value.Count; i++)
                    Pair(entry.Value[i - 1].Id, entry.Value[i].Id, entry.Value[i].Along - entry.Value[i - 1].Along, path.At(entry.Value[i - 1].Along));
                foreach (var forward in new[] { true, false })
                {
                    var from = forward ? entry.Value[entry.Value.Count - 1] : entry.Value[0];
                    var queue = new Queue<(TdbNode Node, bool Forward, float D)>();
                    var done = new HashSet<(int, bool)>();
                    queue.Enqueue((node, forward, forward ? path.Length - from.Along : from.Along));
                    while (queue.Count > 0)
                    {
                        var at = queue.Dequeue();
                        foreach (var next in Next(model, at.Node, at.Forward))
                        {
                            if (!done.Add((next.Node.Id, next.Forward))) continue;
                            var length = PathOf(next.Node).Length;
                            if (marks.TryGetValue(next.Node.Id, out var there))
                            {
                                var m = next.Forward ? there[0] : there[there.Count - 1];
                                Pair(from.Id, m.Id, at.D + (next.Forward ? m.Along : length - m.Along), path.At(from.Along));
                            }
                            else
                                queue.Enqueue((next.Node, next.Forward, at.D + length));
                        }
                    }
                }
            }
            return list;
        }

        /// <summary>C2: platforms and sidings whose two ends are on different vectors (a switch between them) or more than 2 km apart.</summary>
        public static List<TdbFinding> PlatformsAndSidings(TdbModel model, TsectionCatalog catalog, float longest = 2000)
        {
            var list = new List<TdbFinding>();
            var nodeOf = new Dictionary<int, TdbNode>();
            foreach (var n in model.AllNodes) foreach (var i in n.ItemRefs) nodeOf[i] = n;
            for (var id = 0; id < model.Items.Count; id++)
            {
                var item = model.Items[id];
                var platform = item != null && item.Name.Equals("PlatformItem", StringComparison.OrdinalIgnoreCase);
                if (item == null || !platform && !item.Name.Equals("SidingItem", StringComparison.OrdinalIgnoreCase)) continue;
                var data = item.Block(platform ? "PlatformTrItemData" : "SidingTrItemData")?.Values.Select(v => v.Raw).ToList();
                if (data == null || data.Count < 2 || !int.TryParse(data[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var other) || other <= id || other >= model.Items.Count || model.Items[other] == null) continue;
                if (!nodeOf.TryGetValue(id, out var a) || !nodeOf.TryGetValue(other, out var b)) continue;
                var name = (platform ? "Platform " + TdbItems.Text(item, "Station") + " " + TdbItems.Text(item, "PlatformName") : "Siding " + TdbItems.Text(item, "SidingName")).Trim();
                string text = null;
                var pa = new NodePath(a, catalog).At(TdbModel.ItemDistance(item));
                if (a != b)
                    text = name + ": its two ends are on different track vectors (" + a.Id + " and " + b.Id + "), so a switch lies between them. Move one end";
                else
                {
                    var length = Math.Abs(TdbModel.ItemDistance(item) - TdbModel.ItemDistance(model.Items[other]));
                    if (length > longest) text = string.Format(CultureInfo.InvariantCulture, "{0} is {1:0} m long (MSTS allows up to {2:0} m)", name, length, longest);
                }
                if (text != null) list.Add(new TdbFinding { Database = "TDB", Group = "Platforms and sidings", Text = text, HasPlace = true, Place = pa, Fix = TdbFix.None });
            }
            return list;
        }
    }

    /// <summary>G14: a piece's shape swapped for one with the same paths; the TDB keeps its nodes, pins and items.</summary>
    public static class PieceSwap
    {
        /// <summary>null when shape b has the paths of shape a (same places, sections and order), else why not.</summary>
        public static string Compare(uint a, uint b, bool road, TsectionCatalog catalog)
        {
            PieceLayout Of(uint shape) => TrackPieces.Layout(new TrackPiece { ShapeIndex = shape, IsRoad = road }, catalog);
            var la = Of(a); var lb = Of(b);
            if (la.Problem != null) return la.Problem;
            if (lb.Problem != null) return lb.Problem;
            if (la.Paths.Count != lb.Paths.Count) return "it has " + lb.Paths.Count + " path(s) instead of " + la.Paths.Count;
            for (var p = 0; p < la.Paths.Count; p++)
            {
                var pa = la.Paths[p]; var pb = lb.Paths[p];
                if (pa.Count != pb.Count) return "path " + (p + 1) + " has other sections";
                for (var s = 0; s < pa.Count; s++)
                    if (Math.Abs(pa[s].Length - pb[s].Length) > 0.005f || pa[s].Geom.IsCurve != pb[s].Geom.IsCurve || TrackGeometry.Distance(pa[s].Start, pb[s].Start) > 0.01f
                        || TrackGeometry.Distance(pa[s].End, pb[s].End) > 0.01f || Math.Abs(TrackGeometry.HeadingDifference(pa[s].End.AY, pb[s].End.AY)) > 0.001f)
                        return "path " + (p + 1) + " runs differently";
            }
            return null;
        }

        /// <summary>The piece's sections and junction in the model get the new shape's numbers. Returns how many entries changed.</summary>
        public static int Apply(TdbModel model, PieceKey piece, uint oldShape, uint newShape, bool road, TsectionCatalog catalog)
        {
            var la = TrackPieces.Layout(new TrackPiece { ShapeIndex = oldShape, IsRoad = road }, catalog);
            var lb = TrackPieces.Layout(new TrackPiece { ShapeIndex = newShape, IsRoad = road }, catalog);
            var map = new Dictionary<uint, uint>();
            foreach (var (x, y) in la.Segments.Zip(lb.Segments, (x, y) => (x, y))) map[x.SectionIndex] = y.SectionIndex;
            var n = 0;
            foreach (var node in model.AllNodes)
            {
                var changed = false;
                if (node.Kind == TdbNodeKind.Junction && node.Piece == piece) { node.ShapeIndex = newShape; changed = true; }
                foreach (var s in node.Sections)
                    if (s.Piece == piece)
                    {
                        s.ShapeIndex = newShape;
                        if (map.TryGetValue(s.SectionIndex, out var to)) s.SectionIndex = to;
                        s.Raw = null;
                        changed = true;
                    }
                if (!changed) continue;
                node.MarkChanged();
                n++;
            }
            if (n > 0) model.Dirty = true;
            return n;
        }
    }
}
