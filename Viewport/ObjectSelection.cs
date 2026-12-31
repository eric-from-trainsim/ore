// ORE - Other Route Editor
// File: Viewport/ObjectSelection.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-15 22:16 UTC  Created. Selecting world (.w) objects in the viewport: left click picks the nearest object
//                         under the pointer (ray against each object's box from its .sd ESD_Bounding_Box, else the
//                         shape's points, forests from their area), Shift+click adds/removes, left-drag selects every
//                         object whose centre is inside the rectangle. Selected objects get a cyan box.
//                         Objects are read straight from the route's .w files (3 x 3 tiles round the camera), so the
//                         selection carries the full .w entry and is independent of what the renderer has loaded.
//   2026-12-15 22:34 UTC  Exact picking: objects whose box the ray enters are tested against their shape's triangles
//                         (highest detail level, part matrices applied), so large boxes no longer win. Clicking the
//                         same spot again (camera not moved) steps to the next object under the pointer.
//   2026-12-15 22:56 UTC  The box of a shape object is measured from its triangles (the .sd box can be smaller than
//                         the shape, which made parts of big objects unselectable); .sd box only when unreadable.
//                         The quick ray test uses each object's own reach once its box is known.
//   2026-12-15 23:18 UTC  Recently selected list (objects picked in the viewport); SelectOnly() reselects one.
//   2026-12-15 23:19 UTC  List length is the General setting numRecentItems (Recent items), oldest dropped first.
//   2026-12-15 23:17 UTC  Renamed: ORE = Other Route Editor.
//   2026-12-16 01:12 UTC  ApplyEdit(): changes an object's file name, position, rotation and static flags, updates its
//                         placement and box and records the edit (WorldEdits) so the 3D view is rebuilt. Tiles read
//                         again keep unsaved edits. Edited objects are marked * in lists.
//   2026-12-16 01:24 UTC  RefreshEditedMarks() after File > Save; clicks on the menu bar (TopMarginPixels) are ignored.
//                         TrackObj StaticFlags read as hex (WorldEdits.FixTrackObjFlags).
//   2026-12-16 01:28 UTC  Edits go into the Undo/Redo history (EditHistory); SetState() puts an object back.
//   2026-12-16 01:38 UTC  DeleteSelected() / SetDeleted() (undoable). TrackObj and DyntrackObj are locked: no edits or
//                         deletes until the TDB can be recalculated (IsTrackLocked).
//   2026-12-16 01:41 UTC  Right click without dragging: selects the object under the pointer (keeps the selection when
//                         it is already selected) and asks for the context menu (ContextMenuRequested).
//   2026-12-16 02:04 UTC  Mouse wheel raises / lowers the selected objects 0.1 m per notch (track pieces excluded);
//                         a run of wheel turns is one Undo step.
//   2026-12-16 02:38 UTC  RevertToSaved(): object back to its .w state (undoable).
//   2026-12-16 03:36 UTC  Right click always makes a fresh pick (no stepping through objects under the pointer), and
//                         clicks are ignored while the object menu is open and for 0.3 s after it closes (user report:
//                         choosing a signal aspect moved the focus off the signal).
//   2026-12-16 21:18 UTC  ApplyEdit() also takes a car spawner's frequency, average speed and car list. Car spawners get a bigger
//                         pick box (3 m wide, 3 m tall) round their anchor, drawn by TrackItemMarkers. ObjectsInTile() for
//                         other viewport code.
//   2026-12-16 22:40 UTC  The purple markers at a car spawner's two road items can be clicked too: they select the
//                         spawner and PickedEnd says which end was clicked (shown in the status line and Properties).
//   2026-12-16 23:27 UTC  Sound sources from the tile's world sound file (WORLD\w-*.ws) are selectable (SoundSourceObj,
//                         pick box = the 15 m yellow post) so Properties (F6) shows them. Read-only for now: ORE has no
//                         .ws writer yet, so they can't be edited, moved or deleted.
//   2026-12-16 23:30 UTC  Sound objects now come from WorldSoundEdits (ORE's own .ws reader/writer): sound sources can
//                         be changed, deleted and added (Edit window, Del, right-click > Add sound source here), sound
//                         regions (SoundRegionObj) are selectable at their marker and at each of their track items,
//                         read-only. RefreshSoundObjects() brings a tile's objects up to date after an edit or undo.
//                         ContextGround: the ground point under the last right click (for Add sound source here).
//   2026-12-17 00:07 UTC  ApplyEdit() also takes forest values (texture, scale range, area, population, tree size); a
//                         forest's pick box is rebuilt after every change, as its area may have changed.
//   2026-12-17 00:21 UTC  Partial class: forest drag handles live in ForestHandles.cs. A left press on a handle of the
//                         selected forest starts a handle drag instead of a click or rectangle selection.
//   2026-12-17 00:38 UTC  Partial class: moving the selection with the mouse and keys lives in ObjectMove.cs. A left
//                         press on an already selected object arms a move drag (a press without dragging is still a
//                         click); arrow / NumPad keys move the selection; the drag preview is drawn in PrepareFrame.
//   2026-12-17 00:49 UTC  Mouse wheel raise / lower goes through ObjectMove (ApplyPendingMove), so sound sources and
//                         sound regions are raised / lowered too.
//   2026-12-17 00:58 UTC  The cyan box of an object being dragged moves with it (white outline at the start: ObjectMove).
//   2026-12-17 01:14 UTC  ClearSelection() for Esc (user: Esc should unselect).
//   2026-12-17 04:55 UTC  Esc clears everything selected (user): also a move or forest-handle drag in progress (object put
//                          back), the white start outlines, a clicked car-spawner / sound-region end, the click-cycling
//                          list and the pick text. RequestClearSelection() lets the tool windows (Edit, Position,
//                          Warnings) pass Esc on; it is done on the updater thread at the start of HandleUserInput.
//   2026-12-17 20:36 UTC  IsTrackLocked follows the TDB status (TdbSession.IsLocked): a track piece out of the TDB / RDB,
//                         or waiting for a Z toggle, can be moved, rotated and deleted.
//   2026-12-17 22:28 UTC  P2: placement tools hook in (HandlePlaceInput before forest handles and clicks, ghost boxes in
//                         PrepareFrame); Esc first ends Place / Auto-place / Rotate drag mode. ReadShapeTriangles is
//                         public and static (thumbnails read shapes in the background).

//   2026-12-18 14:08 UTC  P3: dynamic track is selectable: its box follows its sections (2.5 m each side of the centre line).
//   2026-12-18 19:59 UTC  Move gizmo (MoveGizmo.cs) drawn at the selection and tried first on a left press; Esc drops the selected
//                         spike first while a spike path runs.
//   2026-12-19 19:42 UTC  P4: deleting an item object also deletes its TrItems (EmptyItem placeholders), one Undo step.
//   2026-12-20 00:54 UTC  P4: PrepareFrame draws the Track items window highlights (ItemHighlights.cs).
//   2026-12-20 13:32 UTC  ApplyEdit (F2 typed position, Paste position): a track item object's items follow along the track
//                         (FollowItems), one Undo step with the object change.
//   2026-12-20 13:51 UTC  PickAll: a signal's start marker (its first item in the editor .tdb) can be clicked: PickedEnd 0; clicking
//                         the shape sets PickedEnd -1. Status line names the marker.
//   2026-12-20 14:18 UTC  P4 sound regions: MarkerPositions (item places from ORE's track database when known); Delete skips
//                         sound regions here (the caller deletes them with their track items).
//   2026-12-20 18:56 UTC  RightClickAt remembers the click ray (Create dynamic switch).
//   2026-12-21 16:47 UTC  P5: PrepareFrame draws the terrain brush, previews and wireframe (TerrainInput.cs).
//   2026-12-22 17:48 UTC  In terrain mode a right click on bare ground keeps the selection (for Paint along).
//   2026-12-22 17:58 UTC  Consist on track (ConsistInput.cs): updated every frame; Esc cancels placing it.
//   2026-12-22 19:58 UTC  ApplyEdit: other .w fields (WorldFields).
//   2026-12-23 02:03 UTC  Item flags can be clicked (ItemFlagTool.cs).
//   2026-12-23 18:49 UTC  User: color and width of the box round selected objects come from Settings > Viewport.
//   2026-12-24 21:49 UTC  A typed or pasted position past the tile's border takes the object to that tile (TileMove.cs).
//   2026-12-24 22:42 UTC  A dynamic switch's shape that is not saved yet is read from the temp folder.
//   2026-12-26 00:44 UTC  User: roads can be deleted directly, their RDB lines stay (LinesKept).
//   2026-12-26 01:53 UTC  User: a wheel turn goes to the selected movable objects or to the camera, never some notches to each.
//   2026-12-26 02:17 UTC  User: deleting a road removes its RDB lines too, in the same undo step.
//   2026-12-26 15:45 UTC  User: overlapping track shaded salmon (OverlapShade.cs).
//   2026-12-27 02:34 UTC  OutlineMaterial: the edges of the spike path ribbon, seen through the ground.
//   2026-12-29 12:36 UTC  .gltf / .glb objects can be selected with the mouse: their triangles are read by GltfTriangles (a tester's report).
//   2026-12-29 19:07 UTC  Hidden objects (HiddenObjects.cs) are not picked, by click or rectangle.
//   2026-12-29 22:46 UTC  User: a click on track that is not in the TDB adds it (ReaddClicked, setting trackReaddOnSelect).
//   2026-12-30 20:50 UTC  User: a finding of Check TDB is shown in yellow (FoundHighlight.cs).
//   2026-12-30 21:05 UTC  ApplyFields: other .w fields of an object, track in the TDB / RDB too.
//   2026-12-30 21:08 UTC  User: a changed StaticDetailLevel is the detail level in Open Rails too (SetFields).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ORE.TrackDb;
using Orts.Formats.Msts;
using Orts.Parsers.Msts;
using MstsWorldFile = Orts.Formats.Msts.WorldFile;
using XnaBox = Microsoft.Xna.Framework.BoundingBox;

