// ORE - Other Route Editor
// File: TrackDb/TdbCheck.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-17 17:45 UTC  Created (P1). Tools > Check TDB: read-only checks of a track or road database against
//                         itself, tsection.dat and the .w files. Each finding says what is wrong, where, and which
//                         fix ORE offers (all fixes go through the TDB engine and are undoable). Checks: section
//                         headings turned round (diy_rb), broken and one-way pin links, gaps, pieces in the .w
//                         but not in the database, database sections whose piece is gone, shape numbers that differ
//                         from the .w, items on no node / several nodes / past the node end, signal links to
//                         missing junctions, and .tit/.rit item tables out of step.
//   2026-12-17 17:56 UTC  A junction pin at 0 (no track beyond it, as ORE's Z leaves it) is listed under "Open
//                         junction ends" for information, not as a broken pin with a rebuild fix.
//   2026-12-19 00:49 UTC  TdbFinding.CanDeleteItems for items on no track node.
//   2026-12-19 19:38 UTC  P4: junction signal heads with no link, broken platform / siding pairs, speed limit / warning
//                         posts with no value.
//   2026-12-21 04:23 UTC  P4: .w item objects whose TrItemId is missing from the item table or is an EmptyItem placeholder
//                         (group ".w item ids"), fix DeleteObjects (delete the object, one undo step).
//   2026-12-21 13:15 UTC  User: TdbFix.KeepOut ("leave out of database (overlay)") for the Overlay finding; overlays in the database
//                         are reported as Overlay, not as Stale "not a track piece".
//   2026-12-23 04:06 UTC  User ("other errors in the TDB report"): place holders of deleted items (EmptyItem) on no node are not listed;
//                         no .tit / .rit finding while the database has unsaved changes; a height step after a curve on a
//                         grade whose pieces do meet is listed under "Steps on grades", not as a gap.
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-26 00:44 UTC  User: roads can be deleted without their RDB lines. A road line with no object is listed under "Road lines" and is only taken
//                         out when it is ticked by hand (OnlyByHand).
//   2026-12-26 02:17 UTC  User: deleting a road takes its lines out. A road line with no object is Stale again, like track (OnlyByHand removed).
//   2026-12-26 14:12 UTC  An item whose noted position is old is put right by its distance along the node, not moved; the row says so.
//   2026-12-26 15:31 UTC  User: track lying exactly on track of the database may be decorative: no "not in the database" row for it.
//   2026-12-26 15:45 UTC  User: overlaps are information, not a defect (TdbFinding.Info).
//   2026-12-28 17:23 UTC  The check tells its steps (WorkProgress).
//   2026-12-28 17:45 UTC  Fix RenameProfiles (ProfileFolder).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;

namespace ORE.TrackDb
{
    public enum TdbFix
    {
        None,
        /// <summary>Turn the given sections round (AY + 180 degrees).</summary>
        FlipSection,
        /// <summary>Rebuild the given pieces in place (take out and put back).</summary>
        RebuildPieces,
        /// <summary>Mark the pieces pending include.</summary>
        Include,
        /// <summary>Take the pieces out of the database.</summary>
        Exclude,
        /// <summary>Put the items back on the nearest track.</summary>
        RelandItems,
        /// <summary>Drop the signal links to missing junctions.</summary>
        DropSignalLinks,
        /// <summary>Dynamic track lying on other track: list it in ORE-overlays.txt and keep it out of the database.</summary>
        KeepOut,
        /// <summary>Write the .tit/.rit item table again from the database.</summary>
        RewriteItemTable,
        /// <summary>Delete the .w objects (and any of their items that do exist), one undo step.</summary>
        DeleteObjects,
        /// <summary>Give the folder with the track profiles the name Open Rails reads (ProfileFolder).</summary>
        RenameProfiles,
    }

