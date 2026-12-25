// ORE - Other Route Editor
// File: TrackDb/TdbModel.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-17 17:33 UTC  Created (P1). ORE's own editable track database: the nodes (end, junction, vector),
//                         their pins, vector sections and item references, and the item table, read from and
//                         written back to the lossless StfDocument of a .tdb or .rdb file. Nodes and items that are
//                         not changed keep their original text; changed and new ones are written in MSTS layout.
//                         Never built from the Open Rails reader, which drops data.
//   2026-12-19 00:49 UTC  DeleteItem: the item's slot becomes EmptyItem ( TrItemId ( id ) ) so other ids stay; node refs dropped.
//   2026-12-19 22:26 UTC  User: signal links schematic walked behind the signal. Open Rails reads SignalItem direction 0 as protecting
//                         trains running in the node's direction (Signals.cs: traveller = 1 - Direction; direction 1 measured
//                         from the node end); ORE had it the other way round. Now TdbModel.SignalProtectsForward.
//   2026-12-23 02:03 UTC  DeleteItem: a node read from the file is written again without the deleted item (it kept the old reference).
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;

namespace ORE.TrackDb
{
    public enum TdbNodeKind { End, Junction, Vector }

    /// <summary>Which track piece (and which of its path ends) something belongs to.</summary>
    public struct PieceKey : IEquatable<PieceKey>
    {
        public int TileX, TileZ, UiD;
        public PieceKey(int tileX, int tileZ, int uid) { TileX = tileX; TileZ = tileZ; UiD = uid; }
        public bool Equals(PieceKey other) => TileX == other.TileX && TileZ == other.TileZ && UiD == other.UiD;
        public override bool Equals(object obj) => obj is PieceKey k && Equals(k);
        public override int GetHashCode() => (TileX * 397 ^ TileZ) * 7919 ^ UiD;
        public override string ToString() => string.Format(CultureInfo.InvariantCulture, "{0} {1} UiD {2}", TileX, TileZ, UiD);
        public static bool operator ==(PieceKey a, PieceKey b) => a.Equals(b);
        public static bool operator !=(PieceKey a, PieceKey b) => !a.Equals(b);
    }

    public struct TdbPin
    {
        public int Link;
        public int Direction;
        public TdbPin(int link, int direction) { Link = link; Direction = direction; }
        public override string ToString() => Link + " " + Direction;
    }

    /// <summary>One vector section: one tsection section of one track piece, in the direction the node runs.</summary>
    public sealed class TdbSection
    {
        public uint SectionIndex;
        public uint ShapeIndex;
        /// <summary>The .w tile and UiD of the piece this section belongs to.</summary>
        public PieceKey Piece;
        /// <summary>Path end numbers the section runs from and to (numbering: a path's start, then its end).</summary>
        public int Flag1, Flag2;
        public string Flag3 = "00";
        /// <summary>Start of the section in the direction the node runs.</summary>
        public TrackPose Start;
        /// <summary>The 16 values as read; null for new or changed sections.</summary>
        public string[] Raw;

        public TdbSection Clone()
        {
            var s = (TdbSection)MemberwiseClone();
            s.Raw = Raw == null ? null : (string[])Raw.Clone();
            return s;
        }

        public override string ToString() => string.Format(CultureInfo.InvariantCulture, "sect {0} shape {1} {2} flags {3} {4} at {5}",
            SectionIndex, ShapeIndex, Piece, Flag1, Flag2, Start);
    }

    public sealed class TdbNode
    {
        public int Id;
        public TdbNodeKind Kind;
        /// <summary>End and junction nodes: the piece and its path end, and the place (heading points away from the track).</summary>
        public PieceKey Piece;
        public int PieceEnd;
        public TrackPose Pose;
        /// <summary>Junction nodes: the first and last values of TrJunctionNode ( first shape last ).</summary>
        public string JunctionFirst = "0", JunctionLast = "0";
        public uint ShapeIndex;
        public int InPins, OutPins;
        public readonly List<TdbPin> Pins = new List<TdbPin>();
        public readonly List<TdbSection> Sections = new List<TdbSection>();
        public readonly List<int> ItemRefs = new List<int>();
        /// <summary>End node value TrEndNode ( n ).</summary>
        public string EndValue = "0";
        /// <summary>The block as read; null for new or changed nodes, which are written in MSTS layout.</summary>
        public TrackDb.StfBlock Source;
        /// <summary>UiD values as read (end/junction nodes).</summary>
        public string[] RawUiD;