namespace Orts.Viewer3D
{
    /// <summary>One object of a .w file, with where it is and the box used for picking.</summary>
    public class EditorObject
    {
        public WorldObject Source;
        public string WorldFilePath;
        public int TileX, TileZ;
        /// <summary>Object placement in XNA coordinates relative to its own tile (as Open Rails' scenery).</summary>
        public Matrix XnaMatrix;
        /// <summary>Full path of the shape file, or null (forests, dynamic track, transfers...).</summary>
        public string ShapePath;
        public bool ShapeExists;
        /// <summary>The .sd file's shape block, or null when there is no .sd file.</summary>
        public ShapeDescriptorFile.SDShape ShapeDescriptor;
        /// <summary>Box in the object's own (XNA) coordinates; valid once BoxReady.</summary>
        public XnaBox Box;
        public string BoxSource = "";
        public bool BoxReady;
        /// <summary>Deleted in this session (Edit > Delete); not pickable, not drawn.</summary>
        public volatile bool Deleted;
        /// <summary>The object that took its place in the next tile's .w file (TileMove.cs), or null.</summary>
        public EditorObject MovedTo;
        /// <summary>Track pieces in the TDB / RDB are locked (user: TDB status is the lock); out of it, or waiting for a
        /// Z toggle, they can be moved, rotated and deleted (TdbSession.IsLocked). Also true for sound objects, which
        /// have their own edit path.</summary>
        public bool IsTrackLocked => IsSound || ((Source is TrackObj || Source is DyntrackObj) && TdbSession.IsLocked(this));
        /// <summary>From the tile's world sound file (.ws): edited through WorldSoundEdits, not WorldEdits.</summary>
        public bool IsSound => Source is SoundSourceObj || Source is SoundRegionObj;
        /// <summary>Car spawners: the road item end last clicked (0 or 1), or -1 when the anchor box was clicked.</summary>
        public volatile int PickedEnd = -1;
        /// <summary>Has unsaved edits.</summary>
        public bool Edited => Source != null && (IsSound
            ? WorldSoundEdits.IsEdited(TileX, TileZ, Source.UID - SoundSourceObj.UidBase)
            : WorldEdits.IsEdited(TileX, TileZ, Source.UID));

        public string WorldFileName { get { return Path.GetFileName(WorldFilePath); } }
        public string Kind { get { return Source.GetType().Name; } }

        public override string ToString()
        {
            var name = string.IsNullOrEmpty(Source.FileName) ? "" : "  " + Source.FileName;
            if (Source is SoundSourceObj sound)
                return string.Format("{0}SoundSource {1}{2}", Edited ? "*" : "", sound.Number, name);
            if (Source is SoundRegionObj region)
                return string.Format("SoundRegion {0}  type {1}", region.Number, region.TrackType);
            return string.Format("{0}{1} {2}{3}", Edited ? "*" : "", Kind, Source.UID, name);
        }

        /// <summary>Placement relative to the camera's tile.</summary>
        public Matrix MatrixRelativeTo(int tileX, int tileZ)
        {
            var m = XnaMatrix;
            m.M41 += (TileX - tileX) * 2048;
            m.M43 -= (TileZ - tileZ) * 2048;
            return m;
        }
    }

    /// <summary>A sound source from a tile's world sound file (.ws), shown in the selection like a .w object.</summary>
    public class SoundSourceObj : WorldObject
    {
        /// <summary>Base for UiD: keeps sound sources apart from the .w objects of the same tile.</summary>
        public const uint UidBase = 0x80000000;
        /// <summary>The .ws file.</summary>
        public string WorldSoundFile;
        /// <summary>Position in the .ws file's list of sound sources, from 1.</summary>
        public int Number;
        /// <summary>UiD in the .ws file.</summary>
        public uint WsUid;
        /// <summary>The .sms files it plays.</summary>
        public List<string> SoundFiles = new List<string>();
        /// <summary>Where each .sms file was found (route SOUND folder, then the base SOUND folder), or "missing".</summary>
        public List<string> SoundFilePaths = new List<string>();
    }

    /// <summary>A sound region from a tile's world sound file (.ws): a marker and its track database items.</summary>
    public class SoundRegionObj : WorldObject
    {
        public string WorldSoundFile;
        /// <summary>Position in the .ws file's list of sound regions, from 1.</summary>
        public int Number;
        /// <summary>UiD in the .ws file.</summary>
        public uint WsUid;
        /// <summary>Index in the route's ttype.dat.</summary>
        public int TrackType = -1;
        /// <summary>SoundregionRoty (radians).</summary>
        public float RotY;
        /// <summary>TrItemId ( database id ): 0 = track database (.tdb), 1 = road database.</summary>
        public List<(int Database, int Id)> Items = new List<(int, int)>();
    }

    /// <summary>The editor's object selection: picking, the selected list and the highlight boxes.</summary>
    public partial class ObjectSelection
    {
        static readonly Color RectangleColor = Color.White;
        const int DragThresholdPixels = 4;
        /// <summary>Objects whose centre is further than this from the pick ray are not looked at closely.</summary>
        const float CoarseRadiusM = 250f;

        readonly Viewer Viewer;
        readonly TrackLines.LineMaterial BoxMaterial;
        readonly BoundaryGrid.WideLineMaterial SelectedMaterial;
        readonly TrackLines.LineMaterial RectangleMaterial;
        readonly BoundaryGrid.WideLineMaterial OutlineMaterial;
        readonly Dictionary<(int, int), List<EditorObject>> Tiles = new Dictionary<(int, int), List<EditorObject>>();
        readonly Dictionary<string, XnaBox?> ShapePointBoxes = new Dictionary<string, XnaBox?>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Lock for Selected (read by the properties window on the UI thread).</summary>
        public readonly object Lock = new object();
        public readonly List<EditorObject> Selected = new List<EditorObject>();
        /// <summary>Goes up on every selection change.</summary>
        public volatile int Version;
        /// <summary>The object clicked last (shown in detail by the properties window).</summary>
        public EditorObject Focus;
        /// <summary>Objects picked in the viewport, most recent first (under Lock).</summary>
        public readonly List<EditorObject> Recent = new List<EditorObject>();
        /// <summary>Length of the recently selected list: Settings > General > Recent items (numRecentItems).</summary>
        static int RecentMax { get { return Math.Max(1, ORE.EditorSettings.Current.GetInt("numRecentItems", 15)); } }

        void RememberRecent(EditorObject obj)
        {
            if (obj == null)
                return;
            Recent.Remove(obj);
            Recent.Insert(0, obj);
            if (Recent.Count > RecentMax)
                Recent.RemoveRange(RecentMax, Recent.Count - RecentMax);
        }

        /// <summary>Make this object the whole selection (e.g. from the recently selected list).</summary>
        public void SelectOnly(EditorObject obj)
        {
            lock (Lock)
            {
                Selected.Clear();
                FlagFocus = null;
                if (obj != null)
                    Selected.Add(obj);
                Focus = obj;
                RememberRecent(obj);
                Version++;
            }
        }

        /// <summary>Esc pressed in a tool window (UI thread): cleared on the updater thread in HandleUserInput.</summary>
        volatile bool ClearRequested;

        /// <summary>UI thread (tool windows): clear everything selected at the next update.</summary>
        public void RequestClearSelection()
        {
            ClearRequested = true;
        }

        /// <summary>Esc (updater thread): clear everything selected, including drags in progress, the white start
        /// outlines and clicked ends. Returns false when there was nothing to clear.</summary>
        public bool ClearSelection()
        {
            ClearRequested = false;
            var cleared = false;

            // Esc first drops "click a track to place the consist".
            if (ORE.ConsistTool.PlaceArmed)
            {
                ORE.ConsistTool.PlaceArmed = false;
                ORE.ConsistTool.Say("Placing cancelled.");
                return true;
            }

            // While a spike path runs, Esc first drops the selected spike.
            if (ORE.SpikeTool.Running && DeselectSpike())
                return true;

            // Esc first ends Place / Auto-place / Rotate drag mode.
            if (ORE.PlaceTool.Mode != ORE.ToolMode.Select)
            {
                ORE.PlaceTool.Mode = ORE.ToolMode.Select;
                RotateDragging = false;
                lock (Lock) { GhostValid = false; GhostTrail.Clear(); }
                ORE.PlaceTool.NotifyChanged();
                return true;
            }

            // A move drag in progress: put the drawn objects back, nothing is applied.
            if (MoveArmed || MoveDragging)
            {
                MoveArmed = false;
                MoveDragging = false;
                RestoreLiveMove();
                MoveObjects = null;
                cleared = true;
            }
            // A forest handle drag in progress: dropped, nothing is applied.
            if (HandleDragging)
            {
                HandleDragging = false;
                HandleTarget = null;
                cleared = true;
            }
            // Rectangle selection in progress.
            if (MouseDown || Dragging)
            {
                MouseDown = false;
                Dragging = false;
                cleared = true;
            }

            lock (Lock)
            {
                foreach (var obj in Selected)
                    obj.PickedEnd = -1;
                if (Selected.Count > 0 || Focus != null || FlagFocus != null)
                    cleared = true;
                FlagFocus = null;
                if (MoveOrigins.Count > 0)
                    cleared = true;
                Selected.Clear();
                Focus = null;
                MoveOffsetX = 0;
                MoveOffsetZ = 0;
                LiveOffsets.Clear();
                MoveOrigins.Clear();
                LastHits = new List<EditorObject>();
                LastClickX = int.MinValue;
                PickInfo = "";
                Version++;
            }
            return cleared;
        }

        /// <summary>Triangles (XNA object coordinates, 3 per triangle) of each shape, or null when unreadable.</summary>
        readonly Dictionary<string, Vector3[]> ShapeTriangles = new Dictionary<string, Vector3[]>(StringComparer.OrdinalIgnoreCase);

        // Click again at the same spot (camera unchanged) to step through everything under the pointer.
        List<EditorObject> LastHits = new List<EditorObject>();
        int LastHitIndex;
        int LastClickX = int.MinValue, LastClickY;
        Matrix LastClickView;
        const int SameSpotPixels = 4;

        /// <summary>"object 2 of 5 under the pointer" after a click, for the properties window.</summary>
        public volatile string PickInfo = "";

        bool MouseDown;
        int DownX, DownY;
        bool Dragging;
        int DragX, DragY;

