// ORE - Other Route Editor
// File: Viewport/SpikePath.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-18 14:26 UTC  Created (P3 splines, user design). Spike path tool:
//                           SpikeTool      shared state for the Spike path pane (kind Track / Road / Objects, mode Path /
//                                          Smooth curve / Smooth angle, profile, object spacing / side offset, top-down
//                                          view option, Start / Pause / Stop / Cancel requests, status line)
//                           ObjectSelection (updater thread) click = add a spike where it lengthens the path least (user:
//                                          spike N may go between existing spikes), first / last click near an open end
//                                          snaps the path's start / end onto it (direction fixed), drag a spike to move
//                                          it, Shift+click deletes it, Backspace removes the last added, NumPad 9 / 3
//                                          raise / lower the next spike (track lofted over terrain or objects); live
//                                          preview with the ghost spike, a solid band as wide as the gauge (profile, else
//                                          .trk, else 1 m) and 0.1 m thick, red with the reason when the path crosses
//                                          itself, doubles back or is too long (refused)
//                           Build (Stop)   Track / Road: SplinePath.March + DynamicTrackPlan.Split -> Dyntracks as one
//                                          undo step, pending TDB / RDB adds; Objects: the chosen library entry repeated
//                                          along the line (spacing, side offset, facing along the path)
//                           Smooth         Tools > Smooth curve / Smooth angle: a selected connected run of plain track
//                                          or dynamic track becomes spikes (ends fixed); Stop replaces the run, Z-removing
//                                          locked pieces in the same undo step
//                           Profile        right-click Track profile: selected dynamic tracks get a profile from the
//                                          route's TrackProfiles (ShapeTemplate), one undo step
//                           SplineStore    <route>\ORE-splines.dat: kind, profile, mode, fixed ends, spikes and the built
//                                          objects (tile + UiD) of each path, so a path can be edited again (right-click
//                                          Edit spike path); written on Save with a .bak
//   2026-12-18 15:53 UTC  User: Smooth made another curve instead of flattening the run. Track / road paths now use
//                         SplinePath.SmoothRun (curvature taken from the line and eased without lag, ends landed by a
//                         small curvature correction) instead of March; harness S-curve: 1.8 m off the run instead of 13 m.
//   2026-12-18 19:58 UTC  User: spikes need a clear way to be selected, moved and deleted, and editing spikes must bring up
//                         the Spike path pane. A click selects a spike (white with a ring) and shows the 3-axis gizmo on it
//                         (MoveGizmo.cs): drag an arrow = move along that axis only (X / Z keep the height above ground, Y
//                         changes the height; Ctrl = 0.1 m steps), the centre square or the spike itself = free along the
//                         ground; Del or the pane's Delete spike removes it; a new spike is selected. The move cursor shows
//                         over spikes and the gizmo. SpikeTool.Started lets the editor open the pane whenever the tool starts.
//   2026-12-18 22:27 UTC  User: the spike at the pointer did not snap to track ends (pending or in the database). The
//   2026-12-22 02:51 UTC  Spike pane shows the approximate path length (PathLengthM from SplinePath.Length).
//   2026-12-22 03:19 UTC  Built and spiked dynamic track gets ShapeTemplate = the route's default profile id (TrProfile) when none is chosen.
//   2026-12-22 03:37 UTC  Track profile lists use the file id (ProfileId) so ShapeTemplate matches ORTS; the Name inside the file was never matched.
//                         pointer spike now snaps onto the nearest open track / road end within the snap radius (yellow post,
//                         status line says so), open ends are marked with cyan posts, and the snapped spike becomes the
//                         path's fixed start (first or before the first) or fixed end (after the last); the first / last
//                         spike dragged onto an open end snaps too. Snap follows the Track tab's Snap to open ends tick.
//   2026-12-18 22:33 UTC  User: the ribbon must clear the railhead: it now runs 0.3 to 0.4 m above the track line.
//   2026-12-18 22:36 UTC  User: each spike is drawn as a solid cylinder, 0.5 m radius and 1 m high, on the spike's height (same
//                         colours as before; a thin line to the ground when lifted; ring round the selected one).
//   2026-12-18 20:08 UTC  Spike paths split dynamic track by the max sections setting (empty = no limit).
//   2026-12-18 23:28 UTC  User: a spike path (Path mode) runs exactly through every spike (SplinePath.ThroughSpikes); Smooth curve / Smooth
//                         angle still use SmoothRun. A span that would have to turn back is refused with the spikes named.
//   2026-12-18 23:56 UTC  User: the path no longer follows the pointer (the ghost spike is drawn but not planned in; the path changes on a
//                         click or a spike drag only). KeepClear: added / dragged spikes stay spikeTrackClearance (4 m) from other
//                         track (road) centre lines unless dropped within 0.75 m of a centre line (crossing).
//   2026-12-20 18:26 UTC  EXPERIMENTAL spike switch: KeepClear clearance x KeepClearFactor (25% within 10 m / 50% within 20 m of a
//                         spike switch's new path start); BeginSpikeEdit clears that zone.
//   2026-12-20 18:56 UTC  User: Cancel after Edit spike path restores the path's pieces deleted while editing (one undo step).
//                         Dynamic switch rework: AddSpike orients a switch path's start (OrientSwitchStart), Stop of a switch path
//                         builds the switch (PlanSwitch / ApplySwitch), FinishSpikeBuild starts a switch path asked for meanwhile.
//   2026-12-21 23:38 UTC  P6: spike keys from the key map (SpikeHeightUp / Down, SpikeRemoveLast, SpikeDelete).
//   2026-12-23 11:16 UTC  User: backups go through BackupStore (Settings > Cleanup > Backup folder).
//   2026-12-23 11:31 UTC  T1: asks RouteAccess first (read-only route).
//   2026-12-23 22:56 UTC  Settings changed while a route is open: only the changed starting values are taken over.
//   2026-12-24 21:31 UTC  User (flicker): a path with a warning no longer redraws the Spike path pane on every frame.
//   2026-12-24 22:47 UTC  User: the library entries Spike track and Spike road start a spike path (StartSpikeEntry).
//   2026-12-25 22:53 UTC  User: Smooth curve / angle take selected pieces with open or crooked joints between them (TrackRun.Join) instead of refusing.
//   2026-12-27 02:34 UTC  User: Edit spike path shows the orange ribbon on the track where it lies now (FollowTrack: the spikes go along with track that was
//                         moved, graded or laid on the ground since), and its edges are seen through the ground. More tracks beside the path, on the left and
//                         / or right as the camera sees it, with a track spacing; one path, one undo step. Keys of other commands and other menu items cancel a path.
//   2026-12-27 02:48 UTC  User: Straighten track, as Smooth curve / Smooth angle: the selected run becomes a straight line from end to end, with one
//                         curve of EndRadius at each end (SplinePath.Straighten).
//   2026-12-27 02:57 UTC  User: consecutive spike paths edited as one (JoinedPaths, BeginEditJoined): one path after Apply, its line unchanged where no spike was
//                         changed (the spike at a joint keeps its direction).
//   2026-12-28 23:35 UTC  Smooth angle keeps to the ruling grade and asks before it goes over it.
//   2026-12-29 05:16 UTC  User: Smooth angle on tracks side by side: SideBySide tells that the selected pieces are more than one line.
//   2026-12-29 06:00 UTC  User: up to 20 tracks on each side of a spike path (counts instead of ticks). Smooth curve, Straighten track (and Smooth angle of a
//                         path) take all tracks of a spike path with several, or evenly spaced tracks side by side, also double-track pieces.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ORE.TrackDb;
using Orts.Formats.Msts;
using Orts.Simulation;
using Orts.Viewer3D;
using Orts.Viewer3D.Processes;

namespace ORE
{
    public enum SpikeKind { Track, Road, Objects }

    public enum SpikeMode { Path, SmoothCurve, SmoothAngle, Straighten }

    /// <summary>Shared state of the Spike path tool (UI thread sets, updater thread reads).</summary>
    public static class SpikeTool
    {
        public static volatile bool Running, Paused;
        public static volatile SpikeKind Kind = SpikeKind.Track;
        public static volatile SpikeMode Mode = SpikeMode.Path;
        /// <summary>Track profile name (ShapeTemplate) for built dynamic track, or null for the route default.</summary>
        public static volatile string Profile;
        public static float Spacing = 50, SideOffset;
        /// <summary>User: more tracks beside the spiked one, this far from it (centre to centre).</summary>
        public static float TrackSpacing = 4;
        /// <summary>Straighten track: the radius of the curve at each end.</summary>
        public static float EndRadius = 500;
        // The sides are kept as left / right of the path's own direction, so turning the camera never moves a track; the pane's
        // numbers are left / right as the camera sees the path. Before there is a path the two are the same.
        static readonly object SideLock = new object();
        static int pathLeft, pathRight;
        static bool viewReversed, wayKnown;
        /// <summary>Counts changes that need a new plan (sides, spacing).</summary>
        public static volatile int TracksVersion;

        /// <summary>How many tracks lie left / right of the path, seen along its own direction.</summary>
        public static int PathLeft { get { lock (SideLock) return pathLeft; } }
        public static int PathRight { get { lock (SideLock) return pathRight; } }
        /// <summary>The same as seen from the camera.</summary>
        public static int CameraLeft { get { lock (SideLock) return viewReversed ? pathRight : pathLeft; } }
        public static int CameraRight { get { lock (SideLock) return viewReversed ? pathLeft : pathRight; } }

        static int InRange(int tracks) => Math.Max(0, Math.Min(TrackRun.MostAside, tracks));

        public static void SetCameraSide(bool left, int tracks)
        {
            lock (SideLock)
                if (left != viewReversed) pathLeft = InRange(tracks); else pathRight = InRange(tracks);
            TracksVersion++;
            NotifyChanged();
        }

        /// <summary>The sides of a stored path (left / right of its direction), or none (Smooth).</summary>
        public static void SetPathSides(int left, int right, bool known)
        {
            lock (SideLock)
            {
                pathLeft = InRange(left);
                pathRight = InRange(right);
                viewReversed = false;
                wayKnown = known;
            }
            TracksVersion++;
        }

        public static void SetTrackSpacing(float metres)
        {
            TrackSpacing = metres;
            TracksVersion++;
            NotifyChanged();
        }

        public static void SetEndRadius(float metres)
        {
            EndRadius = metres;
            TracksVersion++;
            NotifyChanged();
        }

        /// <summary>How far the path's right is the camera's right (1 = the camera looks along the path, -1 = against it), null = no path yet.
        /// The first time, the numbers stay as they are and the tracks take the side that was asked for; later the tracks stay and the numbers
        /// follow the camera.</summary>
        public static void SeenFrom(float? alike)
        {
            lock (SideLock)
            {
                var reversed = alike.HasValue && (wayKnown && Math.Abs(alike.Value) < 0.2f ? viewReversed : alike.Value < 0);
                if (alike.HasValue == wayKnown && reversed == viewReversed) return;
                if (alike.HasValue != wayKnown && reversed != viewReversed)
                {
                    (pathLeft, pathRight) = (pathRight, pathLeft);
                    TracksVersion++;
                }
                wayKnown = alike.HasValue;
                viewReversed = reversed;
            }
            NotifyChanged();
        }

        /// <summary>When a command's key cancelled the path: the same key must not start the next one.</summary>
        static long keyCancelled;
        public static bool JustCancelledByKey => DateTime.UtcNow.Ticks - System.Threading.Interlocked.Read(ref keyCancelled) < TimeSpan.TicksPerSecond;

        /// <summary>User: the key of another command leaves a spike path that is being edited, as Cancel does.</summary>
        public static bool CancelByKey()
        {
            if (!Running || Paused) return false;
            System.Threading.Interlocked.Exchange(ref keyCancelled, DateTime.UtcNow.Ticks);
            CancelRequested = true;
            return true;
        }
        public static volatile bool TopDown;
        /// <summary>Height of the next spike above the ground (NumPad 9 / 3 or typed in the pane).</summary>
        public static float HeightAboveGround;
        public static volatile string Status = "";
        public static volatile bool StatusBad;
        public static volatile int SpikeCount;
        /// <summary>Approximate length of the spike path in metres (straight lines between spikes), for the pane.</summary>
        public static volatile float PathLengthM;
        public static volatile bool StopRequested, CancelRequested, DeleteSpikeRequested;
        /// <summary>The selected spike (1-based for display; 0 = none) and its height above the ground.</summary>
        public static volatile int SelectedSpike;
        public static float SelectedHeightAboveGround;
        /// <summary>Raised on the UI thread's call to Start: the editor shows the Spike path pane (user: editing spikes
        /// must bring up the spike window).</summary>
        public static event Action Started;

        public static event Action Changed;
        public static void NotifyChanged() => Changed?.Invoke();

        /// <summary>The steepest grade of the path in the preview.</summary>
        public static volatile float Steepest;
        /// <summary>Asks about a grade over the limit (its rise); set by the editor window.</summary>
        public static Func<float, bool> ConfirmSteep;

        /// <summary>UI thread: Apply. Smooth angle asks before it goes over the ruling grade (user).</summary>
        public static void RequestApply()
        {
            if (Mode == SpikeMode.SmoothAngle && Steepest > PlaceTool.RulingGradeRise + 1e-5f && ConfirmSteep?.Invoke(Steepest) == false) return;
            StopRequested = true;
        }

        public static float StepLength => Math.Max(0.5f, EditorSettings.Current.GetFloat("splineStepLength", 5f));
        public static float MaxTurnChangeDeg => Math.Max(0.01f, EditorSettings.Current.GetFloat("splineMaxCurvatureChange", 1f));
        /// <summary>How many paths the edited one was made of: it may be that many times as long.</summary>
        public static volatile int Joined = 1;
        public static float MaxLength => Math.Max(1, Joined) * Math.Max(10f, EditorSettings.Current.GetFloat("splineMaxLength", 2000f));
        public static float MinRadius => Math.Max(1f, EditorSettings.Current.GetFloat("flexMinRadius", 150f));

