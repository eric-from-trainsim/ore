// ORE - Other Route Editor
// File: Viewport/ObjectMove.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-17 00:38 UTC  Created. Moving the selected objects with the mouse or the keyboard (user).
//                         Mouse: a left press on an object that is already selected, then a drag, moves every selected
//                         movable object along the ground; a white box follows the pointer and the move is applied when
//                         the button is released, each object keeping its height above the ground. A press and release
//                         without dragging is still a normal click, so clicking the same spot again still steps
//                         through the objects under the pointer. A press anywhere else still starts a click or a
//                         rectangle selection, and Shift+drag always draws a rectangle.
//                         Keyboard: arrow keys or NumPad 8/2/4/6 move the selection forward/back/left/right (snapped to
//                         the nearest compass direction from the camera's view), NumPad 9/3 raise/lower. Step is the
//                         Placement setting defaultMoveStep (0.25 m), Shift = 10x, Ctrl = 0.1x; holding a key repeats.
//                         While movable objects are selected the arrow keys move them, not the camera (W/A/S/D still
//                         move the camera). Key presses in a row on the same objects make one Undo step.
//                         Track pieces, sound sources and sound regions don't move (as with the mouse wheel). Objects
//                         stop at the edge of their tile: moving an object into another tile isn't supported yet.
//   2026-12-17 00:49 UTC  Sound sources and sound region markers move too (user), through WorldSoundEdits.MovePositions
//                         (.ws file); a region's track database items stay put. A move of .w objects and sounds together
//                         is one Undo step (MoveAction). The mouse wheel now goes through the same path, so it raises /
//                         lowers sound sources and regions as well. Track pieces still don't move.
//   2026-12-17 00:58 UTC  While dragging, the object itself moves in the 3D view (its drawn placement is shifted every
//                         frame, SceneryDrawer.EditorPosition), with its cyan box; a white outline stays where the box
//                         started so the distance can be judged (user). The white outline also marks the start of a
//                         run of key presses / wheel turns, until the selection changes or something else is done.
//   2026-12-17 01:14 UTC  Only NumPad 8/2/4/6/9/3 move the selection (NumLock on); the arrow keys stay camera keys (user).
//                         Shift x10 dropped (Windows turns Shift+NumPad into arrow keys); Ctrl = 0.1x remains.
//   2026-12-17 22:35 UTC  Movable() is internal so the editor's right-click Align menu can use it.

//   2026-12-18 14:12 UTC  P3: a single track piece dragged with the mouse snaps onto the nearest open end on release (SnapMovedPiece).
//   2026-12-18 19:59 UTC  User: 3-axis move like Blender. Selected movable objects get the gizmo (MoveGizmo.cs) at their centre: drag an
//                         arrow = move along that axis only (X east, Y up, Z north; no ground following; Ctrl = 0.1 m steps),
//                         drag the centre square = free along the ground. Live preview, one undo step, as mouse moves.
//                         The move pointer shows over the gizmo and over selected movable objects.
//   2026-12-18 23:38 UTC  User: snapping also after X / Z gizmo arrow drags (PendingMove.Snap; before only free drags snapped), with a live
//                         snap preview while dragging one track piece.
//   2026-12-19 00:49 UTC  Drag snap preview band (MoveSnapBand).
//   2026-12-19 19:44 UTC  P4: moved track item objects slide along their track node (offset kept, turn with the track);
//                         their TrItems move with them (signal head 0 re-linked), one Undo step.
//   2026-12-20 13:46 UTC  Signals no longer slide along the track when moved (free 3D move, items stay); SlidesWithObject.
//   2026-12-20 13:51 UTC  A signal whose start marker was grabbed slides along the track (SlidesNow); gizmo at the marker.
//   2026-12-20 14:20 UTC  P4: a grabbed sound region item slides along its track (the region marker stays); gizmo at the item.
//   2026-12-21 23:38 UTC  P6: nudge keys are the key map's NudgeForward / Back / Left / Right / Up / Down commands (EditorKeys).
//   2026-12-22 18:51 UTC  Rotate mode: NumPad 8 2 4 6 tilt instead of moving (MSTS guide gap G3).
//   2026-12-24 21:49 UTC  Moves go on across the tile border (TileMove.cs) instead of stopping at it.
//   2026-12-29 22:46 UTC  User: a click without a drag also adds track that is not in the TDB (ReaddClicked).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ORTS.Common;

