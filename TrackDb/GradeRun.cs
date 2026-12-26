// ORE - Other Route Editor
// File: TrackDb/GradeRun.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-22 20:02 UTC  Created (MSTS guide gap G15). One grade over a run of connected pieces from an end that stays in place;
//                         track joined after the run is moved along unturned (carried). ApplyTo gives the TDB sections,
//                         junctions, ends and items of the moved pieces their new places without rebuilding any node.
//   2026-12-25 23:32 UTC  Joints of a run may be crooked (OpenEnds now looks at the headings too).

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;

namespace ORE.TrackDb
{
    public sealed class GradeRun
    {
        public sealed class Moved
        {
            public TrackPiece Old, New;
            public PieceLayout OldLayout, NewLayout;
            public bool InRun;
            /// <summary>Carried pieces: the shift. Run pieces: the shift of the piece's own position.</summary>
            public Vector3 Shift;
        }

        public readonly Dictionary<PieceKey, Moved> Pieces = new Dictionary<PieceKey, Moved>();
        public string Problem;
        public float RunLength;
        /// <summary>Largest height change of a run end.</summary>
        public float EndShift;
        /// <summary>Joints left open because nothing is carried.</summary>
        public int OpenJoints;
        public int RunCount => Pieces.Values.Count(p => p.InRun);
        public int CarriedCount => Pieces.Values.Count(p => !p.InRun);

        const float Joint = 0.25f;

        static TrackPiece Copy(TrackPiece p, Vector3 position, Quaternion rotation)
        {
            var c = new TrackPiece { Key = p.Key, WFile = p.WFile, FileName = p.FileName, ShapeIndex = p.ShapeIndex, IsDynamic = p.IsDynamic, IsRoad = p.IsRoad, Position = position, Rotation = rotation };
            c.DynamicSections.AddRange(p.DynamicSections);
            return c;
        }

        /// <summary>Ends of a run: ends of its pieces that no other piece of the run meets.</summary>
        public static List<PieceEnd> EndsOf(IEnumerable<TrackPiece> run, TsectionCatalog catalog) =>
            TrackSnap.OpenEnds(run.Select(p => TrackPieces.Layout(p, catalog)), Joint, 180f);

