// ORE - Other Route Editor
// File: TrackDb/TdbBuilder.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-17 17:41 UTC  Created (P1). The TDB/RDB engine. Takes pieces out of the database and puts pieces in,
//                         then rebuilds the affected nodes: the nodes holding the pieces, the nodes on either side,
//                         and the items on them. Placing, removing and joining track follow the usual rules:
//                         ends closer than the track gap are joined; paths sharing a start make a junction. Done in
//                         one pass: every section in the area becomes a segment, segments are joined end to end,
//                         chains between junctions and open ends become vector nodes. Sections that stay keep their
//                         text, nodes keep their direction where they can, junctions outside the area keep their id.
//                         Items are never deleted: each one is put back on the nearest new track (same id, name and
//                         links) or left unattached and reported. The whole route can be rebuilt the MSTS way (empty
//                         database, every .w piece added, items re-landed, nodes numbered 1, 2, 3...).
//   2026-12-17 21:21 UTC  Approved joins (user: approve a near-miss join in the report, keeping the kink): TdbSettings.ApprovedJoins
//                         keyed by piece + end number on both sides (JoinKey); near-miss rows carry their JoinKey.

//   2026-12-18 14:15 UTC  P3 (user): track crossing other track at the same height (within CrossingHeightTolerance, 0.5 m) gets a
//                         crossover item pair on the two track nodes, as crossover shapes do, for signal protection. Found
//                         for new vector nodes against every vector node of the same database; joins (within 1 m of a node
//                         end) are not crossings. Crossings of track and road are level crossings (P4) and are not made here.
//   2026-12-21 12:48 UTC  User (UB_MidDivision check): no crossover items between two paths of the same piece (a junction's legs
//                         near the frog, a road tee's lanes) or between near-parallel track (under 2 degrees, e.g. a spike
//                         switch overlay lying on its leg). A whole-route rebuild makes crossover items afresh: the old ones
//                         become EmptyItem placeholders (ids kept) and crossover shapes / crossings get new pairs. Road
//                         databases get no crossing items (road over road).
//   2026-12-23 02:03 UTC  User (12-23): crossover items that no longer mark a crossing are taken out by every rebuild (CrossoverCleaner), not only
//                         by a whole-route one. A crossing's item on a node outside the rebuilt area is saved with that node.
//   2026-12-23 04:06 UTC  Report: one row per piece for ends that meet track already joined (was one per end, so one per road lane).
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-26 00:44 UTC  User: roads can be deleted without their RDB lines. RebuildAll keeps the sections of the pieces in keep (no object any more).
//   2026-12-26 02:17 UTC  User: deleting a road takes its lines out, so RebuildAll keeps none any more (keep removed).
//   2026-12-26 14:12 UTC  User: rebuilds broke station platforms. (1) An item goes back by its distance along the node, which Open Rails uses, when its position does not agree (PlaceOf): platforms with two markers 2 m apart shrank to 2 m. (2) Ends joined in the saved database stay joined (SavedJoints); join angle 1 to 5 degrees. (3) Reland looks only at nearby sections.
//   2026-12-26 15:54 UTC  User: small gaps between adjoining track pieces are smoothed in the database (JointSmoother, SmoothJoints, SmoothGap).
//   2026-12-28 17:23 UTC  The rebuild tells its steps (WorkProgress).
//   2026-12-28 17:27 UTC  The search for crossing track, the longest part of a rebuild, looks in 16 m squares (before: 3 x 3 squares of 64 m);
//                         open ends are compared only with the ends beside them.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;

namespace ORE.TrackDb
{
    public sealed class TdbSettings
    {
        /// <summary>Ends closer than this are joined (default 0.19 m, trackGap in TSRE's settings.txt).</summary>
        public float JoinGap = 0.19f;
        /// <summary>Ends must face each other within this angle to be joined, degrees.</summary>
        public float JoinHeadingDegrees = 5f;
        /// <summary>Items are put back on track within this distance, metres.</summary>
        public float RelandDistance = 0.5f;
        /// <summary>Near-miss joins the user approved "as is" (TdbBuilder.JoinKey): these ends are linked even when out of
        /// line or apart by more than the limits (up to 30 degrees, within the join gap), keeping the kink.</summary>
        public HashSet<string> ApprovedJoins = new HashSet<string>();
        /// <summary>Tracks crossing within this height of each other get a crossover item pair (P3), metres.</summary>
        public float CrossingHeightTolerance = 0.5f;
        /// <summary>Track only: at a joint whose pieces do not quite meet, up to SmoothGap apart (metres), the line in the database
        /// passes through the middle and the angle is spread over the pieces on both sides (JointSmoother).</summary>
        public bool SmoothJoints = false;
        public float SmoothGap = 0.15f;
    }

    /// <summary>One line of a rebuild or check report, with the place to go to.</summary>
    public sealed class TdbReportRow
    {
        public string Kind;
        public string Text;
        public bool HasPlace;
        public TrackPose Place;
        public bool IsProblem = true;
        /// <summary>Set on a near-miss join row: the key to approve it as a join (TdbBuilder.JoinKey).</summary>
        public string JoinKey;
        public override string ToString() => Kind + ": " + Text + (HasPlace ? "  at " + Place : "");
    }

    public sealed class TdbRebuildResult
    {
        public readonly List<TdbReportRow> Rows = new List<TdbReportRow>();
        /// <summary>Items whose saved position did not agree with their distance along the node: the distance was kept.</summary>
        public int ItemsByDistance;
        public int NodesRemoved, NodesAdded, ItemsMoved, ItemsUnattached, LinksDropped, CrossoversAdded;
        public bool Changed;

        public void Add(string kind, string text, TrackPose? place = null, bool problem = true)
        {
            Rows.Add(new TdbReportRow { Kind = kind, Text = text, HasPlace = place.HasValue, Place = place ?? default, IsProblem = problem });
        }

        public string Summary(string database) => string.Format(CultureInfo.InvariantCulture,
            "{0}: {1} nodes replaced by {2}, {3} items moved, {4} items left unattached, {5} signal links dropped, {6} problems",
            database, NodesRemoved, NodesAdded, ItemsMoved, ItemsUnattached, LinksDropped, Rows.Count(r => r.IsProblem));
    }

    public static class TdbBuilder
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // ---------------------------------------------------------------- working types

        sealed class Seg
        {
            public PieceKey Piece;
            public uint ShapeIndex;
            /// <summary>Section number for the stored direction.</summary>
            public uint SectionIndex;
            public SectionGeom Geom;
            public int From, To;
            public TrackPose Start, End;
            /// <summary>Text of a kept section (written as it was when the node runs the same way).</summary>
            public TdbSection Kept;
            public Conn StartConn, EndConn;
            public float Length => Geom?.Length ?? 0;
        }

        /// <summary>One end of a segment, or a slot of a junction. Facing = direction into its own track.</summary>
        sealed class Conn
        {
            static int next;
            public readonly int Id = System.Threading.Interlocked.Increment(ref next);
            public Seg Seg;
            public bool AtStart;
            public Hub Hub;
            /// <summary>-1 = trunk, 0.. = branch number (hub connectors only).</summary>
            public int Slot = -1;
            public TrackPose Pos;
            public float Facing;
            public Conn Partner;
        }

        /// <summary>A junction: new (from a piece) or kept (a junction node outside the area).</summary>
        sealed class Hub
        {
            public TdbNode Node;
            public bool IsAnchor;
            public PieceKey Piece;
            public int End;
            public uint ShapeIndex;
            /// <summary>Switch point; AY = direction the branches leave.</summary>
            public TrackPose Pose;
            public Conn Trunk;
            public readonly List<Conn> Branches = new List<Conn>();
            /// <summary>Anchors: pins that stay as they are (index -> pin).</summary>
            public readonly Dictionary<int, TdbPin> FixedPins = new Dictionary<int, TdbPin>();
            /// <summary>Filled when nodes are made: the vector node and direction for each slot (0 = trunk, 1.. = branches).</summary>
            public readonly Dictionary<int, TdbPin> NewPins = new Dictionary<int, TdbPin>();
        }

        sealed class Chain
        {
            public readonly List<(Seg Seg, bool Forward)> Parts = new List<(Seg, bool)>();
            public Conn First, Last;   // outward connectors at each end (their Partner is a hub slot or null)
        }

        sealed class ItemPlace
        {
            public int Id;
            public TrackPose Pos;
            /// <summary>The piece it was on: where track lies on track, the item stays on its own.</summary>
            public PieceKey? Piece;
            public float Heading;
            public bool HasHeading;
        }

        // ---------------------------------------------------------------- public entry points

