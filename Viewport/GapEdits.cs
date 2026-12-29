// ORE - Other Route Editor
// File: Viewport/GapEdits.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-22 20:08 UTC  Created (MSTS guide gaps): posts at intervals (G4), measuring (G5), selecting found objects (G10), another
//                         shape in a track piece's place (G14), one grade over a run with the following track carried (G15).
//   2026-12-23 11:34 UTC  T6 (user): lengths follow Settings > General > Use imperial units (Units, UnitBox).
//   2026-12-27 02:48 UTC  User: starting and ending elevation for the grade of a run (RiseTo, lift).
//   2026-12-28 23:29 UTC  PlanProfile and GroundOrNaN: track that follows the terrain, Smooth angle with fixed pieces.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ORE;
using ORE.Formats;
using ORE.TrackDb;
using Orts.Formats.Msts;

namespace Orts.Viewer3D
{
    public partial class ObjectSelection
    {
        // ------------------------------------------------------------------ track near the right-clicked ground

        /// <summary>The track (or road) line within a distance of the right-clicked ground, seen from above.</summary>
        public TrackSearch.Hit? LineAtClick(bool road, float within)
        {
            var g = ContextGround;
            if (g == null || TdbSession.Catalog == null) return null;
            var model = road ? TdbSession.Rdb : TdbSession.Tdb;
            // The ground can lie well below the rails (bridges) or above them (tunnels): take the height out by looking twice.
            lock (TdbSession.Lock)
            {
                var place = PoseOf(g.Value.TileX, g.Value.TileZ, g.Value.Location);
                var hit = TrackSearch.Nearest(model, TdbSession.Catalog, place, within + 60);
                if (hit == null) return null;
                place.P.Y += TrackGeometry.Delta(place, hit.Value.Pose).Y;
                hit = TrackSearch.Nearest(model, TdbSession.Catalog, place, within);
                return hit != null && hit.Value.Off <= within ? hit : null;
            }
        }

        // ------------------------------------------------------------------ G4: posts at intervals

        /// <summary>Queues speed or mile posts along the track from a place. ahead = the way of the node's direction. Returns how many and the last number.</summary>
        public (int Count, float Last) PlacePosts(LibraryEntry entry, TrackSearch.Hit from, bool ahead, float interval, float length, float first, float step, int most)
        {
            var kind = TrackItemLibrary.KindOf(entry);
            List<TrackPose> points;
            lock (TdbSession.Lock) points = TrackSearch.PlacementPoints(TdbSession.Catalog, from, ahead ? 1 : 2, interval, length).Take(most).ToList();
            var label = points.Count + " posts every " + interval.ToString("0.#", CultureInfo.InvariantCulture) + " m";
            lock (Lock)
                for (var i = 0; i < points.Count; i++)
                {
                    var pose = ObjectPoseFor(kind, points[i]);
                    PendingPlacements.Add(new PlaceRequest
                    {
                        Entry = entry, Poses = new List<PlacePose> { pose }, Label = "place " + entry.DisplayName, BatchLabel = label,
                        Item = new ItemPlan { Kind = kind, Entry = entry, KeepPose = pose, PostSpan = PostSpanTicked, Value = first + i * step, Click = new PlacePose { TileX = points[i].TileX, TileZ = points[i].TileZ, P = points[i].P } },
                    });
                }
            return (points.Count, first + (points.Count - 1) * step);
        }

        // ------------------------------------------------------------------ G5: measuring

        sealed class MeasurePoint { public TrackPose At; public TrackSearch.Hit? Track; }
        MeasurePoint MeasureA, MeasureB;
        public bool Measuring => MeasureA != null;

        MeasurePoint MeasureHere()
        {
            var g = ContextGround;
            if (g == null) return null;
            // On the track (or road) when the click is within 3 m of it.
            var hit = LineAtClick(false, 3) ?? LineAtClick(true, 3);
            return new MeasurePoint { Track = hit, At = hit?.Pose ?? PoseOf(g.Value.TileX, g.Value.TileZ, g.Value.Location) };
        }

        public bool MeasureFrom() { var p = MeasureHere(); lock (Lock) { MeasureA = p; MeasureB = null; } return p != null; }
        public void MeasureClear() { lock (Lock) MeasureA = MeasureB = null; }

