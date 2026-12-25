// ORE - Other Route Editor
// File: Viewport/WorldSoundEdits.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-16 23:30 UTC  Created. Reads and edits world sound files (WORLD\w-*.ws) with ORE's lossless STF tree
//                         (TrackDb/StfDocument), so blocks that are not edited are written back byte for byte.
//                         Layout of new blocks:
//                           Tr_Worldsoundfile (
//                               Soundsource ( Position ( x y z ) FileName ( a.sms ) UiD ( n ) )
//                               Soundregion ( SoundregionRoty SoundregionTrackType TrItemId UiD FileName Position ... )
//                           )
//                         Sound sources: change position and .sms files, delete, add (new UiD = highest + 1).
//                         Sound regions are read only: they own track database items (SoundRegionItem), which ORE
//                         doesn't change yet. Every change is one Undo step (the file text before and after).
//                         File > Save writes changed files after a backup "<file>.YYYYMMDD-HHMM.bak" beside them,
//                         then reloads the tile so Open Rails plays the new sounds. Compressed/binary .ws files are
//                         read through Open Rails only for display and can't be edited.
//   2026-12-17 00:49 UTC  MovePositions(): moves sound sources and sound region markers (their Position block) for
//                         the editor's mouse / keyboard moves; returns the Undo steps (SoundFileAction, now public,
//                         Merge() joins a run of key presses) for the caller to group with the .w part of the move.
//                         A sound region's track database items stay where they are (TDB not changed yet).
//   2026-12-19 19:37 UTC  P4: AddRegion() adds a Soundregion block (SoundregionRoty, SoundregionTrackType, TrItemId,
//                         UiD, Position, QDirection) for a new sound region placed on the track.

//   2026-12-20 14:18 UTC  P4: DeleteRegions (sound region markers; the caller turns their track items into placeholders).
//   2026-12-23 11:31 UTC  T1: asks RouteAccess first (read-only route).
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using ORE.TrackDb;

namespace Orts.Viewer3D
{
    public static class WorldSoundEdits
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly object Lock = new object();
        static readonly Dictionary<string, FileState> Files = new Dictionary<string, FileState>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Goes up on every change (edit, undo, save).</summary>
        public static volatile int Version;
        /// <summary>The route the files belong to (set by ObjectSelection).</summary>
        public static string RoutePath;

        const string NewFileText = "SIMISA@@@@@@@@@@JINX0W0t______\r\n\r\nTr_Worldsoundfile (\r\n)";

        class FileState
        {
            public string Path;
            public int TileX, TileZ;
            /// <summary>Current tree; null when there is no file and nothing was added.</summary>
            public StfDocument Doc;
            /// <summary>Text as on disk (null = no file).</summary>
            public string SavedText;
            /// <summary>Block text by UiD as on disk.</summary>
            public Dictionary<uint, string> SavedBlocks = new Dictionary<uint, string>();
            /// <summary>Why the file can't be edited (binary, unreadable), or null.</summary>
            public string Problem;
            /// <summary>Encoding to write with (kept when the tree is rebuilt by Undo).</summary>
            public System.Text.Encoding Encoding;
        }

        public static string PathFor(string routePath, int tileX, int tileZ) =>
            System.IO.Path.Combine(routePath, "WORLD", string.Format(Inv, "w{0:+000000;-000000}{1:+000000;-000000}.ws", tileX, tileZ));

        static FileState Get(int tileX, int tileZ)
        {
            var path = PathFor(RoutePath, tileX, tileZ);
            if (Files.TryGetValue(path, out var state))
                return state;
            state = new FileState { Path = path, TileX = tileX, TileZ = tileZ };
            Files[path] = state;
            if (File.Exists(path))
            {
                try
                {
                    state.Doc = StfDocument.FromBytes(File.ReadAllBytes(path));
                    state.SavedText = state.Doc.ToText();
                    state.SavedBlocks = BlockTexts(state.Doc);
                    state.Encoding = state.Doc.Encoding;
                }
                catch (Exception error)
                {
                    state.Doc = null;
                    state.Problem = error.Message;
                }
            }
            return state;
        }

        static StfBlock Root(StfDocument doc) => doc?.Block("Tr_Worldsoundfile");

        static uint UidOf(StfBlock block, int index)
        {
            var uid = block.Block("UiD")?.Values.FirstOrDefault();
            return uid != null && uint.TryParse(uid.Raw, NumberStyles.Integer, Inv, out var value) ? value : 0x40000000u + (uint)index;
        }