        /// <summary>Take pieces out and put pieces in, rebuilding only the nodes around them.</summary>
        public static TdbRebuildResult Apply(TdbModel model, TsectionCatalog catalog, ICollection<PieceKey> exclude, IList<PieceLayout> include, TdbSettings settings)
        {
            var result = new TdbRebuildResult();
            exclude = exclude ?? new HashSet<PieceKey>();
            include = include ?? new List<PieceLayout>();
            var excludeSet = new HashSet<PieceKey>(exclude);
            var includeSet = new HashSet<PieceKey>(include.Select(l => l.Piece.Key));
            if (excludeSet.Count == 0 && includeSet.Count == 0) return result;

            // Area: nodes holding the pieces, the nodes on either side, open ends the new pieces touch.
            var region = new HashSet<int>();
            foreach (var piece in excludeSet.Concat(includeSet))
                foreach (var id in model.NodesOfPiece(piece))
                    region.Add(id);
            foreach (var layout in include)
            {
                foreach (var seg in layout.Segments)
                {
                    foreach (var pose in new[] { seg.Start, seg.End })
                    {
                        foreach (var node in model.AllNodes)
                        {
                            if (node.Kind == TdbNodeKind.Vector) continue;
                            if (TrackGeometry.Distance(node.Pose, pose) > settings.JoinGap) continue;
                            if (node.Kind == TdbNodeKind.End) region.Add(node.Id);
                            // junctions with an open trunk become anchors below (they are found through their own scan)
                        }
                    }
                }
            }
            ExpandRegion(model, region);
            var anchors = AnchorJunctions(model, region);
            // Junctions with an open trunk near a new piece's ends may get that trunk filled.
            foreach (var layout in include)
                foreach (var node in model.AllNodes.Where(n => n.Kind == TdbNodeKind.Junction && !region.Contains(n.Id) && !anchors.Contains(n.Id)))
                    if (TrunkOpen(model, node) && layout.Segments.Any(s => TrackGeometry.Distance(node.Pose, s.Start) <= settings.JoinGap || TrackGeometry.Distance(node.Pose, s.End) <= settings.JoinGap))
                        anchors.Add(node.Id);

            Rebuild(model, catalog, region, anchors, excludeSet, include, settings, result, wholeRoute: false);
            return result;
        }

        /// <summary>The MSTS way: empty the database, add every piece, put every item back by its position, and number
        /// the nodes 1, 2, 3... (item ids stay the same).</summary>
        public static TdbRebuildResult RebuildAll(TdbModel model, TsectionCatalog catalog, IList<PieceLayout> layouts, TdbSettings settings)
        {
            var result = new TdbRebuildResult();
            var region = new HashSet<int>(model.AllNodes.Select(n => n.Id));
            Rebuild(model, catalog, region, new HashSet<int>(), new HashSet<PieceKey>(), layouts, settings, result, wholeRoute: true);
            return result;
        }

        // ---------------------------------------------------------------- area

        internal static bool TrunkOpen(TdbModel model, TdbNode junction) =>
            junction.Pins.Count == 0 || model.Node(junction.Pins[0].Link)?.Kind != TdbNodeKind.Vector;

        /// <summary>Add to the area: for vector nodes their end nodes; for junction nodes in the area their vector
        /// nodes (and so on).</summary>
        static void ExpandRegion(TdbModel model, HashSet<int> region)
        {
            var queue = new Queue<int>(region);
            while (queue.Count > 0)
            {
                var node = model.Node(queue.Dequeue());
                if (node == null) continue;
                foreach (var pin in node.Pins)
                {
                    var other = model.Node(pin.Link);
                    if (other == null || region.Contains(other.Id)) continue;
                    var add = node.Kind == TdbNodeKind.Vector ? other.Kind == TdbNodeKind.End : other.Kind == TdbNodeKind.Vector;
                    if (add)
                    {
                        region.Add(other.Id);
                        queue.Enqueue(other.Id);
                    }
                }
            }
        }

        static HashSet<int> AnchorJunctions(TdbModel model, HashSet<int> region)
        {
            var anchors = new HashSet<int>();
            foreach (var id in region)
            {
                var node = model.Node(id);
                if (node?.Kind != TdbNodeKind.Vector) continue;
                foreach (var pin in node.Pins)
                {
                    var other = model.Node(pin.Link);
                    if (other != null && other.Kind == TdbNodeKind.Junction && !region.Contains(other.Id))
                        anchors.Add(other.Id);
                }
            }
            return anchors;
        }

        // ---------------------------------------------------------------- rebuild