    public sealed class TdbFinding
    {
        public string Database;
        public string Group;
        public string Text;
        public bool HasPlace;
        public TrackPose Place;
        public TdbFix Fix;
        public readonly List<PieceKey> Pieces = new List<PieceKey>();
        public readonly List<(int Node, int Section, float NewHeading)> Sections = new List<(int, int, float)>();
        public readonly List<int> Items = new List<int>();
        /// <summary>.w objects (tile and UiD) for DeleteObjects.</summary>
        public readonly List<PieceKey> Objects = new List<PieceKey>();
        /// <summary>User: an item on no track node can be deleted from the database (trash can in the check list).</summary>
        public bool CanDeleteItems;
        /// <summary>Told for information, not a defect: Tick all leaves it alone and it does not count as a problem.</summary>
        public bool Info;
        public string FixText => Fix switch
        {
            TdbFix.FlipSection => "turn section round",
            TdbFix.RebuildPieces => "rebuild track here",
            TdbFix.Include => "add to database",
            TdbFix.Exclude => "take out of database",
            TdbFix.KeepOut => "leave out of database (overlay)",
            TdbFix.RelandItems => "put item back on track",
            TdbFix.DropSignalLinks => "drop link",
            TdbFix.RewriteItemTable => "write item table again",
            TdbFix.DeleteObjects => "delete the object",
            TdbFix.RenameProfiles => "rename to " + ProfileFolder.RightName,
            _ => "",
        };
        public override string ToString() => Database + " " + Group + ": " + Text + (Fix != TdbFix.None ? "  [" + FixText + "]" : "");
    }

