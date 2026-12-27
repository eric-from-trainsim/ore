// ORE - Other Route Editor
// File: Viewport/OreEditorCamera.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-15 18:10 UTC  Created. Open Rails free camera (camera 8, FreeRoamCamera) driven with the
//                         editor's own keys, mouse and speeds.
//   2026-12-15 18:53 UTC  Location, HeadingDegrees and PitchDegrees for the position window; F2 toggles it.
//   2026-12-15 19:21 UTC  Position window toggle moved from F2 to F5.
//   2026-12-15 19:38 UTC  F10 toggles the Warnings window; LookAt() moves the camera to view a place (warning click).
//   2026-12-15 19:56 UTC  Starts at the launcher's start location (path first node, facing along the path)
//                         when one was chosen, else at the .trk RouteStart facing north.
//   2026-12-15 20:07 UTC  Follow the track: moving forward/back within 1 m (horizontally) of a TDB line locks the
//                         camera to the track (Open Rails Traveller), along curves and through junctions on the
//                         straighter (non-diverging) route; A/D or right-drag looking breaks away.
//   2026-12-15 20:52 UTC  Snaps onto the track at once: looks for track every frame
//   2026-12-27 02:34 UTC  User: the key of any command but the camera's and the spikes' own cancels a spike path that is being edited. using the drawn TDB lines
//                         (TrackLines.FindTrack), then builds the Traveller on that node only.
//   2026-12-15 20:55 UTC  T turns track snap on/off (off by default).
//   2026-12-15 20:56 UTC  Snap key is C (camera snap) instead of T.
//   2026-12-15 22:16 UTC  F6 toggles the Properties window.
//   2026-12-16 01:25 UTC  CurrentAsStart(): where the camera is, for File > Reopen.
//   2026-12-16 01:41 UTC  F2 toggles the Edit window.
//   2026-12-16 01:45 UTC  JumpTo(): Position window Jump (2 m above the place, along the path when known).
//   2026-12-15 23:17 UTC  Renamed: ORE = Other Route Editor.
//   2026-12-16 02:02 UTC  G / Shift+G throw the next switch ahead of / behind the camera (on or within 1 m of the track).
//                         Junctions are set to their straighter route once at start (not when snap first engages), so
//                         switches thrown by the user stay as set and camera snap follows them.
//   2026-12-16 02:04 UTC  Mouse wheel with movable objects selected raises / lowers them instead of moving the camera.
//   2026-12-16 04:30 UTC  C (camera snap) and G / Shift+G ignore Ctrl and Alt combinations (user: Ctrl+C toggled the camera).
//   2026-12-16 04:35 UTC  Right button turns the camera only after the pointer moves more than 4 pixels, so a right click
//                         (object menu) no longer nudges the view and misses the object (user report).
//   2026-12-16 22:40 UTC  CurrentAsSaved(): place, heading and pitch for a saved location; JumpTo restores the pitch
//                         when the target has one, and so does the start place chosen in the launcher.
//   2026-12-17 00:38 UTC  Arrow keys leave the camera alone while movable objects are selected (they move the selection).
//   2026-12-17 01:14 UTC  Arrow keys always move the camera again (user: they moved the selected objects); objects move with the NumPad.
//   2026-12-17 04:13 UTC  F6 no longer opens the Properties panel (removed, user); F6 is Open Rails' station labels key.
//   2026-12-17 17:52 UTC  Z (no Ctrl/Alt): toggle the selected track pieces in or out of the track database (P1);
//                         the viewport (render thread) does the toggle.
//   2026-12-17 22:28 UTC  P2 keys: P (Place mode), R (Rotate drag mode), Ctrl+G (grid snap), handled by the editor state.
//   2026-12-18 00:41 UTC  User: E = Select mode, Q = Place mode (SelectModeRequested / PlaceModeRequested).
//   2026-12-18 14:28 UTC  P3 Spike path top-down option: TopDownRequest (1 = look straight down, -1 = pitch back as before).
//   2026-12-19 06:01 UTC  After the saved track database is reloaded: stop following the old track, set junctions to main route again.

