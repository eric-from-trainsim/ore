// ORE - Other Route Editor
// File: TrackDb/TdbItems.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-19 19:40 UTC  Created (P4). Track items in a TdbModel: new item blocks in the MSTS layout,
//                         adding them to a vector node (TrItemRefs kept in distance order), sliding them
//                         along a node, signal links (TrSignalDirs) and the speed post angle. Item ids are always new
//                         (Items.Count); deleting keeps ids (TdbModel.DeleteItem).
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;

namespace ORE.TrackDb
{
    /// <summary>A place on a vector node: node id, distance from its start, and the point (heading in the node's direction).</summary>
    public struct NodePlace
    {
        public int NodeId;
        public float Along;
        public TrackPose Pose;
    }

    public static class TdbItems
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        static StfValue V(string raw) => new StfValue(raw) { Lead = " " };
        static StfValue V(int value) => V(value.ToString(Inv));
        static StfValue V(float value) => V(TdbModel.Num(value));
        static StfValue Q(string text) => V("\"" + (text ?? "").Replace("\"", "'") + "\"");
        static StfBlock B(string name, params StfItem[] items)
        {
            var b = new StfBlock(name);
            b.Items.AddRange(items);
            return b;
        }

        static string Hex(uint value) => value.ToString("x8", Inv);

        /// <summary>The common head of an item: TrItemId, TrItemSData, TrItemRData (and TrItemPData when asked).</summary>
        static StfBlock Head(string name, int id, NodePlace place, uint sData2, bool pData = false)
        {
            var p = place.Pose;
            var b = B(name, B("TrItemId", V(id)), B("TrItemSData", V(place.Along), V(Hex(sData2))));
            if (pData)
                b.Items.Add(B("TrItemPData", V(p.P.X), V(p.P.Z), V(p.TileX), V(p.TileZ)));
            b.Items.Add(B("TrItemRData", V(p.P.X), V(p.P.Y), V(p.P.Z), V(p.TileX), V(p.TileZ)));
            return b;
        }

        /// <summary>Wrap an angle to 0..2 pi.</summary>
        public static float Wrap2Pi(float a)
        {
            var t = (float)(Math.PI * 2);
            a %= t;
            if (a < 0) a += t;
            return a;
        }

        public static StfBlock Platform(int id, NodePlace place, int otherId, bool isStart, string name, string station, int waitSeconds, int passengers)
        {
            var b = Head("PlatformItem", id, place, 2);
            b.Items.Add(B("PlatformTrItemData", V(Hex(isStart ? 0u : 0xFFFF0000u)), V(otherId)));
            b.Items.Add(B("PlatformName", Q(name)));
            b.Items.Add(B("Station", Q(station)));
            b.Items.Add(B("PlatformMinWaitingTime", V(waitSeconds)));
            b.Items.Add(B("PlatformNumPassengersWaiting", V(passengers)));
            return b;
        }

        public static StfBlock Siding(int id, NodePlace place, int otherId, bool isStart, string name)
        {
            var b = Head("SidingItem", id, place, 2);
            b.Items.Add(B("SidingTrItemData", V(Hex(isStart ? 0u : 0xFFFF0000u)), V(otherId)));
            b.Items.Add(B("SidingName", Q(name)));
            return b;
        }

        public static StfBlock CarSpawner(int id, NodePlace place) => Head("CarSpawnerItem", id, place, 1);

        /// <summary>A signal head. flags = TrSignalType first value (bit 0 = JN_LINK, plate bits), direction 1 = facing
        /// the node's direction, angle in radians.</summary>
        public static StfBlock Signal(int id, NodePlace place, uint flags, int direction, float angle, string signalType)
        {
            var b = Head("SignalItem", id, place, 2);
            b.Items.Add(B("TrSignalType", V(Hex(flags)), V(direction), V(Wrap2Pi(angle)), V(signalType ?? "")));
            return b;
        }

        public enum PostKind { Limit, Warning, Resume, Milepost }