namespace Orts.Viewer3D
{
    public partial class ObjectSelection
    {
        sealed class PendingMove
        {
            public List<EditorObject> Objects;
            /// <summary>Move in MSTS coordinates (X east, Z north, Y up), metres.</summary>
            public double DX, DY, DZ;
            /// <summary>Keep each object's height above the ground (mouse drags).</summary>
            public bool FollowGround;
            /// <summary>Join with the previous keyboard move into one Undo step.</summary>
            public bool Merge;
            /// <summary>A mouse drag (free or along the X / Z gizmo arrow): a single track piece snaps to an open end on release.</summary>
            public bool Snap;
        }

        readonly List<PendingMove> PendingMoves = new List<PendingMove>();

        // Mouse move: armed by a left press on a selected object, becomes a drag past the drag threshold.
        bool MoveArmed;
        bool MoveDragging;
        WorldLocation MoveStartGround;
        List<EditorObject> MoveObjects;
        /// <summary>Current drag offset (MSTS X/Z, Y for an up-axis drag) (under Lock).</summary>
        double MoveOffsetX, MoveOffsetY, MoveOffsetZ;
        /// <summary>Gizmo drag: the locked axis (GizmoX / Y / Z) or GizmoNone for a free move along the ground.</summary>
        int MoveAxis = GizmoNone;
        /// <summary>Gizmo drag: started on the gizmo (a click without a drag does nothing), its origin and start place on the axis.</summary>
        bool MoveFromGizmo;
        Vector3 MoveGizmoOrigin;
        float MoveAxisStart;
        /// <summary>The gizmo handle under the pointer (drawn yellow), updater thread.</summary>
        int GizmoHot = GizmoNone;
        /// <summary>While dragging: each moving object's shift in XNA coordinates, for its cyan box (under Lock).</summary>
        readonly Dictionary<EditorObject, Vector3> LiveOffsets = new Dictionary<EditorObject, Vector3>();
        /// <summary>While dragging: the drawn placement of each .w object and its matrix before the drag (updater thread).</summary>
        readonly List<(EditorObject Obj, WorldPosition Drawn, Matrix Original)> LiveDrawn = new List<(EditorObject, WorldPosition, Matrix)>();
        /// <summary>Where the moved objects' boxes started (white outlines, under Lock).</summary>
        readonly List<(EditorObject Obj, Matrix Start)> MoveOrigins = new List<(EditorObject, Matrix)>();
        /// <summary>Set each frame on the UI thread: the last Undo step is still the current move.</summary>
        volatile bool ShowOrigins;

        // Keyboard repeat.
        string HeldKey;
        DateTime HeldSince, LastRepeat;
        const double RepeatDelayS = 0.4, RepeatIntervalS = 0.05;

        MoveAction LastMove;
        DateTime LastMoveTime;

        /// <summary>Objects that can be moved: everything but track pieces (sound sources and regions included).</summary>
        internal static bool Movable(EditorObject o) => o != null && !o.Deleted && o.Source?.Position != null && (o.IsSound || !o.IsTrackLocked);

        /// <summary>True while movable objects are selected (the NumPad keys move them).</summary>
        public bool ArrowsMoveSelection
        {
            get
            {
                lock (Lock)
                    return Selected.Any(Movable);
            }
        }

        static bool ShiftDown => UserInput.IsKeyDown(Keys.LeftShift) || UserInput.IsKeyDown(Keys.RightShift);
        static bool CtrlDown => UserInput.IsKeyDown(Keys.LeftControl) || UserInput.IsKeyDown(Keys.RightControl);
        static bool AltDown => UserInput.IsKeyDown(Keys.LeftAlt) || UserInput.IsKeyDown(Keys.RightAlt);

        /// <summary>Updater thread: a left press without Shift on an object that is already selected arms a move.</summary>
        bool TryArmMove(int x, int y)
        {
            if (ShiftDown)
                return false;
            List<EditorObject> movable;
            lock (Lock)
                movable = Selected.Where(Movable).ToList();
            if (movable.Count == 0)
                return false;
            var camera = Viewer.Camera;
            var near = Viewer.DefaultViewport.Unproject(new Vector3(x, y, 0f), camera.XnaProjection, camera.XnaView, Matrix.Identity);
            var far = Viewer.DefaultViewport.Unproject(new Vector3(x, y, 1f), camera.XnaProjection, camera.XnaView, Matrix.Identity);
            var hits = PickAll(near, far);
            if (!hits.Any(h => movable.Contains(h)))
                return false;
            var ground = GroundUnder(near, far);
            if (ground == null)
                return false;
            MoveArmed = true;
            MoveDragging = false;
            MoveStartGround = ground.Value;
            MoveObjects = movable;
            MoveAxis = GizmoNone;
            MoveFromGizmo = false;
            lock (Lock)
            {
                MoveOffsetX = 0;
                MoveOffsetY = 0;
                MoveOffsetZ = 0;
            }
            return true;
        }