        public static void LoadDefaults(ICollection<string> changed = null)
        {
            var s = EditorSettings.Current;
            bool Use(string key) => changed == null || changed.Contains(key);
            if (Use("spikeTopDown")) TopDown = s.GetBool("spikeTopDown", false);
            if (Use("spikeObjectSpacing")) Spacing = Math.Max(0.5f, s.GetFloat("spikeObjectSpacing", 50f));
            if (changed != null && Use("spikeTopDown") && Running) Orts.Viewer3D.OreEditorCamera.TopDownRequest = TopDown ? 1 : -1;
            if (Use("spikeTrackSpacing")) { TrackSpacing = Math.Max(1f, Math.Min(100f, s.GetFloat("spikeTrackSpacing", 4f))); TracksVersion++; }
            if (Use("straightenRadius")) { EndRadius = Math.Max(20f, Math.Min(20000f, s.GetFloat("straightenRadius", 500f))); TracksVersion++; }
            if (Use("spikeObjectSideOffset")) SideOffset = s.GetFloat("spikeObjectSideOffset", 0f);
        }

        /// <summary>UI thread: the top-down view option (remembered in ORE.ini).</summary>
        public static void SetTopDown(bool on)
        {
            TopDown = on;
            if (Running) Orts.Viewer3D.OreEditorCamera.TopDownRequest = on ? 1 : -1;
            try
            {
                EditorSettings.Current.TrySetText("spikeTopDown", on ? "true" : "false", out _);
                EditorSettings.Current.Save();
            }
            catch (Exception error)
            {
                OreLog.Write("Spike top-down setting not saved: " + error.Message);
            }
        }

        public static void Start(SpikeKind kind, SpikeMode mode = SpikeMode.Path)
        {
            Kind = kind;
            Mode = mode;
            Paused = false;
            StopRequested = CancelRequested = false;
            Running = true;
            SelectedSpike = 0;
            if (TopDown) Orts.Viewer3D.OreEditorCamera.TopDownRequest = 1;
            Started?.Invoke();
            NotifyChanged();
        }

        internal static void Ended()
        {
            Running = false;
            Paused = false;
            SpikeCount = 0;
            SelectedSpike = 0;
            SeenFrom(null);
            if (TopDown) Orts.Viewer3D.OreEditorCamera.TopDownRequest = -1;
            NotifyChanged();
        }
    }

    /// <summary>One stored spike path (ORE-splines.dat).</summary>
    public sealed class SplineRecord
    {
        public int Id;
        public SpikeKind Kind;
        public SpikeMode Mode;
        public string Profile;
        public string ObjectFile;
        public float Spacing, SideOffset;
        /// <summary>More tracks on the left / right of the path's direction, TrackSpacing apart.</summary>
        public int TracksLeft, TracksRight;
        public float TrackSpacing;
        /// <summary>Straighten track: radius of the curves at the ends; 0 = not stored.</summary>
        public float EndRadius;
        /// <summary>How many paths were put together in this one.</summary>
        public int Joined = 1;
        public TrackPose? Start, End;
        public readonly List<Spike> Spikes = new List<Spike>();
        /// <summary>Built objects as read from the file (tile, UiD), resolved to EditorObjects on use.</summary>
        public readonly List<(int TileX, int TileZ, uint UiD)> Keys = new List<(int, int, uint)>();
        public readonly List<Orts.Viewer3D.EditorObject> Objects = new List<Orts.Viewer3D.EditorObject>();
    }
}

namespace Orts.Viewer3D
{
    using ORE;

    public partial class ObjectSelection
    {
        // ------------------------------------------------------------------ state (under Lock)

        readonly List<Spike> Spikes = new List<Spike>();
        /// <summary>Fixed path start (facing along the path) and end (facing along the path, i.e. into the end).</summary>
        TrackPose? SpikeStart, SpikeEnd;
        /// <summary>Objects the build replaces (Smooth, Edit spike path) and the record it updates.</summary>
        List<EditorObject> SpikeReplace = new List<EditorObject>();
        SplineRecord SpikeRecord;
        int SpikeDrag = -1;
        Spike SpikeDragOriginal;
        /// <summary>The selected spike (gizmo, Del), or -1 (under Lock).</summary>
        int SpikeSelected = -1;
        /// <summary>Gizmo drag on a spike: locked axis (GizmoX / Y / Z) or GizmoNone (free along the ground).</summary>
        int SpikeDragAxis = GizmoNone;
        Vector3 SpikeDragGizmoOrigin;
        float SpikeDragAxisStart, SpikeDragAbove;
        int SpikePressX, SpikePressY;
        bool SpikeDragMoved;
        int SpikeGizmoHot = GizmoNone;
        /// <summary>The selected spike's gizmo place (camera-relative), drawn in PrepareSpikeFrame (under Lock).</summary>
        Vector3? SpikeGizmoOrigin;
        int SpikeLastAdded = -1;
        int SpikeVersion, SpikePlannedVersion = -1, SpikePlannedTracks = -1;
        Vector3 SpikePlannedGhost;
        bool SpikePlannedGhostValid;
        SpikePlan SpikePreview;
        readonly List<VertexPositionColor> SpikeLines = new List<VertexPositionColor>();
        readonly List<VertexPositionColor> SpikeBand = new List<VertexPositionColor>();
        /// <summary>The ribbon's edges and the spikes' posts, drawn over everything: they are seen when the ground covers them (user).</summary>
        readonly List<VertexPositionColor> SpikeOutline = new List<VertexPositionColor>();
        bool SpikeWasRunning;

        static readonly List<SplineRecord> SplineRecords = new List<SplineRecord>();
        static bool SplinesLoaded;
        public static bool SplinesDirty { get; private set; }

        static readonly Color BandColor = new Color(255, 140, 0);
        static readonly Color BandBadColor = new Color(230, 30, 30);
        static readonly Color SpikeColor = new Color(255, 230, 0);
        static readonly Color SpikeHoverColor = Color.White;
        static readonly Color SpikeGhostColor = new Color(0, 230, 255);
        static readonly Color SpikeFixedColor = new Color(255, 0, 255);

        sealed class SpikePlan
        {
            public string Problem;
            public readonly List<string> Warnings = new List<string>();
            public SplineRun Run;
            public TrackPose StartPose;
            public List<DynObjectPlan> Dyn;
            public readonly List<PlacePose> ObjectPoses = new List<PlacePose>();
            /// <summary>Centre line points for drawing (with heights).</summary>
            public readonly List<TrackPose> Line = new List<TrackPose>();
            /// <summary>The tracks beside the path (left, right of its direction) and their centre lines.</summary>
            public readonly List<DynObjectPlan> Beside = new List<DynObjectPlan>();
            public readonly List<List<TrackPose>> BesideLines = new List<List<TrackPose>>();
            public float Length;
        }

        // ------------------------------------------------------------------ UI thread: starting

        /// <summary>UI thread: begin a spike edit with given spikes (Smooth, Edit spike path).</summary>
        public void BeginSpikeEdit(IList<Spike> spikes, TrackPose? start, TrackPose? end, List<EditorObject> replace, SplineRecord record, SpikeKind kind, SpikeMode mode, int joined = 1)
        {
            SpikeTool.Joined = joined;
            lock (Lock)
            {
                Spikes.Clear();
                Spikes.AddRange(spikes.Select(s => s.Copy()));
                SplinePath.KeepHeadings(Spikes);
                SpikeStart = start;
                SpikeEnd = end;
                SpikeReplace = replace ?? new List<EditorObject>();
                SpikeRecord = record;
                SpikeDrag = -1;
                SpikeSelected = -1;
                SpikeGizmoOrigin = null;
                SpikeLastAdded = -1;
                SpikeVersion++;
                SwitchClearZone = null; // EXPERIMENTAL-SPIKESWITCH
                SwitchPoint = null; // EXPERIMENTAL-SPIKESWITCH
            }
            SpikeTool.Start(kind, mode);
        }

        /// <summary>UI thread: a fresh spike path (Spike path pane Start).</summary>
        public void BeginSpikePath(SpikeKind kind)
        {
            BeginSpikeEdit(new List<Spike>(), null, null, null, null, kind, SpikeMode.Path);
        }

        /// <summary>UI thread: when "Spike track" or "Spike road" is the library entry to place, start that spike path instead of
        /// Place mode. False for any other entry.</summary>
        public bool StartSpikeEntry()
        {
            var entry = PlaceTool.Entry;
            if (entry?.IsSpike != true) return false;
            PlaceTool.Repeat = false;
            PlaceTool.Mode = ToolMode.Select;
            if (SpikeTool.JustCancelledByKey) { }   // the key left the path that was being edited: it does not start a new one
            else if (SpikeTool.Running)
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "A spike path is being edited: Apply or Cancel it first");
            else
            {
                BeginSpikePath(entry.IsRoadShape ? SpikeKind.Road : SpikeKind.Track);
                PlaceTool.Used(entry);
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Spike path started: click in the 3D view to add spikes, Apply builds it");
            }
            PlaceTool.NotifyChanged();
            return true;
        }

        /// <summary>UI thread: leave the path that is being edited, as Cancel does, at once (a menu command comes right after).</summary>
        public void CancelSpikePath()
        {
            if (!SpikeTool.Running) return;
            List<EditorObject> back;
            lock (Lock) back = SpikeReplace.Where(o => o.Deleted).ToList();
            if (back.Count > 0)
            {
                SetDeleted(back, false);
                EditHistory.Done(new PlaceAction(this, back, "spike path cancelled: " + back.Count + " piece(s) restored"));
            }
            SwitchAfterBuild = null; // EXPERIMENTAL-SPIKESWITCH
            ClearSpikes();
            SpikeTool.Status = "Spike path cancelled";
            SpikeTool.Ended();
            Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Spike path cancelled");
        }

        void ClearSpikes()
        {
            lock (Lock)
            {
                Spikes.Clear();
                SpikeStart = SpikeEnd = null;
                SpikeReplace = new List<EditorObject>();
                SpikeRecord = null;
                SpikeDrag = -1;
                SpikeSelected = -1;
                SpikeGizmoOrigin = null;
                SpikeLastAdded = -1;
                SpikePreview = null;
                SpikeLines.Clear();
                SpikeBand.Clear();
                SpikeOutline.Clear();
                SpikeVersion++;
                SwitchPoint = null; // EXPERIMENTAL-SPIKESWITCH
                SwitchClearZone = null; // EXPERIMENTAL-SPIKESWITCH
            }
        }

        // ------------------------------------------------------------------ updater thread: input