        public bool Changed => Source == null;
        public void MarkChanged() => Source = null;

        public override string ToString() => Kind + " " + Id + (Kind == TdbNodeKind.Vector ? " (" + Sections.Count + " sections)" : " " + Piece + " end " + PieceEnd);
    }

    /// <summary>A track or road database file (.tdb or .rdb) as editable nodes and items.</summary>
    public sealed class TdbModel
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public readonly StfDocument Document;
        public readonly bool IsRoad;
        /// <summary>Nodes by id; index 0 is always null. Removed nodes leave null until Compact().</summary>
        public readonly List<TdbNode> Nodes = new List<TdbNode> { null };
        /// <summary>Item blocks by item id (list index = TrItemId).</summary>
        public readonly List<StfBlock> Items = new List<StfBlock>();
        /// <summary>True once anything changed.</summary>
        public bool Dirty;
        /// <summary>Problems met while reading.</summary>
        public readonly List<string> ReadProblems = new List<string>();

        StfBlock TrackDbBlock => Document.Block("TrackDB");

        public TdbModel(StfDocument document, bool isRoad)
        {
            Document = document;
            IsRoad = isRoad;
            var trackDb = TrackDbBlock;
            if (trackDb == null)
            {
                ReadProblems.Add("no TrackDB block");
                return;
            }
            var nodes = trackDb.Block("TrackNodes");
            if (nodes != null)
            {
                foreach (var block in nodes.BlocksNamed("TrackNode"))
                {
                    try
                    {
                        var node = ReadNode(block);
                        while (Nodes.Count <= node.Id) Nodes.Add(null);
                        if (Nodes[node.Id] != null) ReadProblems.Add("track node " + node.Id + " appears twice");
                        Nodes[node.Id] = node;
                    }
                    catch (Exception error)
                    {
                        ReadProblems.Add("track node block " + (block.Values.FirstOrDefault()?.Raw ?? "?") + ": " + error.Message);
                    }
                }
            }
            var items = trackDb.Block("TrItemTable");
            if (items != null)
            {
                foreach (var block in items.Blocks)
                {
                    var id = ItemId(block);
                    if (id < 0) { ReadProblems.Add("item without TrItemId"); continue; }
                    while (Items.Count <= id) Items.Add(null);
                    Items[id] = block;
                }
            }
        }

        // ---------------------------------------------------------------- reading

        static float F(string s) => float.Parse(s, NumberStyles.Float, Inv);
        static int I(string s) => (int)Math.Round(double.Parse(s, NumberStyles.Float, Inv));
        static uint U(string s) => (uint)Math.Round(double.Parse(s, NumberStyles.Float, Inv));