        /// <summary>The selection's gizmo place (camera-relative XNA), or null when nothing movable is selected or a
        /// placement / spike tool is on. Follows a drag in progress.</summary>
        Vector3? SelectionGizmoOrigin()
        {
            if (ORE.PlaceTool.Mode != ORE.ToolMode.Select || ORE.SpikeTool.Running) return null;
            var camera = Viewer.Camera;
            List<EditorObject> movable;
            lock (Lock)
                movable = Selected.Where(Movable).ToList();
            if (movable.Count == 0) return null;
            var sum = Vector3.Zero;
            foreach (var o in movable)
            {
                // A grabbed signal start marker / sound region item: the gizmo stands on it, not at the object.
                if (((o.PickedEnd == 0 && o.Source is Orts.Formats.Msts.SignalObj) || (o.PickedEnd >= 0 && o.Source is SoundRegionObj)) && GrabbedItemPose(o, out var marker))
                {
                    sum += new Vector3((marker.TileX - camera.TileX) * 2048f + marker.P.X, marker.P.Y, -((marker.TileZ - camera.TileZ) * 2048f + marker.P.Z));
                    continue;
                }
                var p = o.Source.Position;
                sum += new Vector3((o.TileX - camera.TileX) * 2048f + p.X, p.Y, -((o.TileZ - camera.TileZ) * 2048f + p.Z));
            }
            var origin = sum / movable.Count;
            if (MoveDragging)
                lock (Lock)
                    origin += new Vector3((float)MoveOffsetX, (float)MoveOffsetY, -(float)MoveOffsetZ);
            return origin;
        }

        /// <summary>Updater thread, every frame: which gizmo handle is under the pointer, and whether the pointer is over
        /// something movable (move cursor).</summary>
        void UpdateSelectionHover()
        {
            if (MoveArmed) return;
            var x = UserInput.MouseX;
            var y = UserInput.MouseY;
            var origin = SelectionGizmoOrigin();
            GizmoItemAxis = origin.HasValue ? ItemGizmoAxis() : null;
            GizmoHot = origin.HasValue && InsideView(x, y) ? GizmoHit(origin.Value, x, y) : GizmoNone;
            var over = GizmoHot != GizmoNone;
            if (!over && origin.HasValue && InsideView(x, y))
                over = PointerOverSelected(x, y);
            WantMoveCursor = over;
        }

        /// <summary>Is the pointer over the box of a selected movable object? (cheap: boxes only)</summary>
        bool PointerOverSelected(int x, int y)
        {
            var camera = Viewer.Camera;
            var near = Viewer.DefaultViewport.Unproject(new Vector3(x, y, 0f), camera.XnaProjection, camera.XnaView, Matrix.Identity);
            var far = Viewer.DefaultViewport.Unproject(new Vector3(x, y, 1f), camera.XnaProjection, camera.XnaView, Matrix.Identity);
            List<EditorObject> movable;
            lock (Lock)
                movable = Selected.Where(o => Movable(o) && o.BoxReady).ToList();
            foreach (var obj in movable)
            {
                var inverse = Matrix.Invert(obj.MatrixRelativeTo(camera.TileX, camera.TileZ));
                var a = Vector3.Transform(near, inverse);
                var b = Vector3.Transform(far, inverse);
                var direction = b - a;
                if (direction.LengthSquared() < 1e-9f) continue;
                if (new Ray(a, Vector3.Normalize(direction)).Intersects(obj.Box).HasValue) return true;
            }
            return false;
        }