//   2026-12-20 14:36 UTC  Alt+Z = whole track node out of / back into the TDB (ToggleTdbNodeRequested).
//   2026-12-21 23:39 UTC  P6: every key here comes from the key map (EditorKeys: Camera*, PositionWindow, WarningsWindow,
//                         PropertiesWindow, PlanView, ThrowSwitchAhead / Behind, TdbToggle / Node, PlaceToggle, RotateDragToggle,
//                         EditorSelect, EditorPlace, SnapToGridToggle, CameraSnapToggle, CameraLockHeight, EditorCameraCollisionToggle).
//   2026-12-22 17:58 UTC  User: locked to the track, the camera stops at the end of the TDB line (blue pole) with
//                         the key still held, and goes through the terrain to follow a tunnel. Leaving the lock in a
//                         tunnel keeps it there; PgDn stops 1 m above the track.
//   2026-12-23 18:49 UTC  User: the camera and mouse speeds come from Settings > Viewport.
//   2026-12-23 19:00 UTC  Alt+P (PlaceRepeat).
//   2026-12-24 22:34 UTC  User: Ctrl + wheel = 10 % of the wheel step, Shift + wheel = 5 times (camera and raise / lower).
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-25 03:20 UTC  User: UnitsPerSecond renamed.
//   2026-12-26 00:23 UTC  User: camera snap did not work on newly saved track. The camera takes the saved track database as soon as it is read, not
//                         only when the signals of the whole route are done (half a minute on a large route).
//   2026-12-26 01:53 UTC  User: Shift makes straight up / down 5 times faster (Space + W / S or the arrows, PgUp / PgDn), like Shift + wheel.
//   2026-12-26 17:01 UTC  Error report: camera and mouse still too fast at the slowest setting. Lower limits (0.001 instead of 0.05); Ctrl is never faster than the
//                         usual speed; straight up / down follows the camera speed, Ctrl = a tenth.
//   2026-12-26 20:04 UTC  User: Ctrl is always 10 times slower and Shift 4 times faster than the camera speed (keys, wheel, straight up / down); their own
//                         settings are gone. Raising / lowering objects with Shift + wheel stays 5 times.
//   2026-12-27 13:52 UTC  User: the height lock (.) is a setting too (Settings > General), and is remembered.
using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Orts.Common;
using ORTS.Common;
using Orts.Simulation;

namespace Orts.Viewer3D
{
    /// <summary>
    /// The ORE world viewport camera. It is the Open Rails free-roam camera (so culling, sky, sound
    /// listener and projection behave exactly as in the simulator) with these controls:
    ///   W/S (or Up/Down)       move forward/back along the view direction
    ///   A/D (or Left/Right)    move left/right
    ///   Space + W/S, PgUp/PgDn move straight up/down
    ///   Shift / Ctrl           fast / slow movement while held
    ///   .                      lock height (forward movement stays level)
    ///   /                      toggle "stick to terrain" (camera stays 2 m above the ground)
    ///   Right mouse drag       look around (left button is kept for selecting objects)
    ///   Mouse wheel            move forward/back
    ///   C                      camera snap on/off (follow a TDB line with W/S when within 1 m)
    ///   F5                     show/hide the position window
    ///   F6                     show/hide the properties window (selected objects)
    ///   F10                    show/hide the warnings window
    ///   Esc                    clear the selection (File > Exit closes)
    /// Speeds: movement is 30 x speed metres per second (standard 3; Ctrl a tenth, Shift four times),
    /// vertical speed a third of the standard speed (30 m/s), mouse look is mouseSpeed x pixels / 30 x (FOV / 45) radians.
    /// </summary>
    public class OreEditorCamera : FreeRoamCamera
    {
        /// <summary>User: Ctrl goes 10 times slower than the camera speed, Shift 4 times faster.</summary>
        public const float SlowFactor = 0.1f, FastFactor = 4f;
        /// <summary>Shift + wheel raises / lowers selected objects by this many usual steps.</summary>
        const float FastObjectFactor = 5f;

        /// <summary>How much the held keys change the usual speed; with both held, Shift counts.</summary>
        public static float HeldFactor(bool slow, bool fast, float fastFactor = FastFactor) => fast ? fastFactor : slow ? SlowFactor : 1f;

        public static float CameraSpeedStd = 3.0f;
        public static float CameraSpeedVertical = 1.0f;
        public static float MouseSpeed = 1.0f;
        public static bool StickToTerrain = true;

        /// <summary>Start position chosen in the launcher (set before the viewer is created); null = .trk RouteStart.</summary>
        public static ORE.OreStartLocation StartLocation;
        const float DefaultSpeedStd = 3f;