        static TdbNode ReadNode(StfBlock block)
        {
            var node = new TdbNode { Id = I(block.Values.First().Raw), Source = block };
            var vector = block.Block("TrVectorNode");
            var junction = block.Block("TrJunctionNode");
            var end = block.Block("TrEndNode");
            if (vector != null)
            {
                node.Kind = TdbNodeKind.Vector;
                var sections = vector.Block("TrVectorSections");
                if (sections != null)
                {
                    var v = sections.Values.Select(x => x.Raw).ToArray();
                    var count = I(v[0]);
                    for (var i = 0; i < count && 1 + i * 16 + 15 < v.Length; i++)
                    {
                        var r = v.Skip(1 + i * 16).Take(16).ToArray();
                        node.Sections.Add(new TdbSection
                        {
                            SectionIndex = U(r[0]), ShapeIndex = U(r[1]),
                            Piece = new PieceKey(I(r[2]), I(r[3]), I(r[4])),
                            Flag1 = I(r[5]), Flag2 = I(r[6]), Flag3 = r[7],
                            Start = new TrackPose(I(r[8]), I(r[9]), new Vector3(F(r[10]), F(r[11]), F(r[12])), F(r[13]), F(r[14]), F(r[15])),
                            Raw = r,
                        });
                    }
                }
                var refs = vector.Block("TrItemRefs");
                if (refs != null)
                    foreach (var r in refs.BlocksNamed("TrItemRef"))
                        node.ItemRefs.Add(I(r.Values.First().Raw));
            }
            else
            {
                node.Kind = junction != null ? TdbNodeKind.Junction : TdbNodeKind.End;
                if (junction != null)
                {
                    var j = junction.Values.Select(x => x.Raw).ToArray();
                    if (j.Length > 0) node.JunctionFirst = j[0];
                    if (j.Length > 1) node.ShapeIndex = U(j[1]);
                    if (j.Length > 2) node.JunctionLast = j[2];
                }
                if (end != null && end.Values.Any()) node.EndValue = end.Values.First().Raw;
                var uid = block.Block("UiD");
                if (uid != null)
                {
                    var u = uid.Values.Select(x => x.Raw).ToArray();
                    node.RawUiD = u;
                    if (u.Length >= 12)
                    {
                        node.Piece = new PieceKey(I(u[0]), I(u[1]), I(u[2]));
                        node.PieceEnd = I(u[3]);
                        node.Pose = new TrackPose(I(u[4]), I(u[5]), new Vector3(F(u[6]), F(u[7]), F(u[8])), F(u[9]), F(u[10]), F(u[11]));
                    }
                }
            }
            var pins = block.Block("TrPins");
            if (pins != null)
            {
                var pv = pins.Values.Select(x => x.Raw).ToArray();
                if (pv.Length > 0) node.InPins = I(pv[0]);
                if (pv.Length > 1) node.OutPins = I(pv[1]);
                foreach (var p in pins.BlocksNamed("TrPin"))
                {
                    var x = p.Values.Select(y => y.Raw).ToArray();
                    node.Pins.Add(new TdbPin(x.Length > 0 ? I(x[0]) : 0, x.Length > 1 ? I(x[1]) : 0));
                }
            }
            return node;
        }

        public static int ItemId(StfBlock item)
        {
            var id = item.Block("TrItemId");
            var v = id?.Values.FirstOrDefault();
            return v == null ? -1 : I(v.Raw);
        }

        // ---------------------------------------------------------------- item helpers

        /// <summary>World position of an item (TrItemRData), false when it has none.</summary>
        public static bool ItemPosition(StfBlock item, out TrackPose pose)
        {
            pose = default;
            var r = item?.Block("TrItemRData")?.Values.Select(x => x.Raw).ToArray();
            if (r == null || r.Length < 5) return false;
            pose = new TrackPose(I(r[3]), I(r[4]), new Vector3(F(r[0]), F(r[1]), F(r[2])), 0, 0, 0);
            return true;
        }

        public static void SetItemPosition(StfBlock item, TrackPose pose)
        {
            var r = item.Block("TrItemRData");
            if (r == null) return;
            var values = r.Values.ToList();
            if (values.Count < 5) return;
            values[0].Raw = Num(pose.P.X); values[1].Raw = Num(pose.P.Y); values[2].Raw = Num(pose.P.Z);
            values[3].Raw = pose.TileX.ToString(Inv); values[4].Raw = pose.TileZ.ToString(Inv);
        }

        /// <summary>Distance of an item from the start of its node (TrItemSData first value).</summary>
        public static float ItemDistance(StfBlock item)
        {
            var v = item?.Block("TrItemSData")?.Values.FirstOrDefault();
            return v == null ? 0 : F(v.Raw);
        }

        public static void SetItemDistance(StfBlock item, float distance)
        {
            var v = item?.Block("TrItemSData")?.Values.FirstOrDefault();
            if (v != null) v.Raw = Num(distance);
        }

        // ---------------------------------------------------------------- writing

        /// <summary>A number as MSTS writes it: up to 7 significant digits, lower-case exponent.</summary>
        public static string Num(float value)
        {
            if (value == 0 || float.IsNaN(value)) return "0";
            return value.ToString("G7", Inv).Replace("E", "e");
        }

        public static string Num(double value) => Num((float)value);

        static StfValue V(string raw) => new StfValue(raw) { Lead = " " };

        static StfBlock B(string name, params StfItem[] items)
        {
            var b = new StfBlock(name);
            b.Items.AddRange(items);
            return b;
        }