        public ObjectSelection(Viewer viewer)
        {
            Viewer = viewer;
            WorldSoundEdits.RoutePath = viewer.Simulator.RoutePath;
            WorldSoundEdits.RefreshTile = RefreshSoundObjects;
            ShowOverlaps = ORE.EditorSettings.Current.GetBool("showOverlapTrack", false);
            BoxMaterial = new TrackLines.LineMaterial(viewer);
            SelectedMaterial = new BoundaryGrid.WideLineMaterial(viewer, "selection");
            RectangleMaterial = new TrackLines.LineMaterial(viewer, true);
            OutlineMaterial = new BoundaryGrid.WideLineMaterial(viewer, "spike path outline", true) { Width = 3 };
        }

        /// <summary>Left mouse button: click, Shift+click and drag-rectangle selection (updater thread).</summary>
        // Right click (no drag) = context menu; right drag stays camera rotation.
        bool RightDown, RightMoved;
        int RightX, RightY;
        /// <summary>Set on the updater thread after a right click; the render/UI thread shows the menu and clears it.</summary>
        public volatile bool ContextMenuRequested;
        public volatile int ContextMenuX, ContextMenuY;

        /// <summary>True while the object menu is open; clicks on the menu must not reach the 3D view.</summary>
        public static volatile bool MenuOpen;
        /// <summary>UTC ticks until which mouse clicks are ignored (just after the object menu closes).</summary>
        public static long IgnoreClicksUntil;

        public void HandleUserInput()
        {
            if (ClearRequested)
                ClearSelection();
            UpdateConsist();
            if (MenuOpen || DateTime.UtcNow.Ticks < System.Threading.Interlocked.Read(ref IgnoreClicksUntil))
            {
                // A click on the menu (or the one that closed it) is not a pick.
                MouseDown = false;
                Dragging = false;
                RightDown = false;
                return;
            }
            if (UserInput.IsMouseRightButtonPressed && InsideView(UserInput.MouseX, UserInput.MouseY))
            {
                RightDown = true;
                RightMoved = false;
                RightX = UserInput.MouseX;
                RightY = UserInput.MouseY;
            }
            if (RightDown && UserInput.IsMouseRightButtonDown && (Math.Abs(UserInput.MouseX - RightX) > DragThresholdPixels || Math.Abs(UserInput.MouseY - RightY) > DragThresholdPixels))
                RightMoved = true;
            if (RightDown && !UserInput.IsMouseRightButtonDown)
            {
                RightDown = false;
                if (!RightMoved)
                {
                    try
                    {
                        RightClickAt(RightX, RightY);
                    }
                    catch (Exception error)
                    {
                        Trace.TraceWarning("ORE selection failed: {0}", error.Message);
                    }
                    ContextMenuX = RightX;
                    ContextMenuY = RightY;
                    ContextMenuRequested = true;
                }
            }

            // P2 placement tools (ObjectPlacement.cs): Place / Auto-place clicks, rotate keys and Rotate drag.
            try
            {
                if (HandlePlaceInput())
                    return;
            }
            catch (Exception error)
            {
                Trace.TraceWarning("ORE place failed: {0}", error.Message);
            }

            // Forest handles (ForestHandles.cs) come before clicks and rectangle selection.
            if (HandleDragging)
            {
                try
                {
                    if (UserInput.IsMouseLeftButtonDown)
                        UpdateHandleDrag(UserInput.MouseX, UserInput.MouseY);
                    else
                        EndHandleDrag();
                }
                catch (Exception error)
                {
                    HandleDragging = false;
                    Trace.TraceWarning("ORE forest handle failed: {0}", error.Message);
                }
                return;
            }
            if (UserInput.IsMouseLeftButtonPressed && InsideView(UserInput.MouseX, UserInput.MouseY))
            {
                try
                {
                    if (TryBeginHandleDrag(UserInput.MouseX, UserInput.MouseY))
                        return;
                }
                catch (Exception error)
                {
                    HandleDragging = false;
                    Trace.TraceWarning("ORE forest handle failed: {0}", error.Message);
                }
            }

            // Moving the selection (ObjectMove.cs): keys, then a drag that started on a selected object.
            try
            {
                HandleNudgeKeys();
            }
            catch (Exception error)
            {
                HeldKey = null;
                Trace.TraceWarning("ORE move failed: {0}", error.Message);
            }
            try
            {
                UpdateSelectionHover();
            }
            catch (Exception error)
            {
                GizmoHot = GizmoNone;
                Trace.TraceWarning("ORE gizmo: {0}", error.Message);
            }
            if (MoveArmed)
            {
                try
                {
                    UpdateMoveDrag();
                }
                catch (Exception error)
                {
                    MoveArmed = false;
                    RestoreLiveMove();
                    MoveDragging = false;
                    Trace.TraceWarning("ORE move failed: {0}", error.Message);
                }
                return;
            }
            if (UserInput.IsMouseLeftButtonPressed && InsideView(UserInput.MouseX, UserInput.MouseY))
            {
                DownX = DragX = UserInput.MouseX;
                DownY = DragY = UserInput.MouseY;
                try
                {
                    if (TryArmGizmo(UserInput.MouseX, UserInput.MouseY))
                        return;
                    if (TryArmMove(UserInput.MouseX, UserInput.MouseY))
                        return;
                }
                catch (Exception error)
                {
                    MoveArmed = false;
                    Trace.TraceWarning("ORE move failed: {0}", error.Message);
                }
            }

            var shift = UserInput.IsKeyDown(Microsoft.Xna.Framework.Input.Keys.LeftShift) || UserInput.IsKeyDown(Microsoft.Xna.Framework.Input.Keys.RightShift);
            if (UserInput.IsMouseLeftButtonPressed && InsideView(UserInput.MouseX, UserInput.MouseY))
            {
                MouseDown = true;
                Dragging = false;
                DownX = DragX = UserInput.MouseX;
                DownY = DragY = UserInput.MouseY;
            }
            if (MouseDown && UserInput.IsMouseLeftButtonDown)
            {
                DragX = UserInput.MouseX;
                DragY = UserInput.MouseY;
                if (Math.Abs(DragX - DownX) > DragThresholdPixels || Math.Abs(DragY - DownY) > DragThresholdPixels)
                    Dragging = true;
            }
            if (MouseDown && !UserInput.IsMouseLeftButtonDown)
            {
                MouseDown = false;
                try
                {
                    if (Dragging)
                        SelectRectangle(Math.Min(DownX, DragX), Math.Min(DownY, DragY), Math.Max(DownX, DragX), Math.Max(DownY, DragY), shift);
                    else
                    {
                        SelectAt(DownX, DownY, shift);
                        ReaddClicked();
                    }
                }
                catch (Exception error)
                {
                    Trace.TraceWarning("ORE selection failed: {0}", error.Message);
                }
                Dragging = false;
            }
        }

        /// <summary>Height of the menu bar over the top of the 3D view; clicks there are not picks.</summary>
        public static volatile int TopMarginPixels;

        static bool InsideView(int x, int y)
        {
            var viewport = Viewer.DefaultViewport;
            return x >= 0 && y >= TopMarginPixels && x < viewport.Width && y < viewport.Height;
        }

        /// <summary>Update the * marks after a save (saved objects have no unsaved edits any more).</summary>
        public void RefreshEditedMarks()
        {
            // Edited is worked out from WorldEdits; the lists only need redrawing.
            Version++;
        }

        /// <summary>Right click: select the object under the pointer unless it is already part of the selection.</summary>
        /// <summary>Ground point under the last right click (tile, metres in the tile, MSTS coordinates), or null.</summary>
        public volatile object ContextGroundBox;
        public ORTS.Common.WorldLocation? ContextGround => ContextGroundBox as ORTS.Common.WorldLocation?;

        /// <summary>Where the ray first goes below the terrain (1 m steps, then halved), up to 3 km.</summary>
        ORTS.Common.WorldLocation? GroundUnder(Vector3 near, Vector3 far)
        {
            var camera = Viewer.Camera;
            var direction = Vector3.Normalize(far - near);
            ORTS.Common.WorldLocation At(float distance)
            {
                var p = near + direction * distance;
                var location = new ORTS.Common.WorldLocation(camera.TileX, camera.TileZ, p.X, p.Y, -p.Z);
                location.Normalize();
                return location;
            }
            bool Below(float distance)
            {
                var location = At(distance);
                return location.Location.Y <= Viewer.Tiles.GetElevation(location);
            }
            float previous = 0;
            for (float d = 1; d <= 3000; d += d < 200 ? 1 : 4)
            {
                if (Below(d))
                {
                    float low = previous, high = d;
                    for (var i = 0; i < 12; i++)
                    {
                        var mid = (low + high) / 2;
                        if (Below(mid)) high = mid; else low = mid;
                    }
                    var ground = At(high);
                    ground.Location.Y = Viewer.Tiles.GetElevation(ground);
                    return ground;
                }
                previous = d;
            }
            return null;
        }

        void RightClickAt(int x, int y)
        {
            var camera = Viewer.Camera;
            var near = Viewer.DefaultViewport.Unproject(new Vector3(x, y, 0f), camera.XnaProjection, camera.XnaView, Matrix.Identity);
            var far = Viewer.DefaultViewport.Unproject(new Vector3(x, y, 1f), camera.XnaProjection, camera.XnaView, Matrix.Identity);
            RememberContextRay(near, far);   // Create dynamic switch takes the right-clicked point on the track // EXPERIMENTAL-SPIKESWITCH
            try
            {
                ContextGroundBox = GroundUnder(near, far);
            }
            catch (Exception)
            {
                ContextGroundBox = null;
            }
            var hits = PickAll(near, far);
            lock (Lock)
            {
                var already = hits.FirstOrDefault(h => Selected.Contains(h));
                if (already != null)
                {
                    Focus = already;
                    Version++;
                    return;
                }
            }
            // Terrain mode: a right click on bare ground keeps the selection (Paint along selected object).
            if (ORE.TerrainSession.Active && hits.Count == 0) return;
            // A right click never steps on to the next object under the pointer: always a fresh pick.
            LastClickX = int.MinValue;
            SelectAt(x, y, false);
        }