        /// <summary>The distances from the first place to the right-clicked one, or null.</summary>
        public string MeasureTo()
        {
            var to = MeasureHere();
            var from = MeasureA;
            if (to == null || from == null) return null;
            lock (Lock) MeasureB = to;
            float? along = null;
            if (from.Track.HasValue && to.Track.HasValue && from.Track.Value.Model == to.Track.Value.Model)
                lock (TdbSession.Lock) along = TrackGraph.AlongDistance(from.Track.Value.Model, TdbSession.Catalog, from.Track.Value, to.Track.Value);
            return MeasureText(from.At, to.At, from.Track.HasValue, along, to.Track.HasValue);
        }

        internal static string MeasureText(TrackPose a, TrackPose b, bool aOnTrack, float? along, bool bOnTrack)
        {
            var inv = CultureInfo.InvariantCulture;
            var d = TrackGeometry.Delta(a, b);
            var level = (float)Math.Sqrt(d.X * d.X + d.Z * d.Z);
            var bearing = (MathHelper.ToDegrees((float)Math.Atan2(d.X, d.Z)) + 360) % 360;
            string Grade(float over) => over < 0.5f ? "-" : string.Format(inv, "{0:0.0} ‰ ({1:0.00} %{2})", d.Y / over * 1000, d.Y / over * 100, Math.Abs(d.Y) < 0.005f ? "" : string.Format(inv, ", 1 in {0:0}", over / Math.Abs(d.Y)));
            var sb = new StringBuilder();
            // Both systems for the distances; the chosen one first.
            string Long(double m) => ORE.Units.Imperial ? string.Format(inv, "{1:0.0} ft ({2:0.000} mi, {0:0.00} m)", m, m / 0.3048, m / 1609.344) : string.Format(inv, "{0:0.00} m ({1:0.0} ft, {2:0.000} mi)", m, m / 0.3048, m / 1609.344);
            string Short(double m) => ORE.Units.Length(m, 2);
            sb.Append("Straight line: ").Append(Long(d.Length())).Append("\r\n");
            sb.Append("On the map: ").Append(Short(level)).Append("\r\n");
            if (along.HasValue) sb.Append("Along the track: ").Append(Long(along.Value)).Append("\r\n");
            else if (aOnTrack && bOnTrack) sb.Append("Along the track: no way a train can run between the two\r\n");
            sb.Append("Height difference: ").Append(d.Y > 0 ? "+" : "").Append(Short(d.Y)).Append("\r\n");
            sb.Append("Grade: ").Append(Grade(along ?? level)).Append("\r\n");
            sb.AppendFormat(inv, "Bearing: {0:0.0}° from the first to the second\r\n", bearing);
            if (aOnTrack)
            {
                var f = new Vector2((float)Math.Sin(a.AY), (float)Math.Cos(a.AY));
                sb.Append("Square to the first track: ").Append(Short(Math.Abs(d.X * f.Y - d.Z * f.X))).Append(" (track spacing when both are on parallel tracks)\r\n");
            }
            sb.Append("\r\n").Append(aOnTrack ? "First place: on the line" : "First place: on the ground").Append(bOnTrack ? ". Second place: on the line." : ". Second place: on the ground.");
            return sb.ToString();
        }

        /// <summary>Under Lock (PrepareFrame): posts at the measured places and the line between them.</summary>
        void PrepareMeasure(RenderFrame frame)
        {
            var a = MeasureA; var b = MeasureB;
            if (a == null) return;
            var lines = new List<VertexPositionColor>();
            void Line(Vector3 p, Vector3 q) { lines.Add(new VertexPositionColor(p, Color.Magenta)); lines.Add(new VertexPositionColor(q, Color.Magenta)); }
            var up = new Vector3(0, 4, 0);
            var pa = CameraRelative(a.At);
            Line(pa, pa + up);
            if (b != null) { var pb = CameraRelative(b.At); Line(pb, pb + up); Line(pa + up / 2, pb + up / 2); }
            var identity = Matrix.Identity;
            frame.AddPrimitive(BoxMaterial, new LinePrimitive(lines.ToArray()), RenderPrimitiveGroup.World, ref identity);
        }

        // ------------------------------------------------------------------ G10: found objects