        /// <summary>Takes over the speeds of the settings, within limits, so the camera can always move. Straight up / down is a third of the usual speed.</summary>
        public static void SetSpeeds(float usual, float mouse)
        {
            const float lowest = 0.001f, highest = 1000f;
            CameraSpeedStd = MathHelper.Clamp(usual, lowest, highest);
            CameraSpeedVertical = CameraSpeedStd / DefaultSpeedStd;
            MouseSpeed = MathHelper.Clamp(mouse, lowest, 20f);
        }

        const float StickHeightM = 2.0f;                   // above the ground
        const float PitchLimit = 1.57f;                    // radians, just under straight up / down
        const float UnitsPerSecond = 30.0f;            // metres per second at speed 1

        /// <summary>Forward movement stays level. The . key and the tick in Settings > General are the same switch.</summary>
        public volatile bool LockHeight = ORE.EditorSettings.Current.GetBool("cameraHeightLock", false);
        /// <summary>The key was pressed; the viewport (render thread) keeps the setting.</summary>
        public volatile bool LockHeightChanged;

        // Follow the track (TDB line) with W/S, arrows or the wheel.
        const float FollowCaptureM = 1.0f;       // camera must be this close (horizontally) to the track centre line
        Traveller Follow;                        // non-null while following; faces the way the camera faces
        float FollowHeightM;                     // camera height above the track while following
        bool FollowBlocked;                      // broken away: do not lock on again until clear of the track
        bool StoppedAtEnd;                       // the end of the line was already reported
        bool Underground;                        // the lock was left inside a tunnel: do not jump up to the surface
        const float FollowLowestM = 1.0f;        // PgDn while following stops this far above the track
        bool JunctionsSetToMainRoute;
        Orts.Formats.Msts.TrackNode[] SeenNodes;

        /// <summary>True while the camera is locked to a TDB line.</summary>
        public bool IsFollowingTrack { get { return Follow != null; } }

        /// <summary>Camera snap on/off (C). Off: W/S always move freely along the view.</summary>
        public static bool TrackSnap;
        /// <summary>P3 Spike path top-down view: 1 = look straight down, -1 = back to the pitch before (any thread).</summary>
        public static volatile int TopDownRequest;
        float PitchBeforeTopDown;
        bool InTopDown;

        /// <summary>Set when F5 is pressed; the viewport (render thread) shows/hides the position window.</summary>
        public volatile bool TogglePositionWindowRequested;

        /// <summary>Set when F10 is pressed; the viewport (render thread) shows/hides the warnings window.</summary>
        public volatile bool ToggleWarningsWindowRequested;

        /// <summary>Set when F6 is pressed; the viewport (render thread) shows/hides the properties window.</summary>
        public volatile bool TogglePropertiesWindowRequested;
        public volatile bool ToggleEditWindowRequested;
        /// <summary>P6: the PlanView key (F6) was pressed; the editor toggles the Plan view pane.</summary>
        public volatile bool TogglePlanViewRequested;

        /// <summary>Set when Z is pressed (no Ctrl/Alt); the viewport toggles the selected track pieces in or out of the TDB.</summary>
        public volatile bool ToggleTdbRequested;
        /// <summary>Alt+Z: the whole track node of the selected pieces out of / back into the database.</summary>
        public volatile bool ToggleTdbNodeRequested;
        /// <summary>P2 placement keys (P, R, Ctrl+G), handled on the UI thread.</summary>
        public volatile bool TogglePlaceRequested, TogglePlaceRepeatRequested, ToggleRotateDragRequested, ToggleGridRequested;
        public volatile bool SelectModeRequested, PlaceModeRequested;

        // Place to look at, set from the warnings window (UI thread), applied on the next update.
        readonly object LookAtLock = new object();
        WorldLocation? LookAtTarget;

        /// <summary>How far back (south) and up from a place the camera goes when asked to look at it.</summary>
        const float LookAtBackM = 40f, LookAtUpM = 30f;

        /// <summary>
        /// Move the camera so it looks at a place: 40 m south of it and 30 m above it, facing north and down
        /// at the place. Safe to call from any thread; applied on the next camera update.
        /// </summary>
        public void LookAt(WorldLocation target)
        {
            lock (LookAtLock)
                LookAtTarget = target;
        }

