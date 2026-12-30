// ORE - Other Route Editor
// File: Viewport/WorldEdits.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-16 01:12 UTC  Created. Unsaved edits to .w objects (file name, position, rotation, static flags), kept per
//                         tile and UiD. The scenery loader applies them when it (re)builds a tile, so the 3D view shows
//                         an edit straight away; edited tiles are queued for a reload. Nothing is written to disk yet.
//   2026-12-16 01:24 UTC  Snapshot() and ClearTile() for File > Save (WorldFileWriter).
//   2026-12-16 01:38 UTC  Deleted objects: Record(..., deleted) and Apply() leaves them out of the 3D view.
//   2026-12-16 02:38 UTC  OriginalOf(): saved state of an edited object (Edit window Revert).
//   2026-12-16 21:18 UTC  Car spawner values (CarFrequency, CarAvSpeed, ORTSListName) are kept and applied with the other edits.
//   2026-12-16 23:30 UTC  RequestReload(): rebuild a tile in the 3D view (after a .ws save, so its sounds are re-read).
//   2026-12-17 00:07 UTC  Forest values (ForestValues) are kept and applied with the other edits.
//   2026-12-17 00:29 UTC  Added (pasted) objects: AddObject() keeps a copy of the object and the .w block text it was
//                         copied from; Apply() puts them into freshly read .w files so the 3D view and the selection
//                         show them; File > Save inserts them (WorldFileWriter). Pasted objects undone before a save
//                         are not counted as unsaved changes.

//   2026-12-18 14:06 UTC  FixTrackObjFlags covers Dyntrack too (Open Rails reads its StaticFlags as decimal as well).
//   2026-12-19 22:45 UTC  P4: signal SignalSubObj / SignalUnits kept and applied with the other edits.
//   2026-12-22 19:58 UTC  WorldObjectEdit.Fields: other edited .w fields (WorldFields).
//   2026-12-24 21:55 UTC  An object can take over the UiD of another one that is renumbered (AddReplacing, TakeSlot, PutSlot; TileMove.cs).
//   2026-12-26 23:04 UTC  FixTrackObjFlags covers forests and speed posts too: their flags were written back wrong (00100000 as 000186a0) when
//                         one with flags was moved or edited.
//   2026-12-27 14:16 UTC  Undo (or redo) after a save brings back an object the save took out of the .w file: its block is kept, or the whole tile was refused at the next save.
//   2026-12-29 16:49 UTC  User: placed objects show late. TakeReloadRequests tells since when the tiles wait (log level debug).
//   2026-12-29 19:07 UTC  A new object is never hidden, whatever had its number before.
using System.Collections.Generic;
using System.Linq;
using Orts.Formats.Msts;
using MstsWorldFile = Orts.Formats.Msts.WorldFile;

namespace Orts.Viewer3D
{
    /// <summary>The edited values of one .w object.</summary>
    public class WorldObjectEdit
    {
        public string FileName;
        public float X, Y, Z;
        /// <summary>True when the rotation was edited: it is then a QDirection (A, B, C, D), replacing any Matrix3x3.</summary>
        public bool RotationChanged;
        public float QA, QB, QC, QD;
        public uint StaticFlags;
        /// <summary>Save puts the object under a Tr_Watermark of this level.</summary>
        public int DetailLevel;
        /// <summary>The object is deleted: Save removes its block from the .w file.</summary>
        public bool Deleted;
        /// <summary>Car spawner values (CarSpawnerObj only).</summary>
        public bool IsCarSpawner;
        public float CarFrequency, CarAvSpeed;
        public string ListName;
        /// <summary>Forest values (ForestObj only), or null.</summary>
        public ForestValues Forest;
        /// <summary>P4: signal heads (SignalObj only), or null when not a signal.</summary>
        public uint SignalSubObj;
        public (int Sub, uint Item)[] SignalUnits;
        /// <summary>Other edited fields (WorldFields), or null.</summary>
        public Dictionary<string, string> Fields;
    }