        /// <summary>Selects objects by tile and UiD (their tiles are read when needed). Returns how many are selected.</summary>
        public int SelectByKeys(IList<PieceKey> keys)
        {
            lock (Lock)
            {
                Selected.Clear();
                foreach (var tile in keys.Distinct().GroupBy(k => (k.TileX, k.TileZ)))
                {
                    var uids = new HashSet<uint>(tile.Select(k => (uint)k.UiD));
                    Selected.AddRange(GetTile(tile.Key.TileX, tile.Key.TileZ).Where(o => !o.Deleted && !o.IsSound && o.Source != null && uids.Contains(o.Source.UID)));
                }
                Focus = Selected.LastOrDefault();
                Version++;
                return Selected.Count;
            }
        }

        // ------------------------------------------------------------------ G14: another shape in the same place

        /// <summary>null when the piece can take another shape now, else why not.</summary>
        public static string CanSwap(EditorObject obj)
        {
            if (!(obj?.Source is TrackObj) || obj.Deleted) return "select one track or road piece (not dynamic track)";
            if (!TdbSession.Ready || TdbSession.Working) return "the track database is not ready";
            return TdbSession.IsPendingAdd(obj) ? "this piece is not in the TDB yet: delete it and lay the other one" : null;
        }

        /// <summary>Gives a piece another shape with the same paths: UiD, place, TDB nodes, pins and items stay. One undo step. Returns a problem or null.</summary>
        public string SwapPiece(EditorObject obj, uint shape, string fileName)
        {
            var problem = CanSwap(obj);
            if (problem != null) return problem;
            var track = (TrackObj)obj.Source;
            var old = track.SectionIdx;
            var road = TdbSession.PieceOf(obj)?.IsRoad ?? false;
            var different = PieceSwap.Compare(old, shape, road, TdbSession.Catalog);
            if (different != null) return fileName + ": " + different;
            var key = new PieceKey(obj.TileX, obj.TileZ, (int)track.UID);
            var undo = TdbSession.EditNow("replace track piece", (tdb, rdb) => (road ? rdb : tdb) is TdbModel m && PieceSwap.Apply(m, key, old, shape, road, TdbSession.Catalog) > 0);
            ObjectState before, after;
            lock (Lock)
            {
                before = ObjectState.Capture(track);
                track.FileName = fileName;
                WorldFields.Set(track, WorldFields.With(WorldFields.Of(track), "SectionIdx", shape.ToString(CultureInfo.InvariantCulture)));
                after = ObjectState.Capture(track);
                Commit(obj, before);
            }
            EditHistory.Done(new ObjectEditAction(this, obj, before, after));
            if (undo != null)
            {
                EditHistory.Done(undo);
                EditHistory.CombineLast(2, "replace track piece");
            }
            return null;
        }

        // ------------------------------------------------------------------ G15: grade of a run

        IEnumerable<TrackPiece> PiecesIn(int tileX, int tileZ)
        {
            foreach (var o in ObjectsInTile(tileX, tileZ))
                if (TdbSession.IsTrackPiece(o.Source) && TdbSession.PieceOf(o) is TrackPiece p && !TdbSession.KeptOut(p.Key)) yield return p;
        }

        /// <summary>The selected track pieces, for a grade over the run.</summary>
        public List<TrackPiece> SelectedPieces()
        {
            lock (Lock) return Selected.Where(o => !o.Deleted && TdbSession.IsTrackPiece(o.Source)).Select(TdbSession.PieceOf).Where(p => p != null).ToList();
        }

        public GradeRun PlanGradeRun(IList<TrackPiece> run, PieceEnd fixedEnd, float rise, bool carry, float lift = 0) => GradeRun.Plan(run, fixedEnd, rise, carry, PiecesIn, TdbSession.Catalog, lift: lift);
        public float? RiseTo(IList<TrackPiece> run, PieceEnd fixedEnd, float lift, float height, out string problem) => GradeRun.RiseTo(run, fixedEnd, lift, height, TdbSession.Catalog, out problem);

        /// <summary>A new height profile for a run that keeps its pieces: along the terrain, or its own heights eased.</summary>
        public ProfileRun PlanProfile(IList<TrackPiece> run, ProfileRun.Options options) => ProfileRun.Make(run, options, PiecesIn, TdbSession.Catalog);