        /// <summary>Updater thread: a left press on the selection's gizmo arms an axis-locked (or free) move.</summary>
        bool TryArmGizmo(int x, int y)
        {
            var origin = SelectionGizmoOrigin();
            if (!origin.HasValue) return false;
            GizmoItemAxis = ItemGizmoAxis();
            var hit = GizmoHit(origin.Value, x, y);
            if (hit == GizmoNone) return false;
            List<EditorObject> movable;
            lock (Lock)
                movable = Selected.Where(Movable).ToList();
            if (hit == GizmoCentre)
            {
                var ground = GroundAtScreen(x, y);
                if (ground == null) return false;
                MoveStartGround = ground.Value;
                MoveAxis = GizmoNone;
            }
            else
            {
                var t = AxisParam(origin.Value, hit, x, y);
                if (!t.HasValue)
                {
                    Viewer.Simulator.Confirmer?.Message(Orts.Simulation.ConfirmLevel.Information, "That arrow points at you: turn the view a little to drag along it");
                    return true;
                }
                MoveAxis = hit;
                MoveGizmoOrigin = origin.Value;
                MoveAxisStart = t.Value;
            }
            MoveFromGizmo = true;
            MoveArmed = true;
            MoveDragging = false;
            MoveObjects = movable;
            lock (Lock)
            {
                MoveOffsetX = 0;
                MoveOffsetY = 0;
                MoveOffsetZ = 0;
            }
            return true;
        }

        /// <summary>Updater thread: follow the pointer while the left button is held, apply on release.</summary>
        void UpdateMoveDrag()
        {
            var x = UserInput.MouseX;
            var y = UserInput.MouseY;
            if (UserInput.IsMouseLeftButtonDown)
            {
                if (!MoveDragging && (Math.Abs(x - DownX) > DragThresholdPixels || Math.Abs(y - DownY) > DragThresholdPixels))
                {
                    MoveDragging = true;
                    BeginLiveMove();
                }
                if (MoveDragging && MoveAxis != GizmoNone)
                {
                    var t = AxisParam(MoveGizmoOrigin, MoveAxis, x, y);
                    if (t.HasValue)
                    {
                        var delta = (double)(t.Value - MoveAxisStart);
                        if (CtrlDown) delta = Math.Round(delta / 0.1) * 0.1;   // Ctrl: 0.1 m steps
                        lock (Lock)
                        {
                            var along = GizmoAxisMsts(MoveAxis);   // P4: track items move along the track
                            MoveOffsetX = along.X * delta;
                            MoveOffsetY = along.Y * delta;
                            MoveOffsetZ = along.Z * delta;
                        }
                        UpdateLiveMove();
                    }
                }
                else if (MoveDragging)
                {
                    var ground = GroundAtScreen(x, y);
                    if (ground != null)
                    {
                        var g = ground.Value;
                        lock (Lock)
                        {
                            MoveOffsetX = (g.TileX - MoveStartGround.TileX) * 2048.0 + g.Location.X - MoveStartGround.Location.X;
                            MoveOffsetZ = (g.TileZ - MoveStartGround.TileZ) * 2048.0 + g.Location.Z - MoveStartGround.Location.Z;
                        }
                        UpdateLiveMove();
                    }
                }
                return;
            }

            // Button released.
            MoveArmed = false;
            if (MoveDragging)
            {
                MoveDragging = false;
                double dx, dy, dz;
                lock (Lock)
                {
                    dx = MoveOffsetX;
                    dy = MoveOffsetY;
                    dz = MoveOffsetZ;
                    MoveOffsetX = 0;
                    MoveOffsetY = 0;
                    MoveOffsetZ = 0;
                    LiveOffsets.Clear();
                    MoveSnapLines.Clear();
                    MoveSnapBand.Clear();
                    if (Math.Abs(dx) > 0.001 || Math.Abs(dy) > 0.001 || Math.Abs(dz) > 0.001)
                        PendingMoves.Add(new PendingMove { Objects = MoveObjects, DX = dx, DY = dy, DZ = dz, FollowGround = MoveAxis == GizmoNone, Snap = MoveAxis == GizmoNone || MoveAxis == GizmoX || MoveAxis == GizmoZ });
                }
                // The drawn objects stay where they were dropped until their tile is rebuilt with the edit.
                if (Math.Abs(dx) <= 0.001 && Math.Abs(dy) <= 0.001 && Math.Abs(dz) <= 0.001)
                    RestoreLiveMove();
                LiveDrawn.Clear();
            }
            else if (MoveFromGizmo)
            {
                // A click on the gizmo without a drag does nothing.
            }
            else
            {
                // No drag: an ordinary click (keeps stepping through objects under the pointer).
                try
                {
                    SelectAt(DownX, DownY, false);
                    ReaddClicked();
                }
                catch (Exception error)
                {
                    Trace.TraceWarning("ORE selection failed: {0}", error.Message);
                }
            }
            MoveObjects = null;
            MoveAxis = GizmoNone;
            MoveFromGizmo = false;
        }

