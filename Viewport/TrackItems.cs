// ORE - Other Route Editor
// File: Viewport/TrackItems.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-19 19:45 UTC  Created (P4). Track items in the 3D view: placing an item kind on a TDB / RDB line (the .w
//                         object and its TrItems together, one undo step), signals with one TrSignalItem per enabled
//                         SIGNAL_HEAD from sigcfg.dat (head 0 linked to the main route at the first facing junction),
//                         speed and mile posts (optionally on every parallel track within postSpanDistance), lineside
//                         offset and side, Ctrl+F cycle (flipped, shifted, shifted and flipped, original), items that
//                         slide along their track node when moved (the move gizmo shows only the along-track arrow), and
//                         deleting an item object deletes its TrItems (ids kept: empty placeholders).
//   2026-12-19 22:26 UTC  User: signal links schematic walked behind the signal. Open Rails reads SignalItem direction 0 as protecting
//                         trains running in the node's direction (Signals.cs: traveller = 1 - Direction; direction 1 measured
//                         from the node end); ORE had it the other way round. Now TdbModel.SignalProtectsForward.
//   2026-12-20 00:48 UTC  User: Primary head only / All heads looked like they deleted heads (the signal was rebuilt with new items
//                         that Open Rails only knows after Ctrl+S). Now SetSignalHeads turns heads on / off in place. New
//                         signals are turned to the track angle, so the model faces the trains its heads protect.
//   2026-12-20 09:04 UTC  User: SetSignalSubObjects turns any
//                         sigcfg sub-object on or off (heads get / lose their item, plate flags set again from what is on);
//                         Primary head only / All heads are presets of it.
//   2026-12-20 13:32 UTC  User: a signal moved by typed position (F2) or Paste position left its items behind. FollowItems: the
//                         items slide along their node to where the object's new position projects onto the centre line.

//   2026-12-20 13:46 UTC  User: a signal's shape moves freely in all three directions; its items (start marker) stay put and
//                         are slid on their own along the track. SlidesWithObject() = item objects other than signals.
//   2026-12-20 13:51 UTC  User: the start marker (signal's TrItem) can be picked and dragged along the signal path; the shape
//                         moves with it (same offset). SignalMarkerPose, SlidesNow (signal with PickedEnd 0 = marker grabbed).
//   2026-12-20 13:57 UTC  User: Ctrl+F shift uses the shape's actual offset from the centre line (the setting only applies at
//                         placement). Now measured at the point of the node nearest the shape (it may have been moved along
//                         the track on its own), not at the item.
//   2026-12-20 14:20 UTC  P4 sound regions: a grabbed region item (PickedEnd) slides along its node (PlanPickedItemSlide); the
//                         region marker stays. Gizmo axis at the grabbed item (GrabbedItem).
//   2026-12-21 04:25 UTC  DeleteObjectsByKey: Check TDB fix for .w item objects whose TrItemId is missing or a placeholder.
//   2026-12-21 23:38 UTC  P6: Ctrl+F is the key map's ItemFlipCycle command.
//   2026-12-22 20:06 UTC  ItemPlan.Value (posts at intervals); DeleteObjectsByKey takes any object that isn't locked (same object twice).
//   2026-12-23 19:00 UTC  Placing an item ends Place mode unless Alt+P was used.
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using ORE.Formats;
using ORE.TrackDb;
using Orts.Formats.Msts;
using Orts.Simulation;

namespace Orts.Viewer3D
{
    using MstsSignalShape = Orts.Formats.Msts.SignalShape;
    /// <summary>What a click asked to place (updater thread to UI thread).</summary>
    public sealed class ItemPlan
    {
        public ItemKind Kind;
        public LibraryEntry Entry;
        public PlacePose Click;
        public bool PostSpan;
        /// <summary>Speed and mile posts: the number shown (null = 0 for a milepost, the default limit for a speed post).</summary>
        public float? Value;
        /// <summary>Signals: only the primary head (other JN_LINK heads left out).</summary>
        public bool PrimaryOnly;
        /// <summary>Replacing an object: keep its pose, flip the new items' direction, delete it after placing.</summary>
        public PlacePose? KeepPose;
        public bool Flipped;
        public EditorObject Replace;
        /// <summary>Auto-placement: the junction route of each JN_LINK head in order (null = head 0 auto-linked).</summary>
        public List<(int Junction, int Route)> Links;
    }

    public partial class ObjectSelection
    {
        static readonly CultureInfo InvI = CultureInfo.InvariantCulture;
        static string N(float v) => TdbModel.Num(v);

        // Ghost of the item under the pointer (updater thread writes, PrepareFrame reads; under Lock).
        bool ItemGhostValid;
        PlacePose ItemGhostPose;
        TrackPose ItemGhostTrack;

        /// <summary>Ctrl+F steps per object (flipped / shifted cycle).</summary>
        readonly Dictionary<(int, int, uint), int> FlipSteps = new Dictionary<(int, int, uint), int>();

        public static bool PostSpanTicked = true;

        // ------------------------------------------------------------------ which objects are items

        /// <summary>(database 0 = .tdb / 1 = .rdb, item id) of an object's track items.</summary>
        internal static List<(int Db, int Id)> ItemIdsOf(EditorObject obj)
        {
            var list = new List<(int, int)>();
            switch (obj?.Source)
            {
                case SignalObj s:
                    if (s.SignalUnits?.Units != null)
                        list.AddRange(s.SignalUnits.Units.Select(u => (0, (int)u.TrItem)));
                    break;
                case SpeedPostObj p: list.AddRange(p.trItemIDList.Select(t => (t.db, t.dbID))); break;
                case TrObject t: list.AddRange(t.trItemIDList.Select(x => (x.db, x.dbID))); break;
                case LevelCrossingObj l: list.AddRange(l.trItemIDList.Select(x => (x.db, x.dbID))); break;
                case PickupObj k: list.AddRange(k.TrItemIDList.Select(x => (x.db, x.dbID))); break;
                case HazardObj h: list.Add((0, h.itemId)); break;
                case CarSpawnerObj c: list.AddRange(c.trItemIDList.Select(x => (x.db, x.dbID))); break;
                case SoundRegionObj r: list.AddRange(r.Items); break;
            }
            return list;
        }

        internal static bool IsItemObject(EditorObject obj) => obj?.Source != null && !(obj.Source is SoundSourceObj) && ItemIdsOf(obj).Count > 0;

        /// <summary>Item objects whose shape slides along the track with their items (platforms, sidings, posts...).
        /// Signals don't: the shape moves freely, the signal's items are moved on their own (user).</summary>
        internal static bool SlidesWithObject(EditorObject obj) => IsItemObject(obj) && !(obj.Source is SignalObj);

        /// <summary>Does moving this object now slide it along its track? Item objects other than signals always; a signal
        /// only when its start marker was grabbed (PickedEnd 0), then the shape follows the marker.</summary>
        internal static bool SlidesNow(EditorObject obj) => SlidesWithObject(obj) || (obj?.Source is SignalObj && obj.PickedEnd == 0 && IsItemObject(obj))
            || (obj?.Source is SoundRegionObj r && obj.PickedEnd >= 0 && obj.PickedEnd < r.Items.Count);

        /// <summary>The item the gizmo and slides go by: a sound region's grabbed item, else the object's first item.</summary>
        internal static (int Db, int Id) GrabbedItem(EditorObject obj)
        {
            if (obj?.Source is SoundRegionObj r && obj.PickedEnd >= 0 && obj.PickedEnd < r.Items.Count) return r.Items[obj.PickedEnd];
            var ids = ItemIdsOf(obj);
            return ids.Count > 0 ? ids[0] : (-1, -1);
        }

