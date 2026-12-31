// ORE - Other Route Editor
// File: Viewport/TileMove.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-24 21:48 UTC  Created. Objects move across a tile border (user: X on a track piece that straddles two tiles was
//                         refused). An object belongs to the .w file of the tile its origin is in, so one that a move, a
//                         rotation, X, a drag snap, F2 or a pasted position takes past the border gets a copy in the
//                         neighbour's .w file and leaves its old one: one undo step with the move.
//                         A pending TDB add, the spike path it belongs to and the X cycle go with it.
//                         Kept in their tile: sound sources and regions (.ws), objects with track items, turntables and
//                         transfer tables (turntables.dat names tile + UiD), overlay track and spike switch parts.
//   2026-12-24 21:55 UTC  User: a moved piece keeps its UiD. When a plain object of the other tile has that number, that object gets a
//                         new one; when other track (or an object with track items) has it, the moved piece gets a number
//                         above every one the TDB and RDB use. There and back brings the same object back.
//   2026-12-26 00:44 UTC  New objects never get a UiD the track or road database still names in that tile (a deleted road that kept its line).
//   2026-12-26 23:09 UTC  An object of a shifted tile gets the mark of the tile it started in (TileMark). JNodePosn of a switch names the new tile.
//   2026-12-29 19:07 UTC  A hidden object that changes tile or number stays hidden.
//   2026-12-31 04:32 UTC  User: after a lift and shift, objects with track items (signals, mileposts, platforms) go to the next tile's .w file too.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using ORE.TrackDb;
using Orts.Formats.Msts;
using Orts.Simulation;

namespace Orts.Viewer3D
{
    /// <summary>Tile arithmetic of a move across a border (no 3D view needed).</summary>
    public static class TileBorder
    {
        public const float Half = 1024f, Size = 2048f;

        public static bool Outside(float x, float z) => x < -Half || x > Half || z < -Half || z > Half;

        /// <summary>The tile a place outside its tile is in, and the place in that tile. A place on the border itself stays.</summary>
        public static void Normalize(ref int tileX, ref int tileZ, ref float x, ref float z)
        {
            while (x > Half) { x -= Size; tileX++; }
            while (x < -Half) { x += Size; tileX--; }
            while (z > Half) { z -= Size; tileZ++; }
            while (z < -Half) { z += Size; tileZ--; }
        }

        /// <summary>A switch piece's block names its tile in JNodePosn too.</summary>
        public static string JunctionTile(string blockText, int tileX, int tileZ) => blockText == null ? null
            : System.Text.RegularExpressions.Regex.Replace(blockText, @"(\bJNodePosn\s*\(\s*)-?\d+(\s+)-?\d+", m => m.Groups[1].Value + tileX.ToString(CultureInfo.InvariantCulture) + m.Groups[2].Value + tileZ.ToString(CultureInfo.InvariantCulture),
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>Makes sure an object that comes back (undo, redo) can be written: when a save took its block out of the
        /// .w file in the meantime, it is added again from the kept text.</summary>
        public static void KeepBlock(string path, int tileX, int tileZ, WorldObject source, string blockText)
        {
            if (WorldEdits.AddedBlockText(tileX, tileZ, source.UID) == null && WorldFileWriter.ObjectBlockText(path, source.UID) == null)
                AddHidden(tileX, tileZ, source, blockText);
        }

        /// <summary>An object for a .w file, not there yet (kept as deleted until it is brought in).</summary>
        public static void AddHidden(int tileX, int tileZ, WorldObject source, string blockText)
        {
            WorldEdits.AddObject(tileX, tileZ, source, blockText);
            WorldEdits.Record(tileX, tileZ, source, null, true);
        }
    }

    public partial class ObjectSelection
    {
        /// <summary>null when the object may go to another tile's .w file, else why it stays in its own.</summary>
        /// <param name="shifted">After a lift and shift: the track items moved along and name no .w file, so their objects can go.</param>
        static string StaysInTile(EditorObject obj, bool shifted = false)
        {
            if (obj?.Source == null) return "no object";
            if (obj.IsSound) return "sound sources and regions stay in their tile";
            if (!shifted && IsItemObject(obj)) return "objects with track items stay in their tile";
            if (ORE.Formats.RouteAccess.ReadOnly) return "the route is read-only";
            if (!TdbSession.IsTrackPiece(obj.Source)) return null;
            var key = new PieceKey(obj.TileX, obj.TileZ, (int)obj.Source.UID);
            if (TdbSession.KeptOut(key) || TdbSession.IsSwitchPart(key)) return "overlay track and spike switches stay in their tile"; // EXPERIMENTAL-SPIKESWITCH
            if (obj.Source is TrackObj && TurntableEdits.Find(obj.WorldFileName, (int)obj.Source.UID) != null) return "turntables and transfer tables stay in their tile";
            return null;
        }

