// ORE - Other Route Editor
// File: Viewport/TileShiftTool.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-25 22:14 UTC  Created (user: "lift and shift" for all objects on a tile, roads and track too). ShiftTile moves everything
//                         in a tile's .w and .ws files and its places in the TDB and RDB, one undo step. An object stays in
//                         its own .w file when it ends up past the border, so the next tile can be moved by the same offsets
//                         without taking it along twice. RepairBorderJoints links or cuts what is left between tiles.
//   2026-12-26 23:09 UTC  User: a shift goes by the tile an object started in (TileMark), not by its .w file. SettleShifted, before a save: objects past
//                         the border go to the tile they stand in, with their TDB / RDB entries. FinishShifting takes the marks off.

//   2026-12-31 02:07 UTC  User: a move repairs the joints of its tile itself (RepairAfterShift), in the same undo step.
//   2026-12-31 02:13 UTC  User: several tiles (selected in the plan view) are shifted in one pass and one undo step (ShiftTiles). Joints between them stay closed.
//   2026-12-31 02:33 UTC  User: train paths go along with a shift (PlanPathShift), and can be brought to tiles that were moved before.
//   2026-12-31 04:33 UTC  User: signals, mileposts and platforms that a shift takes past a border go to the next tile's .w file as well; ones saved in the old tile follow at the next save.
using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using ORE;
using ORE.Formats;
using ORE.TrackDb;
using Orts.Formats.Msts;

namespace Orts.Viewer3D
{
    /// <summary>What a tile holds, or what a move did.</summary>
    public sealed class TileShiftReport
    {
        public string Problem;
        public int Objects, Track, Roads, Sounds, Sections, Nodes, Items;
        /// <summary>Joints that lie apart now, by the tile on the other side.</summary>
        public readonly Dictionary<(int X, int Z), int> Waiting = new Dictionary<(int, int), int>();
        /// <summary>Objects in the tile's .w file that came from another tile's shift and stay, and the tile's own ones in other .w files.</summary>
        public int Staying, Along;
        /// <summary>The tiles that have objects to move.</summary>
        public readonly HashSet<(int X, int Z)> Tiles = new HashSet<(int X, int Z)>();
        /// <summary>Train paths: files, points, and how many of the points belong to tiles moved before or lie on no track.</summary>
        public int Paths, PathPoints, PathEarlier, PathOffTrack;
        public readonly List<string> Notes = new List<string>();
    }

    public partial class ObjectSelection
    {
        /// <summary>Tiles whose .w files a shift changed in this session: looked at by SettleShifted.</summary>
        readonly HashSet<(int X, int Z)> ShiftedFiles = new HashSet<(int, int)>();

        /// <summary>The tile whose shift an object goes with: the one its mark tells, else its own when that was shifted; null = neither.</summary>
        (int X, int Z)? ShiftHome(EditorObject o)
        {
            var home = TileMark.Home(o.Source.StaticFlags, o.TileX, o.TileZ);
            if (home != null || o.IsSound) return home;
            TileShiftStore.Open(Viewer.Simulator.RoutePath);
            return TileShiftStore.Tiles.ContainsKey((o.TileX, o.TileZ)) ? (o.TileX, o.TileZ) : ((int, int)?)null;
        }

        /// <summary>The marked objects of these tiles and the tiles round them, by .w tile and UiD (track pieces are looked up by it).</summary>
        Dictionary<PieceKey, (int X, int Z)> MarkedRound(IEnumerable<(int X, int Z)> tiles)
        {
            var homes = new Dictionary<PieceKey, (int X, int Z)>();
            lock (Lock)
                foreach (var (x, z) in Around(tiles))
                    foreach (var o in GetTile(x, z))
                        if (!o.Deleted && !o.IsSound && TileMark.Home(o.Source.StaticFlags, x, z) is (int, int) home)
                            homes[new PieceKey(x, z, (int)o.Source.UID)] = home;
            return homes;
        }

        static Func<PieceKey, (int X, int Z)> HomeOf(Dictionary<PieceKey, (int X, int Z)> marked) => key => marked.TryGetValue(key, out var home) ? home : (key.TileX, key.TileZ);