        static void Rebuild(TdbModel model, TsectionCatalog catalog, HashSet<int> region, HashSet<int> anchorIds, HashSet<PieceKey> exclude,
            IList<PieceLayout> include, TdbSettings settings, TdbRebuildResult result, bool wholeRoute)
        {
            WorkProgress.Step("reading the saved nodes", 0, 0.04);
            var includeKeys = new HashSet<PieceKey>(include.Select(l => l.Piece.Key));

            // 1. Old orientation of every section (for keeping node directions) and items to put back.
            var oldOrientation = new Dictionary<(PieceKey, int, int), bool>();
            foreach (var node in model.AllNodes.Where(n => n.Kind == TdbNodeKind.Vector))
                foreach (var s in node.Sections)
                    oldOrientation[(s.Piece, Math.Min(s.Flag1, s.Flag2), Math.Max(s.Flag1, s.Flag2))] = s.Flag1 <= s.Flag2;

            if (wholeRoute)
            {
                // Crossover items are made afresh below (crossover shapes and crossings); the old ones keep their id as EmptyItem.
                var emptied = 0;
                for (var i = 0; i < model.Items.Count; i++)
                    if (model.Items[i] != null && model.Items[i].Name.Equals("CrossoverItem", StringComparison.OrdinalIgnoreCase) && model.DeleteItem(i))
                        emptied++;
                if (emptied > 0)
                    result.Add("Crossover", emptied + " old crossover item(s) emptied (ids kept as EmptyItem); crossover items are made afresh for this rebuild", null, false);
            }

            var savedJoints = SavedJoints(model, catalog, region);
            var items = new List<ItemPlace>();
            var itemIdsInRegion = new HashSet<int>();
            foreach (var id in region)
            {
                var node = model.Node(id);
                if (node?.Kind != TdbNodeKind.Vector) continue;
                foreach (var itemId in node.ItemRefs)
                {
                    if (!itemIdsInRegion.Add(itemId)) continue;
                    var item = itemId >= 0 && itemId < model.Items.Count ? model.Items[itemId] : null;
                    if (item == null) continue;
                    var place = new ItemPlace { Id = itemId };
                    var onNode = PlaceOf(node, catalog, item, out var pose, out var byDistance, out var on);
                    if (onNode) place.Piece = on;
                    if (byDistance) { place.Pos = pose; result.ItemsByDistance++; }
                    else if (TdbModel.ItemPosition(item, out var rpos)) place.Pos = rpos;
                    else if (onNode) place.Pos = pose;
                    else { result.Add("Item", "item " + itemId + " has no position and was left unattached"); continue; }
                    if (onNode) { place.Heading = pose.AY; place.HasHeading = true; }
                    items.Add(place);
                }
            }
            var retryOnly = new HashSet<int>();
            if (!wholeRoute && include.Count > 0)
            {
                // Items left unattached earlier get another try on the new track (no report if they stay off).
                var attached = new HashSet<int>(model.AllNodes.SelectMany(n => n.ItemRefs));
                for (var i = 0; i < model.Items.Count; i++)
                {
                    if (attached.Contains(i) || itemIdsInRegion.Contains(i) || model.Items[i] == null) continue;
                    if (TdbModel.ItemPosition(model.Items[i], out var rpos))
                    {
                        items.Add(new ItemPlace { Id = i, Pos = rpos });
                        retryOnly.Add(i);
                    }
                }
            }
            if (wholeRoute)
            {
                // Items on no node at all are tried too.
                for (var i = 0; i < model.Items.Count; i++)
                {
                    if (itemIdsInRegion.Contains(i) || model.Items[i] == null) continue;
                    if (TdbModel.ItemPosition(model.Items[i], out var rpos))
                    {
                        items.Add(new ItemPlace { Id = i, Pos = rpos });
                        itemIdsInRegion.Add(i);
                    }
                }
            }

            // 2. Segments: sections that stay, plus the new pieces.
            var segs = new List<Seg>();
            if (!wholeRoute)
            {
                foreach (var id in region)
                {
                    var node = model.Node(id);
                    if (node?.Kind != TdbNodeKind.Vector) continue;
                    foreach (var s in node.Sections)
                    {
                        if (exclude.Contains(s.Piece) || includeKeys.Contains(s.Piece)) continue;
                        var geom = catalog.Section(s.SectionIndex);
                        if (geom == null)
                        {
                            result.Add("Section", "section " + s.SectionIndex + " of " + s.Piece + " is not in tsection.dat; kept as a 0 m section", s.Start);
                        }
                        segs.Add(new Seg
                        {
                            Piece = s.Piece, ShapeIndex = s.ShapeIndex, SectionIndex = s.SectionIndex, Geom = geom,
                            From = s.Flag1, To = s.Flag2, Start = s.Start, End = geom == null ? s.Start : TrackGeometry.Advance(s.Start, geom), Kept = s,
                        });
                    }
                }
            }
            var hubs = new List<Hub>();
            foreach (var layout in include)
            {
                if (layout.Problem != null)
                {
                    result.Add("Piece", layout.Piece + ": " + layout.Problem + "; not added", Pose(layout.Piece));
                    continue;
                }
                var firstSegs = new Dictionary<int, Seg>();
                foreach (var path in layout.Paths)
                {
                    foreach (var ps in path)
                    {
                        var seg = new Seg
                        {
                            Piece = ps.Piece, ShapeIndex = ps.ShapeIndex, SectionIndex = ps.SectionIndex, Geom = ps.Geom,
                            From = ps.EndFrom, To = ps.EndTo, Start = ps.Start, End = ps.End,
                        };
                        segs.Add(seg);
                        if (ps.PathFirst) firstSegs[ps.Path] = seg;
                    }
                }
                foreach (var j in layout.Junctions)
                {
                    var hub = new Hub { Piece = j.Piece, End = j.End, ShapeIndex = j.ShapeIndex, Pose = j.Pose };
                    foreach (var p in j.Paths)
                    {
                        if (!firstSegs.TryGetValue(p, out var seg)) continue;
                        hub.Branches.Add(new Conn { Hub = hub, Slot = hub.Branches.Count, Pos = j.Pose, Facing = j.Pose.AY + MathHelper.Pi, Seg = seg });
                    }
                    hub.Trunk = new Conn { Hub = hub, Slot = -1, Pos = j.Pose, Facing = j.Pose.AY };
                    hubs.Add(hub);
                }
            }

            // Connectors of every segment.
            foreach (var seg in segs)
            {
                seg.StartConn = new Conn { Seg = seg, AtStart = true, Pos = seg.Start, Facing = seg.Start.AY };
                seg.EndConn = new Conn { Seg = seg, AtStart = false, Pos = seg.End, Facing = seg.End.AY + MathHelper.Pi };
            }
            // New junctions: branch slots take their paths' first segments.
            foreach (var hub in hubs)
                foreach (var b in hub.Branches)
                {
                    var seg = b.Seg;
                    b.Seg = null;
                    Link(b, seg.StartConn);
                }

            // Anchors: junction nodes outside the area that link into it.
            var segsOf = segs.ToLookup(s => s.Piece);
            foreach (var id in anchorIds)
            {
                var node = model.Node(id);
                if (node == null) continue;
                var hub = new Hub { Node = node, IsAnchor = true, Piece = node.Piece, End = node.PieceEnd, ShapeIndex = node.ShapeIndex, Pose = TrackGeometry.Reverse(node.Pose) };
                hub.Trunk = new Conn { Hub = hub, Slot = -1, Pos = hub.Pose, Facing = hub.Pose.AY };
                for (var i = 0; i < node.Pins.Count; i++)
                {
                    var pin = node.Pins[i];
                    var linked = model.Node(pin.Link);
                    var inside = linked != null && region.Contains(linked.Id);
                    var valid = linked != null && linked.Kind == TdbNodeKind.Vector;
                    if (i > 0)
                        hub.Branches.Add(new Conn { Hub = hub, Slot = i - 1, Pos = hub.Pose, Facing = hub.Pose.AY + MathHelper.Pi });
                    if (valid && !inside)
                        hub.FixedPins[i] = pin;
                    else if (inside && i > 0)
                    {
                        // Branch: find the segment by identity (same piece, path end at the junction).
                        var conn = hub.Branches[i - 1];
                        var old = linked.Sections.Count == 0 ? null : (pin.Direction > 0 ? linked.Sections[0] : linked.Sections[linked.Sections.Count - 1]);
                        var match = FindBranchSegment(segsOf, hub, old, settings);
                        if (match != null) Link(conn, match);
                        else result.Add("Junction", "junction node " + id + " branch " + i + " lost its track", hub.Pose);
                    }
                }
                hubs.Add(hub);
            }

            // 3. Join the remaining ends by place and direction.
            JoinEnds(segs, hubs, settings, savedJoints, result);

            WorkProgress.Step("making the nodes", 0.09, 0.22);
            // 4. Chains of segments between junctions and open ends.
            var chains = MakeChains(segs, result);

            // 5. Keep each chain running the way the old node ran.
            foreach (var chain in chains)
            {
                var vote = 0f;
                var anyOld = false;
                foreach (var (seg, forward) in chain.Parts)
                {
                    var key = (seg.Piece, Math.Min(seg.From, seg.To), Math.Max(seg.From, seg.To));
                    if (!oldOrientation.TryGetValue(key, out var oldAscending)) continue;
                    anyOld = true;
                    var nowFrom = forward ? seg.From : seg.To;
                    var nowTo = forward ? seg.To : seg.From;
                    var nowAscending = nowFrom <= nowTo;
                    vote += (nowAscending == oldAscending ? 1 : -1) * Math.Max(seg.Length, 0.01f);
                }
                if (anyOld ? vote < 0 : StartsBetterReversed(chain))
                    ReverseChain(chain);
            }

            // 6. Remove the old nodes and make the new ones.
            var oldJunctions = new Dictionary<int, (PieceKey, int)>();
            foreach (var id in region)
            {
                var node = model.Node(id);
                if (node?.Kind == TdbNodeKind.Junction) oldJunctions[id] = (node.Piece, node.PieceEnd);
            }
            var oldEnds = region.Select(id => model.Node(id)).Where(n => n?.Kind == TdbNodeKind.End).Select(n => n.Pose).ToList();
            var freeIds = region.Where(id => model.Node(id) != null).OrderBy(id => id).ToList();
            foreach (var id in freeIds) model.Nodes[id] = null;
            result.NodesRemoved = freeIds.Count;
            var nextFree = 0;
            int NewId()
            {
                if (nextFree < freeIds.Count) return freeIds[nextFree++];
                model.Nodes.Add(null);
                return model.Nodes.Count - 1;
            }

            var newVectorNodes = new List<TdbNode>();
            var fresh = new HashSet<TdbSection>();
            var newJunctionIds = new Dictionary<(PieceKey, int), int>();
            // Junction nodes first so vector pins can point at them.
            foreach (var hub in hubs.Where(h => !h.IsAnchor))
            {
                var node = new TdbNode
                {
                    Id = NewId(), Kind = TdbNodeKind.Junction, Piece = hub.Piece, PieceEnd = hub.End, ShapeIndex = hub.ShapeIndex,
                    Pose = TrackGeometry.Reverse(hub.Pose), InPins = 1, OutPins = hub.Branches.Count,
                };
                model.Nodes[node.Id] = node;
                hub.Node = node;
                newJunctionIds[(hub.Piece, hub.End)] = node.Id;
                result.NodesAdded++;
            }
            foreach (var chain in chains)
            {
                var node = new TdbNode { Id = NewId(), Kind = TdbNodeKind.Vector, InPins = 1, OutPins = 1 };
                model.Nodes[node.Id] = node;
                result.NodesAdded++;
                foreach (var (seg, forward) in chain.Parts)
                {
                    var section = SectionFor(seg, forward, catalog, result);
                    node.Sections.Add(section);
                    if (seg.Kept == null) fresh.Add(section);
                }
                newVectorNodes.Add(node);
                node.Pins.Add(new TdbPin(0, 0));
                node.Pins.Add(new TdbPin(0, 0));
                for (var side = 0; side < 2; side++)
                {
                    var outward = side == 0 ? chain.First : chain.Last;
                    var partner = outward.Partner;
                    if (partner?.Hub != null)
                    {
                        var hub = partner.Hub;
                        var trunk = partner.Slot < 0;
                        node.Pins[side] = new TdbPin(hub.Node.Id, trunk ? 1 : 0);
                        hub.NewPins[trunk ? 0 : partner.Slot + 1] = new TdbPin(node.Id, side == 0 ? 1 : 0);
                    }
                    else
                    {
                        // Open end: an end node, facing away from the track.
                        var seg = outward.Seg;
                        var end = new TdbNode
                        {
                            Id = NewId(), Kind = TdbNodeKind.End, Piece = seg.Piece, PieceEnd = outward.AtStart ? seg.From : seg.To,
                            Pose = TrackGeometry.Reverse(new TrackPose(outward.Pos.TileX, outward.Pos.TileZ, outward.Pos.P, OutwardPitch(outward), outward.Facing, 0)),
                            InPins = 1, OutPins = 0,
                        };
                        end.Pins.Add(new TdbPin(node.Id, side == 0 ? 1 : 0));
                        model.Nodes[end.Id] = end;
                        result.NodesAdded++;
                        node.Pins[side] = new TdbPin(end.Id, 1);
                        if (!wholeRoute && !oldEnds.Any(p => TrackGeometry.Distance(p, end.Pose) <= settings.JoinGap))
                            result.Add("Open end", "track end at " + seg.Piece + " (not joined to other track)", end.Pose, problem: false);
                    }
                }
            }
            // Junction pins.
            foreach (var hub in hubs)
            {
                var node = hub.Node;
                if (node == null) continue;
                var count = 1 + hub.Branches.Count;
                var pins = new List<TdbPin>();
                for (var i = 0; i < count; i++)
                {
                    if (hub.NewPins.TryGetValue(i, out var p)) pins.Add(p);
                    else if (hub.FixedPins.TryGetValue(i, out p)) pins.Add(p);
                    else
                    {
                        pins.Add(new TdbPin(0, 0));
                        result.Add("Junction", (i == 0 ? "switch trunk" : "switch branch " + i) + " of " + hub.Piece + " is not connected to any track", TrackGeometry.Reverse(hub.Pose));
                    }
                }
                node.Pins.Clear();
                node.Pins.AddRange(pins);
                node.InPins = 1;
                node.OutPins = hub.Branches.Count;
                node.MarkChanged();
            }
            // Unused ids left by the area are filled when numbering below.

            // Small gaps: before the items go back, so they land on the smoothed line.
            if (settings.SmoothJoints && !model.IsRoad)
            {
                var newHubs = new HashSet<TdbNode>(hubs.Where(h => !h.IsAnchor).Select(h => h.Node));
                var smoothed = 0;
                foreach (var node in newVectorNodes)
                    smoothed += JointSmoother.Smooth(model, node, catalog, settings.SmoothGap, fresh.Contains, newHubs.Contains);
                if (smoothed > 0)
                    result.Add("Smoothed joint", string.Format(Inv, "{0} joint(s) where track pieces lie up to {1:0.##} cm apart: line and angle averaged in the database, the pieces stay where they are", smoothed, settings.SmoothGap * 100), null, false);
            }

            // 7. Signal links to junctions that were rebuilt.
            var junctionMap = new Dictionary<int, int>();
            var lostJunctions = new HashSet<int>();
            foreach (var pair in oldJunctions)
            {
                if (newJunctionIds.TryGetValue(pair.Value, out var newId)) { if (newId != pair.Key) junctionMap[pair.Key] = newId; }
                else lostJunctions.Add(pair.Key);
            }
            // Ids are reused, so remap in two steps through negative numbers.
            for (var i = 0; i < model.Items.Count; i++)
            {
                var item = model.Items[i];
                if (item == null) continue;
                var links = TdbModel.SignalJunctions(item);
                if (links.Count == 0) continue;
                var dropped = TdbModel.DropSignalJunctions(item, lostJunctions);
                if (dropped > 0)
                {
                    result.LinksDropped += dropped;
                    TdbModel.ItemPosition(item, out var at);
                    result.Add("Signal link", "signal item " + i + ": link to a removed junction dropped", at);
                }
                if (junctionMap.Count > 0)
                {
                    TdbModel.RemapSignalJunctions(item, junctionMap.ToDictionary(p => p.Key, p => -p.Value));
                    TdbModel.RemapSignalJunctions(item, junctionMap.ToDictionary(p => -p.Value, p => p.Value));
                }
            }

            // 8. Put the items back.
            var index = new SectionIndex(newVectorNodes, catalog, settings.RelandDistance + 1);
            WorkProgress.Step("putting the track items back", 0.22, 0.39, items.Count);
            foreach (var place in items)
            {
                WorkProgress.Next();
                var item = model.Items[place.Id];
                if (!Reland(index, place, settings, out var node, out var along, out var onTrack, out var heading))
                {
                    if (retryOnly.Contains(place.Id)) continue;
                    if (ItemFlags.IsCrossover(item)) continue; // taken out below
                    result.ItemsUnattached++;
                    result.Add("Item", ItemName(item, place.Id) + " could not be put back on track; left unattached for a manual fix", place.Pos);
                    continue;
                }
                node.ItemRefs.Add(place.Id);
                TdbModel.SetItemDistance(item, along);
                TdbModel.SetItemPosition(item, onTrack);
                if (place.HasHeading && Math.Abs(TrackGeometry.HeadingDifference(heading, place.Heading)) > MathHelper.PiOver2)
                {
                    if (TdbModel.SignalDirection(item) >= 0)
                        TdbModel.FlipSignalDirection(item);
                    else if (!item.Name.Equals("CrossoverItem", StringComparison.OrdinalIgnoreCase) && !item.Name.Equals("LevelCrItem", StringComparison.OrdinalIgnoreCase))
                        result.Add("Item", ItemName(item, place.Id) + " is now on track running the other way; check its direction", onTrack);
                }
                result.ItemsMoved++;
            }
            foreach (var node in newVectorNodes)
            {
                if (node.ItemRefs.Count > 1)
                {
                    var sorted = node.ItemRefs.OrderBy(r => TdbModel.ItemDistance(model.Items[r])).ToList();
                    node.ItemRefs.Clear();
                    node.ItemRefs.AddRange(sorted);
                }
            }
            if (!wholeRoute)
            {
                var stale = CrossoverCleaner.Clean(model, catalog, new HashSet<int>(items.Select(i => i.Id)));
                if (stale > 0)
                    result.Add("Crossover", stale + " crossover item(s) that marked no crossing any more taken out (ids kept as EmptyItem)", null, false);
            }
            if (result.ItemsByDistance > 0)
                result.Add("Item", result.ItemsByDistance + " item(s) had an old position that did not agree with their distance along the track; the distance (what Open Rails uses) was kept and the position corrected", null, false);
            CheckPairs(model, newVectorNodes, result);

            // 9. Crossover items for new crossing pieces.
            WorkProgress.Step("making the crossover items", 0.39, 0.65, include.Count);
            foreach (var layout in include)
            {
                WorkProgress.Next();
                AddCrossovers(model, catalog, layout, newVectorNodes, result);
            }
            AddCrossings(model, catalog, newVectorNodes, settings.CrossingHeightTolerance, result);

            // 10. Numbering.
            WorkProgress.Step("numbering the nodes", 0.99, 1);
            if (wholeRoute)
            {
                var order = model.AllNodes.OrderBy(n => n.Id).ToList();
                model.RenumberInOrder(order);
            }
            else
                model.Compact();
            model.Dirty = true;
            result.Changed = true;
        }

