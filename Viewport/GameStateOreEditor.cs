// ORE - Other Route Editor
// File: Viewport/GameStateOreEditor.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-15 18:10 UTC  Created. Opens a route in the Open Rails 1.6.1 viewer with no train:
//                         loads the route like explore mode (Simulator), starts the route systems
//                         without trains, and runs the viewer in editor mode.
//   2026-12-15 18:25 UTC  Each loading step is written to OreLog.txt.
//   2026-12-24 18:51 UTC  Online-only files (Dropbox, OneDrive): counted and reported at the start, .w files downloaded in the background, the signal scan leaves out missing ones (OnlineFiles).
//   2026-12-24 21:21 UTC  Items Open Rails can't find on their track node no longer stop the route from opening (LoadableItems). Save writes
//                         sections a rebuild added to the route's tsection.dat before the .tdb.
//   2026-12-24 21:24 UTC  Right-click on track: Select all track on this node, Show elevation profile (TrackProfileWindow.cs).
//   2026-12-15 18:53 UTC  Opens the floating position window with the 3D view; F2 shows/hides it.
//   2026-12-15 19:21 UTC  Position window toggle is now F5.
//   2026-12-15 19:38 UTC  Warnings window (F10), docked along the bottom of the 3D view; starts hidden.
//   2026-12-15 19:52 UTC  3D window: back at its saved place (and maximized if it was); position and size saved
//                         to ORE.ini after each move/resize; the back buffer is resized to match.
//   2026-12-15 19:56 UTC  OreRouteStart.StartLocation (launcher's Starting at); passed to the camera.
//   2026-12-15 21:01 UTC  Forces a sizable border on the 3D window (unless a fixed size is set in Settings).
//   2026-12-15 22:16 UTC  Properties window (F6) for the selected objects.
//   2026-12-15 23:17 UTC  Renamed: ORE = Other Route Editor.
//   2026-12-16 01:26 UTC  File menu on the 3D window: Save (Ctrl+S, writes edited objects to the .w files with .bak
//                         backups), Open (back to the launcher), Reopen (open the route again, unsaved changes
//                         dropped), Exit. Closing the window, Esc, Open and Exit ask to save unsaved changes.
//                         Edit menu: Undo (Ctrl+Z) and Redo (Ctrl+Y) of object edits.
//   2026-12-16 01:38 UTC  Edit > Delete (Del) deletes the selected objects; track pieces are refused.
//   2026-12-16 02:26 UTC  Signals: object menu "Signal aspect" for a selected signal (aspects its heads define), and a
//                         Signals menu (all clear / all stop, show signal arrows). Viewing aid only (SignalControl).
//   2026-12-16 03:06 UTC  Setting a signal to a non-Stop aspect sets conflicting signals through the same junctions to Stop
//                         (SignalPaths.StopConflicting); the message says how many.
//   2026-12-16 03:36 UTC  Object menu open/closed tells the selection to ignore clicks meant for the menu.
//   2026-12-16 05:10 UTC  View menu: show platforms, sidings and speed posts (TrackItemMarkers).
//   2026-12-16 05:19 UTC  View menu: Show all track items (on/off for all) and one tick per kind: platforms, sidings,
//                         speed/mile posts, level crossings, crossovers, hazards.
//   2026-12-16 05:34 UTC  View menu: Sound sources tick (yellow posts).
//   2026-12-16 05:44 UTC  Object menu: Close / Open level crossing on a LevelCr object or a track piece at a crossing.
//   2026-12-16 18:42 UTC  Tools menu: Test track database round-trip (TrackDb.TrackDatabaseFiles.RoundTripTest). Reads
//                         the route's .tdb, .rdb, .tit and .rit, writes copies to a temp folder and reports whether
//                         they come back unchanged. The route itself is not changed.
//   2026-12-16 20:49 UTC  The round-trip test runs in the background and its report, and Save's error reports, open in a
//   2026-12-22 02:51 UTC  Spike path button and menu say Apply (was Stop (build) / Stop / Apply).
//   2026-12-22 03:06 UTC  Save asks World / Terrain (both ticked by default) when both have changes; either can be left out.
//                         ReportWindow instead of a MessageBox: a MessageBox left open stopped the 3D window's threads
//                         and the Open Rails watchdog closed ORE as hung. The exit/reopen questions stay modal but go
//                         through AskModal, which gives the stopped threads extra watchdog time while they are open.
//   2026-12-16 21:24 UTC  View menu: Car spawners tick (purple road line and anchor box, TrackItemMarkers).
//   2026-12-16 22:40 UTC  Locations menu: Save current location (Ctrl+L, dated name), the saved locations (click to go
//                         there) and Position window (F5). Saved in the route's ORE-saved.mkr (SavedLocations).
//   2026-12-16 23:30 UTC  Sound sources: object menu "Add sound source here..." (pick a .sms file; placed on the ground
//                         under the right click), Delete removes selected sound sources, File > Save also writes changed
//                         world sound files (.ws, WorldSoundEdits) with backups and reloads their tiles; unsaved counts
//                         include sound edits. View menu: Sound regions tick.
//   2026-12-17 00:21 UTC  Applies finished forest handle drags (ObjectSelection.ApplyPendingHandle) on the UI thread.
//   2026-12-17 00:29 UTC  Edit > Cut / Copy / Paste (Ctrl+X / Ctrl+C / Ctrl+V; ObjectClipboard.cs): paste goes on the
//                         ground under the mouse pointer, or the middle of the 3D view when the pointer is not over it.
//   2026-12-17 00:38 UTC  Applies mouse and keyboard moves of the selection (ObjectSelection.ApplyPendingMove) on the UI thread.
//   2026-12-17 03:37 UTC  Window title "Other Route Editor - <route>" (user: it showed "Open Rails").
//   2026-12-17 03:56 UTC  Right-click menu "Save current location" (user; the Position window's Save current button is gone);
//                         Locations > Edit saved locations... opens Settings on its Saved Locations tab.
//   2026-12-17 04:13 UTC  F6 Properties panel removed (user: its contents move to the future Object panel); right-click
//                         Details item gone. F6 / F7 are Open Rails' label keys again.
//   2026-12-17 04:38 UTC  Copy with nothing selected stays quiet next to a turntable (Ctrl+C turns it counterclockwise).
//   2026-12-17 05:08 UTC  openrails\turntables.dat is loaded one table at a time (LoadMovingTables): a table Open Rails cannot load
//                         (cnw-harvard: IndexOutOfRange in Turntable.InitializeAnglesAndTrackNodes) is left out with one
//                         plain warning instead of stopping the route from opening (user report).
//   2026-12-17 05:26 UTC  Turntable edits (TurntableEdits.cs) count as unsaved changes; File > Save writes turntables.dat (SaveTurntables).
//   2026-12-17 05:51 UTC  Tools > Check turntables... (TurntableCheck / TurntableCheckWindow), scan in the background.
//   2026-12-17 06:13 UTC  FIX: the one-table files start with the SIMISA header line (Open Rails skips the first line;
//                         without it every table failed with "Cannot parse the constant number Turntable" and none turned).
//   2026-12-17 06:31 UTC  Esc in the 3D window caught by a WinForms message filter (EscapeFilter): the Open Rails key did
//                         not reach the editor (user: Esc still didn't unselect).
//   2026-12-17 06:41 UTC  RunGuarded(): the turntable check window is built under watchdog dispensation.
//   2026-12-17 17:54 UTC  P1 track database: the editor's copy loads in the background on the first frame (TdbSession);
//                         Z toggles the selected track pieces in or out of it; Tools > Check TDB... and Rebuild TDB...
//                         (both in the background, with report windows); unsaved count includes pending toggles and
//                         rebuilt databases; Save rebuilds pending toggles first (summary + ask), writes .tdb/.rdb/
//                         .tit/.rit with .bak backups, then offers File > Reopen (Open Rails keeps its own copy).
//                         Undo / Redo wait while track database work runs in the background.
//   2026-12-17 19:08 UTC  Storage layer: .w, .ws and turntables.dat are saved through ORE.Formats.RouteStores (same
//                         writers as before, now behind the store interfaces).
//   2026-12-17 22:28 UTC  3D view in a panel (EditorLayout): menu no longer over the view; paste point in view coordinates.
//   2026-12-17 22:34 UTC  P2: Object Placement panel (PlacementPanel) docked left/right or floating (setting dockSide),
//                         View > Object placement toggles it; library and favorites load in the background. Per frame:
//                         placements/rotations/aligns applied (ApplyPendingPlacement); P = Place mode, R = rotate drag,
//                         Ctrl+G = grid. Right-click menu: Align submenu, Add to / Remove from favorites.
//   2026-12-17 22:47 UTC  View > Hide terrain (show grid) (TerrainGrid): see and click objects under the ground.
//   2026-12-18 00:41 UTC  Panes (user): Object library, Placement and F2 Properties each dock left/right or float on their
//                         own (settings dockSide, placementDockSide, propertiesDockSide); Properties stacks below
//                         Placement on the same side. E = Select mode, Q = Place mode.
//   2026-12-18 01:08 UTC  Position window is a pane (F5 toggles it; Settings positionDockSide). Right-click Animate for static
//                         objects with an animated shape (ObjectAnimate). View > Node labels: UiD / TrNode (NodeLabels).
//   2026-12-18 01:33 UTC  User: Object library and Placement are one pane again ("Object placement": library top, placement middle,
//                         list tabs bottom); the separate Placement pane and its setting are gone.
//   2026-12-18 02:09 UTC  View > Object thumbnails (setting previewThumbnails); textured thumbnails drawn in BeginRender.
//   2026-12-18 02:45 UTC  Right-click: Pick for placement, Copy position / rotation / position+rotation, Paste (PoseClipboard).
//   2026-12-18 03:13 UTC  Right-click Rotate 90° (user).
//   2026-12-18 04:58 UTC  Loading applies the route's setting overrides (EditorSettings.UseRoute, ORE-route.ini).
//   2026-12-18 05:20 UTC  Ctrl+G does nothing while PlaceTool.ShowSnapOptions is false (user: snap options hidden).
//   2026-12-18 13:58 UTC  P3: the library's track shapes get their tsection number, road flag and junction flag (all paths start
//                         at one point, as MSTS points: those get JNodePosn) so they can be placed.
//   2026-12-18 14:10 UTC  File > Save writes the route's TSECTION.DAT first when dynamic track made new sections (.bak kept).
//   2026-12-18 14:27 UTC  P3 Spike path pane (SpikePanel in its own DockHost, spikeDockSide), Tools > Spike path / Smooth curve /
//                         Smooth angle, View > Spike path, right-click Edit spike path and Track profile, Save writes
//                         ORE-splines.dat (counted as unsaved while it changed).
//   2026-12-18 19:59 UTC  The Spike path pane opens whenever the spike tool starts (SpikeTool.Started); the 3-axis move pointer is
//                         set on the 3D view while ObjectSelection.WantMoveCursor (UpdateMoveCursor).
//   2026-12-18 23:56 UTC  User: right-click menu has Spike path: Pause / Resume, Stop / Apply, Cancel while the spike tool runs.
//   2026-12-19 00:34 UTC  User: right-click "Spike path: Start" (kind last chosen in the Spike path pane) when no spike path is running.
//   2026-12-19 06:01 UTC  User: no restart after a TDB save. The Reopen question is gone; the save asks TrackDbReload to reload the
//                         saved .tdb/.rdb/tsection.dat into the 3D view. LoadMovingTables is internal (reload uses it).
//   2026-12-19 19:38 UTC  P4: right-click "Track items / signal links..." for item objects (TrackItemWindow).
//   2026-12-19 19:38 UTC  P4: Tools > Auto-place signals (preview with ticks), Auto-place gantries, Remove gantries.
//   2026-12-20 01:11 UTC  User: View > Track database lines turns the TDB / RDB lines on and off.

//   2026-12-20 14:07 UTC  User: the camera's place is saved for the route when the editor closes (Exit, Open, Reopen, window
//                         close): SaveLastCamera.
//   2026-12-20 14:12 UTC  User: faster opening. Open Rails' signal setup reads every .w file in the route. At startup it now sees
//                         a temporary route folder holding only the .w files within viewing distance of the start (+ Script\Signal);
//                         after the first frame the full signals are rebuilt in the background (TrackDbReload). Setting
//                         quickSignalStart (General) turns it off.
//   2026-12-20 14:19 UTC  P4: Delete removes sound regions too: the .ws marker and its track items (placeholders), one Undo step.
//   2026-12-20 14:36 UTC  Alt+Z: TdbSession.ToggleNode (whole track node out / back as saved).
//   2026-12-20 15:02 UTC  First frame: loading splash closed; 3D window gets the ORE icon.
//   2026-12-20 15:16 UTC  SignalWalk.IsNormalSignalType from sigcfg.dat (only NORMAL heads end a signal path).
//   2026-12-20 16:51 UTC  User: tree still stopped at 1202/1204. sigcfg type names are lower case in ORTS, so the lookup missed
//                         and every head counted as NORMAL; lookup now lower case.
//   2026-12-20 18:27 UTC  EXPERIMENTAL: right-click Dynamic switch: left / right while a track spike path runs (MakeSpikeSwitch); Save writes
//                         the spike switch shapes (route OpenRails\TSECTION.DAT) and ORE-spikeswitches.txt after route TSECTION.DAT.
//   2026-12-20 18:57 UTC  User: right-click Create dynamic switch on built dynamic track (replaces Dynamic switch: left / right);
//                         Delete does nothing to objects while the spike tool runs (Del is for spikes).
//   2026-12-20 18:59 UTC  Create dynamic switch shown only while General experimentalDynamicSwitch is on; its hooks are tagged
//                         EXPERIMENTAL-SPIKESWITCH (removal steps in EXPERIMENTAL.md).
//   2026-12-21 13:16 UTC  File > Save writes ORE-overlays.txt (SaveOverlays, with .bak) before the .w files.
//   2026-12-21 16:49 UTC  P5 terrain: Terrain pane (TerrainPanel, terrainDockSide), View > Terrain (pane + terrain mode) and
//                         Terrain wireframe, Tools > Cut and fill to track (F) / Terrain to track (Shift+F) / Terrain grid
//                         8-4-2-1 m / Create terrain tile / Restore all triangles on tile; File > Save writes the terrain
//                         (SaveTerrain, .bak backups) and counts it as unsaved work; the live tile copies go on exit.
//   2026-12-21 17:27 UTC  P7: Tools > Import heights... opens ImportHeightsForm (one window at a time).
//   2026-12-21 17:45 UTC  P8: Tools > Map imagery... opens MapImageryForm (one window at a time; start tile = .trk RouteStart);
//                         View > OSM overlay (OsmOverlay, opacity from osmOverlayOpacity).
//   2026-12-21 23:39 UTC  P6 key map: menu shortcuts come from ORE.EditorKeys (Bind), so they follow Settings > Keys.
//   2026-12-22 02:30 UTC  View menu lists every window: Properties, Position, Warnings, Import heights, Map imagery, Route properties.
//   2026-12-22 02:48 UTC  View > Windows submenu holds every window (placement, spike path, plan view, terrain, properties, position, warnings,
//                         import heights, map imagery, route properties) with Show all windows / Hide all windows.
//   2026-12-21 23:52 UTC  P6: Plan view pane (PlanView, F3 / View > Plan view, planViewDockSide); saved layout (LayoutManager:
//                         restored at start, saved on close / Open / Reopen / Exit; Window menu: Hide all panes, Show
//                         panes again, Reset layout, Save layout as, named layouts, Layout for this route only); File >
//                         Settings (Keys tab included); Route > Properties (.trk, RoutePropertiesForm); Help > Keys (live
//                         key list) and Help > KEYS.md; Ctrl+S save checks first (SaveChecks: read-only files, files in
//                         use, cannot-save report that blocks until each row is fixed or ignored).
//   2026-12-22 17:48 UTC  Right-click in terrain mode (Materials tool): Paint along selected object / nearest track vector /
//                         nearest road vector (TerrainPaintAlong.cs).
//   2026-12-22 17:52 UTC  User: Object placement, Terrain, Height and Map are one tabbed pane (ToolTabs); one
//                         View > Windows entry in place of four; Tools > Import heights / Map imagery open their page.
//   2026-12-22 17:58 UTC  Consist on track pane (ConsistPanel): Tools and View > Windows.
//   2026-12-22 18:06 UTC  Save reminder bar along the bottom (SaveReminderBar), cleared by a save that went through.
//   2026-12-22 18:17 UTC  Tools > Gantry > Selected track / This tile / All tiles (GantryWindow) replaces Auto-place gantries and Remove gantries.
//   2026-12-22 18:37 UTC  User: right-click Paint > Selected object / Nearest track / Nearest road in every mode, for the whole nearest TDB or
//                         RDB vector (replaces the Paint along items of the Materials tool).
//   2026-12-22 18:48 UTC  Tools > Cut and fill to track / Terrain to track show their keys from the key map (Y / Alt+Y).
//   2026-12-22 18:51 UTC  Align menu: keys H / N / O, To nearest track or road with its grade, Centre on nearest track or road.
//   2026-12-22 20:10 UTC  Menu items of GapTools.cs (restore, import, find, checks, grade, measure, posts, replace piece); class is partial.
//   2026-12-22 20:48 UTC  The loader runs more often while material paint is waiting to be shown.
//   2026-12-22 21:20 UTC  The terrain save message tells about merged paint.
//   2026-12-22 21:33 UTC  View > Show location flags (pink): was Route markers among the track items; remembered.
//   2026-12-23 02:03 UTC  Properties and Delete work on a track item clicked at its flag.
//   2026-12-23 02:13 UTC  Placed consists: read when the route opens, counted as unsaved changes, written by File > Save (SaveConsists).
//   2026-12-23 11:16 UTC  Backup cleanup starts 30 s after the route opens and after Settings is saved.
//   2026-12-23 11:17 UTC  Debug output hooks (DebugLog).
//   2026-12-23 11:24 UTC  View > .w file boundaries and Terrain tile boundaries (BoundaryGrid).
//   2026-12-23 11:31 UTC  T1 (user): a route can be open read-only (RouteAccess): title mark, Save / restore / import / backup clean-up say so,
//                         no save reminder, leaving drops the changes made in the view.
//   2026-12-23 11:34 UTC  T6 (user): lengths in the menus follow Use imperial units.
//   2026-12-23 11:42 UTC  View > OpenRailwayMap lines (user); the map makers are named in the title bar while a map is shown.
//   2026-12-23 11:59 UTC  A changed grid origin takes effect when Settings closes: map overlay and marker flags are redrawn.
//   2026-12-23 17:05 UTC  User: B turns the terrain brush on and off (ToggleBrush); the pointer is a brush while it is on.
//   2026-12-23 18:42 UTC  User: Ctrl+S makes or repairs the quad tree (TD) when Settings > Use quad tree is ticked.
//   2026-12-23 19:00 UTC  P places one, Alt+P many (HandlePlacementKeys). Right-click Delete and Save current location show the mapped keys.
//   2026-12-23 22:36 UTC  User: libraries in a subfolder; program files are looked for there (ProgramFolders).
//   2026-12-23 22:50 UTC  User: no opacity setting for OSM in sight. View > OSM overlay opacity (25 to 100 %), at once and kept.
//   2026-12-23 22:56 UTC  User: settings from the Tools menu, changes in use at once. Tools > Settings; the page and what it changes are in
//                         SettingsLive.cs. Menu ticks that follow a route's own value no longer save it for all routes.
//   2026-12-23 23:09 UTC  Tools > Repair terrain drop-outs > This tile / All tiles.
//   2026-12-24 22:05 UTC  The build number is in the window bar (BuildInfo).
//   2026-12-24 22:42 UTC  Right-click Make switch one object (dynamic switches drawn by overlay tracks).
//   2026-12-24 22:47 UTC  Place with the library entry Spike track or Spike road starts a spike path.
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-25 22:14 UTC  User: Tools > Lift and shift tile (TileShiftWindow.cs); the list of moved tiles is kept at each save.
//   2026-12-25 22:17 UTC  User: Tools and the right-click menu regrouped by what a command acts on; right-click > Track, Position and rotation, Here.
//   2026-12-25 22:17 UTC  Spike path and dynamic track commands in one group, in both menus.
//   2026-12-25 22:53 UTC  Right-click > Track > Select next track piece; Smooth tells how many open joints it closed.
//   2026-12-25 23:32 UTC  User: the spike marker is at the pointer before the first click. The 3D window takes the focus when a spike path
//                         starts (the pane opening, or its Start button, had kept it).
//   2026-12-26 00:44 UTC  User: roads can be deleted directly, their RDB lines stay.
//   2026-12-26 01:05 UTC  User: no preview for cut and fill from the menu, as for Y.
//   2026-12-26 01:53 UTC  Right-click > Track > Select track piece the other way (Ctrl+N).
//   2026-12-26 02:17 UTC  User: deleting a road removes its RDB lines too; the message says so.
//   2026-12-26 15:45 UTC  User: View > Overlapping track (not in the TDB), shaded salmon. Check TDB logs overlaps apart from the findings.
//   2026-12-26 17:11 UTC  User: no route-specific settings.
//   2026-12-26 17:19 UTC  User: the grid origin is stored in the route folder, also when it came from the program's setting.
//   2026-12-26 19:08 UTC  Leaving the route asks about a train path that is not saved (PlanPathTool).
//   2026-12-27 02:36 UTC  User: any menu item that does not belong to spike paths cancels a spike path that is being edited.
//   2026-12-27 02:48 UTC  User: Straighten track, next to Smooth curve and Smooth angle.
//   2026-12-27 02:57 UTC  User: right-click Edit joined spike paths.
//   2026-12-27 04:37 UTC  Tile jobs of the plan view: connected to the Height and Map tabs; leaving
//                         the route asks when tiles are still waiting.
//   2026-12-27 05:09 UTC  EXPERIMENTAL-OSM: the map file is closed with the route.
//   2026-12-27 13:52 UTC  User: camera height lock as a setting; the . key keeps it and says on or off.
//   2026-12-27 14:30 UTC  User: icon bar under the menu shows the tool the pointer has, a click changes it (ToolIconBar.cs, ChooseTool); View > Tool icons.
//   2026-12-27 16:01 UTC  Leaving with tiles in the plan view's queue: they can go on in the download program (ORE-Downloads.exe), and are taken back when the route is opened.
//   2026-12-27 17:55 UTC  User: status bar with tile, x, z, latitude, longitude and altitude under the pointer (PointerBar.cs); View > Status bar.
//   2026-12-27 17:59 UTC  The save reminder opens above the status bar, which stays where it is.
//   2026-12-27 18:09 UTC  WheelGuard: the mouse wheel no longer changes closed lists and number boxes.
//   2026-12-27 19:16 UTC  Save: progress window while the files of removed tiles are deleted.
//   2026-12-27 19:51 UTC  The list of shifted tiles is written at every save, also when a file could not be saved.
//   2026-12-27 20:12 UTC  The pointer's last place over the 3D view is kept every frame.
//   2026-12-28 04:42 UTC  User: Tools > Shape viewer (ShapeViewerWindow.cs).
//   2026-12-28 04:54 UTC  Tools > Unused and missing files (RouteCleanupWindow.cs).
//   2026-12-28 17:26 UTC  User: Check TDB, Rebuild TDB and the rebuild at a save show a window with a progress bar (TdbProgressWindow).
//   2026-12-28 21:59 UTC  Editing lock: checked before each save, title and message when another ORE takes the route or gives it back.
//   2026-12-28 23:29 UTC  User: Track follows terrain in Tools and right-click > Track; Smooth angle keeps fixed pieces.
//   2026-12-29 02:37 UTC  A selected forest finds its entry of forests.dat (favorites, place another).
//   2026-12-29 03:36 UTC  The message of the brush key names the eraser.
//   2026-12-29 05:16 UTC  User: Smooth angle on several lines at once (double track) keeps the pieces, also when they are dynamic track.
//   2026-12-29 06:05 UTC  Smooth and Straighten told "No selection" although they had started; they tell again what they did.
//   2026-12-29 14:09 UTC  Dynamic switches from before take their shapes from the route's own SHAPES folder (RenameSwitches).
//   2026-12-29 14:28 UTC  User: View > USGS topo maps and Topo map sheets (scale and year); either they or the OSM overlay cover the ground.
//   2026-12-29 14:46 UTC  User: topo maps as a layer of their own over the OSM overlay; View > Topo map options with opacity and Offset (TopoOffsetWindow).
//   2026-12-29 18:18 UTC  Paint line tool: its icon; Undo drops a line that is not painted yet.
//   2026-12-29 19:07 UTC  Right-click > Hide object(s): out of the 3D view for this session (HiddenObjects.cs); View > Restore hidden objects.
//   2026-12-29 19:47 UTC  User: right-click > Here > Paint > Pick for painting makes a material of the ground inside the brush.
//   2026-12-30 04:51 UTC  User: Tools > Clean up tsection.dat and Tools > Tile cleanup.
//   2026-12-30 05:35 UTC  User: the question on leaving names the files of removed tiles, which go only with a save.
//   2026-12-30 18:07 UTC  The log tells what closed the window: the close button, Alt+F4, Windows, another program or a menu.
//   2026-12-30 18:11 UTC  User: a double click on the plan view's close button closed ORE too. A close within 1.5 s after a pane or window closed is left out.
//   2026-12-30 18:43 UTC  User: no offer of the download program with a Map tab download running. Leaving with one running asks the same question as for the plan view's queue; Reopen goes on with it.
//   2026-12-31 02:14 UTC  User: Lift and shift tile opens from the plan view with its selected tiles.
//   2026-12-31 02:33 UTC  Train paths moved with their tiles count as unsaved and are written by Save (SavePaths).
//   2026-12-31 21:18 UTC  The loader starts at once when edited ground waits, not up to a quarter of a second later.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Orts.Simulation;
using Orts.Simulation.Signalling;
using ORTS.Common;
using Orts.Formats.Msts;

namespace Orts.Viewer3D.Processes
{
    /// <summary>What the launcher asks the viewport to open.</summary>
    public class OreRouteStart
    {
        /// <summary>Route folder, e.g. C:\Content\Routes\MyRoute.</summary>
        public string RoutePath;
        /// <summary>Time of day; noon unless the launcher sets one.</summary>
        public TimeSpan Time = new TimeSpan(12, 0, 0);
        public SeasonType Season = SeasonType.Summer;
        public WeatherType Weather = WeatherType.Clear;
        /// <summary>Where the camera starts (a path's first node); null or HasStart false = the .trk RouteStart.</summary>
        public ORE.OreStartLocation StartLocation;
        /// <summary>The launcher's Read-only tick.</summary>
        public bool ReadOnly;
    }