        ORE.OreStartLocation JumpTarget;

        /// <summary>
        /// Move the camera to a place (Position window Jump): 2 m above it, facing its heading when it has one,
        /// level; never below the ground. Safe to call from any thread; applied on the next camera update.
        /// </summary>
        public void JumpTo(ORE.OreStartLocation place)
        {
            lock (LookAtLock)
                JumpTarget = place;
        }

        public override string Name { get { return "ORE"; } }

        public OreEditorCamera(Viewer viewer)
            : base(viewer, null)
        {
            // Starts at the route start (Trk startTile / start position), facing north,
            // 10 m up, then lifted to 2 m above the terrain if the ground is higher.
            var chosen = StartLocation;
            if (chosen != null && chosen.HasStart)
            {
                // Launcher "Starting at": the first node of a path, 2 m above it, facing along the path.
                cameraLocation = new WorldLocation(chosen.TileX, chosen.TileZ, chosen.X, chosen.Y + StickHeightM, chosen.Z);
                RotationYRadians = chosen.HasHeading ? MathHelper.ToRadians(chosen.HeadingDeg) : 0;
            }
            else
            {
                var start = viewer.Simulator.TRK.Tr_RouteFile.RouteStart;
                cameraLocation = new WorldLocation((int)start.WX, (int)start.WZ, (float)start.X, 10.0f, (float)start.Z);
                RotationYRadians = 0;   // north (+Z in MSTS coordinates)
            }
            cameraLocation.Normalize();
            var elevation = Viewer.Tiles.GetElevation(cameraLocation);
            if (cameraLocation.Location.Y < elevation + StickHeightM)
                cameraLocation.Location.Y = elevation + StickHeightM;
            RotationXRadians = chosen != null && chosen.HasStart && chosen.HasPitch ? -MathHelper.ToRadians(chosen.PitchDeg) : 0;   // level unless saved
        }

        /// <summary>The camera's place and heading as a start location (File > Reopen opens the route here again).</summary>
        public ORE.OreStartLocation CurrentAsStart()
        {
            return new ORE.OreStartLocation
            {
                HasStart = true,
                TileX = cameraLocation.TileX,
                TileZ = cameraLocation.TileZ,
                X = cameraLocation.Location.X,
                Y = cameraLocation.Location.Y - StickHeightM,
                Z = cameraLocation.Location.Z,
                HasHeading = true,
                HeadingDeg = HeadingDegrees,
                Description = "Reopened at the camera's last place",
            };
        }

        /// <summary>The camera's exact place, heading and pitch (Position window > Save current).</summary>
        public ORE.OreStartLocation CurrentAsSaved(string name)
        {
            var place = CurrentAsStart();
            place.HasPitch = true;
            place.PitchDeg = PitchDegrees;
            place.Description = "Saved location " + name;
            return place;
        }

        /// <summary>Camera position (tile and metres within the tile, MSTS coordinates).</summary>
        public WorldLocation Location { get { return cameraLocation; } }

        /// <summary>Compass heading of the view: 0 = north, 90 = east, 180 = south, 270 = west.</summary>
        public float HeadingDegrees
        {
            get
            {
                var degrees = MathHelper.ToDegrees(RotationYRadians) % 360f;
                return degrees < 0 ? degrees + 360f : degrees;
            }
        }

        /// <summary>View pitch: positive = looking up, negative = looking down.</summary>
        public float PitchDegrees { get { return -MathHelper.ToDegrees(RotationXRadians); } }

        public override void Reset()
        {
            // Keep position and direction, like the free camera.
        }

        /// <summary>View direction in MSTS world coordinates (same maths as RotatingCamera.GetCameraView).</summary>
        Vector3 Forward
        {
            get
            {
                var v = Vector3.Transform(Vector3.UnitZ, Matrix.CreateRotationX(RotationXRadians));
                return Vector3.Transform(v, Matrix.CreateRotationY(RotationYRadians));
            }
        }

        /// <summary>Level direction to the right of the view, in MSTS world coordinates.</summary>
        Vector3 Right
        {
            get { return new Vector3((float)Math.Cos(RotationYRadians), 0, -(float)Math.Sin(RotationYRadians)); }
        }