        static Dictionary<uint, string> BlockTexts(StfDocument doc)
        {
            var result = new Dictionary<uint, string>();
            var root = Root(doc);
            if (root == null)
                return result;
            var index = 0;
            foreach (var block in root.Blocks)
                result[UidOf(block, index++)] = StfDocument.ItemText(block).Trim();
            return result;
        }

        static IEnumerable<(StfBlock Block, uint Uid, int Index)> SoundBlocks(StfDocument doc)
        {
            var root = Root(doc);
            if (root == null)
                yield break;
            var index = 0;
            foreach (var block in root.Blocks)
            {
                var i = index++;
                yield return (block, UidOf(block, i), i);
            }
        }

        // ------------------------------------------------------------------ reading into editor objects

        /// <summary>The tile's sound sources and regions as editor objects; problem = why the file can't be edited.</summary>
        public static List<WorldObjectLike> ReadObjects(int tileX, int tileZ, out string problem)
        {
            var result = new List<WorldObjectLike>();
            lock (Lock)
            {
                var state = Get(tileX, tileZ);
                problem = state.Problem;
                if (state.Doc == null)
                    return result;
                var sourceNumber = 0;
                var regionNumber = 0;
                foreach (var (block, uid, _) in SoundBlocks(state.Doc))
                {
                    if (block.Name.Equals("Soundsource", StringComparison.OrdinalIgnoreCase))
                    {
                        var obj = new SoundSourceObj { WorldSoundFile = state.Path, Number = ++sourceNumber, WsUid = uid, UID = SoundSourceObj.UidBase + uid };
                        FillSource(obj, block);
                        result.Add(new WorldObjectLike(obj, uid));
                    }
                    else if (block.Name.Equals("Soundregion", StringComparison.OrdinalIgnoreCase))
                    {
                        var obj = new SoundRegionObj { WorldSoundFile = state.Path, Number = ++regionNumber, WsUid = uid, UID = SoundSourceObj.UidBase + uid };
                        FillRegion(obj, block);
                        result.Add(new WorldObjectLike(obj, uid));
                    }
                }
            }
            return result;
        }

        /// <summary>A sound object and its UiD in the .ws file.</summary>
        public sealed class WorldObjectLike
        {
            public readonly Orts.Formats.Msts.WorldObject Object;
            public readonly uint Uid;
            public WorldObjectLike(Orts.Formats.Msts.WorldObject obj, uint uid) { Object = obj; Uid = uid; }
        }

        static float[] Floats(StfBlock block) => block?.Values.Select(v => float.TryParse(v.Raw.Trim('"'), NumberStyles.Float, Inv, out var f) ? f : 0f).ToArray() ?? new float[0];

        static void FillPosition(Orts.Formats.Msts.WorldObject obj, StfBlock block)
        {
            var p = Floats(block.Block("Position"));
            obj.Position = new Orts.Formats.Msts.STFPositionItem(new Orts.Formats.Msts.TWorldPosition(p.Length > 0 ? p[0] : 0, p.Length > 1 ? p[1] : 0, p.Length > 2 ? p[2] : 0));
        }

        static void FillSource(SoundSourceObj obj, StfBlock block)
        {
            FillPosition(obj, block);
            obj.SoundFiles = block.Block("FileName")?.Values.Select(v => v.Raw.Trim('"')).ToList() ?? new List<string>();
            obj.SoundFilePaths = obj.SoundFiles.Select(FindSound).ToList();
            obj.FileName = string.Join(", ", obj.SoundFiles);
        }

        static void FillRegion(SoundRegionObj obj, StfBlock block)
        {
            FillPosition(obj, block);
            var roty = Floats(block.Block("SoundregionRoty"));
            obj.RotY = roty.Length > 0 ? roty[0] : 0;
            var type = Floats(block.Block("SoundregionTrackType"));
            obj.TrackType = type.Length > 0 ? (int)type[0] : -1;
            obj.Items = block.BlocksNamed("TrItemId").Select(b => Floats(b)).Where(v => v.Length >= 2).Select(v => ((int)v[0], (int)v[1])).ToList();
            obj.FileName = block.Block("FileName")?.Values.FirstOrDefault()?.Raw.Trim('"') ?? "";
        }