        static string[] SectionValues(TdbSection s) => s.Raw ?? new[]
        {
            s.SectionIndex.ToString(Inv), s.ShapeIndex.ToString(Inv),
            s.Piece.TileX.ToString(Inv), s.Piece.TileZ.ToString(Inv), s.Piece.UiD.ToString(Inv),
            s.Flag1.ToString(Inv), s.Flag2.ToString(Inv), s.Flag3 ?? "00",
            s.Start.TileX.ToString(Inv), s.Start.TileZ.ToString(Inv),
            Num(s.Start.P.X), Num(s.Start.P.Y), Num(s.Start.P.Z), Num(s.Start.AX), Num(s.Start.AY), Num(s.Start.AZ),
        };

        static StfBlock WriteNode(TdbNode node)
        {
            var block = B("TrackNode", V(node.Id.ToString(Inv)));
            if (node.Kind == TdbNodeKind.Vector)
            {
                var sections = B("TrVectorSections", V(node.Sections.Count.ToString(Inv)));
                foreach (var s in node.Sections)
                    foreach (var raw in SectionValues(s))
                        sections.Items.Add(V(raw));
                var vector = B("TrVectorNode", sections);
                if (node.ItemRefs.Count > 0)
                {
                    var refs = B("TrItemRefs", V(node.ItemRefs.Count.ToString(Inv)));
                    foreach (var r in node.ItemRefs)
                        refs.Items.Add(B("TrItemRef", V(r.ToString(Inv))));
                    vector.Items.Add(refs);
                }
                block.Items.Add(vector);
            }
            else
            {
                if (node.Kind == TdbNodeKind.Junction)
                    block.Items.Add(B("TrJunctionNode", V(node.JunctionFirst), V(node.ShapeIndex.ToString(Inv)), V(node.JunctionLast)));
                else
                    block.Items.Add(B("TrEndNode", V(node.EndValue ?? "0")));
                var p = node.Pose;
                block.Items.Add(B("UiD", V(node.Piece.TileX.ToString(Inv)), V(node.Piece.TileZ.ToString(Inv)), V(node.Piece.UiD.ToString(Inv)),
                    V(node.PieceEnd.ToString(Inv)), V(p.TileX.ToString(Inv)), V(p.TileZ.ToString(Inv)),
                    V(Num(p.P.X)), V(Num(p.P.Y)), V(Num(p.P.Z)), V(Num(p.AX)), V(Num(p.AY)), V(Num(p.AZ))));
            }
            var pins = B("TrPins", V(node.InPins.ToString(Inv)), V(node.OutPins.ToString(Inv)));
            foreach (var pin in node.Pins)
                pins.Items.Add(B("TrPin", V(pin.Link.ToString(Inv)), V(pin.Direction.ToString(Inv))));
            block.Items.Add(pins);
            return block;
        }

        /// <summary>Put the nodes and items back into the document (call before saving).</summary>
        public void WriteToDocument()
        {
            var trackDb = TrackDbBlock;
            if (trackDb == null) return;
            var nodesBlock = trackDb.Block("TrackNodes");
            if (nodesBlock == null)
            {
                nodesBlock = new StfBlock("TrackNodes");
                trackDb.Items.Insert(Math.Min(1, trackDb.Items.Count), nodesBlock);
            }
            nodesBlock.Items.Clear();
            var count = Nodes.Count - 1;
            nodesBlock.Items.Add(V(count.ToString(Inv)));
            for (var id = 1; id < Nodes.Count; id++)
            {
                var node = Nodes[id];
                if (node == null) throw new InvalidOperationException("track node " + id + " is missing; Compact() first");
                if (node.Source != null)
                {
                    var first = node.Source.Values.First();
                    if (I(first.Raw) != id) first.Raw = id.ToString(Inv);
                    nodesBlock.Items.Add(node.Source);
                }
                else
                {
                    node.Id = id;
                    var written = WriteNode(node);
                    node.Source = written;
                    nodesBlock.Items.Add(written);
                }
            }

            var itemsBlock = trackDb.Block("TrItemTable");
            if (Items.Count > 0 || itemsBlock != null)
            {
                if (itemsBlock == null)
                {
                    itemsBlock = new StfBlock("TrItemTable");
                    trackDb.Items.Add(itemsBlock);
                }
                itemsBlock.Items.Clear();
                itemsBlock.Items.Add(V(Items.Count.ToString(Inv)));
                foreach (var item in Items)
                    if (item != null) itemsBlock.Items.Add(item);
            }
        }