        public override void HandleUserInput(ElapsedTime elapsedTime)
        {
            var seconds = elapsedTime.RealSeconds;

            var topDown = TopDownRequest;
            if (topDown != 0)
            {
                TopDownRequest = 0;
                if (topDown > 0 && !InTopDown)
                {
                    PitchBeforeTopDown = RotationXRadians;
                    RotationXRadians = PitchLimit - 0.01f;
                    InTopDown = true;
                }
                else if (topDown < 0 && InTopDown)
                {
                    RotationXRadians = PitchBeforeTopDown;
                    InTopDown = false;
                }
            }

            // Settings > Viewport, read here so a change works at once. Limited, so the camera can always move.
            var settings = ORE.EditorSettings.Current;
            SetSpeeds(settings.GetFloat("cameraSpeedStd", DefaultSpeedStd), settings.GetFloat("mouseSpeed", 1f));

            // Held keys: Shift = 4 times faster, Ctrl = 10 times slower than the camera speed.
            var slowHeld = ORE.EditorKeys.Down("CameraSlow");
            var fastHeld = ORE.EditorKeys.Down("CameraFast");
            var held = HeldFactor(slowHeld, fastHeld);
            var speed = CameraSpeedStd * held;

            if (ORE.EditorKeys.Pressed("PositionWindow"))
                TogglePositionWindowRequested = true;
            if (ORE.EditorKeys.Pressed("WarningsWindow"))
                ToggleWarningsWindowRequested = true;
            if (ORE.EditorKeys.Pressed("PropertiesWindow"))
                ToggleEditWindowRequested = true;
            if (ORE.EditorKeys.Pressed("PlanView"))
                TogglePlanViewRequested = true;
            // Junctions to their straighter route once, before the user throws any.
            // A saved track database was reloaded: stop following the old track, set the new junctions again.
            var trackNodes = Viewer.Simulator.TDB?.TrackDB?.TrackNodes;
            if (!ReferenceEquals(SeenNodes, trackNodes))
            {
                SeenNodes = trackNodes;
                EndFollow();
                JunctionsSetToMainRoute = false;
            }
            if (!JunctionsSetToMainRoute && Viewer.Simulator.TDB?.TrackDB?.TrackNodes != null)
            {
                SetJunctionsToMainRoute();
                JunctionsSetToMainRoute = true;
            }

            // G / Shift+G: throw the switch ahead of / behind the camera (as Open Rails does for the train).
            // Plain letter keys only: Ctrl+C / Alt+... belong to menus and copy.
            if (ORE.EditorKeys.Pressed("ThrowSwitchAhead"))
                ThrowSwitchAlongTrack(false);
            if (ORE.EditorKeys.Pressed("ThrowSwitchBehind"))
                ThrowSwitchAlongTrack(true);

            if (ORE.EditorKeys.Pressed("TdbToggle"))
                ToggleTdbRequested = true;
            if (ORE.EditorKeys.Pressed("TdbToggleNode"))
                ToggleTdbNodeRequested = true;

            // User: any other command's key leaves a spike path that is being edited, then does what it does; only the camera and the
            // spikes have their keys meanwhile.
            if (ORE.SpikeTool.Running && !ORE.SpikeTool.Paused && ORE.EditorKeys.PressedOtherThan("Camera", "Spike path"))
                ORE.SpikeTool.CancelByKey();
            // P2 placement keys: P = Place mode, R = Rotate drag mode, Ctrl+G = grid snap on/off.
            if (ORE.EditorKeys.Pressed("PlaceToggle"))
                TogglePlaceRequested = true;
            if (ORE.EditorKeys.Pressed("PlaceRepeat"))
                TogglePlaceRepeatRequested = true;
            if (ORE.EditorKeys.Pressed("RotateDragToggle"))
                ToggleRotateDragRequested = true;
            // E = Select mode, Q = Place mode (user).
            if (ORE.EditorKeys.Pressed("EditorSelect"))
                SelectModeRequested = true;
            if (ORE.EditorKeys.Pressed("EditorPlace"))
                PlaceModeRequested = true;
            if (ORE.EditorKeys.Pressed("SnapToGridToggle"))
                ToggleGridRequested = true;

            if (ORE.EditorKeys.Pressed("CameraSnapToggle"))
            {
                TrackSnap = !TrackSnap;
                EndFollow();
                FollowBlocked = false;
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Camera snap " + (TrackSnap ? "on" : "off"));
            }

            WorldLocation? lookAt;
            ORE.OreStartLocation jump;
            lock (LookAtLock)
            {
                lookAt = LookAtTarget;
                LookAtTarget = null;
                jump = JumpTarget;
                JumpTarget = null;
            }
            if (jump != null)
            {
                Follow = null;
                Underground = false;
                cameraLocation = new WorldLocation(jump.TileX, jump.TileZ, jump.X, jump.Y + StickHeightM, jump.Z);
                cameraLocation.Normalize();
                var ground = Viewer.Tiles.GetElevation(cameraLocation);
                if (cameraLocation.Location.Y < ground + StickHeightM)
                    cameraLocation.Location.Y = ground + StickHeightM;
                if (jump.HasHeading)
                    RotationYRadians = MathHelper.ToRadians(jump.HeadingDeg);
                RotationXRadians = jump.HasPitch ? -MathHelper.ToRadians(jump.PitchDeg) : 0;
            }
            if (lookAt.HasValue)
            {
                var target = lookAt.Value;
                cameraLocation = new WorldLocation(target.TileX, target.TileZ,
                    target.Location.X, target.Location.Y + LookAtUpM, target.Location.Z - LookAtBackM);
                cameraLocation.Normalize();
                RotationYRadians = 0;                                          // north, towards the place
                RotationXRadians = (float)Math.Atan2(LookAtUpM, LookAtBackM);  // down at the place
            }

            if (ORE.EditorKeys.Pressed("CameraLockHeight"))
            {
                LockHeight = !LockHeight;
                LockHeightChanged = true;
            }
            if (ORE.EditorKeys.Pressed("EditorCameraCollisionToggle"))
                StickToTerrain = !StickToTerrain;

            var forwardKey = ORE.EditorKeys.Down("CameraForward");
            var backKey = ORE.EditorKeys.Down("CameraBack");
            var leftKey = ORE.EditorKeys.Down("CameraLeft");
            var rightKey = ORE.EditorKeys.Down("CameraRight");
            var verticalMode = ORE.EditorKeys.Down("CameraVertical");
            var pageUp = ORE.EditorKeys.Down("CameraUp");
            var pageDown = ORE.EditorKeys.Down("CameraDown");

            var step = UnitsPerSecond * seconds;
            var move = Vector3.Zero;

            // Follow the track: break away with A/D or looking around; lock on when moving along near a TDB line.
            // A right click (menu) must not turn the camera: looking starts only once the pointer has moved more than
            // a few pixels with the right button held.
            if (UserInput.IsMouseRightButtonPressed)
            {
                RightLooking = false;
                RightPressX = UserInput.MouseX;
                RightPressY = UserInput.MouseY;
            }
            if (!UserInput.IsMouseRightButtonDown)
                RightLooking = false;
            else if (!RightLooking && (Math.Abs(UserInput.MouseX - RightPressX) > RightDragPixels || Math.Abs(UserInput.MouseY - RightPressY) > RightDragPixels))
                RightLooking = true;
            var lookMoved = RightLooking && UserInput.IsMouseMoved;
            if (Follow != null && (leftKey || rightKey || lookMoved))
            {
                EndFollow();
                FollowBlocked = true;
            }
            // Wheel with movable objects selected raises / lowers them; otherwise it moves the camera.
            var wheelTurn = UserInput.MouseWheelChange * held;
            var wheelMoves = UserInput.IsMouseWheelChanged
                && !(Viewer.EditorSelection?.TakeWheelForSelection(UserInput.MouseWheelChange * HeldFactor(slowHeld, fastHeld, FastObjectFactor)) ?? false);
            var movingAlong = (!verticalMode && (forwardKey || backKey)) || wheelMoves;
            if (TrackSnap && Follow == null && (movingAlong || FollowBlocked))
            {
                var track = FindTrackUnderCamera();
                if (track == null)
                    FollowBlocked = false;      // clear of the track: may lock on again next time
                else if (!FollowBlocked && movingAlong)
                    StartFollowing(track);
            }

            // Space + W/S, or PgUp/PgDn: straight up/down; Shift and Ctrl count here too.
            var climb = step * CameraSpeedVertical * held;
            if ((verticalMode && forwardKey) || pageUp)
                move.Y += climb;
            if ((verticalMode && backKey) || pageDown)
                move.Y -= climb;

            if (Follow != null)
            {
                // Along the track: W/Up forward, S/Down back, wheel 2.5 x speed m per notch; PgUp/PgDn change the height.
                var along = 0f;
                if (!verticalMode && forwardKey)
                    along += step * speed;
                if (!verticalMode && backKey)
                    along -= step * speed;
                if (wheelMoves)
                    along += wheelTurn / 120f * UnitsPerSecond / 12f * CameraSpeedStd;
                if (move.Y != 0)
                    FollowHeightM = Math.Max(Math.Min(FollowHeightM, FollowLowestM), FollowHeightM + move.Y);
                if (along != 0)
                {
                    // The end of the TDB line (blue pole) stops the camera, key held or not.
                    ORE.TrackWalk.Move(Follow, along, out var stopped);
                    if (stopped && !StoppedAtEnd)
                        Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "End of the track line");
                    StoppedAtEnd = stopped;
                }
                // No terrain limit here: locked to the track, the camera goes through the ground (tunnels).
                PlaceOnTrack();
                return;
            }