        /// <summary>The objects that go with a tile: those of its .w file that did not come from another tile, and its own in the files next to it.</summary>
        List<EditorObject> ShiftGroup(HashSet<(int X, int Z)> tiles, TileShiftReport report)
        {
            var group = new List<EditorObject>();
            lock (Lock)
                foreach (var (x, z) in Around(tiles))
                    foreach (var o in GetTile(x, z))
                    {
                        if (o.Deleted || o.Source == null) continue;
                        var home = (o.IsSound ? null : TileMark.Home(o.Source.StaticFlags, x, z)) ?? (x, z);
                        if (tiles.Contains(home)) { group.Add(o); report.Tiles.Add(home); if (home != (x, z)) report.Along++; }
                        else if (tiles.Contains((x, z))) report.Staying++;
                    }
            return group;
        }

        /// <summary>The tiles and the ones next to them, each once.</summary>
        static List<(int X, int Z)> Around(IEnumerable<(int X, int Z)> tiles) =>
            tiles.SelectMany(t => Enumerable.Range(0, 9).Select(i => (X: t.X + i % 3 - 1, Z: t.Z + i / 3 - 1))).Distinct().ToList();

        /// <summary>What Move would take along.</summary>
        public TileShiftReport CountTiles(IEnumerable<(int X, int Z)> tiles) => CountTiles(new HashSet<(int X, int Z)>(tiles), out _);

        TileShiftReport CountTiles(HashSet<(int X, int Z)> tiles, out List<EditorObject> group)
        {
            var report = new TileShiftReport();
            group = ShiftGroup(tiles, report);
            foreach (var o in group)
            {
                if (o.IsSound) report.Sounds++; else report.Objects++;
                if (TdbSession.IsTrackPiece(o.Source))
                    if (TdbSession.PieceOf(o)?.IsRoad == true) report.Roads++; else report.Track++;
            }
            return report;
        }

        static string NameOf(ICollection<(int X, int Z)> tiles) => tiles.Count == 1 ? "tile " + tiles.First().X + " " + tiles.First().Z : tiles.Count + " tiles";