    public static class TdbCheck
    {
        public const string OverlapGroup = "Overlaps (information)";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>Run every check. pieces = the route's .w track pieces (null skips the .w checks); itemTable = the
        /// .tit/.rit document (null skips that check).</summary>
        public static List<TdbFinding> Run(TdbModel model, TsectionCatalog catalog, IList<TrackPiece> pieces, StfDocument itemTable, TdbSettings settings, string database,
            ICollection<PieceKey> pendingExclude = null, IList<WorldItemRef> itemRefs = null)
        {
            var list = new List<TdbFinding>();
            TdbFinding Add(string group, string text, TrackPose? place, TdbFix fix)
            {
                var f = new TdbFinding { Database = database, Group = group, Text = text, HasPlace = place.HasValue, Place = place ?? default, Fix = fix };
                list.Add(f);
                return f;
            }

            // Pins.
            WorkProgress.Step("checking the links between nodes", 0, 0.03);
            foreach (var node in model.AllNodes)
            {
                var expected = node.Kind == TdbNodeKind.Vector ? 2 : node.Kind == TdbNodeKind.End ? 1 : -1;
                if (expected > 0 && node.Pins.Count != expected)
                    AddPiecesFix(Add("Pins", NodeText(node) + " has " + node.Pins.Count + " pins instead of " + expected, PlaceOf(node, catalog), TdbFix.RebuildPieces), node);
                for (var i = 0; i < node.Pins.Count; i++)
                {
                    var pin = node.Pins[i];
                    var other = model.Node(pin.Link);
                    if (other == null && pin.Link == 0 && node.Kind == TdbNodeKind.Junction)
                    {
                        // A junction pin is left at 0 when the track beyond it is taken out (ORE's Z does so):
                        // nothing is connected there yet. Information only; adding the track fixes it.
                        Add("Open junction ends", NodeText(node) + " pin " + i + " has no track connected", PlaceOf(node, catalog), TdbFix.None);
                        continue;
                    }
                    if (other == null)
                    {
                        AddPiecesFix(Add("Pins", NodeText(node) + " pin " + i + " links to track node " + pin.Link + ", which does not exist", PlaceOf(node, catalog), TdbFix.RebuildPieces), node);
                        continue;
                    }
                    if ((node.Kind == TdbNodeKind.Vector) == (other.Kind == TdbNodeKind.Vector))
                    {
                        AddPiecesFix(Add("Pins", NodeText(node) + " pin " + i + " links to " + NodeText(other) + " (vector nodes must link to end or junction nodes and back)", PlaceOf(node, catalog), TdbFix.RebuildPieces), node, other);
                        continue;
                    }
                    if (!other.Pins.Any(p => p.Link == node.Id))
                        AddPiecesFix(Add("Pins", NodeText(node) + " links to " + NodeText(other) + " but not the other way round", PlaceOf(node, catalog), TdbFix.RebuildPieces), node, other);
                }
            }

            // Sections: headings, gaps, unknown sections.
            Dictionary<PieceKey, TrackPiece> pieceOf = null;
            var endsOf = new Dictionary<PieceKey, List<TrackPose>>();
            List<TrackPose> EndsOf(PieceKey key)
            {
                if (endsOf.TryGetValue(key, out var ends)) return ends;
                if (pieceOf == null)
                {
                    pieceOf = new Dictionary<PieceKey, TrackPiece>();
                    foreach (var p in pieces) pieceOf[p.Key] = p;
                }
                ends = pieceOf.TryGetValue(key, out var piece)
                    ? TrackPieces.Layout(piece, catalog).Paths.Where(p => p.Count > 0).SelectMany(p => new[] { p[0].Start, p[p.Count - 1].End }).ToList()
                    : new List<TrackPose>();
                return endsOf[key] = ends;
            }
            // The pieces as they lie in the .w files meet (a curve on a grade is stored without its lean, so the line
            // worked out from the database ends a little too high or low while the rails fit).
            bool PiecesMeet(TdbNode node, int i, TrackPose lineEnd) => pieces != null && i + 1 < node.Sections.Count && node.Sections[i].Piece != node.Sections[i + 1].Piece
                && EndsOf(node.Sections[i].Piece).Any(a => TrackGeometry.Distance(a, lineEnd) < 2 && EndsOf(node.Sections[i + 1].Piece).Any(b => TrackGeometry.Distance(a, b) <= 0.05f));
            var vectors = model.AllNodes.Where(n => n.Kind == TdbNodeKind.Vector).ToList();
            WorkProgress.Step("checking the track sections", 0.03, 0.25, vectors.Count);
            foreach (var node in vectors)
            {
                WorkProgress.Next();
                if (node.Sections.Count == 0)
                {
                    AddPiecesFix(Add("Sections", NodeText(node) + " has no sections", null, TdbFix.RebuildPieces), node);
                    continue;
                }
                for (var i = 0; i < node.Sections.Count; i++)
                {
                    var s = node.Sections[i];
                    var geom = catalog.Section(s.SectionIndex);
                    if (geom == null)
                    {
                        Add("Sections", NodeText(node) + " section " + i + " uses section " + s.SectionIndex + ", which is not in tsection.dat", s.Start, TdbFix.None);
                        continue;
                    }
                    TrackPose? next = null;
                    if (i + 1 < node.Sections.Count) next = node.Sections[i + 1].Start;
                    else
                    {
                        var endNode = node.Pins.Count > 1 ? model.Node(node.Pins[1].Link) : null;
                        if (endNode != null && endNode.Kind != TdbNodeKind.Vector) next = endNode.Pose;
                    }
                    if (next == null) continue;
                    var end = TrackGeometry.Advance(s.Start, geom);
                    var gap = TrackGeometry.Distance(end, next.Value);
                    if (gap <= settings.JoinGap) continue;
                    var flipped = s.Start;
                    flipped.AY += MathHelper.Pi;
                    var flippedGap = TrackGeometry.Distance(TrackGeometry.Advance(flipped, geom), next.Value);
                    if (flippedGap <= settings.JoinGap)
                    {
                        var f = Add("Headings", string.Format(Inv, "{0} section {1} ({2}) points the wrong way (heading off by 180 degrees)", NodeText(node), i, s.Piece), s.Start, TdbFix.FlipSection);
                        // Heading that makes the section end where the next one starts (curves: next heading minus the turn).
                        var newHeading = TrackGeometry.WrapPositive(next.Value.AY - TrackGeometry.Turn(geom));
                        var test = s.Start;
                        test.AY = newHeading;
                        if (TrackGeometry.Distance(TrackGeometry.Advance(test, geom), next.Value) > flippedGap) newHeading = TrackGeometry.WrapPositive(flipped.AY);
                        // Fine-tune: the heading (within 3 degrees) that brings the end closest to the next start.
                        float GapAt(float ay) { var t = s.Start; t.AY = ay; return TrackGeometry.Distance(TrackGeometry.Advance(t, geom), next.Value); }
                        var lo = newHeading - 0.05f;
                        var hi = newHeading + 0.05f;
                        for (var k = 0; k < 40; k++)
                        {
                            var m1 = lo + (hi - lo) / 3;
                            var m2 = hi - (hi - lo) / 3;
                            if (GapAt(m1) < GapAt(m2)) hi = m2; else lo = m1;
                        }
                        if (GapAt((lo + hi) / 2) < GapAt(newHeading)) newHeading = TrackGeometry.WrapPositive((lo + hi) / 2);
                        f.Sections.Add((node.Id, i, newHeading));
                        f.Pieces.Add(s.Piece);
                    }
                    else if (gap < 1 && PiecesMeet(node, i, end))
                    {
                        var f = Add("Steps on grades", string.Format(Inv, "{0}: the pieces meet, but the database line steps {1:F2} m after section {2} ({3}), a curve on a grade; nothing to repair in the track", NodeText(node), gap, i, s.Piece), end, TdbFix.None);
                        f.Pieces.Add(s.Piece);
                        f.Pieces.Add(node.Sections[i + 1].Piece);
                    }
                    else
                    {
                        var f = Add("Gaps", string.Format(Inv, "{0}: {1:F2} m gap after section {2} ({3}); the track pieces do not quite meet", NodeText(node), gap, i, s.Piece), end, TdbFix.None);
                        f.Pieces.Add(s.Piece);
                        if (i + 1 < node.Sections.Count) f.Pieces.Add(node.Sections[i + 1].Piece);
                    }
                }
            }

            // .w pieces against the database.
            if (pieces != null)
            {
                var byKey = new Dictionary<PieceKey, TrackPiece>();
                foreach (var p in pieces) byKey[p.Key] = p;
                var inDb = model.Pieces();
                var missing = pieces.Where(p => p.IsRoad == model.IsRoad && !inDb.Contains(p.Key) && !(pendingExclude?.Contains(p.Key) ?? false)).ToList();
                var doubles = new HashSet<PieceKey>();
                foreach (var (piece, under) in TrackOverlays.FindDuplicates(missing, pieces.Where(p => p.IsRoad == model.IsRoad && inDb.Contains(p.Key)), catalog, from: 0.25, to: 0.65))
                {
                    doubles.Add(piece.Key);
                    var f = Add(OverlapGroup, piece + " lies exactly on " + string.Join(", ", under.Select(k => "UiD " + k.UiD)) + " and is not in the " + (model.IsRoad ? "road" : "track") + " database; nothing to repair", Place(piece), TdbFix.None);
                    f.Info = true;
                    f.Pieces.Add(piece.Key);
                }
                foreach (var p in missing)
                {
                    if (doubles.Contains(p.Key)) continue;
                    var f = Add("Not in database", p + " is in the .w file but not in the " + (model.IsRoad ? "road" : "track") + " database", Place(p), TdbFix.Include);
                    f.Pieces.Add(p.Key);
                }
                WorkProgress.Step("comparing with the world files", 0.65, 0.7);
                var reported = new HashSet<PieceKey>();
                foreach (var node in model.AllNodes)
                {
                    IEnumerable<(PieceKey Piece, uint Shape, TrackPose At)> refs = node.Kind == TdbNodeKind.Vector
                        ? node.Sections.Select(s => (s.Piece, s.ShapeIndex, s.Start))
                        : node.Kind == TdbNodeKind.Junction ? new[] { (node.Piece, node.ShapeIndex, node.Pose) } : Enumerable.Empty<(PieceKey, uint, TrackPose)>();
                    foreach (var (piece, shape, at) in refs)
                    {
                        if (reported.Contains(piece)) continue;
                        if (!byKey.TryGetValue(piece, out var wp))
                        {
                            reported.Add(piece);
                            var isOverlay = TrackPieces.NotInDatabase?.Invoke(piece) ?? false;
                            var f = isOverlay
                                ? Add("Overlay", NodeText(node) + " uses " + piece + ", an overlay (spike switch overlay or listed in ORE-overlays.txt) that only draws rails", at, TdbFix.Exclude)
                                : Add("Stale", NodeText(node) + " uses " + piece + ", which is not a track piece in the .w file", at, TdbFix.Exclude);
                            f.Pieces.Add(piece);
                        }
                        else if (!wp.IsDynamic && wp.ShapeIndex != shape)
                        {
                            reported.Add(piece);
                            var f = Add("Shape", string.Format(Inv, "{0}: database has track shape {1} but the .w file has {2}", piece, shape, wp.ShapeIndex), at, TdbFix.RebuildPieces);
                            f.Pieces.Add(piece);
                        }
                    }
                }
            }

            // Items.
            WorkProgress.Step("checking the track items", 0.7, 0.9, model.Items.Count);
            var nodesOfItem = model.ItemNodes();
            for (var i = 0; i < model.Items.Count; i++)
            {
                WorkProgress.At(i);
                var item = model.Items[i];
                // A deleted item's place holder keeps the other ids; on no node is how it should be.
                if (item != null && item.Name.Equals("EmptyItem", StringComparison.OrdinalIgnoreCase) && !nodesOfItem.ContainsKey(i)) continue;
                if (item == null)
                {
                    Add("Items", "item id " + i + " is missing from the item table", null, TdbFix.None);
                    continue;
                }
                TdbModel.ItemPosition(item, out var at);
                var hasAt = item.Block("TrItemRData") != null;
                if (!nodesOfItem.TryGetValue(i, out var on))
                {
                    var f = Add("Items", ItemText(item, i) + " is not on any track node", hasAt ? at : (TrackPose?)null, hasAt ? TdbFix.RelandItems : TdbFix.None);
                    f.Items.Add(i);
                    f.CanDeleteItems = true;
                    continue;
                }
                if (on.Count > 1)
                {
                    var f = Add("Items", ItemText(item, i) + " is on " + on.Count + " track nodes (" + string.Join(", ", on) + "); Open Rails may crash", hasAt ? at : (TrackPose?)null, hasAt ? TdbFix.RelandItems : TdbFix.None);
                    f.Items.Add(i);
                }
                var node = model.Node(on[0]);
                var length = TdbBuilder.NodeLength(node, catalog);
                var d = TdbModel.ItemDistance(item);
                if (d < -0.01f || d > length + 0.01f)
                {
                    var f = Add("Items", string.Format(Inv, "{0} is {1:F1} m along track node {2}, which is only {3:F1} m long", ItemText(item, i), d, node.Id, length),
                        hasAt ? at : (TrackPose?)null, hasAt ? TdbFix.RelandItems : TdbFix.None);
                    f.Items.Add(i);
                }
                else if (hasAt && TdbBuilder.PlaceOf(node, catalog, item, out var onTrack, out var old, out _) && old)
                {
                    var f = Add("Items", string.Format(Inv, "{0}: the position noted in it is {2:F1} m from where its distance along track node {1} puts it; Open Rails goes by the distance, so only the note is corrected", ItemText(item, i), node.Id, TrackGeometry.Distance(onTrack, at)),
                        onTrack, TdbFix.RelandItems);
                    f.Items.Add(i);
                }
                foreach (var j in TdbModel.SignalJunctions(item))
                {
                    if (model.Node(j)?.Kind == TdbNodeKind.Junction) continue;
                    var f = Add("Signal links", ItemText(item, i) + " links to track node " + j + ", which is not a junction", hasAt ? at : (TrackPose?)null, TdbFix.DropSignalLinks);
                    f.Items.Add(i);
                }
            }

            // P4: item contents (unlinked junction heads, platform / siding pairs, speed posts without a value).
            for (var i = 0; i < model.Items.Count; i++)
            {
                var item = model.Items[i];
                if (item == null || item.Name.Equals("EmptyItem", StringComparison.OrdinalIgnoreCase)) continue;
                var hasAt = TdbModel.ItemPosition(item, out var at) && item.Block("TrItemRData") != null;
                TrackPose? place = hasAt ? at : (TrackPose?)null;
                var name = item.Name.ToLowerInvariant();
                if (name == "signalitem")
                {
                    if (TdbItems.IsJunctionLink(item) && TdbItems.SignalLink(item) == null)
                        Add("Signal links", ItemText(item, i) + " is a junction head (JN_LINK) with no link: right-click its signal > Track items / signal links", place, TdbFix.None).Items.Add(i);
                }
                else if (name == "platformitem" || name == "sidingitem")
                {
                    var data = item.Block(name == "platformitem" ? "PlatformTrItemData" : "SidingTrItemData")?.Values.Select(v => v.Raw).ToList();
                    if (data == null || data.Count < 2 || !int.TryParse(data[1], NumberStyles.Integer, Inv, out var other))
                    {
                        Add("Platforms and sidings", ItemText(item, i) + " has no partner item", place, TdbFix.None).Items.Add(i);
                        continue;
                    }
                    var partner = other >= 0 && other < model.Items.Count ? model.Items[other] : null;
                    if (partner == null || !partner.Name.Equals(item.Name, StringComparison.OrdinalIgnoreCase))
                        Add("Platforms and sidings", ItemText(item, i) + " names partner item " + other + ", which is " + (partner == null ? "missing" : "a " + partner.Name), place, TdbFix.None).Items.Add(i);
                    else
                    {
                        var back = partner.Block(name == "platformitem" ? "PlatformTrItemData" : "SidingTrItemData")?.Values.Select(v => v.Raw).ToList();
                        if (back == null || back.Count < 2 || back[1] != i.ToString(Inv))
                            Add("Platforms and sidings", ItemText(item, i) + " and its partner " + other + " don't name each other", place, TdbFix.None).Items.Add(i);
                    }
                }
                else if (name == "speedpostitem")
                {
                    var data = item.Block("SpeedpostTrItemData")?.Values.Select(v => v.Raw).ToList();
                    if (data == null || data.Count == 0 || !uint.TryParse(data[0], NumberStyles.HexNumber, Inv, out var flags)) continue;
                    var isLimitOrWarning = (flags & 3) == 1 || (flags & 3) == 2;
                    if (isLimitOrWarning && data.Count < 3)
                        Add("Speed posts", ItemText(item, i) + " is a speed " + ((flags & 3) == 2 ? "limit" : "warning") + " with no speed value", place, TdbFix.None).Items.Add(i);
                }
            }

            // P4: .w item objects whose TrItemId is not in this database's item table, or is an empty placeholder.
            if (itemRefs != null)
                foreach (var finding in WorldItemFindings(model, itemRefs, database))
                    list.Add(finding);

            // .tit / .rit.
            WorkProgress.Step("comparing the item files", 0.9, 1);
            if (itemTable != null && !model.Dirty) // with unsaved changes the file is behind until Ctrl+S, which writes both
            {
                var table = itemTable.Block("TrItemTable");
                var copy = model.ItemTableCopy();
                var a = new StfDocument();
                a.Items.Add(copy);
                var b = new StfDocument();
                if (table != null) b.Items.Add(table);
                var diff = table == null ? "it has no item table" : StfDocument.FirstDifference(a, b);
                if (diff != null)
                    Add("Item table", (model.IsRoad ? ".rit" : ".tit") + " file is out of step with the " + (model.IsRoad ? ".rdb" : ".tdb") + " (" + diff + ")", null, TdbFix.RewriteItemTable);
            }
            return list;
        }