            // W/S: along the view direction.
            if (!verticalMode && forwardKey)
                move += ForwardStep(step * speed);
            if (!verticalMode && backKey)
                move -= ForwardStep(step * speed);

            // A/D: level strafe.
            if (rightKey)
                move += Right * step * speed;
            if (leftKey)
                move -= Right * step * speed;

            // Mouse wheel (no object selected): 2.5 x speed metres per notch.
            if (wheelMoves)
            {
                var notches = wheelTurn / 120f;
                move += ForwardStep(notches * UnitsPerSecond / 12f * CameraSpeedStd);
            }

            if (move != Vector3.Zero)
            {
                cameraLocation.Location += move;
                cameraLocation.Normalize();   // roll over to the next tile
            }

            // Right drag: look around.
            if (lookMoved)
            {
                var scale = MouseSpeed / 30f * (FieldOfView / 45f);
                RotationYRadians += UserInput.MouseMoveX * scale;
                RotationXRadians = MathHelper.Clamp(RotationXRadians + UserInput.MouseMoveY * scale, -PitchLimit, PitchLimit);
            }

            LimitToTerrain();
        }

        bool RightLooking;
        int RightPressX, RightPressY;
        const int RightDragPixels = 4;

        /// <summary>Stick to terrain (cameraStickToTerrain in TSRE's settings.txt): stay 2 m above the ground.</summary>
        void LimitToTerrain()
        {
            if (!StickToTerrain)
                return;
            var elevation = Viewer.Tiles.GetElevation(cameraLocation);
            if (cameraLocation.Location.Y >= elevation + StickHeightM)
                Underground = false;
            else if (!Underground)
                cameraLocation.Location.Y = elevation + StickHeightM;
        }

