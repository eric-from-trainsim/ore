// ORE - Other Route Editor
// File: Viewport/TdbSession.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-17 17:52 UTC  Created (P1). The editor's track and road databases: loaded in the background when the
//                         route opens, the Z key's pending toggles (a piece waiting to go into or out of the TDB or
//                         RDB; nothing is recalculated until Rebuild or Save), Rebuild pending / Rebuild whole route,
//                         Check TDB fixes, undo snapshots, and saving .tdb, .rdb, .tit and .rit with .bak backups.
//                         Open Rails keeps its own copy of the databases (signals, switches, camera snap) until
//                         File > Reopen.
//   2026-12-17 17:53 UTC  Check keeps the .w pieces it read, so its Add / Rebuild fixes find them without reading again.
//   2026-12-17 17:53 UTC  The 3D window's thread never waits for a long rebuild: PendingCount without the lock,
//                         StateText says "busy" instead of waiting, Z refused while Working.
//   2026-12-17 17:55 UTC  Rebuild / fix undo steps are queued and added to the edit history on the 3D window's thread
//                         (FlushHistory); the history is not thread safe.
//   2026-12-17 19:08 UTC  Storage layer: the databases are loaded, saved and snapshotted through the network store
//                         (ORE.Formats.RouteStores.Network, today MstsTrackNetworkStore; code moved there unchanged).
//   2026-12-17 20:36 UTC  User: TDB status is the lock. IsLocked(): a track piece in the TDB/RDB is locked; out of it,
//                         or pending, it can be moved / rotated / deleted. Z cycle for a piece in the database:
//                         remove -> re-add where it is now (Readd, orange, recalculated) -> back as saved (or remove
//                         again if it was moved). Pending pieces are read from their object at draw and rebuild time,
//                         so a moved piece goes in where it is now; a deleted pending add is dropped.
//   2026-12-17 21:22 UTC  ApproveJoins (rebuild report): near-miss joins approved as is are remembered with the network and the two
//                         pieces are rebuilt so the ends link, kink kept (user choice). One undo step.
//   2026-12-18 04:06 UTC  RebuildAll = MSTS style: every track / road piece in the .w files goes in, missing ones added
//                         (minus pending Z removes; user: always). Before, only pieces already in the databases were re-laid, so a
//                         damaged TDB (Packerland, ~6000 pieces missing) came back unchanged.
//   2026-12-18 13:59 UTC  P3: AddPlaced marks newly laid track pieces pending add (orange) without an undo step of its own:
//                         undoing the placement deletes the object, and a deleted pending add is dropped (Current), also from
//                         PendingCount (refreshed in FlushHistory).
//   2026-12-18 14:10 UTC  P3: the route's dynamic track sections (<route>\TSECTION.DAT, RouteTsection) load with the databases;
//                         UseDynamicSections numbers new Dyntrack sections (re
//   2026-12-26 23:09 UTC  Settled: a piece in a database with nothing waiting (tile shift).using identical ones) and tells the catalog;
//                         SaveRouteTsection writes the file with a .bak (File > Save, before the .w files).
//   2026-12-19 00:49 UTC  DeleteItems (check list trash can).

//   2026-12-20 14:35 UTC  User: Z on a mixed selection (some pieces in / pending in, some out) follows the majority: all go out
//                         when most show a line, else all go in; one-state selections keep the per-piece cycle. Alt+Z =
//                         ToggleNode: every piece of the selected pieces' vector nodes out of the database, Alt+Z again =
//                         back as saved.
//   2026-12-20 14:36 UTC  User: ties (e.g. equal in / out) follow the last clicked piece (focus). Alt+Z leaves out multi-path
//                         pieces (junctions, crossings) whose other paths belong to other track nodes, and says so.
//   2026-12-20 14:37 UTC  User: lowest denominator. A multi-path piece (junction, crossing) counts as in only when every one of its
//                         paths is in the database (FullyIn, by TrVectorSection path flag); a tie sends all out (no focus
//                         tie-break).
//   2026-12-20 14:37 UTC  User (replaces majority / lowest denominator): highest denominator. Mixed selection: any piece in the
//                         database as saved -> Z takes all out; else (pending + out) -> Z makes all pending. A junction /
//                         crossing with any path in the database counts as in. Alt+Z: any in -> all out, else back as saved.
//   2026-12-20 18:25 UTC  EXPERIMENTAL spike switches: SwitchShapes (route OpenRails\TSECTION.DAT, 200000 up, kept out of the dynamic // EXPERIMENTAL-SPIKESWITCH
//                         track numbering), SwitchOverlays (overlay dyntracks kept out of ReadRoute), AddSwitchShape, SaveSwitchShapes. // EXPERIMENTAL-SPIKESWITCH
//   2026-12-20 22:52 UTC  Spike switch loading (EXPERIMENTAL) has its own try/catch: a failure there is logged and no longer
//                         stops the editor's track database copy (and so the TDB lines) from loading.
//   2026-12-21 04:25 UTC  Check also collects the .w item objects (WorldItemRef) for the "item id missing or placeholder" finding.
//   2026-12-21 12:50 UTC  User (UB_MidDivision check): spike switch overlay dynamic tracks can never go in the TDB. Z and Alt+Z skip
//                         them (and say so), AddPlaced, Check fixes and both rebuilds leave them out, and a whole-route rebuild
//                         takes out overlays that an earlier build let in. // EXPERIMENTAL-SPIKESWITCH
//   2026-12-21 13:14 UTC  User: Check TDB finds dynamic track overlays (TrackOverlays.Find) and its fix "leave out of database"
//                         lists them in <route>\ORE-overlays.txt (Overlays, saved by SaveOverlays before the .w files) and
//                         takes them out. KeptOut covers both lists; undo of a Check fix restores the list too.
//   2026-12-24 19:07 UTC  Spike switch entries whose overlays are gone, or whose numbers other track has now, are forgotten at load and // EXPERIMENTAL-SPIKESWITCH
//                         when track is placed: they kept new track out of the TDB. // EXPERIMENTAL-SPIKESWITCH
//   2026-12-24 21:21 UTC  Smooth angle / dynamic track: the catalog learns the mirror of every new curve at once, not only at the next
//                         start (curves run backwards were stored turning the wrong way: gaps, "no mirror section").
//                         Rebuilds write dynamic track sections missing from every tsection.dat into the route's file.
//   2026-12-24 21:24 UTC  NodePieces: every piece on the selected pieces' track nodes (right-click > Select all track on this node).
//   2026-12-24 22:42 UTC  Dynamic switches: shape files waiting to be saved count as unsaved.
//   2026-12-25 23:32 UTC  User: some spike paths had no post at their end. A new piece that gets a number listed in ORE-overlays.txt (from an
//                         overlay that is gone) is no overlay: it takes part in snapping and goes in the TDB.
//   2026-12-26 00:44 UTC  User: roads can be deleted without their RDB lines (CanDeleteRoad). A whole-route rebuild keeps those lines, and new objects
//                         never get a UiD the databases still name in that tile (HighestUidIn).
//   2026-12-26 01:53 UTC  User: the wheel moved the selected track piece and the camera. IsLocked said "locked" whenever the databases were busy
//                         for a moment, so some notches went to the camera. It now gives the last sure answer then; WasMovable for the wheel.
//   2026-12-26 02:17 UTC  User: deleting a road removes its RDB lines too, without Z first (TakeRoadsOut). A whole-route rebuild no longer keeps lines of
//                         deleted roads.
//   2026-12-26 14:12 UTC  User: join angle default 5 degrees (was 1).
//   2026-12-26 14:17 UTC  User: track on top of track makes new nodes. The whole-route rebuild leaves out track missing from the TDB that lies exactly on
//                         track that is in it (a report row names each).
//   2026-12-26 15:31 UTC  User: exact overlaps may be decorative and are left out without a report row; roads too.
//   2026-12-26 15:45 UTC  User: overlaps are listed as information, in the rebuild report and in Check TDB.
//   2026-12-26 15:54 UTC  User: smoothing of small gaps (trackSmoothJoints, trackSmoothGap).
//   2026-12-28 17:26 UTC  Check, RebuildAll, RebuildPending and Fix tell their part of the work (WorkProgress).
//   2026-12-28 17:45 UTC  Check lists a folder with track profiles under a wrong name (ProfileFolder).
//   2026-12-29 14:09 UTC  Switch shapes from before are brought into the route (SwitchesToRename).
//   2026-12-29 22:46 UTC  User: CanReadd / Readd, a clicked track piece that is not in the TDB goes in.
//   2026-12-30 04:48 UTC  User: Tools > Clean up tsection.dat: FindUnusedSections, RemoveSections (undoable); a save brings back what undone edits use again.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Orts.Formats.Msts;
using Orts.Simulation;
using ORE.TrackDb;

namespace Orts.Viewer3D
{
    public static class TdbSession
    {
        /// <summary>Include = add; Exclude = take out; Readd = take out and add again where the piece is now (recalculated).</summary>
        public enum Pending { Include, Exclude, Readd }

        /// <summary>Held while the databases are read or changed.</summary>
        public static readonly object Lock = new object();

        public static TsectionCatalog Catalog { get; private set; }
        /// <summary>The track and road databases as loaded from the network store (ORE.Formats).</summary>
        public static ORE.Formats.TrackNetworkSet Network { get; private set; }
        public static TdbModel Tdb => Network?.Tdb;
        public static TdbModel Rdb => Network?.Rdb;
        public static string RoutePath { get; private set; }

        public static volatile bool Ready;
        public static volatile bool Busy;
        public static string LoadError;