        /// <summary>After a left click that selected something: track that is not in the track database goes in, as with Z
        /// (Settings > Track > Re-add to TDB on TrackObj Select). Track lying exactly on other track stays out.</summary>
        void ReaddClicked()
        {
            if (!ORE.EditorSettings.Current.GetBool("trackReaddOnSelect", true)) return;
            EditorObject hit;
            lock (Lock) hit = Focus;
            if (hit == null || hit.Deleted || !LastHits.Contains(hit) || !TdbSession.CanReadd(hit)) return;
            var near = new List<ORE.TrackDb.TrackPiece>();
            foreach (var obj in ObjectsAround(hit.TileX, hit.TileZ))
                if (obj != hit && !obj.Deleted && TdbSession.PieceOf(obj) is ORE.TrackDb.TrackPiece piece) near.Add(piece);
            var message = TdbSession.Readd(hit, near, out var added);
            if (message == null) return;
            if (ORE.DebugLog.On) ORE.DebugLog.Write("tdb", "clicked " + hit.Source.UID + " in " + hit.TileX + " " + hit.TileZ + ": " + message);
            Viewer.Simulator.Confirmer?.Message(added ? Orts.Simulation.ConfirmLevel.Information : Orts.Simulation.ConfirmLevel.Warning, message);
        }

        void SelectAt(int x, int y, bool add)
        {
            var camera = Viewer.Camera;
            var near = Viewer.DefaultViewport.Unproject(new Vector3(x, y, 0f), camera.XnaProjection, camera.XnaView, Matrix.Identity);
            var far = Viewer.DefaultViewport.Unproject(new Vector3(x, y, 1f), camera.XnaProjection, camera.XnaView, Matrix.Identity);
            var camera2 = camera; // (camera unchanged = same view matrix)
            EditorObject hit;
            var flagBefore = FlagFocus;
            ItemFlag flag = null;
            // Clicking a selected item flag again goes on to what stands behind it.
            if (!add && flagBefore != null && LastHits.Count > 0 && Math.Abs(x - LastClickX) <= SameSpotPixels && Math.Abs(y - LastClickY) <= SameSpotPixels && camera2.XnaView == LastClickView)
            {
                LastHitIndex = 0;
                hit = LastHits[0];
            }
            else if (!add && LastHits.Count > 1 && Math.Abs(x - LastClickX) <= SameSpotPixels && Math.Abs(y - LastClickY) <= SameSpotPixels && camera2.XnaView == LastClickView)
            {
                LastHitIndex = (LastHitIndex + 1) % LastHits.Count;
                hit = LastHits[LastHitIndex];
            }
            else
            {
                LastHits = PickAll(near, far);
                LastHitIndex = 0;
                hit = LastHits.Count > 0 ? LastHits[0] : null;
                flag = add ? null : FlagUnder(near, far);
                if (flag != null)
                {
                    var owner = OwnerOf(flag);
                    hit = owner;
                    if (owner != null)
                    {
                        LastHits.Remove(owner);
                        LastHits.Insert(0, owner);
                    }
                }
            }
            FlagFocus = flag != null && hit == null ? flag : null;
            LastClickX = x;
            LastClickY = y;
            LastClickView = camera2.XnaView;
            PickInfo = LastHits.Count == 0 ? "nothing under the pointer"
                : LastHits.Count == 1 ? "1 object under the pointer"
                : string.Format("object {0} of {1} under the pointer (click the same spot again for the next)", LastHitIndex + 1, LastHits.Count);
            if (flag != null)
                PickInfo = ItemFlags.KindName(flag.Kind).ToLowerInvariant() + " " + flag.Label + (hit != null ? ": its object is selected" + (IsHidden(hit) ? " (hidden)" : "") : ": Properties shows it, Delete takes it out of the track database");
            if (hit != null && hit.Source is CarSpawnerObj clicked && hit.PickedEnd >= 0)
                PickInfo += string.Format(" - car spawner end {0} (road item {1})", hit.PickedEnd + 1, clicked.getTrItemID(hit.PickedEnd));
            if (hit != null && hit.Source is SignalObj && hit.PickedEnd == 0)
                PickInfo += " - signal start marker (drag to slide it along the track; the signal shape follows)";
            if (hit != null && hit.Source is SoundRegionObj clickedRegion && hit.PickedEnd >= 0 && hit.PickedEnd < clickedRegion.Items.Count)
                PickInfo += string.Format(" - sound region item {0} (track item {1})", hit.PickedEnd + 1, clickedRegion.Items[hit.PickedEnd].Id);
            lock (Lock)
            {
                if (!add)
                    Selected.Clear();
                if (hit != null)
                {
                    if (add && Selected.Contains(hit))
                        Selected.Remove(hit);
                    else if (!Selected.Contains(hit))
                        Selected.Add(hit);
                }
                Focus = hit != null && Selected.Contains(hit) ? hit : Selected.Count > 0 ? Selected[Selected.Count - 1] : null;
                if (hit != null && Selected.Contains(hit))
                    RememberRecent(hit);
                Version++;
            }
        }

        void SelectRectangle(int left, int top, int right, int bottom, bool add)
        {
            var camera = Viewer.Camera;
            var viewport = Viewer.DefaultViewport;
            var found = new List<EditorObject>();
            var maxDistanceSq = Viewer.Settings.ViewingDistance * Viewer.Settings.ViewingDistance;
            foreach (var obj in ObjectsAround(camera.TileX, camera.TileZ))
            {
                if (IsHidden(obj)) continue;
                var centre = obj.MatrixRelativeTo(camera.TileX, camera.TileZ).Translation;
                if ((centre - camera.XnaLocation(camera.CameraWorldLocation)).LengthSquared() > maxDistanceSq)
                    continue;
                var screen = viewport.Project(centre, camera.XnaProjection, camera.XnaView, Matrix.Identity);
                if (screen.Z > 0 && screen.Z < 1 && screen.X >= left && screen.X <= right && screen.Y >= top && screen.Y <= bottom)
                    found.Add(obj);
            }
            FlagFocus = null;
            lock (Lock)
            {
                if (!add)
                    Selected.Clear();
                foreach (var obj in found)
                    if (!Selected.Contains(obj))
                        Selected.Add(obj);
                for (var i = found.Count - 1; i >= 0 && i >= found.Count - RecentMax; i--)
                    RememberRecent(found[i]);
                Focus = Selected.Count > 0 ? Selected[Selected.Count - 1] : null;
                Version++;
            }
        }

        /// <summary>Clear the selection.</summary>
        public void Clear()
        {
            lock (Lock)
            {
                Selected.Clear();
                Focus = null;
                FlagFocus = null;
                Version++;
            }
        }

        /// <summary>Make one of the selected objects the one shown in detail.</summary>
        public void SetFocus(EditorObject obj)
        {
            lock (Lock)
            {
                if (obj == null || Selected.Contains(obj))
                {
                    Focus = obj;
                    Version++;
                }
            }
        }

        /// <summary>
        /// Everything under the pointer, best first: objects whose shape triangles the ray hits (nearest first), then
        /// objects without triangles (forests, markers) whose box it enters, then objects whose box holds the camera.
        /// </summary>
        List<EditorObject> PickAll(Vector3 near, Vector3 far)
        {
            var camera = Viewer.Camera;
            var direction = Vector3.Normalize(far - near);
            var length = (far - near).Length();
            var exact = new List<(float, EditorObject)>();
            var boxOnly = new List<(float, EditorObject)>();
            var inside = new List<(float, EditorObject)>();

            foreach (var obj in ObjectsAround(camera.TileX, camera.TileZ))
            {
                if (IsHidden(obj)) continue;
                var matrix = obj.MatrixRelativeTo(camera.TileX, camera.TileZ);
                // Car spawners: the markers at their road items (often far from the anchor) can be clicked too.
                float? endDistance = null;
                if (obj.Source is CarSpawnerObj || obj.Source is SoundRegionObj)
                {
                    obj.PickedEnd = -1;
                    var end = ItemMarkerHit(obj.Source, camera.TileX, camera.TileZ, near, direction, length, out endDistance);
                    if (end >= 0)
                    {
                        EnsureBox(obj);
                        var anchorRay = new Ray(Vector3.Transform(near, Matrix.Invert(matrix)), Vector3.Normalize(Vector3.TransformNormal(direction, Matrix.Invert(matrix))));
                        var anchorDistance = obj.BoxReady ? anchorRay.Intersects(obj.Box) : null;
                        if (!anchorDistance.HasValue || anchorDistance.Value > endDistance.Value)
                        {
                            obj.PickedEnd = end;
                            boxOnly.Add((endDistance.Value, obj));
                            continue;
                        }
                    }
                }
                if (obj.Source is SignalObj)
                {
                    // The signal's start marker (its TrItem on the track) can be grabbed on its own.
                    obj.PickedEnd = -1;
                    if (SignalMarkerPose(obj, out var marker))
                    {
                        var c = new Vector3(marker.P.X + (marker.TileX - camera.TileX) * 2048, marker.P.Y, -(marker.P.Z + (marker.TileZ - camera.TileZ) * 2048));
                        var markerBox = new XnaBox(c + new Vector3(-SignalMarkerHalfM, -0.2f, -SignalMarkerHalfM), c + new Vector3(SignalMarkerHalfM, SignalMarkerTopM, SignalMarkerHalfM));
                        var markerHit = new Ray(near, direction).Intersects(markerBox);
                        if (markerHit.HasValue && markerHit.Value <= length)
                        {
                            obj.PickedEnd = 0;
                            boxOnly.Add((markerHit.Value, obj));
                            continue;
                        }
                    }
                }
                var centre = matrix.Translation;
                // Quick test: the ray must pass within the object's reach (its box once known, else 250 m).
                var reach = obj.BoxReady ? Math.Max(obj.Box.Min.Length(), obj.Box.Max.Length()) : CoarseRadiusM;
                var along = Vector3.Dot(centre - near, direction);
                if (along < -reach || along > length + reach)
                    continue;
                if ((near + direction * along - centre).LengthSquared() > reach * reach)
                    continue;

                EnsureBox(obj);
                if (!obj.BoxReady)
                    continue;

                var inverse = Matrix.Invert(matrix);
                var localRay = new Ray(Vector3.Transform(near, inverse), Vector3.Normalize(Vector3.TransformNormal(direction, inverse)));
                var containsCamera = obj.Box.Contains(localRay.Position) == ContainmentType.Contains;
                var boxDistance = containsCamera ? 0f : localRay.Intersects(obj.Box);
                if (!boxDistance.HasValue || boxDistance.Value > length)
                    continue;

                var triangles = obj.ShapeExists ? GetShapeTriangles(obj.ShapePath) : null;
                if (triangles != null && triangles.Length >= 3)
                {
                    var hit = NearestTriangleHit(localRay, triangles);
                    if (hit.HasValue && hit.Value <= length)
                        exact.Add((hit.Value, obj));
                    continue; // box entered but no triangle hit: the pointer is beside the object
                }

                if (containsCamera)
                {
                    var size = obj.Box.Max - obj.Box.Min;
                    inside.Add((size.X * size.Y * size.Z, obj));
                }
                else
                    boxOnly.Add((boxDistance.Value, obj));
            }

            NearestShapeHit = exact.Count > 0 ? exact.Min(h => h.Item1) : float.MaxValue;
            var result = new List<EditorObject>();
            result.AddRange(exact.OrderBy(h => h.Item1).Select(h => h.Item2));
            result.AddRange(boxOnly.OrderBy(h => h.Item1).Select(h => h.Item2));
            result.AddRange(inside.OrderBy(h => h.Item1).Select(h => h.Item2));
            return result;
        }