        static TrackPose? Pose(TrackPiece piece) =>
            new TrackPose(piece.Key.TileX, piece.Key.TileZ, piece.Position, 0, 0, 0);

        static float OutwardPitch(Conn c) => c.AtStart ? c.Seg.Start.AX : -c.Seg.End.AX;

        static void Link(Conn a, Conn b)
        {
            a.Partner = b;
            b.Partner = a;
        }

        static Conn FindBranchSegment(ILookup<PieceKey, Seg> segs, Hub hub, TdbSection old, TdbSettings settings)
        {
            Conn best = null;
            var bestScore = float.MaxValue;
            foreach (var seg in segs[hub.Piece])
            {
                foreach (var c in new[] { seg.StartConn, seg.EndConn })
                {
                    if (c.Partner != null) continue;
                    var endNumber = c.AtStart ? seg.From : seg.To;
                    if (endNumber != hub.End) continue;
                    var d = TrackGeometry.Distance(c.Pos, hub.Pose);
                    if (d > settings.JoinGap) continue;
                    var score = d;
                    if (old != null && !(Math.Min(old.Flag1, old.Flag2) == Math.Min(seg.From, seg.To) && Math.Max(old.Flag1, old.Flag2) == Math.Max(seg.From, seg.To) && old.Piece == seg.Piece))
                        score += 10;
                    if (score < bestScore) { bestScore = score; best = c; }
                }
            }
            return best;
        }

        // ---------------------------------------------------------------- joining

