// ORE - Other Route Editor
// File: Viewport/GantryTool.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-22 18:17 UTC  Created (user, 12-22): Tools > Gantry on the selected track, this tile or all tiles. Placing and
//                         listing run in the background; the objects are added or deleted on the UI thread as one Undo
//                         step. Every gantry placed carries its reference (GantryTag) in its .w block, so a run can be
//                         listed and removed later, also after a restart. GantryTool replaces AutoPlaceGantries / RemoveGantries.
//   2026-12-22 21:13 UTC  Legs of the shapes are read and kept off track and road (GantryPlanner); the message tells how many gantries
//                         moved along the track or were left out.
//   2026-12-23 11:31 UTC  T1: asks RouteAccess first (read-only route).
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-26 00:44 UTC  New objects never get a UiD the track or road database still names in that tile (a deleted road that kept its line).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using ORE.Formats;
using ORE.TrackDb;
using Orts.Formats.Msts;

namespace Orts.Viewer3D
{
    using ORE;

    public enum GantryArea { Track, Tile, All }

    /// <summary>Gantries of one run and shape, for the removal list.</summary>
    public sealed class GantryGroup
    {
        /// <summary>Null: placed by hand or by another editor (no reference).</summary>
        public GantryTag Tag;
        public string FileName;
        public List<EditorObject> Objects = new List<EditorObject>();
    }

    public sealed class GantryRequest
    {
        public GantryArea Area;
        public int NodeId;
        public (int X, int Z) Tile;
        public GantrySet Set;
        public GantryShapes Shapes;
        public GantrySingles Singles;
        /// <summary>Only count, place nothing.</summary>
        public bool DryRun;
    }

    public partial class ObjectSelection
    {
        volatile bool gantryBusy;
        public bool GantryBusy => gantryBusy;

        /// <summary>UI thread: the track node under the selected object, or null with the reason.</summary>
        public int? GantryNode(out string problem) => FocusedNodePath(out problem)?.Node.Id;

        /// <summary>Run work off the UI thread, then done on it. False when gantry work is already running.</summary>
        bool GantryWork(string what, Func<Action> work, Action<string> failed)
        {
            if (gantryBusy) return false;
            gantryBusy = true;
            Task.Run(() =>
            {
                Action finish;
                try
                {
                    finish = work();
                }
                catch (Exception error)
                {
                    Trace.TraceWarning("ORE gantries, {0}: {1}", what, error);
                    finish = () => failed(what + " failed: " + error.Message + " (details in F10)");
                }
                lock (Lock)
                    PendingUiActions.Add(() =>
                    {
                        gantryBusy = false;
                        var state = Processes.GameStateOreEditor.Current;
                        if (state != null) state.RunGuarded(finish); else finish();
                    });
            });
            return true;
        }

        static GantryPlanner NewGantryPlanner()
        {
            lock (TdbSession.Lock)
            {
                if (TdbSession.Tdb == null || TdbSession.Catalog == null) throw new InvalidOperationException("the track database is still loading");
                return new GantryPlanner(TdbSession.Tdb, TdbSession.Catalog, TdbSession.Rdb);
            }
        }

        /// <summary>Tiles with a .w file, or with objects not saved yet.</summary>
        List<(int X, int Z)> WorldTiles()
        {
            var tiles = new HashSet<(int, int)>(WorldEdits.Snapshot().Keys);
            var folder = Path.Combine(Viewer.Simulator.RoutePath, "WORLD");
            if (Directory.Exists(folder))
                foreach (var file in Directory.EnumerateFiles(folder, "w*.w"))
                {
                    var name = Path.GetFileNameWithoutExtension(file);
                    if (name.Length == 15 && int.TryParse(name.Substring(1, 7), out var x) && int.TryParse(name.Substring(8, 7), out var z)) tiles.Add((x, z));
                }
            return tiles.ToList();
        }

