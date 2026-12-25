// ORE - Other Route Editor
// File: TrackDb/ItemFlags.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-23 02:03 UTC  Created (user, 12-23: "the multiple TrItem flags are still there", "trItems should be clickable to delete
//                         or obtain properties"). ItemFlags: the item flags of ORE's working track database (a crossover pair
//                         is one flag) and an item's details. CrossoverCleaner: takes out crossover items that no longer
//                         mark a crossing after a rebuild.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;
using ORE.Formats;

namespace ORE.TrackDb
{
    /// <summary>One flag in the 3D view: an item of the .tdb, or both items of a crossing.</summary>
    public sealed class ItemFlag
    {
        public string Kind;
        public List<int> Ids = new List<int>();
        public TrackPose Pose;
        public bool IsCrossover => Kind.Equals("CrossoverItem", StringComparison.OrdinalIgnoreCase);
        public bool Same(ItemFlag other) => other != null && Ids.Count > 0 && Ids.SequenceEqual(other.Ids);
        public string Label => "TR:" + string.Join("/", Ids.Select(i => i.ToString(CultureInfo.InvariantCulture)));
    }

    public static class ItemFlags
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static StfBlock ItemOf(TdbModel model, int id) => model != null && id >= 0 && id < model.Items.Count ? model.Items[id] : null;
        public static bool IsEmpty(StfBlock item) => item == null || item.Name.Equals("EmptyItem", StringComparison.OrdinalIgnoreCase);
        public static bool IsCrossover(StfBlock item) => item != null && item.Name.Equals("CrossoverItem", StringComparison.OrdinalIgnoreCase);

        /// <summary>The other item of a crossover pair, a platform or a siding; -1 when none is named.</summary>
        public static int PartnerOf(StfBlock item)
        {
            var values = (item?.Block("CrossoverTrItemData") ?? item?.Block("PlatformTrItemData") ?? item?.Block("SidingTrItemData"))?.Values.ToList();
            var index = IsCrossover(item) ? 0 : 1;
            return values != null && values.Count > index && int.TryParse(values[index].Raw, NumberStyles.Integer, Inv, out var id) ? id : -1;
        }

        /// <summary>Every item with a place. The two items of a crossing at one place make one flag.</summary>
        public static List<ItemFlag> Of(TdbModel model)
        {
            var flags = new List<ItemFlag>();
            for (var id = 0; id < model.Items.Count; id++)
            {
                var item = model.Items[id];
                if (IsEmpty(item) || !TdbModel.ItemPosition(item, out var pose)) continue;
                var flag = new ItemFlag { Kind = item.Name, Pose = pose };
                flag.Ids.Add(id);
                if (IsCrossover(item))
                {
                    var other = PartnerOf(item);
                    var partner = other == id ? null : ItemOf(model, other);
                    if (IsCrossover(partner) && PartnerOf(partner) == id && TdbModel.ItemPosition(partner, out var at) && TrackGeometry.Distance(at, pose) < 1)
                    {
                        if (other < id) continue;
                        flag.Ids.Add(other);
                    }
                }
                flags.Add(flag);
            }
            return flags;
        }

        public static string KindName(string blockName)
        {
            switch ((blockName ?? "").ToLowerInvariant())
            {
                case "crossoveritem": return "Crossover";
                case "platformitem": return "Platform end";
                case "sidingitem": return "Siding end";
                case "speedpostitem": return "Speed post / mile post";
                case "levelcritem": return "Level crossing";
                case "hazzarditem": return "Hazard";
                case "signalitem": return "Signal";
                case "soundregionitem": return "Sound region";
                case "pickupitem": return "Pickup";
                case "carspawneritem": return "Car spawner";
                default: return blockName;
            }
        }