        /// <summary>Half width and height range of the clickable box round a car spawner end marker (drawn 1 to 2.2 m up).</summary>
        const float SignalMarkerHalfM = 1.0f;
        const float SignalMarkerTopM = 1.0f;
        const float SpawnerEndHalfWidthM = 1.0f;
        const float SpawnerEndTopM = 3.0f;

        /// <summary>The track items whose markers can be clicked: a car spawner's two road items, a sound region's
        /// track database items (null where an item is missing).</summary>
        public List<TrItem> MarkerItems(WorldObject source)
        {
            var result = new List<TrItem>();
            if (source is CarSpawnerObj spawner)
            {
                var items = Viewer.Simulator.RDB?.RoadTrackDB?.TrItemTable;
                for (var end = 0; end < 2; end++)
                {
                    var id = spawner.getTrItemID(end);
                    result.Add(items != null && id >= 0 && id < items.Length ? items[id] : null);
                }
            }
            else if (source is SoundRegionObj region)
            {
                var track = Viewer.Simulator.TDB?.TrackDB?.TrItemTable;
                var road = Viewer.Simulator.RDB?.RoadTrackDB?.TrItemTable;
                foreach (var (database, id) in region.Items)
                {
                    var items = database == 0 ? track : road;
                    result.Add(items != null && id >= 0 && id < items.Length ? items[id] : null);
                }
            }
            return result;
        }

        /// <summary>Where an object's track item markers are (as MarkerItems): sound region items from ORE's own copy of the
        /// .tdb / .rdb when it is loaded (moves show before Ctrl+S), else from what Open Rails read.</summary>
        public List<ORE.TrackDb.TrackPose?> MarkerPositions(WorldObject source)
        {
            var items = MarkerItems(source);
            var result = new List<ORE.TrackDb.TrackPose?>();
            for (var i = 0; i < items.Count; i++)
            {
                ORE.TrackDb.TrackPose? pose = null;
                if (source is SoundRegionObj region && i < region.Items.Count && TdbSession.Ready && TdbSession.Catalog != null)
                {
                    try
                    {
                        var (db, id) = region.Items[i];
                        var model = ModelOf(db);
                        if (model != null && id >= 0 && id < model.Items.Count && model.Items[id] != null)
                        {
                            var node = ORE.TrackDb.TdbItems.NodeOf(model, id);
                            if (node != null)
                                pose = new ORE.TrackDb.NodePath(node, TdbSession.Catalog).At(ORE.TrackDb.TdbModel.ItemDistance(model.Items[id]));
                        }
                    }
                    catch (Exception) { pose = null; }
                }
                if (pose == null && items[i] != null)
                    pose = new ORE.TrackDb.TrackPose(items[i].TileX, items[i].TileZ, new Vector3(items[i].X, items[i].Y, items[i].Z), 0, 0, 0);
                result.Add(pose);
            }
            return result;
        }

        /// <summary>Which of an object's track item markers the ray hits first (index in MarkerItems), or -1.</summary>
        int ItemMarkerHit(WorldObject source, int cameraTileX, int cameraTileZ, Vector3 near, Vector3 direction, float length, out float? distance)
        {
            distance = null;
            var markers = MarkerPositions(source);
            var ray = new Ray(near, direction);
            var result = -1;
            for (var end = 0; end < markers.Count; end++)
            {
                if (markers[end] == null)
                    continue;
                var item = markers[end].Value;
                var centre = new Vector3(item.P.X + (item.TileX - cameraTileX) * 2048, item.P.Y, -(item.P.Z + (item.TileZ - cameraTileZ) * 2048));
                var box = new XnaBox(centre + new Vector3(-SpawnerEndHalfWidthM, 0, -SpawnerEndHalfWidthM), centre + new Vector3(SpawnerEndHalfWidthM, SpawnerEndTopM, SpawnerEndHalfWidthM));
                var hit = ray.Intersects(box);
                if (hit.HasValue && hit.Value <= length && (!distance.HasValue || hit.Value < distance.Value))
                {
                    distance = hit.Value;
                    result = end;
                }
            }
            return result;
        }

        /// <summary>Distance along the ray to the nearest triangle it passes through (both sides count).</summary>
        static float? NearestTriangleHit(Ray ray, Vector3[] triangles)
        {
            float? best = null;
            for (var i = 0; i + 2 < triangles.Length; i += 3)
            {
                // Moller-Trumbore.
                var a = triangles[i];
                var edge1 = triangles[i + 1] - a;
                var edge2 = triangles[i + 2] - a;
                var p = Vector3.Cross(ray.Direction, edge2);
                var det = Vector3.Dot(edge1, p);
                if (det > -1e-7f && det < 1e-7f)
                    continue;
                var inv = 1f / det;
                var t0 = ray.Position - a;
                var u = Vector3.Dot(t0, p) * inv;
                if (u < 0 || u > 1)
                    continue;
                var q = Vector3.Cross(t0, edge1);
                var v = Vector3.Dot(ray.Direction, q) * inv;
                if (v < 0 || u + v > 1)
                    continue;
                var t = Vector3.Dot(edge2, q) * inv;
                if (t > 0 && (!best.HasValue || t < best.Value))
                    best = t;
            }
            return best;
        }

        /// <summary>
        /// The triangles of a shape's most detailed level in the object's XNA coordinates, with each part's matrix
        /// chain applied as Open Rails does (vtx_state matrix, then its parents in the level's hierarchy).
        /// </summary>
        Vector3[] GetShapeTriangles(string shapePath)
        {
            if (ShapeTriangles.TryGetValue(shapePath, out var cached))
                return cached;
            var result = ReadShapeTriangles(shapePath);
            ShapeTriangles[shapePath] = result;
            return result;
        }

        /// <summary>The triangles of a shape file, read now (no cache; any thread).</summary>
        public static Vector3[] ReadShapeTriangles(string shapePath)
        {
            Vector3[] result = null;
            try
            {
                if (GltfTriangles.Is(shapePath)) return GltfTriangles.Read(shapePath);
                var shape = new ShapeFile(shapePath, true).shape;
                var level = shape?.lod_controls?.FirstOrDefault()?.distance_levels?.FirstOrDefault();
                if (shape?.points != null && level?.sub_objects != null)
                {
                    var hierarchy = level.distance_level_header?.hierarchy ?? new int[0];
                    var matrices = shape.matrices?.Select(XnaMatrixFromMsts).ToArray() ?? new Matrix[0];
                    var list = new List<Vector3>();
                    foreach (var subObject in level.sub_objects)
                    {
                        if (subObject.vertices == null || subObject.primitives == null)
                            continue;
                        foreach (var primitive in subObject.primitives)
                        {
                            var indices = primitive.indexed_trilist?.vertex_idxs;
                            if (indices == null)
                                continue;
                            var partMatrix = Matrix.Identity;
                            var primState = primitive.prim_state_idx >= 0 && primitive.prim_state_idx < shape.prim_states.Count ? shape.prim_states[primitive.prim_state_idx] : null;
                            if (primState != null && primState.ivtx_state >= 0 && primState.ivtx_state < shape.vtx_states.Count)
                            {
                                var hi = shape.vtx_states[primState.ivtx_state].imatrix;
                                while (hi >= 0 && hi < hierarchy.Length && hi < matrices.Length && hierarchy[hi] != -1)
                                {
                                    partMatrix *= matrices[hi];
                                    hi = hierarchy[hi];
                                }
                            }
                            foreach (var index in indices)
                            {
                                foreach (var vertexIndex in new[] { index.a, index.b, index.c })
                                {
                                    var vertex = vertexIndex >= 0 && vertexIndex < subObject.vertices.Count ? subObject.vertices[vertexIndex] : null;
                                    var point = vertex != null && vertex.ipoint >= 0 && vertex.ipoint < shape.points.Count ? shape.points[vertex.ipoint] : default;
                                    list.Add(Vector3.Transform(new Vector3(point.X, point.Y, -point.Z), partMatrix));
                                }
                            }
                        }
                    }
                    result = list.ToArray();
                }
            }
            catch (Exception error)
            {
                Trace.TraceWarning("ORE selection: cannot read the triangles of {0}: {1}", shapePath, error.Message);
            }
            return result;
        }

        /// <summary>Open Rails' shape matrix conversion (Shapes.cs XNAMatrixFromMSTS).</summary>
        internal static Matrix XnaMatrixFromMsts(matrix m)
        {
            var x = Matrix.Identity;
            x.M11 = m.AX; x.M12 = m.AY; x.M13 = -m.AZ;
            x.M21 = m.BX; x.M22 = m.BY; x.M23 = -m.BZ;
            x.M31 = -m.CX; x.M32 = -m.CY; x.M33 = m.CZ;
            x.M41 = m.DX; x.M42 = m.DY; x.M43 = -m.DZ;
            return x;
        }

        /// <summary>The (not deleted) objects of one tile's .w file, as a copy; read once and cached.</summary>
        public List<EditorObject> ObjectsInTile(int tileX, int tileZ)
        {
            lock (Lock)
                return GetTile(tileX, tileZ).Where(o => !o.Deleted).ToList();
        }