        /// <summary>UI thread: a sound region's grabbed item moved by delta (MSTS metres): planned slide to where the moved
        /// point projects onto its node. False when it isn't on a node.</summary>
        bool PlanPickedItemSlide(EditorObject obj, Vector3 delta, List<ItemMove> moves)
        {
            var catalog = TdbSession.Catalog;
            if (catalog == null || !TdbSession.Ready) return false;
            var (db, id) = GrabbedItem(obj);
            var model = ModelOf(db);
            if (model == null || id < 0 || id >= model.Items.Count || model.Items[id] == null) return false;
            var node = TdbItems.NodeOf(model, id);
            if (node == null) return false;
            var path = new NodePath(node, catalog);
            var old = path.At(TdbModel.ItemDistance(model.Items[id]));
            path.Project(PoseOf(old.TileX, old.TileZ, old.P + delta), 200f, out var along, out var off);
            if (off > 200f) return false;
            along = MathHelper.Clamp(along, 0, path.Length);
            moves.Add(new ItemMove { Db = db, Id = id, Place = new NodePlace { NodeId = node.Id, Along = along, Pose = path.At(along) } });
            return true;
        }

        /// <summary>Where the grabbed item (GrabbedItem) is in the editor's copy of the .tdb / .rdb.</summary>
        internal static bool GrabbedItemPose(EditorObject obj, out TrackPose pose)
        {
            pose = default;
            if (!TdbSession.Ready || TdbSession.Catalog == null) return false;
            var (db, id) = GrabbedItem(obj);
            var model = ModelOf(db);
            if (model == null || id < 0 || id >= model.Items.Count || model.Items[id] == null) return false;
            try
            {
                var node = TdbItems.NodeOf(model, id);
                if (node == null) return false;
                pose = new NodePath(node, TdbSession.Catalog).At(TdbModel.ItemDistance(model.Items[id]));
                return true;
            }
            catch (Exception) { return false; }
        }

        /// <summary>Where a signal's start marker is: its first item in the editor's copy of the .tdb.</summary>
        internal static bool SignalMarkerPose(EditorObject obj, out TrackPose pose)
        {
            pose = default;
            if (!(obj?.Source is SignalObj) || !TdbSession.Ready || TdbSession.Catalog == null) return false;
            var ids = ItemIdsOf(obj);
            if (ids.Count == 0) return false;
            var model = ModelOf(ids[0].Db);
            var id = ids[0].Id;
            if (model == null || id < 0 || id >= model.Items.Count || model.Items[id] == null) return false;
            try
            {
                var node = TdbItems.NodeOf(model, id);
                if (node == null) return false;
                pose = new NodePath(node, TdbSession.Catalog).At(TdbModel.ItemDistance(model.Items[id]));
                return true;
            }
            catch (Exception) { return false; }
        }

        static bool IsLinesideObject(EditorObject obj) => obj?.Source is SignalObj || obj?.Source is SpeedPostObj;

        internal static TdbModel ModelOf(int db) => db == 1 ? TdbSession.Rdb : TdbSession.Tdb;

        // ------------------------------------------------------------------ placing (updater thread)

        /// <summary>Updater thread: Place mode with a track item entry. True when the click was used.</summary>
        bool HandleItemPlace(LibraryEntry entry, ItemKind kind, PlacePose start, bool clicked)
        {
            var road = kind == ItemKind.CarSpawner;
            var hit = NearestLine(road ? 1 : 0, start, ItemSettings.SnapDistance);
            if (hit == null)
            {
                lock (Lock) ItemGhostValid = false;
                if (clicked)
                    Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Not placed: click within " + ItemSettings.SnapDistance.ToString("0.#", InvI) + " m of a " + (road ? "road" : "track") + " line (Settings > Items)");
                return clicked;
            }
            var pose = ObjectPoseFor(kind, hit.Value.Pose);
            lock (Lock)
            {
                ItemGhostValid = true;
                ItemGhostPose = pose;
                ItemGhostTrack = hit.Value.Pose;
                GhostValid = false;
                GhostTrail.Clear();
            }
            if (!clicked) return false;
            lock (Lock)
                PendingPlacements.Add(new PlaceRequest
                {
                    Entry = entry,
                    Poses = new List<PlacePose> { pose },
                    Label = "place " + entry.DisplayName,
                    Click = true,
                    Item = new ItemPlan { Kind = kind, Entry = entry, Click = start, PostSpan = PostSpanTicked },
                });
            return true;
        }

        /// <summary>Where the object goes for a point on the track: lineside kinds at the offset, facing the trains that
        /// run in the node's direction; others on the line, along it.</summary>
        static PlacePose ObjectPoseFor(ItemKind kind, TrackPose track)
        {
            var pose = new PlacePose { TileX = track.TileX, TileZ = track.TileZ, P = track.P, Hpr = new Vector3(Wrap360(MathHelper.ToDegrees(track.AY)), 0, 0) };
            if (TrackItemLibrary.IsLineside(kind))
            {
                var side = ItemSettings.LinesideRight ? 1f : -1f;
                var right = new Vector3((float)Math.Cos(track.AY), 0, -(float)Math.Sin(track.AY));
                pose.P += right * (ItemSettings.LinesideOffset * side);
                // A signal model faces the trains running the way it is turned (object turned to the track angle + 180
                // carries direction-1 heads, which Open Rails reads as protecting trains running against the node).
                pose.Hpr = new Vector3(Wrap360(MathHelper.ToDegrees(track.AY) + (kind == ItemKind.Signal ? 0f : 180f)), 0, 0);
            }
            return pose.Normalized();
        }

        /// <summary>Updater thread: the item ghost (a post and a tick along the track).</summary>
        void PrepareItemGhost(RenderFrame frame)
        {
            if (!ItemGhostValid) return;
            var camera = Viewer.Camera;
            var p = ItemGhostPose;
            var t = ItemGhostTrack;
            Vector3 Xna(int tileX, int tileZ, Vector3 v) => new Vector3((tileX - camera.TileX) * 2048f + v.X, v.Y, -((tileZ - camera.TileZ) * 2048f + v.Z));
            var a = Xna(p.TileX, p.TileZ, p.P);
            var tp = Xna(t.TileX, t.TileZ, t.P);
            var dir = new Vector3((float)Math.Sin(t.AY), 0, -(float)Math.Cos(t.AY));
            var lines = new List<VertexPositionColorLines>();
            var color = Color.Lime;
            lines.Add(new VertexPositionColorLines(a, color)); lines.Add(new VertexPositionColorLines(a + Vector3.UnitY * 4, color));
            lines.Add(new VertexPositionColorLines(tp + Vector3.UnitY * 0.5f, color)); lines.Add(new VertexPositionColorLines(a + Vector3.UnitY * 0.5f, color));
            lines.Add(new VertexPositionColorLines(tp + Vector3.UnitY * 0.5f - dir * 3, color)); lines.Add(new VertexPositionColorLines(tp + Vector3.UnitY * 0.5f + dir * 3, color));
            var identity = Matrix.Identity;
            frame.AddPrimitive(BoxMaterial, new LinePrimitive(lines.Select(l => l.V).ToArray()), RenderPrimitiveGroup.World, ref identity);
        }

