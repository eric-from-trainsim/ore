// ORE - Other Route Editor
// File: Viewport/AutoPlaceItems.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-19 19:38 UTC  Created (P4). Tools > Auto-place signals: candidates before every facing junction (approach
//                         signal autoSignalBeforeJunction m before the junction on its trunk, one head per route, each head
//                         linked to its route, main route first) and beyond platform ends (starting signals
//                         autoSignalAfterPlatform m past each end, both directions); places that already have a facing signal
//                         within twice that distance are skipped. Listed with ticks in a preview dialog; "Place ticked" uses the
//                         signal chosen in the Object placement library (each signal its own Undo step).
//                         Tools > Auto-place gantries / Remove gantries: along the track node of the selected track piece,
//                         every gantryInterval m, with the library entry chosen (one Undo step); remove deletes objects of that
//                         shape within 4 m of the node's line.
//   2026-12-19 22:26 UTC  User: signal links schematic walked behind the signal. Open Rails reads SignalItem direction 0 as protecting
//                         trains running in the node's direction (Signals.cs: traveller = 1 - Direction; direction 1 measured
//                         from the node end); ORE had it the other way round. Now TdbModel.SignalProtectsForward.
//   2026-12-22 18:17 UTC  AutoPlaceGantries / RemoveGantries moved to GantryTool.cs (Tools > Gantry).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;
using ORE.Formats;
using ORE.TrackDb;
using Orts.Formats.Msts;
using Orts.Simulation;

namespace Orts.Viewer3D
{
    /// <summary>One auto-placement candidate.</summary>
    public sealed class AutoSignalCandidate
    {
        public string Description;
        public TrackPose Track;
        /// <summary>Trains it protects run against the node's direction.</summary>
        public bool Reverse;
        public List<(int Junction, int Route)> Links;
        public bool Ticked = true;
        public override string ToString() => Description;
    }

    public partial class ObjectSelection
    {
        /// <summary>Is there a signal facing travel (forward = node direction) on a node between two distances?</summary>
        static bool FacingSignalNear(TdbModel tdb, TdbNode node, float from, float to, bool forward)
        {
            if (from > to) { var t = from; from = to; to = t; }
            foreach (var id in node.ItemRefs)
            {
                var item = id >= 0 && id < tdb.Items.Count ? tdb.Items[id] : null;
                if (item == null || !item.Name.Equals("SignalItem", StringComparison.OrdinalIgnoreCase)) continue;
                var d = TdbModel.ItemDistance(item);
                if (d < from || d > to) continue;
                if (TdbModel.SignalProtectsForward(item) == forward) return true;
            }
            return false;
        }