        /// <summary>Updater thread: a drag has started; remember the drawn placements and the start outlines.</summary>
        void BeginLiveMove()
        {
            LiveDrawn.Clear();
            foreach (var obj in MoveObjects.Where(o => !o.IsSound))
            {
                var drawn = Viewer.World?.Scenery?.EditorPosition(obj.TileX, obj.TileZ, obj.Source.UID);
                if (drawn != null)
                    LiveDrawn.Add((obj, drawn, drawn.XNAMatrix));
            }
            lock (Lock)
            {
                LiveOffsets.Clear();
                MoveOrigins.Clear();
                foreach (var obj in MoveObjects)
                    MoveOrigins.Add((obj, obj.XnaMatrix));
            }
        }

        /// <summary>Updater thread: shift the drawn objects and their boxes by the current drag offset.</summary>
        void UpdateLiveMove()
        {
            double dx, dy, dz;
            lock (Lock)
            {
                dx = MoveOffsetX;
                dy = MoveOffsetY;
                dz = MoveOffsetZ;
            }
            var follow = MoveAxis == GizmoNone;
            var stopped = 0;
            var offsets = new Dictionary<EditorObject, Vector3>();
            foreach (var obj in MoveObjects)
            {
                var p = obj.Source.Position;
                if (p == null)
                    continue;
                var target = Target(obj, p.X, p.Y, p.Z, dx, dy, dz, follow, ref stopped);
                offsets[obj] = new Vector3(target.X - p.X, target.Y - p.Y, -(target.Z - p.Z));
            }
            foreach (var (obj, drawn, original) in LiveDrawn)
            {
                if (!offsets.TryGetValue(obj, out var offset))
                    continue;
                var m = original;
                m.M41 += offset.X;
                m.M42 += offset.Y;
                m.M43 += offset.Z;
                drawn.XNAMatrix = m;
            }
            lock (Lock)
            {
                LiveOffsets.Clear();
                foreach (var pair in offsets)
                    LiveOffsets[pair.Key] = pair.Value;
            }
            // One track piece dragged along the ground or an X / Z arrow: show where it would snap on release.
            var single = MoveObjects.Count == 1 && (MoveAxis == GizmoNone || MoveAxis == GizmoX || MoveAxis == GizmoZ) ? MoveObjects[0] : null;
            if (single != null && !single.IsSound && TdbSession.IsTrackPiece(single.Source) && single.Source.Position != null)
            {
                var p = single.Source.Position;
                var target = Target(single, p.X, p.Y, p.Z, dx, dy, dz, follow, ref stopped);
                UpdateMoveSnapPreview(single, target);
            }
            else
                lock (Lock) { MoveSnapLines.Clear(); MoveSnapBand.Clear(); }
        }

        /// <summary>Updater thread: put the drawn objects back (drag cancelled or not moved).</summary>
        void RestoreLiveMove()
        {
            foreach (var (_, drawn, original) in LiveDrawn)
                drawn.XNAMatrix = original;
            LiveDrawn.Clear();
            lock (Lock)
                LiveOffsets.Clear();
        }

        /// <summary>Box shift of an object being dragged (under Lock), for the cyan selection box.</summary>
        bool LiveOffsetOf(EditorObject obj, out Vector3 offset)
        {
            offset = Vector3.Zero;
            return MoveDragging && LiveOffsets.TryGetValue(obj, out offset);
        }

        // NumPad only (NumLock on): the arrow keys stay camera keys (user).
        static readonly string[] NudgeKeys =
        {
            "NudgeForward", "NudgeBack", "NudgeLeft", "NudgeRight", "NudgeUp", "NudgeDown",
        };

