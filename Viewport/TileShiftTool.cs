// ORE - Other Route Editor
// File: Viewport/TileShiftTool.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-25 22:14 UTC  Created (user: "lift and shift" for all objects on a tile, roads and track too). ShiftTile moves everything
//                         in a tile's .w and .ws files and its places in the TDB and RDB, one undo step. An object stays in
//                         its own .w file when it ends up past the border, so the next tile can be moved by the same offsets
//                         without taking it along twice. RepairBorderJoints links or cuts what is left between tiles.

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
        public readonly List<string> Notes = new List<string>();
    }

    public partial class ObjectSelection
    {
        /// <summary>What Move would take along.</summary>
        public TileShiftReport CountTile(int tileX, int tileZ)
        {
            var report = new TileShiftReport();
            foreach (var o in ObjectsInTile(tileX, tileZ))
            {
                if (o.IsSound) report.Sounds++; else report.Objects++;
                if (TdbSession.IsTrackPiece(o.Source))
                    if (TdbSession.PieceOf(o)?.IsRoad == true) report.Roads++; else report.Track++;
            }
            return report;
        }

        /// <summary>UI thread: move everything of a tile (x east, y up, z north, metres). One undo step.</summary>
        public TileShiftReport ShiftTile(int tileX, int tileZ, Vector3 by)
        {
            TileShiftReport Refuse(string why) => new TileShiftReport { Problem = why };
            if (RouteAccess.ReadOnly) return Refuse("the route is read-only");
            if (SpikeTool.Running) return Refuse("a spike path is being edited: Apply or Cancel it first");
            if (by.Length() < 0.0005f) return Refuse("all three offsets are 0");
            var report = CountTile(tileX, tileZ);
            if (report.Objects + report.Sounds == 0) return Refuse("there are no objects in this tile");
            if (report.Track + report.Roads > 0 && !TdbSession.Ready) return Refuse(TdbSession.Busy ? "the track database is still loading" : "the track database is not available, and this tile has track");

            var label = "shift of tile " + tileX + " " + tileZ;
            // Paths first: which spike belongs to which object is told by where the objects are now.
            var paths = PlanSplineShift(tileX, tileZ, by);
            var actions = new List<IEditAction>();
            if (TdbSession.Ready)
            {
                var undo = TdbSession.EditNow(label, (tdb, rdb) =>
                {
                    foreach (var model in new[] { tdb, rdb })
                    {
                        if (model == null) continue;
                        var done = TileShift.Apply(model, TdbSession.Catalog, tileX, tileZ, by);
                        report.Sections += done.Sections; report.Nodes += done.Nodes; report.Items += done.Items;
                        foreach (var joint in TileShift.Joints(model, TdbSession.Catalog, TdbSession.Settings.JoinGap).Where(j => !j.Meets))
                        {
                            var a = (joint.A.TileX, joint.A.TileZ); var b = (joint.B.TileX, joint.B.TileZ);
                            if (a != (tileX, tileZ) && b != (tileX, tileZ)) continue;
                            var other = a == (tileX, tileZ) ? b : a;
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
                foreach (var o in GetTile(tileX, tileZ).Where(o => !o.Deleted && o.Source?.Position != null).ToList())
                {
                    var p = o.Source.Position;
                    if (o.IsSound)
                    {
                        var at = new Vector3(p.X, p.Y, p.Z) + by;
                        if (o.Source is SoundSourceObj source) sounds.Add((tileX, tileZ, source.WsUid, at));
                        else if (o.Source is SoundRegionObj region) sounds.Add((tileX, tileZ, region.WsUid, at));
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
            var log = new TileShiftAction(tileX, tileZ, by);
            log.Redo();
            actions.Add(log);
            EditHistory.Done(new GroupAction(label, actions));
            OreLog.Step(string.Format(System.Globalization.CultureInfo.InvariantCulture, "Tile shift {0} {1} by {2:0.###} east, {3:0.###} north, {4:0.###} up: {5} objects, {6} sounds, {7} sections, {8} nodes, {9} track items",
                tileX, tileZ, by.X, by.Z, by.Y, objects.Count, sounds.Count, report.Sections, report.Nodes, report.Items));
            return report;
        }

        /// <summary>The list of moved tiles follows Undo and Redo.</summary>
        sealed class TileShiftAction : IEditAction
        {
            readonly int TileX, TileZ;
            readonly Vector3 By;
            public TileShiftAction(int tileX, int tileZ, Vector3 by) { TileX = tileX; TileZ = tileZ; By = by; }
            public string Description => "shift of tile " + TileX + " " + TileZ;
            public void Undo() => TileShiftStore.Add(TileX, TileZ, -By);
            public void Redo() => TileShiftStore.Add(TileX, TileZ, By);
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

        /// <summary>The spikes that go along: those whose nearest object of the path is in the tile. Null when there are none.</summary>
        SplineShiftAction PlanSplineShift(int tileX, int tileZ, Vector3 by)
        {
            EnsureSplinesLoaded();
            List<SplineRecord> records;
            lock (SplineRecords) records = SplineRecords.ToList();
            var action = new SplineShiftAction(by);
            foreach (var record in records)
            {
                if (!record.Keys.Any(k => k.TileX == tileX && k.TileZ == tileZ) && !record.Objects.Any(o => o.TileX == tileX && o.TileZ == tileZ)) continue;
                var objects = ResolveSplineObjects(record).Where(o => o.Source?.Position != null).ToList();
                if (objects.Count == 0) continue;
                bool Along(int x, int z, Vector3 p)
                {
                    var near = objects.OrderBy(o => TrackGeometry.Delta(x, z, p, o.TileX, o.TileZ, new Vector3(o.Source.Position.X, o.Source.Position.Y, o.Source.Position.Z)).LengthSquared()).First();
                    return near.TileX == tileX && near.TileZ == tileZ;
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
            lock (TdbSession.Lock)
            {
                var all = new[] { TdbSession.Tdb, TdbSession.Rdb }.Where(m => m != null).SelectMany(m => TileShift.Joints(m, TdbSession.Catalog, TdbSession.Settings.JoinGap)).ToList();
                return (all.Count(j => !j.Meets), all.Count(j => j.Meets));
            }
        }

        /// <summary>UI thread: rebuild the nodes round every joint between tiles that needs it. Pieces that lie apart get open ends, ends
        /// that meet are linked. One undo step; null when nothing was to be done.</summary>
        public List<TdbRebuildResult> RepairBorderJoints()
        {
            if (RouteAccess.ReadOnly || !TdbSession.Ready) return null;
            var results = new List<TdbRebuildResult>();
            var undo = TdbSession.EditNow("repair of joints between tiles", (tdb, rdb) =>
            {
                foreach (var (model, name) in new[] { (tdb, "Track database"), (rdb, "Road database") })
                {
                    if (model == null) continue;
                    var keys = new HashSet<PieceKey>(TileShift.Joints(model, TdbSession.Catalog, TdbSession.Settings.JoinGap).SelectMany(j => new[] { j.A, j.B }));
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