        /// <summary>Pieces waiting to go into (Include) or out of (Exclude) their database.</summary>
        static readonly Dictionary<PieceKey, (Pending State, TrackPiece Piece)> PendingPieces = new Dictionary<PieceKey, (Pending, TrackPiece)>();
        static HashSet<PieceKey> InTdb = new HashSet<PieceKey>(), InRdb = new HashSet<PieceKey>();

        /// <summary>Goes up on every change, so the lines are drawn again.</summary>
        public static int Version;

        /// <summary>Undo steps made on a background thread, added to the history on the 3D window's thread (FlushHistory).</summary>
        static readonly System.Collections.Concurrent.ConcurrentQueue<IEditAction> HistoryQueue = new System.Collections.Concurrent.ConcurrentQueue<IEditAction>();
        static void QueueHistory(IEditAction action) => HistoryQueue.Enqueue(action);

        /// <summary>3D window's thread, every frame: move queued undo steps into the edit history.</summary>
        public static void FlushHistory()
        {
            while (HistoryQueue.TryDequeue(out var action))
                EditHistory.Done(action);
            if (PendingObjects.Count > 0) RefreshDeletedPending();
        }

        /// <summary>Report of the last rebuild (shown by the editor), cleared when read.</summary>
        public static List<TdbRebuildResult> LastResults;

        public static TdbSettings Settings => new TdbSettings
        {
            JoinGap = ORE.EditorSettings.Current.GetFloat("tdbJoinGap", 0.19f),
            JoinHeadingDegrees = ORE.EditorSettings.Current.GetFloat("tdbJoinAngle", 5f),
            RelandDistance = ORE.EditorSettings.Current.GetFloat("tdbRelandDistance", 0.5f),
            ApprovedJoins = Network?.ApprovedJoins ?? new HashSet<string>(),
            CrossingHeightTolerance = ORE.EditorSettings.Current.GetFloat("crossingHeightTolerance", 0.5f),
            SmoothJoints = ORE.EditorSettings.Current.GetBool("trackSmoothJoints", true),
            SmoothGap = ORE.EditorSettings.Current.GetFloat("trackSmoothGap", 0.15f),
        };

        /// <summary>No lock: read by the 3D window's thread while a long rebuild may hold Lock.</summary>
        public static int PendingCount => PendingPieces.Count - DeletedPendingAdds;
        static volatile int DeletedPendingAdds;

        /// <summary>The editor object of each toggled piece, so a piece moved after its Z is used where it is now.</summary>
        static readonly Dictionary<PieceKey, EditorObject> PendingObjects = new Dictionary<PieceKey, EditorObject>();

        static bool Adds(Pending state) => state == Pending.Include || state == Pending.Readd;
        static bool Removes(Pending state) => state == Pending.Exclude || state == Pending.Readd;

        /// <summary>The pending piece as it is now (moved pieces are read again from their object); null when its object was deleted.</summary>
        static TrackPiece Current(PieceKey key, TrackPiece saved)
        {
            if (!PendingObjects.TryGetValue(key, out var obj)) return saved;
            if (obj.Deleted) return null;
            return PieceOf(obj) ?? saved;
        }

        /// <summary>Lock rule (user): a track piece in the TDB / RDB can't be moved, rotated or deleted; a piece out of it
        /// (or waiting to be taken out or added) can. Locked while the databases are not loaded.</summary>
        public static bool IsLocked(EditorObject obj)
        {
            if (obj?.Source == null || !IsTrackPiece(obj.Source)) return false;
            if (!Ready) return true;
            var key = new PieceKey(obj.TileX, obj.TileZ, (int)obj.Source.UID);
            // Busy: the last sure answer, not "locked", or a move in progress stutters. During a rebuild nothing moves.
            if (!System.Threading.Monitor.TryEnter(Lock)) return Working || !LastMovable.ContainsKey(key);
            try
            {
                var locked = !PendingPieces.ContainsKey(key) && (InTdb.Contains(key) || InRdb.Contains(key));
                if (locked) LastMovable.TryRemove(key, out _); else LastMovable[key] = true;
                return locked;
            }
            finally
            {
                System.Threading.Monitor.Exit(Lock);
            }
        }

        /// <summary>Track pieces that IsLocked found movable when it last could look.</summary>
        static readonly System.Collections.Concurrent.ConcurrentDictionary<PieceKey, bool> LastMovable = new System.Collections.Concurrent.ConcurrentDictionary<PieceKey, bool>();

        /// <summary>A track piece that could be moved when last looked at, also while the databases are busy: the wheel stays with it.</summary>
        public static bool WasMovable(EditorObject obj) =>
            obj?.Source != null && !obj.Deleted && IsTrackPiece(obj.Source) && LastMovable.ContainsKey(new PieceKey(obj.TileX, obj.TileZ, (int)obj.Source.UID));

        /// <summary>Set while Rebuild / Check / Fix work runs in the background (Z waits for it).</summary>
        public static volatile bool Working;
        public static bool DatabasesChanged => (Tdb?.Dirty ?? false) || (Rdb?.Dirty ?? false) || (Network?.JoinsDirty ?? false);
        /// <summary>For the unsaved-changes count: pending toggles plus one for rebuilt databases.</summary>
        public static int UnsavedCount => PendingCount + (DatabasesChanged ? 1 : 0) + (DynamicSectionsChanged ? 1 : 0) + (SwitchShapesChanged ? 1 : 0) + (OverlaysChanged ? 1 : 0); // EXPERIMENTAL-SPIKESWITCH: SwitchShapesChanged

        // ---------------------------------------------------------------- loading