        IEnumerable<EditorObject> ObjectsAround(int tileX, int tileZ)
        {
            for (var x = tileX - 1; x <= tileX + 1; x++)
                for (var z = tileZ - 1; z <= tileZ + 1; z++)
                    foreach (var obj in GetTile(x, z))
                        if (!obj.Deleted)
                            yield return obj;
        }

        /// <summary>The objects of one tile's .w file, read once.</summary>
        List<EditorObject> GetTile(int tileX, int tileZ)
        {
            if (Tiles.TryGetValue((tileX, tileZ), out var list))
                return list;
            list = new List<EditorObject>();
            Tiles.Add((tileX, tileZ), list);
            AddSoundSources(list, tileX, tileZ);

            var fileName = string.Format(System.Globalization.CultureInfo.InvariantCulture, "w{0:+000000;-000000}{1:+000000;-000000}.w", tileX, tileZ);
            var path = Path.Combine(Viewer.Simulator.RoutePath, "WORLD", fileName);
            if (!File.Exists(path))
                return list;
            MstsWorldFile worldFile;
            try
            {
                worldFile = new MstsWorldFile(path);
            }
            catch (Exception error)
            {
                Trace.TraceWarning("ORE selection: cannot read {0}: {1}", path, error.Message);
                return list;
            }
            if (worldFile.Tr_Worldfile == null)
                return list;

            // TrackObj flags as hex (as in the file), then unsaved edits made earlier in this session.
            WorldEdits.FixTrackObjFlags(worldFile);
            WorldEdits.Apply(tileX, tileZ, worldFile);

            foreach (var worldObject in worldFile.Tr_Worldfile)
            {
                if (worldObject.Position == null)
                    continue;
                var obj = new EditorObject { Source = worldObject, WorldFilePath = path, TileX = tileX, TileZ = tileZ };
                obj.XnaMatrix = PlacementMatrix(worldObject);
                SetShapePath(obj);
                list.Add(obj);
            }
            return list;
        }

        /// <summary>The tile's world sound sources and regions (WORLD\w-*.ws) as selectable objects.</summary>
        void AddSoundSources(List<EditorObject> list, int tileX, int tileZ)
        {
            var sounds = WorldSoundEdits.ReadObjects(tileX, tileZ, out var problem);
            foreach (var sound in sounds)
                list.Add(SoundEditorObject(sound.Object, tileX, tileZ));
            if (problem != null)
                Trace.TraceWarning("ORE selection: {0} can't be edited: {1}", WorldSoundEdits.PathFor(Viewer.Simulator.RoutePath, tileX, tileZ), problem);
        }

        static EditorObject SoundEditorObject(WorldObject sound, int tileX, int tileZ)
        {
            return new EditorObject
            {
                Source = sound,
                WorldFilePath = (sound as SoundSourceObj)?.WorldSoundFile ?? (sound as SoundRegionObj)?.WorldSoundFile,
                TileX = tileX,
                TileZ = tileZ,
                XnaMatrix = Matrix.CreateTranslation(sound.Position.X, sound.Position.Y, -sound.Position.Z),
            };
        }

        /// <summary>Bring a tile's sound objects up to date with WorldSoundEdits (after an edit, undo or redo): changed
        /// ones keep their EditorObject (so they stay selected), deleted ones are marked Deleted, new ones are added.</summary>
        public void RefreshSoundObjects(int tileX, int tileZ)
        {
            var fresh = WorldSoundEdits.ReadObjects(tileX, tileZ, out _);
            lock (Lock)
            {
                if (!Tiles.TryGetValue((tileX, tileZ), out var list))
                    return;
                var updated = new List<EditorObject>(list);
                var matched = new HashSet<uint>();
                foreach (var obj in list.Where(o => o.IsSound))
                {
                    var match = fresh.FirstOrDefault(f => f.Object.UID == obj.Source.UID && f.Object.GetType() == obj.Source.GetType());
                    if (match == null)
                    {
                        obj.Deleted = true;
                        Selected.Remove(obj);
                        if (Focus == obj)
                            Focus = Selected.LastOrDefault();
                        continue;
                    }
                    matched.Add(match.Object.UID);
                    obj.Source = match.Object;
                    obj.XnaMatrix = Matrix.CreateTranslation(match.Object.Position.X, match.Object.Position.Y, -match.Object.Position.Z);
                    obj.Deleted = false;
                }
                foreach (var sound in fresh.Where(f => !matched.Contains(f.Object.UID)))
                    updated.Add(SoundEditorObject(sound.Object, tileX, tileZ));
                Tiles[(tileX, tileZ)] = updated;
                Version++;
            }
        }

        /// <summary>The editor object of a sound source by its .ws UiD (after Add sound source here).</summary>
        public EditorObject FindSoundSource(int tileX, int tileZ, uint wsUid)
        {
            lock (Lock)
                return GetTile(tileX, tileZ).FirstOrDefault(o => !o.Deleted && o.Source is SoundSourceObj s && s.WsUid == wsUid);
        }

        /// <summary>Object placement in XNA coordinates relative to its tile, as Open Rails' scenery loader does it.</summary>
        static Matrix PlacementMatrix(WorldObject worldObject)
        {
            var position = new Vector3(worldObject.Position.X, worldObject.Position.Y, -worldObject.Position.Z);
            if (worldObject.Matrix3x3 != null)
            {
                var m = worldObject.Matrix3x3;
                var matrix = Matrix.Identity;
                matrix.M11 = m.AX; matrix.M12 = m.AY; matrix.M13 = -m.AZ;
                matrix.M21 = m.BX; matrix.M22 = m.BY; matrix.M23 = -m.BZ;
                matrix.M31 = -m.CX; matrix.M32 = -m.CY; matrix.M33 = m.CZ;
                return matrix * Matrix.CreateTranslation(position);
            }
            if (worldObject.QDirection != null)
            {
                var q = worldObject.QDirection;
                return Matrix.CreateFromQuaternion(new Quaternion(q.A, q.B, -q.C, q.D)) * Matrix.CreateTranslation(position);
            }
            return Matrix.CreateTranslation(position);
        }

        /// <summary>Where the object's shape lives: same rule as Open Rails' scenery loader.</summary>
        void SetShapePath(EditorObject obj)
        {
            var worldObject = obj.Source;
            obj.ShapePath = null;
            obj.ShapeExists = false;
            var global = worldObject is TrackObj || worldObject is HazardObj || (worldObject.StaticFlags & (uint)StaticFlag.Global) != 0;
            var notShape = worldObject is TransferObj || worldObject is HazardObj || worldObject is ForestObj || worldObject is DyntrackObj || worldObject is SoundSourceObj || worldObject is SoundRegionObj;
            if (notShape || string.IsNullOrEmpty(worldObject.FileName))
                return;
            try
            {
                obj.ShapePath = Path.GetFullPath(global
                    ? Path.Combine(Viewer.Simulator.BasePath, "Global", "Shapes", worldObject.FileName)
                    : Path.Combine(Viewer.Simulator.RoutePath, "Shapes", worldObject.FileName));
                obj.ShapePath = SpikeSwitchShapes.Locate(obj.ShapePath); // EXPERIMENTAL-SPIKESWITCH
                obj.ShapeExists = File.Exists(obj.ShapePath);
            }
            catch (Exception)
            {
                obj.ShapePath = null;
            }
        }

        /// <summary>
        /// Change an object (on the UI thread). Rotation is heading (compass degrees, clockwise), pitch and roll in degrees;
        /// pass null to leave the rotation as it is. The 3D view is rebuilt for the object's tile.
        /// </summary>
        public void ApplyEdit(EditorObject obj, string fileName, Vector3 position, Vector3? headingPitchRollDeg, uint staticFlags,
            (float Frequency, float AverageSpeed, string ListName)? carSpawner = null, ForestValues forest = null, Dictionary<string, string> fields = null)
        {
            if (obj?.Source == null || obj.Source.Position == null || obj.IsTrackLocked || obj.Deleted)
                return;
            ObjectState before, after;
            var oldPosition = new Vector3(obj.Source.Position.X, obj.Source.Position.Y, obj.Source.Position.Z);
            lock (Lock)
            {
                var w = obj.Source;
                before = ObjectState.Capture(w);
                w.FileName = fileName;
                w.StaticFlags = staticFlags;
                w.Position.X = position.X;
                w.Position.Y = position.Y;
                w.Position.Z = position.Z;
                if (headingPitchRollDeg.HasValue)
                {
                    var r = headingPitchRollDeg.Value * (float)(Math.PI / 180);
                    // XNA yaw turns anticlockwise seen from above; the compass heading turns clockwise.
                    var q = Quaternion.CreateFromYawPitchRoll(-r.X, r.Y, r.Z);
                    w.Matrix3x3 = null;
                    w.QDirection = new STFQDirectionItem(new TWorldDirection(q.X, q.Y, -q.Z, q.W));
                }
                if (carSpawner.HasValue && w is CarSpawnerObj spawner)
                {
                    spawner.CarFrequency = carSpawner.Value.Frequency;
                    spawner.CarAvSpeed = carSpawner.Value.AverageSpeed;
                    spawner.ListName = string.IsNullOrWhiteSpace(carSpawner.Value.ListName) ? null : carSpawner.Value.ListName.Trim();
                }
                if (forest != null && w is ForestObj forestObj)
                    forest.ApplyTo(forestObj);
                if (fields != null) SetFields(w, fields);
                after = ObjectState.Capture(w);
                if (after.SameAs(before))
                    return;
                Commit(obj, before);
            }
            EditHistory.Done(new ObjectEditAction(this, obj, before, after));
            if (SlidesWithObject(obj) && Vector3.DistanceSquared(oldPosition, position) > 1e-6f)
            {
                // P4: its track items slide along the centre line with it (one Undo step).
                var itemUndo = FollowItems(obj, oldPosition);
                if (itemUndo != null)
                {
                    EditHistory.Done(itemUndo);
                    EditHistory.CombineLast(2, "edit " + obj.Source.FileName);
                }
            }
            if (Vector3.DistanceSquared(oldPosition, position) > 1e-6f) CrossTileBorders(new[] { obj });
        }