        static void AddPiecesFix(TdbFinding f, params TdbNode[] nodes)
        {
            foreach (var node in nodes)
            {
                if (node.Kind == TdbNodeKind.Vector)
                    foreach (var s in node.Sections) { if (!f.Pieces.Contains(s.Piece)) f.Pieces.Add(s.Piece); }
                else if (!f.Pieces.Contains(node.Piece)) f.Pieces.Add(node.Piece);
            }
            if (f.Pieces.Count == 0) f.Fix = TdbFix.None;
        }

        static string NodeText(TdbNode node) => (node.Kind == TdbNodeKind.Vector ? "track node " : node.Kind == TdbNodeKind.Junction ? "junction node " : "end node ") + node.Id;

        static string ItemText(StfBlock item, int id) => item.Name + " " + id;

        /// <summary>One finding per .w item object with a TrItemId (for this database: db 0 = TDB, 1 = RDB) that is missing
        /// from the item table or is an EmptyItem placeholder. Fix: delete the object.</summary>
        public static List<TdbFinding> WorldItemFindings(TdbModel model, IList<WorldItemRef> itemRefs, string database)
        {
            var list = new List<TdbFinding>();
            var db = model.IsRoad ? 1 : 0;
            foreach (var r in itemRefs)
            {
                var bad = new List<string>();
                foreach (var (refDb, id) in r.Ids.Where(x => x.Db == db))
                {
                    if (id < 0 || id >= model.Items.Count || model.Items[id] == null)
                        bad.Add("item " + id + " is missing");
                    else if (model.Items[id].Name.Equals("EmptyItem", StringComparison.OrdinalIgnoreCase))
                        bad.Add("item " + id + " is an empty placeholder (deleted item)");
                }
                if (bad.Count == 0) continue;
                var f = new TdbFinding
                {
                    Database = database, Group = ".w item ids",
                    Text = r.Kind + " UiD " + r.Key.UiD + " in " + r.WFile + (string.IsNullOrEmpty(r.FileName) ? "" : " (" + r.FileName + ")") + ": "
                        + string.Join(", ", bad) + " in the " + (model.IsRoad ? ".rdb" : ".tdb") + " item table",
                    HasPlace = true, Place = new TrackPose(r.Key.TileX, r.Key.TileZ, r.Position, 0, 0, 0), Fix = TdbFix.DeleteObjects,
                };
                f.Objects.Add(r.Key);
                list.Add(f);
            }
            return list;
        }