        static void JoinEnds(List<Seg> segs, List<Hub> hubs, TdbSettings settings, HashSet<string> savedJoints, TdbRebuildResult result)
        {
            WorkProgress.Step("joining the ends", 0.04, 0.085);
            var free = new List<Conn>();
            foreach (var seg in segs)
            {
                if (seg.StartConn.Partner == null) free.Add(seg.StartConn);
                if (seg.EndConn.Partner == null) free.Add(seg.EndConn);
            }
            foreach (var hub in hubs)
            {
                if (hub.IsAnchor && hub.FixedPins.ContainsKey(0)) continue;
                if (hub.Trunk.Partner == null) free.Add(hub.Trunk);
            }
            // Grid of free ends.
            var cell = Math.Max(settings.JoinGap * 2, 0.5f);
            var grid = new Dictionary<(long, long), List<Conn>>();
            (long, long) Key(TrackPose p) => ((long)Math.Floor((p.TileX * 2048.0 + p.P.X) / cell), (long)Math.Floor((p.TileZ * 2048.0 + p.P.Z) / cell));
            foreach (var c in free)
            {
                var k = Key(c.Pos);
                if (!grid.TryGetValue(k, out var list)) grid.Add(k, list = new List<Conn>());
                list.Add(c);
            }
            var maxTurn = MathHelper.ToRadians(settings.JoinHeadingDegrees);
            var pairs = new List<(float Score, Conn A, Conn B)>();
            var nearMisses = new List<(Conn A, Conn B, float D, float Turn)>();
            foreach (var a in free)
            {
                var (kx, kz) = Key(a.Pos);
                for (var dx = -1; dx <= 1; dx++)
                    for (var dz = -1; dz <= 1; dz++)
                    {
                        if (!grid.TryGetValue((kx + dx, kz + dz), out var list)) continue;
                        foreach (var b in list)
                        {
                            if (a.Id >= b.Id || (a.Seg != null && ReferenceEquals(a.Seg, b.Seg))) continue;
                            if (a.Hub != null && b.Hub != null) continue;
                            var d = TrackGeometry.Distance(a.Pos, b.Pos);
                            if (d > settings.JoinGap) continue;
                            var turn = Math.Abs(TrackGeometry.HeadingDifference(a.Facing, b.Facing + MathHelper.Pi));
                            // Joined in the database before this rebuild: these two first, so track lying on top can't take the end.
                            if (turn < MathHelper.ToRadians(30) && savedJoints.Count > 0 && savedJoints.Contains(JoinKey(a, b)))
                            {
                                pairs.Add((d + turn - 1000, a, b));
                                continue;
                            }
                            if (turn > maxTurn)
                            {
                                if (turn < MathHelper.ToRadians(30))
                                {
                                    if (settings.ApprovedJoins != null && settings.ApprovedJoins.Contains(JoinKey(a, b)))
                                        pairs.Add((d + turn + 1000, a, b));   // approved "as is": joined after the clean pairs
                                    else
                                        nearMisses.Add((a, b, d, turn));
                                }
                                continue;
                            }
                            pairs.Add((d + turn, a, b));
                        }
                    }
            }
            foreach (var (score, a, b) in pairs.OrderBy(p => p.Score))
            {
                if (a.Partner != null || b.Partner != null) continue;
                Link(a, b);
            }
            foreach (var (a, b, d, turn) in nearMisses)
            {
                if (a.Partner != null && b.Partner != null) continue;
                result.Add("Join", string.Format(Inv, "ends {0:F2} m apart but {1:F1} degrees out of line were not joined ({2} / {3}); tick to approve the join as is", d,
                    MathHelper.ToDegrees(turn), Describe(a), Describe(b)), a.Pos);
                result.Rows[result.Rows.Count - 1].JoinKey = JoinKey(a, b);
            }
            // Ends that met more than one other end.
            var overlapping = new List<Conn>();
            var open = free.Where(c => c.Partner == null).ToList();
            WorkProgress.Step("looking at the open ends", 0.085, 0.09, open.Count);
            foreach (var a in open)
            {
                WorkProgress.Next();
                var (kx, kz) = Key(a.Pos);
                var near = false;
                for (var dx = -1; dx <= 1 && !near; dx++)
                    for (var dz = -1; dz <= 1 && !near; dz++)
                        near = grid.TryGetValue((kx + dx, kz + dz), out var list) && list.Any(b => !ReferenceEquals(a, b) && b.Partner != null
                            && TrackGeometry.Distance(a.Pos, b.Pos) <= settings.JoinGap
                            && Math.Abs(TrackGeometry.HeadingDifference(a.Facing, b.Facing + MathHelper.Pi)) <= maxTurn);
                if (near) overlapping.Add(a);
            }
            // One row per piece: a road piece has one end per lane.
            foreach (var g in overlapping.GroupBy(Describe))
                result.Add("Join", (g.Count() == 1 ? "end of " : g.Count() + " ends of ") + g.Key + (g.Count() == 1 ? " meets" : " meet") + " track that is already joined to something else (overlapping track?)", g.First().Pos);
        }

        /// <summary>The joints of the saved nodes (JoinKey): section to section, and end of a node to the switch point it runs to.</summary>
        static HashSet<string> SavedJoints(TdbModel model, TsectionCatalog catalog, HashSet<int> region)
        {
            var keys = new HashSet<string>();
            string Key(PieceKey a, int endA, PieceKey b, int endB)
            {
                var x = string.Format(Inv, "{0} {1} {2} {3}", a.TileX, a.TileZ, a.UiD, endA);
                var y = string.Format(Inv, "{0} {1} {2} {3}", b.TileX, b.TileZ, b.UiD, endB);
                return string.CompareOrdinal(x, y) <= 0 ? x + "|" + y : y + "|" + x;
            }
            foreach (var id in region)
            {
                var node = model.Node(id);
                if (node?.Kind != TdbNodeKind.Vector || node.Sections.Count == 0) continue;
                for (var i = 0; i + 1 < node.Sections.Count; i++)
                    keys.Add(Key(node.Sections[i].Piece, node.Sections[i].Flag2, node.Sections[i + 1].Piece, node.Sections[i + 1].Flag1));
                for (var side = 0; side < Math.Min(2, node.Pins.Count); side++)
                {
                    var j = model.Node(node.Pins[side].Link);
                    if (j == null || j.Kind != TdbNodeKind.Junction || j.Pins.Count == 0 || j.Pins[0].Link != id) continue;
                    var s = side == 0 ? node.Sections[0] : node.Sections[node.Sections.Count - 1];
                    keys.Add(Key(s.Piece, side == 0 ? s.Flag1 : s.Flag2, j.Piece, j.PieceEnd));
                }
            }
            return keys;
        }

        static string Describe(Conn c) => c.Hub != null ? "switch " + c.Hub.Piece : c.Seg.Piece.ToString();

        /// <summary>A track end that stays the same across rebuilds: piece and the piece's end number.</summary>
        static string EndId(Conn c)
        {
            var piece = c.Hub != null ? c.Hub.Piece : c.Seg.Piece;
            var end = c.Hub != null ? c.Hub.End : (c.AtStart ? c.Seg.From : c.Seg.To);
            return string.Format(Inv, "{0} {1} {2} {3}", piece.TileX, piece.TileZ, piece.UiD, end);
        }

        /// <summary>Key of a join between two ends (order free): "tx tz uid end|tx tz uid end".</summary>
        static string JoinKey(Conn a, Conn b)
        {
            var x = EndId(a);
            var y = EndId(b);
            return string.CompareOrdinal(x, y) <= 0 ? x + "|" + y : y + "|" + x;
        }

        /// <summary>The two pieces named in a join key.</summary>
        public static List<PieceKey> JoinPieces(string joinKey)
        {
            var list = new List<PieceKey>();
            foreach (var end in (joinKey ?? "").Split('|'))
            {
                var t = end.Split(' ');
                if (t.Length >= 3 && int.TryParse(t[0], NumberStyles.Integer, Inv, out var tx) && int.TryParse(t[1], NumberStyles.Integer, Inv, out var tz)
                    && int.TryParse(t[2], NumberStyles.Integer, Inv, out var uid))
                    list.Add(new PieceKey(tx, tz, uid));
            }
            return list;
        }

        static List<Chain> MakeChains(List<Seg> segs, TdbRebuildResult result)
        {
            var chains = new List<Chain>();
            var used = new HashSet<Seg>();
            // Start from every end whose partner is not another segment.
            foreach (var seg in segs)
            {
                foreach (var start in new[] { seg.StartConn, seg.EndConn })
                {
                    if (used.Contains(seg)) break;
                    if (start.Partner != null && start.Partner.Seg != null) continue;
                    chains.Add(Walk(start, used));
                }
            }
            // Closed loops with no junction or end.
            foreach (var seg in segs)
            {
                if (used.Contains(seg)) continue;
                var partner = seg.StartConn.Partner;
                if (partner != null)
                {
                    partner.Partner = null;
                    seg.StartConn.Partner = null;
                }
                result.Add("Loop", "closed loop of track with no switch or end; it was opened at " + seg.Piece, seg.Start);
                chains.Add(Walk(seg.StartConn, used));
            }
            return chains;
        }

