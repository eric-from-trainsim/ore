// ORE - Other Route Editor
// File: TrackDb/TileShift.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-25 22:14 UTC  Created (user: lift and shift every object of a tile, track and roads too, and repair the TDB nodes).
//                         TileShift.Apply moves the sections, junctions, end nodes and track items of one tile's pieces in a
//                         track or road database. Node numbers, links and signal links stay.
//                         TileShift.Joints lists the joints between pieces of two tiles that don't meet any more, and the
//                         open ends of two tiles that do. TileShiftStore keeps the offsets and the tiles moved (ORE-route.ini).
//   2026-12-26 23:09 UTC  User: objects that end up past a border go to the tile they stand in, whenever that tile is shifted. TileMark (last digit of
//                         StaticFlags) tells the tile an object started in; Apply and Joints go by it; Rename gives pieces their new tile and UiD.
//   2026-12-27 17:52 UTC  TileShiftStore.Version, for the plan view.
//   2026-12-27 19:51 UTC  User: shifted tiles had no icon. A save with a problem in one .w file did not write the list of moved tiles at all, so 55 tiles
//                         were forgotten when ORE closed. Save() now writes every tile but those whose .w file is still unsaved.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;
using ORE.Formats;

namespace ORE.TrackDb
{
    public static class TileShift
    {
        public sealed class Result
        {
            public int Sections, Nodes, Items;
        }

        /// <summary>Two pieces of different tiles that are joined but lie apart, or (Meets) two open ends that lie together.</summary>
        public sealed class Joint
        {
            public PieceKey A, B;
            public TrackPose Place;
            public float Gap;
            public bool Meets;
        }


        static TrackPose Moved(TrackPose pose, Vector3 by)
        {
            pose.P += by;
            return TrackGeometry.Normalize(pose);
        }

        /// <summary>The place past the last section of a vector node.</summary>
        static TrackPose FarEnd(TdbSection section, TsectionCatalog catalog) => TrackGeometry.Advance(section.Start, catalog.Section(section.SectionIndex));

        /// <summary>The piece an end node belongs to: the one at that end of its vector node.</summary>
        static PieceKey PieceAtEnd(TdbModel model, TsectionCatalog catalog, TdbNode end)
        {
            var vector = end.Pins.Count > 0 ? model.Node(end.Pins[0].Link) : null;
            if (vector == null || vector.Sections.Count == 0) return end.Piece;
            var first = vector.Sections[0];
            var last = vector.Sections[vector.Sections.Count - 1];
            return TrackGeometry.Distance(end.Pose, first.Start) <= TrackGeometry.Distance(end.Pose, FarEnd(last, catalog)) ? first.Piece : last.Piece;
        }

        /// <summary>Moves everything the pieces of a tile have in this database (x east, y up, z north, metres).</summary>
        public static Result Apply(TdbModel model, TsectionCatalog catalog, int tileX, int tileZ, Vector3 by) =>
            Apply(model, catalog, piece => piece.TileX == tileX && piece.TileZ == tileZ, by);

        /// <summary>The same for the pieces that mine tells (a shift goes by the tile a piece started in).</summary>
        public static Result Apply(TdbModel model, TsectionCatalog catalog, Func<PieceKey, bool> mine, Vector3 by)
        {
            var result = new Result();
            // The pieces of end nodes are told by place: look before anything moves.
            var ends = new HashSet<TdbNode>(model.AllNodes.Where(n => n.Kind == TdbNodeKind.End && mine(PieceAtEnd(model, catalog, n))));
            foreach (var node in model.AllNodes)
            {
                if (node.Kind != TdbNodeKind.Vector)
                {
                    if (node.Kind == TdbNodeKind.End ? !ends.Contains(node) : !mine(node.Piece)) continue;
                    node.Pose = Moved(node.Pose, by);
                    node.RawUiD = null;
                    node.MarkChanged();
                    result.Nodes++;
                    continue;
                }
                if (!node.Sections.Any(s => mine(s.Piece))) continue;
                var items = new List<(StfBlock Item, float Along, TrackPose Place, TrackPose Line)>();
                var before = node.ItemRefs.Count > 0 ? new NodePath(node, catalog) : null;
                foreach (var id in node.ItemRefs)
                {
                    var item = id >= 0 && id < model.Items.Count ? model.Items[id] : null;
                    if (item == null || !TdbModel.ItemPosition(item, out var place)) continue;
                    var along = TdbModel.ItemDistance(item);
                    items.Add((item, along, place, before.At(along)));
                }
                foreach (var section in node.Sections)
                {
                    if (!mine(section.Piece)) continue;
                    section.Start = Moved(section.Start, by);
                    section.Raw = null;
                    result.Sections++;
                }
                node.MarkChanged();
                if (items.Count == 0) continue;
                // An item goes as far as the track under it, so one on the next tile's piece of the same node stays.
                var after = new NodePath(node, catalog);
                foreach (var (item, along, place, line) in items)
                {
                    var shift = TrackGeometry.Delta(line, after.At(along));
                    if (shift.Length() < 0.0005f) continue;
                    TdbModel.SetItemPosition(item, Moved(place, shift));
                    result.Items++;
                }
            }
            if (result.Sections + result.Nodes > 0) model.Dirty = true;
            return result;
        }