        static TrackPose? PlaceOf(TdbNode node, TsectionCatalog catalog)
        {
            if (node.Kind != TdbNodeKind.Vector) return node.Pose;
            if (node.Sections.Count > 0) return node.Sections[0].Start;
            return null;
        }

        static TrackPose? Place(TrackPiece p) => new TrackPose(p.Key.TileX, p.Key.TileZ, p.Position, 0, 0, 0);

        // ---------------------------------------------------------------- fixes that do not need the engine

        /// <summary>Give sections their corrected heading. Returns how many were changed.</summary>
        public static int FlipSections(TdbModel model, IEnumerable<(int Node, int Section, float NewHeading)> sections)
        {
            var count = 0;
            foreach (var (nodeId, index, newHeading) in sections)
            {
                var node = model.Node(nodeId);
                if (node == null || index < 0 || index >= node.Sections.Count) continue;
                var s = node.Sections[index].Clone();
                s.Raw = null;
                s.Start.AY = newHeading;
                node.Sections[index] = s;
                node.MarkChanged();
                count++;
            }
            if (count > 0) model.Dirty = true;
            return count;
        }

        public static int DropBadSignalLinks(TdbModel model, IEnumerable<int> items)
        {
            var count = 0;
            foreach (var id in items)
            {
                var item = id >= 0 && id < model.Items.Count ? model.Items[id] : null;
                if (item == null) continue;
                var bad = TdbModel.SignalJunctions(item).Where(j => model.Node(j)?.Kind != TdbNodeKind.Junction).ToList();
                count += TdbModel.DropSignalJunctions(item, bad);
            }
            if (count > 0) model.Dirty = true;
            return count;
        }
    }
}