        static Chain Walk(Conn start, HashSet<Seg> used)
        {
            var chain = new Chain { First = start };
            var c = start;
            while (true)
            {
                var seg = c.Seg;
                used.Add(seg);
                var forward = c.AtStart;
                chain.Parts.Add((seg, forward));
                var exit = forward ? seg.EndConn : seg.StartConn;
                var next = exit.Partner;
                if (next == null || next.Seg == null || used.Contains(next.Seg))
                {
                    chain.Last = exit;
                    return chain;
                }
                c = next;
            }
        }

        static void ReverseChain(Chain chain)
        {
            chain.Parts.Reverse();
            for (var i = 0; i < chain.Parts.Count; i++)
                chain.Parts[i] = (chain.Parts[i].Seg, !chain.Parts[i].Forward);
            var t = chain.First;
            chain.First = chain.Last;
            chain.Last = t;
        }

        /// <summary>New track only: run away from a switch, else keep the walk direction.</summary>
        static bool StartsBetterReversed(Chain chain)
        {
            var firstHub = chain.First.Partner?.Hub != null;
            var lastHub = chain.Last.Partner?.Hub != null;
            return !firstHub && lastHub;
        }

        static TdbSection SectionFor(Seg seg, bool forward, TsectionCatalog catalog, TdbRebuildResult result)
        {
            if (forward)
            {
                if (seg.Kept != null) return seg.Kept;
                return new TdbSection
                {
                    SectionIndex = seg.SectionIndex, ShapeIndex = seg.ShapeIndex, Piece = seg.Piece,
                    Flag1 = seg.From, Flag2 = seg.To, Start = seg.Start,
                };
            }
            var index = catalog.Reversed(seg.SectionIndex);
            var geom = catalog.Section(seg.SectionIndex);
            if (geom != null && geom.IsCurve && index == seg.SectionIndex)
                result.Add("Section", "curved section " + seg.SectionIndex + " of " + seg.Piece + " runs backwards but tsection.dat has no mirror section for it", seg.End);
            return new TdbSection
            {
                SectionIndex = index, ShapeIndex = seg.ShapeIndex, Piece = seg.Piece,
                Flag1 = seg.To, Flag2 = seg.From, Start = TrackGeometry.Reverse(seg.End),
            };
        }

        // ---------------------------------------------------------------- items

        /// <summary>Place and direction a distance along a vector node.</summary>
        public static bool PoseOnNode(TdbNode node, TsectionCatalog catalog, float distance, out TrackPose pose)
        {
            pose = default;
            if (node?.Sections == null || node.Sections.Count == 0) return false;
            var left = distance;
            for (var i = 0; i < node.Sections.Count; i++)
            {
                var s = node.Sections[i];
                var geom = catalog.Section(s.SectionIndex);
                var length = geom?.Length ?? 0;
                if (left <= length || i == node.Sections.Count - 1)
                {
                    pose = geom == null ? s.Start : TrackGeometry.Advance(s.Start, geom, Math.Max(0, Math.Min(left, length)));
                    return true;
                }
                left -= length;
            }
            return false;
        }

        /// <summary>Where an item of a node lies. Open Rails and MSTS go by the distance along the node; the position in the item
        /// is only a note, and in many routes a platform's second half still has the one it was placed with, 2 m from the first.
        /// byDistance = the two do not agree and the distance is to be used. Not when the distance is off the node, and a
        /// section missing from tsection.dat gives the comparison some room.</summary>
        public static bool PlaceOf(TdbNode node, TsectionCatalog catalog, StfBlock item, out TrackPose pose, out bool byDistance, out PieceKey piece)
        {
            piece = default;
            byDistance = false;
            pose = default;
            if (node?.Sections == null || node.Sections.Count == 0) return false;
            var distance = TdbModel.ItemDistance(item);
            var left = distance;
            var room = 1f;
            var known = false;
            for (var i = 0; i < node.Sections.Count; i++)
            {
                var s = node.Sections[i];
                var geom = catalog.Section(s.SectionIndex);
                var last = i == node.Sections.Count - 1;
                var length = geom?.Length ?? (last ? 0 : TrackGeometry.Distance(s.Start, node.Sections[i + 1].Start));
                if (geom == null) room += length * 0.05f;
                if (left > length && !last) { left -= length; continue; }
                piece = s.Piece;
                var start = s.Start;
                if (geom != null && !last)
                {
                    // Some saved sections name the wrong way round: then the line runs away from the next section.
                    var next = node.Sections[i + 1].Start;
                    var turned = start;
                    turned.AY = TrackGeometry.WrapPositive(next.AY - TrackGeometry.Turn(geom));
                    if (TrackGeometry.Distance(TrackGeometry.Advance(start, geom), next) > 1
                        && TrackGeometry.Distance(TrackGeometry.Advance(turned, geom), next) < 1) start = turned;
                }
                pose = geom == null ? start : TrackGeometry.Advance(start, geom, Math.Max(0, Math.Min(left, length)));
                known = geom != null && distance >= -0.01f && left <= length + 0.01f;
                break;
            }
            if (known && TdbModel.ItemPosition(item, out var at)) byDistance = TrackGeometry.Distance(pose, at) > room;
            return true;
        }

        public static float NodeLength(TdbNode node, TsectionCatalog catalog) =>
            node?.Sections.Sum(s => catalog.Section(s.SectionIndex)?.Length ?? 0) ?? 0;

        /// <summary>The sections of nodes by the 256 m squares they reach, in node order.</summary>
        sealed class SectionIndex
        {
            const double Cell = 256;
            readonly Dictionary<(long, long), List<(TdbNode, TdbSection, SectionGeom, float)>> grid = new Dictionary<(long, long), List<(TdbNode, TdbSection, SectionGeom, float)>>();
            static readonly List<(TdbNode, TdbSection, SectionGeom, float)> None = new List<(TdbNode, TdbSection, SectionGeom, float)>();

            public SectionIndex(IEnumerable<TdbNode> nodes, TsectionCatalog catalog, float margin)
            {
                foreach (var node in nodes)
                {
                    var offset = 0f;
                    foreach (var s in node.Sections)
                    {
                        var geom = catalog.Section(s.SectionIndex);
                        if (geom == null) continue;
                        var reach = geom.Length + margin;
                        double x = s.Start.TileX * (double)TrackGeometry.TileSize + s.Start.P.X, z = s.Start.TileZ * (double)TrackGeometry.TileSize + s.Start.P.Z;
                        for (var cx = At(x - reach); cx <= At(x + reach); cx++)
                            for (var cz = At(z - reach); cz <= At(z + reach); cz++)
                            {
                                if (!grid.TryGetValue((cx, cz), out var list)) grid.Add((cx, cz), list = new List<(TdbNode, TdbSection, SectionGeom, float)>());
                                list.Add((node, s, geom, offset));
                            }
                        offset += geom.Length;
                    }
                }
            }

            static long At(double v) => (long)Math.Floor(v / Cell);

            public List<(TdbNode Node, TdbSection Section, SectionGeom Geom, float Offset)> Near(in TrackPose p) =>
                grid.TryGetValue((At(p.TileX * (double)TrackGeometry.TileSize + p.P.X), At(p.TileZ * (double)TrackGeometry.TileSize + p.P.Z)), out var list) ? list : None;
        }

        /// <summary>Nearest place on any of the nodes, preferring track running the same line as before.</summary>
        static bool Reland(SectionIndex index, ItemPlace place, TdbSettings settings,
            out TdbNode best, out float bestAlong, out TrackPose bestPose, out float bestHeading)
        {
            best = null; bestAlong = 0; bestPose = default; bestHeading = 0;
            var bestScore = float.MaxValue;
            {
                foreach (var (node, s, geom, offset) in index.Near(place.Pos))
                {
                    // Quick reject: the place must be within length + margin of the section start.
                    if (TrackGeometry.Distance(s.Start, place.Pos) <= geom.Length + settings.RelandDistance + 1)
                    {
                        TrackGeometry.Project(s.Start, geom, place.Pos, out var along, out var off);
                        if (off <= settings.RelandDistance)
                        {
                            var pose = TrackGeometry.Advance(s.Start, geom, along);
                            var score = off;
                            if (place.HasHeading)
                            {
                                var turn = Math.Abs(TrackGeometry.HeadingDifference(pose.AY, place.Heading));
                                turn = Math.Min(turn, MathHelper.Pi - turn);
                                score += turn * 2;   // crossing tracks: keep the item on the line it was on
                            }
                            if (place.Piece != null && s.Piece != place.Piece.Value) score += 0.1f;
                            if (score < bestScore)
                            {
                                bestScore = score; best = node; bestAlong = offset + along; bestPose = pose; bestHeading = pose.AY;
                            }
                        }
                    }
                }
            }
            if (best != null) bestPose.AX = bestPose.AY = bestPose.AZ = 0;
            return best != null;
        }