        struct VertexPositionColorLines
        {
            public Microsoft.Xna.Framework.Graphics.VertexPositionColor V;
            public VertexPositionColorLines(Vector3 p, Color c) { V = new Microsoft.Xna.Framework.Graphics.VertexPositionColor(p, c); }
        }

        // ------------------------------------------------------------------ placing (UI thread)

        /// <summary>UI thread: make the TrItems for an item request and the .w block that names them. False when nothing
        /// is to be placed through the normal path (refused, or a sound region, which goes to the .ws file).</summary>
        bool PrepareItem(PlaceRequest request)
        {
            var plan = request.Item;
            var catalog = TdbSession.Catalog;
            if (!TdbSession.Ready || catalog == null)
            {
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Not placed: the track database is still loading");
                return false;
            }
            string template = null;
            string problem = null;
            var label = request.Label;
            var pose = request.Poses[0];
            var undo = TdbSession.EditNow(label, (tdb, rdb) =>
            {
                var road = plan.Kind == ItemKind.CarSpawner;
                var model = road ? rdb : tdb;
                if (model == null) { problem = "no " + (road ? "road" : "track") + " database"; return false; }
                var hit = TrackSearch.Nearest(model, catalog, PoseOf(plan.Click.TileX, plan.Click.TileZ, plan.Click.P), ItemSettings.SnapDistance);
                if (hit == null) { problem = "no line within " + ItemSettings.SnapDistance + " m"; return false; }
                var h = hit.Value;
                var place = new NodePlace { NodeId = h.Path.Node.Id, Along = h.Along, Pose = h.Pose };
                pose = plan.KeepPose ?? ObjectPoseFor(plan.Kind, h.Pose);
                template = MakeItemBlock(plan, tdb, rdb, catalog, h, place, out problem);
                return template != null;
            });
            if (undo == null || template == null)
            {
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Not placed: " + (problem ?? "nothing to place"));
                return false;
            }
            request.Poses[0] = pose;
            if (plan.Kind == ItemKind.SoundRegion)
            {
                // The sound region object lives in the tile's .ws file.
                var regionUid = WorldSoundEdits.AddRegion(pose.TileX, pose.TileZ, pose.P, template, out var error);
                if (regionUid == null)
                {
                    undo.Undo();
                    Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Not placed: " + error);
                    return false;
                }
                EditHistory.Done(undo);
                EditHistory.CombineLast(2, label);
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, label);
                return false;
            }
            request.ItemTemplate = template;
            request.ItemUndo = undo;
            return true;
        }

