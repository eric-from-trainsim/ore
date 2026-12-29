// ORE - Other Route Editor
// File: Viewport/SpikeSwitchTool.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-20 18:26 UTC  Created (EXPERIMENTAL, user: Dynamic switch from the spike path's right-click menu; restore point
//                         ORE/Archive/*-before-dynswitch-20261220-1806.zip). First version: left / right switch at a spike.
//   2026-12-20 19:00 UTC  User: reworked, direction agnostic, no spike edit needed. Right-click built dynamic track >
//                         Create dynamic switch: the clicked point on its centre line becomes the sever point, the first
//                         spike of a new track spike path (a path being edited is applied first). The next spike decides
//                         which way along the track the switch leaves. Stop (apply) of that path cuts the dynamic track at
//                         the sever point; a junction TrackObj (spike switch TrackShape, 200000 up) takes spikeSwitchLength
//                         metres: path 0 = the original track over that length (either direction), path 1 = the new path's
//                         first metres as the spikes lead; the original track and the new path carry on after it. Two
//                         overlay dynamic tracks draw the paths (kept out of the TDB). One undo step. Spikes within 10 m of
//                         the sever point keep 25% of the spike clearance, 10-20 m 50% (KeepClearFactor). User: switches at
//                         least 0.5 m apart (TooCloseToSwitch: junction start and path ends vs existing spike switches).
//   2026-12-20 22:52 UTC  Create dynamic switch refuses while the switch overlay list is not loaded.
//   2026-12-24 19:04 UTC  User: works on standard static track too. The piece's geometry (tsection.dat paths) is split at the
//                         sever point; dynamic track takes the place of its parts, the other tracks of a double piece too.
//                         Switches, crossings, tunnels, turntables: the click says why not. Layout work moved to
//                         TrackDb/SwitchPlanner.cs (grade and height fixes listed there). The parts keep the old dynamic track's
//                         profile and the new path the profile chosen in the Spike path pane (both got the default). At a
//                         joint the piece with room for the switch is cut. No room on either side is told before spiking.
//   2026-12-24 19:11 UTC  User: the switch shortens itself to the track that is there, down to 5 m (SwitchPlanner.MinLength).
//   2026-12-24 22:42 UTC  User: a dynamic switch is one object. ApplySwitch gives the junction its own shape made from the track profile
//                         (SwitchShapeFile) and lays no overlay tracks (only for profiles with 3D templates). Right-click Make switch
//                         one object does it for switches from before. TooCloseToSwitch looks at the switches themselves.
//   2026-12-29 14:09 UTC  User: switch shapes are stored with the route; RenameSwitches.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;
using ORE;
using ORE.TrackDb;
using Orts.Formats.Msts;
using Orts.Simulation;

namespace Orts.Viewer3D
{
    public partial class ObjectSelection
    {
        static float SwitchLength => Math.Max(SwitchPlanner.MinLength, EditorSettings.Current.GetFloat("spikeSwitchLength", 20f));

        /// <summary>The sever point of the spike path being edited (track heading there), or null (under Lock).</summary>
        TrackPose? SwitchPoint;
        /// <summary>Where the clearance is eased (the sever point), or null (under Lock).</summary>
        TrackPose? SwitchClearZone;
        /// <summary>Create dynamic switch while another path was being edited: start the switch path here once that path
        /// is applied (UI thread).</summary>
        TrackPose? SwitchAfterBuild;
        /// <summary>The ray of the last right click (camera-relative XNA coordinates) and the camera tile then.</summary>
        Vector3 ContextNear, ContextFar;
        int ContextTileX, ContextTileZ;

        void RememberContextRay(Vector3 near, Vector3 far)
        {
            ContextNear = near;
            ContextFar = far;
            ContextTileX = Viewer.Camera.TileX;
            ContextTileZ = Viewer.Camera.TileZ;
        }

        /// <summary>User: within 10 m of a sever point 25% of the spike clearance, 10-20 m 50%.</summary>
        float KeepClearFactor(Spike s)
        {
            TrackPose? zone;
            lock (Lock) zone = SwitchClearZone;
            if (!zone.HasValue || s == null) return 1f;
            var d = TrackGeometry.Delta(zone.Value, new TrackPose(s.TileX, s.TileZ, s.P, 0, 0, 0));
            d.Y = 0;
            var distance = d.Length();
            return distance <= 10f ? 0.25f : distance <= 20f ? 0.5f : 1f;
        }