        /// <summary>UI thread: move everything of these tiles (x east, y up, z north, metres). One undo step. Tiles without objects are left out (report.Tiles has the moved ones).</summary>
        public TileShiftReport ShiftTiles(IEnumerable<(int X, int Z)> wanted, Vector3 by, bool withPaths = false)
        {
            TileShiftReport Refuse(string why) => new TileShiftReport { Problem = why };
            if (RouteAccess.ReadOnly) return Refuse("the route is read-only");
            if (SpikeTool.Running) return Refuse("a spike path is being edited: Apply or Cancel it first");
            if (by.Length() < 0.0005f) return Refuse("all three offsets are 0");
            var report = CountTiles(new HashSet<(int X, int Z)>(wanted), out var group);
            var tiles = report.Tiles;
            if (report.Objects + report.Sounds == 0) return Refuse(report.Staying > 0 ? "all objects there came from another tile that was moved" : "there are no objects there");
            if (report.Track + report.Roads > 0 && !TdbSession.Ready) return Refuse(TdbSession.Busy ? "the track database is still loading" : "the track database is not available, and this tile has track");

            var label = "shift of " + NameOf(tiles);
            // Paths first: which spike belongs to which object is told by where the objects are now.
            var paths = PlanSplineShift(tiles, by);
            var trains = withPaths ? PlanPathShift(tiles, by, report) : null;
            var homeOf = HomeOf(MarkedRound(tiles));
            var actions = new List<IEditAction>();
            if (TdbSession.Ready)
            {
                var undo = TdbSession.EditNow(label, (tdb, rdb) =>
                {
                    foreach (var model in new[] { tdb, rdb })
                    {
                        if (model == null) continue;
                        var done = TileShift.Apply(model, TdbSession.Catalog, piece => tiles.Contains(homeOf(piece)), by);
                        report.Sections += done.Sections; report.Nodes += done.Nodes; report.Items += done.Items;
                        foreach (var joint in TileShift.Joints(model, TdbSession.Catalog, TdbSession.Settings.JoinGap, homeOf).Where(j => !j.Meets))
                        {
                            var a = homeOf(joint.A); var b = homeOf(joint.B);
                            if (tiles.Contains(a) == tiles.Contains(b)) continue;
                            var other = tiles.Contains(a) ? b : a;
                            report.Waiting.TryGetValue(other, out var n);
                            report.Waiting[other] = n + 1;
                        }
                    }
                    return report.Sections + report.Nodes > 0;
                });
                if (undo != null) actions.Add(undo);
            }

            var objects = new List<EditorObject>(); var befores = new List<ObjectState>(); var afters = new List<ObjectState>();
            var sounds = new List<(int TileX, int TileZ, uint WsUid, Vector3 Position)>();
            lock (Lock)
                foreach (var o in group.Where(o => o.Source.Position != null))
                {
                    ShiftedFiles.Add((o.TileX, o.TileZ));
                    var p = o.Source.Position;
                    if (o.IsSound)
                    {
                        var at = new Vector3(p.X, p.Y, p.Z) + by;
                        if (o.Source is SoundSourceObj source) sounds.Add((o.TileX, o.TileZ, source.WsUid, at));
                        else if (o.Source is SoundRegionObj region) sounds.Add((o.TileX, o.TileZ, region.WsUid, at));
                        continue;
                    }
                    var before = ObjectState.Capture(o.Source);
                    p.X += by.X; p.Y += by.Y; p.Z += by.Z;
                    objects.Add(o); befores.Add(before); afters.Add(ObjectState.Capture(o.Source));
                    Commit(o, before);
                }
            if (objects.Count > 0) actions.Add(new RaiseAction(this, objects, befores, afters, "shift"));
            if (sounds.Count > 0)
            {
                actions.AddRange(WorldSoundEdits.MovePositions(sounds, out var problems));
                report.Notes.AddRange(problems);
            }
            var poles = objects.Count(o => o.Source is TelepoleObj);
            if (poles > 0) report.Notes.Add("The start and end points of " + poles + " telegraph pole line(s) stay in the .w file as they were.");
            if (paths != null) { paths.Redo(); actions.Add(paths); }
            if (trains != null) { trains.Redo(); actions.Add(trains); }
            var log = new TileShiftAction(tiles.ToList(), by);
            log.Redo();
            actions.Add(log);
            EditHistory.Done(new GroupAction(label, actions));
            OreLog.Step(string.Format(System.Globalization.CultureInfo.InvariantCulture, "Tile shift: {0}{1} by {2:0.###} east, {3:0.###} north, {4:0.###} up: {5} objects, {6} sounds, {7} sections, {8} nodes, {9} track items",
                NameOf(tiles), tiles.Count == 1 ? "" : " (" + string.Join(", ", tiles.Take(30).Select(t => t.X + " " + t.Z)) + (tiles.Count > 30 ? ", ..." : "") + ")", by.X, by.Z, by.Y, objects.Count, sounds.Count, report.Sections, report.Nodes, report.Items));
            return report;
        }

        /// <summary>UI thread, right after ShiftTiles: the joints of those tiles are repaired, in the same undo step. Null = there were none.</summary>
        public List<TdbRebuildResult> RepairAfterShift(HashSet<(int X, int Z)> tiles)
        {
            var results = RepairBorderJoints(tiles);
            if (results != null) EditHistory.CombineLast(2, "shift of " + NameOf(tiles));
            return results;
        }