        /// <summary>The TrItems (added to the models) and the .w block text for one item object. Null with the problem.</summary>
        static string MakeItemBlock(ItemPlan plan, TdbModel tdb, TdbModel rdb, TsectionCatalog catalog, TrackSearch.Hit hit, NodePlace place, out string problem)
        {
            problem = null;
            var e = plan.Entry;
            var file = e.Filename;
            var sb = new StringBuilder();
            var model = hit.Model;
            var path = hit.Path;
            NodePlace At(float along) => new NodePlace { NodeId = path.Node.Id, Along = MathHelper.Clamp(along, 0, path.Length), Pose = path.At(MathHelper.Clamp(along, 0, path.Length)) };
            void Common(bool withFile)
            {
                if (withFile && !string.IsNullOrEmpty(file)) sb.Append("\t\tFileName ( ").Append(Quote(file)).Append(" )\r\n");
                sb.Append("\t\tStaticFlags ( 00000000 )\r\n");
                sb.Append("\t\tPosition ( 0 0 0 )\r\n");
                sb.Append("\t\tQDirection ( 0 0 0 1 )\r\n");
                sb.Append("\t\tVDbId ( 4294967294 )\r\n");
            }
            switch (plan.Kind)
            {
                case ItemKind.Platform:
                case ItemKind.Siding:
                {
                    var length = plan.Kind == ItemKind.Platform ? ItemSettings.PlatformLength : ItemSettings.SidingLength;
                    var a = At(place.Along - length / 2);
                    var b = At(place.Along + length / 2);
                    var id1 = TdbItems.NextId(model);
                    var id2 = id1 + 1;
                    if (plan.Kind == ItemKind.Platform)
                    {
                        TdbItems.Add(model, TdbItems.Platform(id1, a, id2, true, "new platform", "new station", 180, 7), a.NodeId);
                        TdbItems.Add(model, TdbItems.Platform(id2, b, id1, false, "new platform", "new station", 180, 7), b.NodeId);
                    }
                    else
                    {
                        TdbItems.Add(model, TdbItems.Siding(id1, a, id2, true, "new siding"), a.NodeId);
                        TdbItems.Add(model, TdbItems.Siding(id2, b, id1, false, "new siding"), b.NodeId);
                    }
                    sb.Append(plan.Kind == ItemKind.Platform ? "Platform (\r\n" : "Siding (\r\n");
                    sb.Append("\t\tUiD ( 1 )\r\n");
                    sb.Append(plan.Kind == ItemKind.Platform ? "\t\tPlatformData ( 00000000 )\r\n" : "\t\tSidingData ( 00000000 )\r\n");
                    sb.Append("\t\tTrItemId ( 0 ").Append(id1).Append(" )\r\n");
                    sb.Append("\t\tTrItemId ( 0 ").Append(id2).Append(" )\r\n");
                    Common(false);
                    sb.Append("\t\tStaticDetailLevel ( 0 )\r\n\t)");
                    return sb.ToString();
                }
                case ItemKind.CarSpawner:
                {
                    var length = ItemSettings.CarSpawnerLength;
                    var a = At(place.Along - length / 2);
                    var b = At(place.Along + length / 2);
                    var id1 = TdbItems.NextId(model);
                    TdbItems.Add(model, TdbItems.CarSpawner(id1, a), a.NodeId);
                    var id2 = TdbItems.NextId(model);
                    TdbItems.Add(model, TdbItems.CarSpawner(id2, b), b.NodeId);
                    sb.Append("CarSpawner (\r\n\t\tUiD ( 1 )\r\n\t\tCarFrequency ( 5 )\r\n\t\tCarAvSpeed ( 20 )\r\n");
                    sb.Append("\t\tTrItemId ( 1 ").Append(id1).Append(" )\r\n\t\tTrItemId ( 1 ").Append(id2).Append(" )\r\n");
                    Common(false);
                    sb.Append("\t)");
                    return sb.ToString();
                }
                case ItemKind.Signal:
                {
                    var shape = TrackItemLibrary.ShapeFor(file);
                    if (shape == null) { problem = file + " is not in sigcfg.dat's SignalShapes"; return null; }
                    var units = MakeSignalHeads(tdb, catalog, shape, place, forward: !plan.Flipped, primaryOnly: plan.PrimaryOnly, out var subObjMask, plan.Links);
                    if (units.Count == 0) { problem = file + " has no signal heads in sigcfg.dat"; return null; }
                    sb.Append("Signal (\r\n\t\tUiD ( 1 )\r\n");
                    Common(true);
                    sb.Append("\t\tStaticDetailLevel ( 0 )\r\n");
                    sb.Append("\t\tSignalSubObj ( ").Append(subObjMask.ToString("x8", InvI)).Append(" )\r\n");
                    sb.Append("\t\tSignalUnits ( ").Append(units.Count).Append("\r\n");
                    foreach (var (sub, id) in units)
                        sb.Append("\t\t\tSignalUnit ( ").Append(sub).Append("\r\n\t\t\t\tTrItemId ( 0 ").Append(id).Append(" )\r\n\t\t\t)\r\n");
                    sb.Append("\t\t)\r\n\t)");
                    return sb.ToString();
                }
                case ItemKind.SpeedLimit:
                case ItemKind.SpeedWarning:
                case ItemKind.SpeedResume:
                case ItemKind.Milepost:
                {
                    var setIndex = e.Extra.TryGetValue("PostSet", out var si) && int.TryParse(si, out var i) ? i : 0;
                    if (setIndex < 0 || setIndex >= TrackItemLibrary.PostSets.Count) { problem = "speedpost.dat set not found"; return null; }
                    var (shapeFile, data, tex, size) = TrackItemLibrary.PostSets[setIndex].For(plan.Kind);
                    var kind = plan.Kind == ItemKind.SpeedLimit ? TdbItems.PostKind.Limit : plan.Kind == ItemKind.SpeedWarning ? TdbItems.PostKind.Warning
                        : plan.Kind == ItemKind.SpeedResume ? TdbItems.PostKind.Resume : TdbItems.PostKind.Milepost;
                    var value = plan.Value ?? (kind == TdbItems.PostKind.Milepost ? 0f : ItemSettings.DefaultSpeedLimit);
                    var mph = Program.Simulator?.TRK?.Tr_RouteFile?.MilepostUnitsMetric == false;
                    var angle = (float)(Math.PI / 2) - place.Pose.AY;
                    var ids = new List<int>();
                    var id = TdbItems.NextId(tdb);
                    TdbItems.Add(tdb, TdbItems.SpeedPost(id, place, kind, value, mph, angle), place.NodeId);
                    ids.Add(id);
                    if (plan.PostSpan && ItemSettings.PostSpanDistance > 0)
                        foreach (var other in ParallelPlaces(tdb, catalog, place, ItemSettings.PostSpanDistance))
                        {
                            var oid = TdbItems.NextId(tdb);
                            TdbItems.Add(tdb, TdbItems.SpeedPost(oid, other, kind, value, mph, angle), other.NodeId);
                            ids.Add(oid);
                        }
                    sb.Append("Speedpost (\r\n\t\tUiD ( 1 )\r\n");
                    sb.Append("\t\tSpeed_Digit_Tex ( ").Append(Quote(tex)).Append(" )\r\n");
                    var faces = data == null || data.Length == 0 ? new float[] { 1, 0, 0, 0, 0 } : data;
                    sb.Append("\t\tSpeed_Sign_Shape ( ").Append(string.Join(" ", faces.Select(N))).Append(" )\r\n");
                    sb.Append("\t\tSpeed_Text_Size ( ").Append(size).Append(" )\r\n");
                    foreach (var x in ids) sb.Append("\t\tTrItemId ( 0 ").Append(x).Append(" )\r\n");
                    file = shapeFile;
                    Common(true);
                    sb.Append("\t)");
                    return sb.ToString();
                }
                case ItemKind.LevelCrossing:
                {
                    var tid = TdbItems.NextId(tdb);
                    TdbItems.Add(tdb, TdbItems.LevelCrossing(tid, place), place.NodeId);
                    int? rid = null;
                    var roadHit = rdb == null ? null : TrackSearch.Nearest(rdb, catalog, place.Pose, Math.Max(ItemSettings.SnapDistance, 10f));
                    if (roadHit != null)
                    {
                        rid = TdbItems.NextId(rdb);
                        TdbItems.Add(rdb, TdbItems.LevelCrossing(rid.Value, new NodePlace { NodeId = roadHit.Value.Path.Node.Id, Along = roadHit.Value.Along, Pose = roadHit.Value.Pose }), roadHit.Value.Path.Node.Id);
                    }
                    else
                        Trace.TraceWarning("ORE level crossing: no road line within 10 m of the track item; the crossing has a track item only");
                    sb.Append("LevelCr (\r\n\t\tUiD ( 1 )\r\n\t\tLevelCrParameters ( 30 50 )\r\n\t\tCrashProbability ( 0 )\r\n\t\tLevelCrData ( 00000000 1 )\r\n\t\tLevelCrTiming ( 60 60 60 )\r\n");
                    sb.Append("\t\tTrItemId ( 0 ").Append(tid).Append(" )\r\n");
                    if (rid != null) sb.Append("\t\tTrItemId ( 1 ").Append(rid.Value).Append(" )\r\n");
                    Common(true);
                    sb.Append("\t\tStaticDetailLevel ( 0 )\r\n\t)");
                    return sb.ToString();
                }
                case ItemKind.Pickup:
                {
                    var id = TdbItems.NextId(tdb);
                    var type = e.Extra.TryGetValue("PickupType", out var pt) ? pt.Split(' ')[0] : "5";
                    TdbItems.Add(tdb, TdbItems.Pickup(id, place, uint.TryParse(type, out var u) ? u : 5u), place.NodeId);
                    sb.Append("Pickup (\r\n\t\tUiD ( 1 )\r\n\t\tSpeedRange ( 0 10 )\r\n\t\tPickupType ( ").Append(type).Append(" 0 )\r\n\t\tPickupAnimData ( 1 0 )\r\n\t\tPickupCapacity ( 0 0 )\r\n");
                    sb.Append("\t\tTrItemId ( 0 ").Append(id).Append(" )\r\n\t\tCollideFlags ( 0 )\r\n");
                    Common(true);
                    sb.Append("\t\tStaticDetailLevel ( 0 )\r\n\t)");
                    return sb.ToString();
                }
                case ItemKind.Hazard:
                {
                    var id = TdbItems.NextId(tdb);
                    TdbItems.Add(tdb, TdbItems.Hazard(id, place), place.NodeId);
                    sb.Append("Hazard (\r\n\t\tUiD ( 1 )\r\n\t\tTrItemId ( 0 ").Append(id).Append(" )\r\n");
                    Common(true);
                    sb.Append("\t\tStaticDetailLevel ( 0 )\r\n\t)");
                    return sb.ToString();
                }
                case ItemKind.SoundRegion:
                {
                    var id = TdbItems.NextId(tdb);
                    TdbItems.Add(tdb, TdbItems.SoundRegion(id, place, 0, -place.Pose.AY), place.NodeId);
                    // For the .ws file: SoundregionRoty, SoundregionTrackType, TrItemId.
                    return string.Format(InvI, "{0}|{1}|{2}", N(-place.Pose.AY), 0, id);
                }
            }
            problem = plan.Kind + " can't be placed";
            return null;
        }

        static string Quote(string s) => (s ?? "").IndexOfAny(new[] { ' ', '(', ')' }) >= 0 ? "\"" + s + "\"" : s ?? "";