    /// <summary>
    /// Loading state for the ORE viewport. Does what GameStateRunActivity does for explore mode
    /// (create the Simulator, then the Viewer, then switch to the running state), except that no
    /// path or consist is needed and no train is created.
    /// </summary>
    public class GameStateOreEditorLoading : GameState
    {
        readonly OreRouteStart Start;

        public GameStateOreEditorLoading(OreRouteStart start)
        {
            Start = start;
        }

        internal override void Load()
        {
            var settings = Game.Settings;
            Program.EditorMode = true;
            ORE.Formats.RouteAccess.Open(Start.RoutePath, Start.ReadOnly);
            ORE.TrackDb.SpikeSwitchShapes.Open(Start.RoutePath, Path.GetDirectoryName(Path.GetDirectoryName(Start.RoutePath.TrimEnd('\\', '/'))));
            if (!ORE.Formats.RouteAccess.ReadOnly)
            {
                try { ORE.Geo.GridOrigin.WriteDown(Start.RoutePath); }
                catch (Exception error) { ORE.OreLog.Write("Grid origin not stored with the route: " + error.Message); }
            }
            ORE.Units.Refresh();
            if (ORE.Formats.RouteAccess.ReadOnly) ORE.OreLog.Step("Loading: the route is open read-only");
            var onlineFiles = ORE.OnlineFiles.Report(Start.RoutePath, Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(Start.RoutePath).TrimEnd('\\', '/'))));
            ORE.OreLog.Step("Loading: route data (Simulator)");

            // Simulator() takes an activity/path file and uses its grandparent folder as the route.
            // The file itself is not opened, so a name inside the route's PATHS folder is enough.
            var pseudoPath = Path.Combine(Start.RoutePath, "PATHS", "ore-editor.pat");
            var simulator = new Simulator(settings, pseudoPath, false);
            Program.Simulator = simulator;

            simulator.ClockTime = Start.Time.TotalSeconds;
            simulator.Season = Start.Season;
            simulator.WeatherType = Start.Weather;

            ORE.OreLog.Step("Loading: route " + simulator.RouteName + ", signals, level crossings, turntables");
            int startTileX, startTileZ;
            if (Start.StartLocation != null && Start.StartLocation.HasStart)
            {
                startTileX = Start.StartLocation.TileX;
                startTileZ = Start.StartLocation.TileZ;
            }
            else
            {
                var routeStart = simulator.TRK.Tr_RouteFile.RouteStart;
                startTileX = (int)routeStart.WX;
                startTileZ = (int)routeStart.WZ;
            }
            StartWithoutTrains(simulator, Game.LoaderProcess.CancellationToken, startTileX, startTileZ, settings.ViewingDistance);

            ORE.OreLog.Step("Loading: viewer (terrain, scenery, sky)" + (onlineFiles ? ", downloading online-only files" : ""));
            OreEditorCamera.StartLocation = Start.StartLocation;
            if (Start.StartLocation != null)
                ORE.OreLog.Step("Loading: start " + Start.StartLocation);
            var viewer = new Viewer(simulator, Game);
            Program.Viewer = viewer;