        /// <summary>Updater thread, AddSpike: the first added spike of a switch path fixes the start direction along the
        /// track (towards that spike). Under Lock.</summary>
        void OrientSwitchStart(Spike spike)
        {
            if (!SwitchPoint.HasValue || SpikeStart.HasValue || spike == null) return;
            var p = SwitchPoint.Value;
            var d = TrackGeometry.Delta(p, new TrackPose(spike.TileX, spike.TileZ, spike.P, 0, 0, 0));
            var forward = d.X * (float)Math.Sin(p.AY) + d.Z * (float)Math.Cos(p.AY);
            SpikeStart = forward >= 0 ? p : TrackGeometry.Reverse(p);
        }

        /// <summary>Is "Create dynamic switch" offered on this object: track (dynamic or static, not road, no overlay)? What
        /// can't be cut (a switch, a crossing, a tunnel) is told on the click.</summary>
        public bool CanTakeSwitch(EditorObject obj)
        {
            if (obj?.Source == null || obj.Deleted || !TdbSession.IsTrackPiece(obj.Source) || TdbSession.Catalog == null) return false;
            if (TdbSession.KeptOut(new PieceKey(obj.TileX, obj.TileZ, (int)obj.Source.UID))) return false;
            return !(obj.Source is DyntrackObj dyn ? dyn.IsRoad : TdbSession.Catalog.IsRoadShape(((TrackObj)obj.Source).SectionIdx));
        }

        /// <summary>The object's layout when a switch can cut it, or null with the reason.</summary>
        PieceLayout LayoutOf(EditorObject obj, out string why)
        {
            why = "it is not track";
            if (!CanTakeSwitch(obj)) return null;
            if (obj.Source is TrackObj && TurntableEdits.Find(obj.WorldFileName, (int)obj.Source.UID) != null)
            {
                why = "it is a turntable or transfer table";
                return null;
            }
            why = SwitchPlanner.CanSplit(TdbSession.PieceOf(obj), TdbSession.Catalog, out var layout);
            return layout;
        }

        /// <summary>Track a switch can cut under a point (within 1.5 m), nearest first.</summary>
        List<(EditorObject Obj, PieceLayout Layout, int Path, float Along, float Off)> TrackAt(TrackPose at)
        {
            var found = new List<(EditorObject Obj, PieceLayout Layout, int Path, float Along, float Off)>();
            List<EditorObject> around;
            lock (Lock) around = ObjectsAround(at.TileX, at.TileZ).Where(CanTakeSwitch).ToList();
            foreach (var obj in around)
            {
                var piece = TdbSession.PieceOf(obj);
                if (piece == null) continue;
                // Far away pieces are left out before the slow part.
                var rough = TrackPieces.Layout(piece, TdbSession.Catalog);
                if (rough.Problem != null || !rough.Segments.Any(s => TrackGeometry.Distance(s.Start, at) < s.Length + 2f)) continue;
                var layout = LayoutOf(obj, out _);
                if (layout == null) continue;
                var (path, along, off) = SwitchPlanner.Nearest(layout, pose =>
                {
                    var v = TrackGeometry.Delta(pose, at);
                    // Track on a bridge above or below is other track.
                    if (Math.Abs(v.Y) > 1.5f) return float.MaxValue;
                    v.Y = 0;
                    return v.Length();
                });
                if (off < 1.5f) found.Add((obj, layout, path, along, off));
            }
            return found.OrderBy(f => f.Off).ToList();
        }