        /// <summary>The edited fields; a changed StaticDetailLevel is the level in Open Rails too (Save moves the object to that Tr_Watermark).</summary>
        static void SetFields(WorldObject w, Dictionary<string, string> fields)
        {
            const string name = "StaticDetailLevel";
            string old = null;
            WorldFields.Of(w)?.TryGetValue(name, out old);
            WorldFields.Set(w, fields);
            if (fields.TryGetValue(name, out var now) && now != old && int.TryParse(now, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out var level))
                w.StaticDetailLevel = Math.Min(level, WorldFileCleaner.TopLevel);
        }

        /// <summary>Change only the other .w fields (WorldFields) and the shape's file name of an object (null = as it is), on the UI thread. Nothing moves, so track in the TDB / RDB may too.</summary>
        public void ApplyFields(EditorObject obj, Dictionary<string, string> fields, string fileName = null)
        {
            if (obj?.Source == null || obj.IsSound || obj.Deleted) return;
            ObjectState before, after;
            lock (Lock)
            {
                before = ObjectState.Capture(obj.Source);
                if (fields != null) SetFields(obj.Source, fields);
                if (fileName != null) obj.Source.FileName = fileName;
                after = ObjectState.Capture(obj.Source);
                if (after.SameAs(before)) return;
                Commit(obj, before);
            }
            EditHistory.Done(new ObjectEditAction(this, obj, before, after));
        }

        /// <summary>Wheel notches waiting to be applied on the UI thread (120 per notch).</summary>
        float PendingWheel;
        public const float WheelStepM = 0.1f;

        /// <summary>
        /// Updater thread: when movable (non-track) objects are selected, keep the wheel turn for them and return true;
        /// the UI thread applies it with ApplyPendingWheel().
        /// </summary>
        public bool TakeWheelForSelection(float wheelChange)
        {
            lock (Lock)
            {
                if (!Selected.Any(o => Movable(o) || TdbSession.WasMovable(o)))
                    return false;
                PendingWheel += wheelChange;
                return true;
            }
        }

        /// <summary>UI thread: raise / lower the selected movable objects by the waiting wheel turns (applied by
        /// ApplyPendingMove, so sound sources and regions are raised too and a run of turns is one Undo step).</summary>
        public void ApplyPendingWheel()
        {
            lock (Lock)
            {
                var wheel = PendingWheel;
                PendingWheel = 0;
                var objects = Selected.Where(Movable).ToList();
                if (wheel == 0 || objects.Count == 0)
                    return;
                PendingMoves.Add(new PendingMove { Objects = objects, DY = wheel / 120f * WheelStepM, Merge = true });
            }
        }

        /// <summary>Delete the selected objects (not track pieces). Returns how many were deleted and how many refused.</summary>
        public (int Deleted, int Refused) DeleteSelected() => DeleteSelected(out _);

        /// <summary>roads = how many were roads whose lines go out of the road database.</summary>
        public (int Deleted, int Refused) DeleteSelected(out int roads)
        {
            roads = 0;
            var deleted = new List<EditorObject>();
            var refused = 0;
            lock (Lock)
            {
                foreach (var obj in Selected)
                {
                    if (obj.Source is SoundSourceObj || obj.Source is SoundRegionObj)
                        continue; // deleted through WorldSoundEdits by the caller
                    if (obj.IsTrackLocked)
                    {
                        if (!TdbSession.CanDeleteRoad(obj)) { refused++; continue; }
                        if (!obj.Deleted) roads++;
                    }
                    if (!obj.Deleted)
                        deleted.Add(obj);
                }
            }
            if (deleted.Count > 0)
            {
                var steps = 1;
                // First, while the roads can still be read.
                var linesUndo = TdbSession.TakeRoadsOut(deleted);
                if (linesUndo != null) { EditHistory.Done(linesUndo); steps++; }
                SetDeleted(deleted, true);
                EditHistory.Done(new DeleteAction(this, deleted));
                // P4: the track database items of deleted item objects become placeholders (ids kept), same Undo step.
                var itemUndo = DeleteItemsOf(deleted);
                if (itemUndo != null) { EditHistory.Done(itemUndo); steps++; }
                if (steps > 1) EditHistory.CombineLast(steps, "delete " + deleted.Count + " object(s)" + (itemUndo != null ? " with track items" : ""));
            }
            return (deleted.Count, refused);
        }

        /// <summary>Delete or bring back objects (Delete, Undo, Redo).</summary>
        public void SetDeleted(List<EditorObject> objects, bool deleted)
        {
            lock (Lock)
            {
                foreach (var obj in objects)
                {
                    var before = ObjectState.Capture(obj.Source);
                    before.Deleted = obj.Deleted;
                    obj.Deleted = deleted;
                    WorldEdits.Record(obj.TileX, obj.TileZ, obj.Source, before, deleted);
                    if (deleted)
                    {
                        Selected.Remove(obj);
                        Recent.Remove(obj);
                        if (Focus == obj)
                            Focus = null;
                    }
                }
                if (!deleted)
                {
                    // Show what came back.
                    Selected.Clear();
                    Selected.AddRange(objects);
                    Focus = objects.LastOrDefault();
                }
                Version++;
            }
        }

        /// <summary>Put an object back as it is in the .w file (Edit window Revert); undoable. False when it had no unsaved edits.</summary>
        public bool RevertToSaved(EditorObject obj)
        {
            if (obj?.Source == null || obj.IsTrackLocked || obj.Deleted)
                return false;
            var original = WorldEdits.OriginalOf(obj.TileX, obj.TileZ, obj.Source.UID);
            if (original == null)
                return false;
            var current = ObjectState.Capture(obj.Source);
            SetState(obj, original);
            EditHistory.Done(new ObjectEditAction(this, obj, current, original));
            return true;
        }

        /// <summary>Put an object into the given state (Undo / Redo).</summary>
        public void SetState(EditorObject obj, ObjectState state)
        {
            lock (Lock)
            {
                var before = ObjectState.Capture(obj.Source);
                state.RestoreTo(obj.Source);
                Commit(obj, before);
                // Show the object that changed.
                Focus = obj;
                if (!Selected.Contains(obj))
                {
                    Selected.Clear();
                    Selected.Add(obj);
                }
            }
        }

        /// <summary>After a change to obj.Source: placement, shape, box, unsaved edit and 3D rebuild (under Lock).</summary>
        void Commit(EditorObject obj, ObjectState before)
        {
            var w = obj.Source;
            var oldShape = obj.ShapePath;
            obj.XnaMatrix = PlacementMatrix(w);
            SetShapePath(obj);
            if (!string.Equals(oldShape, obj.ShapePath, StringComparison.OrdinalIgnoreCase) || w is ForestObj)
            {
                obj.BoxReady = false;
                obj.BoxSource = "";
                obj.ShapeDescriptor = null;
            }
            WorldEdits.Record(obj.TileX, obj.TileZ, w, before);
            Version++;
        }

        /// <summary>Heading (compass degrees, clockwise from north), pitch and roll (degrees) of an object.</summary>
        public static Vector3 HeadingPitchRoll(EditorObject obj)
        {
            var m = obj.XnaMatrix;
            var yaw = Math.Atan2(m.M31, m.M33);
            var pitch = Math.Asin(MathHelper.Clamp(-m.M32, -1f, 1f));
            var roll = Math.Atan2(m.M12, m.M22);
            var heading = -yaw * 180 / Math.PI;
            if (heading < 0)
                heading += 360;
            return new Vector3((float)heading, (float)(pitch * 180 / Math.PI), (float)(roll * 180 / Math.PI));
        }

        /// <summary>Work out the object's box the first time it is needed.</summary>
        void EnsureBox(EditorObject obj)
        {
            if (obj.BoxReady || obj.BoxSource == "none")
                return;

            if (obj.Source is ForestObj forest && forest.forestArea != null)
            {
                var height = forest.treeSize != null ? forest.treeSize.Height : 10f;
                obj.Box = new XnaBox(new Vector3(-forest.forestArea.X / 2, 0, -forest.forestArea.Z / 2), new Vector3(forest.forestArea.X / 2, height, forest.forestArea.Z / 2));
                obj.BoxSource = "forest area";
                obj.BoxReady = true;
                return;
            }

            if (obj.ShapeExists)
            {
                obj.ShapeDescriptor = ReadShapeDescriptor(obj.ShapePath + "d");
                var triangleBox = TrianglesBox(obj.ShapePath);
                if (triangleBox.HasValue)
                {
                    obj.Box = triangleBox.Value;
                    obj.BoxSource = "shape triangles (most detailed level)";
                    obj.BoxReady = true;
                    return;
                }
                var sdBox = obj.ShapeDescriptor?.ESD_Bounding_Box;
                if (sdBox?.Min != null && sdBox.Max != null && (sdBox.Max.X > sdBox.Min.X || sdBox.Max.Y > sdBox.Min.Y || sdBox.Max.Z > sdBox.Min.Z))
                {
                    obj.Box = MstsBox(sdBox.Min.X, sdBox.Min.Y, sdBox.Min.Z, sdBox.Max.X, sdBox.Max.Y, sdBox.Max.Z);
                    obj.BoxSource = ".sd ESD_Bounding_Box";
                    obj.BoxReady = true;
                    return;
                }
                var shapeBox = ShapePointsBox(obj.ShapePath);
                if (shapeBox.HasValue)
                {
                    obj.Box = shapeBox.Value;
                    obj.BoxSource = "shape points";
                    obj.BoxReady = true;
                    return;
                }
            }

            if (obj.Source is DyntrackObj dyn)
            {
                // P3: the box round its centre line (the object's own frame: start at the origin heading +Z).
                var box = DynTrackBox(dyn);
                if (box.HasValue)
                {
                    obj.Box = box.Value;
                    obj.BoxSource = "dynamic track sections";
                    obj.BoxReady = true;
                }
                else
                    obj.BoxSource = "none";
                return;
            }

            if (obj.Source is SoundSourceObj)
            {
                // Matches the 15 m yellow post TrackItemMarkers draws (a little wider, so it is easy to click).
                obj.Box = new XnaBox(new Vector3(-0.6f, 0, -0.6f), new Vector3(0.6f, 15, 0.6f));
                obj.BoxSource = "sound source post";
                obj.BoxReady = true;
                return;
            }

            if (obj.Source is SoundRegionObj)
            {
                // Matches the sound region marker box TrackItemMarkers draws.
                obj.Box = new XnaBox(new Vector3(-1, 0, -1), new Vector3(1, 2, 1));
                obj.BoxSource = "sound region marker";
                obj.BoxReady = true;
                return;
            }

            if (obj.Source is CarSpawnerObj)
            {
                // Matches the purple anchor TrackItemMarkers draws at the car spawner's position.
                obj.Box = new XnaBox(new Vector3(-1.5f, 0, -1.5f), new Vector3(1.5f, 3, 1.5f));
                obj.BoxSource = "car spawner anchor";
                obj.BoxReady = true;
                return;
            }

            // No shape to measure: a 2 m marker box so the object can still be selected.
            obj.Box = new XnaBox(new Vector3(-1, 0, -1), new Vector3(1, 2, 1));
            obj.BoxSource = "marker (no shape size)";
            obj.BoxReady = true;
        }