    /// <summary>All unsaved .w object edits of this session.</summary>
    public static class WorldEdits
    {
        static readonly object Lock = new object();
        static readonly Dictionary<(int, int), Dictionary<uint, WorldObjectEdit>> Edits = new Dictionary<(int, int), Dictionary<uint, WorldObjectEdit>>();
        static readonly HashSet<(int, int)> ReloadRequests = new HashSet<(int, int)>();
        static long ReloadSince;

        /// <summary>Call inside Lock.</summary>
        static void AskReload(int tileX, int tileZ)
        {
            if (ReloadRequests.Count == 0) ReloadSince = System.Environment.TickCount64;
            ReloadRequests.Add((tileX, tileZ));
        }

        /// <summary>State of each edited object as it is on disk (before its first unsaved edit).</summary>
        static readonly Dictionary<(int, int, uint), ObjectState> Originals = new Dictionary<(int, int, uint), ObjectState>();

        /// <summary>A pasted object not yet in its .w file.</summary>
        public sealed class AddedObject
        {
            /// <summary>The object as pasted (cloned again whenever a tile is read).</summary>
            public WorldObject Prototype;
            /// <summary>The .w block it was copied from (UiD, position, rotation are replaced when saving).</summary>
            public string BlockText;
            /// <summary>The .w file still has another object under this UiD (renumbered by TileMove): Save takes that block out.</summary>
            public bool Replaces;
            /// <summary>It was in the .w file, a save took it out, and undo brought it back.</summary>
            public bool Returned;
        }

        /// <summary>The blocks of objects that a save took out of their .w file in this session, for undo.</summary>
        static readonly Dictionary<(int, int, uint), string> TakenOut = new Dictionary<(int, int, uint), string>();
        public static void KeepTakenOut(int tileX, int tileZ, uint uid, string blockText) { lock (Lock) TakenOut[(tileX, tileZ, uid)] = blockText; }

        /// <summary>Everything kept for one UiD of a tile, taken out while another object has the number.</summary>
        public sealed class Slot
        {
            internal WorldObjectEdit Edit;
            internal bool HasOriginal;
            internal ObjectState Original;
            internal AddedObject Added;
            internal int Saves;
        }
        /// <summary>How often each tile was saved in this session.</summary>
        static readonly Dictionary<(int, int), int> Saves = new Dictionary<(int, int), int>();

        /// <summary>Take out what is kept for a UiD.</summary>
        public static Slot TakeSlot(int tileX, int tileZ, uint uid)
        {
            lock (Lock)
            {
                var slot = new Slot();
                Saves.TryGetValue((tileX, tileZ), out slot.Saves);
                slot.HasOriginal = Originals.TryGetValue((tileX, tileZ, uid), out slot.Original);
                Originals.Remove((tileX, tileZ, uid));
                if (Edits.TryGetValue((tileX, tileZ), out var tile) && tile.TryGetValue(uid, out slot.Edit)) tile.Remove(uid);
                if (Added.TryGetValue((tileX, tileZ), out var added) && added.TryGetValue(uid, out slot.Added)) added.Remove(uid);
                AskReload(tileX, tileZ);
                Version++;
                return slot;
            }
        }

        /// <summary>Put it back as it was. False when the tile was saved since: the .w file then holds the other object, and the
        /// one that comes back must be written again (AddReplacing).</summary>
        public static bool PutSlot(int tileX, int tileZ, uint uid, Slot slot)
        {
            lock (Lock)
            {
                Saves.TryGetValue((tileX, tileZ), out var saves);
                if (slot == null || slot.Saves != saves) return false;
                TakeSlot(tileX, tileZ, uid);
                if (slot.HasOriginal) Originals[(tileX, tileZ, uid)] = slot.Original;
                if (slot.Edit != null)
                {
                    if (!Edits.TryGetValue((tileX, tileZ), out var tile)) Edits.Add((tileX, tileZ), tile = new Dictionary<uint, WorldObjectEdit>());
                    tile[uid] = slot.Edit;
                }
                if (slot.Added != null)
                {
                    if (!Added.TryGetValue((tileX, tileZ), out var added)) Added.Add((tileX, tileZ), added = new Dictionary<uint, AddedObject>());
                    added[uid] = slot.Added;
                }
                return true;
            }
        }