        /// <summary>User: dynamic switches at least 0.5 m apart. The nearest existing spike switch (its start or a path end)
        /// to the junction ends planned, or null when none is that close.</summary>
        string TooCloseToSwitch(IEnumerable<TrackPose> points)
        {
            const float MinApart = 0.5f;
            if (TdbSession.Catalog == null) return null;
            var list = points.ToList();
            if (list.Count == 0) return null;
            List<EditorObject> switches;
            lock (Lock)
                switches = ObjectsAround(list[0].TileX, list[0].TileZ).Where(o => !o.Deleted && o.Source is TrackObj t && t.SectionIdx >= SpikeSwitchShapes.FirstId).ToList();
            foreach (var junction in switches)
            {
                var piece = TdbSession.PieceOf(junction);
                if (piece == null) continue;
                var layout = TrackPieces.Layout(piece, TdbSession.Catalog);
                if (layout.Problem != null) continue;
                var ends = layout.Paths.Where(x => x.Count > 0).SelectMany(x => new[] { x[0].Start, x[x.Count - 1].End });
                foreach (var end in ends)
                    foreach (var p in list)
                        if (TrackGeometry.Distance(end, p) < MinApart)
                            return string.Format(CultureInfo.InvariantCulture, "it would be {0:0.##} m from spike switch {1} (switches must be at least 0.5 m apart)", TrackGeometry.Distance(end, p), ((TrackObj)junction.Source).SectionIdx);
            }
            return null;
        }

        /// <summary>UI thread, right-click "Create dynamic switch" on built dynamic track: the right-clicked point on its
        /// centre line becomes the sever point and a new track spike path starts there. Returns a message.</summary>
        public string MakeSpikeSwitch()
        {
            if (TdbSession.Catalog == null || TdbSession.SwitchShapes == null || TdbSession.SwitchOverlays == null || TdbSession.DynamicSections == null) return "The track database is still loading.";
            EditorObject obj;
            lock (Lock) obj = Focus != null && CanTakeSwitch(Focus) ? Focus : Selected.FirstOrDefault(CanTakeSwitch);
            if (obj == null) return "Right-click track (not road) to create a dynamic switch.";
            var layout = LayoutOf(obj, out var why);
            if (layout == null) return "Dynamic switch: this piece can't be cut, " + why + ".";
            // The centre line point nearest the right-click ray.
            var dir = ContextFar - ContextNear;
            var lengthSq = Math.Max(1e-6f, dir.LengthSquared());
            var tileX = ContextTileX;
            var tileZ = ContextTileZ;
            var near = ContextNear;
            var (path, along, _) = SwitchPlanner.Nearest(layout, pose =>
            {
                var q = new Vector3((pose.TileX - tileX) * 2048f + pose.P.X, pose.P.Y, -((pose.TileZ - tileZ) * 2048f + pose.P.Z));
                var t = MathHelper.Clamp(Vector3.Dot(q - near, dir) / lengthSq, 0f, 1f);
                return Vector3.Distance(near + dir * t, q);
            });
            var point = SwitchPlanner.PoseAlong(layout.Paths[path], SwitchPlanner.SnapToEnd(layout.Paths[path], along));
            if (SpikeTool.Running)
            {
                int count;
                lock (Lock) count = Spikes.Count;
                if (count >= 2 && SpikeTool.Kind != SpikeKind.Objects && !SwitchPoint.HasValue)
                {
                    // Apply the path being edited first; FinishSpikeBuild starts the switch path.
                    SwitchAfterBuild = point;
                    SpikeTool.StopRequested = true;
                    return "Dynamic switch: applying the spike path being edited, then a new path starts at the sever point.";
                }
            }
            return StartSwitchPath(point);
        }