        /// <summary>Check TDB fix: put items back on the nearest track (any node), keeping id, name and links.</summary>
        public static TdbRebuildResult RelandItems(TdbModel model, TsectionCatalog catalog, IEnumerable<int> itemIds, TdbSettings settings)
        {
            var result = new TdbRebuildResult();
            var vectors = model.AllNodes.Where(n => n.Kind == TdbNodeKind.Vector).ToList();
            var index = new SectionIndex(vectors, catalog, settings.RelandDistance + 1);
            var itemNodes = model.ItemNodes();
            foreach (var id in itemIds.Distinct())
            {
                var item = id >= 0 && id < model.Items.Count ? model.Items[id] : null;
                if (item == null || !TdbModel.ItemPosition(item, out var pos)) continue;
                var place = new ItemPlace { Id = id, Pos = pos };
                // Old direction, from the node it is on now (if any).
                var on = itemNodes.TryGetValue(id, out var ids) ? ids : new List<int>();
                var old = on.Count == 0 ? null : model.Node(on[0]);
                if (old != null && PlaceOf(old, catalog, item, out var oldPose, out var byDistance, out var piece))
                {
                    if (byDistance && on.Count == 1)
                    {
                        // The item is where its distance says; only the noted position is old.
                        oldPose.AX = oldPose.AY = oldPose.AZ = 0;
                        TdbModel.SetItemPosition(item, oldPose);
                        result.ItemsByDistance++;
                        result.ItemsMoved++;
                        continue;
                    }
                    place.Heading = oldPose.AY; place.HasHeading = true; place.Piece = piece;
                }
                if (!Reland(index, place, settings, out var node, out var along, out var onTrack, out var heading))
                {
                    result.ItemsUnattached++;
                    result.Add("Item", ItemName(item, id) + " has no track within " + settings.RelandDistance.ToString(Inv) + " m; left as it was", pos);
                    continue;
                }
                foreach (var n in vectors)
                    if (n.ItemRefs.Remove(id)) n.MarkChanged();
                node.ItemRefs.Add(id);
                TdbModel.SetItemDistance(item, along);
                TdbModel.SetItemPosition(item, onTrack);
                var sorted = node.ItemRefs.OrderBy(r => TdbModel.ItemDistance(model.Items[r])).ToList();
                node.ItemRefs.Clear();
                node.ItemRefs.AddRange(sorted);
                node.MarkChanged();
                if (place.HasHeading && Math.Abs(TrackGeometry.HeadingDifference(heading, place.Heading)) > MathHelper.PiOver2 && TdbModel.SignalDirection(item) >= 0)
                    TdbModel.FlipSignalDirection(item);
                result.ItemsMoved++;
            }
            model.Dirty = true;
            return result;
        }

        static string ItemName(StfBlock item, int id)
        {
            var name = item?.Block("PlatformName")?.Values.FirstOrDefault()?.Raw ?? item?.Block("Station")?.Values.FirstOrDefault()?.Raw;
            return (item?.Name ?? "item") + " " + id + (name != null ? " " + name : "");
        }

        /// <summary>Platform and siding halves must be on the same node.</summary>
        static void CheckPairs(TdbModel model, List<TdbNode> nodes, TdbRebuildResult result)
        {
            var nodeOf = new Dictionary<int, int>();
            foreach (var n in model.AllNodes.Where(n => n.Kind == TdbNodeKind.Vector))
                foreach (var r in n.ItemRefs) nodeOf[r] = n.Id;
            foreach (var node in nodes)
            {
                foreach (var r in node.ItemRefs)
                {
                    var item = r >= 0 && r < model.Items.Count ? model.Items[r] : null;
                    if (item == null) continue;
                    var data = item.Block("PlatformTrItemData") ?? item.Block("SidingTrItemData");
                    var other = data?.Values.Skip(1).FirstOrDefault();
                    if (other == null || !int.TryParse(other.Raw, NumberStyles.Integer, Inv, out var otherId)) continue;
                    if (!nodeOf.TryGetValue(otherId, out var otherNode) || otherNode != node.Id)
                    {
                        TdbModel.ItemPosition(item, out var at);
                        result.Add("Item", ItemName(item, r) + " and its other half " + otherId + " are not on the same track node any more", at);
                    }
                }
            }
        }

        static void AddCrossovers(TdbModel model, TsectionCatalog catalog, PieceLayout layout, List<TdbNode> nodes, TdbRebuildResult result)
        {
            var points = catalog.Crossovers(layout.Piece.ShapeIndex);
            if (points == null || points.Count == 0 || layout.Piece.IsDynamic) return;
            foreach (var local in points)
            {
                var world = TrackGeometry.Normalize(new TrackPose(layout.Piece.Key.TileX, layout.Piece.Key.TileZ,
                    layout.Piece.Position + TrackGeometry.RotateMsts(local, layout.Piece.Rotation), 0, 0, 0));
                // Already has crossover items here?
                if (model.Items.Any(i => i != null && i.Name.Equals("CrossoverItem", StringComparison.OrdinalIgnoreCase)
                    && TdbModel.ItemPosition(i, out var p) && TrackGeometry.Distance(p, world) < 0.3f))
                    continue;
                var hits = new List<(TdbNode Node, float Along, TrackPose Pose)>();
                foreach (var node in nodes)
                {
                    var offset = 0f;
                    foreach (var s in node.Sections)
                    {
                        var geom = catalog.Section(s.SectionIndex);
                        var length = geom?.Length ?? 0;
                        if (geom != null && TrackGeometry.Distance(s.Start, world) <= length + 1)
                        {
                            TrackGeometry.Project(s.Start, geom, world, out var along, out var off);
                            if (off < 0.2f && !hits.Any(h => h.Node == node))
                                hits.Add((node, offset + along, TrackGeometry.Advance(s.Start, geom, along)));
                        }
                        offset += length;
                    }
                }
                if (hits.Count != 2)
                {
                    result.Add("Crossover", "crossing point of " + layout.Piece + " found on " + hits.Count + " track nodes instead of 2; no crossover items made", world);
                    continue;
                }
                var id1 = model.Items.Count;
                var id2 = id1 + 1;
                model.Items.Add(CrossoverItem(id1, id2, hits[0].Along, hits[0].Pose, layout.Piece.ShapeIndex));
                model.Items.Add(CrossoverItem(id2, id1, hits[1].Along, hits[1].Pose, layout.Piece.ShapeIndex));
                hits[0].Node.ItemRefs.Add(id1);
                hits[1].Node.ItemRefs.Add(id2);
                foreach (var h in hits)
                {
                    h.Node.MarkChanged();
                    var sorted = h.Node.ItemRefs.OrderBy(r => TdbModel.ItemDistance(model.Items[r])).ToList();
                    h.Node.ItemRefs.Clear();
                    h.Node.ItemRefs.AddRange(sorted);
                }
                result.CrossoversAdded += 2;
            }
        }

        /// <summary>Points along a vector node every 2 m (and at section ends): world place, distance along the node, shape.</summary>
        static List<(TrackPose Pose, float Along, uint Shape, PieceKey Piece)> NodePoints(TdbNode node, TsectionCatalog catalog)
        {
            var points = new List<(TrackPose, float, uint, PieceKey)>();
            var offset = 0f;
            foreach (var s in node.Sections)
            {
                var geom = catalog.Section(s.SectionIndex);
                if (geom == null) continue;
                var length = geom.Length;
                var steps = Math.Max(1, (int)Math.Ceiling(length / 2f));
                for (var i = points.Count == 0 ? 0 : 1; i <= steps; i++)
                    points.Add((TrackGeometry.Advance(s.Start, geom, length * i / steps), offset + length * i / steps, s.ShapeIndex, s.Piece));
                offset += length;
            }
            return points;
        }

        /// <summary>Tracks meeting at less than this angle (radians, 2 degrees) are not a crossing.</summary>
        const double MinCrossingAngle = 2 * Math.PI / 180;