        /// <summary>The object as it is now: a move still waiting may name one that has gone to another tile since.</summary>
        static EditorObject Latest(EditorObject obj)
        {
            while (obj != null && obj.Deleted && obj.MovedTo != null) obj = obj.MovedTo;
            return obj;
        }

        /// <summary>One object going to another tile, and the object there that gave up its UiD for it (or null).</summary>
        sealed class TileSwap
        {
            public EditorObject From, To;
            public ObjectState FromState, ToState;
            public string Block, ToBlock;
            /// <summary>The object that had the UiD, and the same object under its new UiD.</summary>
            public EditorObject Displaced, Renumbered;
            public string DisplacedBlock;
            public WorldEdits.Slot DisplacedSlot, ToSlot;
        }

        /// <summary>UI thread, after a change that is on the undo stack: every object whose origin is now past the border of
        /// its tile goes to the tile it is in. Joined with that last undo step.</summary>
        void CrossTileBorders(IEnumerable<EditorObject> objects)
        {
            var crossing = objects.Where(o => o?.Source?.Position != null && !o.Deleted && TileBorder.Outside(o.Source.Position.X, o.Source.Position.Z) && StaysInTile(o) == null).Distinct().ToList();
            if (crossing.Count == 0) return;
            var swaps = new List<TileSwap>();
            foreach (var from in crossing)
            {
                var swap = PlanSwap(from, crossing, swaps, out var why);
                if (swap != null) { swaps.Add(swap); continue; }
                Trace.TraceWarning("ORE: {0} {1} is past the border of its tile but stays in {2}: {3}", from.Kind, from.Source.UID, from.WorldFileName, why);
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Not moved to the next tile: " + why);
            }
            if (swaps.Count == 0) return;
            var action = new CrossTileAction(this, swaps);
            action.Redo();
            EditHistory.Done(action);
            EditHistory.CombineLast(2, action.Description);
            foreach (var s in swaps)
            {
                Trace.TraceInformation("ORE: {0} {1} moved from {2} to {3}, UiD {4}", s.From.Kind, s.From.Source.UID, s.From.WorldFileName, s.To.WorldFileName, s.To.Source.UID);
                if (s.Displaced != null)
                    Trace.TraceInformation("ORE: {0} {1} in {2} has UiD {3} now, the moved track keeps its number", s.Displaced.Kind, s.Displaced.Source.UID, s.Displaced.WorldFileName, s.Renumbered.Source.UID);
            }
        }

        /// <summary>The next free UiD of a tile; above every number the track databases use when they are to be avoided (under Lock).</summary>
        uint NextUid(string path, int tileX, int tileZ, bool aboveDatabases)
        {
            var used = Math.Max(WorldFileWriter.MaxUid(path), GetTile(tileX, tileZ).Where(o => !o.IsSound).Select(o => o.Source.UID).DefaultIfEmpty(0u).Max());
            used = Math.Max(used, WorldEdits.AddedIn(tileX, tileZ).Keys.DefaultIfEmpty(0u).Max());
            return (aboveDatabases ? Math.Max(used, TdbSession.HighestUid()) : Math.Max(used, TdbSession.HighestUidIn(tileX, tileZ))) + 1;
        }

        /// <summary>An object of a tile, not shown yet (under Lock).</summary>
        EditorObject NewInTile(WorldObject source, string path, int tileX, int tileZ)
        {
            var obj = new EditorObject { Source = source, WorldFilePath = path, TileX = tileX, TileZ = tileZ, Deleted = true };
            obj.XnaMatrix = PlacementMatrix(source);
            SetShapePath(obj);
            Tiles[(tileX, tileZ)] = new List<EditorObject>(GetTile(tileX, tileZ)) { obj };
            return obj;
        }

        static string BlockOf(EditorObject obj) => WorldEdits.AddedBlockText(obj.TileX, obj.TileZ, obj.Source.UID) ?? WorldFileWriter.ObjectBlockText(obj.WorldFilePath, obj.Source.UID);