        /// <summary>What the Track item window lists.</summary>
        public static List<(string Name, string Value)> Details(TdbModel model, ItemFlag flag)
        {
            var rows = new List<(string, string)> { ("Kind", KindName(flag.Kind)) };
            var many = flag.Ids.Count > 1;
            foreach (var id in flag.Ids)
            {
                var item = ItemOf(model, id);
                if (IsEmpty(item)) continue;
                var name = many ? "Item " + id.ToString(Inv) + ": " : "";
                if (!many) rows.Add(("Item id", id.ToString(Inv)));
                var node = TdbItems.NodeOf(model, id);
                rows.Add((name + "Track node", node == null ? "none (on no track)" : node.Id.ToString(Inv)));
                if (node != null) rows.Add((name + "Distance along the node", ORE.Units.Length(TdbModel.ItemDistance(item), 1)));
                var partner = PartnerOf(item);
                if (partner >= 0 && !many) rows.Add(("Linked item", partner.ToString(Inv) + (IsEmpty(ItemOf(model, partner)) ? " (missing)" : "")));
                foreach (var data in item.Items.OfType<StfBlock>().Where(b => !b.Name.StartsWith("TrItem", StringComparison.OrdinalIgnoreCase) && !b.Name.Equals("CrossoverTrItemData", StringComparison.OrdinalIgnoreCase)))
                    rows.Add((name + data.Name, string.Join(" ", data.Values.Select(v => v.Raw))));
            }
            var p = flag.Pose;
            rows.Add(("Tile", p.TileX.ToString(Inv) + " " + p.TileZ.ToString(Inv)));
            rows.Add(("Place in the tile", string.Format(Inv, "{0:0.0} {1:0.0} {2:0.0}", p.P.X, p.P.Y, p.P.Z)));
            return rows;
        }
    }

    public static class CrossoverCleaner
    {
        /// <summary>Both tracks must pass this near the crossing, metres.</summary>
        const float Near = 1f;
        const double LeastAngle = 2 * Math.PI / 180;

        /// <summary>Takes out crossover pairs that mark no crossing: on no track at all (anywhere), or among touched (the
        /// rebuilt area) and no longer where two tracks cross. An item that lost its node goes back on when its track is
        /// still there. Ids stay (EmptyItem). Returns the items taken out.</summary>
        public static int Clean(TdbModel model, TsectionCatalog catalog, ISet<int> touched)
        {
            if (model.IsRoad) return 0;
            var nodeOf = new Dictionary<int, TdbNode>();
            foreach (var node in model.AllNodes.Where(n => n.Kind == TdbNodeKind.Vector))
                foreach (var r in node.ItemRefs) nodeOf[r] = node;
            TdbNode On(int id) => nodeOf.TryGetValue(id, out var n) ? n : null;
            var gone = new HashSet<int>();
            for (var id = 0; id < model.Items.Count; id++)
            {
                if (gone.Contains(id) || !ItemFlags.IsCrossover(model.Items[id])) continue;
                var other = ItemFlags.PartnerOf(model.Items[id]);
                var pair = other != id && ItemFlags.IsCrossover(ItemFlags.ItemOf(model, other));
                if (pair && other < id && ItemFlags.PartnerOf(model.Items[other]) == id) continue; // seen from the other one
                if (!pair)
                {
                    if (On(id) == null || touched.Contains(id)) gone.Add(id);
                    continue;
                }
                if (On(id) == null && On(other) == null) { gone.Add(id); gone.Add(other); continue; }
                if (!touched.Contains(id) && !touched.Contains(other)) continue;
                // One half lost its track, or both landed on the same one: is there another track through the place?
                if (On(id) == null) Attach(model, catalog, nodeOf, id, other);
                else if (On(other) == null || On(other) == On(id)) Attach(model, catalog, nodeOf, other, id);
                if (!Crosses(model, catalog, On(id), id, On(other), other)) { gone.Add(id); gone.Add(other); }
            }
            foreach (var id in gone) model.DeleteItem(id);
            return gone.Count;
        }

        static void Attach(TdbModel model, TsectionCatalog catalog, Dictionary<int, TdbNode> nodeOf, int id, int other)
        {
            nodeOf.TryGetValue(other, out var taken);
            if (!TdbModel.ItemPosition(model.Items[other], out var at)) return;
            foreach (var node in model.AllNodes.Where(n => n.Kind == TdbNodeKind.Vector && n != taken && n.Sections.Count > 0))
            {
                if (!node.Sections.Any(s => TrackGeometry.Distance(s.Start, at) < (catalog.Section(s.SectionIndex)?.Length ?? 0) + Near)) continue;
                var path = new NodePath(node, catalog);
                path.Project(at, Near, out var along, out var off);
                if (off > 0.3f || Math.Abs(path.At(along).P.Y - at.P.Y) > Near) continue;
                if (nodeOf.TryGetValue(id, out var old)) { old.ItemRefs.RemoveAll(r => r == id); old.MarkChanged(); }
                TdbItems.MoveTo(model, id, new NodePlace { NodeId = node.Id, Along = along, Pose = path.At(along) });
                if (!node.ItemRefs.Contains(id)) { node.ItemRefs.Add(id); TdbItems.SortRefs(model, node); }
                nodeOf[id] = node;
                return;
            }
        }

        static bool Crosses(TdbModel model, TsectionCatalog catalog, TdbNode a, int idA, TdbNode b, int idB)
        {
            if (a == null || b == null || a == b) return false;
            var poseA = new NodePath(a, catalog).At(TdbModel.ItemDistance(model.Items[idA]));
            var poseB = new NodePath(b, catalog).At(TdbModel.ItemDistance(model.Items[idB]));
            if (TrackGeometry.Distance(poseA, poseB) > Near || Math.Abs(poseA.P.Y - poseB.P.Y) > Near) return false;
            var turn = Math.Abs(MathHelper.WrapAngle(poseA.AY - poseB.AY));
            if (Math.Min(turn, Math.PI - turn) < LeastAngle) return false; // overlapping track is not a crossing
            // Two legs of one switch are not a crossing; crossover shapes name their crossing points in tsection.dat.
            var pieceA = SectionAt(a, catalog, TdbModel.ItemDistance(model.Items[idA])); var pieceB = SectionAt(b, catalog, TdbModel.ItemDistance(model.Items[idB]));
            return pieceA == null || pieceB == null || !pieceA.Piece.Equals(pieceB.Piece) || (catalog.Crossovers(pieceA.ShapeIndex)?.Count ?? 0) > 0;
        }

        static TdbSection SectionAt(TdbNode node, TsectionCatalog catalog, float along)
        {
            foreach (var s in node.Sections)
            {
                var length = catalog.Section(s.SectionIndex)?.Length ?? 0;
                if (along <= length) return s;
                along -= length;
            }
            return node.Sections.LastOrDefault();
        }
    }
}