        /// <summary>Updater thread: arrow / NumPad keys move the selected movable objects.</summary>
        void HandleNudgeKeys()
        {
            // Rotate mode: NumPad 8 2 4 6 tilt (ObjectPlacement.HandleRotateKeys); 9 / 3 still raise and lower.
            var rotating = ORE.PlaceTool.Mode == ORE.ToolMode.RotateDrag;
            if (AltDown)
            {
                HeldKey = null;
                return;
            }
            List<EditorObject> movable;
            lock (Lock)
                movable = Selected.Where(Movable).ToList();
            if (movable.Count == 0)
            {
                HeldKey = null;
                return;
            }

            var now = DateTime.UtcNow;
            string fire = null;
            bool Tilts(string key) => rotating && key != "NudgeUp" && key != "NudgeDown";
            if (HeldKey != null && Tilts(HeldKey)) HeldKey = null;
            foreach (var key in NudgeKeys.Where(k => !Tilts(k)))
                if (ORE.EditorKeys.Pressed(key))
                {
                    fire = key;
                    HeldKey = key;
                    HeldSince = now;
                    LastRepeat = now;
                    break;
                }
            if (fire == null && HeldKey != null)
            {
                if (!ORE.EditorKeys.Down(HeldKey))
                    HeldKey = null;
                else if ((now - HeldSince).TotalSeconds >= RepeatDelayS && (now - LastRepeat).TotalSeconds >= RepeatIntervalS)
                {
                    fire = HeldKey;
                    LastRepeat = now;
                }
            }
            if (fire == null)
                return;

            var step = (double)Math.Max(0.001f, ORE.EditorSettings.Current.GetFloat("defaultMoveStep", 0.25f));
            // Ctrl = fine steps. (Shift is not used: with NumLock on, Windows turns Shift+NumPad into arrow keys.)
            if (CtrlDown)
                step *= 0.1;

            // Forward = the compass direction nearest to where the camera looks (MSTS X east, Z north).
            var look = Matrix.Invert(Viewer.Camera.XnaView).Forward;
            double fx = look.X, fz = -look.Z;
            if (Math.Abs(fx) >= Math.Abs(fz)) { fx = Math.Sign(fx); fz = 0; }
            else { fz = Math.Sign(fz); fx = 0; }
            if (fx == 0 && fz == 0)
                fz = 1;
            double rx = fz, rz = -fx;   // right of forward, seen from above

            double dx = 0, dy = 0, dz = 0;
            switch (fire)
            {
                case "NudgeForward": dx = fx * step; dz = fz * step; break;
                case "NudgeBack": dx = -fx * step; dz = -fz * step; break;
                case "NudgeRight": dx = rx * step; dz = rz * step; break;
                case "NudgeLeft": dx = -rx * step; dz = -rz * step; break;
                case "NudgeUp": dy = step; break;
                case "NudgeDown": dy = -step; break;
            }
            lock (Lock)
                PendingMoves.Add(new PendingMove { Objects = movable, DX = dx, DY = dy, DZ = dz, Merge = true });
        }

