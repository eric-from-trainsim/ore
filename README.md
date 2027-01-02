# ORE - Other Route Editor

Change history:
- 2026-12-15 17:20 UTC  Created.
- 2026-12-15 17:24 UTC  Updated for .NET Framework 4.7.2, LoadWindow features.
- 2026-12-15 17:30 UTC  Added change-history headers to all source files; runtime and source zips.
- 2026-12-15 17:40 UTC  Prompt to create missing required folders.
- 2026-12-15 18:10 UTC  World viewport: Open Route opens the route in the Open Rails 3D viewer (copied into Orts\), no train, noon, camera controls.
- 2026-12-15 18:25 UTC  OreLog.txt starts with ORE and logs each start-up step; errors are always shown.
- 2026-12-15 18:38 UTC  .NET 6 in its own folder: built against Open Rails unstable U2026.12.02 and bundles that
                        build's libraries, shaders and OpenAL, so Open Rails updates cannot break ORE.
- 2026-12-15 18:53 UTC  Viewport: mouse pointer always visible; floating Position window (F2).
- 2026-12-15 18:45 UTC  Settings page; defaults in the reference file ORE.defaults.ini.
- 2026-12-15 19:21 UTC  Position window moved to F5; PrtScrn screenshots work in the viewport (crash fixed).
- 2026-12-15 19:38 UTC  Warnings window (F10): warnings de-duplicated and grouped; click one to go to its place.
- 2026-12-15 19:52 UTC  3D view is always a resizable window; its position, size and maximized state are remembered.
- 2026-12-15 19:56 UTC  Viewport: yellow TDB and blue RDB node lines; camera starts at the launcher's Starting at choice.
- 2026-12-15 20:05 UTC  TDB markers: yellow at section breaks, red at junctions, blue at end nodes.
- 2026-12-15 20:07 UTC  Follow the track: W/S near a TDB line moves the camera along it; A/D or right-drag breaks away.
- 2026-12-15 20:52 UTC  Follow the track snaps on at once (track looked for every frame).
- 2026-12-15 20:55 UTC  T turns track snap on/off (off at start); state shown in the Position window.
- 2026-12-15 20:56 UTC  Camera snap key is C (was T).
- 2026-12-15 21:01 UTC  3D window forced sizable (with maximize); Settings > General > 3D window size for a fixed size.
- 2026-12-15 21:12 UTC  Resized window keeps its new size (no snap back); window size setting accepts 1600x900, 1600 x 900, 1600,900.
- 2026-12-15 21:54 UTC  Fix: the window settings were never applied (editor mode was switched on after the window was made).
- 2026-12-15 22:16 UTC  Object selection: click, Shift+click, drag rectangle; cyan boxes; Properties window (F6).
- 2026-12-15 22:34 UTC  Exact picking against shape triangles; click the same spot again for the next object underneath.
- 2026-12-15 22:56 UTC  Selection boxes measured from the shape's triangles, so every part of a big object can be clicked.
- 2026-12-15 19:58 UTC  Launcher in the Menu.exe layout: Folder / Route drop-downs, Starting at / Heading to from paths, Time / Season / Weather.
- 2026-12-15 23:17 UTC  Renamed: ORE = Other Route Editor.
- 2026-12-15 23:18 UTC  Properties window: Recently selected list (click reselects, double-click goes there).
- 2026-12-15 23:19 UTC  Recently selected list length = Settings > General > Recent items.
- 2026-12-15 23:39 UTC  Launcher: "Heading to" replaced by "Location" (stations, platforms, sidings from the .tdb).
- 2026-12-16 01:12 UTC  Properties window: edit the focused object (file name, position, rotation, flags), live in the 3D view; not saved yet (Viewport/WorldEdits.cs).
- 2026-12-16 01:29 UTC  File menu: Save (WorldFileWriter patches only edited objects' lines; <file>.YYYYMMDD-HHMM.bak backups of .w, .tdb, .rdb), Open (back to launcher), Reopen, Exit (EditorSession restarts ORE.exe). Edit menu: Undo/Redo (EditHistory).
- 2026-12-16 01:39 UTC  Edit > Delete (undoable, Save removes the .w blocks). TrackObj/DyntrackObj locked from edits until TDB recalculation exists.
- 2026-12-16 01:42 UTC  Edit window (F2, Viewport/EditWindow.cs) replaces the edit box in Properties; right-click object menu (Properties, Details, Delete).
- 2026-12-16 01:43 UTC  Properties window docks at the left/right edge of the 3D view (full height, lists + details); floating shows details only.
- 2026-12-16 01:46 UTC  Position window: Go to (Starting at, Location) and Jump; shared Viewport/RouteLocations.cs also feeds the launcher's Location list.
- 2026-12-16 02:02 UTC  Fix: right-click > Details crashed when Properties was open. Switches (Viewport/Switches.cs): object menu set diverging/main, G / Shift+G ahead/behind; viewing aid only, TDB not written.
- 2026-12-16 02:04 UTC  Mouse wheel raises / lowers the selected objects 0.1 m per notch (TrackObj/DynTrack excluded), undoable as one step.
- 2026-12-16 02:38 UTC  Signals: aspects (SignalControl.cs), arrows and track symbols (SignalPaths.cs). Docked Properties sits beside the 3D window (narrows it if needed). Edit window Revert to saved.
- 2026-12-16 02:41 UTC  Signal track symbol made 1.5 m long.
- 2026-12-16 03:03 UTC  Signal arrows: a head linked to a switch now covers only the onward track node after that switch (TDB TrSignalDir route), not on to the next signal.
- 2026-12-16 03:07 UTC  Absolute signals: clearing a signal sets every other cleared signal whose route shares a junction with it to Stop.
- 2026-12-16 03:37 UTC  Right-click always picks the object under the pointer afresh; clicks on the object menu no longer change the selection.
- 2026-12-16 04:31 UTC  C and G no longer react when Ctrl or Alt is held (Ctrl+C toggled camera snap).
- 2026-12-16 04:36 UTC  Right click no longer turns the camera slightly (look starts after 4 px of drag), so it hits the object under the pointer and opens the menu.
- 2026-12-16 05:10 UTC  Platform, siding and speed post / mile post markers with colours and labels (Viewport/TrackItemMarkers.cs); View menu toggle.
- 2026-12-16 05:19 UTC  View menu: Show all track items plus a tick per kind; level crossing (orange), crossover (black, "TR:id") and hazard (magenta, id) markers.
- 2026-12-16 05:35 UTC  Sound sources: yellow posts with .sms labels (View > Sound sources); route sound sources play within 1 km of the camera.
- 2026-12-16 05:41 UTC  Sound source posts 15 m tall.
- 2026-12-16 05:44 UTC  Right-click a level crossing object, or the track piece at a crossing: Close / Open level crossing (plays its animations and sound).
- 2026-12-16 06:15 UTC  Sound fix: the editor runs the simulator GameTime in real time and random sound triggers use it.
- 2026-12-16 06:17 UTC  Launcher: Marker drop-down with the markers of the .mkr / .kml files in the route folder (lat/lon to tiles via the MSTS Goode projection).
- 2026-12-16 06:32 UTC  Sound diagnostics in OreLog.txt: sound on/off, sources loaded per .ws file, each source that starts playing.
- 2026-12-16 06:35 UTC  Sound fixed at the root: the sound thread never saw the editor viewer (RenderProcess.Viewer was null for the editor state).
- 2026-12-16 06:56 UTC  Weather ambience sounds (clear/rain/snow/wind) at Settings > Viewport > Weather sound volume (default 0 = off).
- 2026-12-16 18:42 UTC  Track database reader/writer (TrackDb/) and Tools > Test track database round-trip (build 2026-12-16 18:42 UTC).
- 2026-12-16 20:49 UTC  Round-trip test runs in the background with a non-blocking report (fixes the watchdog "hung" exit); exit questions get extra watchdog time; log file named OreLog-YYYYMMDD-HHMM.txt (also fixes the log error on File > Open and Reopen); car spawners with missing road items skipped with one warning (build 2026-12-16 20:49 UTC).
- 2026-12-16 21:24 UTC  Car spawners: purple road line between their .rdb items, anchor box to select them, and Frequency / Average speed / Car list in the Edit window, saved to the .w (build 2026-12-16 21:24 UTC).
- 2026-12-16 22:10 UTC  Fix: editing an object on a tile with world sounds (.ws) closed ORE with "same key has already been added" (build 2026-12-16 22:10 UTC).
- 2026-12-16 22:40 UTC  Car spawner end markers clickable (select the spawner, Properties shows both road items); saved locations: Position window Save current / Go / Delete, Locations menu, Ctrl+L, stored in <route>\ORE-saved.mkr and listed by the launcher (build 2026-12-16 22:40 UTC).
- 2026-12-16 23:27 UTC  Sound source posts (.ws) can be clicked: selected like objects, Properties shows file, position and .sms files; read-only (build 2026-12-16 23:27 UTC).
- 2026-12-16 23:30 UTC  World sound files (.ws): sound sources can be moved, given other .sms files, deleted and added (right-click > Add sound source here...), undoable, saved with backups; sound regions drawn with their track items and clickable, read-only (build 2026-12-16 23:30 UTC).
- 2026-12-17 00:07 UTC  Forest values editable in the Edit window (TreeTexture, Population, ScaleRange, Area, TreeSize), undoable and saved to the .w (build 2026-12-17 00:07 UTC).
- 2026-12-17 00:23 UTC  Forest drag handles (poles above the trees): move (centre), stretch (edges), rotate (corners), undoable (build 2026-12-17 00:23 UTC).
- 2026-12-17 00:29 UTC  Edit > Cut / Copy / Paste (Ctrl+X/C/V): pasted copies on the ground under the pointer, new UiDs, undoable, inserted into the .w by File > Save (build 2026-12-17 00:29 UTC).
- 2026-12-17 00:38 UTC  Move the selection with the mouse (drag a selected object) or the arrow / NumPad keys, undoable; track pieces and sound objects excluded; objects stop at their tile edge (build 2026-12-17 00:38 UTC).
- 2026-12-17 00:49 UTC  Sound sources and sound region markers move with the selection (drag, arrow / NumPad keys, wheel), saved to the .ws; one Undo step with the .w objects (build 2026-12-17 00:49 UTC).
- 2026-12-17 00:58 UTC  Dragging moves the drawn object live (model instancing off in the editor); white outline at the start of a move (build 2026-12-17 00:58 UTC).
- 2026-12-17 01:14 UTC  Arrow keys stay camera keys; selection moves with NumPad 8/2/4/6/9/3; Esc clears the selection instead of closing (build 2026-12-17 01:14 UTC).
- 2026-12-17 02:59 UTC  Visual Studio 2026 support: ORE.sln, BUILDING-VS.md, ORE.local.props.example, launch settings; watchdog off while debugging.
- 2026-12-17 03:10 UTC  Launcher is a designer form (LaunchForm.Designer.cs) so it can be rearranged in Visual Studio.
- 2026-12-17 03:24 UTC  Launcher: Open Route button under the selections (full width); required-folders list removed, check and create prompt kept (status line).
- 2026-12-17 03:32 UTC  Launcher: Open Route normal height, stretched left to right only.
- 2026-12-17 03:33 UTC  Launcher can be made smaller (min 700 x 420); Details scrolls.
- 2026-12-17 03:37 UTC  Editor window title "Other Route Editor - <route>" (was "Open Rails").
- 2026-12-17 03:39 UTC  Position window: compact grid (Pointer / Camera x y z tile, lat/lon, ground/heading/pitch/snap).
- 2026-12-17 03:56 UTC  Position window compact: Pointer grid (captions above), Go to (paths + locations) and Saved drop-downs with Jump; saving via right-click/Ctrl+L; rename/delete in Settings > Saved Locations.
- 2026-12-17 04:13 UTC  F6 Properties panel removed (to become the Object panel); F6/F7 back to Open Rails' label keys (F6 platform/siding labels work in the editor); road cars stop at level crossings closed by hand (build 2026-12-17 04:13 UTC).
- 2026-12-17 04:39 UTC  Turntable / transfer-table keys in the editor (Alt+C clockwise, Ctrl+C counterclockwise when nothing is selected; nearest table, as in Open Rails).
- 2026-12-17 05:21 UTC  Esc clears everything selected (also from the Edit, Position and Warnings windows); launcher Starting at list merged with Location; turntables.dat loaded one table at a time (a bad entry is skipped with a warning); F2 header shows Animated=True/False for turntables and transfer tables.
- 2026-12-17 05:26 UTC  Edit window (F2): turntable / transfer table values of a track object editable; saved to openrails\turntables.dat (count line kept right, .bak backup).
- 2026-12-17 05:51 UTC  Tools > Check turntables... (turntables.dat vs track pieces, shapes and .tdb, with fixes); Edit window grows to fit its rows (high DPI).
- 2026-12-17 06:24 UTC  FIX turntables: loading (each table's temp file lacked the header line, so no table loaded) and saving (count is the first number after the header line). Check turntables also checks the header line.
- 2026-12-17 06:32 UTC  Esc in the 3D window caught by a WinForms message filter; Check turntables ignores switch animations (needs 30 deg turn / 1 m travel) and compares in the background (it hung the viewer).
- 2026-12-17 06:42 UTC  Check turntables: candidates only from tsection shapes with 5+ paths or .tdb nodes with more than 10 pins (no switches); at most 500 rows; window built under watchdog dispensation (it closed ORE).
- 2026-12-25 03:07 UTC  Credits section; wording tidied.
- 2026-12-25 22:03 UTC  Import TSRE settings (settings.txt) on Settings > General; map services came over from the Map page.
- 2026-12-25 22:18 UTC  Lift and shift tile; Tools and right-click menus regrouped.
- 2026-12-25 22:54 UTC  Select next track piece; Smooth closes open joints.
- 2026-12-26 01:54 UTC  Ctrl+N selects track pieces the other way.
- 2026-12-27 22:19 UTC  Content folder: asks for Sound (as MSTS and Open Rails name it), not Sounds.
- 2026-12-28 04:58 UTC  Tools > Shape viewer, Tools > Unused and missing files.
- 2026-12-28 06:04 UTC  Height downloads: a dead connection is given up after a minute and tried again; LIDAR pieces come six at a time.
- 2026-12-28 06:16 UTC  Shape viewer: track under the model (dynamic track or a track shape), offsets with sliders for every shown shape.
- 2026-12-28 06:43 UTC  Shape viewer: tree of parts and textures, animations, key bar, own program ORE-ShapeViewer.exe with a button on the launcher, own log.
- 2026-12-28 12:43 UTC  Shape viewer: track 0.3 m lower, overhead wire, several files start in one place, Browse button.
- 2026-12-28 16:03 UTC  Launcher: a missing Sound or Trains folder no longer keeps routes from opening.
- 2026-12-28 16:08 UTC  Status bar: compass heading of the camera.
- 2026-12-28 17:38 UTC  Progress window for the track database check and rebuild; the rebuild of a large route is faster.
- 2026-12-28 17:47 UTC  Check TDB renames a track profile folder with the wrong name.
- 2026-12-28 22:07 UTC  Editing lock: one person edits a route at a time (Formats/Core/RouteLock.cs, Viewport/RouteLockQuestion.cs).
- 2026-12-28 22:49 UTC  Crash while moving through a route: shapes and textures of tiles left behind are freed some frames later (GraphicsLeftovers.Later).
- 2026-12-28 23:44 UTC  Tools > Track follows terrain; Smooth angle keeps fixed track pieces; ruling grade 1 in 75, with a question before it is exceeded (TrackDb/ProfileRun.cs).
- 2026-12-29 00:37 UTC  Shape viewer: Convert to PNG for .ace and .dds textures (ShapeViewerParts.cs, TextureReader with transparency, ImageCodec.SavePngAlpha).
- 2026-12-29 02:41 UTC  Object list: entries of forests.dat, class "(forest)", placed as forest objects (Formats/Core/ForestTypes.cs, Forest tab in PlacementPanel.cs).
- 2026-12-29 03:51 UTC  Materials brush: eraser, square brush that follows the camera. Train paths: every kind of point can be removed.
- 2026-12-29 05:23 UTC  Smooth angle, Track follows terrain and Set grade take pieces with 2 to 9 tracks, and tracks beside each other.
- 2026-12-29 06:07 UTC  Spike paths with up to 20 tracks on each side; Smooth curve and Straighten track change all tracks together.
- 2026-12-29 12:40 UTC  Objects with a .gltf or .glb shape can be selected with the mouse.
- 2026-12-29 14:15 UTC  The shapes of dynamic switches are stored in the route's own SHAPES folder; nothing is written outside the route.
- 2026-12-29 14:40 UTC  USGS historical topo maps over the ground and in the plan view, by scale and year (United States).
- 2026-12-29 14:54 UTC  USGS topo maps are a layer of their own over the OSM map, with opacity and an offset for each sheet; OSM map in the plan view.
- 2026-12-29 16:54 UTC  Saved LIDAR heights are no longer all kept in memory; placed objects and consists show sooner.
- 2026-12-29 18:24 UTC  Terrain > Materials: a line tool paints straight lines between two clicks, with handles to adjust them first.
- 2026-12-29 19:13 UTC  Right-click > Hide object leaves objects out of the 3D view for the session; View > Restore hidden objects.
- 2026-12-29 19:51 UTC  The ground inside the brush can be captured as a material: Terrain > Materials > Capture, key 0, or right-click > Here > Paint > Pick for painting.
- 2026-12-29 22:51 UTC  A click on track that is not in the TDB adds it (Settings > Track > Re-add to TDB on TrackObj Select, on by default).
- 2026-12-29 23:55 UTC  ORE closes at once after long editing and frees the route for the next start; the shape viewer's filter no longer fails in a scrolled list.
- 2026-12-30 05:00 UTC  Tools > Clean up tsection.dat, Tools > Tile cleanup.
- 2026-12-30 05:41 UTC  Plan view: every removed tile has a cross until the save, and its color is right after the undo and the save.
- 2026-12-30 18:13 UTC  Fixed: a double click on a pane's close button could close ORE.
- 2026-12-30 18:51 UTC  A running Map tab download can also go on in ORE-Downloads.exe when ORE is closed.
- 2026-12-30 19:48 UTC  Fixed: an error while typing in the search box of the object list.
- 2026-12-31 22:42 UTC  Builds 141 to 146 are described in KEYS.md, in the user guide (branch `builds`) and in the beta test script.
- 2027-01-01 13:50 UTC  Build 147 to introduce consist editor and timestamp logging for Shapeviewer

ORE is a standalone C# program (.NET 6, Windows Forms, 64-bit) that lives in its own folder, e.g. `E:\ORE`.
It carries its own copy of the Open Rails libraries it was built with (currently the unstable build
U2026.12.02), so it keeps working whatever Open Rails version is installed. Routes it edits are plain
MSTS/Open Rails files and open in any Open Rails version.

The world viewport reuses the Open Rails 3D viewer source (RunActivity's Viewer3D and Processes
folders, copied into `Orts\` from the unstable source, commit 8ba3dde) so a route looks exactly as it
does in the simulator. Open Rails is GPL-3.0-or-later, so ORE is too. Changes to the copied files are
listed in each file's header; the main one is an editor mode in which the viewer runs with no player train.

ORE reads the Open Rails settings (graphics options, content folders) that Open Rails stores in the
registry, so it shares them with the installed Open Rails. Its own settings are in UserData\ORE.ini.

## Credits

Some concepts ported from modifications made in the Trainsim.Com Fork v0.8.006c, and also from the Microsoft Train Simulator Route Editor. Michael Vone's excellent end-user documentation of the MSTS route editor functionality was invaluable, and supplied the initial framework and roadmap for this project.

## Requirements

* Windows 64-bit with the .NET 6 Desktop Runtime (already installed if Open Rails unstable runs).

## Build

Visual Studio 2026: open `ORE.sln`; prerequisites and steps are in **BUILDING-VS.md**.
Or with the .NET SDK (6 or later):

    dotnet build ORE.csproj -c Release -p:ORTSLibDir="E:\ORTS"

`ORTSLibDir` is an Open Rails install folder of the same build the `Orts\` source came from
(default `E:\ORTS`). The build copies that build's libraries, `Content` (shaders, textures) and
`Native` (OpenAL) into `bin\Release`, which is then a complete ORE folder: copy all of it to where
ORE should live. The other Open Rails programs, tests and the updater are not copied.

To move ORE to a newer Open Rails build later: copy that build's `RunActivity` source into `Orts\`,
re-apply the ORE changes listed in the file headers, and build with `ORTSLibDir` pointing at it.

## Files

| File | Purpose |
|---|---|
| ProgramFolders.cs | Libraries (program files) and UserData (everything ORE writes), move from earlier versions |
| Program.cs | Entry point; shows the launcher, then opens the world viewport for the chosen route |
| LaunchForm.cs | Launch page: content folder picker, required-subfolder check, route list |
| LaunchForm.Designer.cs | Launcher controls and layout (Visual Studio forms designer) |
| ContentFolder.cs | Required subfolders and files (incl. Global\tsection.dat) |
| OreSettings.cs | UserData\ORE.ini, read/written with Open Rails' own INI store |
| EditorSettings.cs | Editor settings: definitions and defaults from ORE.defaults.ini, user values in ORE.ini (Open Rails SettingsBase) |
| SettingsForm.cs | Settings page opened from the launcher (one tab per section of ORE.defaults.ini) |
| SettingsTxtImport.cs, SettingsTxtImportForm.cs | Settings > General > Import TSRE settings: reads settings.txt, and the list to choose from |
| ORE.defaults.ini | Reference file of editor settings: type, default, label and help for each; copied to Libraries |
| OreStartLocation.cs | Start position from a path's first node (or the .trk default) for the viewport |
| OreLog.cs | Log file UserData\Logs\OreLog-YYYYMMDD-HHMM.txt (one per run) and unhandled-error reporting |
| Viewport/OreViewport.cs | Starts the Open Rails 3D window (Open Rails settings, OpenAL folder) |
| Viewport/GameStateOreEditor.cs | Loads the route like explore mode but with no path, consist or train; runs the viewer in editor mode |
| Viewport/PositionWindow.cs | Floating window with the camera's tile, position, heading and lat/lon |
| Viewport/ReportWindow.cs | Non-blocking report window (a MessageBox would stop the 3D threads and trip the watchdog) |
| Viewport/ObjectClipboard.cs | Edit > Cut / Copy / Paste of .w objects and sound sources |
| Viewport/ObjectMove.cs | Moving the selection by mouse drag and arrow / NumPad keys |
| Viewport/ForestHandles.cs | Drag handles for a selected forest: move, stretch, rotate |
| Viewport/WorldSoundEdits.cs | Lossless .ws reader/writer: sound source edits, undo, save with backup; sound regions read-only |
| Viewport/SavedLocations.cs | Saved camera views in the route's ORE-saved.mkr (Position window, Locations menu, launcher Marker list) |
| Viewport/OreEditorCamera.cs | Open Rails free camera (camera 8) with ORE's own keys, mouse and speeds |
| TrackDb/StfDocument.cs | Lossless reader/writer for MSTS text files (.tdb, .rdb, .tit, .rit); exact or MSTS layout |
| TrackDb/TrackDatabaseFiles.cs | Loads and saves a route's track/road databases with .bak backups; round-trip test |
| Orts/ | Open Rails viewer source (GPL-3.0-or-later), with ORE's editor-mode changes |

## Launch page

Laid out like the Open Rails menu (Menu.exe):

* **Content folder** can be typed or picked with Browse.
* **Folder** lists the content folders set up in Open Rails, then recently used folders
  (the list length is the numRecentItems setting).
* Required: Global, Global\Shapes, Global\Textures, Sound, Trains,
  Trains\Trainset, Trains\Consists, Routes, and the file Global\tsection.dat. When a chosen
  folder is missing required subfolders, ORE offers to create them; a missing tsection.dat is reported.
  The status line says how many are missing (there is no list on the page).
* **Route** lists the routes, read with Open Rails' `ORTS.Menu.Route.GetRoutes` (name from each .trk).
* **Starting at** lists "(route default start)" (RouteStart in the .trk) and each distinct start of the
  route's paths (`ORTS.Menu.Path.GetPaths`, player and AI paths). The camera starts at the first
  path from there, at its first node, facing its next node.
* **Location** lists the route's stations, platforms and sidings (track items in the route's .tdb).
  A station is placed at its first platform. Choosing one starts the camera there (no heading);
  "(the Starting at place)" uses Starting at instead.
* **Time / Season / Weather** as in Menu.exe.
* **Details** shows the route description and the chosen start (tile, x, z, heading).
* All choices are remembered in ORE.ini, section `[Launcher]`.

## Settings

The launcher's **Settings...** button opens the settings page.
Its tabs and rows are built at run time from **ORE.defaults.ini**, the reference file beside ORE.exe:

    [Viewport]
    cameraSpeedStd = float:3   ; Camera speed | Normal camera movement speed

Types: bool, int, float, string, dir, color (#RRGGBB), float2 ("a, b"). Adding a line there adds the
setting to the page. Your changes are saved to ORE.ini under the same section names, the way Open Rails
saves OpenRails.ini: only values that differ from the default are written, and Reset removes them.
Code reads values with `EditorSettings.Current.GetFloat("cameraSpeedStd", 3f)` (also GetBool, GetInt,
GetString, GetColor, GetFloat2). Settings for a
consist editor, multi-user, map API, window layout, shadow/antialiasing and route merge
were left out because ORE does not have those features or Open Rails' own settings cover them.

## World viewport

Open Route closes the launcher and opens the route in a 3D window drawn by the Open Rails viewer,
with the Open Rails settings of this computer (viewing distance, FOV, graphics options).

* Window: always a normal resizable window, never full screen (the Open Rails full-screen option is ignored and
  not changed). Position, size and maximized state are saved in ORE.ini [ViewportWindow] and reused next time.
  Settings > General > "3D window size": auto (default) = this resizable window; or a fixed size such as 1600x900.
* Track lines: the track database (.tdb) nodes are drawn as yellow lines and the road database (.rdb) nodes
  as blue lines, "TDB line height" (Settings, wireLineHeight, default 6.8 m) above the track or road.
  Curves follow the tsection.dat geometry like the Open Rails Traveller. Only tiles within the viewing distance are drawn.
  Vertical TDB markers from the track up to the line height: yellow where sections meet, red at junctions, blue at end nodes.
* Follow the track (C turns camera snap on/off, off at start; the Position window shows it): moving forward/back (W/S, Up/Down, wheel) with the camera within 1 m (horizontally) of a TDB
  line's track centre locks the camera to the track. It then moves along it, round curves, facing along the track,
  at the height it had (PgUp/PgDn still change it). Through a facing junction it takes the straighter branch
  (every junction is set to its least-curved route the first time). A/D or right-drag looking breaks away; it
  will not lock on again until the camera has been more than 1 m from the track.
* Selecting objects: left click selects the nearest .w object under the pointer. Objects whose box (measured from
  the shape's triangles; the .sd ESD_Bounding_Box only if the shape cannot be read) the click enters are tested against their shape's
  triangles, so only a click on the object itself picks it; forests and objects without a shape use their box;
  dynamic track not yet. Clicking the same spot again (camera not moved) steps to the next object underneath.
  Shift+click adds or removes one object; left-drag draws a rectangle and selects every object whose centre is
  inside it (Shift+drag adds). Clicking empty ground clears the selection. Selected objects get a cyan box.
  Objects are read from the .w files of the 3 x 3 tiles round the camera.
* Properties window (F6; opens by itself on the first selection): the selected objects, and for the one picked
  in the list its .w entry (type, UiD, file, tile, position, rotation, flags and every other field Open Rails
  reads), the shape file (found or missing, box source and size) and the .sd file's contents. Ctrl+C copies rows.
  Recently selected lists the last objects picked in the viewport (as many as Settings > General > Recent items;
  the oldest are dropped): click one to reselect it, double-click to
  also move the camera to it.
  The Edit box changes the focused object's file name, position, heading/pitch/roll and static flags (Enter or
  Apply); the scenery loader rebuilds that tile with the edit. File > Save writes them (see KEYS.md, Menus).
* Start: the camera starts at the launcher's "Starting at" choice (a path's first node, 2 m up, facing along the
  path), or at the .trk RouteStart facing north for "(route default start)".
* No train: the route is loaded as for explore mode, but without a path, consist or player train.
* Time, season and weather come from the launcher (default 12:00, summer, clear). The clock does not run.
* Camera: W/S or Up/Down forward/back, A/D or Left/Right sideways,
  Space+W/S or PgUp/PgDn up/down, Shift fast, Ctrl slow, `.` level movement, `/` stick to terrain,
  right-drag to look, mouse wheel forward/back, Esc to close. The mouse pointer is always shown.
* Position window (F5 shows/hides): tile X/Z, X/Y/Z in the tile, ground height, compass heading, pitch,
  latitude/longitude, updated 10 times a second.
* Warnings window (F10 shows/hides): every warning and error written to the log since ORE started,
  grouped by kind ([count] and the message with numbers as #); open a group to see each distinct message
  once, with (xN) if it was repeated. Clicking a message moves the camera 40 m south and 30 m above its place,
  looking down at it: world objects by tile and UiD from the .w file, track database nodes from the .tdb,
  otherwise the middle of the tile. Grey messages name no place. The window is docked along the bottom
  of the 3D view; drag it away (or untick Docked) to float it.
* PrtScrn saves a screenshot to the Open Rails screenshot folder (Open Rails options), named "ORE <date time>.png".
* Log: UserData\Logs\OreLog-YYYYMMDD-HHMM.txt (started when ORE starts; every start-up step is written there).
* Not yet: selecting objects (left click), editing, sound.


## Track database (step 1 of Rebuild track database)

Tools > Test track database round-trip reads the route's .tdb, .rdb, .tit and .rit, writes an exact copy and an
MSTS-layout copy of each to `%TEMP%\ORE round-trip\<route>`, and reports whether both come back unchanged. The route
itself is not touched. This checks the writer that the later rebuild steps will use.