        /// <summary>Leave the track. Inside a tunnel the camera stays there; the terrain holds it again once it is outside.</summary>
        void EndFollow()
        {
            if (Follow == null) return;
            Follow = null;
            Underground = cameraLocation.Location.Y < Viewer.Tiles.GetElevation(cameraLocation) + StickHeightM;
        }

        /// <summary>The track (TDB) under the camera if its centre line is within 1 m horizontally, else null.</summary>
        Traveller FindTrackUnderCamera()
        {
            var nodes = Viewer.Simulator.TDB?.TrackDB?.TrackNodes;
            if (nodes == null || Viewer.Simulator.TSectionDat == null)
                return null;
            // Cheap search of the drawn centre lines (this tile and its neighbours), then the Traveller on that node only.
            var lines = Viewer.EditorTrackLines;
            if (lines == null || !lines.FindTrack(cameraLocation, FollowCaptureM, out var nodeIndex))
                return null;
            Traveller track;
            try
            {
                track = new Traveller(Viewer.Simulator.TSectionDat, nodes, nodes[nodeIndex], cameraLocation.TileX, cameraLocation.TileZ,
                    cameraLocation.Location.X, cameraLocation.Location.Z, Traveller.TravellerDirection.Forward);
            }
            catch (Exception)
            {
                return null; // the Traveller could not place itself on that node
            }
            var trackLocation = track.WorldLocation;
            var dx = (trackLocation.TileX - cameraLocation.TileX) * 2048f + trackLocation.Location.X - cameraLocation.Location.X;
            var dz = (trackLocation.TileZ - cameraLocation.TileZ) * 2048f + trackLocation.Location.Z - cameraLocation.Location.Z;
            return dx * dx + dz * dz <= FollowCaptureM * FollowCaptureM ? track : null;
        }