        /// <summary>The TrSignalItems of a new signal: one per enabled SIGNAL_HEAD (non-optional, or optional with Default).
        /// Returns (sub-object index, item id); subObjMask = SignalSubObj (every enabled sub-object). Head 0 (the first
        /// JN_LINK head) is linked to the main route at the first facing junction ahead.</summary>
        internal static List<(int Sub, int Id)> MakeSignalHeads(TdbModel tdb, TsectionCatalog catalog, MstsSignalShape shape, NodePlace place, bool forward, bool primaryOnly, out uint subObjMask,
            List<(int Junction, int Route)> links = null)
        {
            var units = new List<(int, int)>();
            subObjMask = 0;
            var subs = shape.SignalSubObjs;
            uint Plates(bool back)
            {
                uint f = 0;
                for (var i = 0; i < subs.Count; i++)
                {
                    var s = subs[i];
                    if (s.Optional && !s.Default) continue;
                    if (s.BackFacing != back) continue;
                    var t = s.SignalSubType;
                    if (t == 4) f |= 0x10; else if (t == 5) f |= 0x20; else if (t >= 6 && t <= 9) f |= (uint)(0x40 << (t - 6));
                }
                return f;
            }
            var headIndex = 0;
            var ids = new List<int>();
            for (var i = 0; i < subs.Count; i++)
            {
                var s = subs[i];
                if (s.Optional && !s.Default) continue;
                if (s.SignalSubType == 1 && primaryOnly && headIndex > 0 && s.JunctionLink) continue;
                subObjMask |= 1u << i;
                if (s.SignalSubType != 1) continue;
                var flags = Plates(s.BackFacing) | (s.JunctionLink ? 1u : 0u);
                var direction = (s.BackFacing ? 1 : 0) ^ (forward ? 0 : 1);   // 0 = trains in the node direction
                var angle = place.Pose.AY + (direction == 0 ? 0 : (float)Math.PI);
                var id = TdbItems.NextId(tdb);
                TdbItems.Add(tdb, TdbItems.Signal(id, place, flags, direction, angle, s.SignalSubSignalType), place.NodeId);
                units.Add((i, id));
                ids.Add(id);
                headIndex++;
            }
            // Links: the given ones head by head (auto-placement), else head 0 to the main route.
            var jnHeads = units.Where(u => TdbItems.IsJunctionLink(tdb.Items[u.Item2])).ToList();
            if (links != null)
            {
                for (var k = 0; k < jnHeads.Count && k < links.Count; k++)
                    TdbItems.SetSignalLink(tdb.Items[jnHeads[k].Item2], links[k].Junction, links[k].Route);
            }
            else if (jnHeads.Count > 0)
            {
                var item = tdb.Items[jnHeads[0].Item2];
                var dirForward = TdbModel.SignalProtectsForward(item);
                var link = SignalWalk.FirstJunctionMain(tdb, catalog, place.NodeId, place.Along, dirForward, ids);
                if (link != null) TdbItems.SetSignalLink(item, link.Value.Junction, link.Value.Route);
            }
            return units;
        }

        /// <summary>Places on other vector nodes level with a place (within distance, roughly parallel).</summary>
        static List<NodePlace> ParallelPlaces(TdbModel model, TsectionCatalog catalog, NodePlace place, float distance)
        {
            var result = new List<NodePlace>();
            foreach (var node in model.AllNodes)
            {
                if (node.Kind != TdbNodeKind.Vector || node.Id == place.NodeId || node.Sections.Count == 0) continue;
                var first = node.Sections[0].Start;
                if (Math.Abs(first.TileX - place.Pose.TileX) > 2 || Math.Abs(first.TileZ - place.Pose.TileZ) > 2) continue;
                var path = new NodePath(node, catalog);
                path.Project(place.Pose, distance, out var along, out var off);
                if (off > distance) continue;
                var p = path.At(along);
                var turn = Math.Abs(MathHelper.WrapAngle(p.AY - place.Pose.AY));
                if (turn > MathHelper.ToRadians(30) && turn < MathHelper.ToRadians(150)) continue;
                if (along <= 0.01f || along >= path.Length - 0.01f) continue;   // level with the end of a node: not alongside
                result.Add(new NodePlace { NodeId = node.Id, Along = along, Pose = p });
            }
            return result;
        }

        // ------------------------------------------------------------------ deleting

        /// <summary>UI thread: delete the TrItems of deleted item objects. Returns the undo step, or null.</summary>
        internal IEditAction DeleteItemsOf(List<EditorObject> objects)
        {
            var ids = objects.Where(IsItemObject).SelectMany(ItemIdsOf).Distinct().ToList();
            if (ids.Count == 0 || !TdbSession.Ready) return null;
            return TdbSession.EditNow("delete track items", (tdb, rdb) =>
            {
                var n = 0;
                foreach (var (db, id) in ids)
                {
                    var model = db == 1 ? rdb : tdb;
                    if (model != null && model.DeleteItem(id)) n++;
                }
                return n > 0;
            });
        }

        /// <summary>UI thread, Check TDB fix "delete the object": delete .w item objects by tile and UiD (their tiles are read if
        /// not loaded yet), with any of their track items that do exist turned into placeholders. One Undo step. Returns how
        /// many were deleted.</summary>
        public int DeleteObjectsByKey(IEnumerable<PieceKey> keys)
        {
            var objects = new List<EditorObject>();
            lock (Lock)
            {
                foreach (var key in keys.Distinct())
                {
                    var obj = GetTile(key.TileX, key.TileZ).FirstOrDefault(o => !o.Deleted && o.Source != null && !(o.Source is SoundSourceObj)
                        && !(o.Source is SoundRegionObj) && o.Source.UID == (uint)key.UiD && !o.IsTrackLocked);
                    if (obj != null) objects.Add(obj);
                }
            }
            if (objects.Count == 0) return 0;
            SetDeleted(objects, true);
            EditHistory.Done(new DeleteAction(this, objects));
            var itemUndo = DeleteItemsOf(objects);
            if (itemUndo != null)
            {
                EditHistory.Done(itemUndo);
                EditHistory.CombineLast(2, "check: delete " + objects.Count + " object(s)");
            }
            Version++;
            return objects.Count;
        }

        /// <summary>UI thread: rebuild a signal with only its primary head (or all its heads): a new object at the same pose
        /// replaces it, its items become placeholders, one Undo step. False with the reason when it can't.</summary>
        public bool ReplaceSignalHeads(EditorObject obj, bool primaryOnly, out string problem)
        {
            problem = null;
            if (!(obj?.Source is SignalObj)) { problem = "not a signal"; return false; }
            var entry = ORE.PlaceTool.EntryForFile(obj.Source.FileName);
            if (entry == null || TrackItemLibrary.KindOf(entry) != ItemKind.Signal)
            {
                entry = new LibraryEntry { Kind = "Signal", Description = obj.Source.FileName };
                entry.Filenames.Add(obj.Source.FileName);
                entry.Extra["Item"] = ItemKind.Signal.ToString();
            }
            var ids = ItemIdsOf(obj);
            var tdb = TdbSession.Tdb;
            if (ids.Count == 0 || tdb == null || ids[0].Id < 0 || ids[0].Id >= tdb.Items.Count || tdb.Items[ids[0].Id] == null) { problem = "its track items are missing"; return false; }
            var node = TdbItems.NodeOf(tdb, ids[0].Id);
            if (node == null || TdbSession.Catalog == null) { problem = "its track item is on no track node"; return false; }
            var track = new NodePath(node, TdbSession.Catalog).At(TdbModel.ItemDistance(tdb.Items[ids[0].Id]));
            var wp = obj.Source.Position;
            var pose = new PlacePose { TileX = obj.TileX, TileZ = obj.TileZ, P = new Vector3(wp.X, wp.Y, wp.Z), Hpr = HeadingPitchRoll(obj) };
            var request = new PlaceRequest
            {
                Entry = entry,
                Poses = new List<PlacePose> { pose },
                Label = primaryOnly ? "signal: primary head only" : "signal: all heads",
                Item = new ItemPlan
                {
                    Kind = ItemKind.Signal, Entry = entry, PrimaryOnly = primaryOnly, KeepPose = pose, Replace = obj,
                    Flipped = !TdbModel.SignalProtectsForward(tdb.Items[ids[0].Id]),
                    Click = new PlacePose { TileX = track.TileX, TileZ = track.TileZ, P = track.P },
                },
            };
            lock (Lock) PendingPlacements.Add(request);
            return true;
        }