        /// <summary>UI thread: apply the waiting mouse, wheel and keyboard moves.</summary>
        public void ApplyPendingMove()
        {
            ShowOrigins = LastMove != null && EditHistory.IsLast(LastMove);
            List<PendingMove> moves;
            lock (Lock)
            {
                if (PendingMoves.Count == 0)
                    return;
                moves = PendingMoves.ToList();
                PendingMoves.Clear();
            }
            foreach (var move in moves)
            {
                var asked = move.Objects.Select(Latest).ToList();
                var objects = asked.Where(o => Movable(o) && !o.IsSound).ToList();
                var sounds = asked.Where(o => Movable(o) && o.IsSound).ToList();
                if (objects.Count == 0 && sounds.Count == 0)
                    continue;
                var befores = new List<ObjectState>();
                var afters = new List<ObjectState>();
                var soundMoves = new List<(int TileX, int TileZ, uint WsUid, Vector3 Position)>();
                var stopped = 0;
                var starts = new List<(EditorObject, Matrix)>();
                var itemMoves = new List<ItemMove>();
                var movedSignals = new List<EditorObject>();
                lock (Lock)
                {
                    foreach (var obj in objects.Concat(sounds))
                    {
                        var p = obj.Source.Position;
                        starts.Add((obj, obj.XnaMatrix));
                        var target = Target(obj, p.X, p.Y, p.Z, move.DX, move.DY, move.DZ, move.FollowGround, ref stopped);
                        if (obj.IsSound && obj.Source is SoundRegionObj grabbedRegion && obj.PickedEnd >= 0 && obj.PickedEnd < grabbedRegion.Items.Count)
                        {
                            // P4: the grabbed track item of a sound region slides along its node; its marker stays.
                            PlanPickedItemSlide(obj, new Vector3(target.X - p.X, target.Y - p.Y, target.Z - p.Z), itemMoves);
                            continue;
                        }
                        if (obj.IsSound)
                        {
                            var wsUid = obj.Source is SoundSourceObj source ? source.WsUid : ((SoundRegionObj)obj.Source).WsUid;
                            soundMoves.Add((obj.TileX, obj.TileZ, wsUid, target));
                            continue;
                        }
                        var before = ObjectState.Capture(obj.Source);
                        if (SlidesNow(obj))
                        {
                            // P4: track items slide along their track node; the object keeps its offset and turns with the track.
                            if (SlideItemObject(obj, ref target, out var turn, itemMoves))
                            {
                                if (Math.Abs(turn) > 0.001f)
                                {
                                    var hpr = HeadingPitchRoll(obj);
                                    hpr.X = Wrap360(hpr.X + turn);
                                    obj.Source.Matrix3x3 = null;
                                    obj.Source.QDirection = QDirectionOf(hpr);
                                }
                                if (obj.Source is Orts.Formats.Msts.SignalObj) movedSignals.Add(obj);
                            }
                            else
                                target = new Vector3(p.X, p.Y, p.Z);
                        }
                        else if (move.Snap && objects.Count == 1 && sounds.Count == 0)
                            SnapMovedPiece(obj, ref target);
                        p.X = target.X;
                        p.Y = target.Y;
                        p.Z = target.Z;
                        befores.Add(before);
                        afters.Add(ObjectState.Capture(obj.Source));
                        Commit(obj, before);
                    }
                }
                List<WorldSoundEdits.SoundFileAction> soundActions = new List<WorldSoundEdits.SoundFileAction>();
                if (soundMoves.Count > 0)
                {
                    // Outside the selection lock: the .ws change refreshes the selection's sound objects.
                    soundActions = WorldSoundEdits.MovePositions(soundMoves, out var problems);
                    foreach (var problem in problems.Distinct())
                        Trace.TraceWarning("ORE: sound not moved: {0}", problem);
                }
                if (stopped > 0)
                    Trace.TraceWarning("ORE: {0} object(s) stopped at the edge of their tile; sounds, objects with track items, turntables and overlay track stay in theirs", stopped);
                if (objects.Count == 0 && soundActions.Count == 0 && itemMoves.Count == 0)
                    continue;

                var all = objects.Concat(sounds).ToList();
                var now = DateTime.UtcNow;
                var itemUndo = itemMoves.Count > 0 ? ApplyItemMoves(itemMoves, movedSignals) : null;
                if (itemUndo != null && objects.Count == 0 && soundActions.Count == 0)
                {
                    // Only track items moved (a sound region's item): their own Undo step.
                    EditHistory.Done(itemUndo);
                    LastMove = null;
                    ShowOrigins = false;
                    LastMoveTime = now;
                    continue;
                }
                if (objects.Count == 0 && soundActions.Count == 0)
                    continue;
                if (itemUndo != null)
                {
                    // P4: the object move and its track item moves are one Undo step (not merged with key repeats).
                    var objectPart = objects.Count > 0 ? new RaiseAction(this, objects, befores, afters, "move") : null;
                    LastMove = new MoveAction(all, objectPart, soundActions);
                    EditHistory.Done(LastMove);
                    EditHistory.Done(itemUndo);
                    EditHistory.CombineLast(2, LastMove.Description);
                    LastMove = null;
                    lock (Lock)
                    {
                        MoveOrigins.Clear();
                        MoveOrigins.AddRange(starts);
                    }
                }
                else if (move.Merge && LastMove != null && (now - LastMoveTime).TotalSeconds < 1.5 && EditHistory.IsLast(LastMove) && LastMove.Extend(all, afters, soundActions))
                {
                }
                else
                {
                    var objectPart = objects.Count > 0 ? new RaiseAction(this, objects, befores, afters, "move") : null;
                    LastMove = new MoveAction(all, objectPart, soundActions);
                    EditHistory.Done(LastMove);
                    lock (Lock)
                    {
                        MoveOrigins.Clear();
                        MoveOrigins.AddRange(starts);
                    }
                }
                ShowOrigins = true;
                LastMoveTime = now;
                CrossTileBorders(objects);
            }
        }