        /// <summary>Background: the gantries on some tiles: Gantry objects, objects with a reference, and the set's shapes.</summary>
        List<(EditorObject Object, GantryTag Tag)> GantriesOn(IEnumerable<(int X, int Z)> tiles, HashSet<string> shapes)
        {
            var result = new List<(EditorObject, GantryTag)>();
            foreach (var (x, z) in tiles)
            {
                var inFile = WorldFileWriter.Gantries(WorldPathOf(x, z), shapes);
                // Reading a tile's objects takes much longer than looking for gantries: only when it has any.
                var unsaved = WorldEdits.AddedIn(x, z);
                if (inFile.Count == 0 && unsaved.Count == 0) continue;
                foreach (var obj in ObjectsInTile(x, z))
                {
                    if (obj.IsSound || obj.Source is TrackObj || obj.Source is DyntrackObj) continue;
                    GantryTag tag = null;
                    if (unsaved.TryGetValue(obj.Source.UID, out var added))
                    {
                        tag = GantryTag.Find(added.BlockText);
                        if (tag == null && !added.BlockText.TrimStart().StartsWith("Gantry", StringComparison.OrdinalIgnoreCase)
                            && !shapes.Contains(Path.GetFileName(obj.Source.FileName ?? ""))) continue;
                    }
                    else if (!inFile.TryGetValue(obj.Source.UID, out tag)) continue;
                    result.Add((obj, tag));
                }
            }
            return result;
        }

        static TrackPose PoseOf(EditorObject obj)
        {
            var p = obj.Source.Position;
            return new TrackPose(obj.TileX, obj.TileZ, new Vector3(p.X, p.Y, p.Z), 0, MathHelper.ToRadians(HeadingPitchRoll(obj).X), 0);
        }

        static StandingGantry StandingOf(EditorObject obj, GantrySet set, GantryShapes shapes)
        {
            var name = Path.GetFileName(obj.Source.FileName ?? "");
            var pose = PoseOf(obj);
            var side = shapes?[name].Side ?? 0;
            pose.P.X -= side * (float)Math.Cos(pose.AY);
            pose.P.Z += side * (float)Math.Sin(pose.AY);
            return new StandingGantry { Pose = pose, HalfWidth = set?.HalfWidthOf(name) ?? 2.5f };
        }

        static HashSet<string> ShapesOf(GantrySet set) => new HashSet<string>(set?.Table.Select(e => e.FileName) ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);

        /// <summary>Metres from a shape's origin to its middle, to the right as it faces (a single-pole gantry leans to its pole's side).</summary>
        float ShapeMiddle(string fileName)
        {
            try
            {
                var entry = new LibraryEntry { Kind = "Gantry" };
                entry.Filenames.Add(fileName);
                var probe = new EditorObject { Source = WorldEdits.CloneObject(PrototypeOf(WorldBlocks.NewObjectBlock(entry, fileName, 1))), WorldFilePath = "", XnaMatrix = Matrix.Identity };
                SetShapePath(probe);
                EnsureBox(probe);
                return probe.BoxReady ? (probe.Box.Min.X + probe.Box.Max.X) / 2 : 0;
            }
            catch (Exception error)
            {
                Trace.TraceWarning("ORE gantries: {0} could not be measured: {1}", fileName, error.Message);
                return 0;
            }
        }

        /// <summary>Where a shape's legs and beam are with its height offset, or null when the shape cannot be read.</summary>
        (List<GantryFoot> Legs, GantryFoot Beam)? ShapeFoot(string fileName, GantryShapes shapes)
        {
            var entry = new LibraryEntry { Kind = "Gantry" };
            entry.Filenames.Add(fileName);
            var probe = new EditorObject { Source = PrototypeOf(WorldBlocks.NewObjectBlock(entry, fileName, 1)), WorldFilePath = "", XnaMatrix = Matrix.Identity };
            SetShapePath(probe);
            var foot = probe.ShapeExists ? GantryFoot.Of(ReadShapeTriangles(probe.ShapePath), shapes?[fileName].Height ?? 0) : null;
            if (foot == null) Trace.TraceInformation("ORE gantries: no legs found near rail height in {0}; taken at the edges of its width", fileName);
            return foot;
        }