        /// <summary>UI thread: Primary head only (keep head 0 = the first junction head and the non-junction heads) or All
        /// heads (every non-optional or default head of the sigcfg.dat shape). Uses SetSignalSubObjects.</summary>
        public string SetSignalHeads(EditorObject obj, bool primaryOnly)
        {
            if (!(obj?.Source is SignalObj signal)) return "not a signal";
            var shape = TrackItemLibrary.ShapeFor(signal.FileName);
            if (shape == null) return signal.FileName + " is not in sigcfg.dat's SignalShapes";
            var subs = shape.SignalSubObjs;
            var mask = signal.SignalSubObj;
            if (primaryOnly)
            {
                var first = -1;
                for (var i = 0; i < subs.Count && i < 32; i++)
                {
                    if (subs[i].SignalSubType != 1 || !subs[i].JunctionLink || (mask >> i & 1) == 0) continue;
                    if (first < 0) first = i; else mask &= ~(1u << i);
                }
            }
            else
            {
                for (var i = 0; i < subs.Count && i < 32; i++)
                    if (subs[i].SignalSubType == 1 && (!subs[i].Optional || subs[i].Default)) mask |= 1u << i;
            }
            return SetSignalSubObjects(obj, mask, primaryOnly ? "signal: primary head only" : "signal: all heads");
        }

        /// <summary>UI thread: make a signal's sub-objects exactly those in target (SignalSubObj bits):
        /// a head turned on gets a new SignalItem (direction and place from the signal's other heads; a new
        /// junction head is linked to an unused route of the first facing junction), a head turned off becomes a
        /// placeholder item, and every head's plate flags (number / gradient plate, user 1-4) are set again from the
        /// sub-objects that are on, facing the same way. The object stays (its lit heads stay lit; new heads light up after
        /// Ctrl+S). One Undo step. Returns null, or why nothing changed.</summary>
        public string SetSignalSubObjects(EditorObject obj, uint target, string label)
        {
            if (!(obj?.Source is SignalObj signal)) return "not a signal";
            var shape = TrackItemLibrary.ShapeFor(signal.FileName);
            if (shape == null) return signal.FileName + " is not in sigcfg.dat's SignalShapes";
            var tdb = TdbSession.Tdb;
            var catalog = TdbSession.Catalog;
            if (tdb == null || catalog == null || !TdbSession.Ready) return "the track database is still loading";
            var subs = shape.SignalSubObjs;
            var count = Math.Min(subs.Count, 32);
            if (count < 32) target &= (1u << count) - 1;
            if (target == signal.SignalSubObj) return "no change";
            var units = SignalUnitsHelper.Read(signal).ToList();
            var live = units.Where(u => u.Item < tdb.Items.Count && tdb.Items[(int)u.Item] != null && tdb.Items[(int)u.Item].Name.Equals("SignalItem", StringComparison.OrdinalIgnoreCase)).ToList();
            if (live.Count == 0) return "its signal items are missing";
            var removeUnits = units.Where(u => u.Sub >= count || (target >> u.Sub & 1) == 0).ToList();
            var addSubs = Enumerable.Range(0, count).Where(i => subs[i].SignalSubType == 1 && (target >> i & 1) == 1 && !units.Any(u => u.Sub == i)).ToList();
            if (units.Count - removeUnits.Count + addSubs.Count == 0) return "a signal needs at least one head";
            // Where the heads are and which way the signal faces (from an existing front head if there is one).
            var refUnit = live.Any(u => u.Sub < count && !subs[u.Sub].BackFacing) ? live.First(u => u.Sub < count && !subs[u.Sub].BackFacing) : live[0];
            var refBack = refUnit.Sub < count && subs[refUnit.Sub].BackFacing;
            var forward = TdbModel.SignalProtectsForward(tdb.Items[(int)refUnit.Item]) != refBack;
            var node = TdbItems.NodeOf(tdb, (int)refUnit.Item);
            if (node == null && addSubs.Count > 0) return "its signal item is on no track node";
            uint Plates(bool back)
            {
                uint f = 0;
                for (var i = 0; i < count; i++)
                {
                    if ((target >> i & 1) == 0 || subs[i].BackFacing != back) continue;
                    var k = subs[i].SignalSubType;
                    if (k == 4) f |= 0x10; else if (k == 5) f |= 0x20; else if (k >= 6 && k <= 9) f |= (uint)(0x40 << (k - 6));
                }
                return f;
            }
            var before = ObjectState.Capture(signal);
            var finalUnits = units.Except(removeUnits).ToList();
            var undo = TdbSession.EditNow(label, (t, r) =>
            {
                foreach (var u in removeUnits) if (u.Item < t.Items.Count) t.DeleteItem((int)u.Item);
                if (addSubs.Count > 0)
                {
                    var along = TdbModel.ItemDistance(t.Items[(int)refUnit.Item]);
                    var path = new NodePath(node, catalog);
                    var place = new NodePlace { NodeId = node.Id, Along = along, Pose = path.At(MathHelper.Clamp(along, 0, path.Length)) };
                    var keep = finalUnits.Select(u => (int)u.Item).ToList();
                    var used = keep.Select(id => TdbItems.SignalLink(t.Items[id])).Where(l => l.HasValue).Select(l => l.Value).ToList();
                    var first = SignalWalk.FirstJunctionMain(t, catalog, node.Id, along, forward, live.Select(u => (int)u.Item).ToList());
                    var free = new List<(int, int)>();
                    if (first.HasValue && t.Node(first.Value.Junction) is TdbNode j)
                    {
                        // Main route first, then the others.
                        var routes = Enumerable.Range(0, Math.Max(0, j.Pins.Count - 1)).OrderBy(k => k == first.Value.Route ? 0 : 1);
                        foreach (var k in routes)
                            if (!used.Contains((first.Value.Junction, k))) free.Add((first.Value.Junction, k));
                    }
                    foreach (var i in addSubs)
                    {
                        var sub = subs[i];
                        var direction = (sub.BackFacing ? 1 : 0) ^ (forward ? 0 : 1);
                        var angle = place.Pose.AY + (direction == 0 ? 0 : (float)Math.PI);
                        var id = TdbItems.NextId(t);
                        TdbItems.Add(t, TdbItems.Signal(id, place, 0, direction, angle, sub.SignalSubSignalType), place.NodeId);
                        if (sub.JunctionLink && free.Count > 0) { var l = free[0]; free.RemoveAt(0); TdbItems.SetSignalLink(t.Items[id], l.Item1, l.Item2); }
                        finalUnits.Add((i, (uint)id));
                    }
                }
                // Plate flags and the junction-link bit of every head, from what is on now.
                foreach (var u in finalUnits)
                {
                    if (u.Sub >= count || u.Item >= t.Items.Count || t.Items[(int)u.Item] == null) continue;
                    var flagsValue = t.Items[(int)u.Item].Block("TrSignalType")?.Values.FirstOrDefault();
                    if (flagsValue != null) flagsValue.Raw = (Plates(subs[u.Sub].BackFacing) | (subs[u.Sub].JunctionLink ? 1u : 0u)).ToString("x8", InvI);
                }
                t.Dirty = true;
                return true;
            });
            if (undo == null) return "the track database did not change";
            lock (Lock)
            {
                finalUnits.Sort((a, b) => a.Sub.CompareTo(b.Sub));
                signal.SignalSubObj = target;
                SignalUnitsHelper.Write(signal, finalUnits.ToArray());
                Commit(obj, before);
            }
            EditHistory.Done(new RaiseAction(this, new List<EditorObject> { obj }, new List<ObjectState> { before }, new List<ObjectState> { ObjectState.Capture(signal) }, label));
            EditHistory.Done(undo);
            EditHistory.CombineLast(2, label);
            return null;
        }