        /// <summary>SpeedpostTrItemData: flags (bit 0 warning, 1 limit, both = resume, none = mile post; 4 show number,
        /// 7 passenger+freight, 8 mph), the value (not for resume), then the angle.</summary>
        public static StfBlock SpeedPost(int id, NodePlace place, PostKind kind, float value, bool mph, float angle)
        {
            var b = Head("SpeedPostItem", id, place, 6, pData: true);
            uint flags = kind == PostKind.Limit ? 0x2u : kind == PostKind.Warning ? 0x1u : kind == PostKind.Resume ? 0x3u : 0u;
            if (kind != PostKind.Milepost) flags |= 0x80u;   // passenger and freight
            if (mph) flags |= 0x100u;
            var data = B("SpeedpostTrItemData", V(flags.ToString(Inv)));
            if (kind != PostKind.Resume) data.Items.Add(V(value));
            data.Items.Add(V(Wrap2Pi(angle)));
            b.Items.Add(data);
            return b;
        }

        public static StfBlock LevelCrossing(int id, NodePlace place) => Head("LevelCrItem", id, place, 6);

        public static StfBlock Hazard(int id, NodePlace place) => Head("HazzardItem", id, place, 6);

        public static StfBlock Pickup(int id, NodePlace place, uint pickupType)
        {
            var b = Head("PickupItem", id, place, 6);
            b.Items.Add(B("PickupTrItemData", V(0), V(Hex(pickupType))));
            return b;
        }

        public static StfBlock SoundRegion(int id, NodePlace place, int trackType, float angle)
        {
            var b = Head("SoundRegionItem", id, place, 6);
            b.Items.Add(B("TrItemSRData", V(0), V(trackType), V(Wrap2Pi(angle))));
            return b;
        }

        // ---------------------------------------------------------------- adding and moving

        /// <summary>The next free item id (always appended, so no other id changes).</summary>
        public static int NextId(TdbModel model) => model.Items.Count;

        /// <summary>Add an item made with its id = NextId(model) and reference it from its node. Returns the id.</summary>
        public static int Add(TdbModel model, StfBlock item, int nodeId)
        {
            var id = TdbModel.ItemId(item);
            if (id != model.Items.Count) throw new InvalidOperationException("item id " + id + " is not the next free id " + model.Items.Count);
            model.Items.Add(item);
            var node = model.Node(nodeId);
            if (node != null && node.Kind == TdbNodeKind.Vector)
            {
                node.ItemRefs.Add(id);
                SortRefs(model, node);
            }
            model.Dirty = true;
            return id;
        }

        public static void SortRefs(TdbModel model, TdbNode node)
        {
            var sorted = node.ItemRefs.Distinct().OrderBy(r => r >= 0 && r < model.Items.Count ? TdbModel.ItemDistance(model.Items[r]) : 0).ToList();
            node.ItemRefs.Clear();
            node.ItemRefs.AddRange(sorted);
            node.MarkChanged();
        }

        /// <summary>The vector node that references an item, or null.</summary>
        public static TdbNode NodeOf(TdbModel model, int itemId) =>
            model.AllNodes.FirstOrDefault(n => n.Kind == TdbNodeKind.Vector && n.ItemRefs.Contains(itemId));

        /// <summary>Put an item at a new place (maybe on another node): TrItemSData distance, TrItemRData / PData point.</summary>
        public static void MoveTo(TdbModel model, int itemId, NodePlace place)
        {
            if (itemId < 0 || itemId >= model.Items.Count || model.Items[itemId] == null) return;
            var item = model.Items[itemId];
            TdbModel.SetItemDistance(item, place.Along);
            TdbModel.SetItemPosition(item, place.Pose);
            var pd = item.Block("TrItemPData")?.Values.ToList();
            if (pd != null && pd.Count >= 4)
            {
                pd[0].Raw = TdbModel.Num(place.Pose.P.X); pd[1].Raw = TdbModel.Num(place.Pose.P.Z);
                pd[2].Raw = place.Pose.TileX.ToString(Inv); pd[3].Raw = place.Pose.TileZ.ToString(Inv);
            }
            var old = NodeOf(model, itemId);
            var target = model.Node(place.NodeId);
            if (old != null && old != target)
            {
                old.ItemRefs.Remove(itemId);
                old.MarkChanged();
            }
            if (target != null && target.Kind == TdbNodeKind.Vector)
            {
                if (!target.ItemRefs.Contains(itemId)) target.ItemRefs.Add(itemId);
                SortRefs(model, target);
            }
            model.Dirty = true;
        }