            ORE.OreLog.Step("Loading: done, showing the route");
            Game.ReplaceState(new GameStateOreEditor(viewer, Start));
        }

        /// <summary>
        /// Simulator.Start() without the trains: the route systems that the scenery viewer reads
        /// (signals, superelevation, turntables, level crossings, ...).
        /// </summary>
        static void StartWithoutTrains(Simulator simulator, CancellationToken cancellation, int startTileX, int startTileZ, int viewingDistance)
        {
            LoadableItems.LeaveOutUnreachable(simulator.TDB?.TrackDB, simulator.TSectionDat);
            simulator.Signals = null;
            if (ORE.EditorSettings.Current.GetBool("quickSignalStart", true))
            {
                try { simulator.Signals = QuickSignals(simulator, cancellation, startTileX, startTileZ, viewingDistance); }
                catch (Exception error)
                {
                    simulator.Signals = null;
                    Trace.TraceWarning("ORE: quick signal start failed, reading every .w file instead: {0}", error.Message);
                }
            }
            if (simulator.Signals == null)
                simulator.Signals = new Signals(simulator, simulator.SIGCFG, cancellation);
            simulator.SuperElevation = new SuperElevation(simulator);
            LoadMovingTables(simulator);
            simulator.LevelCrossings = new LevelCrossings(simulator);
            simulator.Trains = new Simulator.TrainList(simulator);
            simulator.PoolHolder = new Orts.Simulation.Timetables.Poolholder();
        }

        /// <summary>True when the editor started with the signals of the start area only; the full set is built after the
        /// first frame (TrackDbReload).</summary>
        internal static bool QuickSignalsUsed;

        /// <summary>
        /// Open Rails' Signals reads every .w file in RoutePath\WORLD (only for the signal shapes' links). ORE points
        /// RoutePath for that one call at a temporary folder with copies of the .w files within viewing distance of the
        /// start (and their OpenRails\ companions) and of Script\Signal; everything else Signals builds from the .tdb.
        /// RoutePath is put back straight after.
        /// </summary>
        static Signals QuickSignals(Simulator simulator, CancellationToken cancellation, int startTileX, int startTileZ, int viewingDistance)
        {
            var route = simulator.RoutePath;
            var world = Path.Combine(route, "WORLD");
            if (!Directory.Exists(world)) return null;
            var temp = Path.Combine(Path.GetTempPath(), "ORE", "signals-" + Process.GetCurrentProcess().Id);
            if (Directory.Exists(temp)) Directory.Delete(temp, true);
            var tempWorld = Path.Combine(temp, "WORLD");
            Directory.CreateDirectory(tempWorld);
            var radius = Math.Min(4, (int)Math.Ceiling(Math.Max(viewingDistance, 2048) / 2048f) + 1);
            var copied = 0;
            for (var dx = -radius; dx <= radius; dx++)
                for (var dz = -radius; dz <= radius; dz++)
                {
                    var name = Orts.Viewer3D.WorldFile.WorldFileNameFromTileCoordinates(startTileX + dx, startTileZ + dz);
                    var source = Path.Combine(world, name);
                    if (!File.Exists(source)) continue;
                    File.Copy(source, Path.Combine(tempWorld, name), true);
                    copied++;
                    var extra = Path.Combine(world, "OpenRails", name);
                    if (File.Exists(extra))
                    {
                        Directory.CreateDirectory(Path.Combine(tempWorld, "OpenRails"));
                        File.Copy(extra, Path.Combine(tempWorld, "OpenRails", name), true);
                    }
                }
            var scripts = Path.Combine(route, "Script", "Signal");
            if (Directory.Exists(scripts))
                CopyFolder(scripts, Path.Combine(temp, "Script", "Signal"));
            Signals signals;
            simulator.RoutePath = temp;
            try
            {
                signals = new Signals(simulator, simulator.SIGCFG, cancellation);
            }
            finally
            {
                simulator.RoutePath = route;
                try { Directory.Delete(temp, true); } catch (Exception) { }
            }
            QuickSignalsUsed = true;
            ORE.OreLog.Step(string.Format("Loading: signals linked for {0} .w file(s) around the start; the rest after the first frame", copied));
            return signals;
        }

        internal static void CopyFolder(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var file in Directory.GetFiles(from))
                File.Copy(file, Path.Combine(to, Path.GetFileName(file)), true);
            foreach (var folder in Directory.GetDirectories(from))
                CopyFolder(folder, Path.Combine(to, Path.GetFileName(folder)));
        }

        /// <summary>
        /// Loads openrails\turntables.dat one Turntable / Transfertable block at a time through Open Rails' own
        /// TurntableFile, so that one table Open Rails cannot load (its TrackShapeIndex not matching the track in the
        /// .tdb, for example) is left out with a warning instead of stopping the whole route from opening.
        /// </summary>
        internal static void LoadMovingTables(Simulator simulator)
        {
            var filePath = simulator.RoutePath + @"\openrails\turntables.dat";
            var shapePath = simulator.RoutePath + @"\shapes\";
            if (!File.Exists(filePath))
                return;
            string text;
            using (var reader = new StreamReader(filePath, Encoding.UTF8, true))
                text = reader.ReadToEnd();

            var blocks = TurntableEdits.Blocks(text);
            if (blocks.Count == 0)
            {
                // Not a layout ORE recognises: let Open Rails read it as it is.
                simulator.TurntableFile = new TurntableFile(filePath, shapePath, simulator.MovingTables, simulator);
                return;
            }

            // Open Rails skips the first line as the SIMISA header: give each one-table file the route file's header.
            var firstLine = text.Split('\n')[0].Trim();
            var header = firstLine.StartsWith("SIMISA", StringComparison.OrdinalIgnoreCase) ? firstLine : TurntableEdits.DefaultHeader;
            var tempFolder = Path.Combine(Path.GetTempPath(), "ORE");
            Directory.CreateDirectory(tempFolder);
            var tempFile = Path.Combine(tempFolder, "turntable-" + Process.GetCurrentProcess().Id + ".dat");
            try
            {
                for (var i = 0; i < blocks.Count; i++)
                {
                    var before = simulator.MovingTables.Count;
                    try
                    {
                        File.WriteAllText(tempFile, header + "\r\n1\r\n" + blocks[i] + "\r\n", Encoding.Unicode);
                        simulator.TurntableFile = new TurntableFile(tempFile, shapePath, simulator.MovingTables, simulator);
                    }
                    catch (Exception error)
                    {
                        while (simulator.MovingTables.Count > before)
                            simulator.MovingTables.RemoveAt(simulator.MovingTables.Count - 1);
                        var cause = error is FatalException && error.InnerException != null ? error.InnerException : error;
                        Trace.TraceWarning("Moving table {0} of {1} in {2} ({3}) was left out: Open Rails cannot load it ({4}: {5}). " +
                            "Open Rails stops loading this route for the same reason. The TrackShapeIndex probably does not match the table's track in the .tdb.",
                            i + 1, blocks.Count, filePath, Describe(blocks[i]), cause.GetType().Name, cause.Message);
                    }
                }
            }
            finally
            {
                try { File.Delete(tempFile); } catch (Exception) { }
            }
        }

        /// <summary>"WFile w-..., UiD n, TrackShapeIndex n" of a table block, for the warning.</summary>
        static string Describe(string block)
        {
            string Token(string name)
            {
                var m = Regex.Match(block, name + @"\s*\(\s*""?([^"")]*)""?\s*\)", RegexOptions.IgnoreCase);
                return m.Success ? m.Groups[1].Value.Trim() : "?";
            }
            return string.Format("WFile {0}, UiD {1}, TrackShapeIndex {2}", Token("WFile"), Token("UiD"), Token("TrackShapeIndex"));
        }
    }

    /// <summary>
    /// Running state for the ORE viewport (GameStateViewer3D without the pause/quit menu,
    /// map and sound debug windows, multiplayer and save handling).
    /// </summary>
    public partial class GameStateOreEditor : GameState
    {
        internal readonly Viewer Viewer;
        readonly OreRouteStart Start;
        bool FirstFrame = true;
        System.Windows.Forms.MenuStrip MenuBar;
        CloseInterceptor CloseHook;
        bool ExitConfirmed;
        bool PopRequested;

        /// <summary>The running editor state (File > Save from the floating windows).</summary>
        public static GameStateOreEditor Current;
        System.Windows.Forms.Form GameForm;
        ORE.PositionWindow PositionWindow;
        ORE.WarningsWindow WarningsWindow;
        ORE.PropertiesWindow PropertiesWindow;   // F6 panel removed (user); kept for the future Object panel, never created
        ORE.EditWindow EditWindow;
        ORE.PlacementPanel PlacementPanel;
        ORE.EditorLayout.DockHost LibraryHost;     // Tool pane: Objects, Terrain, Height, Map
        ORE.ToolTabs ToolPane;
        ORE.SpikePanel SpikePanel;
        ORE.EditorLayout.DockHost ConsistHost;     // Consist on track pane
        ORE.EditorLayout.DockHost SpikeHost;       // P3 Spike path pane (separate from Object placement, user)
        ORE.TerrainPanel TerrainPanel;
        ORE.PlanView PlanView;
        ORE.EditorLayout.DockHost PlanHost;        // P6 Plan view pane (F3)
        System.Windows.Forms.ContextMenuStrip ObjectMenu;
        /// <summary>The menu items that belong to a spike path. User: any other one leaves the path that is being edited.</summary>
        readonly System.Collections.Generic.HashSet<System.Windows.Forms.ToolStripItem> SpikeMenuItems = new System.Collections.Generic.HashSet<System.Windows.Forms.ToolStripItem>();
        Action<System.Windows.Forms.ToolStripItem> MenuItemChosen;

        public GameStateOreEditor(Viewer viewer, OreRouteStart start)
        {
            Viewer = viewer;
            Start = start;
            Current = this;
        }

        /// <summary>
        /// Esc in the 3D window clears the selection. Seen here, before WinForms or MonoGame: the Open Rails key
        /// (GameQuit read through MonoGame's keyboard state) did not arrive in the editor window (user report).
        /// The key is not swallowed, so Esc still closes an open menu.
        /// </summary>
        sealed class EscapeFilter : System.Windows.Forms.IMessageFilter
        {
            const int WM_KEYDOWN = 0x0100;
            const int VK_ESCAPE = 0x1B;
            readonly GameStateOreEditor Owner;
            public EscapeFilter(GameStateOreEditor owner) { Owner = owner; }
            public bool PreFilterMessage(ref System.Windows.Forms.Message m)
            {
                if (m.Msg != WM_KEYDOWN || (int)m.WParam != VK_ESCAPE)
                    return false;
                var form = Owner.GameForm;
                if (form == null || form.IsDisposed)
                    return false;
                // Only for the 3D window itself and its menu (the tool windows handle Esc themselves).
                var control = System.Windows.Forms.Control.FromHandle(m.HWnd);
                if (m.HWnd == form.Handle || (control != null && control.FindForm() == form))
                    Owner.Viewer.EditorSelection?.RequestClearSelection();
                return false;
            }
        }
        EscapeFilter EscapeHook;

        /// <summary>Catches the window's close (X button, Alt+F4) before MonoGame sees it, to ask about unsaved changes.</summary>
        class CloseInterceptor : System.Windows.Forms.NativeWindow
        {
            const int WM_CLOSE = 0x0010, WM_SYSCOMMAND = 0x0112, SC_CLOSE = 0xF060, WM_QUERYENDSESSION = 0x0011;
            readonly GameStateOreEditor Owner;
            /// <summary>What asked for the close, for the log.</summary>
            string asked;

            public CloseInterceptor(GameStateOreEditor owner, IntPtr handle)
            {
                Owner = owner;
                AssignHandle(handle);
            }

            protected override void WndProc(ref System.Windows.Forms.Message m)
            {
                if (m.Msg == WM_SYSCOMMAND && ((int)(long)m.WParam & 0xFFF0) == SC_CLOSE && !Owner.ExitConfirmed && ORE.EditorLayout.CloseWasForPane)
                {
                    ORE.OreLog.Step("Viewport: a close right after a pane or window closed is left out");
                    Owner.Tell("ORE stays open. Close it again to leave", false);
                    return;
                }
                if (m.Msg == WM_SYSCOMMAND && ((int)(long)m.WParam & 0xFFF0) == SC_CLOSE)
                    asked = (long)m.LParam == 0 ? "Alt+F4, the taskbar or a window manager" : "the mouse: close button or window menu";
                else if (m.Msg == WM_QUERYENDSESSION)
                    asked = "Windows is shutting down or signing out";
                else if (m.Msg == WM_CLOSE)
                {
                    ORE.OreLog.Step("Viewport: the window is asked to close (" + (Owner.ExitConfirmed ? "by ORE" : asked ?? "by another program, Task Manager or the taskbar") + "), " + UnsavedCount + " unsaved");
                    asked = null;
                }
                if (m.Msg == WM_CLOSE && !Owner.ExitConfirmed && (UnsavedCount > 0 || ORE.TileJobs.Count > 0 || Owner.ToolPane?.MapTilesLeft > 0 || Owner.PlanView?.PathTool.Unsaved == true))
                {
                    Owner.GameForm.BeginInvoke((Action)(() => Owner.RequestExit(ORE.ViewportExit.Quit)));
                    return;
                }
                base.WndProc(ref m);
            }
        }

        /// <summary>Locations menu: save the camera's view, go back to saved views, show the Position window.</summary>
        System.Windows.Forms.ToolStripMenuItem CreateLocationsMenu()
        {
            var locations = new System.Windows.Forms.ToolStripMenuItem("&Locations");
            var saveCurrent = new System.Windows.Forms.ToolStripMenuItem("&Save current location", null, (s, e) => SaveCurrentLocation())
            { ToolTipText = "Keep the camera's place, heading and pitch in the route's " + ORE.SavedLocations.FileName + " (dated name; rename it in Edit saved locations)" };
            ORE.EditorKeys.Bind(saveCurrent, "SaveLocation");
            var editSaved = new System.Windows.Forms.ToolStripMenuItem("&Edit saved locations...", null, (s, e) => EditSavedLocations())
            { ToolTipText = "Rename or delete saved locations (Settings > Saved Locations)" };
            var positionWindow = new System.Windows.Forms.ToolStripMenuItem("&Position window", null, (s, e) =>
            {
                PositionWindow.TogglePane();
            })
            { ShortcutKeyDisplayString = "F5" };
            void Rebuild()
            {
                locations.DropDownItems.Clear();
                locations.DropDownItems.Add(saveCurrent);
                locations.DropDownItems.Add(new System.Windows.Forms.ToolStripSeparator());
                System.Collections.Generic.List<ORE.SavedLocations.Entry> entries;
                try
                {
                    entries = ORE.SavedLocations.Read(Viewer.Simulator.RoutePath);
                }
                catch (Exception error)
                {
                    entries = new System.Collections.Generic.List<ORE.SavedLocations.Entry>();
                    locations.DropDownItems.Add(new System.Windows.Forms.ToolStripMenuItem("Can't read " + ORE.SavedLocations.FileName + ": " + error.Message) { Enabled = false });
                }
                if (entries.Count == 0)
                    locations.DropDownItems.Add(new System.Windows.Forms.ToolStripMenuItem("(no saved locations)") { Enabled = false });
                foreach (var entry in entries)
                {
                    var place = entry.Place;
                    locations.DropDownItems.Add(new System.Windows.Forms.ToolStripMenuItem(entry.Name.Replace("&", "&&"), null, (s, e) => Viewer.EditorCamera?.JumpTo(place)));
                }
                locations.DropDownItems.Add(new System.Windows.Forms.ToolStripSeparator());
                locations.DropDownItems.Add(editSaved);
                locations.DropDownItems.Add(positionWindow);
            }
            Rebuild();
            locations.DropDownOpening += (s, e) => Rebuild();
            return locations;
        }

        /// <summary>Save the camera's view with a dated name (Locations menu, right-click menu, Ctrl+L).</summary>
        void SaveCurrentLocation()
        {
            var name = ORE.PositionWindow.SaveCurrentLocation(Viewer, "", out var error);
            Viewer.Simulator.Confirmer?.Message(name != null ? ConfirmLevel.Information : ConfirmLevel.Warning,
                name != null ? "Location saved: " + name : "Location not saved: " + error);
        }

        /// <summary>Settings on its Saved Locations tab, for this route (rename / delete).</summary>
        void EditSavedLocations()
        {
            ShowSettings(true);
        }

        System.Windows.Forms.ToolStripMenuItem WorldBoundaryItem, TileBoundaryItem, OverlapItem, LocationFlagsItem, ThumbnailsItem;

        void CreateMenu()
        {
            MenuBar = new System.Windows.Forms.MenuStrip { Dock = System.Windows.Forms.DockStyle.Top };
            var file = new System.Windows.Forms.ToolStripMenuItem("&File");
            var save = new System.Windows.Forms.ToolStripMenuItem("&Save", null, (s, e) => Save()); ORE.EditorKeys.Bind(save, "EditSave");
            var open = new System.Windows.Forms.ToolStripMenuItem("&Open...", null, (s, e) => RequestExit(ORE.ViewportExit.Launcher)) { ToolTipText = "Close this route and go back to the launcher" };
            var reopen = new System.Windows.Forms.ToolStripMenuItem("&Reopen", null, (s, e) => RequestExit(ORE.ViewportExit.Reopen)) { ToolTipText = "Open this route again here, dropping unsaved changes" };
            var exit = new System.Windows.Forms.ToolStripMenuItem("E&xit", null, (s, e) => RequestExit(ORE.ViewportExit.Quit));
            var settings = new System.Windows.Forms.ToolStripMenuItem("Se&ttings...", null, (s, e) => ShowSettings()) { ToolTipText = "ORE settings, including the Keys page (key map, presets, MSTS editor.iom import)" };
            file.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] { save, open, reopen, new System.Windows.Forms.ToolStripSeparator(), settings, new System.Windows.Forms.ToolStripSeparator(), exit });
            AddGapFileItems(file);
            file.DropDownOpening += (s, e) =>
            {
                var count = UnsavedCount;
                save.Text = ORE.Formats.RouteAccess.ReadOnly && !ORE.Formats.RouteLock.Lost ? "&Save (route is read-only)" : count > 0 ? "&Save (" + count + " unsaved)" : "&Save";
            };
            var edit = new System.Windows.Forms.ToolStripMenuItem("&Edit");
            var undo = new System.Windows.Forms.ToolStripMenuItem("&Undo", null, (s, e) => Undo()); ORE.EditorKeys.Bind(undo, "EditUndo");
            var redo = new System.Windows.Forms.ToolStripMenuItem("&Redo", null, (s, e) => Redo()); ORE.EditorKeys.Bind(redo, "EditRedo");
            var delete = new System.Windows.Forms.ToolStripMenuItem("&Delete", null, (s, e) => DeleteSelected()); ORE.EditorKeys.Bind(delete, "Delete");
            var properties = new System.Windows.Forms.ToolStripMenuItem("&Properties...", null, (s, e) => ShowEditWindow()); ORE.EditorKeys.Bind(properties, "PropertiesWindow");
            var cut = new System.Windows.Forms.ToolStripMenuItem("Cu&t", null, (s, e) => CutSelected()); ORE.EditorKeys.Bind(cut, "Cut");
            var copy = new System.Windows.Forms.ToolStripMenuItem("&Copy", null, (s, e) => CopySelected()); ORE.EditorKeys.Bind(copy, "Copy");
            var paste = new System.Windows.Forms.ToolStripMenuItem("&Paste", null, (s, e) => Paste()); ORE.EditorKeys.Bind(paste, "Paste");
            edit.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] { undo, redo, new System.Windows.Forms.ToolStripSeparator(), cut, copy, paste, delete, new System.Windows.Forms.ToolStripSeparator(), properties });
            edit.DropDownOpening += (s, e) =>
            {
                undo.Text = EditHistory.CanUndo ? "&Undo " + EditHistory.UndoDescription : "&Undo";
                redo.Text = EditHistory.CanRedo ? "&Redo " + EditHistory.RedoDescription : "&Redo";
                undo.Enabled = EditHistory.CanUndo;
                redo.Enabled = EditHistory.CanRedo;
                var count = Viewer.EditorSelection?.ClipboardCount ?? 0;
                paste.Text = count > 1 ? "&Paste " + count + " objects" : "&Paste";
            };
            // Shortcuts must work while the items are disabled-looking, so re-enable when the menu closes.
            edit.DropDownClosed += (s, e) => { undo.Enabled = true; redo.Enabled = true; };
            var signals = new System.Windows.Forms.ToolStripMenuItem("&Signals");
            signals.DropDownItems.Add(new System.Windows.Forms.ToolStripMenuItem("All &clear", null, (s, e) => SetAllSignals(true)));
            signals.DropDownItems.Add(new System.Windows.Forms.ToolStripMenuItem("All &stop", null, (s, e) => SetAllSignals(false)));
            signals.DropDownItems.Add(new System.Windows.Forms.ToolStripSeparator());
            var arrows = new System.Windows.Forms.ToolStripMenuItem("Show signal &arrows") { Checked = true, CheckOnClick = true };
            arrows.CheckedChanged += (s, e) => { if (Viewer.EditorSignalPaths != null) Viewer.EditorSignalPaths.Visible = arrows.Checked; };
            signals.DropDownItems.Add(arrows);
            MenuBar.Items.Add(file);
            MenuBar.Items.Add(edit);
            var view = new System.Windows.Forms.ToolStripMenuItem("&View");
            var showAll = new System.Windows.Forms.ToolStripMenuItem("Show &all track items") { Checked = true };
            var kinds = new (string Text, TrackItemMarkers.Kind Kind)[]
            {
                ("&Platforms", TrackItemMarkers.Kind.Platforms),
                ("&Sidings", TrackItemMarkers.Kind.Sidings),
                ("Speed posts / &mile posts", TrackItemMarkers.Kind.SpeedPosts),
                ("&Level crossings", TrackItemMarkers.Kind.LevelCrossings),
                ("&Crossovers", TrackItemMarkers.Kind.Crossovers),
                ("&Hazards", TrackItemMarkers.Kind.Hazards),
                ("S&ound sources", TrackItemMarkers.Kind.SoundSources),
                ("Car spa&wners", TrackItemMarkers.Kind.CarSpawners),
                ("Sound &regions", TrackItemMarkers.Kind.SoundRegions),
            };
            var kindItems = new System.Collections.Generic.List<System.Windows.Forms.ToolStripMenuItem>();
            var updatingView = false;
            void SyncShowAll() => showAll.Checked = kindItems.TrueForAll(k => k.Checked);
            foreach (var (text, kind) in kinds)
            {
                var item = new System.Windows.Forms.ToolStripMenuItem(text) { Checked = true, CheckOnClick = true };
                var thisKind = kind;
                item.CheckedChanged += (s, e) =>
                {
                    Viewer.EditorTrackItems?.SetShown(thisKind, item.Checked);
                    if (!updatingView)
                        SyncShowAll();
                };
                kindItems.Add(item);
            }
            // Show all: on = every kind shown, off = every kind hidden.
            showAll.Click += (s, e) =>
            {
                var on = !showAll.Checked;
                updatingView = true;
                foreach (var item in kindItems)
                    item.Checked = on;
                updatingView = false;
                showAll.Checked = on;
            };
            var uidLabels = new System.Windows.Forms.ToolStripMenuItem("Node labels: &UiD") { CheckOnClick = true, ToolTipText = "\"UiD: n\" on the blue end-node poles of the TDB and RDB (the track piece's UiD in its .w)" };
            uidLabels.CheckedChanged += (s, e) => NodeLabels.ShowUid = uidLabels.Checked;
            var trNodeLabels = new System.Windows.Forms.ToolStripMenuItem("Node labels: Tr&Node") { CheckOnClick = true, ToolTipText = "\"TrNode: n\" on the red (junction) and blue (end) node poles of the TDB and RDB" };
            trNodeLabels.CheckedChanged += (s, e) => NodeLabels.ShowTrNode = trNodeLabels.Checked;
            var toolPane = new System.Windows.Forms.ToolStripMenuItem("&Tool pane (Objects, Terrain, Height, Map)", null, (s, e) => ToggleTools()) { ToolTipText = "Object placement, terrain tools, height import and map imagery, one page each. The Terrain page turns terrain mode on (keys 1-6, [ ], E leaves)" };
            var thumbnails = new System.Windows.Forms.ToolStripMenuItem("Object t&humbnails") { CheckOnClick = true, Checked = ORE.EditorSettings.Current.GetBool("previewThumbnails", true), ToolTipText = "Picture of the chosen library shape (Settings > Placement > Shape thumbnails)" };
            thumbnails.CheckedChanged += (s, e) =>
            {
                KeepSetting("previewThumbnails", thumbnails.Checked ? "true" : "false");
                PlacementPanel?.ThumbnailsChanged();
                TerrainPanel?.ThumbnailsChanged();
            };
            view.DropDownOpening += (s, e) => toolPane.Checked = LibraryHost != null && LibraryHost.Visible;
            var windows = new System.Windows.Forms.ToolStripMenuItem("&Windows");
            windows.DropDownItems.Add(toolPane);
            var spikePane = new System.Windows.Forms.ToolStripMenuItem("S&pike path", null, (s, e) => ShowSpikePanel(true));
            SpikeMenuItems.Add(spikePane);
            view.DropDownOpening += (s, e) => spikePane.Checked = SpikeHost != null && SpikeHost.Visible;
            windows.DropDownItems.Add(spikePane);
            var consistPane = new System.Windows.Forms.ToolStripMenuItem("&Consist on track", null, (s, e) => ShowConsist(true)) { ToolTipText = "Place an equipment consist (.con) on the track, slide it, flip it. Nothing is saved" };
            view.DropDownOpening += (s, e) => consistPane.Checked = ConsistHost != null && ConsistHost.Visible;
            windows.DropDownItems.Add(consistPane);
            var planPane = new System.Windows.Forms.ToolStripMenuItem("Plan &view", null, (s, e) => TogglePlanView()) { ToolTipText = "Top-down map of the route: track, roads, junctions, items, tile grid, object footprints, camera" };
            ORE.EditorKeys.Bind(planPane, "PlanView");
            view.DropDownOpening += (s, e) => planPane.Checked = PlanHost != null && PlanHost.Visible;
            windows.DropDownItems.Add(planPane);
            // Every window that can be opened is on the View menu too (user, 12-22): properties, position, warnings,
            // and route properties. Objects, Terrain, Height and Map are pages of the one tool pane.
            var showAllWindows = new System.Windows.Forms.ToolStripMenuItem("Show &all windows", null, (s, e) => ShowAllWindows()) { ToolTipText = "Every pane, the Properties window and the Warnings window" };
            var hideAllWindows = new System.Windows.Forms.ToolStripMenuItem("Hide a&ll windows", null, (s, e) => { ORE.LayoutManager.HideAll(); if (WarningsWindow.Visible) WarningsWindow.Hide(); });
            windows.DropDownItems.Add(showAllWindows);
            windows.DropDownItems.Add(hideAllWindows);
            windows.DropDownItems.Add(new System.Windows.Forms.ToolStripSeparator());
            var propertiesItem = new System.Windows.Forms.ToolStripMenuItem("&Properties (selected object)", null, (s, e) => ShowEditWindow());
            ORE.EditorKeys.Bind(propertiesItem, "PropertiesWindow");
            var positionItem = new System.Windows.Forms.ToolStripMenuItem("Pos&ition", null, (s, e) => PositionWindow.TogglePane());
            ORE.EditorKeys.Bind(positionItem, "PositionWindow");
            var warningsItem = new System.Windows.Forms.ToolStripMenuItem("&Warnings", null, (s, e) =>
            {
                if (WarningsWindow.Visible) WarningsWindow.Hide(); else WarningsWindow.ShowDocked();
            });
            ORE.EditorKeys.Bind(warningsItem, "WarningsWindow");
            windows.DropDownItems.Add(propertiesItem);
            windows.DropDownItems.Add(positionItem);
            windows.DropDownItems.Add(warningsItem);
            windows.DropDownItems.Add(new System.Windows.Forms.ToolStripMenuItem("Route pr&operties", null, (s, e) => ShowRouteProperties()));
            view.DropDownItems.Add(ThumbnailsItem = thumbnails);
            var wireframe = new System.Windows.Forms.ToolStripMenuItem("Terrain &wireframe") { CheckOnClick = true, ToolTipText = "The terrain's sample grid and triangles near the pointer" };
            wireframe.CheckedChanged += (s, e) => ORE.TerrainSession.Wireframe = wireframe.Checked;
            view.DropDownItems.Add(wireframe);
            var osm = new System.Windows.Forms.ToolStripMenuItem("&OSM overlay") { CheckOnClick = true, ToolTipText = "OpenStreetMap draped over the tiles around the camera (editor only, not saved to the route)" };
            var osmRailways = new System.Windows.Forms.ToolStripMenuItem("OpenRail&wayMap lines") { CheckOnClick = true, ToolTipText = "Railway lines of OpenRailwayMap as bands 1 m wide on the ground, alone or on top of the OSM overlay (editor only, not saved to the route)" };
            osmRailways.CheckedChanged += (s, e) =>
            {
                Orts.Viewer3D.OsmOverlay.Opacity = Math.Max(0, Math.Min(100, ORE.EditorSettings.Current.GetInt("osmOverlayOpacity", 85))) / 100f;
                Orts.Viewer3D.OsmOverlay.Railways = osmRailways.Checked;
                ShowTitle();
                if (osmRailways.Checked && ORE.TerrainSession.Store == null)
                    Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "OpenRailwayMap: the route's terrain is not loaded yet");
            };
            var topo = new System.Windows.Forms.ToolStripMenuItem("&USGS topo maps") { CheckOnClick = true, ToolTipText = "Scanned USGS topographic maps, 1879 to 2006, over the tiles around the camera, alone or over the OSM overlay (United States; editor only, not saved to the route)" };
            var topoSheets = new System.Windows.Forms.ToolStripMenuItem("&Topo map options") { ToolTipText = "Scale and year of the USGS topo maps, from the sheets there are at the camera, opacity and offset" };
            topoSheets.DropDownItems.Add("...");
            topoSheets.DropDownOpening += (s, e) =>
            {
                var c = Viewer.Camera;
                ORE.TopoMenu.Fill(topoSheets.DropDownItems, ORE.Imagery.ImageryOffset.PlaceOf(c.TileX, c.TileZ, c.Location.X, c.Location.Z), Viewer.Simulator.RoutePath, () => topo.Checked = true, ShowTopoOffset);
            };
            topo.CheckedChanged += (s, e) =>
            {
                Orts.Viewer3D.OsmOverlay.TopoOpacity = ORE.TopoMenu.OpacitySet;
                Orts.Viewer3D.OsmOverlay.Topo = topo.Checked;
                ShowTitle();
                if (topo.Checked)
                    Viewer.Simulator.Confirmer?.Message(ORE.TerrainSession.Store == null ? ConfirmLevel.Warning : ConfirmLevel.Information, ORE.TerrainSession.Store == null ? "Topo maps: the route's terrain is not loaded yet"
                        : "Topo maps: " + ORE.Imagery.TopoMaps.Describe(ORE.Imagery.TopoMaps.Choice) + ". Sheets are fetched the first time they are shown");
            };
            osm.CheckedChanged += (s, e) =>
            {
                Orts.Viewer3D.OsmOverlay.Opacity = Math.Max(0, Math.Min(100, ORE.EditorSettings.Current.GetInt("osmOverlayOpacity", 85))) / 100f;
                Orts.Viewer3D.OsmOverlay.Visible = osm.Checked;
                ShowTitle();
                if (osm.Checked && ORE.TerrainSession.Store == null)
                    Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "OSM overlay: the route's terrain is not loaded yet");
            };
            view.DropDownItems.Add(osm);
            var osmOpacity = new System.Windows.Forms.ToolStripMenuItem("OSM overlay o&pacity") { ToolTipText = "How strongly the street map covers the ground; kept as Settings > Imagery > OSM overlay opacity" };
            foreach (var percent in new[] { 25, 40, 55, 70, 85, 100 })
                osmOpacity.DropDownItems.Add(new System.Windows.Forms.ToolStripMenuItem(percent + " %", null, (s, e) =>
                {
                    Orts.Viewer3D.OsmOverlay.Opacity = percent / 100f;
                    KeepSetting("osmOverlayOpacity", percent.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    osm.Checked = true;   // choosing a strength shows the map
                }) { Tag = percent });
            osmOpacity.DropDownOpening += (s, e) =>
            {
                var set = ORE.EditorSettings.Current.GetInt("osmOverlayOpacity", 85);
                foreach (System.Windows.Forms.ToolStripMenuItem item in osmOpacity.DropDownItems)
                    item.Checked = (int)item.Tag == set;
            };
            view.DropDownItems.Add(osmOpacity);
            view.DropDownItems.Add(topo);
            view.DropDownItems.Add(topoSheets);
            view.DropDownItems.Add(osmRailways);
            var hideTerrain = new System.Windows.Forms.ToolStripMenuItem("Hide &terrain (show grid)") { CheckOnClick = true };
            hideTerrain.CheckedChanged += (s, e) =>
            {
                TerrainGrid.SetHidden(hideTerrain.Checked);
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, hideTerrain.Checked
                    ? "Terrain hidden: grid shown, camera can go through the ground" : "Terrain shown");
            };
            view.DropDownItems.Add(hideTerrain);
            // User (12-29): Hide object is on the right-click menu, this brings all of them back.
            var restoreHidden = new System.Windows.Forms.ToolStripMenuItem("Restore hi&dden objects", null, (s, e) => RestoreHidden()) { ToolTipText = "Shows everything again that was hidden with right-click > Hide object" };
            view.DropDownOpening += (s, e) =>
            {
                var hidden = HiddenObjects.Count;
                restoreHidden.Enabled = hidden > 0;
                restoreHidden.Text = hidden > 0 ? "Restore hi&dden objects (" + hidden + ")" : "Restore hi&dden objects";
            };
            view.DropDownItems.Add(restoreHidden);
            // User (12-23): both boundaries on or off, remembered; width and color in Settings > Viewport.
            System.Windows.Forms.ToolStripMenuItem Boundary(string text, string key, Action<bool> show, string tip)
            {
                var item = new System.Windows.Forms.ToolStripMenuItem(text) { CheckOnClick = true, Checked = ORE.EditorSettings.Current.GetBool(key, true), ToolTipText = tip + ". Width and color: Settings > Viewport" };
                item.CheckedChanged += (s, e) =>
                {
                    show(item.Checked);
                    KeepSetting(key, item.Checked ? "true" : "false");
                };
                return item;
            }
            WorldBoundaryItem = Boundary(".w &file boundaries", "showWorldBoundaries", on => BoundaryGrid.ShowWorld = on, "The 2048 m square of each world file; the terrain tile has the same edge");
            TileBoundaryItem = Boundary("Terrain tile &boundaries (patches)", "showTileBoundaries", on => BoundaryGrid.ShowTiles = on, "The 16 x 16 patch squares of each terrain tile, 128 m on a usual tile");
            view.DropDownItems.Add(WorldBoundaryItem);
            view.DropDownItems.Add(TileBoundaryItem);
            view.DropDownItems.Add(uidLabels);
            view.DropDownItems.Add(trNodeLabels);
            var trackLines = new System.Windows.Forms.ToolStripMenuItem("&Track database lines") { CheckOnClick = true, Checked = true, ToolTipText = "Show or hide the TDB / RDB lines over the track and roads (yellow, orange while pending)" };
            trackLines.CheckedChanged += (s, e) => { if (Viewer.EditorTrackLines != null) Viewer.EditorTrackLines.Visible = trackLines.Checked; };
            view.DropDownItems.Add(trackLines);
            OverlapItem = new System.Windows.Forms.ToolStripMenuItem("O&verlapping track (not in the TDB)") { CheckOnClick = true, Checked = ORE.EditorSettings.Current.GetBool("showOverlapTrack", false), ToolTipText = "Shades track that is not in the track database and lies on track that is, so it joins nothing (decoration or left over). Color: Settings > Viewport" };
            OverlapItem.CheckedChanged += (s, e) =>
            {
                ObjectSelection.ShowOverlaps = OverlapItem.Checked;
                KeepSetting("showOverlapTrack", OverlapItem.Checked ? "true" : "false");
            };
            view.DropDownItems.Add(OverlapItem);
            view.DropDownItems.Add(new System.Windows.Forms.ToolStripSeparator());
            ToolIconsItem = new System.Windows.Forms.ToolStripMenuItem("Tool &icons") { CheckOnClick = true, Checked = ORE.EditorSettings.Current.GetBool("showToolIcons", true), ToolTipText = "The icon bar under the menu: the lit icon is the tool the pointer has, a click changes it" };
            ToolIconsItem.CheckedChanged += (s, e) =>
            {
                if (ToolIcons != null) ToolIcons.Visible = ToolIconsItem.Checked;
                KeepSetting("showToolIcons", ToolIconsItem.Checked ? "true" : "false");
                ORE.EditorLayout.KeepViewLast();
                Game.RenderProcess.EditorResizeRequested = true;
            };
            view.DropDownItems.Add(ToolIconsItem);
            StatusBarItem = new System.Windows.Forms.ToolStripMenuItem("Status &bar") { CheckOnClick = true, Checked = ORE.EditorSettings.Current.GetBool("showStatusBar", true), ToolTipText = "The bar along the bottom: tile, x, z, latitude, longitude and altitude under the pointer" };
            StatusBarItem.CheckedChanged += (s, e) =>
            {
                if (StatusBar != null) StatusBar.Visible = StatusBarItem.Checked;
                KeepSetting("showStatusBar", StatusBarItem.Checked ? "true" : "false");
                ORE.EditorLayout.KeepViewLast();
                Game.RenderProcess.EditorResizeRequested = true;
            };
            view.DropDownItems.Add(StatusBarItem);
            view.DropDownItems.Add(new System.Windows.Forms.ToolStripSeparator());
            // User (12-22): the pink flags apart from the track items; the choice is remembered.
            var locationFlags = new System.Windows.Forms.ToolStripMenuItem("Show location &flags (pink)") { CheckOnClick = true, Checked = ORE.EditorSettings.Current.GetBool("showLocationFlags", true), ToolTipText = "Named flags at the places of the route's .mkr and .kml files" };
            locationFlags.CheckedChanged += (s, e) =>
            {
                Viewer.EditorTrackItems?.SetShown(TrackItemMarkers.Kind.Markers, locationFlags.Checked);
                KeepSetting("showLocationFlags", locationFlags.Checked ? "true" : "false");
            };
            view.DropDownItems.Add(LocationFlagsItem = locationFlags);
            view.DropDownItems.Add(new System.Windows.Forms.ToolStripSeparator());
            view.DropDownItems.Add(showAll);
            view.DropDownItems.Add(new System.Windows.Forms.ToolStripSeparator());
            view.DropDownItems.AddRange(kindItems.ToArray());
            // Windows: every window that can be opened, with Show all / Hide all for the panes (user, 12-22).
            view.DropDownItems.Add(new System.Windows.Forms.ToolStripSeparator());
            view.DropDownItems.Add(windows);
            MenuBar.Items.Add(view);
            MenuBar.Items.Add(CreateLocationsMenu());
            MenuBar.Items.Add(signals);
            var tools = new System.Windows.Forms.ToolStripMenuItem("&Tools");
            var roundTrip = new System.Windows.Forms.ToolStripMenuItem("Test track database &round-trip", null, (s, e) => TestTrackDatabaseRoundTrip())
            {
                ToolTipText = "Read the route's .tdb, .rdb, .tit and .rit and write copies to a temp folder, to check ORE can save them without losing anything. The route is not changed."
            };
            var turntables = new System.Windows.Forms.ToolStripMenuItem("Check &turntables...", null, (s, e) => CheckTurntables())
            {
                ToolTipText = "Compare the route's turntable / transfer table track pieces with openrails\\turntables.dat and the track database, and offer fixes."
            };
            var checkTdb = new System.Windows.Forms.ToolStripMenuItem("Check T&DB...", null, (s, e) => CheckTdb())
            {
                ToolTipText = "Check the track and road databases against the .w files and themselves (pins, flipped sections, gaps, missing or stale pieces, items off their track, signal links, item tables) and offer fixes."
            };
            var rebuild = new System.Windows.Forms.ToolStripMenuItem("Re&build TDB...", null, (s, e) => RebuildTdb())
            {
                ToolTipText = "Rebuild the track and road databases now: only around the pieces toggled with Z, or the whole route from the .w files (the MSTS way). Undoable; Ctrl+S saves."
            };
            var autoSignals = new System.Windows.Forms.ToolStripMenuItem("Auto-place &signals...", null, (s, e) => AutoPlaceSignals())
            {
                ToolTipText = "Signals before facing junctions and past platform ends, with the signal chosen in the Object placement library (P4)"
            };
            var gantry = new System.Windows.Forms.ToolStripMenuItem("Gantr&y") { ToolTipText = "Place gantries by the route's gantry.dat (shape by track width), or remove the ones a run placed" };
            void GantryItem(string text, GantryArea area, string tip) => gantry.DropDownItems.Add(new System.Windows.Forms.ToolStripMenuItem(text, null, (s, e) => ShowGantries(area)) { ToolTipText = tip });
            GantryItem("&Selected track...", GantryArea.Track, "Gantries along the track of the selected track piece: place, list, remove");
            GantryItem("&This tile...", GantryArea.Tile, "Gantries on the tracks of the camera's tile: place, list, remove");
            GantryItem("&All tiles...", GantryArea.All, "Gantries on every track of the route: place, list, remove");
            var spike = new System.Windows.Forms.ToolStripMenuItem("S&pike path...", null, (s, e) => ShowSpikePanel(false))
            {
                ToolTipText = "Lay track, road or a row of objects along clicked spikes (its own pane: Start, Pause, Stop builds, Cancel)"
            };
            var grid = new System.Windows.Forms.ToolStripMenuItem("Terrain gr&id") { ToolTipText = "Resample the tile under the pointer; the ground keeps its shape (finer grids: Open Rails only)" };
            foreach (var size in new[] { 8f, 4f, 2f, 1f })
            {
                var sz = size;
                grid.DropDownItems.Add(new System.Windows.Forms.ToolStripMenuItem(sz + " m", null, (s, e) => Viewer.EditorSelection?.TerrainResample(sz)));
            }
            var shiftTile = new System.Windows.Forms.ToolStripMenuItem("&Lift and shift tile...", null, (s, e) => ShowTileShift())
            {
                ToolTipText = "Move everything on a tile, track and roads too, east / west, north / south and up / down; the track database goes along. The offsets stay for the next tile"
            };
            var createTile = new System.Windows.Forms.ToolStripMenuItem("Create terrain tile", null, (s, e) => Viewer.EditorSelection?.TerrainCreateTile())
            {
                ToolTipText = "A new .t / _y.raw where the tile under the pointer has none, heights blended from its neighbours; TD\\td_idx.dat updated on save"
            };
            var repair = new System.Windows.Forms.ToolStripMenuItem("Repair terrain drop-o&uts") { ToolTipText = "Narrow holes and spikes far steeper than the ground round them, filled from the heights on all sides (one undo step)" };
            repair.DropDownItems.Add(new System.Windows.Forms.ToolStripMenuItem("&This tile", null, (s, e) => Viewer.EditorSelection?.TerrainRepairDropouts(false, work => GameForm.BeginInvoke(work))));
            repair.DropDownItems.Add(new System.Windows.Forms.ToolStripMenuItem("&All tiles", null, (s, e) => Viewer.EditorSelection?.TerrainRepairDropouts(true, work => GameForm.BeginInvoke(work))));
            var restoreHoles = new System.Windows.Forms.ToolStripMenuItem("Restore all triangles on tile", null, (s, e) => Viewer.EditorSelection?.TerrainRestoreHoles())
            {
                ToolTipText = "Every hole of the tile under the pointer comes back (one undo step)"
            };
            var consist = new System.Windows.Forms.ToolStripMenuItem("Consist on track...", null, (s, e) => ShowConsist(false))
            {
                ToolTipText = "Place an equipment consist (.con) on the track, slide it along and through junctions, flip it end for end. Nothing is saved"
            };
            var heights = new System.Windows.Forms.ToolStripMenuItem("&Import heights...", null, (s, e) => ShowTools(ORE.ToolPage.Height))
            {
                ToolTipText = "Real-world heights for route tiles from LIDAR, 3DEP, terrain tiles or SRTM (downloaded or local files); preview, then apply (one undo step)"
            };
            var imagery = new System.Windows.Forms.ToolStripMenuItem("&Map imagery...", null, (s, e) => ShowTools(ORE.ToolPage.Map))
            {
                ToolTipText = "Aerial imagery (USGS NAIP, Google, Mapbox or any map service) as each tile's terrain texture, for the whole route in the background (one undo step)"
            };
            var settingsHere = new System.Windows.Forms.ToolStripMenuItem("S&ettings...", null, (s, e) => ShowSettings())
            {
                ToolTipText = "The same page as File > Settings. Changes work at once, except the few marked on the page"
            };
            // By what a command acts on (user, 12-25): checks, track, placing, the tile, terrain and imagery.
            var trackEdits = TrackEditItems();
            void Group(params System.Windows.Forms.ToolStripItem[] items)
            {
                if (tools.DropDownItems.Count > 0) tools.DropDownItems.Add(new System.Windows.Forms.ToolStripSeparator());
                tools.DropDownItems.AddRange(items);
            }
            var shapeViewer = new System.Windows.Forms.ToolStripMenuItem("Shape &viewer...", null, (s, e) => ShowShapeViewer(null))
            {
                ToolTipText = "A window of its own for shapes, engines, wagons and consists from any folder: turn, zoom, move the focal point"
            };
            Group(FindObjectItem(), shapeViewer);
            var unusedFiles = new System.Windows.Forms.ToolStripMenuItem("&Unused and missing files...", null, (s, e) => ShowRouteCleanup())
            {
                ToolTipText = "Files of the route that nothing uses (backups, shapes, textures, terrain, sounds, services) to move or delete, and files the route asks for that are missing"
            };
            var tsection = new System.Windows.Forms.ToolStripMenuItem("Clean up tse&ction.dat...", null, (s, e) => CleanTsection())
            {
                ToolTipText = "Takes sections and paths out of the route's tsection.dat that no track of the TDB, the RDB or the .w files uses (one undo step, written at the save)"
            };
            var tileCleanup = new System.Windows.Forms.ToolStripMenuItem("Tile clean&up...", null, (s, e) => ShowTileCleanup())
            {
                ToolTipText = "Lists tiles too far from track to remove (terrain, TERRTEX pictures, empty .w files), and tiles near track that are not in the quadtree; both are marked in the plan view"
            };
            Group(checkTdb, CheckObjectsItem(), turntables, roundTrip, unusedFiles, tsection, tileCleanup);
            Group(rebuild, trackEdits.Grade);
            SpikeMenuItems.Add(spike);
            Group(spike, trackEdits.SmoothCurve, trackEdits.SmoothAngle, trackEdits.FollowTerrain, trackEdits.Straighten); // spike path and dynamic track together
            Group(autoSignals, gantry, consist);
            Group(shiftTile, createTile, grid, repair, restoreHoles);
            Group(trackEdits.CutFill, trackEdits.ToTrack, heights, imagery);
            Group(settingsHere);
            MenuBar.Items.Add(tools);
            MenuBar.Items.Add(CreateRouteMenu());
            MenuBar.Items.Add(CreateWindowMenu());
            MenuBar.Items.Add(CreateHelpMenu());
            GameForm.Controls.Add(MenuBar);
            GameForm.MainMenuStrip = MenuBar;
            ORE.DebugLog.Watch(MenuBar);
            MenuBar.BringToFront();
            ORE.EditorLayout.KeepViewLast();
            // With the 3D view in its own panel the menu is above it, not over it.
            ObjectSelection.TopMarginPixels = ORE.EditorLayout.Hosting ? 0 : MenuBar.Height;
            MenuBar.SizeChanged += (s, e) => ObjectSelection.TopMarginPixels = ORE.EditorLayout.Hosting ? 0 : MenuBar.Height;
        }

        /// <summary>Right-click menu for objects in the 3D view.</summary>
        /// <summary>Unsaved changes: .w objects plus sound sources (.ws).</summary>
        static int UnsavedCount => WorldEdits.EditedObjectCount + WorldSoundEdits.EditedCount + TurntableEdits.EditedCount + TdbSession.UnsavedCount + (ObjectSelection.SplinesDirty ? 1 : 0) + ORE.TrackDb.PathEdits.Count + ORE.TerrainSession.UnsavedCount + ORE.ConsistTool.UnsavedCount;

        /// <summary>Object menu: pick a .sms file and add a sound source on the ground under the right click.</summary>
        void AddSoundSourceAtClick()
        {
            var selection = Viewer.EditorSelection;
            var ground = selection?.ContextGround;
            if (ground == null)
            {
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "No ground under the pointer to put the sound source on");
                return;
            }
            var place = ground.Value;
            string fileName = null;
            var soundFolder = Path.Combine(Start.RoutePath, "SOUND");
            AskModal(() =>
            {
                using (var dialog = new System.Windows.Forms.OpenFileDialog
                {
                    Title = "Sound file for the new sound source",
                    Filter = "Sound management files (*.sms)|*.sms|All files (*.*)|*.*",
                    InitialDirectory = Directory.Exists(soundFolder) ? soundFolder : Start.RoutePath,
                })
                {
                    var answer = dialog.ShowDialog(GameForm);
                    if (answer == System.Windows.Forms.DialogResult.OK)
                        fileName = dialog.FileName;
                    return answer;
                }
            });
            if (fileName == null)
                return;
            var name = Path.GetFileName(fileName);
            var uid = WorldSoundEdits.AddSource(place.TileX, place.TileZ, place.Location, new System.Collections.Generic.List<string> { name }, out var error);
            if (uid == null)
            {
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Sound source not added: " + error);
                return;
            }
            var added = selection.FindSoundSource(place.TileX, place.TileZ, uid.Value);
            if (added != null)
                selection.SelectOnly(added);
            var inSoundFolder = string.Equals(Path.GetFullPath(Path.GetDirectoryName(fileName)).TrimEnd('\\'), Path.GetFullPath(soundFolder).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                || string.Equals(Path.GetFullPath(Path.GetDirectoryName(fileName)).TrimEnd('\\'), Path.GetFullPath(Path.Combine(Viewer.Simulator.BasePath, "SOUND")).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            Viewer.Simulator.Confirmer?.Message(inSoundFolder ? ConfirmLevel.Information : ConfirmLevel.Warning,
                "Sound source added: " + name + (inSoundFolder ? "" : " (not in the route or base SOUND folder: copy it there)") + " - Ctrl+S saves");
        }

        /// <summary>The commands for the selected track, for Tools and for right-click > Track (a menu item can only be in one menu).</summary>
        (System.Windows.Forms.ToolStripMenuItem SmoothCurve, System.Windows.Forms.ToolStripMenuItem SmoothAngle, System.Windows.Forms.ToolStripMenuItem FollowTerrain, System.Windows.Forms.ToolStripMenuItem Straighten, System.Windows.Forms.ToolStripMenuItem Grade, System.Windows.Forms.ToolStripMenuItem CutFill, System.Windows.Forms.ToolStripMenuItem ToTrack) TrackEditItems()
        {
            var smoothCurve = new System.Windows.Forms.ToolStripMenuItem("Smooth &curve", null, (s, e) => SmoothSelected(ORE.SpikeMode.SmoothCurve))
            {
                ToolTipText = "Turn the selected connected run of track or dynamic track into small dynamic track sections with eased curvature (ends kept); locked pieces are taken out of the TDB (Z) in the same undo step"
            };
            ORE.SpikeTool.ConfirmSteep = rise => ConfirmOver("Smooth angle", true, rise, false, 0, ORE.PlaceTool.RulingGradeRise, 0);
            var smoothAngle = new System.Windows.Forms.ToolStripMenuItem("Smooth &angle", null, (s, e) => SmoothSelected(ORE.SpikeMode.SmoothAngle))
            {
                ToolTipText = "Ease the grade of the selected connected run between its two ends. Fixed track pieces stay the pieces they are and get new grades at once; a run of dynamic track only becomes a spike path, as with Smooth curve"
            };
            var straighten = new System.Windows.Forms.ToolStripMenuItem("St&raighten track", null, (s, e) => SmoothSelected(ORE.SpikeMode.Straighten))
            {
                ToolTipText = "Replace the selected connected run by a straight line between its two ends, with one curve at each end into the direction of the track there"
            };
            var cutFill = new System.Windows.Forms.ToolStripMenuItem("Cut and &fill to track", null, (s, e) => Viewer.EditorSelection?.CutFillSelection(false))
            {
                ToolTipText = "Shape the ground to the selected track at once: formation, cut and fill slopes (Settings > Terrain). Preview is on the Terrain pane, Height tab"
            };
            ORE.EditorKeys.Bind(cutFill, "CutFillToTrack", textOnly: true);
            var toTrack = new System.Windows.Forms.ToolStripMenuItem("Terrain to trac&k", null, (s, e) => Viewer.EditorSelection?.CutFillSelection(true))
            {
                ToolTipText = "Only the formation under the selected track, at once. Preview is on the Terrain pane, Height tab"
            };
            ORE.EditorKeys.Bind(toTrack, "TerrainToTrack", textOnly: true);
            return (smoothCurve, smoothAngle, FollowTerrainItem(), straighten, GradeItem(), cutFill, toTrack);
        }

        void CreateObjectMenu()
        {
            ObjectMenu = new System.Windows.Forms.ContextMenuStrip();
            var properties = new System.Windows.Forms.ToolStripMenuItem("&Properties", null, (s, e) => ShowEditWindow()); ORE.EditorKeys.Bind(properties, "PropertiesWindow");
            properties.Font = new System.Drawing.Font(properties.Font, System.Drawing.FontStyle.Bold);
            var delete = new System.Windows.Forms.ToolStripMenuItem("&Delete", null, (s, e) => DeleteSelected()); ORE.EditorKeys.Bind(delete, "Delete", true);
            var addSound = new System.Windows.Forms.ToolStripMenuItem("Add &sound source here...", null, (s, e) => AddSoundSourceAtClick())
            {
                ToolTipText = "Pick a .sms file; the sound source goes on the ground under the pointer (saved to the tile's .ws with Ctrl+S)"
            };
            var saveLocation = new System.Windows.Forms.ToolStripMenuItem("Save current &location", null, (s, e) => SaveCurrentLocation())
            {
                ToolTipText = "Keep the camera's place, heading and pitch (dated name; rename it in Locations > Edit saved locations)"
            };
            ORE.EditorKeys.Bind(saveLocation, "SaveLocation", true);
            var throwSwitch = new System.Windows.Forms.ToolStripMenuItem("Set switch to &diverging route", null, (s, e) => ThrowFocusedSwitch());
            var signalAspect = new System.Windows.Forms.ToolStripMenuItem("Signal &aspect");
            var crossing = new System.Windows.Forms.ToolStripMenuItem("&Close level crossing");
            crossing.Click += (s, e) =>
            {
                EditorObject target;
                lock (Viewer.EditorSelection.Lock)
                    target = Viewer.EditorSelection.Focus;
                var items = LevelCrossingControl.ItemsOf(Viewer, target);
                var close = !LevelCrossingControl.AnyClosed(items);
                LevelCrossingControl.Set(items, close);
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, close ? "Level crossing closed" : "Level crossing opened");
            };
            var align = new System.Windows.Forms.ToolStripMenuItem("&Align");
            void AddAlign(string text, ObjectSelection.AlignKind kind, string command = null)
            {
                var item = new System.Windows.Forms.ToolStripMenuItem(text, null, (s, e) =>
                {
                    var n = Viewer.EditorSelection?.Align(kind) ?? 0;
                    Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, n > 0 ? text.Replace("&", "") + ": " + n + " object" + (n > 1 ? "s" : "") : "Nothing movable selected");
                });
                if (command != null) ORE.EditorKeys.Bind(item, command, textOnly: true);
                align.DropDownItems.Add(item);
            }
            AddAlign("To &ground height", ObjectSelection.AlignKind.Height, "AlignGround");
            AddAlign("To ground &slope", ObjectSelection.AlignKind.Normal, "AlignSlope");
            AddAlign("&Reset pitch and roll", ObjectSelection.AlignKind.ResetRotation, "AlignReset");
            AddAlign("To nearest &track or road (level)", ObjectSelection.AlignKind.ToTrack);
            AddAlign("To nearest track or road with its gra&de", ObjectSelection.AlignKind.ToTrackGrade);
            AddAlign("&Centre on nearest track or road", ObjectSelection.AlignKind.CentreOnTrack);
            var favorite = new System.Windows.Forms.ToolStripMenuItem("Add to &favorites");
            favorite.Click += (s, e) =>
            {
                if (favorite.Tag is ORE.Formats.LibraryEntry entry)
                {
                    var added = ORE.PlaceTool.ToggleFavorite(entry);
                    Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, entry.DisplayName + (added ? " added to favorites" : " removed from favorites"));
                }
            };
            var animate = new System.Windows.Forms.ToolStripMenuItem("A&nimate")
            {
                ToolTipText = "Play the shape's animation (the .w Animate flag, saved with Ctrl+S; undoable)"
            };
            animate.Click += (s, e) =>
            {
                var objects = Viewer.EditorSelection.AnimatableSelection();
                var on = !animate.Checked;
                var n = Viewer.EditorSelection.SetAnimate(objects, on);
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, (on ? "Animate on: " : "Animate off: ") + n + " object" + (n == 1 ? "" : "s"));
            };
            var trackItems = new System.Windows.Forms.ToolStripMenuItem("Track &items / signal links...", null, (s, e) => ShowTrackItemWindow())
            {
                ToolTipText = "The object's track database items: names, values, signal head links (P4)"
            };
            EditorObject MenuFocus()
            {
                lock (Viewer.EditorSelection.Lock)
                    return Viewer.EditorSelection.Focus;
            }
            var pick = new System.Windows.Forms.ToolStripMenuItem("Pic&k for placement", null, (s, e) =>
            {
                var focus = MenuFocus();
                var entry = focus?.Source != null ? ORE.PlaceTool.EntryFor(focus.Source) : null;
                if (entry == null)
                {
                    Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, (focus?.Source?.FileName ?? "This object") + " is not in the route's library (.ref or SHAPES)");
                    return;
                }
                ORE.PlaceTool.Entry = entry;
                ShowTools(ORE.ToolPage.Objects);
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, entry.DisplayName + " is now the entry to place (P / Q)");
            }) { ToolTipText = "Make this object's shape the library entry to place" };
            void CopyPose(bool position, bool rotation)
            {
                var text = Viewer.EditorSelection.CopyPose(MenuFocus(), position, rotation);
                if (text == null) return;
                try { System.Windows.Forms.Clipboard.SetText(text); } catch { }
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Copied " + text);
            }
            var copyPosition = new System.Windows.Forms.ToolStripMenuItem("Copy &position", null, (s, e) => CopyPose(true, false));
            var copyRotation = new System.Windows.Forms.ToolStripMenuItem("Copy &rotation", null, (s, e) => CopyPose(false, true));
            var copyBoth = new System.Windows.Forms.ToolStripMenuItem("Copy position+rotation", null, (s, e) => CopyPose(true, true));
            var pastePose = new System.Windows.Forms.ToolStripMenuItem("Paste position/rotation", null, (s, e) =>
            {
                var (changed, skipped) = Viewer.EditorSelection.PastePose();
                Viewer.Simulator.Confirmer?.Message(changed > 0 ? ConfirmLevel.Information : ConfirmLevel.Warning,
                    "Pasted onto " + changed + " object" + (changed == 1 ? "" : "s") + (skipped > 0 ? ", " + skipped + " skipped (locked, a sound, or an object that must stay in its tile)" : ""));
            });
            var rotate90 = new System.Windows.Forms.ToolStripMenuItem("Rotate 90\u00B0", null, (s, e) =>
            {
                var n = Viewer.EditorSelection.Rotate90();
                Viewer.Simulator.Confirmer?.Message(n > 0 ? ConfirmLevel.Information : ConfirmLevel.Warning, n > 0 ? "Turned " + n + " object" + (n == 1 ? "" : "s") + " 90\u00B0 clockwise" : "Nothing movable selected");
            }) { ToolTipText = "Turn the selected objects 90 degrees clockwise (around the selection centre when that option is on)" };
            // P3: reopen the spike path an object was built by; track profile for selected dynamic track.
            var editSpline = new System.Windows.Forms.ToolStripMenuItem("Edit spike &path")
            {
                ToolTipText = "Put this path's spikes back in the Spike path pane; Stop rebuilds it and replaces what it built (one undo step)"
            };
            editSpline.Click += (s, e) =>
            {
                var selection = Viewer.EditorSelection;
                var problem = selection.BeginEditSpline(editSpline.Tag as ORE.SplineRecord);
                if (problem != null)
                    Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, problem);
                else
                    ShowSpikePanel(false);
            };
            var editJoined = new System.Windows.Forms.ToolStripMenuItem("Edit &joined spike paths")
            {
                ToolTipText = "Open this path and the spike paths that join it end to end as one path, for example for a second track along all of them; Apply makes them one path (one undo step)"
            };
            editJoined.Click += (s, e) =>
            {
                var problem = Viewer.EditorSelection.BeginEditJoined(editSpline.Tag as ORE.SplineRecord, out var note);
                Viewer.Simulator.Confirmer?.Message(problem != null ? ConfirmLevel.Warning : ConfirmLevel.Information, problem ?? note);
                if (problem == null) ShowSpikePanel(false);
            };
            var trackProfile = new System.Windows.Forms.ToolStripMenuItem("Track pro&file")
            {
                ToolTipText = "Render the selected dynamic track with one of the route's track profiles (TrackProfiles folder); undoable, Ctrl+S saves"
            };
            // User: the spike path's Pause, Stop / Apply and Cancel on the right-click menu while spiking.
            // Other menu items leave a spike path that is being edited (SpikeMenuItems).
            var spikePause = new System.Windows.Forms.ToolStripMenuItem("Spike path: &Pause", null, (s, e) => { ORE.SpikeTool.Paused = !ORE.SpikeTool.Paused; ORE.SpikeTool.NotifyChanged(); });
            var spikeStop = new System.Windows.Forms.ToolStripMenuItem("Spike path: &Apply", null, (s, e) => ORE.SpikeTool.RequestApply()) { ToolTipText = "Build the track, road or objects along the spikes (one undo step)" };
            var spikeCancel = new System.Windows.Forms.ToolStripMenuItem("Spike path: &Cancel", null, (s, e) => ORE.SpikeTool.CancelRequested = true) { ToolTipText = "Drop the spikes without building anything" };
            // User: start a spike path from the right-click menu (kind = the one last chosen in the Spike path pane).
            var spikeStart = new System.Windows.Forms.ToolStripMenuItem("Spike path: S&tart", null, (s, e) => Viewer.EditorSelection?.BeginSpikePath(ORE.SpikeTool.Kind))
            {
                ToolTipText = "Start a spike path (Track, Road or Objects as chosen in the Spike path pane); click in the 3D view to add spikes"
            };
            // User (EXPERIMENTAL): right-click built track, dynamic or static > Create dynamic switch (SpikeSwitchTool.cs).
            var createSwitch = new System.Windows.Forms.ToolStripMenuItem("Create dynamic s&witch", null, (s, e) => // EXPERIMENTAL-SPIKESWITCH
            {
                var message = Viewer.EditorSelection?.MakeSpikeSwitch() ?? "No selection.";
                Viewer.Simulator.Confirmer?.Message(message.StartsWith("Dynamic switch: the new", StringComparison.Ordinal) || message.StartsWith("Dynamic switch: applying", StringComparison.Ordinal)
                    ? ConfirmLevel.Information : ConfirmLevel.Warning, message);
            })
            {
                ToolTipText = "EXPERIMENTAL: the clicked point becomes the sever point and the first spike of a new path; the next spike sets the direction, Apply builds the junction. Static track is replaced by dynamic track"
            };
            // User: a dynamic switch is one object; those from before are drawn by two overlay tracks.
            var oneObject = new System.Windows.Forms.ToolStripMenuItem("Make switch &one object", null, (s, e) => // EXPERIMENTAL-SPIKESWITCH
            {
                var (ok, message) = Viewer.EditorSelection?.MakeSwitchOneObject() ?? (false, "No selection.");
                Viewer.Simulator.Confirmer?.Message(ok ? ConfirmLevel.Information : ConfirmLevel.Warning, message);
            })
            {
                ToolTipText = "This dynamic switch is drawn by two separate overlay tracks: give it its own shape and remove them (one undo step)"
            };
            // User: right-click > Paint > Selected object / Nearest track / Nearest road, in every mode (TerrainPaintAlong.cs).
            var paint = new System.Windows.Forms.ToolStripMenuItem("Paint")
            {
                ToolTipText = "One pass of the material brush (material, size, intensity and type from the Terrain tab, Materials); one undo step"
            };
            var paintBrush = new System.Windows.Forms.ToolStripMenuItem { Enabled = false };
            var paintPick = new System.Windows.Forms.ToolStripMenuItem("&Pick for painting", null, (s, e) => PickForPainting())
            {
                ToolTipText = "The ground inside the brush, round the right-clicked place, becomes a material and the brush paints with it"
            };
            var paintSelected = new System.Windows.Forms.ToolStripMenuItem("&Selected object", null, (s, e) => RunGuarded(() => Viewer.EditorSelection?.PaintAlongSelected()))
            {
                ToolTipText = "Along every selected object"
            };
            System.Windows.Forms.ToolStripMenuItem PaintVectorItem(bool road)
            {
                var item = new System.Windows.Forms.ToolStripMenuItem { ToolTipText = "Along the whole " + (road ? "RDB" : "TDB") + " vector nearest the right-clicked ground" };
                item.Click += (s, e) =>
                {
                    if (item.Tag is ObjectSelection.PaintVector vector)
                        RunGuarded(() => Viewer.EditorSelection?.PaintAlong(new List<IList<ORE.Terrain.TrackCorridor.Point>> { vector.Line }, (road ? "road vector " : "track vector ") + vector.Node));
                };
                return item;
            }
            var paintTrack = PaintVectorItem(false);
            var paintRoad = PaintVectorItem(true);
            paint.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] { paintBrush, paintPick, new System.Windows.Forms.ToolStripSeparator(), paintSelected, paintTrack, paintRoad });
            ObjectMenu.Opening += (s, e) =>
            {
                var selection = Viewer.EditorSelection;
                paint.Enabled = selection != null && ORE.TerrainSession.Store != null;
                if (!paint.Enabled) return;
                paintPick.Enabled = selection.ContextGround != null;
                paintBrush.Text = "Brush: " + ORE.Units.Say(ObjectSelection.PaintBrushText()).Replace("&", "&&");
                var count = selection.PaintableSelection().Count;
                paintSelected.Text = count > 1 ? count + " &selected objects" : "&Selected object";
                paintSelected.Enabled = count > 0;
                foreach (var (item, road) in new[] { (paintTrack, false), (paintRoad, true) })
                {
                    var near = selection.PaintVectorNear(road);
                    var name = road ? "Nearest &road" : "Nearest &track";
                    item.Tag = near;
                    item.Enabled = near != null;
                    item.Text = near != null ? string.Format("{0} (vector {1}, {2} long, {3} away)", name, near.Node, ORE.Units.Length(near.Length, 0), ORE.Units.Length(near.Distance, 0))
                        : name + (selection.ContextGround == null ? " (no ground under the pointer)" : " (none in this route)");
                }
            };
            ObjectMenu.Opening += (s, e) =>
            {
                var spiking = ORE.SpikeTool.Running;
                spikePause.Visible = spikeStop.Visible = spikeCancel.Visible = spiking;
                var focus = Viewer.EditorSelection?.Focus;
                createSwitch.Visible = ORE.EditorSettings.Current.GetBool("experimentalDynamicSwitch", true) && focus != null && Viewer.EditorSelection.CanTakeSwitch(focus); // EXPERIMENTAL-SPIKESWITCH
                oneObject.Visible = !spiking && focus != null && Viewer.EditorSelection.CanMakeOneObject(focus); // EXPERIMENTAL-SPIKESWITCH
                spikeStart.Visible = !spiking;
                spikeStart.Text = "Spike path: S&tart (" + ORE.SpikeTool.Kind.ToString().ToLowerInvariant() + ")";
                spikePause.Text = ORE.SpikeTool.Paused ? "Spike path: &Resume" : "Spike path: &Pause";
            };
            // The clicked object first, then its place, the library and the ground under the pointer; Delete on its own (user, 12-25).
            var node = TrackNodeItems();
            var gap = GapObjectItems();
            var trackEdits = TrackEditItems();
            var trackMenu = new System.Windows.Forms.ToolStripMenuItem("&Track");
            trackMenu.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[]
            {
                node.SelectNode, node.SelectNext, node.SelectPrevious, node.Profile, new System.Windows.Forms.ToolStripSeparator(),
                gap.Replace, new System.Windows.Forms.ToolStripSeparator(),
                trackEdits.SmoothCurve, trackEdits.SmoothAngle, trackEdits.FollowTerrain, trackEdits.Straighten, trackEdits.Grade, new System.Windows.Forms.ToolStripSeparator(),
                trackEdits.CutFill, trackEdits.ToTrack,
            });
            var poseMenu = new System.Windows.Forms.ToolStripMenuItem("Position and r&otation");
            poseMenu.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] { copyPosition, copyRotation, copyBoth, new System.Windows.Forms.ToolStripSeparator(), pastePose });
            var hereMenu = new System.Windows.Forms.ToolStripMenuItem("&Here") { ToolTipText = "At the ground under the pointer" };
            hereMenu.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[]
            {
                paint, addSound, gap.Posts, new System.Windows.Forms.ToolStripSeparator(),
                gap.MeasureFrom, gap.MeasureTo, gap.MeasureClear, new System.Windows.Forms.ToolStripSeparator(),
                saveLocation,
            });
            void Group(params System.Windows.Forms.ToolStripItem[] items)
            {
                if (ObjectMenu.Items.Count > 0) ObjectMenu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
                ObjectMenu.Items.AddRange(items);
            }
            Group(properties, trackItems);
            Group(throwSwitch, signalAspect, crossing);
            Group(trackMenu);
            SpikeMenuItems.UnionWith(new System.Windows.Forms.ToolStripItem[] { spikeStart, spikePause, spikeStop, spikeCancel, editSpline, editJoined, createSwitch });
            Group(spikeStart, spikePause, spikeStop, spikeCancel, editSpline, editJoined, createSwitch, oneObject, trackProfile); // spike path and dynamic track together // EXPERIMENTAL-SPIKESWITCH: createSwitch, oneObject
            Group(align, rotate90, poseMenu, animate);
            Group(pick, favorite);
            Group(hereMenu);
            var hide = new System.Windows.Forms.ToolStripMenuItem("Hide ob&ject", null, (s, e) => HideSelected())
            {
                ToolTipText = "Leaves it out of the 3D view until View > Restore hidden objects or until the route is closed or reopened. Nothing is deleted or saved."
            };
            ObjectMenu.Opening += (s, e) =>
            {
                int selected;
                lock (Viewer.EditorSelection.Lock) selected = Viewer.EditorSelection.Selected.Count;
                hide.Enabled = selected > 0;
                hide.Text = selected > 1 ? "Hide " + selected + " ob&jects" : "Hide ob&ject";
            };
            Group(hide);
            Group(delete);
            ObjectMenu.Opened += (s, e) => ObjectSelection.MenuOpen = true;
            ObjectMenu.Closed += (s, e) =>
            {
                System.Threading.Interlocked.Exchange(ref ObjectSelection.IgnoreClicksUntil, DateTime.UtcNow.AddMilliseconds(300).Ticks);
                ObjectSelection.MenuOpen = false;
            };
            ObjectMenu.Opening += (s, e) =>
            {
                var selection = Viewer.EditorSelection;
                int count;
                bool anyDeletable;
                lock (selection.Lock)
                {
                    count = selection.Selected.Count;
                    anyDeletable = selection.Selected.Any(o => !o.IsTrackLocked || TdbSession.CanDeleteRoad(o) || o.Source is SoundSourceObj);
                }
                EditorObject focus;
                lock (selection.Lock)
                    focus = selection.Focus;
                var junction = Switches.JunctionOf(Viewer, focus);
                var heads = SignalControl.HeadsOf(Viewer, focus);
                var crossingItems = LevelCrossingControl.ItemsOf(Viewer, focus);
                throwSwitch.Visible = junction != null;
                signalAspect.Visible = heads.Count > 0;
                crossing.Visible = crossingItems.Count > 0;
                crossing.Text = LevelCrossingControl.AnyClosed(crossingItems) ? "&Open level crossing" : "&Close level crossing";
                signalAspect.DropDownItems.Clear();
                foreach (var aspect in SignalControl.AspectsOf(heads))
                {
                    var item = new System.Windows.Forms.ToolStripMenuItem(SignalControl.Name(aspect)) { Checked = heads[0].state == aspect };
                    var chosen = aspect;
                    item.Click += (s2, e2) =>
                    {
                        foreach (var head in heads)
                            SignalControl.SetAspect(head, chosen);
                        var stopped = 0;
                        if (chosen != MstsSignalAspect.STOP && Viewer.EditorSignalPaths != null)
                            foreach (var signal in heads.Select(h => h.mainSignal).Where(m => m != null).Distinct().ToList())
                                stopped += Viewer.EditorSignalPaths.StopConflicting(signal);
                        Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Signal set to " + SignalControl.Name(chosen)
                            + (stopped > 0 ? ", " + stopped + " conflicting signal" + (stopped > 1 ? "s" : "") + " set to Stop" : ""));
                    };
                    signalAspect.DropDownItems.Add(item);
                }
                if (junction != null)
                    throwSwitch.Text = Switches.IsDiverging(Viewer, junction) ? "Set switch to &main route" : "Set switch to &diverging route";
                var itemFlag = selection.FlagFocus;
                properties.Enabled = count > 0 || itemFlag != null;
                delete.Enabled = anyDeletable || itemFlag != null;
                addSound.Enabled = selection.ContextGround != null;
                delete.Text = itemFlag != null ? "&Delete track item " + itemFlag.Label : count > 1 ? "&Delete " + count + " objects" : "&Delete";
                bool anyMovable;
                lock (selection.Lock)
                    anyMovable = selection.Selected.Any(o => ObjectSelection.Movable(o) && !o.IsSound);
                align.Enabled = anyMovable;
                rotate90.Enabled = anyMovable;
                var hasPose = focus?.Source?.Position != null && !focus.IsSound;
                pick.Visible = focus?.Source != null && !focus.IsSound;
                pick.Enabled = focus?.Source != null && ORE.PlaceTool.EntryFor(focus.Source) != null;
                copyPosition.Enabled = copyRotation.Enabled = copyBoth.Enabled = hasPose;
                var clip = ObjectSelection.PoseClip;
                pastePose.Enabled = (clip.HasPosition || clip.HasRotation) && anyMovable;
                pastePose.Text = clip.HasPosition && clip.HasRotation ? "Paste position+rotation" : clip.HasRotation ? "Paste rotation" : clip.HasPosition ? "Paste position" : "Paste position/rotation";
                trackItems.Visible = ObjectSelection.IsItemObject(focus);
                var animateFocus = ObjectSelection.CanAnimate(focus);
                animate.Visible = animateFocus;
                animate.Checked = animateFocus && ObjectSelection.IsAnimated(focus);
                var spline = selection.SplineOf(focus);
                editSpline.Visible = spline != null;
                editSpline.Tag = spline;
                var joinedPaths = spline == null || ORE.SpikeTool.Running ? 0 : selection.JoinedPaths(spline).Count;
                editJoined.Visible = joinedPaths > 1;
                editJoined.Text = "Edit &joined spike paths (" + joinedPaths + ")";
                var profileTargets = selection.ProfileTargets();
                trackProfile.Visible = profileTargets.Count > 0;
                trackProfile.DropDownItems.Clear();
                if (profileTargets.Count > 0)
                {
                    var road = profileTargets[0].Source is DyntrackObj firstDyn && firstDyn.IsRoad;
                    var names = new List<string> { null };
                    names.AddRange(selection.ProfileNames(road));
                    var current = (profileTargets[0].Source as DyntrackObj)?.ShapeTemplate;
                    foreach (var name in names)
                    {
                        var chosen = name;
                        var item = new System.Windows.Forms.ToolStripMenuItem(name ?? "(route default)")
                        {
                            Checked = name == null ? string.IsNullOrEmpty(current) || current.Equals("DEFAULT", StringComparison.OrdinalIgnoreCase) : string.Equals(name, current, StringComparison.OrdinalIgnoreCase)
                        };
                        item.Click += (s2, e2) =>
                        {
                            var problem = selection.SetProfile(selection.ProfileTargets(), chosen);
                            Viewer.Simulator.Confirmer?.Message(problem == null ? ConfirmLevel.Information : ConfirmLevel.Warning,
                                problem ?? "Track profile " + (chosen ?? "(route default)") + " set on " + profileTargets.Count + " dynamic track" + (profileTargets.Count == 1 ? "" : "s"));
                        };
                        trackProfile.DropDownItems.Add(item);
                    }
                }
                var favoriteEntry = focus?.Source != null ? ORE.PlaceTool.EntryFor(focus.Source) : null;
                favorite.Visible = favoriteEntry != null;
                favorite.Tag = favoriteEntry;
                if (favoriteEntry != null)
                    favorite.Text = ORE.PlaceTool.Lists.IsFavorite(favoriteEntry.Key) ? "Remove from &favorites" : "Add to &favorites";
                foreach (var item in new[] { trackEdits.SmoothCurve, trackEdits.SmoothAngle, trackEdits.FollowTerrain, trackEdits.Straighten, trackEdits.Grade, trackEdits.CutFill, trackEdits.ToTrack })
                    item.Available = selection.AnyTrackSelected;
                // Last, when every item knows whether it shows.
                trackMenu.Available = ORE.MenuGroups.Tidy(trackMenu.DropDownItems);
                ORE.MenuGroups.Tidy(hereMenu.DropDownItems);
                ORE.MenuGroups.Tidy(ObjectMenu.Items);
            };
        }

        /// <summary>Track shapes named in tsection.dat (global + route), listed for track laying as MSTS RE does.</summary>
        List<ORE.Formats.TrackShapeInfo> TrackShapeInfos() =>
            Viewer.Simulator.TSectionDat?.TrackShapes?.Values.Where(t => t.FileName != null).Select(t => new ORE.Formats.TrackShapeInfo
            {
                FileName = t.FileName,
                Index = t.ShapeIndex,
                Road = t.RoadShape,
                Junction = t.SectionIdxs != null && t.SectionIdxs.Length >= 2
                    && t.SectionIdxs.All(p => Math.Abs(p.X - t.SectionIdxs[0].X) < 0.01 && Math.Abs(p.Y - t.SectionIdxs[0].Y) < 0.01 && Math.Abs(p.Z - t.SectionIdxs[0].Z) < 0.01),
            }).ToList();

        /// <summary>P2: the Object Placement panel, docked at the side from the dockSide setting (floating when the 3D
        /// view is not in a panel). The route's library and favorites load in the background.</summary>
        void CreatePlacementPanel()
        {
            ORE.PlaceTool.LoadDefaults();
            var routePath = Start.RoutePath;
            // Track shapes named in tsection.dat (global + route), listed for track laying as MSTS RE does.
            var trackShapes = TrackShapeInfos();
            System.Threading.Tasks.Task.Run(() => ORE.PlaceTool.LoadRoute(routePath, trackShapes));
            PlacementPanel = new ORE.PlacementPanel(Viewer) { ViewShape = ShowShapeViewer };
            try
            {
                ORE.TerrainSession.Open(Start.RoutePath);
                TerrainPanel = new ORE.TerrainPanel(Viewer.EditorSelection);
            }
            catch (Exception error)
            {
                Trace.TraceWarning("ORE terrain pane: {0}", error);
            }
            // One tabbed pane (user, 12-22): Objects, Terrain, Height and Map.
            ToolPane = new ORE.ToolTabs(PlacementPanel, TerrainPanel, () => new ORE.ImportHeightsPanel(ToolTileHere, Tell), MakeMapImagery);
            ORE.TileJobs.Reset();
            ORE.TileJobs.HeightSettings = ToolPane.HeightChoice;
            ORE.TileJobs.ImagerySettings = ToolPane.ImageryChoice;
            ORE.TileJobs.TabsBusy = () => ToolPane.Working;
            ORE.TileJobs.Tell = Tell;
            ORE.TileJobs.TakeBack(Start.RoutePath);
            ORE.OsmTool.Reset(); ORE.OsmTool.Tell = Tell; // EXPERIMENTAL-OSM
            LibraryHost = new ORE.EditorLayout.DockHost(ToolPane, "Tools", "Library", 0, "dockSide") { DefaultFloatSize = new System.Drawing.Size(500, 700) };
            LibraryHost.VisibleChanged += visible => ToolPane.PaneShown(visible);
            PlacementPanel.SetHost(LibraryHost);
            EditWindow.MakePane(2, "propertiesDockSide").DefaultFloatSize = new System.Drawing.Size(PositionWindow.PreferredSize.Width + 24, 560); // user: as narrow as the Position window
            PositionWindow.MakePane(3, "positionDockSide", GameForm).ShowSaved();
            ORE.SpikeTool.LoadDefaults();
            SpikePanel = new ORE.SpikePanel(Viewer.EditorSelection);
            SpikeHost = new ORE.EditorLayout.DockHost(SpikePanel, "Spike path", "Spike", 1, "spikeDockSide") { DefaultFloatSize = new System.Drawing.Size(360, 560) };
            ORE.ConsistTool.Open(Start.RoutePath);
            ConsistHost = new ORE.EditorLayout.DockHost(new ORE.ConsistPanel(Viewer.EditorSelection, Viewer.Simulator.BasePath), "Consist on track", "Consist", 6, "consistDockSide") { DefaultFloatSize = new System.Drawing.Size(340, 460) };
            // User: editing spikes (Start, Smooth, Edit spike path) always brings up the Spike path pane.
            ORE.SpikeTool.Started += () =>
            {
                // Afterwards, so that the menu or button that started it has finished with the focus.
                GameForm.BeginInvoke((Action)(() =>
                {
                    ShowSpikePanel(false);
                    ORE.EditorLayout.ActivateView();
                }));
            };
            try
            {
                PlanView = new ORE.PlanView(Viewer.EditorSelection, Start.RoutePath, CameraPlace, MoveCameraFromPlan, ShowTopoOffset) { ShiftTiles = tiles => ShowTileShift(tiles) };
                PlanHost = new ORE.EditorLayout.DockHost(PlanView, "Plan view", "Plan", 5, "planViewDockSide") { DefaultFloatSize = new System.Drawing.Size(560, 560) };
            }
            catch (Exception error)
            {
                Trace.TraceWarning("ORE plan view: {0}", error);
            }
            if (ORE.EditorSettings.Current.GetBool("showPlacementPanel", true))
                LibraryHost.ShowSaved();
            // P6: the saved layout (open panes, sides, sizes; the route's own when ticked). The tool pane
            // opens on its Objects page, so terrain mode is off at the start.
            ORE.LayoutManager.RestoreAtStart(Start.RoutePath);
            ORE.EditorLayout.KeepViewLast();
        }

        /// <summary>Camera place for the plan view (tile, metres in the tile, heading), or null.</summary>
        (int, int, float, float, float)? CameraPlace()
        {
            var camera = Viewer.EditorCamera;
            if (camera == null) return null;
            var at = camera.Location;
            return (at.TileX, at.TileZ, at.Location.X, at.Location.Z, camera.HeadingDegrees);
        }

        /// <summary>Plan view double-click: camera over that place, same height above ground, heading and pitch.</summary>
        void MoveCameraFromPlan(int tileX, int tileZ, float x, float z)
        {
            var camera = Viewer.EditorCamera;
            if (camera == null) return;
            var here = camera.CurrentAsSaved("plan view");
            camera.JumpTo(new ORE.OreStartLocation
            {
                HasStart = true, TileX = tileX, TileZ = tileZ, X = x, Z = z,
                Y = here.Y, HasHeading = true, HeadingDeg = here.HeadingDeg, HasPitch = true, PitchDeg = here.PitchDeg,
                Description = "Plan view",
            });
        }

        /// <summary>View > Windows > Show all: every pane, Properties and Warnings.</summary>
        void ShowAllWindows()
        {
            foreach (var host in ORE.EditorLayout.AllHosts.OrderBy(h => h.Order))
                if (!host.Visible) host.ShowSaved();
            if (!WarningsWindow.Visible) WarningsWindow.ShowDocked();
            ShowEditWindow();
            ORE.EditorLayout.KeepViewLast();
        }

        void TogglePlanView()
        {
            if (PlanHost == null) return;
            PlanHost.Toggle();
        }

        /// <summary>Tools > Consist on track / View > Windows: show the pane (hide it when shown and asked to toggle).</summary>
        void ShowConsist(bool toggle)
        {
            if (ConsistHost == null) return;
            if (toggle && ConsistHost.Visible) ConsistHost.Hide();
            else if (!ConsistHost.Visible) ConsistHost.ShowSaved();
            ORE.EditorLayout.KeepViewLast();
            Game.RenderProcess.EditorResizeRequested = true;
        }

        /// <summary>Tools > Spike path / View > Spike path: show the pane (hide it when shown and asked to toggle).</summary>
        void ShowSpikePanel(bool toggle)
        {
            if (SpikeHost == null) return;
            if (toggle && SpikeHost.Visible)
                SpikeHost.Hide();
            else if (!toggle && SpikeHost.Visible)
                return;
            else
            {
                SpikePanel.Reload();
                SpikeHost.ShowSaved();
            }
            ORE.EditorLayout.KeepViewLast();
            Game.RenderProcess.EditorResizeRequested = true;
        }

        int CursorShown;   // 0 = arrow, 1 = move, 2 = brush, 3 = cross

        /// <summary>UI thread: B, or the button on the Terrain page. On = the Terrain page is shown and its tool takes the clicks.</summary>
        public void ToggleBrush()
        {
            if (ORE.TerrainSession.Active)
            {
                ORE.TerrainSession.Active = false;
                ORE.TerrainSession.NotifyChanged();
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Brush off: clicks select objects again");
                return;
            }
            ShowTools(ORE.ToolPage.Terrain);
            if (ORE.TerrainSession.Store == null) { ORE.TerrainSession.NotifyChanged(); return; }
            if (ORE.PlaceTool.Mode != ORE.ToolMode.Select)
            {
                ORE.PlaceTool.Mode = ORE.ToolMode.Select;
                ORE.PlaceTool.NotifyChanged();
            }
            ORE.TerrainSession.Active = true;
            ORE.TerrainSession.NotifyChanged();
            var tool = ORE.TerrainSession.Tool;
            var with = tool == ORE.TerrainToolKind.Materials ? " (" + (ORE.TerrainSession.Eraser ? "eraser" : ORE.TerrainSession.Material == 0 ? "imagery" : ORE.TerrainSession.Materials?.Find(ORE.TerrainSession.Material)?.Name ?? "no material") + (ORE.TerrainSession.PaintLine ? ", line" : "") + ")"
                : tool == ORE.TerrainToolKind.Patch ? " (" + (!string.IsNullOrEmpty(ORE.TerrainSession.PutTexture) ? ORE.TerrainSession.PutTexture : ORE.TerrainSession.Picked?.Texture ?? "no texture yet") + ")" : "";
            Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Brush on: " + tool + with + ". " + ORE.EditorKeys.BindingText("BrushToggle") + " turns it off");
        }

        /// <summary>UI thread, every frame: the brush while terrain mode is on, the 3-axis move pointer over something that can be
        /// moved (MoveGizmo.cs).</summary>
        void UpdateMoveCursor(ObjectSelection selection)
        {
            var want = 0;
            if (selection != null && selection.WantMoveCursor) want = 1;
            if (ORE.TerrainSession.Active)
                want = ORE.TerrainSession.Tool == ORE.TerrainToolKind.Samples || ORE.TerrainSession.Tool == ORE.TerrainToolKind.Holes ? 3 : 2;
            if (want == CursorShown) return;
            CursorShown = want;
            try
            {
                var target = ORE.EditorLayout.RenderPanel ?? (System.Windows.Forms.Control)GameForm;
                target.Cursor = want == 1 ? ObjectSelection.MoveCursor : want == 2 ? ObjectSelection.BrushCursor : want == 3 ? System.Windows.Forms.Cursors.Cross : System.Windows.Forms.Cursors.Default;
            }
            catch (Exception error)
            {
                Trace.TraceWarning("ORE cursor: {0}", error.Message);
            }
        }

        /// <summary>Tools > Smooth curve / Smooth angle / Straighten track on the selected run.</summary>
        void SmoothSelected(ORE.SpikeMode mode)
        {
            // Fixed pieces stay fixed pieces (user); only a single run that is all dynamic track is laid anew.
            if (mode == ORE.SpikeMode.SmoothAngle && Viewer.EditorSelection?.SelectedPieces() is List<ORE.TrackDb.TrackPiece> run && TdbSession.Catalog != null && (run.Any(p => !p.IsDynamic) || Viewer.EditorSelection.SeveralLines()))
            {
                SmoothAngleOfPieces();
                return;
            }
            var name = mode == ORE.SpikeMode.Straighten ? "Straighten track: " : "Smooth: ";
            var problem = Viewer.EditorSelection == null ? "No selection." : Viewer.EditorSelection.BeginSmooth(mode);
            if (problem != null)
            {
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, name + problem);
                return;
            }
            ShowSpikePanel(false);
            Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, name + (Viewer.EditorSelection.SmoothNote is string note ? note + ". Adjust" : "adjust") + (mode == ORE.SpikeMode.Straighten ? " the end curve radius" : " the spikes") + " if you like, then Apply in the Spike path pane");
        }

        /// <summary>View > Windows: the tabbed tool pane (Objects, Terrain, Height, Map) on or off.</summary>
        void ToggleTools()
        {
            if (LibraryHost == null) return;
            LibraryHost.Toggle();
            ORE.EditorLayout.KeepViewLast();
            Game.RenderProcess.EditorResizeRequested = true;
        }

        /// <summary>Show one page of the tabbed tool pane, opening the pane when it is closed.</summary>
        void ShowTools(ORE.ToolPage page)
        {
            if (LibraryHost == null) return;
            if (!TerrainLoaded(page))
                Tell("The route's terrain is not loaded yet", true);
            ToolPane.Page = page;
            if (LibraryHost.Visible) return;
            LibraryHost.ShowSaved();
            ORE.EditorLayout.KeepViewLast();
            Game.RenderProcess.EditorResizeRequested = true;
        }

        /// <summary>P (Place mode on/off), R (rotate drag on/off), Ctrl+G (grid on/off), asked by the camera's key reading.</summary>
        void HandlePlacementKeys()
        {
            var camera = Viewer.EditorCamera;
            if (camera == null) return;
            if (camera.SelectModeRequested)
            {
                camera.SelectModeRequested = false;
                ORE.PlaceTool.Mode = ORE.ToolMode.Select;
                ORE.PlaceTool.NotifyChanged();
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, ORE.PlaceTool.ModeText);
            }
            if (camera.PlaceModeRequested)
            {
                camera.PlaceModeRequested = false;
                if (Viewer.EditorSelection?.StartSpikeEntry() == true) return;
                if (ORE.PlaceTool.Entry != null)
                {
                    ORE.PlaceTool.Repeat = false;
                    ORE.PlaceTool.Mode = ORE.ToolMode.Place;
                }
                else
                    Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Choose an entry in the Object library first");
                ORE.PlaceTool.NotifyChanged();
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, ORE.PlaceTool.ModeText);
            }
            if (camera.TogglePlaceRequested || camera.TogglePlaceRepeatRequested)
            {
                // P = one placement, Alt+P = the piece stays ready. In Place mode: P ends it, Alt+P changes one to many and ends many.
                var repeat = camera.TogglePlaceRepeatRequested;
                camera.TogglePlaceRequested = camera.TogglePlaceRepeatRequested = false;
                if (ORE.PlaceTool.Mode == ORE.ToolMode.Place && (!repeat || ORE.PlaceTool.Repeat))
                    ORE.PlaceTool.Mode = ORE.ToolMode.Select;
                else if (Viewer.EditorSelection?.StartSpikeEntry() == true)
                    return;
                else if (ORE.PlaceTool.Entry != null)
                {
                    ORE.PlaceTool.Repeat = repeat;
                    ORE.PlaceTool.Mode = ORE.ToolMode.Place;
                }
                else
                {
                    Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Choose an entry on the Objects page first");
                    ShowTools(ORE.ToolPage.Objects);
                }
                ORE.PlaceTool.NotifyChanged();
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, ORE.PlaceTool.ModeText);
            }
            if (camera.ToggleRotateDragRequested)
            {
                camera.ToggleRotateDragRequested = false;
                ORE.PlaceTool.Mode = ORE.PlaceTool.Mode == ORE.ToolMode.RotateDrag ? ORE.ToolMode.Select : ORE.ToolMode.RotateDrag;
                ORE.PlaceTool.NotifyChanged();
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, ORE.PlaceTool.ModeText);
            }
            if (camera.ToggleGridRequested)
            {
                camera.ToggleGridRequested = false;
                if (ORE.PlaceTool.ShowSnapOptions) {
                ORE.PlaceTool.Grid = !ORE.PlaceTool.Grid;
                ORE.PlaceTool.NotifyChanged();
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Grid " + (ORE.PlaceTool.Grid ? "on (" + ORE.PlaceTool.GridSize + " m)" : "off"));
                }
            }
        }

        /// <summary>Object menu: throw the focused junction track piece (a viewing aid; nothing is saved).</summary>
        void ThrowFocusedSwitch()
        {
            var selection = Viewer.EditorSelection;
            EditorObject focus;
            lock (selection.Lock)
                focus = selection.Focus;
            var junction = Switches.JunctionOf(Viewer, focus);
            if (junction == null)
                return;
            if (Switches.Blocked(Viewer, junction)) return;
            var diverging = Switches.Throw(Viewer, junction);
            Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Switch set to " + (diverging ? "diverging route" : "main route"));
        }

        /// <summary>Signals menu: every signal head to clear (least restrictive) or stop (most restrictive).</summary>
        void SetAllSignals(bool clear)
        {
            var count = SignalControl.SetAll(Viewer, clear);
            Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, string.Format("{0} signal heads set to {1}", count, clear ? "clear" : "stop"));
        }

        /// <summary>Show the Edit window for the focused object.</summary>
        ORE.ItemFlagWindow ItemFlagWindow;

        /// <summary>Properties of the item clicked at its flag. False when no such item is selected.</summary>
        bool ShowItemFlag(bool toggle)
        {
            if (Viewer.EditorSelection?.FlagFocus == null) return false;
            if (toggle && ItemFlagWindow != null && !ItemFlagWindow.IsDisposed && ItemFlagWindow.Visible) { ItemFlagWindow.Close(); return true; }
            RunGuarded(() =>
            {
                if (ItemFlagWindow == null || ItemFlagWindow.IsDisposed)
                {
                    ItemFlagWindow = new ORE.ItemFlagWindow(Viewer.EditorSelection, DeleteSelected);
                    ItemFlagWindow.Show(GameForm);
                }
                ItemFlagWindow.Activate();
            });
            return true;
        }

        public void ShowEditWindow()
        {
            if (ShowItemFlag(false)) return;
            EditWindow?.ShowNear();
        }

        ORE.TrackItemWindow TrackItemWindow;

        /// <summary>Tools > Auto-place signals (P4): preview list with ticks, then place the ticked ones.</summary>
        void AutoPlaceSignals()
        {
            var selection = Viewer.EditorSelection;
            if (selection == null || !TdbReadyFor("Auto-place signals")) return;
            var entry = ORE.PlaceTool.Entry;
            if (TrackItemLibrary.KindOf(entry) != ItemKind.Signal)
            {
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Choose a signal in the Object placement library (class \"(Signals)\") first");
                return;
            }
            RunGuarded(() =>
            {
                using (var form = new System.Windows.Forms.Form
                {
                    Text = "Auto-place signals: " + entry.DisplayName,
                    Size = new System.Drawing.Size(680, 480),
                    StartPosition = System.Windows.Forms.FormStartPosition.CenterParent,
                    ShowInTaskbar = false,
                    Font = new System.Drawing.Font("Segoe UI", 9f),
                })
                {
                    var list = new System.Windows.Forms.CheckedListBox { Dock = System.Windows.Forms.DockStyle.Fill, CheckOnClick = true };
                    var top = new System.Windows.Forms.FlowLayoutPanel { Dock = System.Windows.Forms.DockStyle.Top, Height = 32 };
                    var junctions = new System.Windows.Forms.CheckBox { Text = "Before facing junctions", Checked = true, AutoSize = true };
                    var platforms = new System.Windows.Forms.CheckBox { Text = "Past platform ends", Checked = true, AutoSize = true };
                    var primary = new System.Windows.Forms.CheckBox { Text = "Primary head only", Checked = false, AutoSize = true };
                    top.Controls.AddRange(new System.Windows.Forms.Control[] { junctions, platforms, primary });
                    var bottom = new System.Windows.Forms.FlowLayoutPanel { Dock = System.Windows.Forms.DockStyle.Bottom, Height = 36, FlowDirection = System.Windows.Forms.FlowDirection.RightToLeft };
                    var place = new System.Windows.Forms.Button { Text = "Place ticked", AutoSize = true, DialogResult = System.Windows.Forms.DialogResult.OK };
                    var cancel = new System.Windows.Forms.Button { Text = "Cancel", AutoSize = true, DialogResult = System.Windows.Forms.DialogResult.Cancel };
                    var tickAll = new System.Windows.Forms.Button { Text = "Tick all", AutoSize = true };
                    var tickNone = new System.Windows.Forms.Button { Text = "Tick none", AutoSize = true };
                    var count = new System.Windows.Forms.Label { AutoSize = true, Padding = new System.Windows.Forms.Padding(0, 6, 12, 0) };
                    bottom.Controls.AddRange(new System.Windows.Forms.Control[] { place, cancel, tickNone, tickAll, count });
                    List<AutoSignalCandidate> candidates = null;
                    void Fill()
                    {
                        candidates = selection.FindAutoSignals(junctions.Checked, platforms.Checked);
                        list.Items.Clear();
                        foreach (var c in candidates) list.Items.Add(c, true);
                        count.Text = candidates.Count + " place(s) without a facing signal";
                    }
                    junctions.CheckedChanged += (s, e) => Fill();
                    platforms.CheckedChanged += (s, e) => Fill();
                    tickAll.Click += (s, e) => { for (var i = 0; i < list.Items.Count; i++) list.SetItemChecked(i, true); };
                    tickNone.Click += (s, e) => { for (var i = 0; i < list.Items.Count; i++) list.SetItemChecked(i, false); };
                    form.Controls.Add(list);
                    form.Controls.Add(top);
                    form.Controls.Add(bottom);
                    form.AcceptButton = place;
                    form.CancelButton = cancel;
                    Fill();
                    if (form.ShowDialog(GameForm) != System.Windows.Forms.DialogResult.OK) return;
                    for (var i = 0; i < candidates.Count; i++) candidates[i].Ticked = list.GetItemChecked(i);
                    var n = selection.PlaceAutoSignals(entry, candidates, primary.Checked);
                    Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, n + " signal(s) queued for placing (each one Undo step; Ctrl+S saves)");
                }
            });
        }

        /// <summary>Right-click > Track items / signal links (P4).</summary>
        public void ShowTrackItemWindow()
        {
            if (TrackItemWindow == null || TrackItemWindow.IsDisposed)
                TrackItemWindow = new ORE.TrackItemWindow(Viewer, GameForm);
            TrackItemWindow.ShowNear();
        }

        /// <summary>Edit > Copy: the selected objects into ORE's clipboard.</summary>
        public void CopySelected()
        {
            var selection = Viewer.EditorSelection;
            if (selection == null)
                return;
            var (copied, refused) = selection.CopySelected();
            // Ctrl+C with nothing selected near a turntable / transfer table turns it (Open Rails' key): no message.
            if (copied == 0 && refused == 0 && Viewer.Simulator.ActiveMovingTable != null)
                return;
            var text = copied == 0 && refused == 0 ? "Nothing selected to copy" : string.Format("Copied {0} object(s)", copied);
            if (refused > 0)
                text += string.Format("; {0} not copied (track pieces and objects with track database items can't be copied)", refused);
            Viewer.Simulator.Confirmer?.Message(refused > 0 ? ConfirmLevel.Warning : ConfirmLevel.Information, text);
        }

        /// <summary>Edit > Cut: copy, then delete what was copied.</summary>
        public void CutSelected()
        {
            var selection = Viewer.EditorSelection;
            if (selection == null)
                return;
            var (copied, refused) = selection.CopySelected();
            if (copied == 0)
            {
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, refused > 0 ? "Nothing cut: track pieces and objects with track database items can't be cut" : "Nothing selected to cut");
                return;
            }
            // Only what was copied is deleted.
            lock (selection.Lock)
                selection.Selected.RemoveAll(o => !ObjectSelection.CanCopy(o));
            DeleteSelected();
        }

        /// <summary>Edit > Paste: on the ground under the mouse pointer (or the middle of the 3D view).</summary>
        public void Paste()
        {
            var selection = Viewer.EditorSelection;
            if (selection == null || selection.ClipboardCount == 0)
            {
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Nothing to paste (Edit > Copy first)");
                return;
            }
            var mouse = ORE.EditorLayout.ViewPointFromScreen(System.Windows.Forms.Control.MousePosition);
            var view = Viewer.DefaultViewport;
            var inside = mouse.X >= 0 && mouse.Y >= ObjectSelection.TopMarginPixels && mouse.X < view.Width && mouse.Y < view.Height;
            var ground = inside ? selection.GroundAtScreen(mouse.X, mouse.Y) : null;
            if (ground == null)
                ground = selection.GroundAtScreen(view.Width / 2, view.Height / 2);
            if (ground == null)
            {
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "No ground under the pointer or the middle of the view to paste on");
                return;
            }
            var (pasted, problems) = selection.PasteAt(ground.Value);
            foreach (var problem in problems)
                Trace.TraceWarning("ORE paste: {0}", problem);
            var text = string.Format("Pasted {0} object(s) - Ctrl+S saves", pasted);
            if (problems.Count > 0)
                text += string.Format("; {0} not pasted (see Warnings, F10)", problems.Count);
            Viewer.Simulator.Confirmer?.Message(problems.Count > 0 ? ConfirmLevel.Warning : ConfirmLevel.Information, text);
        }

        /// <summary>Right-click > Hide object: the selection goes out of the 3D view, not out of the route.</summary>
        void HideSelected()
        {
            var hidden = Viewer.EditorSelection?.HideSelected() ?? 0;
            if (hidden > 0)
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, (hidden == 1 ? "1 object" : hidden + " objects") + " hidden. View > Restore hidden objects");
        }

        /// <summary>Right-click > Here > Paint > Pick for painting: the ground there becomes the material, and the brush is ready.</summary>
        void PickForPainting()
        {
            ORE.TerrainSession.Tool = ORE.TerrainToolKind.Materials;
            if (!ORE.TerrainSession.Active) ToggleBrush();
            else ORE.TerrainSession.NotifyChanged();
            RunGuarded(() => Viewer.EditorSelection?.CaptureAtContext());
        }

        void RestoreHidden()
        {
            var back = Viewer.EditorSelection?.RestoreHidden() ?? 0;
            if (back > 0)
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, (back == 1 ? "1 hidden object" : back + " hidden objects") + " shown again");
        }

        /// <summary>Edit > Delete: the selected objects (TrackObj / DynTrack are locked until the TDB can be recalculated).</summary>
        public void DeleteSelected()
        {
            var selection = Viewer.EditorSelection;
            if (selection == null)
                return;
            // User: while spiking, Del removes the selected spike only (it deleted the edited path's pieces before).
            if (ORE.SpikeTool.Running)
                return;
            if (selection.FlagFocus != null)
            {
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, selection.DeleteFlagFocus());
                return;
            }
            System.Collections.Generic.List<(SoundSourceObj, int, int)> sounds;
            System.Collections.Generic.List<EditorObject> regions;
            lock (selection.Lock)
            {
                sounds = selection.Selected.Where(o => o.Source is SoundSourceObj && !o.Deleted).Select(o => ((SoundSourceObj)o.Source, o.TileX, o.TileZ)).ToList();
                regions = selection.Selected.Where(o => o.Source is SoundRegionObj && !o.Deleted).ToList();
            }
            var (deleted, refused) = selection.DeleteSelected(out var roads);
            if (sounds.Count > 0)
                deleted += WorldSoundEdits.DeleteSources(sounds);
            if (regions.Count > 0)
            {
                // P4: the .ws marker goes, its track items become placeholders (ids kept); one Undo step.
                var (gone, steps) = WorldSoundEdits.DeleteRegions(regions.Select(o => (((SoundRegionObj)o.Source).WsUid, o.TileX, o.TileZ)).ToList());
                deleted += gone;
                var itemUndo = gone > 0 ? selection.DeleteItemsOf(regions) : null;
                if (itemUndo != null) { EditHistory.Done(itemUndo); steps++; }
                if (steps > 1) EditHistory.CombineLast(steps, gone == 1 ? "delete sound region" : "delete " + gone + " sound regions");
                selection.RequestClearSelection();
            }
            var text = deleted == 0 && refused == 0 ? "Nothing selected to delete" : string.Format("Deleted {0} object(s)", deleted);
            if (roads > 0)
                text += roads == 1 ? "; the road's line goes out of the RDB" : string.Format("; the lines of {0} roads go out of the RDB", roads);
            if (refused > 0)
                text += string.Format("; {0} track piece(s) kept (in the track database: Z first)", refused);
            Viewer.Simulator.Confirmer?.Message(refused > 0 ? ConfirmLevel.Warning : ConfirmLevel.Information, text);
        }

        /// <summary>Edit > Undo.</summary>
        public void Undo()
        {
            if (Viewer.EditorSelection?.DropPaintLine() == true)
            {
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Line dropped, nothing painted");
                return;
            }
            TdbSession.FlushHistory();
            if (TdbSession.Working)
            {
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Undo waits until the track database rebuild or check has finished");
                return;
            }
            var description = EditHistory.UndoDescription;
            if (EditHistory.Undo())
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Undo " + description);
            else
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Nothing to undo");
        }

        /// <summary>Edit > Redo.</summary>
        public void Redo()
        {
            TdbSession.FlushHistory();
            if (TdbSession.Working)
            {
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Redo waits until the track database rebuild or check has finished");
                return;
            }
            var description = EditHistory.RedoDescription;
            if (EditHistory.Redo())
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Redo " + description);
            else
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Nothing to redo");
        }

        /// <summary>File > Save: write all unsaved object edits. Returns false when something was not saved.
        /// offerReopen: after the track database was written, reload it into the 3D view (not when leaving anyway).</summary>
        public bool Save() => Save(true);

        /// <summary>T1: true (and a message) when the route is open read-only.</summary>
        bool ReadOnlyStop()
        {
            if (!ORE.Formats.RouteAccess.ReadOnly) return false;
            AskModal(() => System.Windows.Forms.MessageBox.Show(GameForm, ORE.Formats.RouteAccess.Message + Environment.NewLine + Environment.NewLine + ORE.Formats.RouteAccess.HowTo, "ORE",
                System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Information));
            return true;
        }

        void ShowTitle()
        {
            Game.Window.Title = ORE.BuildInfo.Title("Other Route Editor") + " - " + Viewer.Simulator.RouteName + (ORE.Formats.RouteAccess.ReadOnly ? "  [read-only" + (ORE.Formats.RouteLock.Holder != null ? ": " + ORE.Formats.RouteLock.Holder.Who + " is editing" : "") + "]" : "")
                + (Orts.Viewer3D.OsmOverlay.Visible || Orts.Viewer3D.OsmOverlay.Railways ? "  |  Map " + ORE.Imagery.RailwayMap.OsmCredit : "") + (Orts.Viewer3D.OsmOverlay.Railways ? "; " + ORE.Imagery.RailwayMap.Credit : "")
                + (Orts.Viewer3D.OsmOverlay.Topo ? "  |  Map " + ORE.Imagery.TopoMaps.Credit : "");
            if (System.Windows.Forms.Control.FromHandle(Game.Window.Handle) is System.Windows.Forms.Form form) form.Text = Game.Window.Title;
        }

        public bool Save(bool offerReopen)
        {
            // Tiles of the plan view's queue are laid after the save, not in the middle of it.
            var held = ORE.TileJobs.Hold;
            ORE.TileJobs.Hold = true;
            try { return SaveAll(offerReopen); }
            finally { ORE.TileJobs.Hold = held; }
        }

        System.Windows.Forms.Timer LockNews;

        /// <summary>What the editing lock has to say (lost to another ORE, or free again) is found in the background and told here.</summary>
        void WatchLock()
        {
            LockNews = new System.Windows.Forms.Timer { Interval = 1000, Enabled = true };
            LockNews.Tick += (s, e) =>
            {
                var news = ORE.Formats.RouteLock.TakeNews();
                if (news == null || ExitConfirmed) return;
                ShowTitle();
                AskModal(() => System.Windows.Forms.MessageBox.Show(GameForm, news, "ORE", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Information));
            };
        }

        /// <summary>Before a save: true when the route's lock was lost and is not taken back.</summary>
        bool LockStop()
        {
            ORE.Formats.RouteLock.Check();
            if (!ORE.Formats.RouteLock.Blocked || !ORE.Formats.RouteLock.Lost) return false;
            ORE.Formats.RouteLock.TakeNews();
            var back = false;
            AskModal(() => { back = ORE.RouteLockQuestion.TakeBack(GameForm, Start.RoutePath); return System.Windows.Forms.DialogResult.OK; });
            ShowTitle();
            return !back;
        }

        bool SaveAll(bool offerReopen)
        {
            if (UnsavedCount > 0 && LockStop()) return false;
            if (ReadOnlyStop()) return false;
            if (UnsavedCount == 0)
            {
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Nothing to save");
                return true;
            }
            // Objects that a tile shift took over a border go to the tile they stand in (.w file, TDB and RDB).
            RunGuarded(() => Viewer.EditorSelection?.SettleShifted());
            if (!RunSaveChecks())
                return false;
            // User (12-22): World and Terrain can each be left out of this save; both ticked by default.
            var parts = AskSaveParts();
            if (parts == null)
                return false;
            var tsectionOk = SaveRouteTsection() && SaveSwitchShapes() && SaveOverlays(); // EXPERIMENTAL-SPIKESWITCH: SaveSwitchShapes
            var worldOk = tsectionOk && (!parts.Value.World || SaveWorld());
            var otherOk = SaveSounds() & SaveTurntables() & SaveSplines() & SavePaths() & SaveConsists() & (!parts.Value.Terrain || SaveTerrain());
            KeepQuadTree();
            var tdbOk = SaveTrackDatabase(offerReopen && worldOk && otherOk);
            var allOk = worldOk && otherOk && tdbOk;
            // The .w files that were written have the shift in them, whatever became of the others.
            try { ORE.TrackDb.TileShiftStore.Save(WorldEdits.Snapshot().Keys); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { Trace.TraceWarning("ORE save: the list of shifted tiles was not written: {0}", error.Message); }
            if (allOk)
                SaveReminder?.Saved();
            return allOk;
        }

        /// <summary>Save > choose World and / or Terrain (both ticked by default). Null = cancelled. Only asked when both have changes.</summary>
        (bool World, bool Terrain)? AskSaveParts()
        {
            var worldChanges = WorldEdits.EditedObjectCount + WorldSoundEdits.EditedCount;
            var terrainChanges = ORE.TerrainSession.UnsavedCount;
            if (worldChanges == 0 || terrainChanges == 0)
                return (worldChanges > 0 || TdbSession.UnsavedCount > 0, terrainChanges > 0);
            (bool, bool)? result = null;
            AskModal(() =>
            {
                using (var form = new System.Windows.Forms.Form
                {
                    Text = "ORE - save", FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog, StartPosition = System.Windows.Forms.FormStartPosition.CenterParent,
                    MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, AutoSize = true, AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowAndShrink, Padding = new System.Windows.Forms.Padding(12),
                })
                {
                    var panel = new System.Windows.Forms.FlowLayoutPanel { FlowDirection = System.Windows.Forms.FlowDirection.TopDown, AutoSize = true, WrapContents = false };
                    panel.Controls.Add(new System.Windows.Forms.Label { AutoSize = true, Text = "What to save now? Anything left out stays unsaved (Save again later)." });
                    var world = new System.Windows.Forms.CheckBox { AutoSize = true, Checked = true, Text = "World (" + worldChanges + " object / sound change(s) in the .w files)" };
                    var terrain = new System.Windows.Forms.CheckBox { AutoSize = true, Checked = true, Text = "Terrain (" + terrainChanges + " change(s): tiles, heights, textures, materials)" };
                    panel.Controls.Add(world); panel.Controls.Add(terrain);
                    panel.Controls.Add(new System.Windows.Forms.Label { AutoSize = true, MaximumSize = new System.Drawing.Size(420, 0), ForeColor = System.Drawing.SystemColors.GrayText,
                        Text = "Track database changes are saved with Save too. Leaving World out while the track database changes can leave the two out of step." });
                    var row = new System.Windows.Forms.FlowLayoutPanel { AutoSize = true, Margin = new System.Windows.Forms.Padding(0, 8, 0, 0) };
                    var ok = new System.Windows.Forms.Button { Text = "Save", AutoSize = true, DialogResult = System.Windows.Forms.DialogResult.OK };
                    var cancel = new System.Windows.Forms.Button { Text = "Cancel", AutoSize = true, DialogResult = System.Windows.Forms.DialogResult.Cancel };
                    row.Controls.Add(ok); row.Controls.Add(cancel);
                    panel.Controls.Add(row);
                    form.Controls.Add(panel);
                    form.AcceptButton = ok; form.CancelButton = cancel;
                    var answer = form.ShowDialog(GameForm);
                    if (answer == System.Windows.Forms.DialogResult.OK && (world.Checked || terrain.Checked))
                        result = (world.Checked, terrain.Checked);
                    return answer;
                }
            });
            if (result == null) return null;
            return result.Value;
        }

        /// <summary>P6 save checks before anything is written. False = don't save now.</summary>
        bool RunSaveChecks()
        {
            var routePath = Start.RoutePath;
            List<string> files;
            try { files = SaveChecks.TargetFiles(routePath); }
            catch (Exception error) { ORE.OreLog.Write("Save checks: file list failed: " + error.Message); files = new List<string>(); }
            var readOnly = SaveChecks.ReadOnlyFiles(files);
            if (readOnly.Count > 0)
            {
                var answer = AskModal(() => System.Windows.Forms.MessageBox.Show(GameForm,
                    "These files are read-only:" + Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, readOnly.Select(f => "  " + f).Take(20))
                    + (readOnly.Count > 20 ? Environment.NewLine + "  ... and " + (readOnly.Count - 20) + " more" : "") + Environment.NewLine + Environment.NewLine
                    + "Make them writable and save?" + Environment.NewLine + "(No = nothing is saved.)",
                    "ORE - read-only files", System.Windows.Forms.MessageBoxButtons.YesNo, System.Windows.Forms.MessageBoxIcon.Question));
                if (answer != System.Windows.Forms.DialogResult.Yes)
                    return false;
                try { SaveChecks.MakeWritable(readOnly); }
                catch (Exception error)
                {
                    ReportWindow.Show(GameForm, "ORE", "The files could not be made writable, so nothing was saved: " + error.Message, System.Windows.Forms.MessageBoxIcon.Warning);
                    return false;
                }
            }
            // Files that only go are not opened one by one: one that is in use stays, and the save says so.
            var leaving = ORE.Terrain.TileFileList.WaitingFiles;
            while (true)
            {
                var locked = SaveChecks.LockedFiles(files.Except(leaving, StringComparer.OrdinalIgnoreCase));
                if (locked.Count == 0) break;
                var answer = AskModal(() => System.Windows.Forms.MessageBox.Show(GameForm,
                    "Another program has these files open (Open Rails with this route loaded, or an editor):" + Environment.NewLine + Environment.NewLine
                    + string.Join(Environment.NewLine, locked.Select(f => "  " + f).Take(20)) + Environment.NewLine + Environment.NewLine + "Close it and press Retry, or Cancel to save later.",
                    "ORE - files in use", System.Windows.Forms.MessageBoxButtons.RetryCancel, System.Windows.Forms.MessageBoxIcon.Warning));
                if (answer != System.Windows.Forms.DialogResult.Retry)
                    return false;
            }
            List<SaveFinding> findings;
            try { findings = SaveChecks.Findings(Viewer.EditorSelection, routePath); }
            catch (Exception error)
            {
                ORE.OreLog.Write("Save checks failed (saving anyway): " + error);
                return true;
            }
            if (findings.Count == 0)
                return true;
            ORE.OreLog.Step("Save checks: " + findings.Count + " row(s): " + string.Join(" | ", findings.Select(f => f.Kind + ": " + f.Text)));
            SaveFinding goTo = null;
            var result = AskModal(() =>
            {
                using (var form = new SaveCheckForm(findings, () => SaveChecks.Findings(Viewer.EditorSelection, routePath)))
                {
                    var r = form.ShowDialog(GameForm);
                    goTo = form.GoTo;
                    return r;
                }
            });
            if (result == System.Windows.Forms.DialogResult.OK)
            {
                ORE.OreLog.Step("Save checks: saved with " + findings.Count(f => f.Ignored) + " ignored row(s)");
                return true;
            }
            if (goTo != null)
                Viewer.EditorCamera?.LookAt(new WorldLocation(goTo.TileX, goTo.TileZ, goTo.X, goTo.Y, goTo.Z));
            Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Not saved: fix the rows of the save check, or tick Ignore, then save again");
            return false;
        }

        /// <summary>Route menu: Properties (.trk).</summary>
        System.Windows.Forms.ToolStripMenuItem CreateRouteMenu()
        {
            var route = new System.Windows.Forms.ToolStripMenuItem("&Route");
            route.DropDownItems.Add(new System.Windows.Forms.ToolStripMenuItem("&Properties...", null, (s, e) => ShowRouteProperties())
            {
                ToolTipText = "The route's .trk: name, description, start, speed limit, gauge, electrification, tunnels, sounds (only changed fields are written, with a .bak)"
            });
            return route;
        }

        void ShowRouteProperties()
        {
            var trk = ORE.Formats.RouteTrkFile.Find(Start.RoutePath);
            if (trk == null)
            {
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Route properties: no .trk file in " + Start.RoutePath);
                return;
            }
            string result = null;
            AskModal(() =>
            {
                try
                {
                    using (var form = new ORE.RoutePropertiesForm(trk, () =>
                    {
                        var c = Viewer.EditorCamera?.Location;
                        return c == null ? "" : string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0} {1} {2:F2} {3:F2}", c.Value.TileX, c.Value.TileZ, c.Value.Location.X, c.Value.Location.Z);
                    }))
                    {
                        var r = form.ShowDialog(GameForm);
                        result = form.Result;
                        return r;
                    }
                }
                catch (Exception error)
                {
                    ReportWindow.Show(GameForm, "ORE", "The route file could not be read: " + error.Message, System.Windows.Forms.MessageBoxIcon.Warning);
                    return System.Windows.Forms.DialogResult.Cancel;
                }
            });
            if (result != null)
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, result);
        }

        /// <summary>Window menu: hide / show panes, reset, named layouts, per-route layout.</summary>
        System.Windows.Forms.ToolStripMenuItem CreateWindowMenu()
        {
            var window = new System.Windows.Forms.ToolStripMenuItem("&Window");
            var hideAll = new System.Windows.Forms.ToolStripMenuItem("&Hide all panes", null, (s, e) => ORE.LayoutManager.HideAll());
            var showAgain = new System.Windows.Forms.ToolStripMenuItem("&Show panes again", null, (s, e) => ORE.LayoutManager.ShowAgain()) { ToolTipText = "The panes Hide all closed; with none, every pane" };
            var reset = new System.Windows.Forms.ToolStripMenuItem("&Reset layout", null, (s, e) =>
            {
                ORE.LayoutManager.Reset("Library", "Position");
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Layout reset: Object placement and Position open, sizes and sides back to the defaults");
            });
            var saveAs = new System.Windows.Forms.ToolStripMenuItem("Save layout &as...", null, (s, e) => SaveNamedLayout());
            var layouts = new System.Windows.Forms.ToolStripMenuItem("&Layouts");
            var deleteLayouts = new System.Windows.Forms.ToolStripMenuItem("&Delete layout");
            var routeOnly = new System.Windows.Forms.ToolStripMenuItem("Layout for this route &only") { CheckOnClick = true, ToolTipText = "This route keeps its own layout in ORE-route.ini (used when it opens, saved when it closes); untick to use the global layout" };
            routeOnly.Click += (s, e) =>
            {
                try
                {
                    ORE.LayoutManager.SetRouteLayout(Start.RoutePath, routeOnly.Checked);
                    Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, routeOnly.Checked ? "This route now keeps its own layout" : "This route uses the global layout again");
                }
                catch (Exception error) { Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Route layout not changed: " + error.Message); }
            };
            window.DropDownOpening += (s, e) =>
            {
                layouts.DropDownItems.Clear();
                deleteLayouts.DropDownItems.Clear();
                foreach (var name in ORE.LayoutManager.Names())
                {
                    var n = name;
                    layouts.DropDownItems.Add(new System.Windows.Forms.ToolStripMenuItem(n.Replace("&", "&&"), null, (s2, e2) =>
                    {
                        if (!ORE.LayoutManager.ApplyNamed(n)) Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Layout " + n + " is empty");
                    }));
                    deleteLayouts.DropDownItems.Add(new System.Windows.Forms.ToolStripMenuItem(n.Replace("&", "&&"), null, (s2, e2) => ORE.LayoutManager.DeleteNamed(n)));
                }
                layouts.Enabled = deleteLayouts.Enabled = layouts.DropDownItems.Count > 0;
                try { routeOnly.Checked = ORE.LayoutManager.UsesRouteLayout(Start.RoutePath); } catch (Exception) { }
            };
            window.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] { hideAll, showAgain, reset, new System.Windows.Forms.ToolStripSeparator(), saveAs, layouts, deleteLayouts, new System.Windows.Forms.ToolStripSeparator(), routeOnly });
            return window;
        }

        void SaveNamedLayout()
        {
            string name = null;
            AskModal(() =>
            {
                using (var form = new System.Windows.Forms.Form { Text = "Save layout", FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog, StartPosition = System.Windows.Forms.FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, ClientSize = new System.Drawing.Size(340, 90) })
                {
                    var box = new System.Windows.Forms.TextBox { Left = 10, Top = 28, Width = 320 };
                    form.Controls.Add(new System.Windows.Forms.Label { Text = "Name (the same name replaces that layout):", Left = 10, Top = 8, AutoSize = true });
                    form.Controls.Add(box);
                    var ok = new System.Windows.Forms.Button { Text = "Save", Left = 170, Top = 58, DialogResult = System.Windows.Forms.DialogResult.OK };
                    var cancel = new System.Windows.Forms.Button { Text = "Cancel", Left = 255, Top = 58, DialogResult = System.Windows.Forms.DialogResult.Cancel };
                    form.Controls.Add(ok); form.Controls.Add(cancel);
                    form.AcceptButton = ok; form.CancelButton = cancel;
                    var r = form.ShowDialog(GameForm);
                    if (r == System.Windows.Forms.DialogResult.OK) name = box.Text;
                    return r;
                }
            });
            if (string.IsNullOrWhiteSpace(name)) return;
            try
            {
                var used = ORE.LayoutManager.SaveNamed(name);
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Layout saved as " + used + " (Window > Layouts)");
            }
            catch (Exception error) { Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Layout not saved: " + error.Message); }
        }

        /// <summary>Help menu: the live key list and KEYS.md.</summary>
        System.Windows.Forms.ToolStripMenuItem CreateHelpMenu()
        {
            var help = new System.Windows.Forms.ToolStripMenuItem("&Help");
            help.DropDownItems.Add(new System.Windows.Forms.ToolStripMenuItem("&Keys", null, (s, e) =>
                ReportWindow.Show(GameForm, "ORE - keys (" + ORE.EditorKeys.Preset + " preset" + (ORE.EditorKeys.UseOrtsCameraKeys ? ", Open Rails camera keys" : "") + ")", ORE.EditorKeys.KeyListText()))
            {
                ToolTipText = "Every editor command with its key now (File > Settings > Keys changes them)"
            });
            help.DropDownItems.Add(new System.Windows.Forms.ToolStripMenuItem("KEYS.&md (instructions)", null, (s, e) =>
            {
                var path = Path.Combine(ORE.ProgramFolders.Reference, "KEYS.md");
                try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
                catch (Exception error) { Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "KEYS.md not opened: " + error.Message); }
            }));
            return help;
        }

        /// <summary>P5: edited terrain tiles, TD index and terrainmaterials.dat.</summary>
        bool SaveTerrain()
        {
            if (ORE.TerrainSession.UnsavedCount == 0) return true;
            var (ok, backups, problem) = ORE.TerrainSession.Save((count, work) =>
                AskModal(() => ORE.ProgressWait.Run(GameForm, "Deleting the files of removed tiles", count, work)));
            ORE.TileJobs.Version++;   // the plan view takes the crosses off
            foreach (var backup in backups)
                ORE.OreLog.Step("Save: backup " + backup);
            if (ok)
            {
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Terrain saved" + ORE.TerrainSession.MergeNote);
                return true;
            }
            Trace.TraceWarning("ORE save: terrain: {0}", problem);
            ReportWindow.Show(GameForm, "ORE", problem, System.Windows.Forms.MessageBoxIcon.Warning);
            return false;
        }

        /// <summary>Settings > Use quad tree: the TD folder is made or put in step with the terrain tile files. A problem here doesn't stop the save.</summary>
        void KeepQuadTree()
        {
            try
            {
                var (backups, done) = ORE.Terrain.TdIndex.Keep(Start.RoutePath);
                foreach (var backup in backups) ORE.OreLog.Step("Save: backup " + backup);
                if (done != null) ORE.OreLog.Step("Save: quad tree (TD) " + done);
                ORE.Terrain.TileTags.AfterSave(Start.RoutePath);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                Trace.TraceWarning("ORE save: the quad tree (TD folder) was not written: {0}", error.Message);
            }
        }

        /// <summary>The train paths that went along with a tile shift.</summary>
        bool SavePaths()
        {
            if (ORE.TrackDb.PathEdits.Count == 0) return true;
            var (written, problems) = ORE.TrackDb.PathEdits.Save();
            ORE.OreLog.Step("Save: " + written + " train paths written, each with a backup");
            foreach (var problem in problems) Trace.TraceWarning("ORE save: train path {0}", problem);
            if (problems.Count > 0)
                ReportWindow.Show(GameForm, "ORE", "Not all train paths were saved:\r\n" + string.Join("\r\n", problems), System.Windows.Forms.MessageBoxIcon.Warning);
            return problems.Count == 0;
        }

        /// <summary>P3: &lt;route&gt;\ORE-splines.dat (spike paths, so they can be edited again).</summary>
        bool SaveSplines()
        {
            var selection = Viewer.EditorSelection;
            if (selection == null || !ObjectSelection.SplinesDirty) return true;
            var (ok, backup, problem) = selection.SaveSplines(Start.RoutePath);
            if (backup != null)
                ORE.OreLog.Step("Save: backup " + backup);
            if (ok) return true;
            Trace.TraceWarning("ORE save: ORE-splines.dat: {0}", problem);
            ReportWindow.Show(GameForm, "ORE", "The spike path file ORE-splines.dat was not saved: " + problem, System.Windows.Forms.MessageBoxIcon.Warning);
            return false;
        }

        /// <summary>&lt;route&gt;\ORE-consists.dat (consists placed in the editor).</summary>
        bool SaveConsists()
        {
            var store = ORE.ConsistTool.Store;
            if (store == null || store.UnsavedCount == 0) return true;
            var ok = store.Save(out var backup, out var problem);
            if (backup != null)
                ORE.OreLog.Step("Save: backup " + backup);
            if (ok)
            {
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Placed consists saved: " + store.All.Count);
                return true;
            }
            Trace.TraceWarning("ORE save: " + ORE.TrackDb.ConsistStore.FileName + ": {0}", problem);
            ReportWindow.Show(GameForm, "ORE", "The placed consists (" + ORE.TrackDb.ConsistStore.FileName + ") were not saved: " + problem, System.Windows.Forms.MessageBoxIcon.Warning);
            return false;
        }

        /// <summary>EXPERIMENTAL: spike switch TrackShapes (route OpenRails\TSECTION.DAT) and ORE-spikeswitches.txt, before the .w files.</summary>
        bool SaveSwitchShapes() // EXPERIMENTAL-SPIKESWITCH
        {
            var (ok, backup, problem) = TdbSession.SaveSwitchShapes(); // EXPERIMENTAL-SPIKESWITCH
            if (backup != null)
                ORE.OreLog.Step("Save: backup " + backup);
            if (ok)
                return true;
            Trace.TraceWarning("ORE save: OpenRails TSECTION.DAT (spike switches): {0}", problem);
            ReportWindow.Show(GameForm, "ORE", "The spike switch shapes (route OpenRails\\TSECTION.DAT) were not saved, so the world files were not saved either:" + Environment.NewLine + Environment.NewLine + problem,
                System.Windows.Forms.MessageBoxIcon.Warning);
            return false;
        }

        /// <summary>&lt;route&gt;\ORE-overlays.txt (dynamic tracks kept out of the TDB), before the .w files and databases.</summary>
        bool SaveOverlays()
        {
            var (ok, backup, problem) = TdbSession.SaveOverlays();
            if (backup != null)
                ORE.OreLog.Step("Save: backup " + backup);
            if (ok)
                return true;
            Trace.TraceWarning("ORE save: ORE-overlays.txt: {0}", problem);
            ReportWindow.Show(GameForm, "ORE", "The overlay list ORE-overlays.txt was not saved, so the world files were not saved either:" + Environment.NewLine + Environment.NewLine + problem,
                System.Windows.Forms.MessageBoxIcon.Warning);
            return false;
        }

        /// <summary>P3: &lt;route&gt;\TSECTION.DAT with the new dynamic track sections, before the .w files that use them.</summary>
        bool SaveRouteTsection()
        {
            var (ok, backup, problem) = TdbSession.SaveRouteTsection();
            if (backup != null)
                ORE.OreLog.Step("Save: backup " + backup);
            if (ok)
                return true;
            Trace.TraceWarning("ORE save: route TSECTION.DAT: {0}", problem);
            ReportWindow.Show(GameForm, "ORE", "The route's TSECTION.DAT (dynamic track sections) was not saved, so the world files were not saved either:" + Environment.NewLine + Environment.NewLine + problem,
                System.Windows.Forms.MessageBoxIcon.Warning);
            return false;
        }

        /// <summary>Write the changed .w files. Returns false when something was not saved.</summary>
        bool SaveWorld()
        {
            if (WorldEdits.EditedObjectCount == 0)
                return true;
            ORE.Formats.StoreResult result;
            try
            {
                result = ORE.Formats.RouteStores.World.SaveEdits(Start.RoutePath);
            }
            catch (Exception error)
            {
                Trace.TraceError("ORE save failed: {0}", error);
                ReportWindow.Show(GameForm, "ORE", "Save failed: " + error.Message, System.Windows.Forms.MessageBoxIcon.Error);
                return false;
            }
            Viewer.EditorSelection?.RefreshEditedMarks();
            foreach (var backup in result.Backups)
                ORE.OreLog.Step("Save: backup " + backup);
            ORE.OreLog.Step(string.Format("Save: {0} object(s) written to {1} file(s)", result.ObjectsSaved, result.FilesWritten));
            Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, string.Format("Saved {0} object(s) in {1} file(s)", result.ObjectsSaved, result.FilesWritten));
            if (result.Ok)
                return true;
            foreach (var problem in result.Problems)
                Trace.TraceWarning("ORE save: {0}", problem);
            ReportWindow.Show(GameForm, "ORE", "Some changes were not saved:" + Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, result.Problems),
                System.Windows.Forms.MessageBoxIcon.Warning);
            return false;
        }

        /// <summary>Save part for the track and road databases: pending Z toggles are rebuilt first (with a summary and
        /// a question), then .tdb/.rdb/.tit/.rit are written with .bak backups. Returns false when not saved.</summary>
        bool SaveTrackDatabase(bool offerReopen)
        {
            if (TdbSession.UnsavedCount == 0)
                return true;
            if (TdbSession.Working)
            {
                ReportWindow.Show(GameForm, "ORE", "The track database is being rebuilt or checked; save again when it has finished.", System.Windows.Forms.MessageBoxIcon.Warning);
                return false;
            }
            if (TdbSession.PendingCount > 0)
            {
                var pending = TdbSession.PendingCount;
                List<ORE.TrackDb.TdbRebuildResult> results = null;
                Exception failure = null;
                RunGuarded(() =>
                {
                    TdbSession.Working = true;
                    try { TdbProgressWindow.Run(GameForm, "ORE - rebuild track database", () => results = TdbSession.RebuildPending()); }
                    catch (Exception error) { failure = error; }
                    finally { TdbSession.Working = false; }
                });
                if (failure != null)
                {
                    ORE.OreLog.Step("TDB rebuild at save failed: " + failure);
                    ReportWindow.Show(GameForm, "ORE", "The track database was not rebuilt, so it was not saved: " + failure.Message, System.Windows.Forms.MessageBoxIcon.Error);
                    return false;
                }
                var problems = results.Sum(r => r.Rows.Count(row => row.IsProblem));
                if (problems > 0)
                    TdbReportWindow.ShowReport(GameForm, Viewer, "ORE - track database rebuild (save)", results);
                var summary = string.Join(Environment.NewLine, results.Select(r => r.Rows.FirstOrDefault(row => !row.IsProblem)?.Text).Where(t => t != null));
                var answer = AskModal(() => System.Windows.Forms.MessageBox.Show(GameForm,
                    string.Format("{0} piece(s) put in or taken out were rebuilt into the track database:{1}{1}{2}{1}{1}{3}Save the track database now?{1}(No keeps the rebuild unsaved; Edit > Undo takes it back.)",
                        pending, Environment.NewLine, summary, problems > 0 ? problems + " row(s) to look at are in the report window." + Environment.NewLine + Environment.NewLine : ""),
                    "ORE - save track database", System.Windows.Forms.MessageBoxButtons.YesNo,
                    problems > 0 ? System.Windows.Forms.MessageBoxIcon.Warning : System.Windows.Forms.MessageBoxIcon.Question));
                if (answer != System.Windows.Forms.DialogResult.Yes)
                    return false;
            }
            // The rebuild may have added sections the route's tsection.dat did not have: they go in before the .tdb that uses them.
            if (!SaveRouteTsection())
                return false;
            (int Written, List<string> Backups, List<string> Problems) saved = (0, new List<string>(), new List<string>());
            Exception saveFailure = null;
            RunGuarded(() =>
            {
                try { saved = TdbSession.Save(); }
                catch (Exception error) { saveFailure = error; }
            });
            if (saveFailure != null)
            {
                Trace.TraceError("ORE track database save failed: {0}", saveFailure);
                ReportWindow.Show(GameForm, "ORE", "Saving the track database failed: " + saveFailure.Message, System.Windows.Forms.MessageBoxIcon.Error);
                return false;
            }
            foreach (var backup in saved.Backups)
                ORE.OreLog.Step("Save: backup " + backup);
            if (saved.Written > 0)
            {
                ORE.OreLog.Step(string.Format("Save: {0} track database file(s) written", saved.Written));
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, string.Format("Saved {0} track database file(s)", saved.Written));
            }
            if (saved.Problems.Count > 0)
            {
                foreach (var problem in saved.Problems)
                    Trace.TraceWarning("ORE save: {0}", problem);
                ReportWindow.Show(GameForm, "ORE", "The track database was not fully saved:" + Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, saved.Problems),
                    System.Windows.Forms.MessageBoxIcon.Warning);
                return false;
            }
            // The 3D view (signals, switches, camera snap, item markers) picks up the saved files in place: no reopen.
            if (offerReopen && saved.Written > 0)
                TrackDbReload.Request();
            return true;
        }

        /// <summary>Tools > Check TDB: read the .w files and check in the background, then list the findings.</summary>
        void CheckTdb()
        {
            StartTdbCheck(findings =>
            {
                var window = new TdbCheckWindow(Viewer, findings, StartTdbCheck);
                window.Show(GameForm);
            });
        }

        /// <summary>Check in the background; done runs on the 3D window's thread. False when TDB work is already running.</summary>
        bool StartTdbCheck(Action<List<ORE.TrackDb.TdbFinding>> done)
        {
            if (!TdbReadyFor("Check TDB"))
                return false;
            TdbSession.Working = true;
            Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Track database check running...");
            var bar = TdbProgressWindow.Begin(GameForm, "ORE - check track database");
            System.Threading.Tasks.Task.Run(() =>
            {
                List<ORE.TrackDb.TdbFinding> findings = null;
                try
                {
                    using (bar.Progress.Follow())
                    {
                        findings = TdbSession.Check(message => ORE.OreLog.Step("Check TDB: " + message));
                        ORE.OreLog.Step("Check TDB: " + findings.Count(f => !f.Info) + " finding(s), " + findings.Count(f => f.Info) + " overlap(s) for information");
                        ORE.TrackDb.WorkProgress.Step("writing the findings to the log", 1, 1, findings.Count);
                        foreach (var finding in findings)
                        {
                            ORE.TrackDb.WorkProgress.Next();
                            ORE.OreLog.Step("Check TDB: " + finding);
                        }
                    }
                }
                catch (Exception error)
                {
                    ORE.OreLog.Step("Check TDB failed: " + error);
                }
                finally
                {
                    TdbSession.Working = false;
                    bar.End();
                }
                try
                {
                    GameForm.BeginInvoke((Action)(() =>
                    {
                        if (findings == null)
                            ReportWindow.Show(GameForm, "ORE - check track database", "The track database check failed; see the log.", System.Windows.Forms.MessageBoxIcon.Error);
                        else
                            RunGuarded(() => done(findings));
                    }));
                }
                catch (InvalidOperationException)
                {
                }
            });
            return true;
        }

        bool TdbReadyFor(string what)
        {
            if (TdbSession.Working)
            {
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, what + ": the track database is already being rebuilt or checked");
                return false;
            }
            if (!TdbSession.Ready)
            {
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, what + ": " + (TdbSession.Busy ? "the track database is still loading; try again in a moment"
                    : "the track database could not be loaded" + (TdbSession.LoadError != null ? " (" + TdbSession.LoadError + ")" : "")));
                return false;
            }
            return true;
        }

        /// <summary>Tools > Rebuild TDB: pending toggles only, or the whole route from the .w files.</summary>
        void RebuildTdb()
        {
            if (!TdbReadyFor("Rebuild TDB"))
                return;
            var pending = TdbSession.PendingCount;
            var choice = 0;
            AskModal(() =>
            {
                choice = TdbRebuildDialog.Ask(GameForm, pending);
                return System.Windows.Forms.DialogResult.OK;
            });
            if (choice == 0)
                return;
            var whole = choice == 2;
            TdbSession.Working = true;
            Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, whole ? "Rebuilding the whole track database from the .w files..." : "Rebuilding the track database around the toggled pieces...");
            var bar = TdbProgressWindow.Begin(GameForm, "ORE - rebuild track database");
            System.Threading.Tasks.Task.Run(() =>
            {
                List<ORE.TrackDb.TdbRebuildResult> results = null;
                Exception failure = null;
                try
                {
                    using (bar.Progress.Follow())
                        results = whole ? TdbSession.RebuildAll(message => ORE.OreLog.Step("Rebuild TDB: " + message)) : TdbSession.RebuildPending();
                }
                catch (Exception error)
                {
                    failure = error;
                    ORE.OreLog.Step("Rebuild TDB failed: " + error);
                }
                finally
                {
                    TdbSession.Working = false;
                    bar.End();
                }
                try
                {
                    GameForm.BeginInvoke((Action)(() =>
                    {
                        if (failure != null)
                        {
                            ReportWindow.Show(GameForm, "ORE - rebuild track database", "The rebuild failed (nothing was changed): " + failure.Message, System.Windows.Forms.MessageBoxIcon.Error);
                            return;
                        }
                        if (results.Count == 0)
                        {
                            Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Nothing to rebuild");
                            return;
                        }
                        Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Track database rebuilt (Edit > Undo takes it back; Ctrl+S saves)");
                        TdbReportWindow.ShowReport(GameForm, Viewer, whole ? "ORE - track database rebuild (whole route)" : "ORE - track database rebuild (toggled pieces)", results);
                    }));
                }
                catch (InvalidOperationException)
                {
                }
            });
        }

        /// <summary>Z: toggle the selected track pieces in or out of the track database.</summary>
        void ToggleTdb(bool wholeNode = false)
        {
            var selection = Viewer.EditorSelection;
            if (selection == null)
                return;
            List<EditorObject> selected;
            EditorObject focus;
            lock (selection.Lock)
            {
                selected = selection.Selected.ToList();
                focus = selection.Focus;
            }
            var message = wholeNode ? TdbSession.ToggleNode(selected, selection.ObjectsInTile) : TdbSession.Toggle(selected, focus);
            Viewer.Simulator.Confirmer?.Message(message.Contains("Track database:") ? ConfirmLevel.Information : ConfirmLevel.Warning, message);
        }

        /// <summary>Write openrails\turntables.dat when changed. Returns false when it was not saved.</summary>
        bool SaveTurntables()
        {
            var stored = ORE.Formats.RouteStores.Turntables.SaveEdits();
            var backup = stored.Backups.FirstOrDefault();
            var problem = stored.Problems.FirstOrDefault();
            if (backup != null)
                ORE.OreLog.Step("Save: backup " + backup);
            if (stored.FilesWritten > 0)
            {
                ORE.OreLog.Step("Save: openrails\\turntables.dat written");
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Saved turntables.dat (File > Reopen to see the change in the 3D view)");
            }
            if (problem == null)
                return true;
            Trace.TraceWarning("ORE save: {0}", problem);
            ReportWindow.Show(GameForm, "ORE", "turntables.dat was not saved:" + Environment.NewLine + Environment.NewLine + problem, System.Windows.Forms.MessageBoxIcon.Warning);
            return false;
        }

        /// <summary>Write changed world sound files (.ws). Returns false when something was not saved.</summary>
        bool SaveSounds()
        {
            var count = WorldSoundEdits.EditedCount;
            if (count == 0)
                return true;
            ORE.Formats.StoreResult result;
            try
            {
                result = ORE.Formats.RouteStores.WorldSound.SaveEdits();
            }
            catch (Exception error)
            {
                Trace.TraceError("ORE sound save failed: {0}", error);
                ReportWindow.Show(GameForm, "ORE", "Saving sound files failed: " + error.Message, System.Windows.Forms.MessageBoxIcon.Error);
                return false;
            }
            foreach (var backup in result.Backups)
                ORE.OreLog.Step("Save: backup " + backup);
            ORE.OreLog.Step(string.Format("Save: {0} sound change(s) written to {1} .ws file(s)", count, result.FilesWritten));
            Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, string.Format("Saved {0} sound change(s) in {1} .ws file(s)", count, result.FilesWritten));
            // Reload the tiles so Open Rails plays the saved sounds.
            foreach (var (x, z) in result.Tiles)
                WorldEdits.RequestReload(x, z);
            Viewer.EditorSelection?.RefreshEditedMarks();
            if (result.Problems.Count == 0)
                return true;
            foreach (var problem in result.Problems)
                Trace.TraceWarning("ORE save: {0}", problem);
            ReportWindow.Show(GameForm, "ORE", "Some sound files were not saved:" + Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, result.Problems),
                System.Windows.Forms.MessageBoxIcon.Warning);
            return false;
        }

        /// <summary>Tools > Test track database round-trip: check that ORE reads and writes the route's track and road
        /// databases without losing anything. Copies go to a temp folder; the route is not changed.</summary>
        void TestTrackDatabaseRoundTrip()
        {
            if (RoundTripRunning)
                return;
            RoundTripRunning = true;
            Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Track database round-trip test running...");
            var routePath = Start.RoutePath;
            // Run off the 3D window's thread: big routes take seconds, and the window must keep drawing.
            System.Threading.Tasks.Task.Run(() =>
            {
                string report;
                var icon = System.Windows.Forms.MessageBoxIcon.Information;
                try
                {
                    var results = ORE.TrackDb.TrackDatabaseFiles.RoundTripTest(routePath);
                    report = ORE.TrackDb.TrackDatabaseFiles.Report(routePath, results);
                    if (!results.All(r => r.Ok))
                        icon = System.Windows.Forms.MessageBoxIcon.Warning;
                }
                catch (Exception error)
                {
                    report = "The round-trip test failed: " + error.Message;
                    icon = System.Windows.Forms.MessageBoxIcon.Error;
                }
                foreach (var line in report.Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries))
                    ORE.OreLog.Step("TDB round-trip: " + line);
                try
                {
                    GameForm.BeginInvoke((Action)(() =>
                    {
                        RoundTripRunning = false;
                        ReportWindow.Show(GameForm, "ORE - track database round-trip", report, icon);
                    }));
                }
                catch (InvalidOperationException)
                {
                    RoundTripRunning = false;   // window already closed
                }
            });
        }
        volatile bool RoundTripRunning;

        static bool TerrainLoaded(ORE.ToolPage page) => page == ORE.ToolPage.Objects || ORE.TerrainSession.Store != null;

        void Tell(string text, bool warning)
        {
            if (ORE.DebugLog.On) ORE.DebugLog.Write("message", text);
            Viewer.Simulator.Confirmer?.Message(warning ? ConfirmLevel.Warning : ConfirmLevel.Information, text);
        }

        (int, int) ToolTileHere() => Viewer.EditorSelection != null ? Viewer.EditorSelection.TerrainTileHere() : (Viewer.Camera.TileX, Viewer.Camera.TileZ);

        System.Windows.Forms.Control MakeMapImagery()
        {
            var start = Viewer.Simulator.TRK.Tr_RouteFile.RouteStart;
            return new ORE.MapImageryPanel(ToolTileHere, () => ((int)start.WX, (int)start.WZ), Tell);
        }

        ORE.GantryWindow GantryWindow;

        /// <summary>Tools > Gantry: one window for placing and removing, opened on the chosen area.</summary>
        void ShowGantries(GantryArea area)
        {
            if (Viewer.EditorSelection == null) return;
            RunGuarded(() =>
            {
                if (GantryWindow == null || GantryWindow.IsDisposed)
                {
                    GantryWindow = new ORE.GantryWindow(Viewer.EditorSelection, Start.RoutePath, () => (Viewer.Camera.TileX, Viewer.Camera.TileZ));
                    GantryWindow.Show(GameForm);
                }
                GantryWindow.Open(area);
                GantryWindow.Activate();
            });
        }

        ORE.ShapeViewerWindow ShapeViewerWindow;

        /// <summary>Tools > Shape viewer; file = shown at once.</summary>
        void ShowShapeViewer(string file)
        {
            RunGuarded(() =>
            {
                if (ShapeViewerWindow == null || ShapeViewerWindow.IsDisposed)
                {
                    var samples = new[] { 0, 0, 2, 4, 8, 8, 8 };
                    ShapeViewerWindow = new ORE.ShapeViewerWindow(Start.RoutePath, Viewer.Simulator.BasePath, samples[Math.Max(0, Math.Min(samples.Length - 1, Game.Settings.AntiAliasing))],
                        Viewer.Simulator.TSectionDat, () => TRPFile.ResolveDynamicTrackProfile(Viewer.TRPs, null, false));
                    ShapeViewerWindow.Modal = show => AskModal(show, "shape viewer folder");
                    ShapeViewerWindow.Show(GameForm);
                    if (file == null) ShapeViewerWindow.Start();
                }
                if (file != null) ShapeViewerWindow.Open(file);
                ShapeViewerWindow.Activate();
            });
        }

        ORE.RouteCleanupWindow RouteCleanupWindow;

        /// <summary>Tools > Unused and missing files.</summary>
        void ShowRouteCleanup()
        {
            RunGuarded(() =>
            {
                if (RouteCleanupWindow == null || RouteCleanupWindow.IsDisposed)
                {
                    RouteCleanupWindow = new ORE.RouteCleanupWindow(Start.RoutePath, Viewer.Simulator.BasePath,
                        () => UnsavedCount > 0 ? "Save first (Ctrl+S): the look reads the files on disk, and " + UnsavedCount + " changes are not in them yet."
                            : ORE.TileJobs.Count > 0 ? "Tiles are still in the plan view's queue. Wait until it is empty, save, then look again." : null,
                        show => AskModal(show, "ShowRouteCleanup"), ShowShapeViewer);
                    RouteCleanupWindow.Show(GameForm);
                }
                RouteCleanupWindow.Activate();
            });
        }

        string SavedFirst(string what) => UnsavedCount > 0 ? "Save first (Ctrl+S): " + what + " reads the files on disk, and " + UnsavedCount + " changes are not in them yet."
            : ORE.TileJobs.Count > 0 ? "Tiles are still in the plan view's queue. Wait until it is empty, save, then try again." : TdbSession.Working ? "The track database is being rebuilt or checked; wait until it has finished." : null;

        ORE.TileCleanupWindow TileCleanupWindow;

        /// <summary>Tools > Tile cleanup.</summary>
        void ShowTileCleanup()
        {
            if (!TdbReadyFor("Tile cleanup")) return;
            RunGuarded(() =>
            {
                if (TileCleanupWindow == null || TileCleanupWindow.IsDisposed)
                {
                    TileCleanupWindow = new ORE.TileCleanupWindow(Start.RoutePath, () => SavedFirst("the look"), show => AskModal(show, "ShowTileCleanup"),
                        () => ORE.Terrain.TileCleanup.Read(Start.RoutePath, TdbSession.Tdb, TdbSession.Rdb, TdbSession.Catalog, TdbSession.Lock), (x, z) => MoveCameraFromPlan(x, z, 0, 0));
                    TileCleanupWindow.StartPosition = System.Windows.Forms.FormStartPosition.Manual;
                    TileCleanupWindow.Location = new System.Drawing.Point(GameForm.Left + 24, GameForm.Top + 110);   // at the left, so that the plan view is seen
                    TileCleanupWindow.Show(GameForm);
                }
                TileCleanupWindow.Activate();
            });
        }

        /// <summary>Tools > Clean up tsection.dat: what no track uses any more goes out of the route's file.</summary>
        void CleanTsection()
        {
            const string title = "ORE - clean up tsection.dat";
            void Tell(string text, System.Windows.Forms.MessageBoxIcon icon = System.Windows.Forms.MessageBoxIcon.Information) =>
                AskModal(() => System.Windows.Forms.MessageBox.Show(GameForm, text, title, System.Windows.Forms.MessageBoxButtons.OK, icon));
            if (!TdbReadyFor("Clean up tsection.dat") || ReadOnlyStop()) return;
            if (SavedFirst("the clean-up") is string why) { Tell(why); return; }
            var sections = TdbSession.DynamicSections;
            if (sections == null || sections.SectionCount + sections.PathCount == 0) { Tell("The route's tsection.dat has no sections or paths of its own."); return; }
            var offline = ORE.WorldFileFacts.FilesOf(Start.RoutePath, true).Where(f => ORE.OnlineFiles.IsOnlineOnly(new FileInfo(f))).ToList();
            if (offline.Count > 20 && AskModal(() => System.Windows.Forms.MessageBox.Show(GameForm, offline.Count + " .w files of the route are only online. All of them have to be downloaded to be read, which can take long." + Environment.NewLine + Environment.NewLine + "Go on?",
                title, System.Windows.Forms.MessageBoxButtons.YesNo, System.Windows.Forms.MessageBoxIcon.Question)) != System.Windows.Forms.DialogResult.Yes) return;
            var unread = new List<string>();
            ORE.TrackDb.RouteTsection.Removal unused = null;
            string problem = null;
            Exception failure = null;
            RunGuarded(() =>
            {
                try { TdbProgressWindow.Run(GameForm, title, () => { var world = ORE.WorldFileFacts.ReadRoute(Start.RoutePath, id => false, unread); if (unread.Count == 0) unused = TdbSession.FindUnusedSections(world, out problem); }); }
                catch (Exception error) { failure = error; }
            });
            if (failure != null) { Trace.TraceWarning("ORE tsection.dat clean-up: {0}", failure); problem = failure.Message; }
            if (unread.Count > 0)
            {
                foreach (var text in unread) Trace.TraceWarning("ORE tsection.dat clean-up: could not read {0}", text);
                RunGuarded(() => ReportWindow.Show(GameForm, title, "Nothing was changed. These .w files could not be read, and track in them may use any section:" + Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, unread), System.Windows.Forms.MessageBoxIcon.Warning));
                return;
            }
            if (problem != null) { Tell("Nothing was changed: " + problem, System.Windows.Forms.MessageBoxIcon.Warning); return; }
            var had = sections.SectionCount.ToString("N0") + " sections and " + sections.PathCount.ToString("N0") + " paths";
            if (unused.SectionCount + unused.PathCount == 0) { Tell("The route's tsection.dat has " + had + ". All of them are in use."); return; }
            if (AskModal(() => System.Windows.Forms.MessageBox.Show(GameForm, "The route's tsection.dat has " + had + "." + Environment.NewLine + Environment.NewLine
                + "Not used by the TDB, the RDB or any .w file: " + unused.SectionCount.ToString("N0") + " sections and " + unused.PathCount.ToString("N0") + " paths." + Environment.NewLine + Environment.NewLine
                + "Take them out? The file is written at the next save, with a backup of the old one. Ctrl+Z takes it back.", title, System.Windows.Forms.MessageBoxButtons.YesNo, System.Windows.Forms.MessageBoxIcon.Question)) != System.Windows.Forms.DialogResult.Yes) return;
            TdbSession.RemoveSections(unused);
            ORE.OreLog.Step("Route TSECTION.DAT: " + unused.SectionCount + " unused sections and " + unused.PathCount + " unused paths taken out of " + had);
            Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, unused.SectionCount + " sections and " + unused.PathCount + " paths taken out of tsection.dat; Ctrl+S writes it");
        }

        ORE.TopoOffsetWindow TopoOffsetWindow;

        /// <summary>View > Topo map options > Offset, and the plan view's button.</summary>
        void ShowTopoOffset() => RunGuarded(() =>
        {
            if (TopoOffsetWindow == null || TopoOffsetWindow.IsDisposed)
            {
                TopoOffsetWindow = new ORE.TopoOffsetWindow(Viewer.Simulator.RoutePath, () => { var c = Viewer.Camera; return ORE.Imagery.ImageryOffset.PlaceOf(c.TileX, c.TileZ, c.Location.X, c.Location.Z); });
                TopoOffsetWindow.Location = new System.Drawing.Point(GameForm.Left + 24, GameForm.Top + 110);   // at the left, so that the maps are seen
                TopoOffsetWindow.Show(GameForm);
            }
            TopoOffsetWindow.Activate();
        });

        ORE.TileShiftWindow TileShiftWindow;

        /// <summary>Tools > Lift and shift tile.</summary>
        void ShowTileShift(IReadOnlyCollection<(int X, int Z)> tiles = null)
        {
            if (Viewer.EditorSelection == null) return;
            RunGuarded(() =>
            {
                if (TileShiftWindow == null || TileShiftWindow.IsDisposed)
                {
                    TileShiftWindow = new ORE.TileShiftWindow(Viewer.EditorSelection, Start.RoutePath, () => (Viewer.Camera.TileX, Viewer.Camera.TileZ),
                        results => TdbReportWindow.ShowReport(GameForm, Viewer, "ORE - joints between tiles", results));
                    TileShiftWindow.Show(GameForm);
                }
                if (tiles != null) TileShiftWindow.Pick(tiles);
                TileShiftWindow.Activate();
            });
        }

        /// <summary>Tools > Check turntables: read the .w files off the 3D window's thread, then show the findings.</summary>
        void CheckTurntables()
        {
            StartTurntableScan(scan =>
            {
                var window = new TurntableCheckWindow(Viewer, scan, StartTurntableScan);
                window.Show(GameForm);
            });
        }

        /// <summary>Scan in the background; done runs on the UI thread. False when a scan is already running.</summary>
        bool StartTurntableScan(Action<TurntableCheck.ScanResult> done)
        {
            if (TurntableScanRunning)
                return false;
            TurntableScanRunning = true;
            Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Turntable check running...");
            var simulator = Viewer.Simulator;
            System.Threading.Tasks.Task.Run(() =>
            {
                TurntableCheck.ScanResult scan;
                try
                {
                    scan = TurntableCheck.Scan(simulator, message => ORE.OreLog.Step(message));
                    foreach (var problem in scan.Problems)
                        ORE.OreLog.Step("Turntable check: " + problem);
                }
                catch (Exception error)
                {
                    ORE.OreLog.Step("Turntable check failed: " + error);
                    scan = null;
                }
                try
                {
                    GameForm.BeginInvoke((Action)(() =>
                    {
                        TurntableScanRunning = false;
                        if (scan == null)
                            ReportWindow.Show(GameForm, "ORE - turntable check", "The turntable check failed; see the log.", System.Windows.Forms.MessageBoxIcon.Error);
                        else
                            RunGuarded(() => done(scan));
                    }));
                }
                catch (InvalidOperationException)
                {
                    TurntableScanRunning = false;   // window already closed
                }
            });
            return true;
        }
        volatile bool TurntableScanRunning;

        /// <summary>Show a modal question on the 3D window. While it is open the drawing and update threads stand
        /// still, so they are given (almost) unlimited time by the Open Rails watchdog, which would otherwise close
        /// ORE as hung after about 10 seconds.</summary>
        /// <summary>Run UI work that may take seconds on the 3D window's thread without the watchdog closing ORE.</summary>
        public void RunGuarded(Action work, [System.Runtime.CompilerServices.CallerMemberName] string caller = "")
        {
            AskModal(() => { work(); return System.Windows.Forms.DialogResult.OK; }, caller);
        }

        public System.Windows.Forms.DialogResult AskModal(Func<System.Windows.Forms.DialogResult> show, [System.Runtime.CompilerServices.CallerMemberName] string caller = "")
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var tokens = new[] { Game.RenderProcess?.EditorWatchdogToken, Game.UpdaterProcess?.EditorWatchdogToken };
            var factors = tokens.Select(t => t?.SpecialDispensationFactor ?? 1).ToArray();
            foreach (var t in tokens)
                if (t != null) t.SpecialDispensationFactor = 1000000;
            try
            {
                return show();
            }
            finally
            {
                ORE.EditorLayout.WindowClosed();
                if (ORE.DebugLog.On) ORE.DebugLog.Write("dialog", caller + ", " + clock.ElapsedMilliseconds + " ms");
                for (var i = 0; i < tokens.Length; i++)
                {
                    if (tokens[i] == null) continue;
                    tokens[i].Ping();
                    tokens[i].SpecialDispensationFactor = factors[i];
                    tokens[i].Ping();
                }
            }
        }

        /// <summary>Leave the 3D window (Exit, Open = launcher, Reopen), asking about unsaved changes first.</summary>
        public void RequestExit(ORE.ViewportExit action)
        {
            if (ExitConfirmed)
                return;
            // No tile is laid while the questions are open: it would be a change nobody was asked about.
            ORE.TileJobs.Hold = true;
            try { Leave(action); }
            finally { if (!ExitConfirmed) ORE.TileJobs.Hold = false; }
        }

        /// <summary>Removed tiles are gone from the view, but their files go only with a save: said when the route is left.</summary>
        static string LeavingNote(string what)
        {
            var files = ORE.Terrain.TileFileList.Waiting;
            return files == 0 ? "" : "\n\n" + what + " " + files.ToString("N0") + (files == 1 ? " file" : " files") + " of removed or cleared tiles.";
        }

        void Leave(ORE.ViewportExit action)
        {
            ORE.OreLog.Step("Viewport: leaving asked for (" + action + ")");
            if (PlanView?.PathTool.Unsaved == true)
            {
                var leave = false;
                AskModal(() => { leave = PlanView.PathTool.Leave(); return System.Windows.Forms.DialogResult.OK; });
                if (!leave) return;
            }
            // Reopen: the queue simply goes on in the reopened route.
            var map = ToolPane?.MapTilesLeft ?? 0;
            var keepJobs = ORE.TileJobs.Count + map > 0;
            var download = ORE.TileJobs.ToDownload + map;
            if (keepJobs && action != ORE.ViewportExit.Reopen)
            {
                var jobs = ORE.TileJobs.Count + map;
                var text = (jobs == 1 ? "A tile is" : jobs + " tiles are") + " still " + (map == 0 ? "in the plan view's queue" : map == jobs ? "to be done by the Map tab's download" : "waiting: " + map + " of the Map tab's download, the others in the plan view's queue") + ".\n\n" + (download > 0
                    ? "Go on downloading after ORE has closed? A small program of its own does that. The tiles are laid on the terrain when you open this route again.\n\nYes = go on downloading\nNo = " + (map == 0 ? "drop the queue" : "leave them out")
                    : "Keep the queue for the next time you open this route?\n\nYes = keep it\nNo = drop it");
                var answer = AskModal(() => System.Windows.Forms.MessageBox.Show(GameForm, text, "ORE", System.Windows.Forms.MessageBoxButtons.YesNoCancel, System.Windows.Forms.MessageBoxIcon.Question));
                if (answer == System.Windows.Forms.DialogResult.Cancel) return;
                keepJobs = answer == System.Windows.Forms.DialogResult.Yes;
            }
            var count = UnsavedCount;
            if (count > 0)
            {
                if (ORE.Formats.RouteAccess.ReadOnly && !ORE.Formats.RouteLock.Lost)
                {
                    var answer = AskModal(() => System.Windows.Forms.MessageBox.Show(GameForm, string.Format("This route is open read-only. Leave and drop {0} change(s) made in the view?", count), "ORE",
                        System.Windows.Forms.MessageBoxButtons.OKCancel, System.Windows.Forms.MessageBoxIcon.Question));
                    if (answer != System.Windows.Forms.DialogResult.OK)
                        return;
                }
                else if (action == ORE.ViewportExit.Reopen)
                {
                    var answer = AskModal(() => System.Windows.Forms.MessageBox.Show(GameForm, string.Format("Reopen the route and abandon {0} unsaved change(s)?", count) + LeavingNote("Without a save ORE does not delete"), "ORE",
                        System.Windows.Forms.MessageBoxButtons.OKCancel, System.Windows.Forms.MessageBoxIcon.Warning, System.Windows.Forms.MessageBoxDefaultButton.Button2));
                    if (answer != System.Windows.Forms.DialogResult.OK)
                        return;
                }
                else
                {
                    var answer = AskModal(() => System.Windows.Forms.MessageBox.Show(GameForm, string.Format("Save {0} unsaved change(s) first?", count) + LeavingNote("The save deletes"), "ORE",
                        System.Windows.Forms.MessageBoxButtons.YesNoCancel, System.Windows.Forms.MessageBoxIcon.Question));
                    if (answer == System.Windows.Forms.DialogResult.Cancel)
                        return;
                    if (answer == System.Windows.Forms.DialogResult.Yes && !Save(false))
                        return;
                }
            }
            if (keepJobs)
            {
                string problem = null;
                try { ToolPane?.MapToQueue(); ORE.TileJobs.KeepForLater(Start.RoutePath); }
                catch (Exception error) { problem = "The queue could not be kept: " + error.Message; }
                if (problem != null)
                {
                    if (AskModal(() => System.Windows.Forms.MessageBox.Show(GameForm, problem + "\n\nLeave and drop it?", "ORE", System.Windows.Forms.MessageBoxButtons.OKCancel, System.Windows.Forms.MessageBoxIcon.Warning)) != System.Windows.Forms.DialogResult.OK) return;
                }
                else if (action != ORE.ViewportExit.Reopen && download > 0 && (problem = ORE.Downloads.DownloadQueue.Start()) != null)
                    AskModal(() => System.Windows.Forms.MessageBox.Show(GameForm, "The download program did not start: " + problem + "\n\nThe queue is kept and goes on when you open this route again.", "ORE", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Warning));
            }
            SaveLastCamera();
            ORE.LayoutManager.SaveAtClose(Start.RoutePath);
            ORE.EditorSession.Exit = action;
            if (action == ORE.ViewportExit.Reopen)
            {
                ORE.EditorSession.ReopenStart = new OreRouteStart
                {
                    RoutePath = Start.RoutePath,
                    Time = Start.Time,
                    Season = Start.Season,
                    Weather = Start.Weather,
                    ReadOnly = Start.ReadOnly,
                    StartLocation = Viewer.EditorCamera?.CurrentAsStart() ?? Start.StartLocation,
                };
            }
            ExitConfirmed = true;
            PopRequested = true;
        }

        bool LastCameraSaved;

        /// <summary>Remember the camera's place for the route (the launcher's route default opens there next time).</summary>
        void SaveLastCamera()
        {
            if (LastCameraSaved || ORE.Formats.RouteAccess.ReadOnly) return;
            var camera = Viewer.EditorCamera;
            if (camera == null) return;
            LastCameraSaved = true;
            var place = camera.CurrentAsStart();
            place.HasPitch = true;
            place.PitchDeg = camera.PitchDegrees;
            ORE.OreStartLocation.SaveLastCamera(Start.RoutePath, place);
        }

        internal override void BeginRender(RenderFrame frame)
        {
            try { ORE.ShapeThumbnails.RenderPending(Viewer.GraphicsDevice); }
            catch (Exception error) { System.Diagnostics.Trace.TraceWarning("ORE thumbnail: {0}", error.Message); }
            if (FirstFrame)
            {
                // Turn off the 10FPS fixed-time-step and return to running as fast as we can.
                Game.IsFixedTimeStep = false;
                Game.InactiveSleepTime = TimeSpan.Zero;
                ShowTitle();
                if (System.Windows.Forms.Control.FromHandle(Game.Window.Handle) is System.Windows.Forms.Form titleForm)
                {
                    try { titleForm.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath); } catch (Exception) { }
                }
                ORE.OreSplash.Close();

                // Floating windows must be created on this (render/UI) thread so they get window messages.
                GameForm = (System.Windows.Forms.Form)System.Windows.Forms.Control.FromHandle(Game.Window.Handle);
                if (!ORE.ViewportWindowSettings.FixedClientSize.HasValue)
                {
                    Game.Window.AllowUserResizing = true;
                    ORE.ViewportWindowSettings.MakeResizable(GameForm);
                }
                ORE.ViewportWindowSettings.Restore(GameForm);
                var lastState = GameForm.WindowState;
                GameForm.FormClosing += (s, e) => { try { SaveLastCamera(); } catch (Exception) { } try { ORE.LayoutManager.SaveAtClose(Start.RoutePath); } catch (Exception) { } };
                GameForm.ResizeEnd += (s, e) =>
                {
                    Game.RenderProcess.EditorResizeRequested = true;
                    ORE.ViewportWindowSettings.Save(GameForm);
                };
                GameForm.Resize += (s, e) =>
                {
                    // Maximize/restore does not raise ResizeEnd.
                    if (GameForm.WindowState != lastState)
                    {
                        lastState = GameForm.WindowState;
                        Game.RenderProcess.EditorResizeRequested = true;
                        ORE.ViewportWindowSettings.Save(GameForm);
                    }
                };
                Game.RenderProcess.EditorResizeRequested = true; // in case Restore() maximized it
                PositionWindow = new ORE.PositionWindow(Viewer);
                WarningsWindow = new ORE.WarningsWindow(Viewer, GameForm);
                EditWindow = new ORE.EditWindow(Viewer, GameForm);
                CreateMenu();
                CreateObjectMenu();
                ORE.DebugLog.Watch(ObjectMenu);
                MenuItemChosen = item =>
                {
                    if (ORE.SpikeTool.Running && !ORE.SpikeTool.Paused && !SpikeMenuItems.Contains(item)) Viewer?.EditorSelection?.CancelSpikePath();
                };
                ORE.DebugLog.Chosen += MenuItemChosen;
                ORE.DebugLog.Refresh(); // the route may have its own value
                CreatePlacementPanel();
                ToolIcons = new ORE.ToolIconBar(GameForm, ChooseTool, RunCommand, () => ORE.Formats.RouteAccess.ReadOnly && !ORE.Formats.RouteLock.Lost ? 0 : UnsavedCount) { Visible = ToolIconsItem.Checked };
                SaveReminder = new ORE.SaveReminderBar(GameForm, () => ORE.Formats.RouteAccess.ReadOnly && !ORE.Formats.RouteLock.Lost ? 0 : UnsavedCount, () => Save());
                WatchLock();
                // After the reminder: the bar added last is the lowest, so the reminder opens above the status bar.
                StatusBar = new ORE.PointerBar(GameForm, Viewer) { Visible = StatusBarItem.Checked };
                StartBackupCleanup(30);
                CloseHook = new CloseInterceptor(this, GameForm.Handle);
                TdbSession.StartLoading(Viewer.Simulator);
                var sigcfg = Viewer.Simulator.SIGCFG;
                // ORTS stores sigcfg type names lower case (SignalType ctor), so look the TDB name up lower case.
                ORE.TrackDb.SignalWalk.IsNormalSignalType = name =>
                    sigcfg?.SignalTypes == null || !sigcfg.SignalTypes.TryGetValue(name.ToLowerInvariant(), out var signalType) || signalType?.Function == null
                    || signalType.Function.MstsFunction == Orts.Formats.Msts.MstsSignalFunction.NORMAL;
                if (GameStateOreEditorLoading.QuickSignalsUsed)
                {
                    // Started with the signals of the start area only: build the full set in the background now.
                    GameStateOreEditorLoading.QuickSignalsUsed = false;
                    // Online-only .w files are downloaded on their own threads, nearest first: the scan runs on the loader
                    // thread and leaves out what is not here, so scenery loading never waits for all the downloads.
                    ORE.OnlineFiles.FetchWorld(Viewer.Simulator.RoutePath, Viewer.Camera.TileX, Viewer.Camera.TileZ,
                        () => TrackDbReload.Request("Signals for the whole route loaded"));
                }
                EscapeHook = new EscapeFilter(this);
                System.Windows.Forms.Application.AddMessageFilter(EscapeHook);
                System.Windows.Forms.Application.AddMessageFilter(new ORE.WheelGuard());
                FirstFrame = false;
            }
            if (TdbSession.SwitchesToRename is { } switches && Viewer.EditorSelection != null)
            {
                TdbSession.SwitchesToRename = null;
                var renamed = switches.Count > 0 ? Viewer.EditorSelection.RenameSwitches(switches) : 0;
                if (renamed > 0)
                {
                    ORE.OreLog.Step("Dynamic switches: " + renamed + " use shapes in the route's own SHAPES folder now; saved with the next save");
                    Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, renamed + (renamed == 1 ? " dynamic switch takes its" : " dynamic switches take their") + " shape from the route's own SHAPES folder now. Save to keep it.");
                }
            }
            if (Viewer.EditorCamera != null && Viewer.EditorCamera.TogglePositionWindowRequested)
            {
                Viewer.EditorCamera.TogglePositionWindowRequested = false;
                PositionWindow.TogglePane();
            }
            if (Viewer.EditorCamera != null && Viewer.EditorCamera.ToggleWarningsWindowRequested)
            {
                Viewer.EditorCamera.ToggleWarningsWindowRequested = false;
                if (WarningsWindow.Visible)
                    WarningsWindow.Hide();
                else
                    WarningsWindow.ShowDocked();
            }
            if (Viewer.EditorCamera != null && Viewer.EditorCamera.LockHeightChanged)
            {
                Viewer.EditorCamera.LockHeightChanged = false;
                var locked = Viewer.EditorCamera.LockHeight;
                KeepSetting("cameraHeightLock", locked ? "true" : "false");
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Camera height lock " + (locked ? "on" : "off"));
            }
            if (Viewer.EditorCamera != null && Viewer.EditorCamera.TogglePlanViewRequested)
            {
                Viewer.EditorCamera.TogglePlanViewRequested = false;
                TogglePlanView();
            }
            if (Viewer.EditorCamera != null && Viewer.EditorCamera.ToggleEditWindowRequested)
            {
                Viewer.EditorCamera.ToggleEditWindowRequested = false;
                if (ShowItemFlag(true)) { }
                else if (EditWindow.Host != null ? EditWindow.Host.Visible : EditWindow.Visible)
                    EditWindow.HidePane();
                else
                    EditWindow.ShowNear();
            }
            TdbSession.FlushHistory();
            SaveReminder?.Update();
            ToolIcons?.Update();
            ORE.EditorLayout.FollowPointer();
            StatusBar?.Update();
            DebugFrame();
            if (Viewer.EditorCamera != null && Viewer.EditorCamera.ToggleTdbRequested)
            {
                Viewer.EditorCamera.ToggleTdbRequested = false;
                ToggleTdb();
            }
            if (Viewer.EditorCamera != null && Viewer.EditorCamera.ToggleTdbNodeRequested)
            {
                Viewer.EditorCamera.ToggleTdbNodeRequested = false;
                ToggleTdb(wholeNode: true);
            }
            var selectionForMenu = Viewer.EditorSelection;
            selectionForMenu?.ApplyPendingWheel();
            selectionForMenu?.ApplyPendingHandle();
            selectionForMenu?.ApplyPendingMove();
            selectionForMenu?.ApplyPendingPlacement();
            if (selectionForMenu != null && selectionForMenu.BrushToggleRequested)
            {
                selectionForMenu.BrushToggleRequested = false;
                ToggleBrush();
            }
            UpdateMoveCursor(selectionForMenu);
            HandlePlacementKeys();
            if (selectionForMenu != null && selectionForMenu.ContextMenuRequested)
            {
                selectionForMenu.ContextMenuRequested = false;
                ObjectMenu.Show(ORE.EditorLayout.RenderPanel ?? (System.Windows.Forms.Control)GameForm, new System.Drawing.Point(selectionForMenu.ContextMenuX, selectionForMenu.ContextMenuY));
            }
            if (Viewer.EditorQuitRequested)
            {
                Viewer.EditorQuitRequested = false;
                RequestExit(ORE.ViewportExit.Quit);
            }
            if (PopRequested)
            {
                PopRequested = false;
                Game.PopState();
                return;
            }
            Viewer.BeginRender(frame);
        }

        internal override void EndRender(RenderFrame frame)
        {
            Viewer.EndRender(frame);
        }

        /// <summary>Icon bar under the menu: the tool the pointer has.</summary>
        ORE.ToolIconBar ToolIcons;
        ORE.PointerBar StatusBar;
        System.Windows.Forms.ToolStripMenuItem StatusBarItem;
        System.Windows.Forms.ToolStripMenuItem ToolIconsItem;

        /// <summary>UI thread: Open, Save, Undo, Redo and Settings on the icon bar, the same as in the menus.</summary>
        void RunCommand(ORE.BarCommand command)
        {
            if (ORE.SpikeTool.Running && !ORE.SpikeTool.Paused) Viewer.EditorSelection?.CancelSpikePath();
            switch (command)
            {
                case ORE.BarCommand.Open: RequestExit(ORE.ViewportExit.Launcher); break;
                case ORE.BarCommand.Save: Save(); break;
                case ORE.BarCommand.Undo: Undo(); break;
                case ORE.BarCommand.Redo: Redo(); break;
                case ORE.BarCommand.Settings: ShowSettings(); break;
            }
        }

        /// <summary>UI thread: a click on an icon. The lit one goes back to Select; any other leaves what was going on, as its key does.</summary>
        void ChooseTool(ORE.PointerTool tool)
        {
            var now = ORE.PointerTools.Now;
            // A spike path is never lost by a second click on its own icon.
            if (tool == now && tool == ORE.PointerTool.Spike) { ShowSpikePanel(false); return; }
            if (tool == now) tool = ORE.PointerTool.Select;
            var selection = Viewer.EditorSelection;
            if (selection == null) return;
            if (ORE.ConsistTool.PlaceArmed) selection.ClearSelection();
            if (tool != ORE.PointerTool.Spike && ORE.SpikeTool.Running && !ORE.SpikeTool.Paused) selection.CancelSpikePath();

            var brush = tool == ORE.PointerTool.PaintLine ? ORE.TerrainToolKind.Materials : ORE.PointerTools.Terrain(tool);
            if (brush.HasValue)
            {
                if (brush == ORE.TerrainToolKind.Materials) ORE.TerrainSession.PaintLine = tool == ORE.PointerTool.PaintLine;
                ORE.TerrainSession.Tool = brush.Value;
                if (!ORE.TerrainSession.Active) { ToggleBrush(); return; }
                ShowTools(ORE.ToolPage.Terrain);
                ORE.TerrainSession.NotifyChanged();
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Terrain tool: " + (tool == ORE.PointerTool.PaintLine ? "Line. Click where it starts and where it ends" : brush.Value.ToString()));
                return;
            }
            if (ORE.TerrainSession.Active) ToggleBrush();
            var mode = tool == ORE.PointerTool.Place ? ORE.ToolMode.Place : tool == ORE.PointerTool.AutoPlace ? ORE.ToolMode.AutoPlace : tool == ORE.PointerTool.Rotate ? ORE.ToolMode.RotateDrag : ORE.ToolMode.Select;
            if (mode == ORE.ToolMode.Place || mode == ORE.ToolMode.AutoPlace)
            {
                if (mode == ORE.ToolMode.Place && selection.StartSpikeEntry()) return;
                if (ORE.PlaceTool.Entry?.Placeable != true)
                {
                    mode = ORE.ToolMode.Select;
                    ShowTools(ORE.ToolPage.Objects);
                    Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Warning, "Choose an entry on the Objects page first");
                }
            }
            ORE.PlaceTool.Repeat = false;
            ORE.PlaceTool.Mode = mode;
            ORE.PlaceTool.NotifyChanged();
            if (tool == ORE.PointerTool.Spike)
            {
                ShowSpikePanel(false);
                if (!ORE.SpikeTool.Running) selection.BeginSpikePath(ORE.SpikeTool.Kind);
                else if (ORE.SpikeTool.Paused) { ORE.SpikeTool.Paused = false; ORE.SpikeTool.NotifyChanged(); }
            }
            else if (tool == ORE.PointerTool.Consist)
            {
                ShowConsist(false);
                if (ORE.ConsistTool.Pending != null) selection.ConsistBegin(ORE.ConsistTool.Pending.FilePath, false);
                else Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, "Choose a consist in the Consist on track pane, then Place");
            }
            else if (mode != ORE.ToolMode.Select || tool == ORE.PointerTool.Select)
                Viewer.Simulator.Confirmer?.Message(ConfirmLevel.Information, ORE.PlaceTool.ModeText);
        }

        /// <summary>Bottom bar: reminds the user to save.</summary>
        ORE.SaveReminderBar SaveReminder;

        double LastLoadRealTime;
        double LastTotalRealSeconds = -1;

        internal override void Update(RenderFrame frame, double totalRealSeconds)
        {
            // Every 250ms, check for new things to load and kick off the loader (as GameStateViewer3D); sooner while the ground is edited.
            if (LastLoadRealTime + (TerrainViewer.EditorPaint.IsEmpty && TerrainViewer.EditorRefresh.IsEmpty ? 0.25 : 0.03) < totalRealSeconds && Game.LoaderProcess.Finished)
            {
                LastLoadRealTime = totalRealSeconds;
                Viewer.World.LoadPrep();
                Game.LoaderProcess.StartLoad();
            }

            if (LastTotalRealSeconds == -1 || totalRealSeconds - LastTotalRealSeconds > 0.25f)
                LastTotalRealSeconds = totalRealSeconds;
            var elapsedRealTime = totalRealSeconds - LastTotalRealSeconds;
            LastTotalRealSeconds = totalRealSeconds;

            Game.RenderProcess.ComputeFPS((float)elapsedRealTime);
            Viewer.Update(frame, (float)elapsedRealTime);
        }

        internal override void Load()
        {
            Viewer.Load();
        }

        internal override void Dispose()
        {
            ORE.DebugLog.Chosen -= MenuItemChosen;
            LockNews?.Dispose();
            // Owned windows normally close with the 3D window; this covers leaving the state any other way.
            try
            {
                if (PositionWindow != null && !PositionWindow.IsDisposed && PositionWindow.IsHandleCreated)
                    PositionWindow.BeginInvoke((Action)PositionWindow.Dispose);
                if (WarningsWindow != null && !WarningsWindow.IsDisposed && WarningsWindow.IsHandleCreated)
                    WarningsWindow.BeginInvoke((Action)WarningsWindow.Dispose);
                if (PropertiesWindow != null && !PropertiesWindow.IsDisposed && PropertiesWindow.IsHandleCreated)
                    PropertiesWindow.BeginInvoke((Action)PropertiesWindow.Dispose);
                if (EditWindow != null && !EditWindow.IsDisposed && EditWindow.IsHandleCreated)
                    EditWindow.BeginInvoke((Action)EditWindow.Dispose);
            }
            catch (InvalidOperationException)
            {
            }
            try
            {
                CloseHook?.ReleaseHandle();
            }
            catch (Exception)
            {
            }
            if (Current == this)
                Current = null;
            ORE.OnlineFiles.Stop();
            ORE.TileJobs.Reset();
            ORE.OsmTool.Reset(); // EXPERIMENTAL-OSM
            ORE.TerrainSession.Cleanup();
            Viewer.Terminate();
            if (Program.Simulator != null)
                Program.Simulator.Stop();
            base.Dispose();
        }
    }
}