        /// <summary>Remember an object that takes over a UiD: whatever the .w file has under that number goes when saving. Kept as
        /// deleted until it is brought in.</summary>
        public static void AddReplacing(int tileX, int tileZ, WorldObject source, string blockText)
        {
            lock (Lock)
            {
                TakeSlot(tileX, tileZ, source.UID);
                AddObject(tileX, tileZ, source, blockText);
                Added[(tileX, tileZ)][source.UID].Replaces = true;
                Record(tileX, tileZ, source, null, true);
            }
        }
        static readonly Dictionary<(int, int), Dictionary<uint, AddedObject>> Added = new Dictionary<(int, int), Dictionary<uint, AddedObject>>();

        /// <summary>Remember a pasted object (call Record for it as well).</summary>
        public static void AddObject(int tileX, int tileZ, WorldObject prototype, string blockText)
        {
            lock (Lock)
            {
                if (!Added.TryGetValue((tileX, tileZ), out var tile))
                    Added.Add((tileX, tileZ), tile = new Dictionary<uint, AddedObject>());
                tile[prototype.UID] = new AddedObject { Prototype = CloneObject(prototype), BlockText = blockText };
            }
            HiddenObjects.Forget(tileX, tileZ, prototype.UID);
        }

        /// <summary>The pasted objects of a tile not saved yet (for File > Save).</summary>
        public static Dictionary<uint, AddedObject> AddedIn(int tileX, int tileZ)
        {
            lock (Lock)
                return Added.TryGetValue((tileX, tileZ), out var tile) ? new Dictionary<uint, AddedObject>(tile) : new Dictionary<uint, AddedObject>();
        }

        /// <summary>The .w block text of a pasted object not yet saved, or null.</summary>
        public static string AddedBlockText(int tileX, int tileZ, uint uid)
        {
            lock (Lock)
                return Added.TryGetValue((tileX, tileZ), out var tile) && tile.TryGetValue(uid, out var added) ? added.BlockText : null;
        }