        /// <summary>Plans the new places. rise = metres per metre along, up when leaving the fixed end. tile gives a tile's pieces (as they are now).</summary>
        public static GradeRun Plan(IList<TrackPiece> run, PieceEnd fixedEnd, float rise, bool carry, Func<int, int, IEnumerable<TrackPiece>> tile, TsectionCatalog catalog, int maxCarried = 20000)
        {
            var plan = new GradeRun();
            var layouts = new Dictionary<PieceKey, (TrackPiece Piece, PieceLayout Layout, List<PieceEnd> Ends)>();
            var loaded = new HashSet<(int, int)>();
            var cells = new Dictionary<(long, long), List<PieceEnd>>();
            (long, long) Cell(in TrackPose p) => ((long)Math.Floor((p.TileX * 2048.0 + p.P.X) / 2), (long)Math.Floor((p.TileZ * 2048.0 + p.P.Z) / 2));
            void AddPiece(TrackPiece p)
            {
                if (p == null || layouts.ContainsKey(p.Key)) return;
                var l = TrackPieces.Layout(p, catalog);
                if (l.Problem != null) return;
                var ends = TrackSnap.Ends(l);
                layouts[p.Key] = (p, l, ends);
                foreach (var e in ends)
                {
                    var c = Cell(e.Outward);
                    if (!cells.TryGetValue(c, out var list)) cells[c] = list = new List<PieceEnd>();
                    list.Add(e);
                }
            }
            foreach (var p in run) AddPiece(p);
            // Pieces that meet an end; a piece can stand in the .w file of the next tile, so tiles around the end are read first.
            IEnumerable<PieceEnd> Meeting(PieceEnd end)
            {
                var o = end.Outward;
                for (var tx = o.TileX - 1; tx <= o.TileX + 1; tx++)
                    for (var tz = o.TileZ - 1; tz <= o.TileZ + 1; tz++)
                        if (loaded.Add((tx, tz)))
                            foreach (var p in tile(tx, tz)) AddPiece(p);
                var (cx, cz) = Cell(o);
                for (var dx = -1; dx <= 1; dx++)
                    for (var dz = -1; dz <= 1; dz++)
                        if (cells.TryGetValue((cx + dx, cz + dz), out var list))
                            foreach (var e in list)
                                if (e.Piece != end.Piece && e.IsRoad == end.IsRoad && TrackGeometry.Distance(e.Outward, o) <= Joint
                                    && Math.Abs(TrackGeometry.HeadingDifference(e.Outward.AY, TrackGeometry.Reverse(o).AY)) < 0.2f)
                                    yield return e;
            }
            var inRun = new HashSet<PieceKey>(run.Select(p => p.Key));
            if (!layouts.ContainsKey(fixedEnd.Piece)) { plan.Problem = "the first piece has no known track shape"; return plan; }
            var ax = -(float)Math.Asin(MathHelper.Clamp(rise / (float)Math.Sqrt(1 + rise * rise), -1, 1));
            var work = new Queue<(PieceEnd Entry, TrackPose Target)>();
            var carryFrom = new List<(PieceEnd End, Vector3 Shift)>();
            work.Enqueue((fixedEnd, TrackGeometry.Reverse(layouts[fixedEnd.Piece].Ends.First(e => e.End == fixedEnd.End).Outward)));
            while (work.Count > 0)
            {
                var (entry, target) = work.Dequeue();
                if (plan.Pieces.ContainsKey(entry.Piece)) { plan.Problem = "the selected pieces form a loop"; return plan; }
                var (piece, layout, ends) = layouts[entry.Piece];
                var index = ends.FindIndex(e => e.End == entry.End);
                if (!TrackSnap.Solve(piece, catalog, index, target, false, out var snap, ax) || snap.ErrorM > 0.02f)
                { plan.Problem = "no pose found for " + piece; return plan; }
                // Kept in the piece's own tile: its .w file doesn't change.
                var position = snap.Position + new Vector3((snap.TileX - piece.Key.TileX) * 2048f, 0, (snap.TileZ - piece.Key.TileZ) * 2048f);
                var now = Copy(piece, position, TrackSnap.MstsRotation(snap.Hpr));
                var moved = new Moved { Old = piece, New = now, OldLayout = layout, NewLayout = TrackPieces.Layout(now, catalog), InRun = true, Shift = position - piece.Position };
                plan.Pieces[piece.Key] = moved;
                plan.RunLength += layout.Paths.Count > 0 ? layout.Paths[0].Sum(s => s.Length) : 0;
                var newEnds = TrackSnap.Ends(moved.NewLayout);
                for (var i = 0; i < ends.Count; i++)
                {
                    if (i == index) continue;
                    var shift = TrackGeometry.Delta(ends[i].Outward, newEnds[i].Outward);
                    foreach (var next in Meeting(ends[i]).ToList())
                    {
                        if (!inRun.Contains(next.Piece)) { carryFrom.Add((next, shift)); continue; }
                        if (plan.Pieces.ContainsKey(next.Piece) || work.Any(w => w.Entry.Piece == next.Piece)) { plan.Problem = "the selected pieces form a loop"; return plan; }
                        work.Enqueue((next, newEnds[i].Outward));
                    }
                    if (Math.Abs(shift.Y) > Math.Abs(plan.EndShift)) plan.EndShift = shift.Y;
                }
            }
            if (plan.RunCount < inRun.Count) { plan.Problem = (inRun.Count - plan.RunCount) + " selected piece(s) are not joined to the others"; return plan; }
            if (!carry) { plan.OpenJoints = carryFrom.Count(c => c.Shift.Length() > 0.05f); return plan; }

            // Carried track: everything joined after the run, moved without turning.
            var stay = new HashSet<PieceKey>(Meeting(layouts[fixedEnd.Piece].Ends.First(e => e.End == fixedEnd.End)).Select(e => e.Piece));
            var queue = new Queue<(PieceKey Piece, Vector3 Shift)>(carryFrom.Select(c => (c.End.Piece, c.Shift)));
            while (queue.Count > 0)
            {
                var (key, shift) = queue.Dequeue();
                if (plan.Pieces.TryGetValue(key, out var known))
                {
                    if (!known.InRun && (known.Shift - shift).Length() < 0.02f) continue;
                    plan.Problem = "the track after the run comes back to it (a loop), so it can't be carried in one piece";
                    return plan;
                }
                if (stay.Contains(key)) { plan.Problem = "the track after the run leads back to its fixed end (a loop), so it can't be carried"; return plan; }
                var (piece, layout, ends) = layouts[key];
                var now = Copy(piece, piece.Position + shift, piece.Rotation);
                plan.Pieces[key] = new Moved { Old = piece, New = now, OldLayout = layout, NewLayout = TrackPieces.Layout(now, catalog), Shift = shift };
                if (plan.CarriedCount > maxCarried) { plan.Problem = "more than " + maxCarried + " pieces follow the run"; return plan; }
                foreach (var end in ends)
                    foreach (var next in Meeting(end).ToList())
                    {
                        if (plan.Pieces.TryGetValue(next.Piece, out var there) && (there.InRun || (there.Shift - shift).Length() < 0.02f))
                        {
                            // Back at the run: fine at the joint it was carried from, a loop anywhere else.
                            if (!there.InRun || carryFrom.Any(c => c.End.Piece == key && c.End.End == end.End)) continue;
                        }
                        queue.Enqueue((next.Piece, shift));
                    }
            }
            return plan;
        }