        /// <summary>How an object goes to the tile its origin is in. It keeps its UiD (user) unless other track has it there; a
        /// moving track piece makes a plain object (no track, no track items) give the number up. null = why not.</summary>
        TileSwap PlanSwap(EditorObject from, List<EditorObject> crossing, List<TileSwap> planned, out string why)
        {
            why = null;
            var swap = new TileSwap { From = from, Block = BlockOf(from), FromState = ObjectState.Capture(from.Source), ToState = ObjectState.Capture(from.Source) };
            if (swap.Block == null) { why = "its text can't be read from " + from.WorldFileName; return null; }
            int tileX = from.TileX, tileZ = from.TileZ;
            TileBorder.Normalize(ref tileX, ref tileZ, ref swap.ToState.X, ref swap.ToState.Z);
            swap.ToBlock = TileBorder.JunctionTile(swap.Block, tileX, tileZ);
            // From a tile that was shifted: marked, so a shift of the other tile leaves it (TileShiftTool.cs).
            swap.ToState.StaticFlags = ORE.TrackDb.TileMark.With(swap.ToState.StaticFlags, tileX, tileZ, ShiftHome(from));
            var path = WorldPathOf(tileX, tileZ);
            if ((why = CreateWorldFile(tileX, tileZ)) != null) return null;
            var uid = from.Source.UID;
            var isTrack = TdbSession.IsTrackPiece(from.Source);
            lock (Lock)
            {
                var same = GetTile(tileX, tileZ).Where(o => !o.IsSound && o.Source.UID == uid).ToList();
                // It was in that tile before (X there and back): the same object comes back under its number.
                swap.To = same.FirstOrDefault(o => o.Deleted && Latest(o) == from && planned.All(p => p.To != o));
                if (swap.To != null) return swap;
                var there = same.FirstOrDefault(o => !o.Deleted);
                var taken = same.Count > 0 || TdbSession.InDatabase(new PieceKey(tileX, tileZ, (int)uid)) || WorldEdits.AddedBlockText(tileX, tileZ, uid) != null;
                if (taken && isTrack && same.Count == 1 && there != null && !TdbSession.IsTrackPiece(there.Source) && !IsItemObject(there) && !crossing.Contains(there)
                    && !TdbSession.InDatabase(new PieceKey(tileX, tileZ, (int)uid)) && (swap.DisplacedBlock = BlockOf(there)) != null)
                {
                    swap.Displaced = there;
                    var other = WorldEdits.CloneObject(there.Source);
                    other.UID = NextUid(path, tileX, tileZ, false);
                    swap.Renumbered = NewInTile(other, path, tileX, tileZ);
                    taken = false;
                }
                var copy = WorldEdits.CloneObject(from.Source);
                copy.UID = taken ? NextUid(path, tileX, tileZ, isTrack) : uid;
                swap.ToState.RestoreTo(copy);
                swap.To = NewInTile(copy, path, tileX, tileZ);
                return swap;
            }
        }

        /// <summary>Carry the swaps out, or back. Selection, pending TDB adds, spike paths and the X cycle follow.</summary>
        void SwapTiles(List<TileSwap> swaps, bool back)
        {
            var next = new Dictionary<EditorObject, EditorObject>();
            var adds = new List<EditorObject>();
            foreach (var s in swaps)
            {
                next[back ? s.To : s.From] = back ? s.From : s.To;
                if (s.Displaced != null) next[back ? s.Renumbered : s.Displaced] = back ? s.Displaced : s.Renumbered;
                if (TdbSession.IsPendingAdd(back ? s.To : s.From)) adds.Add(back ? s.From : s.To);
            }
            lock (Lock)
            {
                EditorObject Follow(EditorObject o) => o != null && next.TryGetValue(o, out var to) ? to : o;
                var selected = Selected.Select(Follow).ToList();
                var focus = Follow(Focus);
                foreach (var s in back ? Enumerable.Reverse(swaps) : swaps)
                    if (back) Return(s); else Go(s);
                Selected.Clear();
                Selected.AddRange(selected.Where(o => !o.Deleted));
                Focus = focus;
                foreach (var pair in next)
                {
                    pair.Key.MovedTo = pair.Value;
                    pair.Value.MovedTo = null;
                    if (Selected.Contains(pair.Value)) RememberRecent(pair.Value);
                }
                if (XObject != null && next.TryGetValue(XObject, out var turned))
                {
                    // The next X goes on with the same joint.
                    var p = turned.Source.Position;
                    XTileX = turned.TileX;
                    XTileZ = turned.TileZ;
                    XPosition = new Microsoft.Xna.Framework.Vector3(p.X, p.Y, p.Z);
                    XObject = turned;
                }
                Version++;
            }
            // Pieces waiting for the TDB wait there under their new tile (the entry of a deleted object is passed over).
            if (adds.Count > 0) TdbSession.AddPlaced(adds);
            lock (SplineRecords)
                foreach (var record in SplineRecords)
                    foreach (var pair in next)
                    {
                        var i = record.Objects.IndexOf(pair.Key);
                        // The key goes too: another object can have that number now.
                        var named = record.Keys.RemoveAll(k => k.TileX == pair.Key.TileX && k.TileZ == pair.Key.TileZ && k.UiD == pair.Key.Source.UID) > 0;
                        if (i >= 0) record.Objects[i] = pair.Value;
                        else if (named) record.Objects.Add(pair.Value);
                        if (i >= 0 || named) SplinesDirty = true;
                    }
        }