        /// <summary>Place (or count) gantries. done gets a line for the user, on the UI thread.</summary>
        public bool PlaceGantries(GantryRequest request, Action<string> done)
        {
            return GantryWork("placing gantries", () =>
            {
                var planner = NewGantryPlanner();
                var shapes = ShapesOf(request.Set);
                var standing = GantriesOn(WorldTiles(), shapes).Select(g => StandingOf(g.Object, request.Set, request.Shapes)).ToList();
                var middles = request.Singles == GantrySingles.OutsideOfCurves
                    ? shapes.ToDictionary(s => s, ShapeMiddle, StringComparer.OrdinalIgnoreCase) : new Dictionary<string, float>();
                var feet = shapes.ToDictionary(s => s, s => ShapeFoot(s, request.Shapes), StringComparer.OrdinalIgnoreCase);
                var plan = planner.Plan(request.Set, request.Shapes, request.Singles, request.Area == GantryArea.Track ? request.NodeId : (int?)null,
                    request.Area == GantryArea.Tile ? request.Tile : ((int, int)?)null, standing, s => middles.TryGetValue(s, out var m) ? m : 0,
                    s => feet.TryGetValue(s, out var f) ? f : null);
                var clear = (planner.Moved > 0 ? "; " + planner.Moved + " moved along the track to stay off track and road" : "")
                    + (planner.LeftOut > 0 ? "; " + planner.LeftOut + (planner.LeftOut == 1 ? " place" : " places") + " left out because a leg would stand on track or road" : "");
                var summary = plan.Count == 0 ? (planner.LeftOut > 0 ? "nothing to place" + clear + ". If the shape's pole is at its origin, set its Side offset" : standing.Count > 0 ? "nothing to place: gantries are already standing there" : "nothing to place: no track there long enough for the spacing")
                    : plan.Count + (plan.Count == 1 ? " gantry: " : " gantries: ") + string.Join(", ", plan.GroupBy(g => g.FileName, StringComparer.OrdinalIgnoreCase).Select(g => g.Count() + " x " + g.Key)) + clear;
                if (request.DryRun || plan.Count == 0)
                    return () => done(char.ToUpperInvariant(summary[0]) + summary.Substring(1));
                // Read the tiles and their highest UiDs here; the UI thread then only adds the objects.
                var tiles = plan.Select(g => (g.Pose.TileX, g.Pose.TileZ)).Distinct().ToList();
                var highest = new Dictionary<(int, int), uint>();
                foreach (var (x, z) in tiles)
                {
                    highest[(x, z)] = WorldFileWriter.MaxUid(WorldPathOf(x, z));
                    ObjectsInTile(x, z);
                }
                var tag = GantryTag.New(request.Area.ToString().ToLowerInvariant(), request.Set.Name);
                return () => { AddGantries(plan, tag, highest); done("Placed " + summary + ". Undo takes them out again; Ctrl+S saves"); };
            }, done);
        }

        /// <summary>UI thread: add the planned gantries (one Undo step). The selection stays as it is.</summary>
        void AddGantries(List<PlannedGantry> plan, GantryTag tag, Dictionary<(int, int), uint> highest)
        {
            var placed = new List<EditorObject>();
            var first = new Dictionary<string, (EditorObject Object, string Block)>(StringComparer.OrdinalIgnoreCase);
            foreach (var tile in plan.GroupBy(g => (g.Pose.TileX, g.Pose.TileZ)))
            {
                var (x, z) = tile.Key;
                var path = WorldPathOf(x, z);
                if (!File.Exists(path)) { var why = CreateWorldFile(x, z); if (why != null) throw new System.UnauthorizedAccessException(why); }
                lock (Lock)
                {
                    var list = new List<EditorObject>(GetTile(x, z));
                    var uid = Math.Max(Math.Max(highest.TryGetValue((x, z), out var h) ? h : 0, TdbSession.HighestUidIn(x, z)), Math.Max(
                        list.Where(o => !o.IsSound).Select(o => o.Source.UID).DefaultIfEmpty(0u).Max(), WorldEdits.AddedIn(x, z).Keys.DefaultIfEmpty(0u).Max()));
                    foreach (var g in tile)
                    {
                        if (!first.TryGetValue(g.FileName, out var model))
                        {
                            var entry = new LibraryEntry { Kind = "Gantry" };
                            entry.Filenames.Add(g.FileName);
                            var block = tag.AddTo(WorldBlocks.NewObjectBlock(entry, g.FileName, 1));
                            var probe = new EditorObject { Source = PrototypeOf(block), WorldFilePath = path, TileX = x, TileZ = z };
                            SetShapePath(probe);
                            first.Add(g.FileName, model = (probe, block));
                        }
                        var copy = WorldEdits.CloneObject(model.Object.Source);
                        copy.UID = ++uid;
                        copy.Position.X = (float)Math.Round(g.Pose.P.X, 3);
                        copy.Position.Y = (float)Math.Round(g.Pose.P.Y, 3);
                        copy.Position.Z = (float)Math.Round(g.Pose.P.Z, 3);
                        copy.Matrix3x3 = null;
                        copy.QDirection = QDirectionOf(new Vector3(MathHelper.ToDegrees(g.Pose.AY), 0, 0));
                        var obj = new EditorObject
                        {
                            Source = copy, WorldFilePath = path, TileX = x, TileZ = z, XnaMatrix = PlacementMatrix(copy),
                            ShapePath = model.Object.ShapePath, ShapeExists = model.Object.ShapeExists, ShapeDescriptor = model.Object.ShapeDescriptor,
                        };
                        list.Add(obj);
                        WorldEdits.AddObject(x, z, copy, model.Block);
                        WorldEdits.Record(x, z, copy, null);
                        placed.Add(obj);
                    }
                    Tiles[(x, z)] = list;
                    Version++;
                }
            }
            EditHistory.Done(new GantryAction(this, placed, "place " + placed.Count + " gantries", false));
        }