        /// <summary>UI thread: a new track spike path whose first spike is the sever point.</summary>
        string StartSwitchPath(TrackPose point)
        {
            // The pieces could have changed while the old path was applied: find the track again at the point.
            var track = TrackAt(point);
            if (track.Count == 0) return "Dynamic switch: no track that can be cut at the sever point.";
            // Told now, not after the spikes are set: room on one side at least (on the next piece too, at a joint).
            var near = track.Where(t => t.Off < track[0].Off + 0.1f).ToList();
            if (!near.Any(t => new[] { true, false }.Any(f => SwitchPlanner.Room(t.Layout.Paths[t.Path], SwitchPlanner.SnapToEnd(t.Layout.Paths[t.Path], t.Along), f))))
                return string.Format(CultureInfo.InvariantCulture, "Dynamic switch: not here, a switch needs at least {0:0.#} m of one track piece on one side of the sever point (this piece is {1:0.#} m long).",
                    SwitchPlanner.MinLength, SwitchPlanner.Total(near[0].Layout.Paths[near[0].Path]));
            var pose = SwitchPlanner.PoseAlong(near[0].Layout.Paths[near[0].Path], SwitchPlanner.SnapToEnd(near[0].Layout.Paths[near[0].Path], near[0].Along));
            var close = TooCloseToSwitch(new[] { pose });
            if (close != null) return "Dynamic switch: not here, " + close + ".";
            ClearSpikes();
            if (SpikeTool.Running) SpikeTool.Ended();
            BeginSpikeEdit(new List<Spike> { new Spike { TileX = pose.TileX, TileZ = pose.TileZ, P = pose.P } }, null, null, null, null, SpikeKind.Track, SpikeMode.Path);
            lock (Lock)
            {
                SwitchPoint = pose;
                SwitchClearZone = pose;
                SpikeSelected = -1;
            }
            SpikeTool.Status = "Dynamic switch: click the next spike (it decides which way the switch leaves the track); Apply builds it";
            SpikeTool.NotifyChanged();
            return "Dynamic switch: the new path starts at the sever point; the next spike decides the direction, Apply builds the switch.";
        }

        /// <summary>UI thread, FinishSpikeBuild: start a switch path asked for while the old path was applied.</summary>
        void StartPendingSwitchPath()
        {
            var point = SwitchAfterBuild;
            SwitchAfterBuild = null;
            if (!point.HasValue) return;
            var message = StartSwitchPath(point.Value);
            Viewer.Simulator.Confirmer?.Message(message.StartsWith("Dynamic switch: the new", StringComparison.Ordinal) ? ConfirmLevel.Information : ConfirmLevel.Warning, message);
        }

        /// <summary>Everything a switch build needs, worked out on the updater thread (a refused path stays editable).</summary>
        sealed class SwitchPlan
        {
            public EditorObject Cut;
            public SwitchLayout Layout;
            /// <summary>Track profile of the old track's parts, and of the new path (null = the route's default).</summary>
            public string TrackProfile, PathProfile;
            public string Label;
        }

        /// <summary>Updater thread, BuildSpikePath of a switch path: the junction and the pieces around it, or a problem.</summary>
        SwitchPlan PlanSwitch(SpikePlan plan, TrackPose start, TrackPose? end, string profile, out string problem)
        {
            problem = "the sever point is no longer on track that can be cut";
            var length = SwitchLength;
            // The new path as one run of sections with their grades.
            var run = plan.Dyn.SelectMany(d => d.Sections.Select(s => (Section: s, Rise: d.Rise))).ToList();
            var pathEnd = end ?? plan.Dyn[plan.Dyn.Count - 1].End;
            // At a joint both pieces are there: the one the switch fits on is cut.
            var track = TrackAt(start);
            SwitchPlan sp = null;
            string first = null;
            foreach (var t in track.Where(t => t.Off < track[0].Off + 0.1f))
            {
                var layout = SwitchPlanner.Plan(t.Layout, t.Path, t.Along, start, run, pathEnd, end.HasValue, length, TdbSession.Catalog, out var why);
                if (layout == null)
                {
                    first = first ?? why;
                    continue;
                }
                sp = new SwitchPlan
                {
                    Cut = t.Obj, Layout = layout, PathProfile = string.IsNullOrEmpty(profile) ? DefaultDynProfileId(false) : profile,
                    TrackProfile = t.Obj.Source is DyntrackObj dyn ? dyn.ShapeTemplate : DefaultDynProfileId(false),
                };
                break;
            }
            if (sp == null)
            {
                problem = first ?? problem;
                return null;
            }
            problem = TooCloseToSwitch(new[] { start, sp.Layout.Main.End, sp.Layout.Diverging.End });
            if (problem != null) return null;
            sp.Label = string.Format(CultureInfo.InvariantCulture, "dynamic switch ({0:0.#} m) and {1:0} m switch path{2}", sp.Layout.Length, run.Sum(r => r.Section.Length),
                sp.Cut.Source is TrackObj ? ", static track made dynamic" : "");
            return sp;
        }

        // ---- one object per switch ----