        /// <summary>A copy of a world object with its own position and rotation objects.</summary>
        public static WorldObject CloneObject(WorldObject source)
        {
            var clone = (WorldObject)typeof(object).GetMethod("MemberwiseClone", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(source, null);
            if (source.Position != null)
                clone.Position = new STFPositionItem(new TWorldPosition(source.Position.X, source.Position.Y, source.Position.Z));
            if (source.QDirection != null)
                clone.QDirection = new STFQDirectionItem(new TWorldDirection(source.QDirection.A, source.QDirection.B, source.QDirection.C, source.QDirection.D));
            WorldFields.Set(clone, WorldFields.Of(source));
            return clone;
        }

        /// <summary>Goes up on every edit.</summary>
        public static volatile int Version;

        /// <summary>
        /// Remember the current values of this object as an edit, and ask for its tile to be rebuilt.
        /// <paramref name="before"/> is its state before this change (kept the first time, as the saved state).
        /// </summary>
        public static void Record(int tileX, int tileZ, WorldObject source, ObjectState before, bool deleted = false)
        {
            var edit = new WorldObjectEdit
            {
                FileName = source.FileName,
                StaticFlags = source.StaticFlags,
                DetailLevel = source.StaticDetailLevel,
                Fields = WorldFields.Of(source),
                Deleted = deleted,
            };
            if (source.Position != null)
            {
                edit.X = source.Position.X;
                edit.Y = source.Position.Y;
                edit.Z = source.Position.Z;
            }
            if (source.Matrix3x3 == null && source.QDirection != null)
            {
                edit.RotationChanged = true;
                edit.QA = source.QDirection.A;
                edit.QB = source.QDirection.B;
                edit.QC = source.QDirection.C;
                edit.QD = source.QDirection.D;
            }
            if (source is CarSpawnerObj spawner)
            {
                edit.IsCarSpawner = true;
                edit.CarFrequency = spawner.CarFrequency;
                edit.CarAvSpeed = spawner.CarAvSpeed;
                edit.ListName = spawner.ListName;
            }
            if (source is ForestObj forest)
                edit.Forest = ForestValues.Read(forest);
            if (source is SignalObj signal)
            {
                edit.SignalSubObj = signal.SignalSubObj;
                edit.SignalUnits = SignalUnitsHelper.Read(signal);
            }
            var now = ObjectState.Capture(source);
            now.Deleted = deleted;
            lock (Lock)
            {
                var key = (tileX, tileZ, source.UID);
                Added.TryGetValue((tileX, tileZ), out var addedHere);
                if (!deleted && TakenOut.TryGetValue(key, out var block) && before?.Deleted == true && addedHere?.ContainsKey(source.UID) != true)
                {
                    AddObject(tileX, tileZ, source, block);
                    Added[(tileX, tileZ)][source.UID].Returned = true;
                }
                if (!Originals.TryGetValue(key, out var original))
                    Originals.Add(key, original = before);
                if (!Edits.TryGetValue((tileX, tileZ), out var tile))
                    Edits.Add((tileX, tileZ), tile = new Dictionary<uint, WorldObjectEdit>());
                if (original != null && now.SameAs(original))
                {
                    // Back to the saved state: nothing to save for this object.
                    tile.Remove(source.UID);
                    Originals.Remove(key);
                    if (deleted && addedHere != null && addedHere.TryGetValue(source.UID, out var back) && back.Returned) addedHere.Remove(source.UID);
                }
                else
                    tile[source.UID] = edit;
                AskReload(tileX, tileZ);
                Version++;
            }
        }

        /// <summary>The object's state as it is on disk, when it has unsaved edits; else null.</summary>
        public static ObjectState OriginalOf(int tileX, int tileZ, uint uid)
        {
            lock (Lock)
                return Originals.TryGetValue((tileX, tileZ, uid), out var original) ? original : null;
        }

        /// <summary>Number of objects with unsaved edits.</summary>
        public static int EditedObjectCount
        {
            get
            {
                lock (Lock)
                    return Edits.Sum(t => t.Value.Count(e => !(e.Value.Deleted && Added.TryGetValue(t.Key, out var added) && added.TryGetValue(e.Key, out var a) && !a.Replaces)));
            }
        }

        /// <summary>Number of tiles (.w files) with unsaved edits.</summary>
        public static int EditedTileCount
        {
            get { lock (Lock) return Edits.Count(t => t.Value.Count > 0); }
        }

        public static bool IsEdited(int tileX, int tileZ, uint uid)
        {
            lock (Lock)
                return Edits.TryGetValue((tileX, tileZ), out var tile) && tile.ContainsKey(uid);
        }

        /// <summary>
        /// Open Rails reads StaticFlags of track, dynamic track, forests and speed posts with ReadUInt (decimal), other objects with ReadFlags (hex).
        /// The .w file holds hex digits, so turn the decimal reading back into the hex value for the editor.
        /// </summary>
        public static void FixTrackObjFlags(MstsWorldFile file)
        {
            if (file?.Tr_Worldfile == null)
                return;
            foreach (var worldObject in file.Tr_Worldfile)
                if ((worldObject is TrackObj || worldObject is DyntrackObj || worldObject is ForestObj || worldObject is SpeedPostObj) && uint.TryParse(worldObject.StaticFlags.ToString("D8", System.Globalization.CultureInfo.InvariantCulture),
                    System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var hex))
                    worldObject.StaticFlags = hex;
        }

        /// <summary>Put the edits of this tile into a freshly read .w file.</summary>
        public static void Apply(int tileX, int tileZ, MstsWorldFile file)
        {
            if (file?.Tr_Worldfile == null)
                return;
            lock (Lock)
            {
                if (!Edits.TryGetValue((tileX, tileZ), out var tile) || tile.Count == 0)
                    return;
                // Pasted objects not saved yet.
                if (Added.TryGetValue((tileX, tileZ), out var added))
                    foreach (var entry in added)
                    {
                        if (entry.Value.Replaces) file.Tr_Worldfile.RemoveAll(w => w.UID == entry.Key);
                        if (!file.Tr_Worldfile.Any(w => w.UID == entry.Key))
                            file.Tr_Worldfile.Add(CloneObject(entry.Value.Prototype));
                    }
                file.Tr_Worldfile.RemoveAll(w => tile.TryGetValue(w.UID, out var e) && e.Deleted);
                foreach (var worldObject in file.Tr_Worldfile)
                    if (tile.TryGetValue(worldObject.UID, out var edit))
                        ApplyTo(worldObject, edit);
            }
        }

        static void ApplyTo(WorldObject target, WorldObjectEdit edit)
        {
            WorldFields.Set(target, edit.Fields);
            target.FileName = edit.FileName;
            target.StaticFlags = edit.StaticFlags;
            target.StaticDetailLevel = edit.DetailLevel;
            if (target.Position == null)
                target.Position = new STFPositionItem(new TWorldPosition(edit.X, edit.Y, edit.Z));
            else
            {
                target.Position.X = edit.X;
                target.Position.Y = edit.Y;
                target.Position.Z = edit.Z;
            }
            if (edit.RotationChanged)
            {
                target.Matrix3x3 = null;
                target.QDirection = new STFQDirectionItem(new TWorldDirection(edit.QA, edit.QB, edit.QC, edit.QD));
            }
            if (edit.IsCarSpawner && target is CarSpawnerObj spawner)
            {
                spawner.CarFrequency = edit.CarFrequency;
                spawner.CarAvSpeed = edit.CarAvSpeed;
                spawner.ListName = edit.ListName;
            }
            if (edit.Forest != null && target is ForestObj forest)
                edit.Forest.ApplyTo(forest);
            if (edit.SignalUnits != null && target is SignalObj signal)
            {
                signal.SignalSubObj = edit.SignalSubObj;
                SignalUnitsHelper.Write(signal, edit.SignalUnits);
            }
        }

        /// <summary>A copy of all edits, per tile, for saving.</summary>
        public static Dictionary<(int, int), Dictionary<uint, WorldObjectEdit>> Snapshot()
        {
            lock (Lock)
                return Edits.Where(t => t.Value.Count > 0).ToDictionary(t => t.Key, t => new Dictionary<uint, WorldObjectEdit>(t.Value));
        }

        /// <summary>Forget the saved edits of a tile (ones edited again since the snapshot stay).</summary>
        public static void ClearTile(int tileX, int tileZ, Dictionary<uint, WorldObjectEdit> saved)
        {
            lock (Lock)
            {
                Saves.TryGetValue((tileX, tileZ), out var saves);
                Saves[(tileX, tileZ)] = saves + 1;
                if (!Edits.TryGetValue((tileX, tileZ), out var tile))
                    return;
                Added.TryGetValue((tileX, tileZ), out var added);
                foreach (var entry in saved)
                {
                    // Saved (or dropped, when deleted) pasted objects are now ordinary objects of the file.
                    if (added != null && added.TryGetValue(entry.Key, out var was) && entry.Value.Deleted && !was.Replaces) TakenOut[(tileX, tileZ, entry.Key)] = was.BlockText;
                    added?.Remove(entry.Key);
                    if (tile.TryGetValue(entry.Key, out var current) && ReferenceEquals(current, entry.Value))
                    {
                        tile.Remove(entry.Key);
                        Originals.Remove((tileX, tileZ, entry.Key));
                    }
                }
                if (tile.Count == 0)
                    Edits.Remove((tileX, tileZ));
                Version++;
            }
        }

        /// <summary>Ask the scenery loader to rebuild a tile (its sounds are read again too).</summary>
        public static void RequestReload(int tileX, int tileZ)
        {
            lock (Lock)
                AskReload(tileX, tileZ);
        }

        /// <summary>Tiles to rebuild in the 3D view (taken by the scenery loader).</summary>
        public static List<(int, int)> TakeReloadRequests() => TakeReloadRequests(out _);

        /// <summary>Tiles whose objects were edited; since = time of the first of these edits. ready = false leaves them for later.</summary>
        public static List<(int, int)> TakeReloadRequests(out long since, System.Func<IEnumerable<(int, int)>, bool> ready = null)
        {
            since = 0;
            lock (Lock)
            {
                if (ReloadRequests.Count == 0 || ready != null && !ready(ReloadRequests))
                    return null;
                since = ReloadSince;
                var list = ReloadRequests.ToList();
                ReloadRequests.Clear();
                return list;
            }
        }
    }
}