        /// <summary>List the gantries of an area by run and shape. done runs on the UI thread.</summary>
        public bool ListGantries(GantryRequest request, Action<List<GantryGroup>> done, Action<string> failed)
        {
            return GantryWork("listing gantries", () =>
            {
                var tiles = request.Area == GantryArea.Tile ? new List<(int X, int Z)> { request.Tile } : WorldTiles();
                var found = GantriesOn(tiles, ShapesOf(request.Set));
                if (request.Area == GantryArea.Track)
                {
                    var planner = NewGantryPlanner();
                    found = found.Where(g => planner.StandsOver(request.NodeId, StandingOf(g.Object, request.Set, request.Shapes))).ToList();
                }
                var groups = found.GroupBy(g => (Tag: g.Tag?.Text.ToLowerInvariant() ?? "", File: Path.GetFileName(g.Object.Source.FileName ?? "").ToLowerInvariant()))
                    .Select(g => new GantryGroup { Tag = g.First().Tag, FileName = Path.GetFileName(g.First().Object.Source.FileName ?? ""), Objects = g.Select(o => o.Object).ToList() })
                    .OrderByDescending(g => g.Tag?.Batch ?? "").ThenBy(g => g.FileName, StringComparer.OrdinalIgnoreCase).ToList();
                return () => done(groups);
            }, failed);
        }

        /// <summary>UI thread: delete the gantries of some groups (one Undo step). Returns how many.</summary>
        public int RemoveGantries(IEnumerable<GantryGroup> groups)
        {
            var doomed = groups.SelectMany(g => g.Objects).Where(o => !o.Deleted).Distinct().ToList();
            if (doomed.Count == 0) return 0;
            SetDeleted(doomed, true);
            EditHistory.Done(new GantryAction(this, doomed, "remove " + doomed.Count + " gantries", true));
            return doomed.Count;
        }

        /// <summary>UI thread: the height and side offset of the selected gantry, or null with the reason.</summary>
        public (string FileName, GantryShapes.Offset Offset)? MeasureGantry(GantrySet set, out string problem)
        {
            EditorObject focus;
            lock (Lock) focus = Focus;
            problem = "select a gantry you have put right by hand first";
            if (focus?.Source?.Position == null || string.IsNullOrEmpty(focus.Source.FileName) || focus.IsSound || focus.Source is TrackObj) return null;
            var name = Path.GetFileName(focus.Source.FileName);
            var entry = set?.Table.FirstOrDefault(e => e.FileName.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (entry == null) { problem = name + " is not in this gantry set"; return null; }
            try
            {
                var offset = NewGantryPlanner().Measure(PoseOf(focus), entry.Distance);
                problem = offset == null ? "no track runs under the selected gantry within 15 m" : null;
                return offset == null ? ((string, GantryShapes.Offset)?)null : (entry.FileName, offset.Value);
            }
            catch (InvalidOperationException error)
            {
                problem = error.Message;
                return null;
            }
        }

        /// <summary>Gantries placed or removed. A big batch is not left selected when it comes back.</summary>
        sealed class GantryAction : IEditAction
        {
            readonly ObjectSelection Selection;
            readonly List<EditorObject> Objects;
            readonly bool Removed;
            public string Description { get; }
            public GantryAction(ObjectSelection selection, List<EditorObject> objects, string description, bool removed)
            {
                Selection = selection; Objects = objects; Description = description; Removed = removed;
            }
            public void Undo() => Set(!Removed);
            public void Redo() => Set(Removed);
            void Set(bool deleted)
            {
                Selection.SetDeleted(Objects, deleted);
                if (deleted || Objects.Count <= 50) return;
                lock (Selection.Lock) { Selection.Selected.Clear(); Selection.Focus = null; Selection.Version++; }
            }
        }
    }
}