        /// <summary>New position (MSTS, metres in its present tile) of an object for a move. Past the border when the object can go
        /// to the next tile (CrossTileBorders takes it there), else it stops at the edge.</summary>
        Vector3 Target(EditorObject obj, float oldX, float oldY, float oldZ, double moveX, double moveY, double moveZ, bool followGround, ref int stopped)
        {
            var newX = (float)(oldX + moveX);
            var newZ = (float)(oldZ + moveZ);
            if (TileBorder.Outside(newX, newZ) && StaysInTile(obj) != null)
            {
                stopped++;
                newX = MathHelper.Clamp(newX, -1024f, 1024f);
                newZ = MathHelper.Clamp(newZ, -1024f, 1024f);
            }
            var newY = oldY + (float)moveY;
            if (followGround)
            {
                var oldGround = GroundAtWorld(obj.TileX, obj.TileZ, oldX, oldZ);
                var newGround = GroundAtWorld(obj.TileX, obj.TileZ, newX, newZ);
                if (!float.IsNaN(oldGround) && !float.IsNaN(newGround))
                    newY += newGround - oldGround;
            }
            return new Vector3((float)Math.Round(newX, 3), (float)Math.Round(newY, 3), (float)Math.Round(newZ, 3));
        }

        /// <summary>One Undo step for a move: the .w objects (RaiseAction) and the .ws files that changed.</summary>
        sealed class MoveAction : IEditAction
        {
            readonly List<EditorObject> Objects;
            readonly RaiseAction ObjectPart;
            readonly List<WorldSoundEdits.SoundFileAction> SoundParts;

            public MoveAction(List<EditorObject> objects, RaiseAction objectPart, List<WorldSoundEdits.SoundFileAction> soundParts)
            {
                Objects = objects;
                ObjectPart = objectPart;
                SoundParts = soundParts;
            }

            public string Description => Objects.Count == 1 ? "move " + Objects[0].Kind + " " + Objects[0].Source.UID : "move " + Objects.Count + " objects";

            /// <summary>Join a following key press / wheel turn on the same objects. False when it can't be joined.</summary>
            public bool Extend(List<EditorObject> objects, List<ObjectState> afters, List<WorldSoundEdits.SoundFileAction> soundActions)
            {
                if (objects.Count != Objects.Count || objects.Where((o, i) => !ReferenceEquals(o, Objects[i])).Any())
                    return false;
                if ((ObjectPart == null) != (afters.Count == 0))
                    return false;
                if (soundActions.Any(later => !SoundParts.Any(part => part.TileX == later.TileX && part.TileZ == later.TileZ)))
                    return false;
                ObjectPart?.Extend(afters);
                foreach (var later in soundActions)
                    SoundParts.First(part => part.TileX == later.TileX && part.TileZ == later.TileZ).Merge(later);
                return true;
            }

            public void Undo()
            {
                ObjectPart?.Undo();
                foreach (var part in SoundParts)
                    part.Undo();
            }

            public void Redo()
            {
                ObjectPart?.Redo();
                foreach (var part in SoundParts)
                    part.Redo();
            }
        }

        /// <summary>Updater thread, under Lock: white outlines where the moved boxes started.</summary>
        void PrepareMovePreview(RenderFrame frame)
        {
            if (MoveDragging && MoveSnapLines.Count >= 2)
            {
                var identity = Matrix.Identity;
                if (MoveSnapBand.Count >= 3)
                    frame.AddPrimitive(BoxMaterial, new TrianglePrimitive(MoveSnapBand.ToArray()), RenderPrimitiveGroup.World, ref identity);
                frame.AddPrimitive(BoxMaterial, new LinePrimitive(MoveSnapLines.ToArray()), RenderPrimitiveGroup.World, ref identity);
            }
            if (!(MoveDragging || ShowOrigins) || MoveOrigins.Count == 0)
                return;
            var camera = Viewer.Camera;
            foreach (var (obj, start) in MoveOrigins)
            {
                if (!obj.BoxReady || obj.Deleted || !Selected.Contains(obj))
                    continue;
                var matrix = start;
                matrix.M41 += (obj.TileX - camera.TileX) * 2048;
                matrix.M43 -= (obj.TileZ - camera.TileZ) * 2048;
                frame.AddPrimitive(BoxMaterial, new LinePrimitive(BoxLines(obj.Box, MovePreviewColor)), RenderPrimitiveGroup.World, ref matrix);
            }
        }

        static readonly Color MovePreviewColor = Color.White;
    }
}