        /// <summary>UI thread, once after loading: the .w names of switches whose shapes now lie in the route's SHAPES folder. Unsaved
        /// changes like any other, without an undo step. Returns how many.</summary>
        public int RenameSwitches(List<(PieceKey Key, string FileName)> list)
        {
            var count = 0;
            lock (Lock)
                foreach (var (key, fileName) in list)
                {
                    var obj = GetTile(key.TileX, key.TileZ).FirstOrDefault(o => !o.Deleted && o.Source is TrackObj && o.Source.UID == (uint)key.UiD);
                    if (obj == null) continue;
                    var before = ObjectState.Capture(obj.Source);
                    obj.Source.FileName = fileName;
                    Commit(obj, before);
                    count++;
                }
            return count;
        }

        /// <summary>Make the switch's own shape file from a track profile. Null when done, else why it can't be.</summary>
        string GiveOwnShape(SpikeSwitchShapes.Shape shape, IList<DynSection> main, IList<DynSection> diverging, string profileId, Func<bool> gone)
        {
            try
            {
                var profile = ProfileFor(TRPFile.ResolveDynamicTrackProfile(Viewer.TRPs, profileId, false), out var why);
                if (profile == null) return why;
                TdbSession.SwitchShapes.MakeFile(shape, main, diverging, profile, gone, TdbSession.Catalog);
                return null;
            }
            catch (Exception error)
            {
                Trace.TraceWarning("ORE spike switch: shape file not made: {0}", error);
                return error.Message;
            }
        }

        /// <summary>A track profile as SwitchShapeFile takes it, or null with the reason.</summary>
        public static SwitchProfile ProfileFor(TrProfile source, out string why)
        {
            why = "no track profile is loaded";
            if (source == null) return null;
            var result = new SwitchProfile { Additive = source.LODMethod != TrProfile.LODMethods.CompleteReplacement };
            if (source.ChordSpan > 0) result.MaxAngleDegrees = source.ChordSpan;
            if (source.PitchControl == TrProfile.PitchControls.ChordLength && source.PitchControlScalar > 0) result.MaxChordM = source.PitchControlScalar;
            foreach (LOD lod in source.LODs)
            {
                var level = new SwitchProfile.Level { Distance = lod.CutoffRadius };
                foreach (LODItem item in lod.LODItems)
                {
                    if (item.Templates3D.Count > 0)
                    {
                        why = "the track profile " + source.Name + " uses 3D templates";
                        return null;
                    }
                    var copy = new SwitchProfile.Item
                    {
                        Texture = item.TexName, Shader = item.ShaderName, LightModel = item.LightModelName, Address = item.TexAddrModeName,
                        AlphaTest = item.AlphaTestMode, LodBias = item.MipMapLevelOfDetailBias,
                    };
                    foreach (Polyline line in item.Polylines)
                    {
                        var points = new SwitchProfile.Line { UvPerMetre = line.DeltaTexCoord };
                        foreach (Vertex v in line.Vertices)
                            points.Points.Add(new SwitchProfile.Point { Position = new Vector2(v.Position.X, v.Position.Y), Normal = new Vector3(v.Normal.X, v.Normal.Y, -v.Normal.Z), Uv = v.TexCoord });
                        copy.Lines.Add(points);
                    }
                    result.AlternativeTexture |= item.ESD_Alternative_Texture;
                    level.Items.Add(copy);
                }
                result.Levels.Add(level);
            }
            why = null;
            return result;
        }

        /// <summary>The switch an object belongs to that is still drawn by overlay tracks, or null.</summary>
        SpikeSwitchOverlays.Entry OverlaidSwitch(EditorObject obj)
        {
            var all = TdbSession.SwitchOverlays;
            if (all == null || obj?.Source == null || obj.Deleted) return null;
            lock (all.Entries)
                return all.Entries.FirstOrDefault(e => e.Gone?.Invoke() != true && e.TileX == obj.TileX && e.TileZ == obj.TileZ && (e.MainOverlay != 0 || e.DivergingOverlay != 0)
                    && (e.Junction == obj.Source.UID || e.MainOverlay == obj.Source.UID || e.DivergingOverlay == obj.Source.UID));
        }

        /// <summary>Is "Make switch one object" offered on this object?</summary>
        public bool CanMakeOneObject(EditorObject obj) => OverlaidSwitch(obj) != null;