        /// <summary>Box round a shape's triangles (cached with the triangles), or null.</summary>
        readonly Dictionary<string, XnaBox?> TriangleBoxes = new Dictionary<string, XnaBox?>(StringComparer.OrdinalIgnoreCase);

        XnaBox? TrianglesBox(string shapePath)
        {
            if (TriangleBoxes.TryGetValue(shapePath, out var cached))
                return cached;
            var triangles = GetShapeTriangles(shapePath);
            XnaBox? box = triangles != null && triangles.Length >= 3 ? XnaBox.CreateFromPoints(triangles) : (XnaBox?)null;
            TriangleBoxes[shapePath] = box;
            return box;
        }

        /// <summary>MSTS shape box (Z forward) to the XNA box (Z backward) the placement matrix expects.</summary>
        /// <summary>Box of a dynamic track in its own frame (MSTS: starts at the origin heading +Z), null when it has no sections.</summary>
        static XnaBox? DynTrackBox(DyntrackObj dyn)
        {
            if (dyn.trackSections == null) return null;
            var at = new ORE.TrackDb.TrackPose(0, 0, Vector3.Zero, 0, 0, 0);
            var points = new List<Vector3> { Vector3.Zero };
            foreach (var s in dyn.trackSections)
            {
                if (s.UiD >= 1000000 || s.param1 == 0) continue;
                var geom = s.isCurved != 0
                    ? new ORE.TrackDb.SectionGeom { Radius = s.param2, AngleDegrees = MathHelper.ToDegrees(s.param1) }
                    : new ORE.TrackDb.SectionGeom { StraightLength = s.param1 };
                var length = geom.Length;
                var steps = geom.IsCurve ? Math.Max(1, (int)Math.Ceiling(length / 5)) : 1;
                for (var i = 1; i <= steps; i++)
                    points.Add(ORE.TrackDb.TrackGeometry.Advance(at, geom, length * i / steps).P);
                at = ORE.TrackDb.TrackGeometry.Advance(at, geom);
            }
            if (points.Count < 2) return null;
            const float half = 2.5f;
            return MstsBox(points.Min(p => p.X) - half, points.Min(p => p.Y), points.Min(p => p.Z) - half,
                points.Max(p => p.X) + half, points.Max(p => p.Y) + 1f, points.Max(p => p.Z) + half);
        }

        static XnaBox MstsBox(float minX, float minY, float minZ, float maxX, float maxY, float maxZ)
        {
            return new XnaBox(new Vector3(minX, minY, -maxZ), new Vector3(maxX, maxY, -minZ));
        }

        /// <summary>Read a .sd file without Open Rails' shared cache (which the loader thread uses at the same time).</summary>
        static ShapeDescriptorFile.SDShape ReadShapeDescriptor(string path)
        {
            if (!File.Exists(path))
                return null;
            try
            {
                ShapeDescriptorFile.SDShape shape = null;
                using (var stf = new STFReader(path, false))
                    stf.ParseFile(new[] { new STFReader.TokenProcessor("shape", () => { shape = new ShapeDescriptorFile.SDShape(stf); }) });
                return shape;
            }
            catch (Exception error)
            {
                Trace.TraceWarning("ORE selection: cannot read {0}: {1}", path, error.Message);
                return null;
            }
        }

        XnaBox? ShapePointsBox(string shapePath)
        {
            if (GltfTriangles.Is(shapePath)) return TrianglesBox(shapePath);
            if (ShapePointBoxes.TryGetValue(shapePath, out var cached))
                return cached;
            XnaBox? box = null;
            try
            {
                var shape = new ShapeFile(shapePath, true);
                var points = shape.shape?.points;
                if (points != null && points.Count > 0)
                {
                    float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
                    float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
                    foreach (var p in points)
                    {
                        minX = Math.Min(minX, p.X); minY = Math.Min(minY, p.Y); minZ = Math.Min(minZ, p.Z);
                        maxX = Math.Max(maxX, p.X); maxY = Math.Max(maxY, p.Y); maxZ = Math.Max(maxZ, p.Z);
                    }
                    box = MstsBox(minX, minY, minZ, maxX, maxY, maxZ);
                }
            }
            catch (Exception error)
            {
                Trace.TraceWarning("ORE selection: cannot read {0}: {1}", shapePath, error.Message);
            }
            ShapePointBoxes[shapePath] = box;
            return box;
        }

        /// <summary>Boxes (Settings > Viewport: color and width) round the selected objects, and the drag rectangle (updater thread).</summary>
        public void PrepareFrame(RenderFrame frame)
        {
            var camera = Viewer.Camera;
            var chosen = ORE.EditorSettings.Current.GetColor("selectedColor", System.Drawing.Color.Cyan);
            var boxColor = new Color(chosen.R, chosen.G, chosen.B);
            SelectedMaterial.Width = Math.Max(1, Math.Min(10, ORE.EditorSettings.Current.GetInt("selectedWidth", 1)));
            lock (Lock)
            {
                foreach (var obj in Selected)
                {
                    if (!obj.BoxReady)
                        continue;
                    var matrix = obj.MatrixRelativeTo(camera.TileX, camera.TileZ);
                    if (LiveOffsetOf(obj, out var offset))
                        matrix.Translation += offset;   // being dragged: the box goes with the object
                    frame.AddPrimitive(SelectedMaterial, new LinePrimitive(BoxLines(obj.Box, boxColor)), RenderPrimitiveGroup.World, ref matrix);
                }
                PrepareMovePreview(frame);
                PreparePlaceGhost(frame);
            }
            try
            {
                PrepareTerrainFrame(frame);
            }
            catch (Exception error)
            {
                Trace.TraceWarning("ORE terrain drawing: {0}", error.Message);
            }
            try
            {
                PrepareOverlaps(frame);
            }
            catch (Exception error)
            {
                Trace.TraceWarning("ORE overlapping track: {0}", error.Message);
            }
            try
            {
                PrepareFound(frame);
            }
            catch (Exception error)
            {
                Trace.TraceWarning("ORE highlight of a finding: {0}", error.Message);
            }
            try
            {
                PrepareItemHighlights(frame);
            }
            catch (Exception error)
            {
                Trace.TraceWarning("ORE item highlights: {0}", error.Message);
            }

            // The move gizmo (MoveGizmo.cs): three arrows at the selection, on top of everything.
            try
            {
                var origin = SelectionGizmoOrigin();
                if (origin.HasValue)
                {
                    var tris = new List<VertexPositionColor>();
                    AddGizmo(tris, origin.Value, MoveArmed && MoveFromGizmo ? (MoveAxis == GizmoNone ? GizmoCentre : MoveAxis) : GizmoHot);
                    DrawGizmo(frame, tris);
                }
            }
            catch (Exception error)
            {
                Trace.TraceWarning("ORE gizmo: {0}", error.Message);
            }

            try
            {
                PrepareForestHandles(frame);
            }
            catch (Exception error)
            {
                Trace.TraceWarning("ORE forest handles: {0}", error.Message);
            }

            if (MouseDown && Dragging)
            {
                // The rectangle on a plane just in front of the camera, drawn on top of everything.
                var viewport = Viewer.DefaultViewport;
                Vector3 Corner(int x, int y) => viewport.Unproject(new Vector3(x, y, 0.01f), camera.XnaProjection, camera.XnaView, Matrix.Identity);
                var a = Corner(DownX, DownY);
                var b = Corner(DragX, DownY);
                var c = Corner(DragX, DragY);
                var d = Corner(DownX, DragY);
                var lines = new[]
                {
                    new VertexPositionColor(a, RectangleColor), new VertexPositionColor(b, RectangleColor),
                    new VertexPositionColor(b, RectangleColor), new VertexPositionColor(c, RectangleColor),
                    new VertexPositionColor(c, RectangleColor), new VertexPositionColor(d, RectangleColor),
                    new VertexPositionColor(d, RectangleColor), new VertexPositionColor(a, RectangleColor),
                };
                var identity = Matrix.Identity;
                frame.AddPrimitive(RectangleMaterial, new LinePrimitive(lines), RenderPrimitiveGroup.Overlay, ref identity);
            }
        }

        static VertexPositionColor[] BoxLines(XnaBox box, Color color)
        {
            var c = box.GetCorners(); // 0-3 near face, 4-7 far face
            var edges = new[] { 0, 1, 1, 2, 2, 3, 3, 0, 4, 5, 5, 6, 6, 7, 7, 4, 0, 4, 1, 5, 2, 6, 3, 7 };
            var vertices = new VertexPositionColor[edges.Length];
            for (var i = 0; i < edges.Length; i++)
                vertices[i] = new VertexPositionColor(c[edges[i]], color);
            return vertices;
        }

        /// <summary>A few lines drawn straight from memory (no vertex buffer).</summary>
        class LinePrimitive : RenderPrimitive
        {
            readonly VertexPositionColor[] Vertices;

            public LinePrimitive(VertexPositionColor[] vertices)
            {
                Vertices = vertices;
            }

            public override void Draw(GraphicsDevice graphicsDevice)
            {
                if (Vertices.Length >= 2)
                    graphicsDevice.DrawUserPrimitives(PrimitiveType.LineList, Vertices, 0, Vertices.Length / 2);
            }
        }
    }
}