        static (int, int, uint) HideKey(EditorObject obj) => (obj.TileX, obj.TileZ, obj.Source.UID);

        void Go(TileSwap s)
        {
            if (s.Displaced != null) HiddenObjects.Renamed(HideKey(s.Displaced), HideKey(s.Renumbered));
            HiddenObjects.Renamed(HideKey(s.From), HideKey(s.To));
            if (s.Displaced != null)
            {
                // The number changes hands: the plain object comes back under its new one, the track takes over the old one.
                s.DisplacedSlot = WorldEdits.TakeSlot(s.To.TileX, s.To.TileZ, s.To.Source.UID);
                s.Displaced.Deleted = true;
                BringIn(s.Renumbered, null, s.DisplacedBlock);
                if (!WorldEdits.PutSlot(s.To.TileX, s.To.TileZ, s.To.Source.UID, s.ToSlot))
                    WorldEdits.AddReplacing(s.To.TileX, s.To.TileZ, s.To.Source, s.ToBlock);
            }
            SetDeleted(new List<EditorObject> { s.From }, true);
            BringIn(s.To, s.ToState, s.ToBlock);
        }

        void Return(TileSwap s)
        {
            HiddenObjects.Renamed(HideKey(s.To), HideKey(s.From));
            if (s.Displaced != null) HiddenObjects.Renamed(HideKey(s.Renumbered), HideKey(s.Displaced));
            if (s.Displaced != null)
            {
                s.ToSlot = WorldEdits.TakeSlot(s.To.TileX, s.To.TileZ, s.To.Source.UID);
                s.To.Deleted = true;
                SetDeleted(new List<EditorObject> { s.Renumbered }, true);
                if (WorldEdits.PutSlot(s.To.TileX, s.To.TileZ, s.To.Source.UID, s.DisplacedSlot))
                    s.Displaced.Deleted = false;
                else
                {
                    WorldEdits.AddReplacing(s.To.TileX, s.To.TileZ, s.Displaced.Source, s.DisplacedBlock);
                    BringIn(s.Displaced, null, s.DisplacedBlock);
                }
            }
            else
                SetDeleted(new List<EditorObject> { s.To }, true);
            BringIn(s.From, s.FromState, s.Block);
        }

        /// <summary>Show an object that was not there, in the given state (null = as it is) (under Lock).</summary>
        void BringIn(EditorObject obj, ObjectState state, string block)
        {
            state?.RestoreTo(obj.Source);
            obj.XnaMatrix = PlacementMatrix(obj.Source);
            SetShapePath(obj);
            TileBorder.KeepBlock(obj.WorldFilePath, obj.TileX, obj.TileZ, obj.Source, block);
            SetDeleted(new List<EditorObject> { obj }, false);
        }

        sealed class CrossTileAction : IEditAction
        {
            readonly ObjectSelection Selection;
            readonly List<TileSwap> Swaps;
            public CrossTileAction(ObjectSelection selection, List<TileSwap> swaps)
            {
                Selection = selection;
                Swaps = swaps;
            }
            public string Description => Swaps.Count == 1
                ? string.Format(CultureInfo.InvariantCulture, "move {0} {1} to tile {2} {3}", Swaps[0].From.Kind, Swaps[0].From.Source.UID, Swaps[0].To.TileX, Swaps[0].To.TileZ)
                : "move " + Swaps.Count + " objects to another tile";
            public void Undo() => Selection.SwapTiles(Swaps, true);
            public void Redo() => Selection.SwapTiles(Swaps, false);
        }
    }
}