        /// <summary>UI thread, right-click "Make switch one object": the switch gets its own shape and its two overlay tracks
        /// go (one undo step). The junction keeps its UiD and place, so the track database does not change.</summary>
        public (bool Ok, string Message) MakeSwitchOneObject()
        {
            const string Title = "Dynamic switch: ";
            var entry = OverlaidSwitch(Focus);
            if (entry == null || TdbSession.Catalog == null) return (false, Title + "this switch is one object already.");
            var shape = TdbSession.SwitchShapes?.Shapes.FirstOrDefault(s => s.Id == entry.Shape);
            EditorObject junction;
            List<EditorObject> overlays;
            lock (Lock)
            {
                var tile = GetTile(entry.TileX, entry.TileZ).Where(o => !o.Deleted).ToList();
                junction = tile.FirstOrDefault(o => o.Source is TrackObj t && t.UID == entry.Junction && t.SectionIdx == entry.Shape);
                overlays = tile.Where(o => o.Source is DyntrackObj && (o.Source.UID == entry.MainOverlay || o.Source.UID == entry.DivergingOverlay)).ToList();
            }
            if (shape == null || junction == null) return (false, Title + "its junction was not found, nothing was changed.");
            List<DynSection> Sections(uint[] ids)
            {
                var found = ids.Select(i => TdbSession.Catalog.Section(i)).ToList();
                return found.Any(g => g == null) ? null : found.Select(DynSection.From).ToList();
            }
            var main = Sections(shape.Main);
            var diverging = Sections(shape.Diverging);
            if (main == null || diverging == null) return (false, Title + "its track sections are not in tsection.dat, nothing was changed.");
            var profile = (overlays.FirstOrDefault(o => o.Source.UID == entry.MainOverlay)?.Source as DyntrackObj)?.ShapeTemplate;
            var why = GiveOwnShape(shape, main, diverging, profile, () => !string.Equals(junction.Source.FileName, shape.FileName, StringComparison.OrdinalIgnoreCase));
            if (why != null) return (false, Title + "it stays as it is, " + why + ".");
            ObjectState before, after;
            lock (Lock)
            {
                before = ObjectState.Capture(junction.Source);
                junction.Source.FileName = shape.FileName;
                after = ObjectState.Capture(junction.Source);
                Commit(junction, before);
            }
            var first = EditHistory.Count;
            EditHistory.Done(new ObjectEditAction(this, junction, before, after));
            if (overlays.Count > 0)
            {
                SetDeleted(overlays, true);
                EditHistory.Done(new DeleteAction(this, overlays));
                EditHistory.CombineLast(EditHistory.Count - first, "switch " + shape.Id.ToString(CultureInfo.InvariantCulture) + " made one object");
            }
            entry.Gone = () => overlays.All(o => o.Deleted);
            lock (Lock)
            {
                Selected.Clear();
                Selected.Add(junction);
                Focus = junction;
            }
            Trace.TraceInformation("ORE spike switch: shape {0} (junction {1} {2} UiD {3}) has its own shape file {4}, {5} overlay tracks removed", shape.Id, junction.TileX, junction.TileZ, junction.Source.UID, shape.FileName, overlays.Count);
            return (true, Title + "it is one object now. Save writes its shape to the route's SHAPES folder.");
        }