        /// <summary>Pieces that went to another tile's .w file: the database names them by their new tile and UiD. Places stay.</summary>
        public static int Rename(TdbModel model, IReadOnlyDictionary<PieceKey, PieceKey> names)
        {
            var count = 0;
            foreach (var node in model.AllNodes)
            {
                var changed = false;
                if (node.Kind != TdbNodeKind.Vector && names.TryGetValue(node.Piece, out var name))
                {
                    node.Piece = name;
                    node.RawUiD = null;
                    changed = true;
                }
                foreach (var section in node.Sections)
                {
                    if (!names.TryGetValue(section.Piece, out var to)) continue;
                    section.Piece = to;
                    section.Raw = null;
                    changed = true;
                }
                if (!changed) continue;
                node.MarkChanged();
                count++;
            }
            if (count > 0) model.Dirty = true;
            return count;
        }

        /// <summary>Joints between pieces of two tiles that are further apart than the join gap, and open ends of two tiles that are not.
        /// homeOf: the tile a piece is shifted with; left out = the tile of its .w file.</summary>
        public static List<Joint> Joints(TdbModel model, TsectionCatalog catalog, float joinGap, Func<PieceKey, (int X, int Z)> homeOf = null)
        {
            homeOf = homeOf ?? (piece => (piece.TileX, piece.TileZ));
            var joints = new List<Joint>();
            void Look(PieceKey a, TrackPose at, PieceKey b, TrackPose other)
            {
                if (homeOf(a) == homeOf(b)) return;
                var gap = TrackGeometry.Distance(at, other);
                if (gap > joinGap) joints.Add(new Joint { A = a, B = b, Place = at, Gap = gap });
            }
            var open = new List<(TdbNode Node, PieceKey Piece)>();
            foreach (var node in model.AllNodes)
            {
                if (node.Kind == TdbNodeKind.End) open.Add((node, PieceAtEnd(model, catalog, node)));
                // A switch cut off at its points end has no end node there.
                if (node.Kind == TdbNodeKind.Junction && TdbBuilder.TrunkOpen(model, node)) open.Add((node, node.Piece));
                if (node.Kind != TdbNodeKind.Vector || node.Sections.Count == 0) continue;
                for (var i = 0; i + 1 < node.Sections.Count; i++)
                    Look(node.Sections[i].Piece, FarEnd(node.Sections[i], catalog), node.Sections[i + 1].Piece, node.Sections[i + 1].Start);
                var last = node.Sections[node.Sections.Count - 1];
                for (var i = 0; i < node.Pins.Count && i < 2; i++)
                {
                    var next = model.Node(node.Pins[i].Link);
                    if (next == null || next.Kind != TdbNodeKind.Junction) continue;
                    if (i == 0) Look(node.Sections[0].Piece, node.Sections[0].Start, next.Piece, next.Pose);
                    else Look(last.Piece, FarEnd(last, catalog), next.Piece, next.Pose);
                }
            }
            for (var i = 0; i < open.Count; i++)
                for (var k = i + 1; k < open.Count; k++)
                {
                    var (a, b) = (open[i], open[k]);
                    if (Math.Abs(a.Node.Pose.TileX - b.Node.Pose.TileX) > 1 || Math.Abs(a.Node.Pose.TileZ - b.Node.Pose.TileZ) > 1) continue;
                    if (homeOf(a.Piece) == homeOf(b.Piece)) continue;
                    var gap = TrackGeometry.Distance(a.Node.Pose, b.Node.Pose);
                    if (gap <= joinGap) joints.Add(new Joint { A = a.Piece, B = b.Piece, Place = a.Node.Pose, Gap = gap, Meets = true });
                }
            return joints;
        }
    }

    /// <summary>The mark of an object that a tile shift took into another tile's .w file: the last digit of its StaticFlags, 1 to 8 = the
    /// neighbour tile it started in (1 north, then clockwise), 9 = a tile further away. Open Rails has no use for these bits; one that
    /// reads the flags as a decimal number sees no other flag change by them. Finish shifting takes the marks off.</summary>
    public static class TileMark
    {
        const int Far = 9;
        static readonly (int X, int Z)[] Way = { (0, 0), (0, 1), (1, 1), (1, 0), (1, -1), (0, -1), (-1, -1), (-1, 0), (-1, 1) };
        /// <summary>The home of an object marked as from further away: no tile's shift takes it.</summary>
        public static readonly (int X, int Z) Nowhere = (int.MinValue, int.MinValue);

        /// <summary>0 = not marked.</summary>
        public static int Of(uint flags) => (flags & 15) <= Far ? (int)(flags & 15) : 0;

        /// <summary>The tile a marked object started in; null when it has no mark.</summary>
        public static (int X, int Z)? Home(uint flags, int tileX, int tileZ)
        {
            var mark = Of(flags);
            if (mark == 0) return null;
            return mark == Far ? Nowhere : (tileX + Way[mark].X, tileZ + Way[mark].Z);
        }