        bool LookedForLeftBehind;
        static readonly System.Text.RegularExpressions.Regex PlaceInFile = new System.Text.RegularExpressions.Regex(@"\bPosition\s*\(\s*(\S+)\s+\S+\s+(\S+?)\s*\)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant | System.Text.RegularExpressions.RegexOptions.Compiled);

        /// <summary>Once in a session: moved tiles whose saved .w file has an object past the border (builds up to 142 left signals and posts there).</summary>
        void FindLeftBehind()
        {
            if (LookedForLeftBehind) return;
            LookedForLeftBehind = true;
            TileShiftStore.Open(Viewer.Simulator.RoutePath);
            bool Past(string number) => float.TryParse(number, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) && Math.Abs(v) > TileBorder.Half;
            foreach (var tile in TileShiftStore.Tiles.Keys)
            {
                if (ShiftedFiles.Contains(tile)) continue;
                try
                {
                    var file = new System.IO.FileInfo(WorldPathOf(tile.X, tile.Z));
                    if (!file.Exists || OnlineFiles.IsOnlineOnly(file)) continue;
                    if (PlaceInFile.Matches(System.IO.File.ReadAllText(file.FullName)).Any(m => Past(m.Groups[1].Value) || Past(m.Groups[2].Value))) ShiftedFiles.Add(tile);
                }
                catch (Exception error) when (error is System.IO.IOException || error is UnauthorizedAccessException) { OreLog.Step("Tile shift: tile " + tile.X + " " + tile.Z + " not read: " + error.Message); }
            }
        }

        /// <summary>UI thread, before a save: objects of shifted tiles that lie past the border of their .w file's tile go to the tile they
        /// stand in, marked with the tile they started in. Track in the databases keeps its place there and gets its new tile and UiD.
        /// One undo step of its own. Returns how many went.</summary>
        public int SettleShifted()
        {
            if (RouteAccess.ReadOnly || TdbSession.Working) return 0;
            FindLeftBehind();
            if (ShiftedFiles.Count == 0) return 0;
            List<EditorObject> crossing;
            lock (Lock)
                crossing = ShiftedFiles.SelectMany(t => GetTile(t.X, t.Z)).Where(o => !o.Deleted && !o.IsSound && o.Source?.Position != null
                    && TileBorder.Outside(o.Source.Position.X, o.Source.Position.Z) && StaysInTile(o, true) == null && ShiftHome(o) != null
                    && (TdbSession.Ready || !TdbSession.IsTrackPiece(o.Source))).ToList();
            var swaps = new List<TileSwap>();
            foreach (var from in crossing)
            {
                var swap = PlanSwap(from, crossing, swaps, out var why);
                if (swap != null) swaps.Add(swap);
                else OreLog.Step("Tile shift: " + from.Kind + " " + from.Source.UID + " stays in " + from.WorldFileName + ": " + why);
            }
            if (swaps.Count == 0) return 0;
            var names = new Dictionary<PieceKey, PieceKey>();
            foreach (var s in swaps)
            {
                var key = new PieceKey(s.From.TileX, s.From.TileZ, (int)s.From.Source.UID);
                if (TdbSession.IsTrackPiece(s.From.Source) && TdbSession.Settled(key)) names[key] = new PieceKey(s.To.TileX, s.To.TileZ, (int)s.To.Source.UID);
            }
            var actions = new List<IEditAction>();
            if (names.Count > 0)
            {
                var undo = TdbSession.EditNow("tiles of shifted track", (tdb, rdb) => new[] { tdb, rdb }.Where(m => m != null).Sum(m => TileShift.Rename(m, names)) > 0);
                if (undo != null) actions.Add(undo);
            }
            var move = new CrossTileAction(this, swaps);
            move.Redo();
            actions.Add(move);
            foreach (var s in swaps) ShiftedFiles.Add((s.To.TileX, s.To.TileZ));
            EditHistory.Done(new GroupAction("new tile of " + swaps.Count + " shifted object(s)", actions));
            OreLog.Step("Tile shift: " + swaps.Count + " object(s) went to the tile they stand in, " + names.Count + " of them track in the databases");
            return swaps.Count;
        }

        static readonly System.Text.RegularExpressions.Regex MarkedFlags = new System.Text.RegularExpressions.Regex(@"\bStaticFlags\s*\(\s*[0-9a-f]{7}[1-9]\s*\)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant | System.Text.RegularExpressions.RegexOptions.Compiled);

        /// <summary>The tiles whose .w file on disk has a marked object. Files that are only online are counted, not read.</summary>
        public static List<(int X, int Z)> MarkedFiles(string worldFolder, Func<System.IO.FileInfo, bool> onlineOnly, out int skipped)
        {
            var found = new System.Collections.Concurrent.ConcurrentBag<(int, int)>();
            var notRead = 0;
            var folder = new System.IO.DirectoryInfo(worldFolder);
            if (folder.Exists)
                System.Threading.Tasks.Parallel.ForEach(folder.GetFiles("*.w"), new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Math.Min(4, Environment.ProcessorCount) }, file =>
                {
                    var name = file.Name;
                    if (name.Length != 17 || !int.TryParse(name.Substring(1, 7), System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out var x)
                        || !int.TryParse(name.Substring(8, 7), System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out var z)) return;
                    if (onlineOnly(file)) { System.Threading.Interlocked.Increment(ref notRead); return; }
                    if (MarkedFlags.IsMatch(System.IO.File.ReadAllText(file.FullName))) found.Add((x, z));
                });
            skipped = notRead;
            return found.OrderBy(t => t).ToList();
        }

        /// <summary>UI thread, after the last tile: takes the marks off every object and empties the list of moved tiles. One undo step.
        /// Returns how many objects had a mark.</summary>
        public int FinishShifting(out int skipped)
        {
            var tiles = new HashSet<(int X, int Z)>(MarkedFiles(System.IO.Path.Combine(Viewer.Simulator.RoutePath, "WORLD"), OnlineFiles.IsOnlineOnly, out skipped));
            var objects = new List<EditorObject>(); var befores = new List<ObjectState>(); var afters = new List<ObjectState>();
            lock (Lock)
            {
                foreach (var tile in Tiles.Where(t => t.Value.Any(o => !o.Deleted && !o.IsSound && TileMark.Of(o.Source.StaticFlags) != 0))) tiles.Add(tile.Key);
                foreach (var o in tiles.SelectMany(t => GetTile(t.X, t.Z)).Where(o => !o.Deleted && !o.IsSound && TileMark.Of(o.Source.StaticFlags) != 0).ToList())
                {
                    var before = ObjectState.Capture(o.Source);
                    o.Source.StaticFlags = TileMark.With(o.Source.StaticFlags, o.TileX, o.TileZ, null);
                    objects.Add(o); befores.Add(before); afters.Add(ObjectState.Capture(o.Source));
                    Commit(o, before);
                }
            }
            var list = new ShiftListAction();
            list.Redo();
            if (objects.Count == 0) TileShiftStore.Save();   // nothing else to save: the empty list is written now
            else EditHistory.Done(new GroupAction("finish of tile shifting", new List<IEditAction> { new RaiseAction(this, objects, befores, afters, "unmark"), list }));
            OreLog.Step("Tile shift: finished, " + objects.Count + " mark(s) taken off");
            return objects.Count;
        }

        sealed class ShiftListAction : IEditAction
        {
            readonly Dictionary<(int X, int Z), Vector3> Before = TileShiftStore.Tiles.ToDictionary(t => t.Key, t => t.Value);
            public string Description => "finish of tile shifting";
            public void Undo() => TileShiftStore.Replace(Before);
            public void Redo() => TileShiftStore.Replace(new Dictionary<(int X, int Z), Vector3>());
        }

        /// <summary>The list of moved tiles follows Undo and Redo.</summary>
        sealed class TileShiftAction : IEditAction
        {
            readonly List<(int X, int Z)> Tiles;
            readonly Vector3 By;
            public TileShiftAction(List<(int X, int Z)> tiles, Vector3 by) { Tiles = tiles; By = by; }
            public string Description => "shift of " + NameOf(Tiles);
            public void Undo() => TileShiftStore.Add(Tiles, -By);
            public void Redo() => TileShiftStore.Add(Tiles, By);
        }

        // ------------------------------------------------------------------ train paths

        sealed class PathShiftAction : IEditAction
        {
            readonly List<(string File, string Before, string After)> Files;
            public PathShiftAction(List<(string, string, string)> files) { Files = files; }
            public string Description => "shift of " + Files.Count + " train path(s)";
            public void Undo() => Give(false);
            public void Redo() => Give(true);
            void Give(bool after)
            {
                foreach (var (file, before, moved) in Files)
                    if (!PathEdits.Put(file, after ? before : moved, after ? moved : before))
                        OreLog.Step("Train path " + System.IO.Path.GetFileName(file) + " left as it is: it was changed since");
            }
        }

        /// <summary>The train paths as they are after the move; null when none is touched. Asked before anything moves.</summary>
        PathShiftAction PlanPathShift(HashSet<(int X, int Z)> tiles, Vector3 by, TileShiftReport report)
        {
            var folder = System.IO.Path.Combine(Viewer.Simulator.RoutePath, "PATHS");
            if (!TdbSession.Ready || TdbSession.Tdb == null || !System.IO.Directory.Exists(folder)) return null;
            var texts = new List<(string, string)>();
            foreach (var file in System.IO.Directory.GetFiles(folder, "*.pat"))
                try { texts.Add((file, PathEdits.Read(file))); }
                catch (Exception error) when (error is System.IO.IOException || error is UnauthorizedAccessException) { report.Notes.Add(System.IO.Path.GetFileName(file) + " could not be read, so it stays as it is."); }
            TileShiftStore.Open(Viewer.Simulator.RoutePath);
            var homeOf = HomeOf(MarkedRound(tiles.Union(TileShiftStore.Tiles.Keys)));
            PathShift.Result plan;
            lock (TdbSession.Lock)
                plan = PathShift.Plan(texts, new TrackIndex(TdbSession.Tdb, TdbSession.Catalog), homeOf, TileShiftStore.Tiles, tiles, by);
            report.Paths = plan.Files.Count; report.PathPoints = plan.Points; report.PathEarlier = plan.Earlier; report.PathOffTrack = plan.OffTrack;
            OreLog.Step("Tile shift: " + plan.Points + " points of " + plan.Files.Count + " train paths go along, " + plan.Earlier + " of them on tiles moved before, " + plan.OffTrack + " on no track");
            return plan.Files.Count == 0 ? null : new PathShiftAction(plan.Files);
        }

        /// <summary>UI thread: the train paths follow the tiles in the list that were moved without them. One undo step.</summary>
        public TileShiftReport BringPaths()
        {
            var report = new TileShiftReport();
            var action = PlanPathShift(new HashSet<(int X, int Z)>(), Vector3.Zero, report);
            if (action == null) return report;
            action.Redo();
            EditHistory.Done(action);
            return report;
        }

        // ------------------------------------------------------------------ spike paths

        sealed class SplineShiftAction : IEditAction
        {
            public readonly List<Spike> Spikes = new List<Spike>();
            public readonly List<(SplineRecord Record, bool Start)> Ends = new List<(SplineRecord, bool)>();
            readonly Vector3 By;
            public SplineShiftAction(Vector3 by) { By = by; }
            public string Description => "shift of spike paths";
            public void Undo() => Move(-By);
            public void Redo() => Move(By);
            void Move(Vector3 by)
            {
                TrackPose By_(TrackPose p) { p.P += by; return TrackGeometry.Normalize(p); }
                lock (SplineRecords)
                {
                    foreach (var s in Spikes)
                    {
                        var p = By_(new TrackPose(s.TileX, s.TileZ, s.P, 0, 0, 0));
                        s.TileX = p.TileX; s.TileZ = p.TileZ; s.P = p.P;
                    }
                    foreach (var (record, start) in Ends)
                        if (start) record.Start = By_(record.Start.Value); else record.End = By_(record.End.Value);
                    SplinesDirty = true;
                }
            }
        }

        /// <summary>The spikes that go along: those whose nearest object of the path is in one of the tiles. Null when there are none.</summary>
        SplineShiftAction PlanSplineShift(HashSet<(int X, int Z)> tiles, Vector3 by)
        {
            var around = new HashSet<(int X, int Z)>(Around(tiles));
            EnsureSplinesLoaded();
            List<SplineRecord> records;
            lock (SplineRecords) records = SplineRecords.ToList();
            var action = new SplineShiftAction(by);
            foreach (var record in records)
            {
                if (!record.Keys.Any(k => around.Contains((k.TileX, k.TileZ))) && !record.Objects.Any(o => around.Contains((o.TileX, o.TileZ)))) continue;
                var objects = ResolveSplineObjects(record).Where(o => o.Source?.Position != null).ToList();
                if (objects.Count == 0) continue;
                bool Along(int x, int z, Vector3 p)
                {
                    var near = objects.OrderBy(o => TrackGeometry.Delta(x, z, p, o.TileX, o.TileZ, new Vector3(o.Source.Position.X, o.Source.Position.Y, o.Source.Position.Z)).LengthSquared()).First();
                    return tiles.Contains(TileMark.Home(near.Source.StaticFlags, near.TileX, near.TileZ) ?? (near.TileX, near.TileZ));
                }
                action.Spikes.AddRange(record.Spikes.Where(s => Along(s.TileX, s.TileZ, s.P)));
                if (record.Start is TrackPose start && Along(start.TileX, start.TileZ, start.P)) action.Ends.Add((record, true));
                if (record.End is TrackPose end && Along(end.TileX, end.TileZ, end.P)) action.Ends.Add((record, false));
            }
            return action.Spikes.Count + action.Ends.Count > 0 ? action : null;
        }

        // ------------------------------------------------------------------ joints left between tiles

        /// <summary>Joints between tiles that lie apart, and open ends that meet, in both databases.</summary>
        public (int Apart, int Meeting) CountBorderJoints()
        {
            if (!TdbSession.Ready) return (0, 0);
            var homeOf = HomeOf(MarkedRound(TileShiftStore.Tiles.Keys));
            lock (TdbSession.Lock)
            {
                var all = new[] { TdbSession.Tdb, TdbSession.Rdb }.Where(m => m != null).SelectMany(m => TileShift.Joints(m, TdbSession.Catalog, TdbSession.Settings.JoinGap, homeOf)).ToList();
                return (all.Count(j => !j.Meets), all.Count(j => j.Meets));
            }
        }

        /// <summary>UI thread: rebuild the nodes round every joint between tiles that needs it. Pieces that lie apart get open ends, ends
        /// that meet are linked. One undo step; null when nothing was to be done.</summary>
        /// <param name="only">Only the joints of these tiles (after their move); null = all.</param>
        public List<TdbRebuildResult> RepairBorderJoints(HashSet<(int X, int Z)> only = null)
        {
            if (RouteAccess.ReadOnly || !TdbSession.Ready) return null;
            var results = new List<TdbRebuildResult>();
            var homeOf = HomeOf(MarkedRound(TileShiftStore.Tiles.Keys));
            var undo = TdbSession.EditNow("repair of joints between tiles", (tdb, rdb) =>
            {
                foreach (var (model, name) in new[] { (tdb, "Track database"), (rdb, "Road database") })
                {
                    if (model == null) continue;
                    var keys = new HashSet<PieceKey>(TileShift.Joints(model, TdbSession.Catalog, TdbSession.Settings.JoinGap, homeOf)
                        .Where(j => only == null || only.Contains(homeOf(j.A)) || only.Contains(homeOf(j.B))).SelectMany(j => new[] { j.A, j.B }));
                    var layouts = new List<PieceLayout>();
                    foreach (var tile in keys.GroupBy(k => (k.TileX, k.TileZ)))
                    {
                        var wanted = new HashSet<PieceKey>(tile);
                        foreach (var o in ObjectsInTile(tile.Key.TileX, tile.Key.TileZ))
                            if (TdbSession.IsTrackPiece(o.Source) && !o.IsSound && wanted.Contains(new PieceKey(o.TileX, o.TileZ, (int)o.Source.UID)) && TdbSession.PieceOf(o) is TrackPiece piece && !TdbSession.KeptOut(piece.Key))
                                layouts.Add(TrackPieces.Layout(piece, TdbSession.Catalog));
                    }
                    if (layouts.Count == 0) continue;
                    var result = TdbBuilder.Apply(model, TdbSession.Catalog, null, layouts, TdbSession.Settings);
                    model.Dirty = true;
                    result.Rows.Insert(0, new TdbReportRow { Kind = model.IsRoad ? "RDB" : "TDB", Text = result.Summary(name), IsProblem = false });
                    results.Add(result);
                }
                return results.Count > 0;
            });
            if (undo == null) return null;
            EditHistory.Done(undo);
            foreach (var row in results.SelectMany(r => r.Rows)) OreLog.Step("Joints between tiles: " + row);
            return results;
        }
    }
}