        public static void StartLoading(Simulator simulator)
        {
            if (Ready || Busy) return;
            Busy = true;
            var routePath = simulator.RoutePath;
            var basePath = simulator.BasePath;
            var tsection = simulator.TSectionDat;
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    var catalog = new TsectionCatalog(tsection, TsectionCatalog.FilesFor(routePath, basePath));
                    var maxSection = tsection?.TrackSections?.Keys.DefaultIfEmpty(0u).Max() ?? 0u;
                    // Spike switch shapes (200000 up, route OpenRails\TSECTION.DAT) don't move ordinary dynamic track numbers.
                    var maxShape = Math.Max(tsection?.TrackShapes?.Keys.Where(k => k < SpikeSwitchShapes.FirstId).DefaultIfEmpty(0u).Max() ?? 0u, // EXPERIMENTAL-SPIKESWITCH
                        tsection?.TSectionIdx?.TrackPaths?.Keys.Where(k => k < SpikeSwitchShapes.FirstId).DefaultIfEmpty(0u).Max() ?? 0u); // EXPERIMENTAL-SPIKESWITCH
                    var routeTsection = RouteTsection.Load(routePath, maxSection, maxShape);
                    foreach (var problem in routeTsection.Problems)
                        ORE.OreLog.Step("Route TSECTION.DAT: " + problem);
                    foreach (var geom in routeTsection.Geoms)
                        catalog.AddDynamicSection(geom);
                    // EXPERIMENTAL-SPIKESWITCH begin: never stops the track database from loading.
                    SpikeSwitchShapes switchShapes = null;
                    SpikeSwitchOverlays switchOverlays = null;
                    try
                    {
                        switchShapes = SpikeSwitchShapes.Load(routePath, basePath);
                        foreach (var problem in switchShapes.Problems)
                            ORE.OreLog.Step("OpenRails TSECTION.DAT: " + problem);
                        switchShapes.RegisterAll(catalog);
                        switchOverlays = SpikeSwitchOverlays.Load(routePath);
                        // Entries of switches that are gone must not keep other track out of the database.
                        var forgotten = switchOverlays.Check((tileX, tileZ) =>
                        {
                            var file = Path.Combine(routePath, "WORLD", TrackPieces.WorldFileName(tileX, tileZ));
                            try { return !File.Exists(file) || ORE.OnlineFiles.IsOnlineOnly(new FileInfo(file)) ? null : TrackPieces.Read(file, catalog); }
                            catch (Exception) { return null; }
                        }, switchShapes);
                        if (forgotten > 0) ORE.OreLog.Step("Spike switches: " + forgotten + " overlay(s) no longer in the .w files forgotten");
                        TrackPieces.NotInDatabase = switchOverlays.IsOverlay;
                    }
                    catch (Exception error)
                    {
                        ORE.OreLog.Step("Spike switches: could not load (track database still loads, switches can't be saved): " + error);
                        if (switchShapes != null) switchShapes.Unreadable = true;
                    }
                    // EXPERIMENTAL-SPIKESWITCH end
                    TrackOverlays overlays;
                    try
                    {
                        overlays = TrackOverlays.Load(routePath);
                    }
                    catch (Exception error)
                    {
                        ORE.OreLog.Step("Overlays: could not read " + TrackOverlays.FileName + ": " + error.Message);
                        overlays = new TrackOverlays();
                    }
                    TrackPieces.NotInDatabase = k => overlays.Contains(k) || (switchOverlays?.IsOverlay(k) ?? false); // EXPERIMENTAL-SPIKESWITCH: switch part
                    var store = ORE.Formats.RouteStores.Network;
                    var set = store.Load(routePath);
                    foreach (var problem in set.Problems)
                        ORE.OreLog.Step("TDB: " + problem);
                    var renames = new List<(PieceKey Key, string FileName)>();
                    if (switchShapes != null && switchShapes.Shapes.Count > 0 && set.Tdb != null && !ORE.Formats.RouteAccess.ReadOnly) // EXPERIMENTAL-SPIKESWITCH: switches from before, or a renamed route folder
                        try
                        {
                            renames = switchShapes.BringIntoRoute(
                                set.Tdb.AllNodes.SelectMany(n => n.Sections).Where(s => s.ShapeIndex >= SpikeSwitchShapes.FirstId).Select(s => (s.Piece.TileX, s.Piece.TileZ)),
                                (tileX, tileZ) =>
                                {
                                    var file = Path.Combine(routePath, "WORLD", TrackPieces.WorldFileName(tileX, tileZ));
                                    try { return File.Exists(file) ? TrackPieces.Read(file, catalog) : null; }
                                    catch (Exception error) { ORE.OreLog.Step("Spike switches: could not read " + file + ": " + error.Message); return null; }
                                }, catalog);
                        }
                        catch (Exception error) { ORE.OreLog.Step("Spike switches: shapes not brought into the route: " + error); }
                    lock (Lock)
                    {
                        RoutePath = routePath;
                        Catalog = catalog;
                        DynamicSections = routeTsection;
                        SwitchShapes = switchShapes; // EXPERIMENTAL-SPIKESWITCH
                        SwitchOverlays = switchOverlays; // EXPERIMENTAL-SPIKESWITCH
                        Network = set;
                        SwitchesToRename = renames;
                        var used = new[] { set.Tdb, set.Rdb }.Where(m => m != null).SelectMany(m => m.AllNodes).Where(n => n.Kind == TdbNodeKind.Vector).SelectMany(n => n.Sections).ToList();
                        routeTsection.Reserve(used.Select(s => s.SectionIndex), used.Select(s => s.ShapeIndex).Where(k => k < SpikeSwitchShapes.FirstId)); // EXPERIMENTAL-SPIKESWITCH: FirstId
                        Overlays = overlays;
                        RefreshSets();
                        Ready = Tdb != null;
                        if (Tdb == null) LoadError = "the route has no .tdb file";
                        Version++;
                    }
                    ORE.OreLog.Step(string.Format(CultureInfo.InvariantCulture, "TDB: editor copy loaded from {0} ({1} track nodes, {2} road nodes)",
                        store.Name, Tdb?.Nodes.Count - 1 ?? 0, Rdb?.Nodes.Count - 1 ?? 0));
                    ORE.OreLog.Step(ORE.Formats.RouteStores.Describe());
                }
                catch (Exception error)
                {
                    LoadError = error.Message;
                    ORE.OreLog.Step("TDB: could not load the track database for editing: " + error);
                }
                finally
                {
                    Busy = false;
                }
            });
        }

        /// <summary>Spike switch overlay dynamic track: drawn only, never a TDB piece.</summary>
        public static bool KeptOut(PieceKey key) => (Overlays?.Contains(key) ?? false) || SwitchOverlays?.IsOverlay(key) == true; // EXPERIMENTAL-SPIKESWITCH: switch part

        /// <summary>A spike switch's junction or overlay: ORE-spikeswitches.txt names it by tile and UiD.</summary>
        public static bool IsSwitchPart(PieceKey key) => SwitchOverlays?.Names(key) == true; // EXPERIMENTAL-SPIKESWITCH

        /// <summary>Dynamic tracks that only draw rails on other track (&lt;route&gt;\ORE-overlays.txt).</summary>
        public static TrackOverlays Overlays { get; private set; }
        public static bool OverlaysChanged => Overlays?.Dirty ?? false;

        /// <summary>File > Save: ORE-overlays.txt when Check TDB fixes added to it.</summary>
        public static (bool Ok, string Backup, string Problem) SaveOverlays()
        {
            if (Overlays == null || !Overlays.Dirty) return (true, null, null);
            lock (Lock)
            {
                var ok = Overlays.Save(out var backup, out var error);
                return (ok, backup, error);
            }
        }

        static void RefreshSets()
        {
            InTdb = Tdb?.Pieces() ?? new HashSet<PieceKey>();
            InRdb = Rdb?.Pieces() ?? new HashSet<PieceKey>();
        }

        // ---------------------------------------------------------------- route TSECTION.DAT (dynamic track)

        /// <summary>The route's dynamic track sections and paths (&lt;route&gt;\TSECTION.DAT).</summary>
        public static RouteTsection DynamicSections { get; private set; }
        public static bool DynamicSectionsChanged => DynamicSections?.Dirty ?? false;

        /// <summary>Route TSECTION.DAT numbers for a new Dyntrack's sections (identical ones reused); the catalog learns the new ones.</summary>
        public static (uint PathId, uint[] SectionIds) UseDynamicSections(IList<DynSection> sections)
        {
            if (DynamicSections == null) throw new InvalidOperationException("the track database is still loading; try again in a moment");
            lock (Lock)
            {
                var result = DynamicSections.Use(sections);
                LearnSections();
                return result;
            }
        }

        /// <summary>The catalog knows every section of the route's TSECTION.DAT, the mirrors of new curves included: without its
        /// mirror a curve that runs backwards on its track node was stored turning the wrong way.</summary>
        static void LearnSections()
        {
            if (Catalog == null || DynamicSections == null) return;
            foreach (var geom in DynamicSections.Geoms)
                Catalog.AddDynamicSection(geom);
        }

        /// <summary>Before a rebuild (Lock held): sections of dynamic track that no tsection.dat has go into the route's file.</summary>
        static void AddMissingSections(IEnumerable<TrackPiece> pieces, List<TdbRebuildResult> results)
        {
            if (DynamicSections == null || Catalog == null) return;
            var problems = new List<string>();
            var known = Catalog.Tsection?.TrackSections;
            var added = DynamicSections.AddMissing(pieces, id => known != null && known.ContainsKey(id), problems);
            LearnSections();
            if (added == 0 && problems.Count == 0) return;
            var result = new TdbRebuildResult();
            if (added > 0)
                result.Rows.Add(new TdbReportRow { Kind = "TSECTION", Text = added + " section(s) of dynamic track were missing from the route's tsection.dat and are added (written on Save); Open Rails needs them to follow this track", IsProblem = false });
            foreach (var p in problems)
                result.Rows.Add(new TdbReportRow { Kind = "TSECTION", Text = p, IsProblem = true });
            results.Add(result);
        }

        /// <summary>Spike switch TrackShapes (route OpenRails\TSECTION.DAT) and their overlays (ORE-spikeswitches.txt).</summary>
        public static SpikeSwitchShapes SwitchShapes { get; private set; } // EXPERIMENTAL-SPIKESWITCH
        public static SpikeSwitchOverlays SwitchOverlays { get; private set; } // EXPERIMENTAL-SPIKESWITCH

        /// <summary>Switch pieces whose .w name has to lead to the route's own SHAPES folder; the editor takes them over once.</summary>
        public static volatile List<(PieceKey Key, string FileName)> SwitchesToRename;

        /// <summary>A new spike switch shape (numbers from 200000) whose paths are these route dynamic sections.</summary>
        public static SpikeSwitchShapes.Shape AddSwitchShape(uint[] mainSections, uint[] divergingSections) // EXPERIMENTAL-SPIKESWITCH
        {
            if (SwitchShapes == null) throw new InvalidOperationException("the track database is still loading; try again in a moment"); // EXPERIMENTAL-SPIKESWITCH
            lock (Lock)
                return SwitchShapes.Add(mainSections, divergingSections, Catalog); // EXPERIMENTAL-SPIKESWITCH
        }

        /// <summary>File > Save: route OpenRails\TSECTION.DAT and ORE-spikeswitches.txt when spike switches were made.</summary>
        public static (bool Ok, string Backup, string Problem) SaveSwitchShapes() // EXPERIMENTAL-SPIKESWITCH
        {
            lock (Lock)
            {
                string backup = null, error = null;
                if (SwitchShapes != null && !SwitchShapes.Save(out backup, out error)) return (false, backup, error); // EXPERIMENTAL-SPIKESWITCH
                if (SwitchOverlays != null && SwitchOverlays.Dirty && !SwitchOverlays.Save(out var backup2, out error)) return (false, backup2, error); // EXPERIMENTAL-SPIKESWITCH
                return (true, backup, null);
            }
        }

        public static bool SwitchShapesChanged => (SwitchShapes?.Dirty ?? false) || (SwitchShapes?.FilesWaiting ?? false) || (SwitchOverlays?.Dirty ?? false); // EXPERIMENTAL-SPIKESWITCH

        static readonly System.Text.RegularExpressions.Regex LongNumber = new System.Text.RegularExpressions.Regex(@"(?<![\d.])\d{5,9}(?![\d.])");

        /// <summary>Numbers the databases use (Lock held): sections, and the shapes or paths they belong to.</summary>
        static void DatabaseNumbers(ISet<uint> sections, ISet<uint> paths)
        {
            foreach (var node in new[] { Tdb, Rdb }.Where(m => m != null).SelectMany(m => m.AllNodes))
            {
                paths.Add(node.ShapeIndex);
                foreach (var s in node.Sections) { sections.Add(s.SectionIndex); paths.Add(s.ShapeIndex); }
            }
            if (SwitchShapes != null) foreach (var shape in SwitchShapes.Shapes) { sections.UnionWith(shape.Main); sections.UnionWith(shape.Diverging); } // EXPERIMENTAL-SPIKESWITCH
        }

        /// <summary>What the route's tsection.dat has that no track uses: not the TDB, not the RDB, no .w file, no track shape of the route's
        /// OpenRails\TSECTION.DAT. Everything has to be saved before. problem = why it can't be told; then nothing may be taken out.</summary>
        public static RouteTsection.Removal FindUnusedSections(IEnumerable<ORE.WorldFileFacts> world, out string problem)
        {
            problem = null;
            var sections = new HashSet<uint>(); var paths = new HashSet<uint>();
            foreach (var w in world) { sections.UnionWith(w.Sections); paths.UnionWith(w.Shapes); }
            lock (Lock)
            {
                if (!Ready || DynamicSections == null) { problem = "the track database is not loaded"; return null; }
                if (DynamicSections.Problems.Count > 0) { problem = "the route's tsection.dat could not be read in full: " + DynamicSections.Problems[0]; return null; }
                var bad = new[] { Tdb, Rdb }.Where(m => m != null).SelectMany(m => m.ReadProblems).FirstOrDefault(p => p.StartsWith("track node", StringComparison.Ordinal) || p.StartsWith("no TrackDB", StringComparison.Ordinal));
                if (bad != null) { problem = "the track database could not be read in full: " + bad; return null; }
                if (Rdb == null && Directory.EnumerateFiles(RoutePath).Any(f => Path.GetExtension(f).Equals(".rdb", StringComparison.OrdinalIgnoreCase))) { problem = "the road database could not be read"; return null; }
                DatabaseNumbers(sections, paths);
                // Track shapes the route adds itself, also those ORE did not write: every number in the file may be a section.
                var folder = Directory.GetDirectories(RoutePath).FirstOrDefault(d => Path.GetFileName(d).Equals("OpenRails", StringComparison.OrdinalIgnoreCase));
                var file = folder == null ? null : Directory.GetFiles(folder).FirstOrDefault(f => Path.GetFileName(f).Equals("TSECTION.DAT", StringComparison.OrdinalIgnoreCase));
                if (file != null)
                    try
                    {
                        using (var reader = new StreamReader(file, System.Text.Encoding.UTF8, true))
                            foreach (System.Text.RegularExpressions.Match m in LongNumber.Matches(reader.ReadToEnd())) { var id = uint.Parse(m.Value, CultureInfo.InvariantCulture); sections.Add(id); paths.Add(id); }
                    }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { problem = file + ": " + e.Message; return null; }
                return DynamicSections.FindUnused(sections, paths);
            }
        }

        /// <summary>Takes them out of the route's tsection.dat, as one undo step. The file is written by the next save, .bak first.</summary>
        public static void RemoveSections(RouteTsection.Removal unused)
        {
            var action = new SectionsOutAction(unused);
            action.Redo();
            EditHistory.Done(action);
        }

        sealed class SectionsOutAction : IEditAction
        {
            readonly RouteTsection.Removal Unused;
            public SectionsOutAction(RouteTsection.Removal unused) { Unused = unused; }
            public string Description => "clean up tsection.dat";
            public void Undo() { lock (Lock) DynamicSections.PutBack(Unused); }
            public void Redo() { lock (Lock) DynamicSections.Remove(Unused); }
        }

        /// <summary>After a clean-up: undo may have brought back dynamic track whose sections were taken out. They go in again before anything is written.</summary>
        static void RestoreSections()
        {
            if (DynamicSections == null || !DynamicSections.AnyOut) return;
            var sections = new HashSet<uint>(); var paths = new HashSet<uint>();
            foreach (var tile in WorldEdits.Snapshot())
                foreach (var uid in tile.Value.Keys)
                    if (WorldEdits.AddedBlockText(tile.Key.Item1, tile.Key.Item2, uid) is string text)
                        try { ORE.WorldFileFacts.Numbers(text, paths, sections); } catch (InvalidDataException) { }
            int back;
            lock (Lock)
            {
                DatabaseNumbers(sections, paths);
                back = DynamicSections.RestoreUsed(sections, paths);
            }
            if (back > 0) ORE.OreLog.Step("Route TSECTION.DAT: " + back + " sections and paths are used again and stay");
        }

        /// <summary>File > Save: write &lt;route&gt;\TSECTION.DAT when new dynamic sections were made.</summary>
        public static (bool Ok, string Backup, string Problem) SaveRouteTsection()
        {
            RestoreSections();
            if (DynamicSections == null || !DynamicSections.Dirty) return (true, null, null);
            lock (Lock)
            {
                var ok = DynamicSections.Save(out var backup, out var error);
                return (ok, backup, error);
            }
        }

        // ---------------------------------------------------------------- state

        public static bool IsTrackPiece(WorldObject obj) => obj is TrackObj || obj is DyntrackObj;

        public static TrackPiece PieceOf(EditorObject obj)
        {
            if (Catalog == null || obj?.Source == null || !IsTrackPiece(obj.Source)) return null;
            return TrackPieces.FromWorldObject(obj.Source, obj.TileX, obj.TileZ, obj.WorldFileName, Catalog);
        }

        /// <summary>"in TDB", "pending include"... for the F2 window; null when the object is not a track piece.</summary>
        public static string StateText(EditorObject obj)
        {
            if (obj?.Source == null || !IsTrackPiece(obj.Source)) return null;
            if (!Ready) return Busy ? "TDB: loading..." : "TDB: not available" + (LoadError != null ? " (" + LoadError + ")" : "");
            var key = new PieceKey(obj.TileX, obj.TileZ, (int)obj.Source.UID);
            // Never wait here (UI timer): a whole-route rebuild can hold the lock for a while.
            if (!System.Threading.Monitor.TryEnter(Lock))
                return "TDB: busy...";
            try
            {
                var piece = PieceOf(obj);
                var db = piece != null && piece.IsRoad ? "RDB" : "TDB";
                if (PendingPieces.TryGetValue(key, out var p))
                    return db + ": " + (p.State == Pending.Include ? "pending add (orange line), can be moved"
                        : p.State == Pending.Readd ? "pending re-add where it is now (orange line, recalculated), can be moved"
                        : "pending remove (no line), can be moved");
                return db + ": " + ((piece?.IsRoad ?? false ? InRdb : InTdb).Contains(key) ? "in " + db + " (locked)" : "not in " + db + ", can be moved");
            }
            finally
            {
                System.Threading.Monitor.Exit(Lock);
            }
        }

        /// <summary>Pieces waiting to go in, with their layout (for the orange lines).</summary>
        public static List<PieceLayout> PendingIncludeLayouts()
        {
            lock (Lock)
                return PendingPieces.Where(p => Adds(p.Value.State)).Select(p => Current(p.Key, p.Value.Piece)).Where(p => p != null)
                    .Select(p => TrackPieces.Layout(p, Catalog)).ToList();
        }

        public static HashSet<PieceKey> PendingExcludeKeys()
        {
            lock (Lock)
                return new HashSet<PieceKey>(PendingPieces.Where(p => Removes(p.Value.State)).Select(p => p.Key));
        }

        // ---------------------------------------------------------------- Z toggle

        /// <summary>Z: flip each selected track piece in or out of its database (pending until rebuild or save).</summary>
        public static string Toggle(IList<EditorObject> objects, EditorObject focus = null)
        {
            if (!Ready) return Busy ? "The track database is still loading; try again in a moment." : "The track database could not be loaded" + (LoadError != null ? ": " + LoadError : ".");
            if (Working) return "The track database is being rebuilt or checked; try again when it has finished.";
            var changes = new List<(PieceKey Key, (Pending, TrackPiece)? Before, (Pending, TrackPiece)? After)>();
            var skipped = 0;
            var overlays = 0; // EXPERIMENTAL-SPIKESWITCH
            lock (Lock)
            {
                var pieces = new List<(EditorObject Obj, TrackPiece Piece, (Pending, TrackPiece)? Before, bool InDb)>();
                foreach (var obj in objects)
                {
                    var piece = PieceOf(obj);
                    if (piece == null || obj.Deleted) { skipped++; continue; }
                    if (KeptOut(piece.Key)) { overlays++; continue; } // EXPERIMENTAL-SPIKESWITCH
                    if (pieces.Any(x => x.Piece.Key == piece.Key)) continue;
                    (Pending, TrackPiece)? before = PendingPieces.TryGetValue(piece.Key, out var p) ? p : ((Pending, TrackPiece)?)null;
                    pieces.Add((obj, piece, before, (piece.IsRoad ? InRdb : InTdb).Contains(piece.Key)));
                }
                // User: highest denominator. Any piece in as saved -> all out; else any pending -> all pending.
                int Category((Pending, TrackPiece)? state, bool inDb) => state.HasValue ? (Adds(state.Value.Item1) ? 1 : 0) : (inDb ? 2 : 0);
                var categories = pieces.Select(x => Category(x.Before, x.InDb)).Distinct().ToList();
                var mixed = categories.Count > 1;
                var allOut = categories.Contains(2);
                foreach (var (obj, piece, before, inDb) in pieces)
                {
                    var key = piece.Key;
                    (Pending, TrackPiece)? after;
                    if (mixed)
                    {
                        var category = Category(before, inDb);
                        if (allOut ? category == 0 : category == 1) continue; // already where everything goes
                        if (allOut)
                            after = inDb ? (Pending.Exclude, piece) : ((Pending, TrackPiece)?)null;   // in / re-add -> remove, pending add -> as saved
                        else
                            after = inDb ? (Pending.Readd, piece) : (Pending.Include, piece);         // removed -> re-add, out -> add
                    }
                    // In the database: Z = remove, Z = re-add where it is now (recalculated), Z = back as saved
                    // (a piece moved since its first Z can't go back as saved, so it goes round remove / re-add).
                    // Not in the database: Z = add, Z = back as saved.
                    else if (!before.HasValue)
                        after = (inDb ? Pending.Exclude : Pending.Include, piece);
                    else if (before.Value.Item1 == Pending.Exclude)
                        after = (Pending.Readd, piece);
                    else if (before.Value.Item1 == Pending.Readd && obj.Edited)
                        after = (Pending.Exclude, piece);
                    else
                        after = null;
                    PendingObjects[key] = obj;
                    Set(key, after);
                    changes.Add((key, before, after));
                }
                Version++;
            }
            if (changes.Count == 0 && overlays > 0) // EXPERIMENTAL-SPIKESWITCH
                return "Overlay track (it only draws rails on other track: a spike switch overlay or listed in " + TrackOverlays.FileName + ") never goes in the track database.";
            return Report(changes, skipped) + (overlays > 0 ? " " + overlays + " overlay piece(s) skipped (never in the track database)." : ""); // EXPERIMENTAL-SPIKESWITCH
        }

        /// <summary>Does the piece show a line (in the database as saved, or waiting to be added / re-added)?</summary>
        static bool Shown((Pending, TrackPiece)? state, bool inDb) => state.HasValue ? Adds(state.Value.Item1) : inDb;

        /// <summary>Alt+Z: every piece of the vector nodes the selected pieces belong to goes out of the database; when
        /// most of them are already out, all go back as saved. objectsInTile reads a tile's objects.</summary>
        public static string ToggleNode(IList<EditorObject> objects, Func<int, int, List<EditorObject>> objectsInTile)
        {
            if (!Ready) return Busy ? "The track database is still loading; try again in a moment." : "The track database could not be loaded" + (LoadError != null ? ": " + LoadError : ".");
            if (Working) return "The track database is being rebuilt or checked; try again when it has finished.";
            var changes = new List<(PieceKey Key, (Pending, TrackPiece)? Before, (Pending, TrackPiece)? After)>();
            var skipped = 0;
            var nodeCount = 0;
            var keys = new HashSet<PieceKey>();
            var shared = new HashSet<PieceKey>();
            lock (Lock)
            {
                foreach (var obj in objects)
                {
                    var piece = PieceOf(obj);
                    if (piece == null || obj.Deleted) { skipped++; continue; }
                    var model = piece.IsRoad ? Rdb : Tdb;
                    if (model == null) continue;
                    foreach (var node in model.Nodes)
                        if (node != null && node.Kind == TdbNodeKind.Vector && node.Sections.Any(x => x.Piece == piece.Key))
                        {
                            nodeCount++;
                            foreach (var section in node.Sections)
                            {
                                // A multi-path piece (junction, crossing) whose other paths lie on other nodes stays in:
                                // taking it out would cut those nodes too.
                                if (section.Piece != piece.Key && model.Nodes.Any(n => n != null && n != node && n.Kind == TdbNodeKind.Vector && n.Sections.Any(x => x.Piece == section.Piece)))
                                {
                                    shared.Add(section.Piece);
                                    continue;
                                }
                                if (!KeptOut(section.Piece)) keys.Add(section.Piece); // EXPERIMENTAL-SPIKESWITCH: overlays stay out
                            }
                        }
                }
            }
            if (keys.Count == 0)
                return skipped > 0 && objects.Count == skipped ? "Alt+Z removes the whole track node of a selected track piece; no track piece is selected." : "The selected pieces are not on a track node in the database.";
            // The node's objects, read outside the lock (the selection takes its own lock).
            var found = new List<(PieceKey Key, EditorObject Obj)>();
            foreach (var tile in keys.GroupBy(k => (k.TileX, k.TileZ)))
            {
                var tileObjects = objectsInTile(tile.Key.TileX, tile.Key.TileZ);
                foreach (var key in tile)
                {
                    var o = tileObjects.FirstOrDefault(x => x.Source != null && (int)x.Source.UID == key.UiD && IsTrackPiece(x.Source));
                    if (o != null) found.Add((key, o));
                }
            }
            lock (Lock)
            {
                var pieces = new List<(EditorObject Obj, TrackPiece Piece, (Pending, TrackPiece)? Before, bool InDb)>();
                foreach (var (key, obj) in found)
                {
                    {
                        var piece = obj != null ? PieceOf(obj) : null;
                        if (piece == null) continue;
                        (Pending, TrackPiece)? before = PendingPieces.TryGetValue(piece.Key, out var p) ? p : ((Pending, TrackPiece)?)null;
                        pieces.Add((obj, piece, before, (piece.IsRoad ? InRdb : InTdb).Contains(piece.Key)));
                    }
                }
                // Any piece of the node in as saved: all out; else all back as saved.
                var remove = pieces.Any(x => !x.Before.HasValue && x.InDb);
                foreach (var (obj, piece, before, inDb) in pieces)
                {
                    (Pending, TrackPiece)? after = remove ? (inDb ? (Pending.Exclude, piece) : ((Pending, TrackPiece)?)null) : null;
                    if (before.HasValue == after.HasValue && (!before.HasValue || before.Value.Item1 == after.Value.Item1)) continue;
                    PendingObjects[piece.Key] = obj;
                    Set(piece.Key, after);
                    changes.Add((piece.Key, before, after));
                }
                Version++;
            }
            if (changes.Count == 0) return "Track node: nothing to change.";
            var sharedText = shared.Count > 0 ? " " + shared.Count + " junction / crossing piece(s) shared with other nodes left as they are (Z them by hand)." : "";
            return (nodeCount == 1 ? "Whole track node: " : "Whole track nodes (" + nodeCount + "): ") + Report(changes, 0) + sharedText;
        }

        /// <summary>Every piece on the vector nodes of these pieces (Select all track on this node). Switches and crossings that also
        /// lie on other nodes are left out and counted in shared, the given pieces themselves stay in. outside = pieces on no node.</summary>
        public static HashSet<PieceKey> NodePieces(IList<EditorObject> objects, out int nodes, out int shared, out List<EditorObject> outside)
        {
            var keys = new HashSet<PieceKey>();
            var seen = new HashSet<TdbNode>();
            var left = new HashSet<PieceKey>();
            outside = new List<EditorObject>();
            lock (Lock)
            {
                var given = objects.Select(o => (Obj: o, Piece: PieceOf(o))).Where(x => x.Piece != null).ToList();
                var givenKeys = new HashSet<PieceKey>(given.Select(x => x.Piece.Key));
                foreach (var road in new[] { false, true })
                {
                    var mine = given.Where(x => x.Piece.IsRoad == road).ToList();
                    var model = road ? Rdb : Tdb;
                    if (mine.Count == 0) continue;
                    // The nodes each piece lies on.
                    var on = new Dictionary<PieceKey, HashSet<TdbNode>>();
                    foreach (var node in model?.AllNodes.Where(n => n.Kind == TdbNodeKind.Vector) ?? Enumerable.Empty<TdbNode>())
                        foreach (var s in node.Sections)
                        {
                            if (!on.TryGetValue(s.Piece, out var list)) on[s.Piece] = list = new HashSet<TdbNode>();
                            list.Add(node);
                        }
                    foreach (var (obj, piece) in mine)
                    {
                        if (!on.TryGetValue(piece.Key, out var its)) { outside.Add(obj); continue; }
                        foreach (var node in its)
                            if (seen.Add(node))
                                foreach (var key in node.Sections.Select(s => s.Piece))
                                {
                                    if (on[key].Count > 1 && !givenKeys.Contains(key)) left.Add(key);
                                    else if (!KeptOut(key)) keys.Add(key);
                                }
                    }
                }
            }
            nodes = seen.Count;
            shared = left.Count;
            return keys;
        }

        static string Report(List<(PieceKey Key, (Pending, TrackPiece)? Before, (Pending, TrackPiece)? After)> changes, int skipped)
        {
            if (changes.Count == 0)
                return skipped > 0 ? "Z toggles track pieces in or out of the track database; no track piece is selected." : "Nothing selected.";
            EditHistory.Done(new TdbToggleAction(changes));
            var adds = changes.Count(c => c.After?.Item1 == Pending.Include);
            var readds = changes.Count(c => c.After?.Item1 == Pending.Readd);
            var removes = changes.Count(c => c.After?.Item1 == Pending.Exclude);
            var back = changes.Count(c => c.After == null);
            var parts = new List<string>();
            if (adds > 0) parts.Add(adds + " to add (orange)");
            if (readds > 0) parts.Add(readds + " to re-add where now (orange, recalculated)");
            if (removes > 0) parts.Add(removes + " to remove (no line)");
            if (back > 0) parts.Add(back + " back as saved");
            return "Track database: " + string.Join(", ", parts) + ". The TDB is rebuilt on Save or Tools > Rebuild TDB." + (skipped > 0 ? " " + skipped + " non-track object(s) skipped." : "");
        }

        /// <summary>P3: newly laid pieces go in as pending adds (orange). The placement's own undo deletes the object,
        /// which drops the pending add (Current returns null for a deleted object).</summary>
        public static void AddPlaced(IEnumerable<EditorObject> objects)
        {
            if (!Ready) return;
            lock (Lock)
            {
                foreach (var obj in objects)
                {
                    var piece = PieceOf(obj);
                    if (piece != null) SwitchOverlays?.Forget(piece.Key);   // a new piece is no overlay // EXPERIMENTAL-SPIKESWITCH
                    if (piece != null) Overlays?.Remove(piece.Key);
                    if (piece == null || KeptOut(piece.Key)) continue; // EXPERIMENTAL-SPIKESWITCH
                    PendingObjects[piece.Key] = obj;
                    // Back under a number the database still has (moved to another tile and back): out and in again.
                    PendingPieces[piece.Key] = ((piece.IsRoad ? InRdb : InTdb).Contains(piece.Key) ? Pending.Readd : Pending.Include, piece);
                }
                Version++;
            }
        }

        /// <summary>Is this track that a click may add: not in its database and not waiting to go in? Never waits (3D window's thread).</summary>
        public static bool CanReadd(EditorObject obj)
        {
            if (!Ready || Working || obj?.Source == null || obj.Deleted || !IsTrackPiece(obj.Source) || ORE.Formats.RouteAccess.ReadOnly) return false;
            if (!System.Threading.Monitor.TryEnter(Lock)) return false;
            try
            {
                var key = new PieceKey(obj.TileX, obj.TileZ, (int)obj.Source.UID);
                if (KeptOut(key)) return false;
                return PendingPieces.TryGetValue(key, out var p) ? !Adds(p.State) : !InTdb.Contains(key) && !InRdb.Contains(key);
            }
            finally
            {
                System.Threading.Monitor.Exit(Lock);
            }
        }

        /// <summary>User: a clicked track piece that is not in the database goes in (one undo step, as Z). near = the other track pieces
        /// round it: a piece lying exactly on track that is in stays out, it would only double the line. Null = nothing to say.</summary>
        public static string Readd(EditorObject obj, IEnumerable<TrackPiece> near, out bool added)
        {
            added = false;
            if (!CanReadd(obj)) return null;
            lock (Lock)
            {
                var piece = PieceOf(obj);
                if (piece == null || TrackPieces.Layout(piece, Catalog).Problem != null) return null;
                var db = piece.IsRoad ? "RDB" : "TDB";
                var there = near.Where(p => p.IsRoad == piece.IsRoad && p.Key != piece.Key
                    && (PendingPieces.TryGetValue(p.Key, out var state) ? Adds(state.State) : (p.IsRoad ? InRdb : InTdb).Contains(p.Key)));
                if (TrackOverlays.FindDuplicates(new[] { piece }, there, Catalog, true).Count > 0)
                    return "Not added to the " + db + ": it lies on other track. Z adds it anyway.";
                (Pending, TrackPiece)? before = PendingPieces.TryGetValue(piece.Key, out var p0) ? p0 : ((Pending, TrackPiece)?)null;
                (Pending, TrackPiece)? after = ((piece.IsRoad ? InRdb : InTdb).Contains(piece.Key) ? Pending.Readd : Pending.Include, piece);
                PendingObjects[piece.Key] = obj;
                Set(piece.Key, after);
                Version++;
                EditHistory.Done(new TdbToggleAction(new List<(PieceKey, (Pending, TrackPiece)?, (Pending, TrackPiece)?)> { (piece.Key, before, after) }));
                added = true;
                return "Added to the " + db + " (orange line). Ctrl+Z takes it back.";
            }
        }

        /// <summary>Does the saved track or road database name this tile and UiD?</summary>
        public static bool InDatabase(PieceKey key)
        {
            lock (Lock) return InTdb.Contains(key) || InRdb.Contains(key);
        }

        /// <summary>In a database, and not waiting to be added, taken out or replaced.</summary>
        public static bool Settled(PieceKey key)
        {
            lock (Lock) return (InTdb.Contains(key) || InRdb.Contains(key)) && !PendingPieces.ContainsKey(key);
        }

        /// <summary>The highest UiD the track and road databases name, in any tile.</summary>
        public static uint HighestUid()
        {
            lock (Lock) return (uint)Math.Max(0, InTdb.Concat(InRdb).Select(k => k.UiD).DefaultIfEmpty(0).Max());
        }

        /// <summary>The highest UiD the track and road databases name in one tile (0 = none). The sets are replaced, never changed,
        /// so no lock is needed.</summary>
        public static uint HighestUidIn(int tileX, int tileZ)
        {
            var highest = 0;
            foreach (var set in new[] { InTdb, InRdb })
                foreach (var key in set)
                    if (key.TileX == tileX && key.TileZ == tileZ && key.UiD > highest) highest = key.UiD;
            return (uint)highest;
        }

        /// <summary>User: a road in the RDB can be deleted without Z first; TakeRoadsOut takes its lines along.</summary>
        public static bool CanDeleteRoad(EditorObject obj)
        {
            if (!Ready || Working || obj?.Source == null || !IsTrackPiece(obj.Source)) return false;
            return InRdb.Contains(new PieceKey(obj.TileX, obj.TileZ, (int)obj.Source.UID)) && PieceOf(obj)?.IsRoad == true;
        }

        /// <summary>UI thread, before the objects are deleted: the roads among them that are in the RDB wait to be taken out of it, as after Z.
        /// Returns the undo step (not in the history yet), or null when there is none.</summary>
        public static IEditAction TakeRoadsOut(IEnumerable<EditorObject> objects)
        {
            var changes = new List<(PieceKey Key, (Pending, TrackPiece)? Before, (Pending, TrackPiece)? After)>();
            lock (Lock)
            {
                foreach (var obj in objects)
                {
                    if (!CanDeleteRoad(obj)) continue;
                    var piece = PieceOf(obj);
                    (Pending, TrackPiece)? before = PendingPieces.TryGetValue(piece.Key, out var p) ? p : ((Pending, TrackPiece)?)null;
                    if (before?.Item1 == Pending.Exclude) continue;
                    PendingObjects[piece.Key] = obj;
                    (Pending, TrackPiece)? after = (Pending.Exclude, piece);
                    Set(piece.Key, after);
                    changes.Add((piece.Key, before, after));
                }
                if (changes.Count > 0) Version++;
            }
            return changes.Count > 0 ? new TdbToggleAction(changes) : null;
        }

        /// <summary>Is the piece with this key waiting to be added (or re-added)?</summary>
        public static bool WaitsToBeAdded(PieceKey key)
        {
            lock (Lock) return PendingPieces.TryGetValue(key, out var p) && Adds(p.Item1);
        }

        /// <summary>Is the piece waiting to be added (or re-added)?</summary>
        public static bool IsPendingAdd(EditorObject obj)
        {
            if (obj?.Source == null) return false;
            lock (Lock)
                return PendingPieces.TryGetValue(new PieceKey(obj.TileX, obj.TileZ, (int)obj.Source.UID), out var p) && Adds(p.Item1);
        }

        /// <summary>Counts pending adds whose object was deleted (undone placements), so the unsaved count stays right.
        /// Called by the 3D window's thread now and then; never waits for the lock.</summary>
        public static void RefreshDeletedPending()
        {
            if (!System.Threading.Monitor.TryEnter(Lock)) return;
            try
            {
                DeletedPendingAdds = PendingPieces.Count(p => p.Value.Item1 == Pending.Include && PendingObjects.TryGetValue(p.Key, out var o) && o.Deleted);
            }
            finally
            {
                System.Threading.Monitor.Exit(Lock);
            }
        }

        static void Set(PieceKey key, (Pending, TrackPiece)? value)
        {
            if (value.HasValue) PendingPieces[key] = value.Value;
            else PendingPieces.Remove(key);
        }

        sealed class TdbToggleAction : IEditAction
        {
            readonly List<(PieceKey Key, (Pending, TrackPiece)? Before, (Pending, TrackPiece)? After)> Changes;
            public TdbToggleAction(List<(PieceKey, (Pending, TrackPiece)?, (Pending, TrackPiece)?)> changes) { Changes = changes; }
            public string Description => Changes.Count == 1 ? "TDB toggle " + Changes[0].Key : "TDB toggle of " + Changes.Count + " pieces";
            public void Undo() { lock (Lock) { foreach (var c in Changes) Set(c.Key, c.Before); Version++; } }
            public void Redo() { lock (Lock) { foreach (var c in Changes) Set(c.Key, c.After); Version++; } }
        }

        // ---------------------------------------------------------------- snapshots (undo of rebuilds and fixes)

        sealed class Snapshot
        {
            /// <summary>The store's own copy of the databases (ORE.Formats.TrackNetworkSet.CaptureState).</summary>
            public object NetworkState;
            public Dictionary<PieceKey, (Pending, TrackPiece)> Pending;
            public HashSet<PieceKey> Overlays;
        }

        static Snapshot Take()
        {
            return new Snapshot
            {
                NetworkState = Network.CaptureState(),
                Pending = new Dictionary<PieceKey, (Pending, TrackPiece)>(PendingPieces),
                Overlays = Overlays?.Copy(),
            };
        }

        static void Restore(Snapshot s)
        {
            Network.RestoreState(s.NetworkState);
            PendingPieces.Clear();
            foreach (var p in s.Pending) PendingPieces[p.Key] = p.Value;
            if (s.Overlays != null) Overlays?.Restore(s.Overlays);
            RefreshSets();
            Version++;
        }

        sealed class SnapshotAction : IEditAction
        {
            readonly Snapshot Before;
            Snapshot After;
            public string Description { get; }
            public SnapshotAction(string description, Snapshot before) { Description = description; Before = before; }
            public void Undo() { lock (Lock) { After = Take(); Restore(Before); } }
            public void Redo() { lock (Lock) { if (After != null) Restore(After); } }
        }

        // ---------------------------------------------------------------- rebuilds

        /// <summary>Apply the pending toggles: rebuild the nodes around those pieces. Undoable as one step.</summary>
        public static List<TdbRebuildResult> RebuildPending()
        {
            var results = new List<TdbRebuildResult>();
            if (!Ready) return results;
            lock (Lock)
            {
                if (PendingPieces.Count == 0) return results;
                var before = Take();
                var settings = Settings;
                var sectionRows = new List<TdbRebuildResult>();
                AddMissingSections(PendingPieces.Where(p => Adds(p.Value.State)).Select(p => Current(p.Key, p.Value.Piece)), sectionRows);
                foreach (var (model, road) in new[] { (Tdb, false), (Rdb, true) })
                {
                    if (model == null) continue;
                    var exclude = PendingPieces.Where(p => Removes(p.Value.State) && p.Value.Piece.IsRoad == road).Select(p => p.Key).ToList();
                    var include = PendingPieces.Where(p => Adds(p.Value.State) && p.Value.Piece.IsRoad == road && !KeptOut(p.Key)).Select(p => Current(p.Key, p.Value.Piece)) // EXPERIMENTAL-SPIKESWITCH: KeptOut
                        .Where(p => p != null).Select(p => TrackPieces.Layout(p, Catalog)).ToList();
                    if (exclude.Count == 0 && include.Count == 0) continue;
                    WorkProgress.Part(road ? 0.5 : 0, road ? 1 : 0.5, road ? "Roads: " : "Track: ");
                    var result = TdbBuilder.Apply(model, Catalog, exclude, include, settings);
                    result.Rows.Insert(0, new TdbReportRow { Kind = road ? "RDB" : "TDB", Text = result.Summary(road ? "Road database" : "Track database"), IsProblem = false });
                    results.Add(result);
                }
                results.AddRange(sectionRows);
                PendingPieces.Clear();
                RefreshSets();
                Version++;
                QueueHistory(new SnapshotAction("TDB rebuild of pending pieces", before));
            }
            foreach (var r in results)
                foreach (var row in r.Rows)
                    ORE.OreLog.Step("TDB rebuild: " + row);
            return results;
        }

        /// <summary>Background thread: the MSTS way, every .w piece added to empty databases.</summary>
        public static List<TdbRebuildResult> RebuildAll(Action<string> progress)
        {
            var results = new List<TdbRebuildResult>();
            if (!Ready) return results;
            var problems = new List<string>();
            WorkProgress.Part(0, 0.32);
            var pieces = TrackPieces.ReadRoute(RoutePath, Catalog, problems, progress);
            WorkProgress.Step("Waiting for the track database", 1, 1);
            progress?.Invoke("Rebuilding the track database...");
            lock (Lock)
            {
                var before = Take();
                var excluded = new HashSet<PieceKey>(PendingPieces.Where(p => p.Value.State == Pending.Exclude).Select(p => p.Key));
                // MSTS style (user: always): every .w piece goes in, including pieces missing from the databases now.
                // Pending removes (Z) stay out.
                var wanted = new HashSet<PieceKey>(InTdb.Concat(InRdb).Concat(PendingPieces.Where(p => Adds(p.Value.State)).Select(p => p.Key)));
                foreach (var p in pieces)
                    if (!excluded.Contains(p.Key)) wanted.Add(p.Key);
                wanted.ExceptWith(excluded);
                // Spike switch overlays never go in; ones an earlier build let in come out now. // EXPERIMENTAL-SPIKESWITCH
                var overlaysOut = wanted.Where(KeptOut).ToList();
                wanted.ExceptWith(overlaysOut);
                // Pending pieces where they are now (they may have been moved and not saved yet), not as in the .w file.
                foreach (var pending in PendingPieces.Where(p => Adds(p.Value.State)))
                {
                    var now = Current(pending.Key, pending.Value.Piece);
                    pieces.RemoveAll(p => p.Key == pending.Key);
                    if (now != null) pieces.Add(now); else wanted.Remove(pending.Key);
                }
                var settings = Settings;
                var sectionRows = new List<TdbRebuildResult>();
                AddMissingSections(pieces, sectionRows);
                // Track (road) lying exactly on track (road) of the database, often decoration: it stays out, told for information (Z still puts it in).
                var doubles = new List<(TrackPiece Piece, List<PieceKey> Under)>();
                foreach (var road in new[] { false, true })
                {
                    var inDb = road ? InRdb : InTdb;
                    WorkProgress.Part(road ? 0.34 : 0.32, road ? 0.35 : 0.34, road ? "Roads: " : "Track: ");
                    doubles.AddRange(TrackOverlays.FindDuplicates(
                        pieces.Where(p => p.IsRoad == road && wanted.Contains(p.Key) && !inDb.Contains(p.Key) && !PendingPieces.ContainsKey(p.Key)),
                        pieces.Where(p => p.IsRoad == road && wanted.Contains(p.Key) && inDb.Contains(p.Key)), Catalog));
                }
                wanted.ExceptWith(doubles.Select(d => d.Piece.Key));
                foreach (var (model, road) in new[] { (Tdb, false), (Rdb, true) })
                {
                    if (model == null) continue;
                    var layouts = pieces.Where(p => p.IsRoad == road && wanted.Contains(p.Key)).Select(p => TrackPieces.Layout(p, Catalog)).ToList();
                    var here = new HashSet<PieceKey>(pieces.Select(p => p.Key));
                    WorkProgress.Part(road ? 0.96 : 0.35, road ? 1 : 0.96, road ? "Roads: " : "Track: ");
                    var result = TdbBuilder.RebuildAll(model, Catalog, layouts, settings);
                    foreach (var p in problems) result.Add(".w", p);
                    var missing = wanted.Where(k => (road ? InRdb : InTdb).Contains(k) && !here.Contains(k)).ToList();
                    foreach (var k in missing)
                        result.Add("Stale", k + " was in the " + (road ? "RDB" : "TDB") + " but is not a track piece in the .w files; left out");
                    {
                        var added = pieces.Count(p => p.IsRoad == road && wanted.Contains(p.Key) && !(road ? InRdb : InTdb).Contains(p.Key));
                        result.Rows.Insert(0, new TdbReportRow { Kind = road ? "RDB" : "TDB", Text = added + " piece(s) from the .w files that were not in the " + (road ? "RDB" : "TDB") + " added (MSTS style)", IsProblem = false });
                    }
                    foreach (var (piece, under) in doubles.Where(d => d.Piece.IsRoad == road))
                        result.Add("Overlap (information)", piece + " lies exactly on " + string.Join(", ", under.Select(k => "UiD " + k.UiD)) + " and stays out of the " + (road ? "RDB" : "TDB"),
                            new TrackPose(piece.Key.TileX, piece.Key.TileZ, piece.Position, 0, 0, 0), false);
                    var overlaysTaken = overlaysOut.Count(k => (road ? InRdb : InTdb).Contains(k)); // EXPERIMENTAL-SPIKESWITCH
                    if (overlaysTaken > 0)
                        result.Rows.Insert(0, new TdbReportRow { Kind = road ? "RDB" : "TDB", Text = overlaysTaken + " spike switch overlay piece(s) taken out (they only draw the switch)", IsProblem = false });
                    result.Rows.Insert(0, new TdbReportRow { Kind = road ? "RDB" : "TDB", Text = result.Summary(road ? "Road database (whole route)" : "Track database (whole route)"), IsProblem = false });
                    results.Add(result);
                }
                results.AddRange(sectionRows);
                PendingPieces.Clear();
                RefreshSets();
                Version++;
                QueueHistory(new SnapshotAction("TDB rebuild of the whole route", before));
            }
            WorkProgress.Part(0, 1);
            WorkProgress.Step("writing the report to the log", 1, 1, results.Sum(x => x.Rows.Count));
            foreach (var r in results)
                foreach (var row in r.Rows)
                    ORE.OreLog.Step("TDB rebuild: " + row);
            return results;
        }

        // ---------------------------------------------------------------- check and fixes

        /// <summary>Background thread: Check TDB on both databases.</summary>
        public static List<TdbFinding> Check(Action<string> progress)
        {
            var list = new List<TdbFinding>();
            if (!Ready) return list;
            var problems = new List<string>();
            var itemRefs = new List<WorldItemRef>();
            WorkProgress.Part(0, 0.45);
            var pieces = TrackPieces.ReadRoute(RoutePath, Catalog, problems, progress, itemRefs);
            WorkProgress.Step("Waiting for the track database", 1, 1);
            progress?.Invoke("Checking the track database...");
            lock (Lock)
            {
                CheckedPieces = new Dictionary<PieceKey, TrackPiece>();
                foreach (var piece in pieces)
                    CheckedPieces[piece.Key] = piece;
                var excluded = new HashSet<PieceKey>(PendingPieces.Keys);
                WorkProgress.Part(0.45, 0.52, "Track: ");
                if (Tdb != null) list.AddRange(TdbCheck.Run(Tdb, Catalog, pieces, Network.SeparateItemTable(false), Settings, "TDB", excluded, itemRefs));
                WorkProgress.Part(0.52, 0.55, "Roads: ");
                if (Rdb != null) list.AddRange(TdbCheck.Run(Rdb, Catalog, pieces, Network.SeparateItemTable(true), Settings, "RDB", excluded, itemRefs));
                // Dynamic track lying on other track: leave it out instead of adding it.
                WorkProgress.Part(0.55, 1);
                foreach (var (overlay, under) in TrackOverlays.Find(pieces, Catalog))
                {
                    var db = overlay.IsRoad ? "RDB" : "TDB";
                    list.RemoveAll(f => f.Database == db && (f.Fix == TdbFix.Include || f.Info) && f.Pieces.Count == 1 && f.Pieces[0] == overlay.Key);
                    var inDb = (overlay.IsRoad ? InRdb : InTdb).Contains(overlay.Key);
                    var f = new TdbFinding
                    {
                        Database = db, Group = TdbCheck.OverlapGroup, Fix = TdbFix.KeepOut, Info = true,
                        Text = overlay + " (dynamic track) lies on " + string.Join(", ", under.Select(k => "UiD " + k.UiD)) + " over its whole length, so it only draws rails"
                            + (inDb ? "; it is in the " + db + " now" : ""),
                    };
                    var layout = TrackPieces.Layout(overlay, Catalog);
                    var start = layout.Segments.FirstOrDefault();
                    if (start != null) { f.HasPlace = true; f.Place = start.Start; }
                    f.Pieces.Add(overlay.Key);
                    list.Add(f);
                }
            }
            foreach (var p in problems)
                list.Add(new TdbFinding { Database = "", Group = ".w files", Text = p });
            list.InsertRange(0, ProfileFolder.Check(RoutePath));
            return list.OrderBy(f => f.Info).ToList();
        }

        /// <summary>.w track pieces read by the last Check (for its fixes).</summary>
        static Dictionary<PieceKey, TrackPiece> CheckedPieces;

        /// <summary>Apply the ticked fixes as one undo step. Returns the rebuild results (for the report).
        /// pieceOf null = the pieces the last Check read.</summary>
        /// <summary>User: delete the items of a check finding (items on no track node) from the editor's database; one undo
        /// step, written by Ctrl+S (with .bak backups). Returns how many were deleted.</summary>
        /// <summary>P4: change the track / road databases now (UI thread). change returns false to leave everything as
        /// it was. Returns the undo step for the caller to put on the history (alone or grouped with its .w edit), or null.</summary>
        public static IEditAction EditNow(string label, Func<TdbModel, TdbModel, bool> change)
        {
            if (!Ready || Network == null) return null;
            lock (Lock)
            {
                var before = Take();
                bool changed;
                try { changed = change(Tdb, Rdb); }
                catch { Restore(before); throw; }
                if (!changed) { Restore(before); return null; }
                RefreshSets();
                Version++;
                return new SnapshotAction(label, before);
            }
        }

        public static int DeleteItems(TdbFinding finding)
        {
            if (!Ready || finding == null || finding.Items.Count == 0) return 0;
            lock (Lock)
            {
                var model = finding.Database == "RDB" ? Rdb : Tdb;
                if (model == null) return 0;
                var before = Take();
                var count = finding.Items.Distinct().Count(model.DeleteItem);
                if (count == 0) return 0;
                RefreshSets();
                Version++;
                QueueHistory(new SnapshotAction("delete track item" + (count > 1 ? "s" : ""), before));
                return count;
            }
        }

        public static List<TdbRebuildResult> Fix(IList<TdbFinding> findings, Func<PieceKey, TrackPiece> pieceOf)
        {
            if (pieceOf == null)
                pieceOf = key => CheckedPieces != null && CheckedPieces.TryGetValue(key, out var p) ? p : null;
            var results = new List<TdbRebuildResult>();
            if (!Ready || findings.Count == 0) return results;
            lock (Lock)
            {
                var before = Take();
                var settings = Settings;
                foreach (var (model, db, road) in new[] { (Tdb, "TDB", false), (Rdb, "RDB", true) })
                {
                    if (model == null) continue;
                    var mine = findings.Where(f => f.Database == db).ToList();
                    if (mine.Count == 0) continue;
                    WorkProgress.Part(road ? 0.5 : 0, road ? 1 : 0.5, road ? "Roads: " : "Track: ");
                    var result = new TdbRebuildResult();
                    TdbCheck.FlipSections(model, mine.Where(f => f.Fix == TdbFix.FlipSection).SelectMany(f => f.Sections));
                    TdbCheck.DropBadSignalLinks(model, mine.Where(f => f.Fix == TdbFix.DropSignalLinks).SelectMany(f => f.Items));
                    // Rebuilds: pieces to put back in place, pieces to take out, pieces to add (pending include).
                    var rebuild = mine.Where(f => f.Fix == TdbFix.RebuildPieces).SelectMany(f => f.Pieces).Distinct().ToList();
                    var exclude = mine.Where(f => f.Fix == TdbFix.Exclude).SelectMany(f => f.Pieces).Distinct().ToList();
                    // Overlays: listed in ORE-overlays.txt and taken out when they are in.
                    foreach (var key in mine.Where(f => f.Fix == TdbFix.KeepOut).SelectMany(f => f.Pieces).Distinct())
                    {
                        Overlays?.Add(key);
                        PendingPieces.Remove(key);
                        if ((road ? InRdb : InTdb).Contains(key) && !exclude.Contains(key)) exclude.Add(key);
                        result.Add("Overlay", key + " listed in " + TrackOverlays.FileName + " (kept out of the " + db + ")", null, false);
                    }
                    foreach (var key in mine.Where(f => f.Fix == TdbFix.Include).SelectMany(f => f.Pieces).Distinct())
                    {
                        var piece = pieceOf(key);
                        if (piece != null && !KeptOut(key)) PendingPieces[key] = (Pending.Include, piece); // EXPERIMENTAL-SPIKESWITCH: KeptOut
                    }
                    var layouts = new List<PieceLayout>();
                    foreach (var key in rebuild)
                    {
                        var piece = pieceOf(key);
                        if (piece == null) result.Add("Fix", key + " is not in the .w files; it was taken out instead");
                        if (piece == null) exclude.Add(key); else layouts.Add(TrackPieces.Layout(piece, Catalog));
                    }
                    if (exclude.Count > 0 || layouts.Count > 0)
                    {
                        var r = TdbBuilder.Apply(model, Catalog, exclude, layouts, settings);
                        result.Rows.AddRange(r.Rows);
                        result.NodesAdded += r.NodesAdded; result.NodesRemoved += r.NodesRemoved; result.ItemsMoved += r.ItemsMoved;
                        result.ItemsUnattached += r.ItemsUnattached; result.LinksDropped += r.LinksDropped;
                    }
                    var reland = mine.Where(f => f.Fix == TdbFix.RelandItems).SelectMany(f => f.Items).Distinct().ToList();
                    if (reland.Count > 0)
                    {
                        var r = TdbBuilder.RelandItems(model, Catalog, reland, settings);
                        result.Rows.AddRange(r.Rows);
                        result.ItemsMoved += r.ItemsMoved;
                        result.ItemsUnattached += r.ItemsUnattached;
                    }
                    if (mine.Any(f => f.Fix == TdbFix.RewriteItemTable))
                        model.Dirty = true;   // the .tit/.rit is written from the database on save
                    model.Dirty = true;
                    result.Rows.Insert(0, new TdbReportRow { Kind = db, Text = db + ": " + mine.Count + " fix(es) applied", IsProblem = false });
                    results.Add(result);
                }
                RefreshSets();
                Version++;
                QueueHistory(new SnapshotAction("Check TDB fixes", before));
            }
            return results;
        }

        /// <summary>Rebuild report: approve near-miss joins as is (kink kept). The keys are remembered with the network
        /// (saved by the store), and the pieces on both sides are rebuilt now so the ends are linked. One undo step.</summary>
        public static List<TdbRebuildResult> ApproveJoins(IList<string> joinKeys)
        {
            var results = new List<TdbRebuildResult>();
            if (!Ready || joinKeys.Count == 0) return results;
            lock (Lock)
            {
                var before = Take();
                foreach (var key in joinKeys)
                    Network.ApprovedJoins.Add(key);
                Network.JoinsDirty = true;
                var keys = joinKeys.SelectMany(TdbBuilder.JoinPieces).Distinct().ToList();
                var settings = Settings;
                foreach (var (model, road) in new[] { (Tdb, false), (Rdb, true) })
                {
                    if (model == null) continue;
                    var inDb = road ? InRdb : InTdb;
                    var mine = keys.Where(inDb.Contains).ToList();
                    if (mine.Count == 0) continue;
                    var layouts = new List<PieceLayout>();
                    var result = new TdbRebuildResult();
                    foreach (var key in mine)
                    {
                        var piece = PieceNow(key);
                        if (piece == null) { result.Add("Join", key + " was not found in its .w file; left as it was"); continue; }
                        layouts.Add(TrackPieces.Layout(piece, Catalog));
                    }
                    var r = TdbBuilder.Apply(model, Catalog, layouts.Select(l => l.Piece.Key).ToList(), layouts, settings);
                    result.Rows.AddRange(r.Rows);
                    result.NodesAdded += r.NodesAdded; result.NodesRemoved += r.NodesRemoved; result.ItemsMoved += r.ItemsMoved;
                    result.ItemsUnattached += r.ItemsUnattached; result.LinksDropped += r.LinksDropped;
                    result.Rows.Insert(0, new TdbReportRow { Kind = road ? "RDB" : "TDB", Text = result.Summary((road ? "Road" : "Track") + " database, " + joinKeys.Count + " join(s) approved"), IsProblem = false });
                    results.Add(result);
                }
                RefreshSets();
                Version++;
                QueueHistory(new SnapshotAction("approve " + joinKeys.Count + " join(s) as is", before));
            }
            return results;
        }

        /// <summary>A piece where it is now: its editor object when it was toggled this session, else its .w file.</summary>
        static TrackPiece PieceNow(PieceKey key)
        {
            if (PendingObjects.TryGetValue(key, out var obj) && !obj.Deleted)
            {
                var piece = PieceOf(obj);
                if (piece != null) return piece;
            }
            try
            {
                var path = Path.Combine(RoutePath, "WORLD", TrackPieces.WorldFileName(key.TileX, key.TileZ));
                return File.Exists(path) ? TrackPieces.Read(path, Catalog).FirstOrDefault(p => p.Key == key) : null;
            }
            catch (Exception error)
            {
                ORE.OreLog.Step("TDB: could not read " + key + ": " + error.Message);
                return null;
            }
        }

        // ---------------------------------------------------------------- save

        /// <summary>Write the databases (and their item tables) when they changed. Pending toggles must be rebuilt
        /// first (RebuildPending). Returns (files written, backups, problems).</summary>
        public static (int Written, List<string> Backups, List<string> Problems) Save()
        {
            if (!Ready || !DatabasesChanged) return (0, new List<string>(), new List<string>());
            lock (Lock)
            {
                var result = Network.Store.Save(Network);
                Version++;
                return (result.FilesWritten, result.Backups.ToList(), result.Problems.ToList());
            }
        }
    }
}