        static string FindSound(string sms)
        {
            var routeSound = Path.Combine(RoutePath, "SOUND", sms);
            if (File.Exists(routeSound))
                return routeSound;
            var basePath = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(RoutePath)));
            var baseSound = Path.Combine(basePath ?? "", "SOUND", sms);
            return File.Exists(baseSound) ? baseSound : sms + " - missing";
        }

        /// <summary>Copy the current file values into the editor object (after an edit, undo or redo).</summary>
        public static bool Refill(Orts.Formats.Msts.WorldObject obj, int tileX, int tileZ, uint wsUid)
        {
            lock (Lock)
            {
                var state = Get(tileX, tileZ);
                var block = SoundBlocks(state.Doc).FirstOrDefault(b => b.Uid == wsUid).Block;
                if (block == null)
                    return false;
                if (obj is SoundSourceObj source)
                    FillSource(source, block);
                else if (obj is SoundRegionObj region)
                    FillRegion(region, block);
                return true;
            }
        }

        // ------------------------------------------------------------------ unsaved state

        /// <summary>The object differs from the file on disk (or is new).</summary>
        public static bool IsEdited(int tileX, int tileZ, uint wsUid)
        {
            lock (Lock)
            {
                var state = Get(tileX, tileZ);
                var block = SoundBlocks(state.Doc).FirstOrDefault(b => b.Uid == wsUid).Block;
                if (block == null)
                    return state.SavedBlocks.ContainsKey(wsUid);
                return !state.SavedBlocks.TryGetValue(wsUid, out var saved) || saved != StfDocument.ItemText(block).Trim();
            }
        }

        /// <summary>Sound objects added, changed or deleted and not saved yet.</summary>
        public static int EditedCount
        {
            get
            {
                lock (Lock)
                {
                    var count = 0;
                    foreach (var state in Files.Values)
                    {
                        var current = state.Doc == null ? new Dictionary<uint, string>() : BlockTexts(state.Doc);
                        foreach (var uid in current.Keys.Union(state.SavedBlocks.Keys))
                            if (!current.TryGetValue(uid, out var now) || !state.SavedBlocks.TryGetValue(uid, out var saved) || now != saved)
                                count++;
                    }
                    return count;
                }
            }
        }

        // ------------------------------------------------------------------ edits

        static string TextOf(FileState state) => state.Doc?.ToText();

        static void SetText(FileState state, string text)
        {
            var encoding = state.Doc?.Encoding ?? state.Encoding;
            state.Doc = text == null ? null : StfDocument.Parse(text);
            if (state.Doc != null && encoding != null)
                state.Doc.Encoding = encoding;
        }

        /// <summary>Tiles whose editor objects must be brought up to date once the lock is released.</summary>
        static readonly List<(int, int)> PendingRefresh = new List<(int, int)>();

        static void Changed(FileState state, string before, string description)
        {
            var after = TextOf(state);
            if (before == after)
                return;
            if (state.Doc != null)
                state.Encoding = state.Doc.Encoding;
            Version++;
            EditHistory.Done(new SoundFileAction(state.TileX, state.TileZ, before, after, description));
            PendingRefresh.Add((state.TileX, state.TileZ));
        }

        /// <summary>Refresh the selection's objects outside the lock (the selection takes its own lock, and its tile
        /// loading calls in here while holding it).</summary>
        static void FlushRefresh()
        {
            List<(int, int)> tiles;
            lock (Lock)
            {
                tiles = PendingRefresh.Distinct().ToList();
                PendingRefresh.Clear();
            }
            foreach (var (x, z) in tiles)
                Viewer3DRefresh(x, z);
        }

        /// <summary>Lets the selection bring its objects up to date with the file (set by ObjectSelection).</summary>
        public static Action<int, int> RefreshTile;

        static void Viewer3DRefresh(int tileX, int tileZ) => RefreshTile?.Invoke(tileX, tileZ);

        /// <summary>One Undo step: a .ws file's text before and after a change.</summary>
        public sealed class SoundFileAction : IEditAction
        {
            public readonly int TileX, TileZ;
            readonly string Before;
            string After;
            public string Description { get; }
            public SoundFileAction(int tileX, int tileZ, string before, string after, string description)
            {
                TileX = tileX; TileZ = tileZ; Before = before; After = after; Description = description;
            }
            public void Undo() => Restore(Before);
            public void Redo() => Restore(After);
            /// <summary>Take the end state of a later change to the same file (one Undo step for a run of moves).</summary>
            public bool Merge(SoundFileAction later)
            {
                if (later == null || later.TileX != TileX || later.TileZ != TileZ)
                    return false;
                After = later.After;
                return true;
            }
            void Restore(string text)
            {
                lock (Lock)
                    SetText(Get(TileX, TileZ), text);
                Version++;
                Viewer3DRefresh(TileX, TileZ);
            }
        }

        static string Number(float value) => value.ToString("0.#####", Inv);

        static string Quoted(string value) => value.IndexOfAny(new[] { ' ', '\t', '(', ')', ',' }) >= 0 || value.Length == 0 ? "\"" + value + "\"" : value;

        /// <summary>The block's line break and indent, for new child blocks.</summary>
        static string ChildLead(StfBlock block, string fallback)
        {
            var first = block.Blocks.FirstOrDefault();
            return first != null ? first.Lead : fallback;
        }

        static StfBlock FindOrAdd(StfBlock parent, string name, string fallbackLead)
        {
            var block = parent.Block(name);
            if (block != null)
                return block;
            block = new StfBlock(name) { Lead = ChildLead(parent, fallbackLead), OpenLead = " ", CloseLead = " " };
            parent.Items.Add(block);
            return block;
        }

        static void SetValues(StfBlock block, IEnumerable<string> values)
        {
            block.Items.Clear();
            foreach (var value in values)
                block.Items.Add(new StfValue(value) { Lead = " " });
            block.CloseLead = " ";
        }

        /// <summary>Change a sound source's position (metres in its tile) and .sms files. Returns an error or null.</summary>
        public static string SetSource(SoundSourceObj obj, int tileX, int tileZ, Vector3 position, List<string> soundFiles)
        {
            lock (Lock)
            {
                var state = Get(tileX, tileZ);
                if (state.Problem != null)
                    return Path.GetFileName(state.Path) + " can't be edited: " + state.Problem;
                var block = SoundBlocks(state.Doc).FirstOrDefault(b => b.Uid == obj.WsUid).Block;
                if (block == null)
                    return "the sound source is no longer in the file";
                var before = TextOf(state);
                SetValues(FindOrAdd(block, "Position", "\r\n\t\t"), new[] { Number(position.X), Number(position.Y), Number(position.Z) });
                SetValues(FindOrAdd(block, "FileName", "\r\n\t\t"), soundFiles.Select(Quoted));
                Changed(state, before, "change sound source " + obj.Number);
            }
            FlushRefresh();
            return null;
        }

        /// <summary>
        /// Move sound sources / sound region markers to new positions (metres in their tile). One SoundFileAction per
        /// file is returned and NOT added to the Undo history: the caller groups them with the rest of the move.
        /// </summary>
        public static List<SoundFileAction> MovePositions(List<(int TileX, int TileZ, uint WsUid, Vector3 Position)> moves, out List<string> problems)
        {
            var actions = new List<SoundFileAction>();
            problems = new List<string>();
            lock (Lock)
            {
                foreach (var tile in moves.GroupBy(m => (m.TileX, m.TileZ)))
                {
                    var state = Get(tile.Key.TileX, tile.Key.TileZ);
                    if (state.Problem != null || state.Doc == null)
                    {
                        problems.Add(Path.GetFileName(state.Path) + " can't be edited: " + (state.Problem ?? "no file"));
                        continue;
                    }
                    var before = TextOf(state);
                    var blocks = SoundBlocks(state.Doc).ToList();
                    foreach (var move in tile)
                    {
                        var block = blocks.FirstOrDefault(b => b.Uid == move.WsUid).Block;
                        if (block == null)
                            continue;
                        SetValues(FindOrAdd(block, "Position", "\r\n\t\t"), new[] { Number(move.Position.X), Number(move.Position.Y), Number(move.Position.Z) });
                    }
                    var after = TextOf(state);
                    if (before == after)
                        continue;
                    state.Encoding = state.Doc.Encoding;
                    Version++;
                    actions.Add(new SoundFileAction(state.TileX, state.TileZ, before, after, "move sounds"));
                    PendingRefresh.Add((state.TileX, state.TileZ));
                }
            }
            FlushRefresh();
            return actions;
        }

        /// <summary>Put a sound source back as it is in the file on disk (undoable).</summary>
        public static bool RevertSource(SoundSourceObj obj, int tileX, int tileZ)
        {
            var done = RevertLocked(obj, tileX, tileZ);
            FlushRefresh();
            return done;
        }

        static bool RevertLocked(SoundSourceObj obj, int tileX, int tileZ)
        {
            lock (Lock)
            {
                var state = Get(tileX, tileZ);
                if (state.Doc == null || !state.SavedBlocks.TryGetValue(obj.WsUid, out var saved))
                    return false;
                var entry = SoundBlocks(state.Doc).FirstOrDefault(b => b.Uid == obj.WsUid);
                if (entry.Block == null || StfDocument.ItemText(entry.Block).Trim() == saved)
                    return false;
                var before = TextOf(state);
                var savedBlock = StfDocument.Parse("SIMISA@@@@@@@@@@JINX0W0t______\r\n" + saved).Blocks.First();
                savedBlock.Lead = entry.Block.Lead;
                var root = Root(state.Doc);
                root.Items[root.Items.IndexOf(entry.Block)] = savedBlock;
                Changed(state, before, "revert sound source " + obj.Number);
                return true;
            }
        }

        /// <summary>Delete sound sources (each file one Undo step). Returns how many were deleted.</summary>
        public static int DeleteSources(List<(SoundSourceObj Source, int TileX, int TileZ)> sources)
        {
            var deleted = 0;
            lock (Lock)
            {
                foreach (var tile in sources.GroupBy(s => (s.TileX, s.TileZ)))
                {
                    var state = Get(tile.Key.TileX, tile.Key.TileZ);
                    if (state.Problem != null || state.Doc == null)
                        continue;
                    var before = TextOf(state);
                    var root = Root(state.Doc);
                    var count = 0;
                    foreach (var (source, _, _) in tile)
                    {
                        var block = SoundBlocks(state.Doc).FirstOrDefault(b => b.Uid == source.WsUid).Block;
                        if (block != null && root.Items.Remove(block))
                            count++;
                    }
                    deleted += count;
                    Changed(state, before, count == 1 ? "delete sound source" : "delete " + count + " sound sources");
                }
            }
            FlushRefresh();
            return deleted;
        }

        /// <summary>P4: delete sound region markers (one Undo step per .ws file). Returns (deleted, undo steps made).</summary>
        public static (int Deleted, int Steps) DeleteRegions(List<(uint WsUid, int TileX, int TileZ)> regions)
        {
            var deleted = 0;
            var steps = 0;
            lock (Lock)
            {
                foreach (var tile in regions.GroupBy(r => (r.TileX, r.TileZ)))
                {
                    var state = Get(tile.Key.TileX, tile.Key.TileZ);
                    if (state.Problem != null || state.Doc == null)
                        continue;
                    var before = TextOf(state);
                    var root = Root(state.Doc);
                    var count = 0;
                    foreach (var (uid, _, _) in tile)
                    {
                        var block = SoundBlocks(state.Doc).FirstOrDefault(b => b.Uid == uid).Block;
                        if (block != null && root.Items.Remove(block))
                            count++;
                    }
                    if (count == 0) continue;
                    deleted += count;
                    Changed(state, before, count == 1 ? "delete sound region" : "delete " + count + " sound regions");
                    steps++;
                }
            }
            FlushRefresh();
            return (deleted, steps);
        }

        /// <summary>Add a sound source at a place in a tile. Returns its UiD in the .ws file, or null with the error.</summary>
        public static uint? AddSource(int tileX, int tileZ, Vector3 position, List<string> soundFiles, out string error)
        {
            var uid = AddLocked(tileX, tileZ, position, soundFiles, out error);
            FlushRefresh();
            return uid;
        }

        static uint? AddLocked(int tileX, int tileZ, Vector3 position, List<string> soundFiles, out string error)
        {
            error = null;
            lock (Lock)
            {
                var state = Get(tileX, tileZ);
                if (state.Problem != null)
                {
                    error = Path.GetFileName(state.Path) + " can't be edited: " + state.Problem;
                    return null;
                }
                var before = TextOf(state);
                if (state.Doc == null)
                    state.Doc = StfDocument.Parse(NewFileText);
                var root = Root(state.Doc);
                if (root == null)
                {
                    error = Path.GetFileName(state.Path) + " has no Tr_Worldsoundfile block";
                    return null;
                }
                var uid = SoundBlocks(state.Doc).Select(b => b.Uid).Where(u => u < 0x40000000u).DefaultIfEmpty(0u).Max() + 1;
                var lead = ChildLead(root, "\r\n\t");
                var inner = lead + "\t";
                var block = new StfBlock("Soundsource") { Lead = lead, OpenLead = " ", CloseLead = lead };
                var positionBlock = new StfBlock("Position") { Lead = inner };
                SetValues(positionBlock, new[] { Number(position.X), Number(position.Y), Number(position.Z) });
                var fileBlock = new StfBlock("FileName") { Lead = inner };
                SetValues(fileBlock, soundFiles.Select(Quoted));
                var uidBlock = new StfBlock("UiD") { Lead = inner };
                SetValues(uidBlock, new[] { uid.ToString(Inv) });
                block.Items.Add(positionBlock);
                block.Items.Add(fileBlock);
                block.Items.Add(uidBlock);
                root.Items.Add(block);
                if (!root.CloseLead.Contains("\n"))
                    root.CloseLead = "\r\n";
                Changed(state, before, "add sound source");
                return uid;
            }
        }

        /// <summary>P4: add a sound region marker (the .ws half of a sound region; the TDB SoundRegionItem is made by the
        /// caller). spec = "roty|trackType|trItemId". Returns its UiD in the .ws file, or null with the error.</summary>
        public static uint? AddRegion(int tileX, int tileZ, Vector3 position, string spec, out string error)
        {
            error = null;
            var parts = (spec ?? "").Split('|');
            if (parts.Length < 3) { error = "bad sound region"; return null; }
            uint? result = null;
            lock (Lock)
            {
                var state = Get(tileX, tileZ);
                if (state.Problem != null)
                {
                    error = Path.GetFileName(state.Path) + " can't be edited: " + state.Problem;
                    return null;
                }
                var before = TextOf(state);
                if (state.Doc == null)
                    state.Doc = StfDocument.Parse(NewFileText);
                var root = Root(state.Doc);
                if (root == null)
                {
                    error = Path.GetFileName(state.Path) + " has no Tr_Worldsoundfile block";
                    return null;
                }
                var uid = SoundBlocks(state.Doc).Select(b => b.Uid).Where(u => u < 0x40000000u).DefaultIfEmpty(0u).Max() + 1;
                var lead = ChildLead(root, "\r\n\t");
                var inner = lead + "\t";
                var block = new StfBlock("Soundregion") { Lead = lead, OpenLead = " ", CloseLead = lead };
                StfBlock Child(string name, IEnumerable<string> values)
                {
                    var b = new StfBlock(name) { Lead = inner };
                    SetValues(b, values);
                    block.Items.Add(b);
                    return b;
                }
                Child("SoundregionRoty", new[] { parts[0] });
                Child("SoundregionTrackType", new[] { parts[1] });
                Child("TrItemId", new[] { "0", parts[2] });
                Child("UiD", new[] { uid.ToString(Inv) });
                Child("Position", new[] { Number(position.X), Number(position.Y), Number(position.Z) });
                Child("QDirection", new[] { "0", "0", "0", "1" });
                root.Items.Add(block);
                if (!root.CloseLead.Contains("\n"))
                    root.CloseLead = "\r\n";
                Changed(state, before, "add sound region");
                result = uid;
            }
            FlushRefresh();
            return result;
        }

        // ------------------------------------------------------------------ saving

        public sealed class SaveResult
        {
            public int FilesSaved;
            public List<string> Backups = new List<string>();
            public List<string> Problems = new List<string>();
            public List<(int TileX, int TileZ)> Tiles = new List<(int, int)>();
        }

        /// <summary>Write every changed .ws file (backup first).</summary>
        public static SaveResult SaveAll()
        {
            var result = new SaveResult();
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmm", Inv);
            lock (Lock)
            {
                foreach (var state in Files.Values)
                {
                    var text = TextOf(state);
                    if (text == state.SavedText || state.Problem != null)
                        continue;
                    try
                    {
                        if (text == null)
                            continue; // nothing to write (file never existed)
                        ORE.Formats.RouteAccess.Demand(state.Path);
                        if (File.Exists(state.Path))
                        {
                            var backup = TrackDatabaseFiles.Backup(state.Path, stamp);
                            if (backup != null)
                                result.Backups.Add(backup);
                        }
                        var temp = state.Path + ".ore-tmp";
                        File.WriteAllBytes(temp, state.Doc.Encode(text));
                        if (File.Exists(state.Path))
                            File.Replace(temp, state.Path, null);
                        else
                            File.Move(temp, state.Path);
                        state.SavedText = text;
                        state.SavedBlocks = BlockTexts(state.Doc);
                        result.FilesSaved++;
                        result.Tiles.Add((state.TileX, state.TileZ));
                    }
                    catch (Exception error)
                    {
                        result.Problems.Add(Path.GetFileName(state.Path) + ": " + error.Message);
                    }
                }
            }
            Version++;
            return result;
        }
    }
}