        /// <summary>New places in the database for everything on the moved pieces. Returns the shift of each item that moved.</summary>
        public Dictionary<int, Vector3> ApplyTo(TdbModel model, TsectionCatalog catalog, out int unmatched)
        {
            unmatched = 0;
            var items = new Dictionary<int, Vector3>();
            foreach (var node in model.AllNodes)
            {
                var changed = false;
                if (node.Kind != TdbNodeKind.Vector)
                {
                    if (!Pieces.TryGetValue(node.Piece, out var m) || m.Old.IsRoad != model.IsRoad) continue;
                    node.Pose = NewPose(node.Pose, m, ref unmatched);
                    node.RawUiD = null;
                    changed = true;
                }
                foreach (var s in node.Sections)
                {
                    if (!Pieces.TryGetValue(s.Piece, out var m) || m.Old.IsRoad != model.IsRoad) continue;
                    s.Start = NewPose(s.Start, m, ref unmatched);
                    s.Raw = null;
                    changed = true;
                }
                if (!changed) continue;
                node.MarkChanged();
                model.Dirty = true;
                if (node.ItemRefs.Count == 0) continue;
                var path = new NodePath(node, catalog);
                foreach (var id in node.ItemRefs)
                {
                    var item = id >= 0 && id < model.Items.Count ? model.Items[id] : null;
                    if (item == null || !TdbModel.ItemPosition(item, out var before)) continue;
                    var after = path.At(TdbModel.ItemDistance(item));
                    var shift = TrackGeometry.Delta(before, after);
                    if (shift.Length() < 0.0005f) continue;
                    TdbModel.SetItemPosition(item, after);
                    items[id] = shift;
                }
            }
            return items;
        }

        static TrackPose NewPose(TrackPose pose, Moved m, ref int unmatched)
        {
            TrackPose Shifted(Vector3 by) { var p = pose; p.P += by; return TrackGeometry.Normalize(p); }
            if (!m.InRun) return Shifted(m.Shift);
            var best = float.MaxValue;
            TrackPose from = default, to = default;
            void Try(TrackPose a, TrackPose b)
            {
                var d = TrackGeometry.Distance(a, pose) + 2 * Math.Abs(TrackGeometry.HeadingDifference(a.AY, pose.AY));
                if (d < best) { best = d; from = a; to = b; }
            }
            foreach (var (a, b) in m.OldLayout.Segments.Zip(m.NewLayout.Segments, (a, b) => (a, b)))
            {
                Try(a.Start, b.Start);
                Try(a.End, b.End);
                Try(TrackGeometry.Reverse(a.Start), TrackGeometry.Reverse(b.Start));
                Try(TrackGeometry.Reverse(a.End), TrackGeometry.Reverse(b.End));
            }
            if (best > 0.5f) { unmatched++; return Shifted(m.Shift); }
            var result = Shifted(TrackGeometry.Delta(from, to));
            result.AX += to.AX - from.AX;
            result.AY += TrackGeometry.HeadingDifference(to.AY, from.AY);
            result.AZ += to.AZ - from.AZ;
            return result;
        }
    }
}