        /// <summary>UI thread, after a replacing placement: delete the old object and its items (joined to the placement).</summary>
        void FinishReplace(PlaceRequest request, int stepsSoFar)
        {
            var old = request.Item?.Replace;
            if (old == null || old.Deleted) return;
            var list = new List<EditorObject> { old };
            SetDeleted(list, true);
            EditHistory.Done(new DeleteAction(this, list));
            var steps = stepsSoFar + 1;
            var u = DeleteItemsOf(list);
            if (u != null) { EditHistory.Done(u); steps++; }
            EditHistory.CombineLast(steps, request.Label);
        }

        // ------------------------------------------------------------------ sliding along the track

        /// <summary>A planned item move (UI thread, under Lock).</summary>
        struct ItemMove { public int Db, Id; public NodePlace Place; }

        /// <summary>UI thread, under Lock: an item object being moved to target slides along its node instead; target is
        /// replaced by the point at the same offset from the track, headingDelta = how much the track turned (degrees).</summary>
        bool SlideItemObject(EditorObject obj, ref Vector3 target, out float headingDelta, List<ItemMove> moves)
        {
            headingDelta = 0;
            var catalog = TdbSession.Catalog;
            if (catalog == null || !TdbSession.Ready) return false;
            var ids = ItemIdsOf(obj);
            if (ids.Count == 0) return false;
            var (db, primary) = ids[0];
            var model = ModelOf(db);
            if (model == null || primary < 0 || primary >= model.Items.Count || model.Items[primary] == null) return false;
            var node = TdbItems.NodeOf(model, primary);
            if (node == null) return false;
            var path = new NodePath(node, catalog);
            var oldAlong = TdbModel.ItemDistance(model.Items[primary]);
            var oldTrack = path.At(oldAlong);
            var p = obj.Source.Position;
            var rel = new Vector3((obj.TileX - oldTrack.TileX) * 2048f + p.X - oldTrack.P.X, p.Y - oldTrack.P.Y, (obj.TileZ - oldTrack.TileZ) * 2048f + p.Z - oldTrack.P.Z);
            var rightOld = new Vector3((float)Math.Cos(oldTrack.AY), 0, -(float)Math.Sin(oldTrack.AY));
            var forwardOld = new Vector3((float)Math.Sin(oldTrack.AY), 0, (float)Math.Cos(oldTrack.AY));
            var lateral = Vector3.Dot(rel, rightOld);
            var ahead = Vector3.Dot(rel, forwardOld);
            path.Project(PoseOf(obj.TileX, obj.TileZ, target), 200f, out var newAlongRaw, out var off);
            if (off > 200f) return false;
            // The object's own offset along the track (a platform's centre) is kept.
            var newAlongObj = MathHelper.Clamp(newAlongRaw, 0, path.Length);
            var delta = newAlongObj - (oldAlong + ahead);
            var newTrack = path.At(MathHelper.Clamp(oldAlong + delta, 0, path.Length));
            var rightNew = new Vector3((float)Math.Cos(newTrack.AY), 0, -(float)Math.Sin(newTrack.AY));
            var forwardNew = new Vector3((float)Math.Sin(newTrack.AY), 0, (float)Math.Cos(newTrack.AY));
            var world = newTrack.P + rightNew * lateral + forwardNew * ahead;
            target = new Vector3(
                (float)Math.Round((newTrack.TileX - obj.TileX) * 2048f + world.X, 3),
                (float)Math.Round(newTrack.P.Y + rel.Y, 3),
                (float)Math.Round((newTrack.TileZ - obj.TileZ) * 2048f + world.Z, 3));
            headingDelta = MathHelper.ToDegrees(MathHelper.WrapAngle(newTrack.AY - oldTrack.AY));
            foreach (var (idb, id) in ids)
            {
                var m = ModelOf(idb);
                if (m == null || id < 0 || id >= m.Items.Count || m.Items[id] == null) continue;
                var n = TdbItems.NodeOf(m, id);
                if (n == null) continue;
                var np = n == node ? path : new NodePath(n, catalog);
                var a = MathHelper.Clamp(TdbModel.ItemDistance(m.Items[id]) + delta, 0, np.Length);
                moves.Add(new ItemMove { Db = idb, Id = id, Place = new NodePlace { NodeId = n.Id, Along = a, Pose = np.At(a) } });
            }
            return true;
        }

        /// <summary>UI thread: an item object was put at a new position by other means than dragging (typed in F2, pasted):
        /// its items slide along their node by as much as the object moved along the track centre line (they never leave
        /// it). Undo step or null.</summary>
        internal IEditAction FollowItems(EditorObject obj, Vector3 oldPosition)
        {
            var catalog = TdbSession.Catalog;
            if (catalog == null || !TdbSession.Ready || !SlidesWithObject(obj) || obj.IsSound) return null;
            var p = obj.Source.Position;
            var ids = ItemIdsOf(obj);
            var (db, primary) = ids[0];
            var model = ModelOf(db);
            if (model == null || primary < 0 || primary >= model.Items.Count || model.Items[primary] == null) return null;
            var node = TdbItems.NodeOf(model, primary);
            if (node == null) return null;
            var path = new NodePath(node, catalog);
            path.Project(PoseOf(obj.TileX, obj.TileZ, oldPosition), 200f, out var oldAlong, out var oldOff);
            path.Project(PoseOf(obj.TileX, obj.TileZ, new Vector3(p.X, p.Y, p.Z)), 200f, out var newAlong, out var newOff);
            if (oldOff > 200f || newOff > 200f) return null;
            var delta = newAlong - oldAlong;
            if (Math.Abs(delta) < 0.001f) return null;
            var moves = new List<ItemMove>();
            foreach (var (idb, id) in ids)
            {
                var m = ModelOf(idb);
                if (m == null || id < 0 || id >= m.Items.Count || m.Items[id] == null) continue;
                var n = TdbItems.NodeOf(m, id);
                if (n == null) continue;
                var np = n == node ? path : new NodePath(n, catalog);
                var a = MathHelper.Clamp(TdbModel.ItemDistance(m.Items[id]) + delta, 0, np.Length);
                moves.Add(new ItemMove { Db = idb, Id = id, Place = new NodePlace { NodeId = n.Id, Along = a, Pose = np.At(a) } });
            }
            return ApplyItemMoves(moves, obj.Source is SignalObj ? new List<EditorObject> { obj } : new List<EditorObject>());
        }

        /// <summary>UI thread: apply planned item moves (with head 0 re-linked for moved signals). Undo step or null.</summary>
        static IEditAction ApplyItemMoves(List<ItemMove> moves, List<EditorObject> signals)
        {
            if (moves.Count == 0) return null;
            return TdbSession.EditNow("move track items", (tdb, rdb) =>
            {
                foreach (var m in moves)
                {
                    var model = m.Db == 1 ? rdb : tdb;
                    if (model != null) TdbItems.MoveTo(model, m.Id, m.Place);
                }
                foreach (var s in signals) RelinkHead0(tdb, s);
                return true;
            });
        }