        /// <summary>Delete an item, keeping every other item's id: its slot becomes EmptyItem ( TrItemId ( id ) ) (read by Open
        /// Rails as an empty item) and any track node reference to it is dropped. False when there is no such item.</summary>
        public bool DeleteItem(int id)
        {
            if (id < 0 || id >= Items.Count || Items[id] == null) return false;
            Items[id] = B("EmptyItem", B("TrItemId", V(id.ToString(Inv))));
            foreach (var node in AllNodes)
                if (node.ItemRefs.RemoveAll(r => r == id) > 0) node.MarkChanged();
            Dirty = true;
            return true;
        }

        /// <summary>A copy of the item table for the .tit/.rit file.</summary>
        public StfBlock ItemTableCopy()
        {
            var table = new StfBlock("TrItemTable");
            table.Items.Add(V(Items.Count.ToString(Inv)));
            foreach (var item in Items)
                if (item != null) table.Items.Add(DeepCopy(item));
            return table;
        }

        public static StfBlock DeepCopy(StfBlock block)
        {
            var copy = new StfBlock(block.Name) { Lead = block.Lead, OpenLead = block.OpenLead, CloseLead = block.CloseLead, Closed = block.Closed };
            foreach (var item in block.Items)
                copy.Items.Add(item is StfBlock b ? (StfItem)DeepCopy(b) : new StfValue(((StfValue)item).Raw) { Lead = item.Lead });
            return copy;
        }

        // ---------------------------------------------------------------- queries

        public IEnumerable<TdbNode> AllNodes => Nodes.Where(n => n != null);

        public TdbNode Node(int id) => id > 0 && id < Nodes.Count ? Nodes[id] : null;

        /// <summary>All track pieces that have sections or junctions in this database.</summary>
        public HashSet<PieceKey> Pieces()
        {
            var set = new HashSet<PieceKey>();
            foreach (var node in AllNodes)
            {
                if (node.Kind == TdbNodeKind.Vector)
                    foreach (var s in node.Sections) set.Add(s.Piece);
                else if (node.Kind == TdbNodeKind.Junction)
                    set.Add(node.Piece);
            }
            return set;
        }

        /// <summary>Ids of the nodes holding a piece (vector nodes with its sections and its junction nodes).</summary>
        public List<int> NodesOfPiece(PieceKey piece)
        {
            var list = new List<int>();
            foreach (var node in AllNodes)
            {
                if (node.Kind == TdbNodeKind.Vector ? node.Sections.Any(s => s.Piece == piece) : node.Kind == TdbNodeKind.Junction && node.Piece == piece)
                    list.Add(node.Id);
            }
            return list;
        }

        /// <summary>Id of the node an item is referenced from, -1 when none (first one when several).</summary>
        public Dictionary<int, List<int>> ItemNodes()
        {
            var map = new Dictionary<int, List<int>>();
            foreach (var node in AllNodes)
                foreach (var r in node.ItemRefs)
                {
                    if (!map.TryGetValue(r, out var list)) map.Add(r, list = new List<int>());
                    list.Add(node.Id);
                }
            return map;
        }

        // ---------------------------------------------------------------- numbering

        /// <summary>Fill the gaps left by removed nodes by moving the last nodes down, and update every link
        /// (pins, signal junction links). Returns old id -> new id for moved nodes.</summary>
        public Dictionary<int, int> Compact()
        {
            var moved = new Dictionary<int, int>();
            var hole = 1;
            while (true)
            {
                while (Nodes.Count > 1 && Nodes[Nodes.Count - 1] == null) Nodes.RemoveAt(Nodes.Count - 1);
                while (hole < Nodes.Count && Nodes[hole] != null) hole++;
                if (hole >= Nodes.Count) break;
                var last = Nodes.Count - 1;
                var node = Nodes[last];
                Nodes.RemoveAt(last);
                Nodes[hole] = node;
                node.Id = hole;
                node.MarkChanged();
                moved[last] = hole;
                // a node moved earlier may be moved again
                foreach (var key in moved.Keys.ToList())
                    if (moved[key] == last && key != last) moved[key] = hole;
            }
            if (moved.Count > 0) Renumber(moved);
            return moved;
        }