        /// <summary>P3: crossover item pairs where a new vector node crosses another vector node at the same height.</summary>
        static void AddCrossings(TdbModel model, TsectionCatalog catalog, List<TdbNode> newNodes, float tolerance, TdbRebuildResult result)
        {
            if (newNodes == null || newNodes.Count == 0 || tolerance <= 0) return;
            // Roads crossing roads need no crossover items (MSTS road databases have none; road traffic does not use them).
            if (model.IsRoad) return;
            const double cell = 16; // the stretches are 2 m long; each is in every square it touches
            var all = model.AllNodes.Where(n => n.Kind == TdbNodeKind.Vector && n.Sections.Count > 0).ToList();
            var points = all.ToDictionary(n => n, n => NodePoints(n, catalog));
            (long, long) Cell(double x, double z) => ((long)Math.Floor(x / cell), (long)Math.Floor(z / cell));
            double WX(in TrackPose p) => p.TileX * (double)TrackGeometry.TileSize + p.P.X;
            double WZ(in TrackPose p) => p.TileZ * (double)TrackGeometry.TileSize + p.P.Z;
            // With the two points of the stretch on the map, so that most pairs are done with without looking anything up.
            var grid = new Dictionary<(long, long), List<(TdbNode Node, int Index, double AX, double AZ, double BX, double BZ)>>();
            foreach (var n in all)
            {
                var pts = points[n];
                for (var i = 0; i + 1 < pts.Count; i++)
                {
                    double x1 = WX(pts[i].Pose), z1 = WZ(pts[i].Pose), x2 = WX(pts[i + 1].Pose), z2 = WZ(pts[i + 1].Pose);
                    var a = Cell(x1, z1);
                    var b = Cell(x2, z2);
                    for (var cx = Math.Min(a.Item1, b.Item1); cx <= Math.Max(a.Item1, b.Item1); cx++)
                        for (var cz = Math.Min(a.Item2, b.Item2); cz <= Math.Max(a.Item2, b.Item2); cz++)
                        {
                            if (!grid.TryGetValue((cx, cz), out var list)) grid[(cx, cz)] = list = new List<(TdbNode, int, double, double, double, double)>();
                            list.Add((n, i, x1, z1, x2, z2));
                        }
                }
            }
            var newSet = new HashSet<TdbNode>(newNodes.Where(n => n.Kind == TdbNodeKind.Vector));
            var done = new HashSet<(int, int, long, long)>();
            WorkProgress.Step("looking for track that crosses", 0.65, 0.99, newSet.Count);
            foreach (var n in newSet)
            {
                WorkProgress.Next();
                if (!points.TryGetValue(n, out var pts)) continue;
                for (var i = 0; i + 1 < pts.Count; i++)
                {
                    var p1 = pts[i].Pose; var p2 = pts[i + 1].Pose;
                    double ax = WX(p1), az = WZ(p1), bx = WX(p2), bz = WZ(p2);
                    double lowX = Math.Min(ax, bx), highX = Math.Max(ax, bx), lowZ = Math.Min(az, bz), highZ = Math.Max(az, bz);
                    var (fromX, fromZ) = Cell(lowX, lowZ);
                    var (toX, toZ) = Cell(highX, highZ);
                    for (var gx = fromX; gx <= toX; gx++)
                        for (var gz = fromZ; gz <= toZ; gz++)
                        {
                            if (!grid.TryGetValue((gx, gz), out var list)) continue;
                            foreach (var (other, j, cx2, cz2, ex, ez) in list)
                            {
                                if (Math.Max(cx2, ex) < lowX || Math.Min(cx2, ex) > highX || Math.Max(cz2, ez) < lowZ || Math.Min(cz2, ez) > highZ) continue;
                                if (other == n || newSet.Contains(other) && other.Id < n.Id) continue;
                                var rx = bx - ax; var rz = bz - az; var sx = ex - cx2; var sz = ez - cz2;
                                var den = rx * sz - rz * sx;
                                if (Math.Abs(den) < 1e-9) continue;
                                var t = ((cx2 - ax) * sz - (cz2 - az) * sx) / den;
                                var u = ((cx2 - ax) * rz - (cz2 - az) * rx) / den;
                                if (t < 0 || t > 1 || u < 0 || u > 1) continue;
                                var opts = points[other];
                                var q1 = opts[j].Pose; var q2 = opts[j + 1].Pose;
                                // Two paths of one piece (junction legs near the frog, road tee lanes) are not a crossing;
                                // crossover shapes get their items from tsection.dat (AddCrossovers).
                                if (pts[i].Piece == opts[j].Piece || pts[i + 1].Piece == opts[j + 1].Piece) continue;
                                // Near-parallel track (overlapping, or diverging slowly) is not a crossing either.
                                var cross = Math.Abs(den) / (Math.Sqrt(rx * rx + rz * rz) * Math.Sqrt(sx * sx + sz * sz));
                                if (cross < Math.Sin(MinCrossingAngle)) continue;
                                var hx = ax + t * rx; var hz = az + t * rz;
                                var key = (Math.Min(n.Id, other.Id), Math.Max(n.Id, other.Id), (long)Math.Round(hx * 2), (long)Math.Round(hz * 2));
                                if (!done.Add(key)) continue;
                                var ya = p1.P.Y + (float)t * (p2.P.Y - p1.P.Y);
                                var yb = q1.P.Y + (float)u * (q2.P.Y - q1.P.Y);
                                if (Math.Abs(ya - yb) > tolerance) continue;
                                // Within 1 m of an end of either node: that is a join, not a crossing.
                                bool NearEnd(List<(TrackPose Pose, float Along, uint Shape, PieceKey Piece)> list2, double x, double z) =>
                                    Math.Sqrt(Math.Pow(WX(list2[0].Pose) - x, 2) + Math.Pow(WZ(list2[0].Pose) - z, 2)) < 1
                                    || Math.Sqrt(Math.Pow(WX(list2[list2.Count - 1].Pose) - x, 2) + Math.Pow(WZ(list2[list2.Count - 1].Pose) - z, 2)) < 1;
                                if (NearEnd(pts, hx, hz) || NearEnd(opts, hx, hz)) continue;
                                var tileX = (int)Math.Floor((hx + TrackGeometry.TileSize / 2) / TrackGeometry.TileSize);
                                var tileZ = (int)Math.Floor((hz + TrackGeometry.TileSize / 2) / TrackGeometry.TileSize);
                                var where = TrackGeometry.Normalize(new TrackPose(tileX, tileZ, new Microsoft.Xna.Framework.Vector3((float)(hx - tileX * (double)TrackGeometry.TileSize), ya, (float)(hz - tileZ * (double)TrackGeometry.TileSize)), 0, 0, 0));
                                if (model.Items.Any(it => it != null && it.Name.Equals("CrossoverItem", StringComparison.OrdinalIgnoreCase)
                                    && TdbModel.ItemPosition(it, out var at) && TrackGeometry.Distance(at, where) < 0.5f))
                                    continue;
                                var alongA = pts[i].Along + (float)t * (pts[i + 1].Along - pts[i].Along);
                                var alongB = opts[j].Along + (float)u * (opts[j + 1].Along - opts[j].Along);
                                var poseA = new TrackPose(where.TileX, where.TileZ, where.P, 0, 0, 0);
                                var poseB = new TrackPose(where.TileX, where.TileZ, new Microsoft.Xna.Framework.Vector3(where.P.X, yb, where.P.Z), 0, 0, 0);
                                var id1 = model.Items.Count;
                                var id2 = id1 + 1;
                                model.Items.Add(CrossoverItem(id1, id2, alongA, poseA, pts[i].Shape));
                                model.Items.Add(CrossoverItem(id2, id1, alongB, poseB, opts[j].Shape));
                                n.ItemRefs.Add(id1);
                                other.ItemRefs.Add(id2);
                                foreach (var node in new[] { n, other })
                                {
                                    node.MarkChanged(); // else a node as read is saved without its new item
                                    var sorted = node.ItemRefs.OrderBy(r => TdbModel.ItemDistance(model.Items[r])).ToList();
                                    node.ItemRefs.Clear();
                                    node.ItemRefs.AddRange(sorted);
                                }
                                result.CrossoversAdded += 2;
                                result.Add("Crossing", "track nodes " + n.Id + " and " + other.Id + " cross at the same height: crossover items " + id1 + " / " + id2 + " added (signal protection)", where, false);
                            }
                        }
                }
            }
        }

        static StfBlock CrossoverItem(int id, int otherId, float along, TrackPose pose, uint shapeIndex)
        {
            StfValue V(string s) => new StfValue(s);
            StfBlock B(string name, params StfItem[] items) { var b = new StfBlock(name); b.Items.AddRange(items); return b; }
            return B("CrossoverItem",
                B("TrItemId", V(id.ToString(Inv))),
                B("TrItemSData", V(TdbModel.Num(along)), V("00000002")),
                B("TrItemRData", V(TdbModel.Num(pose.P.X)), V(TdbModel.Num(pose.P.Y)), V(TdbModel.Num(pose.P.Z)), V(pose.TileX.ToString(Inv)), V(pose.TileZ.ToString(Inv))),
                B("CrossoverTrItemData", V(otherId.ToString(Inv)), V(shapeIndex.ToString(Inv))));
        }
    }
}