        // ---------------------------------------------------------------- values

        public static string Text(StfBlock item, string block)
        {
            var v = item?.Block(block)?.Values.FirstOrDefault()?.Raw;
            return v == null ? "" : v.Trim('"');
        }

        public static void SetText(StfBlock item, string block, string value, bool quoted)
        {
            var b = item?.Block(block);
            if (b == null) { b = new StfBlock(block); item.Items.Add(b); }
            var values = b.Values.ToList();
            var raw = quoted ? "\"" + (value ?? "").Replace("\"", "'") + "\"" : value;
            if (values.Count == 0) b.Items.Add(V(raw)); else values[0].Raw = raw;
        }

        /// <summary>The value of a speed post (limit or mile post number), NaN when it has none.</summary>
        public static float PostValue(StfBlock item)
        {
            var v = item?.Block("SpeedpostTrItemData")?.Values.Select(x => x.Raw).ToList();
            if (v == null || v.Count < 3) return float.NaN;
            return float.TryParse(v[1], NumberStyles.Float, Inv, out var f) ? f : float.NaN;
        }

        public static void SetPostValue(StfBlock item, float value)
        {
            var v = item?.Block("SpeedpostTrItemData")?.Values.ToList();
            if (v == null || v.Count < 3) return;
            v[1].Raw = TdbModel.Num(value);
        }

        /// <summary>Turn a speed post item's angle half round (Flip).</summary>
        public static void FlipPost(StfBlock item)
        {
            var v = item?.Block("SpeedpostTrItemData")?.Values.ToList();
            if (v == null || v.Count < 2) return;
            var last = v[v.Count - 1];
            if (float.TryParse(last.Raw, NumberStyles.Float, Inv, out var a))
                last.Raw = TdbModel.Num(Wrap2Pi(a + (float)Math.PI));
        }

        public static bool IsJunctionLink(StfBlock item)
        {
            var v = item?.Block("TrSignalType")?.Values.FirstOrDefault()?.Raw;
            return v != null && uint.TryParse(v, NumberStyles.HexNumber, Inv, out var f) && (f & 1) != 0;
        }

        public static string SignalType(StfBlock item)
        {
            var v = item?.Block("TrSignalType")?.Values.Skip(3).FirstOrDefault()?.Raw;
            return v?.Trim('"') ?? "";
        }

        /// <summary>The (junction, route) a signal head links to, or null.</summary>
        public static (int Junction, int Route)? SignalLink(StfBlock item)
        {
            var dir = item?.Block("TrSignalDirs")?.BlocksNamed("TrSignalDir").FirstOrDefault();
            var v = dir?.Values.Select(x => x.Raw).ToList();
            if (v == null || v.Count < 3) return null;
            if (!int.TryParse(v[0], NumberStyles.Integer, Inv, out var j) || !int.TryParse(v[2], NumberStyles.Integer, Inv, out var r)) return null;
            return (j, r);
        }

        /// <summary>Link a head to a junction's route (TrSignalDir ( junction 1 route 0 )); null junction unlinks.</summary>
        public static void SetSignalLink(StfBlock item, int? junction, int route)
        {
            var old = item.Block("TrSignalDirs");
            if (old != null) item.Items.Remove(old);
            if (junction == null) return;
            item.Items.Add(B("TrSignalDirs", V(1), B("TrSignalDir", V(junction.Value), V(1), V(route), V(0))));
        }
    }
}