        /// <summary>The ground at a place, NaN where no terrain is loaded.</summary>
        public float GroundOrNaN(int tileX, int tileZ, float x, float z)
        {
            var location = new ORTS.Common.WorldLocation(tileX, tileZ, x, 0, z);
            location.Normalize();
            return Viewer.Tiles.GetTile(location.TileX, location.TileZ) == null ? float.NaN : Viewer.Tiles.GetElevation(location);
        }

        /// <summary>Carries out a planned grade: the pieces, their TDB sections and items, and the objects of those items. One undo step.</summary>
        public string ApplyGradeRun(GradeRun plan)
        {
            var road = plan.Pieces.Values.First().Old.IsRoad;
            Dictionary<int, Vector3> items = null;
            var unmatched = 0;
            var tdbUndo = TdbSession.EditNow("grade of a run", (tdb, rdb) =>
            {
                var model = road ? rdb : tdb;
                if (model == null) return false;
                items = plan.ApplyTo(model, TdbSession.Catalog, out unmatched);
                return unmatched == 0 && model.Dirty;
            });
            if (unmatched > 0) return unmatched + " place(s) in the track database don't match the .w files here: run Check TDB first. Nothing was changed";

            var objects = new List<EditorObject>(); var befores = new List<ObjectState>(); var afters = new List<ObjectState>();
            var sounds = new List<(int TileX, int TileZ, uint WsUid, Vector3 Position)>();
            lock (Lock)
            {
                void Change(EditorObject o, Vector3 position, Quaternion? rotation)
                {
                    var before = ObjectState.Capture(o.Source);
                    o.Source.Position.X = position.X; o.Source.Position.Y = position.Y; o.Source.Position.Z = position.Z;
                    if (rotation.HasValue)
                    {
                        var r = rotation.Value;
                        o.Source.Matrix3x3 = null;
                        o.Source.QDirection = new STFQDirectionItem(new TWorldDirection(r.X, r.Y, r.Z, r.W));
                    }
                    objects.Add(o); befores.Add(before); afters.Add(ObjectState.Capture(o.Source));
                    Commit(o, before);
                }
                foreach (var tile in plan.Pieces.Values.GroupBy(m => (m.Old.Key.TileX, m.Old.Key.TileZ)))
                {
                    var byUid = GetTile(tile.Key.TileX, tile.Key.TileZ).Where(o => !o.Deleted && TdbSession.IsTrackPiece(o.Source)).GroupBy(o => (int)o.Source.UID).ToDictionary(g => g.Key, g => g.First());
                    foreach (var m in tile)
                        if (byUid.TryGetValue(m.Old.Key.UiD, out var o)) Change(o, m.New.Position, m.InRun ? m.New.Rotation : (Quaternion?)null);
                }
                if (items != null && items.Count > 0)
                {
                    var db = road ? 1 : 0;
                    var tiles = plan.Pieces.Keys.SelectMany(k => new[] { (k.TileX, k.TileZ), (k.TileX + 1, k.TileZ), (k.TileX - 1, k.TileZ), (k.TileX, k.TileZ + 1), (k.TileX, k.TileZ - 1) }).Distinct().ToList();
                    foreach (var (tx, tz) in tiles)
                        foreach (var o in GetTile(tx, tz).Where(o => !o.Deleted && IsItemObject(o)).ToList())
                        {
                            var shift = ItemIdsOf(o).Where(i => i.Db == db && items.ContainsKey(i.Id)).Select(i => (Vector3?)items[i.Id]).FirstOrDefault();
                            if (shift == null) continue;
                            var at = new Vector3(o.Source.Position.X, o.Source.Position.Y, o.Source.Position.Z) + shift.Value;
                            if (o.Source is SoundRegionObj region) sounds.Add((tx, tz, region.WsUid, at));
                            else if (!o.IsSound) Change(o, at, null);
                        }
                }
            }
            var count = 0;
            EditHistory.Done(new RaiseAction(this, objects, befores, afters, "grade of"));
            count++;
            if (tdbUndo != null) { EditHistory.Done(tdbUndo); count++; }
            if (sounds.Count > 0)
                foreach (var action in WorldSoundEdits.MovePositions(sounds, out _)) { EditHistory.Done(action); count++; }
            EditHistory.CombineLast(count, "grade of a run");
            return null;
        }
    }
}