        /// <summary>UI thread: the auto-placement candidates for the whole route.</summary>
        public List<AutoSignalCandidate> FindAutoSignals(bool junctions, bool platforms)
        {
            var list = new List<AutoSignalCandidate>();
            var tdb = TdbSession.Tdb;
            var catalog = TdbSession.Catalog;
            if (tdb == null || catalog == null) return list;
            lock (TdbSession.Lock)
            {
                if (junctions)
                {
                    var d = ItemSettings.AutoSignalBeforeJunction;
                    foreach (var j in tdb.AllNodes.Where(n => n.Kind == TdbNodeKind.Junction && n.Pins.Count >= 3).ToList())
                    {
                        var trunk = tdb.Node(j.Pins[0].Link);
                        if (trunk == null || trunk.Kind != TdbNodeKind.Vector || trunk.Sections.Count == 0) continue;
                        var path = new NodePath(trunk, catalog);
                        if (path.Length < 2) continue;
                        // Junction at the node's start: trains heading for it run against the node's direction.
                        var atStart = trunk.Pins.Count > 0 && trunk.Pins[0].Link == j.Id;
                        var dd = Math.Min(d, path.Length * 0.5f);
                        var along = atStart ? dd : path.Length - dd;
                        var forward = !atStart;
                        if (FacingSignalNear(tdb, trunk, atStart ? 0 : path.Length - 2 * d, atStart ? 2 * d : path.Length, forward)) continue;
                        var main = (int)(catalog.Shape(j.ShapeIndex)?.MainRoute ?? 0);
                        var routes = Enumerable.Range(0, j.Pins.Count - 1).OrderBy(r => r == main ? 0 : 1).Select(r => (j.Id, r)).ToList();
                        list.Add(new AutoSignalCandidate
                        {
                            Description = string.Format(CultureInfo.InvariantCulture, "Junction {0}: approach signal on node {1}, {2:0} m before, {3} routes", j.Id, trunk.Id, dd, routes.Count),
                            Track = path.At(along),
                            Reverse = !forward,
                            Links = routes,
                        });
                    }
                }
                if (platforms)
                {
                    var d = ItemSettings.AutoSignalAfterPlatform;
                    var done = new HashSet<int>();
                    for (var i = 0; i < tdb.Items.Count; i++)
                    {
                        var item = tdb.Items[i];
                        if (item == null || !item.Name.Equals("PlatformItem", StringComparison.OrdinalIgnoreCase) || done.Contains(i)) continue;
                        var data = item.Block("PlatformTrItemData")?.Values.Select(v => v.Raw).ToList();
                        if (data == null || data.Count < 2 || !int.TryParse(data[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var other)) continue;
                        done.Add(i); done.Add(other);
                        var partner = other >= 0 && other < tdb.Items.Count ? tdb.Items[other] : null;
                        var node = TdbItems.NodeOf(tdb, i);
                        if (partner == null || node == null || TdbItems.NodeOf(tdb, other) != node) continue;
                        var path = new NodePath(node, catalog);
                        var a = Math.Min(TdbModel.ItemDistance(item), TdbModel.ItemDistance(partner));
                        var b = Math.Max(TdbModel.ItemDistance(item), TdbModel.ItemDistance(partner));
                        var name = TdbItems.Text(item, "Station") + " " + TdbItems.Text(item, "PlatformName");
                        if (b + d < path.Length - 0.5f && !FacingSignalNear(tdb, node, b, b + 2 * d, true))
                            list.Add(new AutoSignalCandidate { Description = "Platform " + name.Trim() + ": starting signal past the far end (node " + node.Id + ")", Track = path.At(b + d), Reverse = false });
                        if (a - d > 0.5f && !FacingSignalNear(tdb, node, a - 2 * d, a, false))
                            list.Add(new AutoSignalCandidate { Description = "Platform " + name.Trim() + ": starting signal past the near end (node " + node.Id + ")", Track = path.At(a - d), Reverse = true });
                    }
                }
            }
            return list;
        }

        /// <summary>UI thread: queue the ticked candidates with a signal entry. Returns how many were queued.</summary>
        public int PlaceAutoSignals(LibraryEntry entry, IEnumerable<AutoSignalCandidate> candidates, bool primaryOnly)
        {
            var n = 0;
            foreach (var c in candidates.Where(c => c.Ticked))
            {
                var travel = c.Reverse ? new TrackPose(c.Track.TileX, c.Track.TileZ, c.Track.P, -c.Track.AX, c.Track.AY + (float)Math.PI, 0) : c.Track;
                var pose = ObjectPoseFor(ItemKind.Signal, travel);
                lock (Lock)
                    PendingPlacements.Add(new PlaceRequest
                    {
                        Entry = entry,
                        Poses = new List<PlacePose> { pose },
                        Label = "auto-place signal",
                        Item = new ItemPlan
                        {
                            Kind = ItemKind.Signal, Entry = entry, PrimaryOnly = primaryOnly, KeepPose = pose, Flipped = c.Reverse, Links = c.Links,
                            Click = new PlacePose { TileX = c.Track.TileX, TileZ = c.Track.TileZ, P = c.Track.P },
                        },
                    });
                n++;
            }
            return n;
        }

        /// <summary>UI thread: the track node under the focused track piece, or null with the reason.</summary>
        NodePath FocusedNodePath(out string problem)
        {
            problem = null;
            EditorObject focus;
            lock (Lock) focus = Focus;
            if (focus == null) { problem = "select a track piece first"; return null; }
            var tdb = TdbSession.Tdb;
            var catalog = TdbSession.Catalog;
            if (tdb == null || catalog == null) { problem = "the track database is still loading"; return null; }
            var p = focus.Source.Position;
            var hit = TrackSearch.Nearest(tdb, catalog, new TrackPose(focus.TileX, focus.TileZ, new Vector3(p.X, p.Y, p.Z), 0, 0, 0), 4f);
            if (hit == null) { problem = "no track line within 4 m of the selected object"; return null; }
            return hit.Value.Path;
        }
    }
}