        /// <summary>The flags of an object in this tile's .w file that started in the home tile (null = no mark).</summary>
        public static uint With(uint flags, int tileX, int tileZ, (int X, int Z)? home)
        {
            if ((flags & 15) > Far) return flags;
            flags &= ~15u;
            if (home == null) return flags;
            if (home.Value == Nowhere) return flags | Far;
            var mark = Array.IndexOf(Way, (home.Value.X - tileX, home.Value.Z - tileZ));
            return flags | (uint)(mark < 0 ? Far : mark);
        }
    }

    /// <summary>The offsets last used and the tiles moved so far, kept with the route in ORE-route.ini [TileShift]. The tiles are written
    /// when the route is saved, so the list always goes with the .w files.</summary>
    public static class TileShiftStore
    {
        public const string Section = "TileShift";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static Dictionary<(int X, int Z), Vector3> moved = new Dictionary<(int, int), Vector3>(), saved = new Dictionary<(int, int), Vector3>();
        static string route;

        /// <summary>East, up and north in metres.</summary>
        public static Vector3 Offset { get; private set; }

        /// <summary>Raised after the list of moved tiles changed (move, undo, redo).</summary>
        public static event Action Changed;

        public static bool Dirty { get; private set; }

        /// <summary>Goes up when the list of moved tiles has changed.</summary>
        public static int Version { get; private set; }

        public static IReadOnlyDictionary<(int X, int Z), Vector3> Tiles => moved;

        public static void Open(string routePath, bool again = false)
        {
            // The same folder written another way is the same route: its unsaved list stays.
            if (route != null && !again && string.Equals(route.TrimEnd('\\', '/'), routePath?.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)) return;
            route = routePath;
            Offset = Vector3.Zero;
            Dirty = false;
            saved = new Dictionary<(int, int), Vector3>();
            foreach (var line in RoutePreferences.Read(routePath).Get(Section))
            {
                var at = line.IndexOf('=');
                if (at < 0) continue;
                var name = line.Substring(0, at).Trim();
                var words = line.Substring(at + 1).Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                var numbers = new List<float>();
                foreach (var word in words)
                    if (float.TryParse(word, NumberStyles.Float, Inv, out var n)) numbers.Add(n);
                if (name.Equals("Offset", StringComparison.OrdinalIgnoreCase) && numbers.Count == 3) Offset = new Vector3(numbers[0], numbers[2], numbers[1]);
                if (name.Equals("Tile", StringComparison.OrdinalIgnoreCase) && numbers.Count == 5) saved[((int)numbers[0], (int)numbers[1])] = new Vector3(numbers[2], numbers[4], numbers[3]);
            }
            moved = new Dictionary<(int, int), Vector3>(saved);
            Version++;
        }

        static string Numbers(Vector3 v) => string.Format(Inv, "{0:0.###} {1:0.###} {2:0.###}", v.X, v.Z, v.Y);

        static void Write() => RoutePreferences.Update(route, prefs => prefs.Set(Section,
            new[] { "Offset=" + Numbers(Offset) }.Concat(saved.OrderBy(t => t.Key).Select(t => "Tile=" + t.Key.X + " " + t.Key.Z + " " + Numbers(t.Value)))));

        /// <summary>The offsets for the next tile (order: east, north, up in the file).</summary>
        public static void KeepOffset(Vector3 offset)
        {
            if (offset == Offset) return;
            Offset = offset;
            Write();
        }

        /// <summary>A tile was moved by this much (an undo gives the opposite).</summary>
        public static void Add(IEnumerable<(int X, int Z)> tiles, Vector3 by)
        {
            foreach (var tile in tiles)
            {
                moved.TryGetValue(tile, out var total);
                total += by;
                if (total.Length() < 0.0005f) moved.Remove(tile); else moved[tile] = total;
            }
            Dirty = true;
            Version++;
            Changed?.Invoke();
        }

        /// <summary>The whole list at once: emptied by Finish shifting, back with its undo.</summary>
        public static void Replace(IReadOnlyDictionary<(int X, int Z), Vector3> tiles)
        {
            moved = tiles.ToDictionary(t => t.Key, t => t.Value);
            Dirty = true;
            Version++;
            Changed?.Invoke();
        }

        /// <summary>With the route's save, also when a part of it failed. unsaved = the tiles whose .w files still wait: what the file
        /// says about them stays as it was, and they are written with the save that writes their .w files.</summary>
        public static void Save(ICollection<(int X, int Z)> unsaved = null)
        {
            if (!Dirty || route == null) return;
            var now = new Dictionary<(int, int), Vector3>(moved);
            var waits = false;
            foreach (var tile in unsaved ?? Array.Empty<(int X, int Z)>())
            {
                var was = saved.TryGetValue(tile, out var old);
                if (moved.TryGetValue(tile, out var by) == was && by == old) continue;
                if (was) now[tile] = old; else now.Remove(tile);
                waits = true;
            }
            saved = now;
            Write();
            Dirty = waits;
        }
    }
}