        /// <summary>UI thread: place a planned switch as one undo step and record the new path.</summary>
        void ApplySwitch(SwitchPlan sp, Action<SplineRecord> fill)
        {
            if (sp.Cut.Deleted || !TdbSession.Ready || TdbSession.Working)
            {
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "The switch was not made: " + (sp.Cut.Deleted ? "the track was deleted meanwhile" : "the track database is busy, try again when it has finished"));
                return;
            }
            var layout = sp.Layout;
            var mainIds = TdbSession.UseDynamicSections(layout.MainSections);
            var divIds = TdbSession.UseDynamicSections(layout.DivergingSections);
            var shape = TdbSession.AddSwitchShape(mainIds.SectionIds, divIds.SectionIds);
            // The switch draws itself. A track profile that can't be put in a shape file still needs the two overlay tracks.
            EditorObject made = null;
            var own = GiveOwnShape(shape, layout.MainSections, layout.DivergingSections, sp.TrackProfile, () => made == null || made.Deleted);
            var label = sp.Label + ", shape " + shape.Id.ToString(CultureInfo.InvariantCulture);
            var first = EditHistory.Count;
            PlacePose Pose(DynObjectPlan p) => new PlacePose { TileX = p.TileX, TileZ = p.TileZ, P = p.Position, Hpr = p.Hpr };
            (List<EditorObject> Placed, List<string> Problems) Dyn(List<DynObjectPlan> plans, bool track, string profile) => plans.Count == 0
                ? (new List<EditorObject>(), new List<string>())
                : PlaceNow(new PlaceRequest { Poses = plans.Select(Pose).ToList(), DynSections = plans.Select(p => p.Sections.ToList()).ToList(), DynProfile = profile, Track = track, Label = label });
            var keep = layout.Parts.Concat(layout.Others).ToList();
            var (track, problems) = Dyn(keep, true, sp.TrackProfile);
            var junctionPose = Pose(layout.Main).Normalized();
            var template = ORE.Formats.WorldBlocks.NewTrackBlock(shape.Id, shape.FileName, 1, true, junctionPose.TileX, junctionPose.TileZ);
            var (junction, p2) = PlaceNow(new PlaceRequest { Poses = new List<PlacePose> { junctionPose }, ItemTemplate = template, Track = true, Label = label });
            var overlays = new List<EditorObject>();
            if (own != null)
            {
                var (overlay1, p3) = Dyn(new List<DynObjectPlan> { layout.Main }, false, sp.TrackProfile);
                var (overlay2, p5) = Dyn(new List<DynObjectPlan> { layout.Diverging }, false, sp.PathProfile);
                overlays.AddRange(overlay1); overlays.AddRange(overlay2);
                problems.AddRange(p3); problems.AddRange(p5);
            }
            var (rest, p4) = Dyn(layout.Rest, true, sp.PathProfile);
            problems.AddRange(p2); problems.AddRange(p4);
            if (track.Count != keep.Count || junction.Count != 1 || overlays.Count != (own != null ? 2 : 0) || rest.Count != layout.Rest.Count)
            {
                while (EditHistory.Count > first && EditHistory.Undo()) { }
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "The switch was not made: " + (problems.FirstOrDefault() ?? "a piece could not be placed"));
                return;
            }
            if (TdbSession.IsLocked(sp.Cut))
                Trace.TraceInformation("ORE spike switch: Z-removed the cut track piece: {0}", TdbSession.Toggle(new List<EditorObject> { sp.Cut }));
            SetDeleted(new List<EditorObject> { sp.Cut }, true);
            EditHistory.Done(new DeleteAction(this, new List<EditorObject> { sp.Cut }));
            EditHistory.CombineLast(EditHistory.Count - first, label);

            var j = junction[0];
            made = j;
            if (own != null)
            {
                Trace.TraceWarning("ORE spike switch: drawn by two overlay tracks: {0}", own);
                TdbSession.SwitchOverlays.Add(new SpikeSwitchOverlays.Entry
                {
                    Shape = shape.Id, TileX = j.TileX, TileZ = j.TileZ, Junction = j.Source.UID,
                    MainOverlay = overlays[0].Source.UID, DivergingOverlay = overlays[1].Source.UID,
                    Gone = () => overlays.All(o => o.Deleted),   // undone: not written
                });
                if (overlays.Any(o => o.TileX != j.TileX || o.TileZ != j.TileZ))
                    Trace.TraceWarning("ORE spike switch: an overlay landed in another tile than the junction; ORE-spikeswitches.txt keeps the junction's tile");
            }

            lock (SplineRecords)
                foreach (var record in SplineRecords.Where(r => r.Objects.Contains(sp.Cut)))
                {
                    var i = record.Objects.IndexOf(sp.Cut);
                    record.Objects.RemoveAt(i);
                    record.Objects.InsertRange(i, track);
                    SplinesDirty = true;
                }
            // The new path is kept like any spike path.
            FinishSpikeBuild(rest, new List<EditorObject>(), null, label, fill);
            Trace.TraceInformation("ORE spike switch: {0}; junction {1} {2} UiD {3}", label, j.TileX, j.TileZ, j.Source.UID);
        }
    }
}