        /// <summary>Head 0 (first JN_LINK head) of a signal object linked to the main route at the first facing junction.</summary>
        internal static void RelinkHead0(TdbModel tdb, EditorObject signal)
        {
            var catalog = TdbSession.Catalog;
            if (tdb == null || catalog == null) return;
            var ids = ItemIdsOf(signal).Where(i => i.Db == 0 && i.Id >= 0 && i.Id < tdb.Items.Count && tdb.Items[i.Id] != null).Select(i => i.Id).ToList();
            var head = ids.FirstOrDefault(id => TdbItems.IsJunctionLink(tdb.Items[id]));
            if (!ids.Contains(head) || !TdbItems.IsJunctionLink(tdb.Items[head])) return;
            var node = TdbItems.NodeOf(tdb, head);
            if (node == null) return;
            var item = tdb.Items[head];
            var link = SignalWalk.FirstJunctionMain(tdb, catalog, node.Id, TdbModel.ItemDistance(item), TdbModel.SignalProtectsForward(item), ids);
            TdbItems.SetSignalLink(item, link?.Junction, link?.Route ?? 0);
        }

        // ------------------------------------------------------------------ move gizmo: along the track only

        int ItemAxisVersion = -1, ItemAxisTdbVersion = -1;
        Vector3? ItemAxisMsts;

        /// <summary>Updater thread: when every movable selected object is a track item, the one direction they may move in
        /// (along the track at the first item, MSTS coordinates); null otherwise.</summary>
        Vector3? ItemGizmoAxis()
        {
            if (ItemAxisVersion == Version && ItemAxisTdbVersion == TdbSession.Version) return ItemAxisMsts;
            ItemAxisVersion = Version;
            ItemAxisTdbVersion = TdbSession.Version;
            ItemAxisMsts = null;
            List<EditorObject> movable;
            lock (Lock) movable = Selected.Where(Movable).ToList();
            if (movable.Count == 0 || !movable.All(o => SlidesNow(o)) || !TdbSession.Ready || TdbSession.Catalog == null) return null;
            try
            {
                var (db, id) = GrabbedItem(movable[0]);
                var model = ModelOf(db);
                if (model == null || id < 0 || id >= model.Items.Count || model.Items[id] == null) return null;
                var node = TdbItems.NodeOf(model, id);
                if (node == null) return null;
                var p = new NodePath(node, TdbSession.Catalog).At(TdbModel.ItemDistance(model.Items[id]));
                ItemAxisMsts = new Vector3((float)Math.Sin(p.AY), 0, (float)Math.Cos(p.AY));
            }
            catch (Exception) { ItemAxisMsts = null; }
            return ItemAxisMsts;
        }

        // ------------------------------------------------------------------ Ctrl+F: flipped, shifted, both, original

        /// <summary>Updater thread: P4 keys on the selection.</summary>
        void HandleItemKeys()
        {
            if (ORE.EditorKeys.Pressed("ItemFlipCycle"))
                lock (Lock) PendingUiActions.Add(CycleFlipShift);
        }

        /// <summary>UI thread: next step of the Ctrl+F cycle for every selected signal / speed post (one undo step).</summary>
        void CycleFlipShift()
        {
            List<EditorObject> objects;
            lock (Lock) objects = Selected.Where(o => Movable(o) && IsLinesideObject(o)).ToList();
            if (objects.Count == 0)
            {
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Ctrl+F flips and shifts signals, speed posts and mile posts: select one first");
                return;
            }
            var catalog = TdbSession.Catalog;
            var befores = new List<ObjectState>();
            var afters = new List<ObjectState>();
            var flipItems = new List<(int Id, bool Post)>();
            var steps = new List<string>();
            lock (Lock)
            {
                foreach (var obj in objects)
                {
                    var key = (obj.TileX, obj.TileZ, obj.Source.UID);
                    FlipSteps.TryGetValue(key, out var step);
                    var next = (step + 1) % 4;
                    FlipSteps[key] = next;
                    var shift = next == 2 || next == 0;
                    var w = obj.Source;
                    var before = ObjectState.Capture(w);
                    var hpr = HeadingPitchRoll(obj);
                    hpr.X = Wrap360(hpr.X + 180f);
                    if (shift && catalog != null)
                    {
                        var ids = ItemIdsOf(obj);
                        var model = TdbSession.Tdb;
                        var id = ids.Count > 0 ? ids[0].Id : -1;
                        var node = model != null && id >= 0 && id < model.Items.Count && model.Items[id] != null ? TdbItems.NodeOf(model, id) : null;
                        if (node != null)
                        {
                            // The shape's actual offset from the centre line, measured square to the track at the
                            // point nearest the shape (it may stand away from its item since shapes move freely).
                            var path = new NodePath(node, catalog);
                            path.Project(PoseOf(obj.TileX, obj.TileZ, new Vector3(w.Position.X, w.Position.Y, w.Position.Z)), 200f, out var nearAlong, out var nearOff);
                            var t = path.At(nearOff <= 200f ? MathHelper.Clamp(nearAlong, 0, path.Length) : TdbModel.ItemDistance(model.Items[id]));
                            var right = new Vector3((float)Math.Cos(t.AY), 0, -(float)Math.Sin(t.AY));
                            var rel = new Vector3((obj.TileX - t.TileX) * 2048f + w.Position.X - t.P.X, 0, (obj.TileZ - t.TileZ) * 2048f + w.Position.Z - t.P.Z);
                            var lateral = Vector3.Dot(rel, right);
                            w.Position.X = (float)Math.Round(w.Position.X - 2 * lateral * right.X, 3);
                            w.Position.Z = (float)Math.Round(w.Position.Z - 2 * lateral * right.Z, 3);
                        }
                    }
                    w.Matrix3x3 = null;
                    w.QDirection = QDirectionOf(hpr);
                    befores.Add(before);
                    afters.Add(ObjectState.Capture(w));
                    Commit(obj, before);
                    flipItems.AddRange(ItemIdsOf(obj).Where(i => i.Db == 0).Select(i => (i.Id, obj.Source is SpeedPostObj)));
                    steps.Add(next == 1 ? "flipped" : next == 2 ? "shifted" : next == 3 ? "shifted and flipped" : "original");
                }
            }
            EditHistory.Done(new RaiseAction(this, objects, befores, afters, "flip / shift"));
            var undo = TdbSession.EditNow("flip track items", (tdb, rdb) =>
            {
                foreach (var (id, post) in flipItems)
                {
                    if (tdb == null || id < 0 || id >= tdb.Items.Count || tdb.Items[id] == null) continue;
                    if (post) TdbItems.FlipPost(tdb.Items[id]); else TdbModel.FlipSignalDirection(tdb.Items[id]);
                    tdb.Items[id].Block("TrSignalDirs")?.Let(b => tdb.Items[id].Items.Remove(b));
                }
                foreach (var obj in objects.Where(o => o.Source is SignalObj)) RelinkHead0(tdb, obj);
                tdb.Dirty = true;
                return true;
            });
            if (undo != null)
            {
                EditHistory.Done(undo);
                EditHistory.CombineLast(2, "flip / shift");
            }
            Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Ctrl+F: " + string.Join(", ", steps.Distinct()));
        }
    }

    static class LetExtension
    {
        public static void Let<T>(this T value, Action<T> action) where T : class { if (value != null) action(value); }
    }
}