        /// <summary>Renumber every compact way (MSTS style): nodes in the given order get ids 1, 2, 3...</summary>
        public Dictionary<int, int> RenumberInOrder(IList<TdbNode> order)
        {
            var map = new Dictionary<int, int>();
            Nodes.Clear();
            Nodes.Add(null);
            foreach (var node in order)
            {
                Nodes.Add(node);
                if (node.Id != Nodes.Count - 1)
                {
                    map[node.Id] = Nodes.Count - 1;
                    node.Id = Nodes.Count - 1;
                    node.MarkChanged();
                }
            }
            if (map.Count > 0) Renumber(map);
            return map;
        }

        /// <summary>Change node links (pins and signal junction links) from old ids to new ids.</summary>
        void Renumber(Dictionary<int, int> map)
        {
            foreach (var node in AllNodes)
            {
                for (var i = 0; i < node.Pins.Count; i++)
                {
                    if (map.TryGetValue(node.Pins[i].Link, out var to))
                    {
                        node.Pins[i] = new TdbPin(to, node.Pins[i].Direction);
                        node.MarkChanged();
                    }
                }
            }
            foreach (var item in Items)
                if (item != null) RemapSignalJunctions(item, map);
            Dirty = true;
        }

        /// <summary>TrSignalDirs ( n TrSignalDir ( junctionNode ... ) ): change the junction node ids.</summary>
        public static void RemapSignalJunctions(StfBlock item, IDictionary<int, int> map)
        {
            var dirs = item.Block("TrSignalDirs");
            if (dirs == null) return;
            foreach (var dir in dirs.BlocksNamed("TrSignalDir"))
            {
                var first = dir.Values.FirstOrDefault();
                if (first != null && map.TryGetValue(I(first.Raw), out var to))
                    first.Raw = to.ToString(Inv);
            }
        }

        /// <summary>Junction node ids a signal item links to.</summary>
        public static List<int> SignalJunctions(StfBlock item)
        {
            var list = new List<int>();
            var dirs = item?.Block("TrSignalDirs");
            if (dirs == null) return list;
            foreach (var dir in dirs.BlocksNamed("TrSignalDir"))
            {
                var first = dir.Values.FirstOrDefault();
                if (first != null) list.Add(I(first.Raw));
            }
            return list;
        }

        /// <summary>Remove the TrSignalDir links to the given junction ids; returns how many were removed.</summary>
        public static int DropSignalJunctions(StfBlock item, ICollection<int> junctions)
        {
            var dirs = item?.Block("TrSignalDirs");
            if (dirs == null) return 0;
            var remove = dirs.BlocksNamed("TrSignalDir").Where(d => { var f = d.Values.FirstOrDefault(); return f != null && junctions.Contains(I(f.Raw)); }).ToList();
            foreach (var r in remove) dirs.Items.Remove(r);
            var count = dirs.Values.FirstOrDefault();
            if (count != null) count.Raw = dirs.BlocksNamed("TrSignalDir").Count().ToString(Inv);
            return remove.Count;
        }

        /// <summary>Signal direction (TrSignalType second value), -1 when the item has none.</summary>
        public static int SignalDirection(StfBlock item)
        {
            var v = item?.Block("TrSignalType")?.Values.Skip(1).FirstOrDefault();
            return v == null ? -1 : I(v.Raw);
        }

        /// <summary>True when a signal head protects trains running in its node's direction. Open Rails: SignalItem
        /// direction 0 = node direction (Signals.cs: its traveller runs 1 - Direction; direction 1 is measured from the node end).</summary>
        public static bool SignalProtectsForward(StfBlock item) => SignalDirection(item) == 0;

        public static void FlipSignalDirection(StfBlock item)
        {
            var v = item?.Block("TrSignalType")?.Values.Skip(1).FirstOrDefault();
            if (v != null) v.Raw = I(v.Raw) == 0 ? "1" : "0";
        }
    }
}