        void ThrowSwitchAlongTrack(bool behind)
        {
            Traveller track = Follow != null ? new Traveller(Follow) : FindTrackUnderCamera();
            if (track == null)
            {
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Switch: move the camera over a track first (within 1 m)");
                return;
            }
            if (Follow == null)
            {
                // Same direction as the view.
                var trackForward = new Vector2((float)Math.Sin(track.RotY), (float)Math.Cos(track.RotY));
                var viewForward = new Vector2((float)Math.Sin(RotationYRadians), (float)Math.Cos(RotationYRadians));
                if (Vector2.Dot(trackForward, viewForward) < 0)
                    track.ReverseDirection();
            }
            if (behind)
                track.ReverseDirection();
            var junction = Switches.NextJunction(track);
            if (junction == null)
            {
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, behind ? "No switch behind" : "No switch ahead");
                return;
            }
            if (Switches.Blocked(Viewer, junction)) return;
            var diverging = Switches.Throw(Viewer, junction);
            Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, (behind ? "Switch behind: " : "Switch ahead: ") + (diverging ? "diverging route" : "main route"));
        }

        void StartFollowing(Traveller track)
        {
            // Face the way the camera looks.
            var trackForward = new Vector2((float)Math.Sin(track.RotY), (float)Math.Cos(track.RotY));
            var viewForward = new Vector2((float)Math.Sin(RotationYRadians), (float)Math.Cos(RotationYRadians));
            if (Vector2.Dot(trackForward, viewForward) < 0)
                track.ReverseDirection();
            Follow = track;
            StoppedAtEnd = false;
            Underground = false;
            FollowHeightM = cameraLocation.Location.Y - track.WorldLocation.Location.Y;
            PlaceOnTrack();
        }

        /// <summary>Camera on the track centre line, at the follow height, facing along the track.</summary>
        void PlaceOnTrack()
        {
            var trackLocation = Follow.WorldLocation;
            cameraLocation = new WorldLocation(trackLocation.TileX, trackLocation.TileZ,
                trackLocation.Location.X, trackLocation.Location.Y + FollowHeightM, trackLocation.Location.Z);
            cameraLocation.Normalize();
            RotationYRadians = Follow.RotY;
        }

        /// <summary>
        /// Set every junction to its straighter route (the branch whose first section turns least), so following the
        /// track through a facing junction keeps to the main line. The editor runs no trains, so switch settings are free.
        /// </summary>
        void SetJunctionsToMainRoute()
        {
            var nodes = Viewer.Simulator.TDB.TrackDB.TrackNodes;
            var tsection = Viewer.Simulator.TSectionDat;
            foreach (var node in nodes)
            {
                if (node?.TrJunctionNode == null || node.TrPins == null)
                    continue;
                var best = -1;
                var bestAngle = float.MaxValue;
                for (var route = 0; route < node.Outpins; route++)
                {
                    var pinIndex = (int)node.Inpins + route;
                    if (pinIndex >= node.TrPins.Length)
                        break;
                    var pin = node.TrPins[pinIndex];
                    if (pin.Link <= 0 || pin.Link >= nodes.Length)
                        continue;
                    var sections = nodes[pin.Link]?.TrVectorNode?.TrVectorSections;
                    if (sections == null || sections.Length == 0)
                        continue;
                    var section = pin.Direction > 0 ? sections[0] : sections[sections.Length - 1];
                    var trackSection = tsection.TrackSections.Get(section.SectionIndex);
                    var angle = trackSection?.SectionCurve != null ? Math.Abs(trackSection.SectionCurve.Angle) : 0f;
                    if (angle < bestAngle)
                    {
                        bestAngle = angle;
                        best = route;
                    }
                }
                if (best >= 0)
                    node.TrJunctionNode.SelectedRoute = best;
            }
        }

        Vector3 ForwardStep(float distance)
        {
            var forward = Forward;
            if (LockHeight)
            {
                forward.Y = 0;
                if (forward != Vector3.Zero)
                    forward.Normalize();
            }
            return forward * distance;
        }
    }
}