        /// <summary>Updater thread, before the other placement input. True while the tool takes the mouse.</summary>
        bool HandleSpikeInput()
        {
            if (!SpikeTool.Running)
            {
                if (SpikeWasRunning)
                {
                    SpikeWasRunning = false;
                    ClearSpikes();
                }
                return false;
            }
            SpikeWasRunning = true;
            if (SpikeTool.CancelRequested)
            {
                SpikeTool.CancelRequested = false;
                // User: Cancel after Edit spike path must revert, never lose the path: pieces of the edited path that were
                // deleted while editing come back (one undo step).
                List<EditorObject> edited;
                lock (Lock) edited = SpikeReplace.ToList();
                if (edited.Count > 0)
                    lock (Lock)
                        PendingUiActions.Add(() =>
                        {
                            var back = edited.Where(o => o.Deleted).ToList();
                            if (back.Count == 0) return;
                            SetDeleted(back, false);
                            EditHistory.Done(new PlaceAction(this, back, "spike path cancelled: " + back.Count + " piece(s) restored"));
                        });
                SwitchAfterBuild = null; // EXPERIMENTAL-SPIKESWITCH
                ClearSpikes();
                SpikeTool.Status = "Spike path cancelled";
                if (SpikeTool.JustCancelledByKey) Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Spike path cancelled");
                SpikeTool.Ended();
                SpikeWasRunning = false;
                return false;
            }
            if (SpikeTool.StopRequested)
            {
                SpikeTool.StopRequested = false;
                if (BuildSpikePath())
                {
                    ClearSpikes();
                    SpikeTool.Ended();
                    SpikeWasRunning = false;
                }
                else
                    SwitchAfterBuild = null; // EXPERIMENTAL-SPIKESWITCH
                return true;
            }
            lock (Lock) { GhostValid = false; TrackGhostValid = false; GhostTrail.Clear(); }
            if (SpikeTool.Paused)
            {
                UpdateSpikePreview(null);
                return false;   // paused: the view and selection work as usual, the path stays drawn
            }

            var ctrl = UserInput.IsKeyDown(Keys.LeftControl) || UserInput.IsKeyDown(Keys.RightControl);
            var shift = UserInput.IsKeyDown(Keys.LeftShift) || UserInput.IsKeyDown(Keys.RightShift);
            var heightStep = ctrl ? 0.1f : 0.5f;
            if (ORE.EditorKeys.Pressed("SpikeHeightUp")) { SpikeTool.HeightAboveGround += heightStep; SpikeTool.NotifyChanged(); }
            if (ORE.EditorKeys.Pressed("SpikeHeightDown")) { SpikeTool.HeightAboveGround -= heightStep; SpikeTool.NotifyChanged(); }
            if (ORE.EditorKeys.Pressed("SpikeRemoveLast"))
                lock (Lock)
                {
                    var index = SpikeLastAdded >= 0 && SpikeLastAdded < Spikes.Count ? SpikeLastAdded : Spikes.Count - 1;
                    if (index >= 0) RemoveSpikeAt(index);
                    SpikeLastAdded = -1;
                }
            if (ORE.EditorKeys.Pressed("SpikeDelete") || SpikeTool.DeleteSpikeRequested)
            {
                SpikeTool.DeleteSpikeRequested = false;
                lock (Lock)
                    if (SpikeSelected >= 0 && SpikeSelected < Spikes.Count)
                    {
                        RemoveSpikeAt(SpikeSelected);
                        SpikeSelected = Spikes.Count == 0 ? -1 : Math.Min(SpikeSelected, Spikes.Count - 1);
                    }
            }

            var x = UserInput.MouseX;
            var y = UserInput.MouseY;
            var inside = InsideView(x, y);
            var ground = inside ? GroundAtScreen(x, y) : null;
            Spike ghost = null;
            if (ground != null)
                ghost = new Spike { TileX = ground.Value.TileX, TileZ = ground.Value.TileZ, P = ground.Value.Location + new Vector3(0, SpikeTool.HeightAboveGround, 0) };

            if (SpikeDrag >= 0)
            {
                if (UserInput.IsMouseLeftButtonDown)
                {
                    if (!SpikeDragMoved && (Math.Abs(x - SpikePressX) > 4 || Math.Abs(y - SpikePressY) > 4))
                        SpikeDragMoved = true;
                    if (!SpikeDragMoved)
                    {
                        // A click without a drag only selects.
                    }
                    else if (SpikeDragAxis != GizmoNone)
                        DragSpikeOnAxis(x, y, ctrl);
                    else if (ground != null)
                        lock (Lock)
                            if (SpikeDrag < Spikes.Count)
                            {
                                var above = SpikeDragAbove;
                                var moved = new Spike { TileX = ground.Value.TileX, TileZ = ground.Value.TileZ, P = ground.Value.Location + new Vector3(0, above, 0) };
                                // A spike sitting on a fixed end no longer holds it once dragged away; the first / last
                                // spike dragged onto an open end snaps there and fixes the path's start / end.
                                if (SpikeDrag == 0) SpikeStart = null;
                                if (SpikeDrag == Spikes.Count - 1 && Spikes.Count > 1) SpikeEnd = null;
                                var target = SpikeSnapTarget(moved);
                                if (target.HasValue)
                                {
                                    var t = target.Value.Outward;
                                    moved = new Spike { TileX = t.TileX, TileZ = t.TileZ, P = t.P };
                                    if (SpikeDrag == 0) SpikeStart = t;
                                    else if (SpikeDrag == Spikes.Count - 1) SpikeEnd = TrackGeometry.Reverse(t);
                                }
                                else
                                    moved = KeepClear(moved);
                                Spikes[SpikeDrag] = moved;
                                SpikeVersion++;
                            }
                }
                else
                {
                    lock (Lock)
                    {
                        var problem = SplinePath.Problem(Spikes, SpikeTool.MaxLength);
                        if (problem != null && SpikeDragOriginal != null && SpikeDrag < Spikes.Count)
                        {
                            Spikes[SpikeDrag] = SpikeDragOriginal;
                            SpikeVersion++;
                            Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Spike not moved: " + problem);
                        }
                        SpikeDrag = -1;
                        SpikeDragAxis = GizmoNone;
                    }
                }
                WantMoveCursor = true;
                UpdateSpikePreview(null);
                return true;
            }

            var hover = inside ? SpikeAtScreen(x, y) : -1;
            SpikeGizmoHot = GizmoNone;
            lock (Lock)
                if (inside && SpikeGizmoOrigin.HasValue && SpikeSelected >= 0)
                    SpikeGizmoHot = GizmoHit(SpikeGizmoOrigin.Value, x, y);
            if (SpikeGizmoHot != GizmoNone) hover = -1;
            WantMoveCursor = hover >= 0 || SpikeGizmoHot != GizmoNone;
            if (UserInput.IsMouseLeftButtonPressed && inside)
            {
                SpikePressX = x;
                SpikePressY = y;
                SpikeDragMoved = false;
                if (SpikeGizmoHot != GizmoNone)
                    BeginSpikeGizmoDrag(SpikeGizmoHot, x, y);
                else if (hover >= 0)
                {
                    lock (Lock)
                    {
                        if (shift)
                        {
                            RemoveSpikeAt(hover);
                            SpikeSelected = -1;
                        }
                        else
                        {
                            // Select it; holding the button and dragging moves it along the ground.
                            SpikeSelected = hover;
                            SpikeDrag = hover;
                            SpikeDragAxis = GizmoNone;
                            SpikeDragOriginal = Spikes[hover].Copy();
                            SpikeDragAbove = AboveGround(Spikes[hover]);
                        }
                    }
                }
                else if (ghost != null)
                    AddSpike(ghost);
                else
                    Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "No spike: no ground under the pointer");
            }
            UpdateSpikePreview(hover >= 0 || SpikeDrag >= 0 || SpikeGizmoHot != GizmoNone ? null : ghost, hover);
            return true;
        }

        /// <summary>Esc: drop the selected spike. False when none was selected.</summary>
        bool DeselectSpike()
        {
            lock (Lock)
            {
                if (SpikeSelected < 0) return false;
                SpikeSelected = -1;
                SpikeVersion++;
                return true;
            }
        }

        float AboveGround(Spike s)
        {
            var g = GroundAtWorld(s.TileX, s.TileZ, s.P.X, s.P.Z);
            return float.IsNaN(g) ? 0 : s.P.Y - g;
        }

        /// <summary>Press on the selected spike's gizmo: an axis-locked drag (or a free one from the centre square).</summary>
        void BeginSpikeGizmoDrag(int handle, int x, int y)
        {
            lock (Lock)
            {
                if (SpikeSelected < 0 || SpikeSelected >= Spikes.Count || !SpikeGizmoOrigin.HasValue) return;
                SpikeDrag = SpikeSelected;
                SpikeDragOriginal = Spikes[SpikeSelected].Copy();
                SpikeDragAbove = AboveGround(SpikeDragOriginal);
                SpikeDragAxis = handle == GizmoCentre ? GizmoNone : handle;
                SpikeDragGizmoOrigin = SpikeGizmoOrigin.Value;
            }
            if (SpikeDragAxis != GizmoNone)
            {
                var t = AxisParam(SpikeDragGizmoOrigin, SpikeDragAxis, x, y);
                if (!t.HasValue)
                {
                    lock (Lock) { SpikeDrag = -1; SpikeDragAxis = GizmoNone; }
                    Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "That arrow points at you: turn the view a little to drag along it");
                    return;
                }
                SpikeDragAxisStart = t.Value;
            }
        }

        /// <summary>Axis-locked spike drag: X / Z keep its height above the ground, Y changes its height.</summary>
        void DragSpikeOnAxis(int x, int y, bool ctrl)
        {
            var t = AxisParam(SpikeDragGizmoOrigin, SpikeDragAxis, x, y);
            if (!t.HasValue) return;
            var delta = t.Value - SpikeDragAxisStart;
            if (ctrl) delta = (float)Math.Round(delta / 0.1f) * 0.1f;
            lock (Lock)
            {
                if (SpikeDrag < 0 || SpikeDrag >= Spikes.Count || SpikeDragOriginal == null) return;
                var o = SpikeDragOriginal;
                Spike moved;
                if (SpikeDragAxis == GizmoY)
                    moved = new Spike { TileX = o.TileX, TileZ = o.TileZ, P = o.P + new Vector3(0, delta, 0) };
                else
                {
                    var p = o.P + GizmoAxisMsts(SpikeDragAxis) * delta;
                    var pose = new TrackPose(o.TileX, o.TileZ, p, 0, 0, 0);
                    pose = TrackGeometry.Normalize(pose);
                    var g = GroundAtWorld(pose.TileX, pose.TileZ, pose.P.X, pose.P.Z);
                    var y2 = float.IsNaN(g) ? o.P.Y : g + SpikeDragAbove;
                    moved = new Spike { TileX = pose.TileX, TileZ = pose.TileZ, P = new Vector3(pose.P.X, y2, pose.P.Z) };
                }
                Spikes[SpikeDrag] = moved;
                if (SpikeDrag == 0) SpikeStart = null;
                if (SpikeDrag == Spikes.Count - 1 && Spikes.Count > 1) SpikeEnd = null;
                SpikeVersion++;
            }
        }

        /// <summary>Under Lock.</summary>
        void RemoveSpikeAt(int index)
        {
            if (index < 0 || index >= Spikes.Count) return;
            if (index == 0) SpikeStart = null;
            if (index == Spikes.Count - 1) SpikeEnd = null;
            Spikes.RemoveAt(index);
            if (SpikeSelected == index) SpikeSelected = -1;
            else if (SpikeSelected > index) SpikeSelected--;
            SpikeVersion++;
        }

        /// <summary>The open track / road end (TDB, RDB or pending pieces) within the snap radius of a spike, or null
        /// (objects paths and snap off: none).</summary>
        PieceEnd? SpikeSnapTarget(Spike spike)
        {
            if (spike == null || SpikeTool.Kind == SpikeKind.Objects || !PlaceTool.TrackSnapOn) return null;
            return TrackSnap.Nearest(OpenEnds(), new TrackPose(spike.TileX, spike.TileZ, spike.P, 0, 0, 0), PlaceTool.TrackSnapRadius, SpikeTool.Kind == SpikeKind.Road);
        }

        /// <summary>The spikes with one more: on an open end it sits exactly on it, and becomes the path's fixed start
        /// (first spike, or put before the first) or fixed end (put after the last) when those are free.</summary>
        static (List<Spike> List, TrackPose? Start, TrackPose? End, int Index) WithSpike(List<Spike> spikes, TrackPose? start, TrackPose? end, Spike spike, PieceEnd? target)
        {
            var list = spikes.ToList();
            int index;
            if (target.HasValue)
            {
                var t = target.Value.Outward;
                spike = new Spike { TileX = t.TileX, TileZ = t.TileZ, P = t.P };
                if (list.Count == 0) { start = t; index = 0; }
                else
                {
                    index = SplinePath.InsertIndex(list, spike, start.HasValue, end.HasValue);
                    if (!end.HasValue && index == list.Count) end = TrackGeometry.Reverse(t);
                    else if (!start.HasValue && index == 0) start = t;
                }
            }
            else
                index = SplinePath.InsertIndex(list, spike, start.HasValue, end.HasValue);
            list.Insert(index, spike);
            return (list, start, end, index);
        }

        void AddSpike(Spike spike)
        {
            var target = SpikeSnapTarget(spike);
            if (!target.HasValue) spike = KeepClear(spike);
            lock (Lock)
            {
                OrientSwitchStart(spike);   // a dynamic switch path: the first added spike sets the way it leaves the track // EXPERIMENTAL-SPIKESWITCH
                var (list, start, end, index) = WithSpike(Spikes, SpikeStart, SpikeEnd, spike, target);
                var problem = SplinePath.Problem(list, SpikeTool.MaxLength);
                if (problem != null)
                {
                    Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Spike refused: " + problem);
                    return;
                }
                Spikes.Clear();
                Spikes.AddRange(list);
                SpikeStart = start;
                SpikeEnd = end;
                SpikeLastAdded = index;
                SpikeSelected = index;
                SpikeVersion++;
            }
            if (target.HasValue)
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Spike snapped onto an open " + (SpikeTool.Kind == SpikeKind.Road ? "road" : "track") + " end");
        }

        // User: spikes keep a clearance (Settings > Track > spikeTrackClearance, 4 m) from other track centre lines, unless the
        // pointer is right over a centre line (within CrossOnLine): then the spike may sit on it, to cross that track.
        const float CrossOnLine = 0.75f;
        static float TrackClearance => Math.Max(0f, EditorSettings.Current.GetFloat("spikeTrackClearance", 4f));
        Spike ClearIn, ClearOut;

        /// <summary>The spike moved straight out from the nearest track (road for a road path) centre line to the clearance
        /// distance, keeping its height above the ground. Objects paths and spikes over a centre line are left alone.</summary>
        Spike KeepClear(Spike s)
        {
            var clearance = TrackClearance * KeepClearFactor(s);   // eased near a spike switch (SpikeSwitchTool.cs) // EXPERIMENTAL-SPIKESWITCH
            if (s == null || SpikeTool.Kind == SpikeKind.Objects || clearance <= 0) return s;
            if (ClearIn != null && ClearIn.TileX == s.TileX && ClearIn.TileZ == s.TileZ && Vector3.DistanceSquared(ClearIn.P, s.P) < 0.0625f)
                return ClearOut;   // the track search runs over the whole database: not again for a pointer that hardly moved
            var result = s;
            var above = AboveGround(s);
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var hit = NearestLine(SpikeTool.Kind == SpikeKind.Road ? 1 : 0, new PlacePose { TileX = result.TileX, TileZ = result.TileZ, P = result.P }, clearance);
                if (hit == null) break;
                var here = new TrackPose(result.TileX, result.TileZ, result.P, 0, 0, 0);
                var d = TrackGeometry.Delta(hit.Value.Pose, here);
                d.Y = 0;
                var off = d.Length();
                if (off >= clearance - 0.01f) break;
                if (attempt == 0 && off <= CrossOnLine) break;   // over the centre line: allowed (crossing)
                if (off < 1e-3f) break;
                var moved = hit.Value.Pose.P + d / off * clearance;
                var pose = new PlacePose { TileX = hit.Value.Pose.TileX, TileZ = hit.Value.Pose.TileZ, P = new Vector3(moved.X, 0, moved.Z) }.Normalized();
                var ground = GroundAtWorld(pose.TileX, pose.TileZ, pose.P.X, pose.P.Z);
                pose.P.Y = (float.IsNaN(ground) ? result.P.Y - above : ground) + above;
                result = new Spike { TileX = pose.TileX, TileZ = pose.TileZ, P = pose.P };
            }
            ClearIn = s.Copy();
            ClearOut = result;
            return result;
        }

        /// <summary>The spike whose post is within 12 pixels of the pointer, or -1.</summary>
        int SpikeAtScreen(int x, int y)
        {
            var camera = Viewer.Camera;
            var viewport = Viewer.DefaultViewport;
            List<Spike> spikes;
            lock (Lock) spikes = Spikes.ToList();
            var best = -1;
            var bestD = 12f;
            for (var i = 0; i < spikes.Count; i++)
            {
                var s = spikes[i];
                foreach (var lift in new[] { 0f, 0.5f, 1f })
                {
                    var p = CameraRelative(new TrackPose(s.TileX, s.TileZ, s.P + new Vector3(0, lift, 0), 0, 0, 0));
                    var screen = viewport.Project(p, camera.XnaProjection, camera.XnaView, Matrix.Identity);
                    if (screen.Z <= 0 || screen.Z >= 1) continue;
                    var d = (float)Math.Sqrt((screen.X - x) * (screen.X - x) + (screen.Y - y) * (screen.Y - y));
                    if (d < bestD) { bestD = d; best = i; }
                }
            }
            return best;
        }

        // ------------------------------------------------------------------ planning

        static float HeadingOf(Vector3 dir) => (float)Math.Atan2(dir.X, dir.Z);   // 0 = north, clockwise

        /// <summary>The path for these spikes: Dyntracks (track / road) or object places, plus what is wrong with it.
        /// upTo114: cut into pieces as builds up to 114 did, to know the pieces of a path they built.</summary>
        SpikePlan PlanSpikes(List<Spike> spikes, TrackPose? fixedStart, TrackPose? fixedEnd, bool upTo114 = false)
        {
            var plan = new SpikePlan();
            if (spikes.Count < 2) return plan;
            plan.Problem = SplinePath.Problem(spikes, SpikeTool.MaxLength);
            var o = spikes[0];
            var pts = spikes.Select(s => SplinePath.Rel(s.TileX, s.TileZ, s.P, o.TileX, o.TileZ)).ToList();
            Vector3? startDir = fixedStart.HasValue ? SplinePath.Direction(fixedStart.Value) : (Vector3?)null;
            Vector3? endDir = fixedEnd.HasValue ? SplinePath.Direction(fixedEnd.Value) : (Vector3?)null;
            var kind = SpikeTool.Kind;

            if (kind == SpikeKind.Objects)
            {
                // Objects sit at the spikes' height above the ground, which follows the terrain between spikes.
                var above = spikes.Select((s, i) =>
                {
                    var g = GroundAtWorld(s.TileX, s.TileZ, s.P.X, s.P.Z);
                    return new Vector3(pts[i].X, float.IsNaN(g) ? 0 : s.P.Y - g, pts[i].Z);
                }).ToList();
                var line = SplinePath.Curve(above, startDir, endDir);
                var spacing = Math.Max(0.5f, SpikeTool.Spacing);
                var travelled = 0f;
                var next = 0f;
                for (var i = 0; i < line.Count; i++)
                {
                    if (i > 0)
                    {
                        var a = line[i - 1]; var b = line[i];
                        travelled += (float)Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Z - a.Z) * (b.Z - a.Z));
                    }
                    var dir = i + 1 < line.Count ? line[i + 1] - line[i] : line[i] - line[i - 1];
                    dir.Y = 0;
                    if (dir.LengthSquared() < 1e-8f) continue;
                    dir.Normalize();
                    var right = new Vector3(dir.Z, 0, -dir.X);
                    var p = line[i] + right * SpikeTool.SideOffset;
                    var groundHere = GroundAtWorld(o.TileX, o.TileZ, p.X, p.Z);
                    var place = new PlacePose { TileX = o.TileX, TileZ = o.TileZ, P = new Vector3(p.X, (float.IsNaN(groundHere) ? 0 : groundHere) + line[i].Y, p.Z), Hpr = new Vector3(MathHelper.ToDegrees(HeadingOf(dir)), 0, 0) }.Normalized();
                    plan.Line.Add(new TrackPose(place.TileX, place.TileZ, place.P, 0, HeadingOf(dir), 0));
                    if (travelled + 1e-3f >= next)
                    {
                        plan.ObjectPoses.Add(place);
                        next += spacing;
                    }
                }
                plan.Length = travelled;
                var entry = PlaceTool.Entry;
                if (plan.Problem == null && (entry == null || !entry.Placeable || entry.IsTrackShape))
                    plan.Warnings.Add("choose the object to repeat in the Object placement pane (not a track shape)");
                return plan;
            }

            PlaceTool.ApplySectionLimit();
            var catalog = TdbSession.Catalog;
            if (catalog == null)
            {
                plan.Problem = plan.Problem ?? "the track database is still loading";
                return plan;
            }
            SplineRun run;
            TrackPose start;
            // Straighten track: from end to end while there are no spikes in between; with some it goes through them, as any spike path.
            var straight = SpikeTool.Mode == SpikeMode.Straighten;
            if (straight && pts.Count == 2)
            {
                Vector3 On(TrackPose? end, Vector3 spike) => end.HasValue ? SplinePath.Rel(end.Value.TileX, end.Value.TileZ, end.Value.P, o.TileX, o.TileZ) : spike;
                run = SplinePath.Straighten(o.TileX, o.TileZ, On(fixedStart, pts[0]), fixedStart?.AY, On(fixedEnd, pts[1]), fixedEnd?.AY, SpikeTool.EndRadius, out var used, out var straightProblem, catalog, kind == SpikeKind.Road);
                if (run == null)
                {
                    plan.Problem = plan.Problem ?? straightProblem;
                    return plan;
                }
                if (used < SpikeTool.EndRadius * 0.99f)
                    plan.Warnings.Add(string.Format(CultureInfo.InvariantCulture, "the curves at the ends need a smaller radius to fit: {0:0} m", used));
                start = run.Start;
            }
            else if (SpikeTool.Mode == SpikeMode.Path || straight)
            {
                // User: the spikes are points ON the track: it runs through every one (seamless biarcs between them).
                var through = new List<Vector3>(pts);
                if (fixedStart.HasValue) through[0] = SplinePath.Rel(fixedStart.Value.TileX, fixedStart.Value.TileZ, fixedStart.Value.P, o.TileX, o.TileZ);
                if (fixedEnd.HasValue) through[through.Count - 1] = SplinePath.Rel(fixedEnd.Value.TileX, fixedEnd.Value.TileZ, fixedEnd.Value.P, o.TileX, o.TileZ);
                run = SplinePath.ThroughSpikes(o.TileX, o.TileZ, through, fixedStart?.AY, fixedEnd?.AY, out var throughProblem, catalog, kind == SpikeKind.Road, SplinePath.Headings(spikes));
                if (run == null)
                {
                    plan.Problem = plan.Problem ?? throughProblem;
                    return plan;
                }
                start = run.Start;
            }
            else
            {
            var dense = SplinePath.Curve(pts, startDir, endDir);
            float startRise;
            if (fixedStart.HasValue)
            {
                start = fixedStart.Value;
                startRise = PlaceTool.MatchGrade || SpikeTool.Mode != SpikeMode.Path ? GradeUnits.RiseOfAx(start.AX) : 0;
            }
            else
            {
                var k = Math.Min(dense.Count - 1, 8);
                var d = dense[k] - dense[0];
                var flat = (float)Math.Sqrt(d.X * d.X + d.Z * d.Z);
                d.Y = 0;
                start = new TrackPose(o.TileX, o.TileZ, o.P, 0, d.LengthSquared() > 0 ? HeadingOf(Vector3.Normalize(d)) : 0, 0);
                // The first grade follows the line (up to 25 m on).
                var far = dense.Count - 1;
                var run25 = 0f;
                for (var i = 1; i < dense.Count; i++)
                {
                    var a = dense[i - 1]; var b = dense[i];
                    run25 += (float)Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Z - a.Z) * (b.Z - a.Z));
                    if (run25 >= 25) { far = i; break; }
                }
                startRise = run25 > 0.5f ? (dense[far].Y - dense[0].Y) / run25 : 0;
                if (flat <= 0) startRise = 0;
            }
            var maxTurn = SpikeTool.Mode == SpikeMode.SmoothAngle ? MathHelper.Pi : MathHelper.ToRadians(SpikeTool.MaxTurnChangeDeg);
            // User 2026-12-18: Smooth made a different curve (March chased the line and lagged under the curvature cap).
            // SmoothRun follows the line's own curvature, eased without lag, and lands exactly on the fixed end.
            run = SplinePath.SmoothRun(start, dense, SpikeTool.StepLength, maxTurn, SpikeTool.Mode != SpikeMode.SmoothAngle, PlaceTool.MaxGradeChangeRise, 5, fixedEnd, startRise, SpikeTool.Mode == SpikeMode.SmoothAngle ? PlaceTool.RulingGradeRise * 0.999f : 0);
            }
            plan.Run = run;
            plan.StartPose = start;
            plan.Length = run.Length;
            if (run.Steps.Count == 0)
            {
                plan.Problem = plan.Problem ?? "the path is too short";
                return plan;
            }
            plan.Dyn = DynamicTrackPlan.Split(start, run.Steps, catalog, kind == SpikeKind.Road, out var splitProblem, upTo114 ? null : run.Breaks);
            if (plan.Dyn == null)
                plan.Problem = plan.Problem ?? splitProblem ?? "the path can't be cut into dynamic tracks";
            else
                AddCentreLine(plan.Line, plan.Dyn);
            // More tracks beside it (user). A dynamic switch path stays a single track.
            if (plan.Dyn != null && kind == SpikeKind.Track && !SwitchPoint.HasValue) // EXPERIMENTAL-SPIKESWITCH
            {
                // Each track is worked out by itself, several at a time: with 40 of them the preview still follows a spike that is dragged.
                var spaced = SpikeTool.TrackSpacing;
                var sides = Enumerable.Range(1, SpikeTool.PathLeft).Select(k => -k).Concat(Enumerable.Range(1, SpikeTool.PathRight)).ToList();
                var made = sides.AsParallel().AsOrdered().Select(side => (Track: SpikeTracks.Beside(plan.Dyn, side * spaced, catalog, false, out var why), Why: why)).ToList();
                foreach (var (beside, besideProblem) in made)
                {
                    if (beside == null)
                    {
                        plan.Problem = plan.Problem ?? besideProblem ?? "the track beside the path can't be made";
                        break;
                    }
                    plan.Beside.AddRange(beside);
                    var line = new List<TrackPose>();
                    AddCentreLine(line, beside);
                    plan.BesideLines.Add(line);
                    foreach (var r in beside.SelectMany(d => d.Sections).Where(s => s.Curve)) run.MinRadius = Math.Min(run.MinRadius, r.R);
                }
            }
            if ((SpikeTool.Mode == SpikeMode.Path || straight) && fixedEnd.HasValue && plan.Dyn != null && plan.Dyn.Count > 0)
            {
                var end = plan.Dyn[plan.Dyn.Count - 1].End;
                run.EndErrorM = TrackGeometry.Distance(end, fixedEnd.Value);
                run.EndErrorDeg = Math.Abs(MathHelper.ToDegrees(TrackGeometry.HeadingDifference(end.AY, fixedEnd.Value.AY)));
            }
            if (run.MinRadius < SpikeTool.MinRadius)
                plan.Warnings.Add(string.Format(CultureInfo.InvariantCulture, "tightest radius {0:0} m is under the {1:0} m minimum (allowed)", run.MinRadius, SpikeTool.MinRadius));
            if (run.MaxGradeChange > PlaceTool.MaxGradeChangeRise + 1e-5f)
                plan.Warnings.Add("grade changes more than the limit (allowed)");
            var steepest = run.Steps.Max(x => Math.Abs(x.Rise));
            if (SpikeTool.Mode == SpikeMode.SmoothAngle && steepest > PlaceTool.RulingGradeRise + 1e-5f)
                plan.Warnings.Add("steepest grade " + GradeUnits.Say(steepest) + ", over the ruling grade of " + GradeUnits.Say(PlaceTool.RulingGradeRise));
            if (SpikeTool.Mode != SpikeMode.Path && !straight && run.LineLength > 1 && run.Length > run.LineLength * 1.3f)
                plan.Warnings.Add("the curvature limit makes the track wander off the spikes: add spikes or raise Settings > Track > curvature change");
            if (fixedEnd.HasValue && (run.EndErrorM > 0.05f || run.EndErrorDeg > 0.5f))
                plan.Warnings.Add(string.Format(CultureInfo.InvariantCulture, "end misses the open end by {0:0.00} m / {1:0.0} deg", run.EndErrorM, run.EndErrorDeg));
            return plan;
        }

        static void AddCentreLine(List<TrackPose> line, List<DynObjectPlan> pieces)
        {
            foreach (var dyn in pieces)
            {
                if (dyn.Layout == null || dyn.Layout.Problem != null) continue;
                foreach (var s in dyn.Layout.Segments)
                {
                    var steps = Math.Max(1, (int)Math.Ceiling(s.Length / 2f));
                    for (var i = line.Count == 0 ? 0 : 1; i <= steps; i++)
                        line.Add(i == steps ? s.End : TrackGeometry.Advance(s.Start, s.Geom, s.Length * i / steps));
                }
            }
        }

        /// <summary>Which way the camera sees the path: 1 = its right is on the right of the screen, -1 = on the left; null = no path yet.
        /// Taken where the path is nearest to the camera.</summary>
        float? PathSeenFromCamera(SpikePlan plan)
        {
            if (plan == null || plan.Line.Count < 2) return null;
            var best = 0;
            var bestD = float.MaxValue;
            for (var i = 0; i + 1 < plan.Line.Count; i++)
            {
                var d = CameraRelative(plan.Line[i]) - CameraPlace();
                var h = d.X * d.X + d.Z * d.Z;
                if (h < bestD) { bestD = h; best = i; }
            }
            var forward = CameraRelative(plan.Line[best + 1]) - CameraRelative(plan.Line[best]);
            forward.Y = 0;
            if (forward.LengthSquared() < 1e-8f) return null;
            var right = Vector3.Cross(Vector3.Normalize(forward), Vector3.Up);
            var view = Viewer.Camera.XnaView;
            return Vector3.Dot(right, new Vector3(view.M11, view.M21, view.M31));
        }

        Vector3 CameraPlace()
        {
            var c = Viewer.Camera;
            return CameraRelative(new TrackPose(c.TileX, c.TileZ, new Vector3(c.Location.X, c.Location.Y, c.Location.Z), 0, 0, 0));
        }

        /// <summary>Updater thread: recompute the preview when the spikes or the ghost changed, and redraw.</summary>
        void UpdateSpikePreview(Spike ghost, int hover = -1)
        {
            List<Spike> spikes;
            TrackPose? start, end;
            int version, selected;
            lock (Lock)
            {
                spikes = Spikes.Select(s => s.Copy()).ToList();
                start = SpikeStart;
                end = SpikeEnd;
                version = SpikeVersion;
                selected = SpikeSelected >= 0 && SpikeSelected < Spikes.Count ? SpikeSelected : -1;
                SpikeGizmoOrigin = selected >= 0 && !SpikeTool.Paused
                    ? CameraRelative(new TrackPose(Spikes[selected].TileX, Spikes[selected].TileZ, Spikes[selected].P, 0, 0, 0))
                    : (Vector3?)null;
            }
            var selectedAbove = selected >= 0 ? AboveGround(spikes[selected]) : 0;
            var selectionChanged = SpikeTool.SelectedSpike != selected + 1 || Math.Abs(SpikeTool.SelectedHeightAboveGround - selectedAbove) > 0.01f;
            SpikeTool.SelectedSpike = selected + 1;
            SpikeTool.SelectedHeightAboveGround = selectedAbove;
            var ghostIndex = -1;
            PieceEnd? ghostTarget = null;
            if (ghost != null)
            {
                // The spike at the pointer snaps onto an open end like a click would (user), and keeps clear of other track.
                // User: the path itself only changes on a click or a spike drag, never just because the pointer moves, so the
                // ghost is shown (cylinder, yellow post) but not planned into the path.
                ghostTarget = SpikeSnapTarget(ghost);
                if (ghostTarget.HasValue)
                {
                    var t = ghostTarget.Value.Outward;
                    ghost = new Spike { TileX = t.TileX, TileZ = t.TileZ, P = t.P };
                }
                else
                    ghost = KeepClear(ghost);
            }
            var ghostPos = ghost != null ? SplinePath.Rel(ghost.TileX, ghost.TileZ, ghost.P, 0, 0) : Vector3.Zero;
            var tracks = SpikeTool.TracksVersion;
            var replan = version != SpikePlannedVersion || tracks != SpikePlannedTracks;
            if (replan)
            {
                try
                {
                    SpikePreview = PlanSpikes(spikes, start, end);
                    SpikeTool.Steepest = SpikePreview.Run?.Steps.Select(x => Math.Abs(x.Rise)).DefaultIfEmpty(0).Max() ?? 0;
                }
                catch (Exception error)
                {
                    SpikePreview = new SpikePlan { Problem = "could not work out the path (" + error.Message + ")" };
                    Trace.TraceWarning("ORE spike path: {0}", error);
                }
                SpikePlannedVersion = version;
                SpikePlannedTracks = tracks;
                SpikePlannedGhost = ghostPos;
                SpikePlannedGhostValid = ghost != null;
            }
            var plan = SpikePreview;
            SpikeTool.SeenFrom(spikes.Count < 2 ? null : PathSeenFromCamera(plan));
            SpikeTool.SpikeCount = spikes.Count;
            SpikeTool.PathLengthM = SplinePath.Length(spikes);
            var bad = plan?.Problem != null;
            var kindText = SpikeTool.Kind == SpikeKind.Objects ? "objects" : SpikeTool.Kind == SpikeKind.Road ? "road" : "track";
            var status = new StringBuilder();
            status.AppendFormat(CultureInfo.InvariantCulture, "{0}{1} spike{2}", SpikeTool.Paused ? "Paused. " : "", SpikeTool.SpikeCount, SpikeTool.SpikeCount == 1 ? "" : "s");
            if (plan != null && plan.Length > 0)
            {
                status.AppendFormat(CultureInfo.InvariantCulture, ", {0:0} m of {1}", plan.Length, kindText);
                if (plan.BesideLines.Count > 0) status.AppendFormat(CultureInfo.InvariantCulture, ", {0} tracks {1:0.0##} m apart", plan.BesideLines.Count + 1, SpikeTool.TrackSpacing);
                if (plan.Dyn != null) status.AppendFormat(CultureInfo.InvariantCulture, " in {0} dynamic track{1}", plan.Dyn.Count + plan.Beside.Count, plan.Dyn.Count + plan.Beside.Count == 1 ? "" : "s");
                if (SpikeTool.Kind == SpikeKind.Objects) status.AppendFormat(CultureInfo.InvariantCulture, ", {0} object{1}", plan.ObjectPoses.Count, plan.ObjectPoses.Count == 1 ? "" : "s");
            }
            if (selected >= 0) status.AppendFormat(CultureInfo.InvariantCulture, ". Spike {0} selected ({1:0.0} m above ground): drag its arrows, Del deletes", selected + 1, selectedAbove);
            if (ghostTarget.HasValue) status.Append(". Pointer on an open end (click snaps the spike to it)");
            if (start.HasValue) status.Append(", start on an open end");
            if (end.HasValue) status.Append(", end on an open end");
            status.AppendFormat(CultureInfo.InvariantCulture, ". Next spike {0:+0.0;-0.0;0} m above ground.", SpikeTool.HeightAboveGround);
            if (bad) status.Append(" Refused: " + plan.Problem + ".");
            else if (plan != null && plan.Warnings.Count > 0) status.Append(" " + char.ToUpperInvariant(plan.Warnings[0][0]) + string.Join("; ", plan.Warnings).Substring(1) + ".");
            var text = status.ToString();
            // Compared with the warnings in: a path with a warning told the pane to redraw on every frame.
            var red = bad || plan != null && plan.Warnings.Count > 0;
            if (text != SpikeTool.Status || red != SpikeTool.StatusBad || selectionChanged)
            {
                SpikeTool.Status = text;
                SpikeTool.StatusBad = red;
                SpikeTool.NotifyChanged();
            }

            // Drawing: spikes as posts, the path as a band (track / road) or a line with posts (objects).
            var lines = new List<VertexPositionColor>();
            var band = new List<VertexPositionColor>();
            var outline = new List<VertexPositionColor>();
            for (var i = 0; i < spikes.Count; i++)
            {
                var s = spikes[i];
                var isGhost = i == ghostIndex;
                var realIndex = ghostIndex >= 0 && i > ghostIndex ? i - 1 : i;
                var isSelected = !isGhost && realIndex == selected;
                var color = isGhost ? (bad ? BandBadColor : SpikeGhostColor)
                    : realIndex == hover || isSelected ? SpikeHoverColor
                    : (realIndex == 0 && start.HasValue) || (realIndex == SpikeTool.SpikeCount - 1 && end.HasValue) ? SpikeFixedColor
                    : SpikeColor;
                var top = CameraRelative(new TrackPose(s.TileX, s.TileZ, s.P, 0, 0, 0));
                var groundY = GroundAtWorld(s.TileX, s.TileZ, s.P.X, s.P.Z);
                var bottom = float.IsNaN(groundY) ? top : new Vector3(top.X, Math.Min(groundY, s.P.Y), top.Z);
                // User: the spike is a solid cylinder, 0.5 m radius and 1 m high, standing on the spike's height; a thin
                // line goes down to the ground when the spike is lifted above it.
                if (bottom.Y < top.Y - 0.05f)
                {
                    lines.Add(new VertexPositionColor(bottom, color));
                    lines.Add(new VertexPositionColor(top, color));
                }
                AddCylinder(band, top, 0.5f, 1f, color);
                outline.Add(new VertexPositionColor(top, color));
                outline.Add(new VertexPositionColor(top + new Vector3(0, 1f, 0), color));
                if (isSelected)
                {
                    // A ring round the selected spike's foot.
                    const int n = 24;
                    for (var k = 0; k < n; k++)
                    {
                        var a0 = MathHelper.TwoPi * k / n; var a1 = MathHelper.TwoPi * (k + 1) / n;
                        lines.Add(new VertexPositionColor(top + new Vector3((float)Math.Cos(a0) * 0.9f, 0.05f, (float)Math.Sin(a0) * 0.9f), color));
                        lines.Add(new VertexPositionColor(top + new Vector3((float)Math.Cos(a1) * 0.9f, 0.05f, (float)Math.Sin(a1) * 0.9f), color));
                    }
                }
            }
            if (ghost != null)
            {
                // The spike a click would add (it does not change the path until clicked).
                var top = CameraRelative(new TrackPose(ghost.TileX, ghost.TileZ, ghost.P, 0, 0, 0));
                AddCylinder(band, top, 0.5f, 1f, SpikeGhostColor);
            }
            if (SpikeTool.Kind != SpikeKind.Objects && PlaceTool.TrackSnapOn)
            {
                // Open ends near the camera (cyan posts); the one the pointer snaps to is yellow and taller.
                var camera = Viewer.Camera;
                var cameraPose = new TrackPose(camera.TileX, camera.TileZ, new Vector3(camera.Location.X, camera.Location.Y, camera.Location.Z), 0, 0, 0);
                var road = SpikeTool.Kind == SpikeKind.Road;
                foreach (var e in OpenEnds())
                {
                    if (e.IsRoad != road || TrackGeometry.Distance(e.Outward, cameraPose) > PlaceTool.OpenEndMarkerRange) continue;
                    var isTarget = ghostTarget.HasValue && ghostTarget.Value.Piece.Equals(e.Piece) && ghostTarget.Value.End == e.End;
                    AddPost(lines, e.Outward, isTarget ? 6f : 3f, isTarget ? TargetEndColor : OpenEndColor);
                }
            }
            if (plan != null && plan.Line.Count >= 2)
            {
                var bandColor = bad ? BandBadColor : BandColor;
                if (SpikeTool.Kind == SpikeKind.Objects)
                {
                    for (var i = 1; i < plan.Line.Count; i++)
                    {
                        lines.Add(new VertexPositionColor(CameraRelative(plan.Line[i - 1]) + new Vector3(0, 0.3f, 0), bandColor));
                        lines.Add(new VertexPositionColor(CameraRelative(plan.Line[i]) + new Vector3(0, 0.3f, 0), bandColor));
                    }
                    foreach (var p in plan.ObjectPoses.Take(2000))
                    {
                        var c = CameraRelative(new TrackPose(p.TileX, p.TileZ, p.P, 0, 0, 0));
                        lines.Add(new VertexPositionColor(c, bandColor));
                        lines.Add(new VertexPositionColor(c + new Vector3(0, 3, 0), bandColor));
                    }
                }
                else
                {
                    // Many tracks: the ones beside the path are drawn with fewer places, so the view stays quick.
                    var gauge = SpikeGauge();
                    var step = Math.Max(1, (int)Math.Ceiling(plan.BesideLines.Sum(l => l.Count) / 6000.0));
                    foreach (var line in new[] { plan.Line }.Concat(plan.BesideLines.Select(l => step == 1 ? l : l.Where((p, i) => i % step == 0 || i == l.Count - 1).ToList())))
                    {
                        AddBand(band, line, gauge, bandColor);
                        AddEdges(outline, line, gauge, bandColor);
                    }
                }
            }
            lock (Lock)
            {
                SpikeLines.Clear();
                SpikeLines.AddRange(lines);
                SpikeBand.Clear();
                SpikeBand.AddRange(band);
                SpikeOutline.Clear();
                SpikeOutline.AddRange(outline);
            }
        }

        /// <summary>Gauge for the band: the chosen profile's, else the route's (.trk), else 1 m.</summary>
        float SpikeGauge()
        {
            try
            {
                var name = SpikeTool.Profile;
                var profiles = Viewer.TRPs;
                if (profiles != null)
                {
                    var road = SpikeTool.Kind == SpikeKind.Road;
                    var profile = TRPFile.ResolveDynamicTrackProfile(profiles, name, road);
                    if (profile != null && profile.TrackGaugeM > 0.1f) return profile.TrackGaugeM;
                }
                var gauge = Viewer.Simulator.RouteTrackGaugeM;
                if (gauge > 0.1f) return gauge;
            }
            catch
            {
            }
            return 1f;
        }

        /// <summary>A solid strip (top, bottom and sides) along the line, width wide and 0.1 m thick, from 0.3 to 0.4 m above it.</summary>
        void AddBand(List<VertexPositionColor> band, List<TrackPose> line, float width, Color color)
        {
            var half = width / 2;
            var side = new Color(color.R * 3 / 4, color.G * 3 / 4, color.B * 3 / 4);
            Vector3 prevL = Vector3.Zero, prevR = Vector3.Zero;
            for (var i = 0; i < line.Count && i < 6000; i++)
            {
                var c = CameraRelative(line[i]);
                Vector3 forward;
                if (i + 1 < line.Count) forward = CameraRelative(line[i + 1]) - c;
                else forward = c - CameraRelative(line[i - 1]);
                forward.Y = 0;
                if (forward.LengthSquared() < 1e-8f) continue;
                forward.Normalize();
                var right = Vector3.Cross(forward, Vector3.Up);
                // User: the ribbon sits above the railhead, its top 0.4 m above the track line (bottom 0.3 m).
                var l = c - right * half + new Vector3(0, 0.3f, 0);
                var r = c + right * half + new Vector3(0, 0.3f, 0);
                if (i > 0)
                {
                    var up = new Vector3(0, 0.1f, 0);
                    // Top.
                    Quad(band, prevL + up, prevR + up, r + up, l + up, color);
                    // Bottom.
                    Quad(band, prevL, l, r, prevR, side);
                    // Sides.
                    Quad(band, prevL, prevL + up, l + up, l, side);
                    Quad(band, prevR, r, r + up, prevR + up, side);
                }
                prevL = l;
                prevR = r;
            }
        }

        /// <summary>The two upper edges of the ribbon, as lines.</summary>
        void AddEdges(List<VertexPositionColor> lines, List<TrackPose> line, float width, Color color)
        {
            var before = (L: Vector3.Zero, R: Vector3.Zero);
            var any = false;
            for (var i = 0; i < line.Count && i < 6000; i++)
            {
                var c = CameraRelative(line[i]);
                var forward = i + 1 < line.Count ? CameraRelative(line[i + 1]) - c : c - CameraRelative(line[i - 1]);
                forward.Y = 0;
                if (forward.LengthSquared() < 1e-8f) continue;
                var right = Vector3.Cross(Vector3.Normalize(forward), Vector3.Up) * (width / 2);
                var now = (L: c - right + new Vector3(0, 0.4f, 0), R: c + right + new Vector3(0, 0.4f, 0));
                if (any)
                {
                    lines.Add(new VertexPositionColor(before.L, color)); lines.Add(new VertexPositionColor(now.L, color));
                    lines.Add(new VertexPositionColor(before.R, color)); lines.Add(new VertexPositionColor(now.R, color));
                }
                before = now;
                any = true;
            }
        }

        /// <summary>A solid upright cylinder (sides and top) with its base centre at foot.</summary>
        static void AddCylinder(List<VertexPositionColor> list, Vector3 foot, float radius, float height, Color color)
        {
            const int n = 16;
            var side = new Color(color.R * 3 / 4, color.G * 3 / 4, color.B * 3 / 4);
            var up = new Vector3(0, height, 0);
            for (var k = 0; k < n; k++)
            {
                var a0 = MathHelper.TwoPi * k / n; var a1 = MathHelper.TwoPi * (k + 1) / n;
                var p0 = foot + new Vector3((float)Math.Cos(a0) * radius, 0, (float)Math.Sin(a0) * radius);
                var p1 = foot + new Vector3((float)Math.Cos(a1) * radius, 0, (float)Math.Sin(a1) * radius);
                Quad(list, p0, p1, p1 + up, p0 + up, side);
                list.Add(new VertexPositionColor(foot + up, color));
                list.Add(new VertexPositionColor(p0 + up, color));
                list.Add(new VertexPositionColor(p1 + up, color));
            }
        }

        static void Quad(List<VertexPositionColor> list, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color)
        {
            list.Add(new VertexPositionColor(a, color));
            list.Add(new VertexPositionColor(b, color));
            list.Add(new VertexPositionColor(c, color));
            list.Add(new VertexPositionColor(a, color));
            list.Add(new VertexPositionColor(c, color));
            list.Add(new VertexPositionColor(d, color));
        }

        /// <summary>Under Lock (PrepareFrame): the spike posts and the band.</summary>
        void PrepareSpikeFrame(RenderFrame frame)
        {
            if (!SpikeTool.Running) return;
            var identity = Matrix.Identity;
            if (SpikeBand.Count >= 3)
                frame.AddPrimitive(BoxMaterial, new TrianglePrimitive(SpikeBand.ToArray()), RenderPrimitiveGroup.World, ref identity);
            if (SpikeLines.Count >= 2)
                frame.AddPrimitive(BoxMaterial, new LinePrimitive(SpikeLines.ToArray()), RenderPrimitiveGroup.World, ref identity);
            if (SpikeOutline.Count >= 2)
                frame.AddPrimitive(OutlineMaterial, new LinePrimitive(SpikeOutline.ToArray()), RenderPrimitiveGroup.Overlay, ref identity);
            if (SpikeGizmoOrigin.HasValue)
            {
                var tris = new List<VertexPositionColor>();
                AddGizmo(tris, SpikeGizmoOrigin.Value, SpikeDrag >= 0 ? (SpikeDragAxis == GizmoNone ? GizmoCentre : SpikeDragAxis) : SpikeGizmoHot);
                DrawGizmo(frame, tris);
            }
        }

        /// <summary>Triangles drawn straight from memory (no vertex buffer).</summary>
        class TrianglePrimitive : RenderPrimitive
        {
            readonly VertexPositionColor[] Vertices;

            public TrianglePrimitive(VertexPositionColor[] vertices)
            {
                Vertices = vertices;
            }

            public override void Draw(GraphicsDevice graphicsDevice)
            {
                // In chunks: some drivers limit primitives per call.
                const int chunk = 30000;
                for (var start = 0; start + 3 <= Vertices.Length; start += chunk)
                {
                    var count = Math.Min(chunk, Vertices.Length - start) / 3;
                    if (count > 0)
                        graphicsDevice.DrawUserPrimitives(PrimitiveType.TriangleList, Vertices, start, count);
                }
            }
        }

        // ------------------------------------------------------------------ build

        /// <summary>Updater thread (Stop): queue the path's objects. False when refused (the tool stays on).</summary>
        bool BuildSpikePath()
        {
            TrackPose? switchPoint; // EXPERIMENTAL-SPIKESWITCH
            List<Spike> spikes;
            TrackPose? start, end;
            List<EditorObject> replace;
            SplineRecord record;
            lock (Lock)
            {
                spikes = Spikes.Select(s => s.Copy()).ToList();
                start = SpikeStart;
                end = SpikeEnd;
                replace = SpikeReplace.ToList();
                record = SpikeRecord;
                switchPoint = SwitchPoint; // EXPERIMENTAL-SPIKESWITCH
            }
            if (spikes.Count < 2)
            {
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Not built: a path needs at least two spikes (Cancel leaves without building)");
                return false;
            }
            // Stored with the directions that still hold.
            var headings = SplinePath.Headings(spikes);
            for (var i = 0; i < spikes.Count; i++) { spikes[i].Heading = headings[i]; spikes[i].Before = spikes[i].After = null; }
            var joined = SpikeTool.Joined;
            var plan = PlanSpikes(spikes, start, end);
            if (plan.Problem != null)
            {
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Not built: " + plan.Problem);
                return false;
            }
            var kind = SpikeTool.Kind;
            var mode = SpikeTool.Mode;
            var profile = SpikeTool.Profile;
            if (switchPoint.HasValue && kind == SpikeKind.Track && start.HasValue) // EXPERIMENTAL-SPIKESWITCH
            {
                // EXPERIMENTAL dynamic switch (SpikeSwitchTool.cs): worked out here, so a refused path stays editable.
                var sp = PlanSwitch(plan, start.Value, end, profile, out var why);
                if (sp == null)
                {
                    Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Switch not built: " + why);
                    return false;
                }
                var switchSpikes = spikes;
                var switchStart = start;
                var switchEnd = end;
                Trace.TraceInformation("ORE spike switch: {0} ({1} spikes)", sp.Label, spikes.Count);
                lock (Lock)
                    PendingUiActions.Add(() => ApplySwitch(sp, r =>
                    {
                        r.Kind = SpikeKind.Track;
                        r.Mode = SpikeMode.Path;
                        r.Profile = profile;
                        r.Start = switchStart;
                        r.End = switchEnd;
                        r.Spikes.Clear();
                        r.Spikes.AddRange(switchSpikes);
                    }));
                return true;
            }
            PlaceRequest request;
            string label;
            if (kind == SpikeKind.Objects)
            {
                var entry = PlaceTool.Entry;
                if (entry == null || !entry.Placeable || entry.IsTrackShape)
                {
                    Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Not built: choose the object to repeat in the Object placement pane (not a track shape)");
                    return false;
                }
                if (plan.ObjectPoses.Count == 0)
                {
                    Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Not built: no object places on the path");
                    return false;
                }
                label = string.Format(CultureInfo.InvariantCulture, "spike path: {0} x {1}", plan.ObjectPoses.Count, entry.DisplayName);
                request = new PlaceRequest { Entry = entry, Poses = plan.ObjectPoses.ToList(), Label = label, AutoBatch = true };
            }
            else
            {
                label = string.Format(CultureInfo.InvariantCulture, "{0}: {1:0} m of {2} in {3} dynamic track{4}",
                    mode == SpikeMode.Path ? "spike path" : mode == SpikeMode.Straighten ? "straighten track" : mode == SpikeMode.SmoothCurve ? "smooth curve" : "smooth angle",
                    plan.Length, kind == SpikeKind.Road ? "road" : plan.BesideLines.Count > 0 ? plan.BesideLines.Count + 1 + " tracks" : "track", plan.Dyn.Count + plan.Beside.Count, plan.Dyn.Count + plan.Beside.Count == 1 ? "" : "s");
                // The path's own pieces first, then those of the tracks beside it: FollowTrack counts on that order.
                var pieces = plan.Dyn.Concat(plan.Beside).ToList();
                request = new PlaceRequest
                {
                    Poses = pieces.Select(d => new PlacePose { TileX = d.TileX, TileZ = d.TileZ, P = d.Position, Hpr = d.Hpr }).ToList(),
                    DynSections = pieces.Select(d => d.Sections.ToList()).ToList(),
                    DynRoad = kind == SpikeKind.Road,
                    DynProfile = string.IsNullOrEmpty(profile) ? DefaultDynProfileId(kind == SpikeKind.Road) : profile,
                    Label = label,
                    Track = true,
                };
            }
            var entryFile = request.Entry?.Filename;
            var spacing = SpikeTool.Spacing;
            var offset = SpikeTool.SideOffset;
            var many = kind == SpikeKind.Track;
            var endRadius = SpikeTool.EndRadius;
            var (tracksLeft, tracksRight, trackSpacing) = (many ? SpikeTool.PathLeft : 0, many ? SpikeTool.PathRight : 0, SpikeTool.TrackSpacing);
            request.OnPlaced = placed => FinishSpikeBuild(placed, replace, record, label, r =>
            {
                r.Kind = kind;
                r.Mode = mode;
                r.Profile = profile;
                r.ObjectFile = entryFile;
                r.Spacing = spacing;
                r.SideOffset = offset;
                r.TracksLeft = tracksLeft;
                r.TracksRight = tracksRight;
                r.TrackSpacing = trackSpacing;
                r.EndRadius = mode == SpikeMode.Straighten ? endRadius : 0;
                r.Joined = joined;
                r.Start = start;
                r.End = end;
                r.Spikes.Clear();
                r.Spikes.AddRange(spikes);
            });
            Trace.TraceInformation("ORE spike path: {0} ({1} spikes)", label, spikes.Count);
            lock (Lock)
                PendingPlacements.Add(request);
            return true;
        }

        /// <summary>UI thread, after the path's objects are placed: remove what it replaces (Z-removing locked track) in
        /// the same undo step, and keep the path in ORE-splines.dat.</summary>
        void FinishSpikeBuild(List<EditorObject> placed, List<EditorObject> replace, SplineRecord record, string label, Action<SplineRecord> fill)
        {
            EnsureSplinesLoaded();
            var before = EditHistory.Count - 1;   // the placement is already the last step
            var old = replace.Where(o => o != null && !o.Deleted).ToList();
            if (old.Count > 0)
            {
                var locked = old.Where(o => TdbSession.IsTrackPiece(o.Source) && TdbSession.IsLocked(o)).ToList();
                if (locked.Count > 0)
                {
                    var message = TdbSession.Toggle(locked);
                    Trace.TraceInformation("ORE spike path: Z-removed {0} locked piece(s): {1}", locked.Count, message);
                }
                SetDeleted(old, true);
                EditHistory.Done(new DeleteAction(this, old));
                EditHistory.CombineLast(EditHistory.Count - before, label);
            }
            lock (SplineRecords)
            {
                if (record == null || !SplineRecords.Contains(record))
                {
                    record = new SplineRecord { Id = SplineRecords.Count == 0 ? 1 : SplineRecords.Max(r => r.Id) + 1 };
                    SplineRecords.Add(record);
                }
                fill(record);
                record.Keys.Clear();
                record.Objects.Clear();
                record.Objects.AddRange(placed);
                SplinesDirty = true;
            }
            StartPendingSwitchPath();   // Create dynamic switch asked while this path was being edited // EXPERIMENTAL-SPIKESWITCH
        }

        // ------------------------------------------------------------------ Smooth and Edit spike path (UI thread)

        /// <summary>The selected pieces do not make one line: tracks side by side, or parts with a switch between them.</summary>
        public bool SeveralLines()
        {
            var lines = SelectedPieces().Select(p => TrackPieces.Layout(p, TdbSession.Catalog)).Where(l => l.Problem == null && l.Paths.Count > 0 && l.Paths[0].Count > 0)
                .Select(l => l.Paths[0].Select(s => s.Start).Append(l.Paths[0].Last().End).ToList()).ToList();
            return lines.Count > 1 && TrackRun.Join(lines).Problem != null;
        }

        /// <summary>What the last Smooth did about open joints, or null.</summary>
        public string SmoothNote { get; private set; }

        /// <summary>Smooth curve / Smooth angle: the selected pieces become spikes along one line, with fixed ends. Straighten track: only the
        /// two ends of that line are left.</summary>
        public string BeginSmooth(SpikeMode mode)
        {
            var catalog = TdbSession.Catalog;
            if (catalog == null) return "The track database is still loading.";
            if (SpikeTool.Running) return "A spike path is being edited: Stop or Cancel it first.";
            List<EditorObject> selected;
            lock (Lock)
                selected = Selected.Where(o => !o.Deleted && TdbSession.IsTrackPiece(o.Source)).ToList();
            if (selected.Count == 0) return "Select the track pieces or dynamic tracks of one connected run first.";
            var paths = WithTracksBeside(selected, catalog);
            var chains = new List<(EditorObject Obj, List<TrackPose> Points)>();
            bool? road = null;
            foreach (var obj in selected)
            {
                var piece = TdbSession.PieceOf(obj);
                if (piece == null) return "A selected piece could not be read.";
                if (road.HasValue && road.Value != piece.IsRoad) return "Track and road can't be smoothed together.";
                road = piece.IsRoad;
                var layout = TrackPieces.Layout(piece, catalog);
                if (layout.Problem != null) return "A selected piece's layout can't be worked out (" + layout.Problem + ").";
                if (!TrackSnap.PlainTrack(layout)) return "Junctions and crossings can't be smoothed; select plain track or dynamic track only.";
                foreach (var track in layout.Paths)
                {
                    var points = new List<TrackPose>();
                    foreach (var s in track)
                    {
                        var steps = Math.Max(1, (int)Math.Ceiling(s.Length / 2f));
                        for (var i = points.Count == 0 ? 0 : 1; i <= steps; i++)
                            points.Add(i == steps ? s.End : TrackGeometry.Advance(s.Start, s.Geom, s.Length * i / steps));
                    }
                    if (points.Count >= 2) chains.Add((obj, points));
                }
            }
            // One line through all of them; an open or crooked joint between two pieces is bridged (user).
            // Tracks side by side: one leads, the others go beside it (user). The own track of a spike path leads again.
            (int, int, int)? known = null;
            if (paths.Count > 0 && chains.FindIndex(c => paths[0].Objects.Contains(c.Obj)) is int at && at >= 0) known = (at, paths[0].Record.TracksLeft, paths[0].Record.TracksRight);
            var rows = TrackRun.Abreast(chains.Select(c => c.Points).ToList(), known);
            if (rows.Problem != null) return Units.Say(rows.Problem);
            if (rows.Left + rows.Right > 0 && road == true) return "Roads side by side can't be changed together; select one road.";
            var joined = rows.Lead;
            var run = joined.Points;
            SmoothNote = joined.Bridged.Count == 0 ? null
                : joined.Bridged.Count + (joined.Bridged.Count == 1 ? " open joint" : " open joints") + " closed, the largest " + Units.Length(joined.LargestGap, 2);
            if (rows.Left + rows.Right > 0) SmoothNote = (rows.Left + rows.Right + 1) + " tracks together, " + Units.Length(rows.Spacing, 2) + " apart" + (SmoothNote == null ? "" : "; " + SmoothNote);
            // Spikes along the run (about every 4 steps, at least 20 m apart), the ends exactly on the run's ends.
            var spacing = Math.Max(20f, SpikeTool.StepLength * 4);
            var spikes = new List<Spike> { SpikeOf(run[0]) };
            var travelled = 0f;
            var nextAt = spacing;
            var total = 0f;
            for (var i = 1; i < run.Count; i++) total += Flat(run[i - 1], run[i]);
            // No spike close to a bridged joint: the line then goes over it in one sweep.
            var along = new float[run.Count];
            for (var i = 1; i < run.Count; i++) along[i] = along[i - 1] + Flat(run[i - 1], run[i]);
            bool AtBridge(float place) => joined.Bridged.Any(b => place > along[b - 1] - spacing / 2 && place < along[b] + spacing / 2);
            for (var i = 1; i + 1 < run.Count && mode != SpikeMode.Straighten; i++)
            {
                travelled += Flat(run[i - 1], run[i]);
                if (AtBridge(travelled)) continue;
                if (travelled >= nextAt && total - travelled >= spacing / 2)
                {
                    spikes.Add(SpikeOf(run[i]));
                    nextAt = travelled + spacing;
                }
            }
            spikes.Add(SpikeOf(run[run.Count - 1]));
            var startPose = run[0];
            var endPose = run[run.Count - 1];
            if (rows.Left + rows.Right > 0) SpikeTool.TrackSpacing = rows.Spacing;
            if (paths.Count > 0) SpikeTool.Profile = paths[0].Record.Profile;
            SpikeTool.SetPathSides(rows.Left, rows.Right, rows.Left + rows.Right > 0);
            BeginSpikeEdit(spikes, startPose, endPose, chains.Select(c => c.Obj).Distinct().ToList(), null, road == true ? SpikeKind.Road : SpikeKind.Track, mode);
            return null;
        }

        /// <summary>Of a spike path with several tracks all tracks are taken, along the stretch that is selected (user). Adds them to selected and
        /// tells the paths, with the objects of each.</summary>
        List<(SplineRecord Record, HashSet<EditorObject> Objects)> WithTracksBeside(List<EditorObject> selected, TsectionCatalog catalog)
        {
            var paths = new List<(SplineRecord Record, HashSet<EditorObject> Objects)>();
            var done = new HashSet<EditorObject>();
            foreach (var obj in selected.ToList())
            {
                if (done.Contains(obj)) continue;
                var record = SplineOf(obj);
                if (record == null || record.Kind != SpikeKind.Track || record.TracksLeft + record.TracksRight == 0) continue;
                var objects = ResolveSplineObjects(record);
                done.UnionWith(objects);
                var layouts = objects.Select(o => TdbSession.PieceOf(o) is TrackPiece p ? TrackPieces.Layout(p, catalog) : null).ToList();
                var along = SpikeTracks.Alongside(layouts, Enumerable.Range(0, objects.Count).Where(i => selected.Contains(objects[i])));
                foreach (var i in along) if (!selected.Contains(objects[i])) selected.Add(objects[i]);
                paths.Add((record, new HashSet<EditorObject>(objects)));
            }
            return paths;
        }

        static float Flat(in TrackPose a, in TrackPose b)
        {
            var d = TrackGeometry.Delta(a, b);
            return (float)Math.Sqrt(d.X * d.X + d.Z * d.Z);
        }

        static Spike SpikeOf(in TrackPose p) => new Spike { TileX = p.TileX, TileZ = p.TileZ, P = p.P };

        /// <summary>The stored path an object was built by, or null.</summary>
        public SplineRecord SplineOf(EditorObject obj)
        {
            if (obj?.Source == null) return null;
            EnsureSplinesLoaded();
            lock (SplineRecords)
                return SplineRecords.FirstOrDefault(r => r.Objects.Contains(obj)
                    || r.Keys.Any(k => k.TileX == obj.TileX && k.TileZ == obj.TileZ && k.UiD == obj.Source.UID));
        }

        /// <summary>Right-click Edit spike path: its spikes back in the tool; Stop replaces its objects.</summary>
        public string BeginEditSpline(SplineRecord record)
        {
            if (record == null) return "This object was not built by a spike path.";
            if (SpikeTool.Running) return "A spike path is being edited: Stop or Cancel it first.";
            var objects = ResolveSplineObjects(record);
            SpikeTool.Profile = record.Profile;
            if (record.Kind == SpikeKind.Objects)
            {
                SpikeTool.Spacing = record.Spacing;
                SpikeTool.SideOffset = record.SideOffset;
                var entry = record.ObjectFile != null ? PlaceTool.EntryForFile(record.ObjectFile) : null;
                if (entry != null) PlaceTool.Entry = entry;
            }
            var spikes = record.Spikes.Select(s => s.Copy()).ToList();
            var start = record.Start;
            var end = record.End;
            if (record.EndRadius > 0) SpikeTool.EndRadius = record.EndRadius;
            if (record.Kind == SpikeKind.Track)
            {
                if (record.TracksLeft + record.TracksRight > 0) SpikeTool.TrackSpacing = record.TrackSpacing;
                SpikeTool.SetPathSides(record.TracksLeft, record.TracksRight, true);
            }
            if (record.Kind != SpikeKind.Objects)
                try
                {
                    var moved = FollowTrack(record, spikes, ref start, ref end);
                    if (moved > 0)
                    {
                        OreLog.Step(string.Format(CultureInfo.InvariantCulture, "Edit spike path {0}: spikes taken along to where the track lies now, up to {1:0.00} m", record.Id, moved));
                        Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "The spikes are on the track where it lies now (moved up to " + Units.Length(moved, 1) + ")");
                    }
                }
                catch (Exception error)
                {
                    Trace.TraceWarning("ORE spike path: the spikes stay where they were set: {0}", error);
                }
            BeginSpikeEdit(spikes, start, end, objects, record, record.Kind, record.Mode, record.Joined);
            return null;
        }

        // ------------------------------------------------------------------ joined paths as one (user)

        /// <summary>Paths through spikes, on track or road. Smoothed and straightened runs make their line another way.</summary>
        static bool CanJoin(SplineRecord r) => r != null && r.Kind != SpikeKind.Objects && r.Mode == SpikeMode.Path && r.Spikes.Count >= 2;

        /// <summary>Where a path's own track (not the tracks beside it) starts and ends now, facing along it; null when an end is gone.</summary>
        (TrackPose From, TrackPose To)? PathEnds(SplineRecord record)
        {
            var now = SplineLayouts(record);
            bool Usable(PieceLayout l) => l != null && l.Problem == null && l.Paths.Count == 1 && l.Paths[0].Count > 0;
            if (now.Count == 0 || !Usable(now[0]) || !Usable(now[now.Count - 1])) return null;
            var from = now[0].Paths[0][0].Start;
            TrackPose EndOf(PieceLayout l) => l.Paths[0][l.Paths[0].Count - 1].End;
            if (record.TracksLeft + record.TracksRight == 0) return (from, EndOf(now[now.Count - 1]));
            // With tracks beside it, its last piece is the one that ends nearest to its last spike.
            var a = record.Spikes[0];
            var b = record.Spikes[record.Spikes.Count - 1];
            var aim = from;
            aim.P += TrackGeometry.Delta(a.TileX, a.TileZ, a.P, b.TileX, b.TileZ, b.P);
            return (from, now.Where(Usable).Select(EndOf).OrderBy(e => Flat(aim, e)).First());
        }

        /// <summary>The spike paths that join this one end to end, itself among them, in order along its direction. Reversed = it runs the other way.</summary>
        public List<(SplineRecord Record, bool Reversed)> JoinedPaths(SplineRecord record)
        {
            var chain = new List<(SplineRecord Record, bool Reversed)> { (record, false) };
            if (TdbSession.Catalog == null || !CanJoin(record)) return chain;
            List<SplineRecord> others;
            lock (SplineRecords)
                others = SplineRecords.Where(r => r != record && CanJoin(r) && r.Kind == record.Kind && string.Equals(r.Profile ?? "", record.Profile ?? "", StringComparison.OrdinalIgnoreCase)).ToList();
            var known = new Dictionary<SplineRecord, (TrackPose From, TrackPose To)?>();
            (TrackPose From, TrackPose To)? Ends(SplineRecord r) => known.TryGetValue(r, out var e) ? e : known[r] = PathEnds(r);
            if (!(Ends(record) is var (ownFrom, ownTo))) return chain;
            bool Meets(TrackPose a, TrackPose b) => TrackGeometry.Distance(a, b) <= 0.25f && Math.Abs(TrackGeometry.HeadingDifference(a.AY, b.AY)) < 0.02f;
            foreach (var forward in new[] { true, false })
            {
                var at = forward ? ownTo : TrackGeometry.Reverse(ownFrom);   // facing away from the paths found so far
                while (true)
                {
                    // Only paths with a spike near by are looked at closely (the track may have been moved since).
                    bool Near(Spike s) => Flat(at, new TrackPose(s.TileX, s.TileZ, s.P, 0, 0, 0)) < 300;
                    (SplineRecord Record, bool Turned, TrackPose Next)? found = null;
                    foreach (var r in others.Where(r => chain.All(c => c.Record != r) && (Near(r.Spikes[0]) || Near(r.Spikes[r.Spikes.Count - 1]))))
                    {
                        if (!(Ends(r) is var (from, to))) continue;
                        if (Meets(at, from)) found = (r, false, to);
                        else if (Meets(at, TrackGeometry.Reverse(to))) found = (r, true, TrackGeometry.Reverse(from));
                        if (found.HasValue) break;
                    }
                    if (!found.HasValue) break;
                    at = found.Value.Next;
                    if (forward) chain.Add((found.Value.Record, found.Value.Turned));
                    else chain.Insert(0, (found.Value.Record, !found.Value.Turned));
                }
            }
            return chain;
        }

        /// <summary>Right-click Edit joined spike paths (user): the paths that join end to end are opened as one path. The line stays as it is until a
        /// spike is changed; tracks beside it run along all of them. Apply replaces them all by one path, one undo step.</summary>
        public string BeginEditJoined(SplineRecord record, out string note)
        {
            note = null;
            if (record == null) return "This object was not built by a spike path.";
            if (SpikeTool.Running) return "A spike path is being edited: Stop or Cancel it first.";
            var chain = JoinedPaths(record);
            var parts = new List<(IList<Spike> Spikes, TrackPose? Start, TrackPose? End, TrackPose From, TrackPose To, bool Reversed)>();
            var whole = new List<bool>();
            foreach (var (r, reversed) in chain)
            {
                var spikes = r.Spikes.Select(s => s.Copy()).ToList();
                var start = r.Start;
                var end = r.End;
                if (r.TracksLeft + r.TracksRight > 0) SpikeTool.TrackSpacing = r.TrackSpacing;
                SpikeTool.SetPathSides(r.TracksLeft, r.TracksRight, true);
                FollowTrack(r, spikes, ref start, ref end, out var same);
                var (from, to) = PathEnds(r).Value;
                bool On(TrackPose pose, Spike s) => TrackGeometry.Distance(pose, new TrackPose(s.TileX, s.TileZ, s.P, 0, 0, 0)) < 0.3f;
                whole.Add(same && On(from, spikes[0]) && On(to, spikes[spikes.Count - 1]));
                parts.Add((spikes, start, end, from, to, reversed));
            }
            // One that was cut by a switch or changed in another way ends the row; what is on this side of it is taken together.
            var here = chain.FindIndex(c => c.Record == record);
            var first = here;
            var last = here;
            while (whole[here] && first > 0 && whole[first - 1]) first--;
            while (whole[here] && last + 1 < chain.Count && whole[last + 1]) last++;
            var used = chain.GetRange(first, last - first + 1);
            parts = parts.GetRange(first, used.Count);
            var left = chain.Count - used.Count;
            if (parts.Count < 2) return BeginEditSpline(record) ?? Told("Opened alone: the paths joined to it were changed since they were built (a switch, or pieces replaced)", ref note);
            var (all, begin, finish) = SplinePath.Together(parts);
            // Tracks beside any of them are for the whole path.
            int Side(bool right) => used.Max(c => right != c.Reversed ? c.Record.TracksRight : c.Record.TracksLeft);
            var spaced = record.TracksLeft + record.TracksRight > 0 ? record : used.Select(c => c.Record).FirstOrDefault(r => r.TracksLeft + r.TracksRight > 0);
            if (spaced != null) SpikeTool.TrackSpacing = spaced.TrackSpacing;
            SpikeTool.SetPathSides(Side(false), Side(true), true);
            SpikeTool.Profile = record.Profile;
            BeginSpikeEdit(all, begin, finish, used.SelectMany(c => ResolveSplineObjects(c.Record)).Distinct().ToList(), null, record.Kind, SpikeMode.Path, used.Sum(c => Math.Max(1, c.Record.Joined)));
            note = used.Count + " spike paths opened as one; Apply makes them one path" + (left > 0 ? ". " + left + " more left out: changed since they were built" : "");
            OreLog.Step("Edit joined spike paths " + string.Join(", ", used.Select(c => c.Record.Id)) + ": " + note);
            return null;
        }

        static string Told(string text, ref string note) { note = text; return null; }

        /// <summary>User: the ribbon of a path opened again was not to be seen: the track had been moved, graded or laid on the ground since
        /// it was built, and the spikes were still at the old place, under the ground. They go to where the track is now.</summary>
        float FollowTrack(SplineRecord record, List<Spike> spikes, ref TrackPose? start, ref TrackPose? end) => FollowTrack(record, spikes, ref start, ref end, out _);

        /// <summary>same: the path still consists of the pieces it was built with (some may be deleted).</summary>
        float FollowTrack(SplineRecord record, List<Spike> spikes, ref TrackPose? start, ref TrackPose? end, out bool same)
        {
            same = false;
            if (TdbSession.Catalog == null) return 0;
            var now = SplineLayouts(record);
            SpikeTool.Kind = record.Kind;
            SpikeTool.Mode = record.Mode;
            // Each piece is known by its place in the order, as long as the path still gives the same pieces.
            bool Same(SpikePlan p) => p.Dyn != null && p.Dyn.Count + p.Beside.Count == now.Count
                && Enumerable.Range(0, p.Dyn.Count).All(i => now[i] == null || now[i].Problem == null && now[i].Paths.Count > 0 && Math.Abs(now[i].Paths[0].Sum(s => s.Length) - p.Dyn[i].Length) < 0.5f);
            var plan = PlanSpikes(spikes, start, end);
            same = Same(plan);
            if (!same)
            {
                plan = PlanSpikes(spikes, start, end, true);
                same = Same(plan);
            }
            return same ? SpikeTracks.Follow(plan.Dyn, now.Take(plan.Dyn.Count).ToList(), spikes, ref start, ref end) : SpikeTracks.FollowNearest(now, spikes, 25);
        }

        /// <summary>The pieces of a path in the order they were built, as they lie now; null where one is gone.</summary>
        List<PieceLayout> SplineLayouts(SplineRecord record)
        {
            var catalog = TdbSession.Catalog;
            var pieces = record.Objects.Select(o => o.Deleted ? null : o).ToList();
            foreach (var key in record.Keys)
            {
                var obj = ObjectsInTile(key.TileX, key.TileZ).FirstOrDefault(o => o.Source?.UID == key.UiD && !o.Deleted);
                if (obj == null || !pieces.Contains(obj)) pieces.Add(obj);
            }
            PieceLayout LayoutOf(EditorObject obj) => obj != null && TdbSession.PieceOf(obj) is TrackPiece piece ? TrackPieces.Layout(piece, catalog) : null;
            return pieces.Select(LayoutOf).ToList();
        }

        List<EditorObject> ResolveSplineObjects(SplineRecord record)
        {
            var result = record.Objects.Where(o => !o.Deleted).ToList();
            foreach (var key in record.Keys)
            {
                var obj = ObjectsInTile(key.TileX, key.TileZ).FirstOrDefault(o => o.Source?.UID == key.UiD && !o.Deleted);
                if (obj != null && !result.Contains(obj)) result.Add(obj);
            }
            return result;
        }

        // ------------------------------------------------------------------ Track profile (UI thread)

        /// <summary>The route's track (or road) profile names, from TrackProfiles.</summary>
        /// <summary>The profile id ORTS would use for dynamic track with no profile chosen (its default: the first main
        /// profile in TrackProfiles, e.g. TrProfile.stf). Written explicitly as ShapeTemplate so built and spiked track
        /// always get this shape, not a shape made by ORE's own geometry (user, 12-22). ORTS matches ShapeTemplate by file id.</summary>
        public string DefaultDynProfileId(bool road)
        {
            try
            {
                var profiles = Viewer.TRPs;
                if (profiles == null || profiles.Count == 0) return null;
                var resolved = TRPFile.ResolveDynamicTrackProfile(profiles, null, road);
                return profiles.FirstOrDefault(p => p.TrackProfile == resolved)?.ProfileId;
            }
            catch (Exception) { return null; }
        }

        public List<string> ProfileNames(bool road)
        {
            var names = new List<string>();
            try
            {
                var type = road ? TrProfile.ProfileObjectType.Road : TrProfile.ProfileObjectType.Track;
                // Use the file id (TrProfile for TrackProfiles\TrProfile.stf): ORTS matches ShapeTemplate by ProfileId, not by the Name inside the file.
                foreach (var file in Viewer.TRPs ?? new List<TRPFile>())
                    if (file?.TrackProfile != null && file.TrackProfile.ObjectType == type && !string.IsNullOrEmpty(file.ProfileId))
                        names.Add(file.ProfileId);
            }
            catch (Exception error)
            {
                Trace.TraceWarning("ORE: track profiles not listed: {0}", error.Message);
            }
            return names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Selected dynamic tracks (not locked) that a profile can be set on.</summary>
        public List<EditorObject> ProfileTargets()
        {
            lock (Lock)
                return Selected.Where(o => !o.Deleted && o.Source is DyntrackObj && !o.IsTrackLocked).ToList();
        }

        /// <summary>Right-click Track profile: give the selected dynamic tracks this profile (null = route default), one undo step.</summary>
        public string SetProfile(List<EditorObject> objects, string profile)
        {
            if (objects.Count == 0) return "Select dynamic track that is not locked in the TDB (Z takes it out).";
            var before = EditHistory.Count;
            var done = 0;
            foreach (var obj in objects)
            {
                if (!(obj.Source is DyntrackObj dyn)) continue;
                var piece = TdbSession.PieceOf(obj);
                if (piece == null || piece.DynamicSections.Count == 0) continue;
                var sections = piece.DynamicSections.Select(s => s.IsCurve ? DynSection.Arc(MathHelper.ToRadians(s.AngleDegrees), s.Radius) : DynSection.Straight(s.StraightLength)).ToList();
                var problem = ReplaceDynamic(obj, sections, profile ?? "", out var created);
                if (problem != null) { Trace.TraceWarning("ORE profile: {0}", problem); continue; }
                done++;
                lock (SplineRecords)
                    foreach (var r in SplineRecords)
                    {
                        var i = r.Objects.IndexOf(obj);
                        if (i >= 0 && created != null) { r.Objects[i] = created; SplinesDirty = true; }
                    }
            }
            if (done == 0) return "No dynamic track was changed (see F10).";
            if (EditHistory.Count - before > 1)
                EditHistory.CombineLast(EditHistory.Count - before, "track profile " + (string.IsNullOrEmpty(profile) ? "(default)" : profile));
            return null;
        }

        // ------------------------------------------------------------------ ORE-splines.dat

        static string SplinesPath(string routePath) => Path.Combine(routePath, "ORE-splines.dat");

        void EnsureSplinesLoaded()
        {
            lock (SplineRecords)
            {
                if (SplinesLoaded) return;
                SplinesLoaded = true;
                try
                {
                    var path = SplinesPath(Viewer.Simulator.RoutePath);
                    if (File.Exists(path))
                        SplineRecords.AddRange(ReadSplines(File.ReadAllLines(path)));
                }
                catch (Exception error)
                {
                    Trace.TraceWarning("ORE: ORE-splines.dat not read: {0}", error.Message);
                }
            }
        }

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        static List<SplineRecord> ReadSplines(IEnumerable<string> lines)
        {
            var result = new List<SplineRecord>();
            SplineRecord current = null;
            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                var parts = Tokens(line);
                if (parts.Count == 0) continue;
                float F(int i) => float.Parse(parts[i], Inv);
                int I(int i) => int.Parse(parts[i], Inv);
                try
                {
                    switch (parts[0].ToLowerInvariant())
                    {
                        case "spline":
                            current = new SplineRecord { Id = I(1) };
                            result.Add(current);
                            break;
                        case "kind" when current != null: current.Kind = (SpikeKind)Enum.Parse(typeof(SpikeKind), parts[1], true); break;
                        case "mode" when current != null: current.Mode = (SpikeMode)Enum.Parse(typeof(SpikeMode), parts[1], true); break;
                        case "profile" when current != null: current.Profile = parts.Count > 1 && parts[1].Length > 0 ? parts[1] : null; break;
                        case "object" when current != null: current.ObjectFile = parts.Count > 1 ? parts[1] : null; break;
                        case "spacing" when current != null: current.Spacing = F(1); current.SideOffset = parts.Count > 2 ? F(2) : 0; break;
                        case "endradius" when current != null: current.EndRadius = F(1); break;
                        case "joined" when current != null: current.Joined = Math.Max(1, I(1)); break;
                        case "tracks" when current != null: current.TracksLeft = I(1); current.TracksRight = I(2); current.TrackSpacing = F(3); break;
                        case "start" when current != null: current.Start = new TrackPose(I(1), I(2), new Vector3(F(3), F(4), F(5)), F(7), F(6), 0); break;
                        case "end" when current != null: current.End = new TrackPose(I(1), I(2), new Vector3(F(3), F(4), F(5)), F(7), F(6), 0); break;
                        case "spike" when current != null: current.Spikes.Add(new Spike { TileX = I(1), TileZ = I(2), P = new Vector3(F(3), F(4), F(5)), Heading = parts.Count > 6 ? F(6) : (float?)null }); break;
                        case "built" when current != null: current.Keys.Add((I(1), I(2), uint.Parse(parts[3], Inv))); break;
                    }
                }
                catch (Exception error)
                {
                    Trace.TraceWarning("ORE: ORE-splines.dat line skipped ({0}): {1}", error.Message, line);
                }
            }
            return result;
        }

        static List<string> Tokens(string line)
        {
            var result = new List<string>();
            var i = 0;
            while (i < line.Length)
            {
                if (char.IsWhiteSpace(line[i])) { i++; continue; }
                if (line[i] == '"')
                {
                    var end = line.IndexOf('"', i + 1);
                    if (end < 0) end = line.Length;
                    result.Add(line.Substring(i + 1, end - i - 1));
                    i = end + 1;
                }
                else
                {
                    var start = i;
                    while (i < line.Length && !char.IsWhiteSpace(line[i])) i++;
                    result.Add(line.Substring(start, i - start));
                }
            }
            return result;
        }

        /// <summary>UI thread, Save: write ORE-splines.dat (paths whose objects all went are dropped). (ok, backup, problem).</summary>
        public (bool Ok, string Backup, string Problem) SaveSplines(string routePath)
        {
            if (!SplinesDirty) return (true, null, null);
            EnsureSplinesLoaded();
            var text = new StringBuilder();
            text.AppendLine("# ORE spike paths (Other Route Editor). One block per path: its spikes, fixed ends and the objects it built.");
            text.AppendLine("# tracks: more tracks on the left and right of the path's direction, and their spacing in metres.");
            text.AppendLine("# start / end: tileX tileZ x y z heading pitch (radians, facing along the path). built: tileX tileZ UiD.");
            lock (SplineRecords)
            {
                foreach (var r in SplineRecords.ToList())
                {
                    var keys = r.Objects.Where(o => !o.Deleted && o.Source != null).Select(o => (o.TileX, o.TileZ, o.Source.UID)).ToList();
                    foreach (var k in r.Keys)
                        if (!keys.Contains(k) && ObjectsInTile(k.TileX, k.TileZ).Any(o => o.Source?.UID == k.UiD && !o.Deleted))
                            keys.Add(k);
                    if (keys.Count == 0)
                    {
                        SplineRecords.Remove(r);
                        continue;
                    }
                    text.AppendLine();
                    text.AppendLine("spline " + r.Id.ToString(Inv));
                    text.AppendLine("  kind " + r.Kind);
                    text.AppendLine("  mode " + r.Mode);
                    text.AppendLine("  profile \"" + (r.Profile ?? "") + "\"");
                    if (r.Kind == SpikeKind.Objects)
                    {
                        text.AppendLine("  object \"" + (r.ObjectFile ?? "") + "\"");
                        text.AppendLine(string.Format(Inv, "  spacing {0:0.###} {1:0.###}", r.Spacing, r.SideOffset));
                    }
                    if (r.Joined > 1) text.AppendLine("  joined " + r.Joined.ToString(Inv));
                    if (r.EndRadius > 0) text.AppendLine(string.Format(Inv, "  endradius {0:0.###}", r.EndRadius));
                    if (r.TracksLeft + r.TracksRight > 0) text.AppendLine(string.Format(Inv, "  tracks {0} {1} {2:0.###}", r.TracksLeft, r.TracksRight, r.TrackSpacing));
                    if (r.Start.HasValue) text.AppendLine("  start " + PoseText(r.Start.Value));
                    if (r.End.HasValue) text.AppendLine("  end " + PoseText(r.End.Value));
                    foreach (var s in r.Spikes) text.AppendLine("  spike " + s + (s.Heading.HasValue ? " " + s.Heading.Value.ToString("0.######", Inv) : ""));
                    foreach (var k in keys) text.AppendLine(string.Format(Inv, "  built {0} {1} {2}", k.Item1, k.Item2, k.Item3));
                }
            }
            var path = SplinesPath(routePath);
            string backup = null;
            try
            {
                ORE.Formats.RouteAccess.Demand(path);
                if (File.Exists(path))
                {
                    backup = ORE.Formats.BackupStore.Copy(path, path + "." + DateTime.Now.ToString("yyyyMMdd-HHmm", Inv) + ".bak").Backup;
                }
                File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
                SplinesDirty = false;
                return (true, backup, null);
            }
            catch (Exception error)
            {
                return (false, backup, error.Message);
            }
        }

        static string PoseText(TrackPose p) => string.Format(Inv, "{0} {1} {2:0.####} {3:0.####} {4:0.####} {5:0.######} {6:0.######}", p.TileX, p.TileZ, p.P.X, p.P.Y, p.P.Z, p.AY, p.AX);
    }
}
