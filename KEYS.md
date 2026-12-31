# ORE (Other Route Editor) - Keys and instructions

Change history:
- 2026-12-15 20:57 UTC  Created (build 2026-12-15 20:56 UTC).
- 2026-12-15 21:01 UTC  Window: sizable/maximize; fixed size setting (build 2026-12-15 21:01 UTC).
- 2026-12-15 21:12 UTC  Window size formats; the chosen size is written to OreLog.txt (build 2026-12-15 21:12 UTC).
- 2026-12-15 21:54 UTC  Window settings now actually applied (build 2026-12-15 21:54 UTC).
- 2026-12-15 22:16 UTC  Selection (click, Shift+click, drag) and Properties window F6 (build 2026-12-15 22:16 UTC).
- 2026-12-15 22:34 UTC  Exact picking; click again to step through objects (build 2026-12-15 22:34 UTC).
- 2026-12-15 22:56 UTC  Big objects selectable everywhere (build 2026-12-15 22:56 UTC).
- 2026-12-15 23:17 UTC  Renamed: ORE = Other Route Editor (build 2026-12-15 23:17 UTC).
- 2026-12-15 23:18 UTC  Recently selected list (build 2026-12-15 23:18 UTC).
- 2026-12-15 23:19 UTC  Recent list length from the Recent items setting (build 2026-12-15 23:19 UTC).
- 2026-12-15 23:39 UTC  Launcher Location drop-down (build 2026-12-15 23:39 UTC).
- 2026-12-16 01:12 UTC  Properties: edit file name, position, rotation, flags (live, not saved yet) (build 2026-12-16 01:12 UTC).
- 2026-12-16 01:29 UTC  File menu (Save with .bak backups, Open, Reopen, Exit) and Edit menu (Undo, Redo) (build 2026-12-16 01:29 UTC).
- 2026-12-16 01:39 UTC  Edit > Delete (Del); track pieces locked from edits (build 2026-12-16 01:39 UTC).
- 2026-12-16 01:42 UTC  Edit window F2 (right-click > Properties, Recent list click) (build 2026-12-16 01:42 UTC).
- 2026-12-16 01:43 UTC  Properties (F6) docks left/right at full height; floating = details only (build 2026-12-16 01:43 UTC).
- 2026-12-16 01:46 UTC  Position window Go to: Starting at / Location drop-downs and Jump (build 2026-12-16 01:46 UTC).
- 2026-12-16 02:02 UTC  Details crash fixed; switches: right-click set diverging/main, G / Shift+G (build 2026-12-16 02:02 UTC).
- 2026-12-16 02:04 UTC  Mouse wheel raises / lowers selected objects 0.1 m (build 2026-12-16 02:04 UTC).
- 2026-12-16 02:38 UTC  Signals menu, signal aspects, signal arrows and track symbols; docked F6 beside the 3D window; Revert to saved (build 2026-12-16 02:38 UTC).
- 2026-12-16 02:41 UTC  Signal track symbol 1.5 m long (build 2026-12-16 02:41 UTC).
- 2026-12-16 03:03 UTC  Linked signal arrows stop at the end of the onward track node after the switch.
- 2026-12-16 03:07 UTC  Clearing a signal (right-click > Signal aspect) sets conflicting signals through the same junctions to Stop.
- 2026-12-16 03:37 UTC  Right-click keeps the object under the pointer (no stepping); menu clicks do not change the selection.
- 2026-12-16 04:31 UTC  C (camera snap) and G only as plain keys; Ctrl+C no longer toggles snap.
- 2026-12-16 04:36 UTC  Right-drag looks around only after the pointer moves 4 px; a plain right click opens the object menu.
- 2026-12-16 05:10 UTC  View > Show platforms, sidings and speed posts: green platform lines + "Station:Platform", orange siding lines + name, grey posts with speed (green) or mile post number (blue).
- 2026-12-16 05:19 UTC  View menu: Show all track items + one tick per kind (platforms, sidings, posts, level crossings, crossovers, hazards).
- 2026-12-16 05:35 UTC  Yellow posts mark sound sources (View > Sound sources); they play while the camera is within 1 km.
- 2026-12-16 05:41 UTC  Sound source posts are 15 m tall.
- 2026-12-16 05:44 UTC  Right-click a level crossing (or its track piece) > Close / Open level crossing.
- 2026-12-16 06:17 UTC  Launcher Marker drop-down (.mkr / .kml in the route folder) starts the camera at that marker.
- 2026-12-16 06:56 UTC  Weather sound volume: Settings > Viewport (default 0 = off; 100 = as in Open Rails).
- 2026-12-16 20:49 UTC  Tools > Test track database round-trip; log file now OreLog-YYYYMMDD-HHMM.txt.
- 2026-12-16 21:24 UTC  Car spawners shown (View > Car spawners); click the purple anchor box to select one, F2 to edit it.
- 2026-12-16 22:40 UTC  Car spawner end markers clickable; saved locations (Ctrl+L, Locations menu, Position window).
- 2026-12-16 23:27 UTC  Sound source posts clickable: Properties (F6) shows them (read-only).
- 2026-12-16 23:30 UTC  Sound sources editable (F2, Del, right-click > Add sound source here...); sound regions shown.
- 2026-12-17 00:07 UTC  Forests: tree texture, population, scale range, area and tree size editable in the Edit window.
- 2026-12-17 00:23 UTC  Forest drag handles: centre = move, edge = stretch, corner = rotate (poles above the trees).
- 2026-12-17 00:29 UTC  Edit > Cut / Copy / Paste (Ctrl+X / Ctrl+C / Ctrl+V).
- 2026-12-17 00:38 UTC  Move the selection: drag a selected object, or arrow keys / NumPad 8,2,4,6 (NumPad 9/3 up/down).
- 2026-12-17 00:49 UTC  Sound sources and sound region markers move too (drag, keys, wheel).
- 2026-12-17 00:58 UTC  Dragging moves the object itself in the 3D view; a white outline marks where it started.
- 2026-12-17 01:14 UTC  Arrow keys move the camera again; objects move with NumPad 8/2/4/6/9/3 only. Esc clears the selection (no longer closes ORE).
- 2026-12-17 03:39 UTC  Position window top section is a compact grid with a Pointer row (ground under the mouse).
- 2026-12-17 03:56 UTC  Position window compact (Pointer grid, Go to + Saved with Jump); Save current location on the right-click menu; Settings > Saved Locations tab.
- 2026-12-17 04:13 UTC  F6 Properties panel removed; F6 = platform/siding labels, F7 = train labels (Open Rails keys). Road cars stop at a crossing closed by hand.
- 2026-12-17 04:39 UTC  Turntables and transfer tables: Alt+C / Ctrl+C (Open Rails keys) turn the nearest table in the editor.
- 2026-12-17 04:55 UTC  Esc clears everything selected, also from the Edit, Position and Warnings windows.
- 2026-12-17 05:21 UTC  Launcher: one Starting at list (Path: starts, then stations/platforms/sidings). F2 shows Animated=True/False for a turntable.
- 2026-12-17 05:26 UTC  F2: turntable / transfer table rows for track objects, saved to openrails\turntables.dat by Ctrl+S.
- 2026-12-17 05:51 UTC  Tools > Check turntables... (consistency check with fixes). Edit window grows to fit its rows.
- 2026-12-17 06:24 UTC  Turntables load and save correctly again (header line fix); Check turntables checks the header.
- 2026-12-17 06:32 UTC  Esc works in the 3D window; Check turntables no longer lists switches or hangs ORE.
- 2026-12-17 06:42 UTC  Check turntables only looks at pieces with 5+ tsection paths or a .tdb node with more than 10 pins.
- 2026-12-17 17:56 UTC  P1 track database: Z toggles track pieces in / out of the TDB (orange line / no line), Tools > Check TDB...
  and Rebuild TDB..., Save rebuilds pending toggles and writes .tdb/.rdb/.tit/.rit.
- 2026-12-17 19:08 UTC  Storage layer (no change in use): every file ORE writes goes through one store per file type
  (ORE.Formats); the log names the stores. Architecture picture: Design\ORE-architecture.png in the source.
- 2026-12-17 20:36 UTC  TDB status is the lock: track pieces out of the TDB (or waiting for Z) can be moved, rotated and
  deleted. Z on a piece in the TDB: remove -> re-add where it is now (orange, recalculated) -> back as saved.
- 2026-12-17 21:23 UTC  Rebuild report: tick near-miss join rows and "Approve ticked joins" to join them as is (kink kept);
  remembered in <route>\ORE-approved-joins.txt.
- 2026-12-17 22:35 UTC  P2 object placement: Object Placement panel (docked right/left or floating), P = Place, R = rotate
  drag, Ctrl+G = grid, NumPad 7/1 turn, auto-place along track/road, Align (right-click), favorites. 3D view sits in a panel.
- 2026-12-17 22:47 UTC  View > Hide terrain (show grid): terrain hidden, wire grid instead, camera goes through the ground.
- 2026-12-18 00:07 UTC  Window layout: menu on top, then LEFT | 3D VIEW | RIGHT; the docked panel uses one side, the 3D view the rest.
- 2026-12-18 00:33 UTC  Dock / float buttons at the panel's top right; Settings > General > Tool panel position; 3D-view-in-a-panel setting removed.
- 2026-12-18 00:46 UTC  Three panes (Object library, Placement, Properties F2), each docked left/right or floating; E = Select, Q = Place; Recently used / selected click = entry to place; Global\Shapes listed for track; search words match anywhere; Place fixed (temporary .w path).
- 2026-12-18 01:09 UTC  Position window (F5) is a pane (dock left / right / float; tile X, Z on its own row, narrower); right-click Animate; View > Node labels: UiD / TrNode.
- 2026-12-18 01:32 UTC  Library: tsection.dat track shapes as "(Track shapes)"; Global\Shapes found when the route path ends in \; lists show descriptions.
- 2026-12-18 01:34 UTC  Object library and Placement are one pane again (library top, placement middle, list tabs bottom); smaller thumbnail.
- 2026-12-18 02:09 UTC  Textured thumbnails (after 2 s, JPG cache); View > Object thumbnails; class drop-down fixed; File column dropped.
- 2026-12-18 02:45 UTC  Right-click: Pick for placement, Copy position / rotation / position+rotation, Paste; Align to ground slope pitch sign fixed.
- 2026-12-18 03:13 UTC  Right-click Rotate 90°.
- 2026-12-18 04:06 UTC  Rebuild TDB > Whole route adds every track / road piece in the .w files missing from the databases (MSTS style).
- 2026-12-18 05:00 UTC  One preferences file per route, `<route>\ORE-route.ini`: favorites, recently used, saved locations and
  route-only settings (Settings > "Settings for: This route only"). Old ORE-favorites.txt / ORE-saved.mkr are taken over.
- 2026-12-18 05:20 UTC  Grid snap (Ctrl+G) and Angle snap hidden (not needed; code kept). Stick to "Snapable objects" (.sd ESD_Snapable) stays.
- 2026-12-19 00:49 UTC  Snap previews drawn as a gauge-wide band; Check TDB: trash can deletes an item that is on no track node.
- 2026-12-19 00:34 UTC  Right-click Spike path: Start.
- 2026-12-19 00:05 UTC  X = nearest pole, then flip through every end; Shift+X = both poles with the current end.
- 2026-12-18 23:56 UTC  Spike path: the path changes only on a click or a spike drag (not with the pointer); right-click Pause / Stop-Apply / Cancel; spikes keep 4 m from other track unless dropped on its centre line.
- 2026-12-18 23:44 UTC  X between two pieces: a fixed shape is tilted (grade only, no sideways turn) so both ends join.
- 2026-12-18 23:38 UTC  Dragging one loose track piece shows where it will snap (lime lines, yellow post); X / Z arrow drags snap too; a message says why when it doesn't.
- 2026-12-18 23:28 UTC  Spike path: the track now runs exactly through every spike (seamless curves between them).
- 2026-12-18 23:10 UTC  F2 dynamic track sections preview live (lime band) as you type; Apply makes the change. Settings > General: Screenshot folder, Logfile folder.
- 2026-12-18 22:52 UTC  X between two pieces: dynamic track refits to meet both open ends seamlessly.
- 2026-12-18 22:49 UTC  X on a selected, unlocked track piece snaps it to the nearest open end and adopts its angle; X again = next end.
- 2026-12-18 22:37 UTC  Spikes drawn as solid cylinders, 0.5 m radius and 1 m high (thin line to the ground when lifted).
- 2026-12-18 22:28 UTC  Spike path: the pointer spike snaps onto open track ends (cyan posts, yellow = snap target).
- 2026-12-18 20:08 UTC  New dynamic track 10 m long; Settings > Track > Max sections per dynamic track (5; empty = no limit, for an
  Open Rails without the 5-section cap).
- 2026-12-18 19:59 UTC  3-axis move gizmo on selected objects and the selected spike (drag an arrow = that axis only); move pointer;
  spikes: click selects, Del / Delete spike removes, Esc unselects; the Spike path pane opens when spiking starts.
- 2026-12-18 19:16 UTC  F2: dynamic track sections in an editable grid (type, length, angle, radius) + Track profile; Smooth
  follows the run's own curvature (no new curve).
- 2026-12-18 14:28 UTC  P3 track laying: track shapes and dynamic track placeable (snap to open ends, X = next attach end,
  Track tab, Settings > Track), dynamic track selectable with F2 Grade + Sections, junction link, loop warning, snap on drag
  release, same-height crossings get crossover items, Tools > Spike path (own pane), Smooth curve / Smooth angle, right-click
  Track profile and Edit spike path, route TSECTION.DAT and ORE-splines.dat written by Ctrl+S. See "Track laying (P3)".
- 2026-12-19 06:01 UTC  Saving the track database reloads it in the 3D view in place (no File > Reopen question).
- 2026-12-19 19:45 UTC  P4 track items and signals: place signals / speed posts / platforms / sidings / car spawners / sound regions
  on a track line, Ctrl+F flip/shift cycle, items slide along the track, Track items / signal links window, Tools >
  Auto-place signals / gantries, Settings > Items, new Check TDB findings. See "Track items and signals (P4)".
- 2026-12-19 22:27 UTC  Signal direction fixed (Open Rails: direction 0 = trains in the node direction): links schematic walks
  ahead of the signal; signals placed with the first P4 build need placing again.
- 2026-12-20 00:54 UTC  Signal links window: Head column, link names the node beyond, heads turned on / off in place, schematic
  bottom to top, click a box = dashed green path in 3D, double-click = link; head row boxes the sub-object in 3D; new
  signals face the trains they protect; signal arrows appear for new signals after Ctrl+S.
- 2026-12-20 01:12 UTC  View > Track database lines (show / hide); signal path dashes 1 m wide, 1 m long, 1 m gaps.
- 2026-12-20 09:02 UTC  Signal links schematic looks the full link search distance (1000 m) beyond the signal on every branch.
- 2026-12-20 13:33 UTC  Signal start marker drawn from ORE's live track database; F2 typed / pasted positions slide platform
  etc. items too.
- 2026-12-20 13:46 UTC  Signal shapes move freely in 3D; the signal's items stay put.
- 2026-12-20 13:51 UTC  Signal start marker can be clicked and dragged along the track; the shape follows.
- 2026-12-20 13:57 UTC  Ctrl+F shift mirrors the shape's actual offset from the centre line, measured at the nearest track point.
- 2026-12-20 14:07 UTC  The camera's place is saved for the route when the editor closes (ORE-route.ini [LastCamera]); the
  launcher's route default start opens there next time.
- 2026-12-20 14:12 UTC  Faster opening: only the .w files near the start are scanned for signals before the 3D view appears;
  the whole route's signals load in the background a moment later (Settings > General > Quick start to turn off).
- 2026-12-21 04:25 UTC  Check TDB: .w item objects (signals, posts, platforms, sidings, crossings, pickups, hazards, car spawners)
  whose item id is missing or a deleted placeholder; fix = delete the object.
- 2026-12-20 14:20 UTC  Signal links: other heads' linked paths in yellow narrow dashes; every path ends with the End marker.
  Sound regions: Del deletes them with their track items; an item marker can be dragged along its track.
- 2026-12-20 14:37 UTC  Z on mixed selections: any in -> all out, else pending + out -> all pending; Alt+Z = whole track node.
- 2026-12-20 15:03 UTC  ORE icon on ORE.exe and its windows; round ORE splash with the loading step while a route opens.
- 2026-12-20 15:17 UTC  Launcher shows the ORE logo bottom left. Signal tree: only NORMAL heads (sigcfg.dat) end a
  path; control / info heads (e.g. CONTROL2 approach heads) and speed posts no longer stop the look-ahead.
- 2026-12-20 16:51 UTC  Signal tree fix: sigcfg.dat head types are now found (Open Rails keeps their names lower case), so control
  heads really are walked past.
- 2026-12-20 16:54 UTC  General rule: names, keys and file names are matched without regard to case (saved locations, favorites,
  command-line keys, KML tags, settings values, edit history file names).
- 2026-12-20 18:28 UTC  EXPERIMENTAL Dynamic switch on a spike (right-click while spiking track); case rule: a case-only file name change in F2 is saved.
- 2026-12-20 18:58 UTC  Create dynamic switch reworked (right-click dynamic track, direction from the next spike, 0.5 m apart);
- 2026-12-21 12:54 UTC  Z / Alt+Z skip spike switch overlay track (never in the TDB); Rebuild TDB > Whole route takes old overlays out and makes crossover items afresh (none between two paths of one piece or between roads).
- 2026-12-21 13:17 UTC  Check TDB: new "Overlay" finding for dynamic track lying on other track over its whole length; fix "leave out of database (overlay)" lists it in <route>\ORE-overlays.txt (saved with Ctrl+S, .bak first) so Z and rebuilds keep it out. Delete its line in that file to let the piece in again.
  Del no longer deletes objects while spiking; Cancel after Edit spike path restores the path; compact signal schematic.
- 2026-12-21 16:51 UTC  P5 terrain: View > Terrain (pane + terrain mode), keys 1-6, [ ], Shift+[ ], E leaves, F / Shift+F cut and fill / terrain to track, Enter applies, holes, water, patch textures, materials, Terrain grid, Create terrain tile, wireframe.
- 2026-12-21 17:26 UTC  P7 height import: Tools > Import heights... (area, source, grid, offset; Check sources / Download / Preview / Apply / Replace and refit). Settings > Terrain: heights folder, downloads, source, LIDAR grid, track area, edge blend, mismatch, offset.
- 2026-12-21 17:45 UTC  P8 map imagery: Tools > Map imagery... (area, service, size / format, Check / Start / Pause / Cancel / Use source), Terrain pane Paint > Restore imagery, View > OSM overlay, Settings > Imagery.
- 2026-12-21 23:56 UTC  P6: every key can be changed (File > Settings > Keys; presets ORE / MSRE / Classic; Open Rails camera keys tick; export / import; MSTS editor.iom import); Help > Keys; Plan view pane F3 (F6 stays Open Rails' station labels); Window menu (Hide all panes, Show panes again, Reset layout, named layouts, Layout for this route only); Route > Properties (.trk); Ctrl+S save checks.
- 2026-12-22 02:51 UTC  Spike path: the button that builds the path is Apply (was Stop (build)).
- 2026-12-22 18:08 UTC  One tool pane with tabs Objects, Terrain, Height and Map; paint along an object, track or road (brush type Solid / Airbrush); consist on track (Tools > Consist on track, keys = and -); camera snap stops at the blue pole and follows tunnels through the ground; save reminder bar; OSM overlay and height imports use the route offset.
- 2026-12-22 18:20 UTC  Tools > Gantry > Selected track / This tile / All tiles: gantries from gantry.dat by track width, pairs, offsets per shape, removal by run. Replaces Auto-place gantries and Remove gantries.
- 2026-12-22 18:23 UTC  = and - no longer change the time of day while a consist is on the track; the Open Rails keys for time, fog, clouds and weather are listed.
- 2026-12-22 18:38 UTC  Right-click > Paint > Selected object / Nearest track / Nearest road, in every mode and at any distance.
- 2026-12-22 18:49 UTC  Cut and fill to track is **Y** (was F), terrain to track is **Alt+Y** (was Shift+F). Terrain tab: picture of the chosen texture and material; Browse... and Add from file... take a texture from any folder into TERRTEX.
- 2026-12-22 18:51 UTC  **H** to ground, **N** square to the slope, **O** reset pitch and roll; Align > with the track's grade, Centre on track; in Rotate mode (R) NumPad 8 2 4 6 tilt.
- 2026-12-22 21:20 UTC  Every terrain save merges material paint into the terrain textures (Settings > Terrain > Merge paint on save). Gantry legs stay off track and road.
- 2026-12-23 02:05 UTC  Track item markers can be clicked (properties, delete). One marker per crossing. Rebuilding takes out crossover items that no longer fit.
- 2026-12-23 02:14 UTC  Consists placed on the track are stored with the route (`ORE-consists.dat`): several at once, list with names and notes, undo.
- 2026-12-23 04:07 UTC  ORE no longer closes itself when the window stands still for 10 seconds; it writes what is stuck to the log and goes on. Check TDB leaves out deleted-item place holders and lists height steps on graded curves apart from real gaps.
- 2026-12-23 11:20 UTC  Settings > Cleanup: how many logs and how old, a backup folder, clean up of old backups; File > Clean up backups. Settings > General: Log level (minimal, normal, debug).
- 2026-12-23 11:24 UTC  View > .w file boundaries and Terrain tile boundaries (patches), width and color in Settings > Viewport.
- 2026-12-23 11:44 UTC  Launcher: New route... (with a world map) and Read-only. View > OpenRailwayMap lines. Feet and mph on screen (Settings: useImperial). Check route objects: far below the ground. Clean-up of .w files on save. No new keys.
- 2026-12-23 12:00 UTC  Settings > Route Files > Latitude / longitude origin (gridOrigin): Open Rails' or the alternate grid, per route.
- 2026-12-23 17:06 UTC  **B** turns the terrain brush on and off, the pointer is a brush while it is on. Terrain pane: a tab per tool, Paint is called Patch, Materials has Browse....
- 2026-12-23 18:34 UTC  Settings > Cleanup: Delete backups older than is a number of days, with a tick to ask first. Settings labels and inputs line up. New symbols, Rail profile and Sky color are gone (they did nothing; dynamic track follows TrProfile.stf, Open Rails draws the sky).
- 2026-12-23 18:38 UTC  Settings > Route Files: Auto fix and Leave track shape after delete are gone (they did nothing; Tools > Check TDB > Fix ticked repairs the databases).
- 2026-12-23 18:42 UTC  Settings > Use quad tree works: with the tick on, saving makes or repairs the TD folder for programs that need it.
- 2026-12-23 18:43 UTC  Settings: Create dynamic switch is on the Track tab now, above Spike switch length.
- 2026-12-23 18:49 UTC  Settings > Viewport: camera speeds, mouse speed, and the color and width of the selection box work. 28 settings that did nothing are gone.
- 2026-12-23 19:00 UTC  P places one piece and goes back to Select; Alt+P keeps placing. Buttons and pane titles show the keys mapped in Settings > Keys.
- 2026-12-23 23:09 UTC  Terrain drop-outs: Import heights fills narrow holes, spikes and small gaps of the source (tick "Repair drop-outs and
  spikes"); Tools > Repair terrain drop-outs > This tile / All tiles does it for terrain that is already there.
- 2026-12-23 22:56 UTC  Tools > Settings... (same page as File > Settings): changes work at once while a route is open. Those that wait for the
  next route or the next start of ORE say so on the page.
- 2026-12-23 22:50 UTC  View > OSM overlay opacity.
- 2026-12-23 22:44 UTC  Map imagery: Clear cache; textures are made again when size, zoom or address changed; Check names the zoom that fits.
- 2026-12-23 22:39 UTC  OSM overlay easier to read: sharper map, 85% opacity (Settings > Imagery).
- 2026-12-23 22:36 UTC  ORE keeps its files in UserData beside ORE.exe, no longer in AppData; libraries are in Libraries. Map service keys are kept as typed.
- 2026-12-23 22:15 UTC  Import heights: source Canadian HRDEM.
- 2026-12-23 22:03 UTC  Map imagery: WMS services that take the corners in latitude / longitude ({minlat} {minlon} {maxlat} {maxlon}).
- 2026-12-24 16:12 UTC  Map imagery: .ace textures are compressed.
- 2026-12-24 19:07 UTC  Create dynamic switch works on standard static track: the piece is split and becomes dynamic track. The switch shortens itself to fit, down to 5 m.
- 2026-12-24 21:28 UTC  Right-click track: Select all track on this node, Show elevation profile. Smooth angle / Smooth curve spread the height over the run. Rebuild TDB adds dynamic track sections missing from the route's tsection.dat.
- 2026-12-24 21:31 UTC  Spike path pane: steady measurements (own lines, about 3 updates a second), no flicker.
- 2026-12-24 21:49 UTC  Objects move across tile borders: X, drag, NumPad, F2 and Paste position no longer stop at the edge of the tile.
- 2026-12-24 22:05 UTC  The window bar of the launcher and the editor shows the build number (also in the log's first line and INSTALL.txt).
- 2026-12-24 22:21 UTC  The open leg of a dynamic switch has its cyan post, and spike paths, laid track and X snap onto it.
- 2026-12-24 22:34 UTC  Ctrl + wheel moves a tenth of the usual step, Shift + wheel 5 times (camera, and raising / lowering selected objects).
- 2026-12-25 01:46 UTC  Map imagery is no longer grainy: the detail texture (microtex) keeps its size on the ground.
- 2026-12-25 01:59 UTC  Map imagery: Microtex grain can be switched off.
- 2026-12-24 22:43 UTC  A dynamic switch is one object with its own shape (no overlay tracks). Right-click Make switch one object changes older ones over.
- 2026-12-24 22:48 UTC  Objects tab: the library list always shows at least three entries; in a low window the list tabs at the bottom give way first. Spike track and Spike road are in the library beside Dynamic track.
- 2026-12-25 03:20 UTC  Third key preset is called Classic, the second Latitude / longitude origin alternate. Older saved names still work.
- 2026-12-25 22:03 UTC  Settings > General > Import TSRE settings... takes over every value of a TSRE settings.txt that ORE has too; the button on the Map tab is gone.
- 2026-12-25 22:18 UTC  Tools > Lift and shift tile: every object, track and road of a tile, with its TDB places.
- 2026-12-25 22:18 UTC  Tools and right-click menus regrouped; right-click has Track, Position and rotation, and Here submenus.
- 2026-12-25 22:54 UTC  Select next track piece (right-click > Track, Alt+N). Smooth curve / angle close open joints between the selected pieces.
- 2026-12-25 23:32 UTC  The spike marker is at the pointer as soon as a spike path starts. A dragged track piece snaps the end that comes near other track, the far one too. New track has a blue pole at every open end.
- 2026-12-26 00:23 UTC  Camera snap works on track saved since the route was opened.
- 2026-12-26 00:45 UTC  Del deletes roads directly, without Z; their lines stay in the RDB.
- 2026-12-26 01:05 UTC  Y and Alt+Y (and their menu entries) shape the ground at once, without a preview.
- 2026-12-26 01:54 UTC  Ctrl+N selects track pieces the opposite way of Alt+N. Shift makes straight up / down 5 times faster. The wheel moves the selected track piece only, not the camera too.
- 2026-12-26 02:17 UTC  Del on a road removes its lines from the RDB too.
- 2026-12-26 03:27 UTC  Water turned on in a tile without a water level gets one that shows. A message says when water lies under the ground.
- 2026-12-26 03:32 UTC  Terrain, Water: buttons that turn water on or off for the whole tile.
- 2026-12-26 14:20 UTC  Rebuild TDB keeps platform lengths and saved joints, leaves doubled track out; join angle 5 degrees.
- 2026-12-26 15:31 UTC  Rebuild TDB and Check TDB no longer list exact overlaps.
- 2026-12-26 15:46 UTC  View > Overlapping track (not in the TDB), shaded salmon. Rebuild TDB and Check TDB list overlaps for information, not as problems.
- 2026-12-26 15:56 UTC  Small gaps between track pieces are smoothed in the TDB (Settings > Track, up to 15 cm).
- 2026-12-26 17:01 UTC  Camera and mouse speeds can go down to 0.001; Ctrl also slows straight up / down to a tenth.
- 2026-12-26 17:11 UTC  Settings are the same for every route: "Settings for: This route only" is gone, and values older builds kept in a route's ORE-route.ini are no longer used. Only the latitude / longitude origin stays with the route.
- 2026-12-26 18:52 UTC  Plan view shows the track also when it is opened after the route has loaded.
- 2026-12-26 19:20 UTC  Plan view: train paths (.pat) can be made, opened, changed and saved. The map redraws only when something changed.
- 2026-12-26 20:04 UTC  Ctrl always moves the camera 10 times slower and Shift 4 times faster than the camera speed. The settings Camera speed (Ctrl) and Camera speed (Shift) are gone.
- 2026-12-26 20:50 UTC  Plan view: tiles with map textures and heights are cream, terrain without map textures is pale blue.
- 2026-12-26 23:05 UTC  F2: terrain object and shadow are saved on objects without a StaticFlags line; collision is a choice.
- 2026-12-26 23:12 UTC  Lift and shift tile: objects past a border go to their new tile at the save, marked by the tile they started in; Finish shifting.
- 2026-12-27 00:37 UTC  X and Shift+X look for the nearest open end in all three dimensions.
- 2026-12-27 02:40 UTC  Spike path: tracks beside it (Left / Right, spacing), band edges visible through the ground, Edit spike path follows moved track, other keys and menu items cancel.
- 2026-12-27 02:51 UTC  Straighten track (Tools, right-click > Track). Set grade of selected run: starting and ending elevation.
- 2026-12-27 03:01 UTC  Edit joined spike paths. Spike path: a new dynamic track at every spike, so the track meets the height of each one.
- 2026-12-27 03:28 UTC  Position pane: Tile = the tile the camera is over, always up to date; the pointer rows are filled again, its tile is in Ptr tile.
- 2026-12-27 04:08 UTC  OpenRailwayMap lines are 1 m wide on the ground; OpenRailwayMap tick in the plan view. No new keys.
- 2026-12-27 04:44 UTC  Plan view: right-click a tile to download its heights and imagery, clear its imagery, or remove it; the tiles queue up and run in the background. No new keys.
- 2026-12-27 05:17 UTC  EXPERIMENTAL: plan view, right-click > OpenStreetMap: spike paths, dynamic switches and forests from an .osm file. No new keys.
- 2026-12-27 13:49 UTC  Grade unit 1 in X. Plan view: Ctrl + click and Shift + box select tiles, right-click on them acts on all. Library list without the Class column, picture beside it.
- 2026-12-27 13:52 UTC  Settings > General > Camera height lock: the . key as a tick, now remembered.
- 2026-12-27 14:22 UTC  Terrain editing: graphics memory is freed, undo data is on disk. OpenStreetMap: menu shows all entries, export page, 25 m from existing track.
- 2026-12-27 14:34 UTC  Icon bar under the menu: Open, Save, Undo, Redo, the pointer's tool, Settings.
- 2026-12-27 15:00 UTC  Patch and Materials tabs: the picture and the buttons are right of the list.
- 2026-12-27 15:30 UTC  Settings > Services: the addresses of all internet services. Plan view > OpenStreetMap > Download map data.
- 2026-12-27 15:38 UTC  Canadian HRDEM heights come from Canada's new height files; the old service is closing.
- 2026-12-27 16:05 UTC  Tile jobs of the plan view: the downloads can go on in a program of their own (ORE-Downloads.exe) after ORE is closed.
- 2026-12-27 17:57 UTC  Plan view: year of the map texture, four-way arrow on shifted tiles. Status bar with the place under the pointer (View > Status bar).
- 2026-12-27 18:12 UTC  Lists and number boxes in the panes no longer change with the wheel or the arrow keys by accident.
- 2026-12-27 18:22 UTC  Packed and binary .w files can be edited; a save writes them as text.
- 2026-12-27 18:55 UTC  Plan view: no longer locks up when it opens under the pointer with the status bar on.
- 2026-12-27 19:19 UTC  Save: a progress window while the files of many removed tiles are deleted.
- 2026-12-27 19:30 UTC  Position window: To tile jumps to a typed tile.
- 2026-12-27 19:52 UTC  Lift and shift: the list of moved tiles is kept at a save that could not write one of the files.
- 2026-12-27 20:11 UTC  Map tab: Area starts with the tile under the pointer. Height and Map tabs name that tile.
- 2026-12-27 20:18 UTC  Settings > Imagery > Imagery service is a list of the saved services.
- 2026-12-27 20:24 UTC  Plan view: a click on a map line offers to make it a spike path. No new keys.
- 2026-12-27 21:02 UTC  Lift and shift tile: Find shifted tiles. No new keys.
- 2026-12-28 04:58 UTC  Tools > Shape viewer, Tools > Unused and missing files.
- 2026-12-28 06:16 UTC  Shape viewer: track and offsets.
- 2026-12-28 06:43 UTC  Shape viewer: parts, animations, key bar, ORE-ShapeViewer.exe, log.
- 2026-12-28 12:43 UTC  Shape viewer: height of the track, wire, Browse, several files in one place.
- 2026-12-28 16:03 UTC  Launcher: which folders a content folder must have.
- 2026-12-28 16:07 UTC  The zip of a build is named ORE-<build>.zip.
- 2026-12-28 16:08 UTC  Status bar: compass heading.
- 2026-12-28 17:38 UTC  Check TDB, Rebuild TDB and Check route objects show a window with a progress bar.
- 2026-12-28 17:47 UTC  Check TDB and Check route objects offer to rename a folder TrackProfile to TrackProfiles.
- 2026-12-28 22:07 UTC  Editing lock for routes on a shared drive: who opens a route later gets it read-only or takes it over.
- 2026-12-28 23:44 UTC  Track follows terrain (Tools, right-click > Track). Smooth angle keeps fixed track pieces. Ruling grade for both.
- 2026-12-29 00:37 UTC  Shape viewer: Convert to PNG.
- 2026-12-29 02:41 UTC  Forests are placed from the object list, class "(forest)". No new keys.
- 2026-12-29 03:51 UTC  7 = eraser, 8 = brush round / square (terrain brush, Materials). Plan view: Remove point for train paths.
- 2026-12-29 05:23 UTC  Smooth angle, Track follows terrain, Set grade: pieces with 2 to 9 tracks and tracks side by side.
- 2026-12-29 06:07 UTC  Spike path: up to 20 more tracks on each side. Smooth curve and Straighten track take all tracks of a path, and tracks side by side.
- 2026-12-29 12:40 UTC  Objects with a .gltf or .glb shape can be selected with the mouse.
- 2026-12-29 14:15 UTC  The shapes of dynamic switches are stored in the route's own SHAPES folder; switches made before are brought in.
- 2026-12-29 14:40 UTC  View > USGS topo maps; USGS topo tick in the plan view. No new keys.
- 2026-12-29 14:54 UTC  USGS topo maps are a layer of their own above the OSM overlay: View > Topo map options with scale, year, Opacity and Offset.... Plan view: tick OSM map, button Topo map.... No new keys.
- 2026-12-29 16:54 UTC  Log level debug: lines "scenery" tell how long placed objects and train cars took to show. No new keys.
- 2026-12-29 18:24 UTC  New key 9: paint a line between two clicks (Materials), with handles; Enter paints it, Escape drops it.
- 2026-12-29 19:13 UTC  Right-click > Hide object and View > Restore hidden objects.
- 2026-12-29 19:51 UTC  New key 0: capture the ground inside the brush as a material; also right-click > Here > Paint > Pick for painting.
- 2026-12-29 22:51 UTC  A click on track that is not in the TDB / RDB adds it (setting Re-add to TDB on TrackObj Select).
- 2026-12-30 05:00 UTC  Tools > Clean up tsection.dat, Tools > Tile cleanup.
- 2026-12-30 05:41 UTC  Tile cleanup: removed tiles without terrain have the cross in the plan view too; leaving names the files that wait for a save.
- 2026-12-30 18:13 UTC  A second click or Alt+F4 within 1.5 s after a pane or window closed does not close ORE. No new keys.
- 2026-12-30 18:51 UTC  Closing ORE during a Map tab download asks whether ORE-Downloads.exe shall go on. No new keys.
- 2026-12-30 19:48 UTC  Fixed: an error while typing in the search box of the object list. No new keys.
- 2026-12-30 20:50 UTC  Check TDB: a double-click on a row also shows the piece in yellow. No new keys.
- 2026-12-30 21:05 UTC  Edit window (F2): StaticDetailLevel is any whole number, for track, dynamic track and forests too. No new keys.
- 2026-12-30 21:08 UTC  A changed StaticDetailLevel also moves the object under the Tr_Watermark of that level at the save; copies keep the level of their source.
- 2026-12-30 21:19 UTC  A saved .w file has its objects grouped by StaticDetailLevel, one Tr_Watermark a level, all above 10 under 10. Setting Delete Tr watermarks removed.
- 2026-12-31 01:42 UTC  F2: Static flags and Grade are rows of the property table, which is under the rotation; moving table rows are last. Enter in the table applies. Copy position and Copy position + rotation buttons.
- 2026-12-31 01:49 UTC  Only the camera's tile and the 8 around it are loaded, without the distant mountains (Settings > Viewport > Load only the 9 nearest tiles; off = as Open Rails).
- 2026-12-31 02:07 UTC  Lift and shift tile: joints are repaired with each move (tick). Names and lines of platforms, sidings and speed posts follow a move before the save.
- 2026-12-31 02:14 UTC  Plan view, right-click > Lift and shift tiles: the selected tiles are moved together, in one Undo step.
- 2026-12-31 02:33 UTC  Lift and shift tile: Move train paths too (tick), Bring paths along.
- 2026-12-31 04:19 UTC  Plan view: Shift + box works over the whole route, and the number of selected tiles stands on the map.
- 2026-12-31 04:22 UTC  Plan view: button Select tiles with objects.
- 2026-12-31 04:34 UTC  Lift and shift tile: signals, mileposts and platforms past a border go to the next tile's .w file at the save too, no more Outside its tile rows for them.
- 2026-12-31 04:50 UTC  F2: as narrow as the Position window (F5). Moving table, car spawner and forest values are rows of the property table; no table offset rows. Copy Pos, Copy Pos/Rot, Paste Pos/Rot. File name of track: a shape of the route too, also while in the TDB / RDB, and a button ... .
- 2026-12-31 14:11 UTC  Terrain pane: **Preset 1** to **Preset 3** for cut and fill and for the brush (Ctrl + click saves). Ballast below rail takes negative values.
- 2026-12-31 14:34 UTC  Paint along: the texture can match the heading of the track or road or the orientation of a shape, with a rotation and a texture size (Terrain pane, Materials).
- 2026-12-31 21:18 UTC  **Shift+Y** (brush on): cut and fill for the track inside the brush. Changed heights show at once, the ground at the brush or selection first.
- 2026-12-31 22:42 UTC  Corrected: which objects stay in their .w file after Lift and shift tile. No new keys.

## Starting ORE

1. Unzip `ORE-<build>.zip` (e.g. ORE-127.zip) into its own folder, e.g. `E:\ORE` (not into the Open Rails folder).
2. Run `ORE.exe`. Needs the .NET 6 Desktop Runtime (already present if Open Rails unstable runs).
3. Launcher (laid out like Open Rails Menu.exe):
   - **Folder**: content folder (Open Rails folders, then recent ones). It must have `Global` (with `Shapes` and `tsection.dat`) and `Routes`; missing
     folders of these can be created. `Sound`, `Trains` and `Global\Textures` are only named in the line at the bottom when they are not there.
   - **Route**: routes in that folder (name from the .trk).
   - **Starting at**: one list. "Path: (route default start)" = RouteStart in the .trk, facing north;
     "Path: <place>" = the start of a path (camera at its first node, facing along it); then the route's
     stations, platforms and sidings (the camera starts there).
   - **Time / Season / Weather**: how the route is drawn (default 12:00, summer, clear).
   - **New route...** (beside the Route list): name, folder, start, template route, ground texture and height, 1 / 3 x 3 / 5 x 5 tiles.
     **Map...** opens a world map (OpenStreetMap, railway lines from OpenRailwayMap): drag moves it, the wheel zooms at the pointer, a click
     sets the place, and the starting terrain tiles are outlined. Latitude longitude or tile x z can still be typed. Signals, environments
     and the shapes they use are copied from the template route, which is not changed.
   - **Read-only** (beside Open Route): changes can be tried in the 3D view, nothing is written to the route.
   - **Route in use**: while a route is open for editing, `ORE-editing.lock` in its folder says who edits it, on which computer and since when.
     Whoever opens it later is asked: **Open read-only** (Enter), **Take over editing** (after a crash, or when nobody works there) or Cancel. The question
     shows the last sign of life; ORE writes one every 5 minutes. A lock left by a crash on the same computer is replaced without a question.
     The one who loses the route is told within seconds of the file arriving, the window bar says who edits, and Save asks before it takes the route back.
     When the other one closes the route, a message says so and File > Reopen opens it for editing. Dropbox, OneDrive and Google Drive need a
     moment to bring the lock to the other computers, and none comes while a computer is offline: two people who open a route in the same moment
     both start, and the later one is stopped when the files arrive. Settings > Route Files: Editing lock (on), Your name.
   - **Settings...**: ORE settings (saved in `ORE.ini` beside ORE.exe). They are the same for
     every route. Only the latitude / longitude origin (Route Files tab) belongs to the chosen route and is kept in its `ORE-route.ini`, so it goes with the route folder.
   - **Shape viewer...**: starts `ORE-ShapeViewer.exe` without opening a route (see Tools > Shape viewer).
   - **Open Route**: opens the 3D viewport.

## 3D viewport keys

| Key | What it does |
|---|---|
| W / Up arrow | Move forward along the view |
| S / Down arrow | Move back |
| A / Left arrow | Move left |
| D / Right arrow | Move right |
| Space + W / S (or Up / Down arrow) | Move straight up / down; with Shift 5 times faster |
| PgUp / PgDn | Move straight up / down; with Shift 5 times faster |
| Shift (held) | Fast (speed 40, Settings > Viewport) |
| Ctrl (held) | Slow (speed 1, Settings > Viewport) |
| Mouse wheel | Move forward / back (2.5 x speed m per notch; Ctrl = a tenth, Shift = 5 times, also for raising / lowering). With objects selected: raise / lower them 0.1 m per notch (not track pieces; sound sources and regions included; one Undo step per run of turns) |
| Right mouse drag | Look around. Speed: Settings > Viewport > Mouse speed (0.001 to 20) |
| . (period) | Lock height on / off: forward movement stays level. The same switch as Settings > General > Camera height lock, and remembered |
| / (slash) | Stick to terrain on/off (camera stays 2 m above the ground) |
| Left click | Select the object under the pointer (empty ground clears the selection) |
| Left click again, same spot | Next object under the pointer (objects sharing a place or overlapping) |
| Shift + left click | Add / remove one object |
| Left drag (starting off the selection) | Select every object whose centre is inside the rectangle (Shift+drag adds) |
| Drag an arrow of the 3-axis gizmo (selected movable objects) | Move along that axis only: red = X (east), green = Y (up), blue = Z (north); Ctrl = 0.1 m steps. The white centre square moves along the ground. The pointer turns into a 3-axis arrow over the gizmo or a selected movable object. One Undo step |
| Left drag starting on a selected object | Move all selected objects (sound sources and sound region markers too, not track pieces) along the ground (the objects and their cyan boxes follow the pointer, a white outline stays where they started; saved as an edit on release, height above ground kept, one Undo step) |
| NumPad 8 2 4 6 (objects selected, NumLock on) | Move the selected objects forward / back / left / right by the Move step (Settings > Placement, 0.25 m); forward = compass direction nearest the view. Ctrl = 0.1x, hold to repeat. Arrow keys and W/A/S/D always move the camera |
| NumPad 9 / NumPad 3 (objects selected) | Raise / lower the selected objects by the Move step |
| C | Camera snap on/off (follow the track, see below). Off at start |
| F2 | Properties pane show/hide (edit the focused object; docks below the Objects tab, or floats). For a track piece the header also says whether it is in the TDB, not in it, or waiting to be added / removed |
| Right click (no drag) | Object menu: Paint (see Paint along), Properties (opens the Edit window), Set switch to diverging / main route (junction track pieces), Signal aspect (signals), Close / Open level crossing, Add sound source here, Save current location, Delete |
| G / Shift+G | Throw the next switch ahead of / behind the camera (camera on or within 1 m of a track). Camera snap follows the route set |
| F5 | Position pane show/hide (floating at the top left of the 3D view by default; its title strip buttons dock it left or right, below the other panes on that side; Settings > General > Position pane position) |
| F6 | Platform and siding labels on/off (Open Rails' key; Shift+F6 = next mode: platforms only, sidings only, both) |
| F7 | Open Rails' train / car labels key. Nothing to label in the editor (no trains) |
| F10 | Warnings window show/hide |
| PrtScrn | Screenshot ("ORE date time.png") to Settings > General > Screenshot folder, or the Open Rails screenshot folder when empty |
| Ctrl+S | File > Save: write edited objects to the .w files, and the track database when it changed (pending Z toggles are rebuilt first) |
| Ctrl+Z / Ctrl+Y | Edit > Undo / Redo |
| Ctrl+X / Ctrl+C / Ctrl+V | Edit > Cut / Copy / Paste (paste lands under the mouse pointer) |
| Ctrl+L | Locations > Save current location (dated name; rename it in Settings > Saved Locations) |
| Alt+C | Turn the nearest turntable (or move the transfer table) clockwise while held; on release it stops at the next track (Open Rails' key) |
| Ctrl+C | Same, counterclockwise. Only when no objects are selected; with a selection Ctrl+C is Copy |
| = / - | Time of day later / earlier while held (one hour per second; not saved). Shift = more / less fog, Ctrl = more / fewer clouds, Alt+P = next weather. Open Rails' own keys, changed in Open Rails' options. With a consist on the track = and - slide it instead |
| Z | Toggle the selected track pieces (track and dynamic track, also road pieces) in or out of the track (road) database. The shape stays in the .w file. A piece in the TDB: 1st Z = waiting to be removed (its yellow line and markers disappear), 2nd Z = waiting to be re-added where it is now (orange line; its nodes are recalculated, so a moved piece can join other track or get a node of its own), 3rd Z = back as saved (a piece moved meanwhile goes back to 'removed' instead). A piece not in the TDB: Z = waiting to be added (orange), Z again = back as saved. Nothing is recalculated until Tools > Rebuild TDB or Ctrl+S. Undoable (Ctrl+Z). **Several pieces of mixed state:** if any is in the database (as saved), Z takes all out; if some are pending and some out, Z makes all pending (removed ones re-added and recalculated). A junction / crossing with any path in the database counts as in. Overlay track (the two dynamic tracks drawn over a dynamic switch, and pieces listed in ORE-overlays.txt by Check TDB) is skipped: it never goes in the database |
| Alt+Z | Whole track node: every piece of the selected pieces' track (vector) node(s) out of the database (when any is in); Alt+Z again = back as saved. Junction / crossing pieces whose other paths belong to other nodes are left alone (Z them by hand). Undoable |
| Del | Edit > Delete: delete the selected objects (track pieces only when out of the TDB or waiting for Z; roads at any time, their RDB lines go with them) |
| X | Place mode with a track shape: next attach end of the piece (the end that joins the open end) |
| X (one unlocked track piece selected) | 1st press = its nearest end joins the nearest open end (within 50 m, height included, so track on a bridge above or a line below is not taken for the one beside the piece), taking that section's angle (and grade with Match grade); each further press flips it so the next end (pin) joins that open end, round and round |
| Shift+X (one unlocked track piece selected) | Join both ends, keeping the end attached now (e.g. a switch turned to its 2nd or 3rd pin): dynamic track is refitted to meet both seamlessly; a fixed shape keeps its heading and is tilted to land within the join gap |
| NumPad 9 / 3 (spike path running) | Next spike 0.5 m higher / lower (Ctrl 0.1 m) |
| Backspace (spike path running) | Remove the last spike added |
| E | Select mode (ends Place / Auto-place / Rotate) |
| Q | Place one piece (needs an entry chosen first; as P, but never ends Place mode) |
| P | Place one: a left click places the entry chosen in the Object Placement panel on the ground under the pointer (green box = where it will go), then the pointer selects again. P or Esc without a click ends Place mode. Needs an entry chosen first |
| Alt+P | Place many: as P, but the piece stays ready after each click until Alt+P, P, E or Esc |
| R | Rotate drag on/off: left-drag left/right turns the selected objects (0.5 degree per pixel). One Undo step per drag |
| NumPad 8 / 2 / 4 / 6 (Rotate mode, R) | Tilt the selected objects about their own axes by the Rotate step: 8 = front down, 2 = front up, 4 = lean left, 6 = lean right. Ctrl = one tenth; hold to repeat. A run of presses is one Undo step |
| H / N / O (objects selected) | To ground height / square to the ground slope / reset pitch and roll (also right-click > Align) |
| NumPad 7 / NumPad 1 | Turn the selected objects left / right by the Rotate step (5 degrees; Ctrl = one tenth; hold to repeat). In Place mode they turn the object about to be placed |
| Esc | Ends Place / Auto-place / Rotate mode first; then: clear everything selected (also cancels a drag in progress and hides the white start outlines). Works in the Edit, Position and Warnings windows too. To close ORE use File > Exit or the window's close box (asks to save unsaved changes) |

## Tool pane and object placement (P2)

The window is menu on top, then three regions: left | 3D view | right. The 3D view always gets what is left. Each pane
has a title strip whose small buttons dock it left, dock it right, float it in its own window or close it:

- **Tool pane** (Settings > General > Tool panel position, default right): one window with the tabs **Objects**,
  **Terrain**, **Height** and **Map**. Terrain mode is on while the Terrain tab is showing. Show / hide it with View >
  Windows > Tool pane; Tools > Import heights and Tools > Map imagery open their tab.
- **Objects tab** (object placement): the object library at the top, the
  placement modes and settings in the middle, the Recently used / Recently selected / Favorites tabs at the very
  bottom. Drag the two bars between the parts to resize them (remembered). When the window is too low for all of it, the
  list tabs at the bottom go first, then the placement settings shrink, then the thumbnail goes; the library list always
  shows at least three entries. All of it comes back when there is room.
- **Properties (F2)** (Settings > General > Properties pane position) - on the same side it goes below the tool pane
- **Position (F5)** (Settings > General > Position pane position) - floating by default
  **Tile** is the tile the camera is over. **Pointer**, **Ptr tile** and **Geo** are for the ground under the mouse pointer and
  keep their last values while the pointer is outside the 3D view.

Panes on the same side are stacked; drag the bars between them to change heights, and the bar beside the 3D view to change
the width. A side with no pane is 0 wide. Keys go
to the 3D view unless a text box, number box or drop-down in a pane has the focus (click the 3D view to give them back).

- **Library (top part)**: every entry of the route's .ref file (and addons\*.ref), every .s in the route's SHAPES folder
  and its subfolders that the .ref does not name (class "(not in .ref)"), the track shapes named in tsection.dat (class
  "(Track shapes)", as MSTS RE lists them; files in Global\Shapes or the route's SHAPES) and the other shapes in
  Global\Shapes (class "(Global shapes)"). Track shapes (and the "Dynamic track" / "Dynamic road" entries) are laid in
  Place mode as described in Track laying (P3). "Spike track" and "Spike road" stand beside them: double-click, or Place, starts a
  spike path (the Spike path pane opens; same as right-click > Spike path: Start); global shapes that aren't track are not placeable yet;
  "Placeable now only" doesn't hide them when their class is chosen. Rest the pointer on a row for its class. Every list shows an entry's description, or its
  file name when it has none. Search: each word matches anywhere in the
  name (wildcard at both ends; * and ? also work inside a word). Class filter, "Placeable now only" (static, gantry,
  transfer, forest, collide objects). Click an entry to choose it (thumbnail, details and buttons to the right of the list: grey at once, textured when the entry stays chosen
  2 seconds, cached as JPG in UserData\Thumbnails; View > Object thumbnails turns pictures off); double-click
  = choose and switch to Place mode. "Add to .ref..." writes chosen browsed shapes into the .ref under a class you name
  (.bak backup first).
- **List tabs (bottom part)**: Recently used (entries you placed), Recently selected (objects picked in the 3D view),
  Favorites. A click on any of them makes that shape the entry to place until you choose another; double-click on a
  Recently selected object selects it and goes there. Right-click an entry or object > Add to / Remove from favorites.
  Favorites and Recently used are kept per route in `<route>\ORE-route.ini`; Recently selected is for the session.
- **Placement (middle part)**: mode buttons Select (E), Place (P / Q), Auto-place, Rotate (R); the line under them says what the
  mode does. **Place tab**: stick to track / road / both / snapable objects (end-to-end), rotation only, use
  the .ref's random rotation/offset, extra random heading/offset, grid, angle snap, turn around each object's own centre
  or the selection centre, heading box + Reset, and the Align buttons. **Auto-place tab**: click near a track or road
  line to place the chosen entry every Step metres: along the whole track node under the click, or forward / back from
  the click. Forward and back carry on across junctions (main route when defined, else the straightest way) up to Max
  auto-placement (Settings > Placement). Objects can face along the line, with a side offset and extra rotation.
  "Delete last placed" undoes the last batch.
- In Place mode a green box follows the pointer where the object will go; a left click places it. When nothing is
  placed the status line says why and the log has an "ORE place:" line.
- **Placing on a tile with no .w**: an empty .w and .ws are made at once. A tile with no terrain (.t) is allowed for
  now (a warning is logged); terrain editing (P5) will add the .t.
- Placed objects get UiD = highest in the tile + 1, are undoable, and are written by Ctrl+S like pasted objects.

Right-click menu additions: **Pick for placement** (the object's shape becomes the entry to place, if it is in the
library); **Copy position**, **Copy rotation**, **Copy position+rotation** (from the object under the pointer; also put on
the Windows clipboard as text) and **Paste position / rotation** (onto every selected object that can move; a position
in another tile takes the object there; undoable); **Rotate 90°** (selected objects, clockwise, one undo step); **Align** > To ground height, To ground slope, Reset pitch and roll, To nearest track or
road (level), the same with its grade (for bridges and platforms on a slope), Centre on nearest track or road (sideways only, the height stays; both within the snap radius of the line); **Add to favorites** (when the object's shape is in the library); **Animate** (ticked = on; only for static objects
whose shape has animations): sets or clears the .w Animate flag (StaticFlags 00080000, as MSTS), so the shape's
animation plays in ORE and Open Rails. Undoable, saved by Ctrl+S, applies to every selected animated static object.

## Track laying (P3)

- **Laying a piece**: choose a track shape (class "(Track shapes)", or the route's own from <route>\OpenRails\TSECTION.DAT)
  or "Dynamic track (straight)" / "Dynamic road (straight)" (10 m; Settings > Track > dynamic track length) and press Q / P.
  Open ends near the camera get cyan posts. Within the snap radius (4 m) of an open end the piece joins it exactly
  (yellow post = the end it joins, magenta = the piece's attach end); **X** picks the next attach end. Otherwise it sits
  free on the ground (NumPad 7/1 turn). Road pieces join only road ends. Click lays it; keep clicking to lay a chain.
  Laid pieces go in as pending TDB / RDB adds (orange) and are built into the databases by Ctrl+S or Tools > Rebuild TDB.
- **Track tab** (Objects tab): Snap to open ends (on by default, off for the session when unticked), "Match
  angle / grade of the joined section", "Follow terrain" (grade from the ground under the far end, capped by the max
  grade change). The status line says where the piece goes; red = refused (a piece may touch at most 2 tiles) or over the
  grade change limit (allowed).
- **Junction onto junction**: a 0.2 m dynamic track goes between them automatically (Settings > Track > junction link).
- **Loops** are allowed with a warning (Open Rails can crash on a loop without signals).
- **Moving**: a single track piece out of the TDB, dragged with the mouse, snaps the end that
  comes near an open end onto it on release, before the joint it was dragged from; open ends near the camera have cyan posts meanwhile
  (also when its origin comes to lie in the next tile, see **Across a tile border**). Pieces in the TDB stay locked until Z takes them out.
- **Across a tile border**: an object belongs to the .w file of the tile its origin is in. When X, a drag, the NumPad keys, F2 or
  a pasted position takes the origin over the border, ORE moves the object to that tile's .w file
  (one undo step). It keeps its UiD. If a plain object there has that number, that object gets a new one; if other track has it, the
  moved piece gets a number above every one the TDB and RDB use. These stay in their tile and stop at its edge: sound sources, objects with track items (signals, speed
  posts, platforms, sidings...), turntables and transfer tables, and spike switches still drawn by overlay tracks.
- **F2 for track**: Grade row in the property table (in the grade unit: per mille, percent, degrees or 1 in X, Settings > Track; see **Grade unit** below) for every track and road
  piece; for dynamic track a Sections grid, one row per section: Type (Straight / Curve), Length (m), Angle (degrees,
  + = right) and Radius (m). A curve's length follows its angle and radius; typing a curve's length changes its angle.
  Up to 5 rows (the empty last row adds one; select a row by its number and press Del to remove it), and a Track profile
  drop-down. Apply makes a new dynamic track in its place (one undo step). Curves under the minimum radius (150 m) are
  allowed with a warning. Locked while the dynamic track is in the TDB (Z takes it out).
- **Grade unit** (Settings > Track): per mille, percent, degrees or **1 in X**. 1 in 80 climbs 1 for every 80 along, in feet or metres alike; a smaller X
  is steeper (1 in 40 is twice 1 in 80), a larger X gentler. Type only X; a minus is down (-80), 0 or "level" is level. "1 in 80" can also be typed into
  Properties (F2) with the other units. With 1 in X the elevation profile labels the grades that way too. Choosing another unit converts Max grade change.
- **Crossings**: track that crosses other track at the same height (within 0.5 m, Settings > Track) gets a crossover item
  pair at the crossing when the TDB is rebuilt (for signal protection); the rebuild report lists them as "Crossing".
- **Select all track on this node** (right-click > Track, with track selected): selects every piece on the selected track's node of
  the track (or road) database, from switch to switch. Switches and crossings shared with other nodes are left out. Track
  that is not in the database yet: the plain track joined to it, up to the next switch.
- **Select next track piece** (Alt+N) and **Select track piece the other way** (Ctrl+N), both on right-click > Track: add the
  nearest piece, up to 25 m away, at one end of the selected run. Alt+N goes the way the camera looks at the first press,
  Ctrl+N the opposite way. Each goes on at its own end, also when the line turns, so they can be mixed. Behind a switch
  Alt+N takes the leg the camera looks along.
- **Show elevation profile...** (right-click > Track, with track selected): a window with the height and grade along the selected
  track, end to end. Point at the line for distance, height, grade and piece; double-click looks at the place; Read
  selection again draws what is selected now. Dotted lines = joints, red rings = height steps at a joint. Track that
  branches or has gaps is drawn as several runs. Feet or metres as in the Settings.
- **Create dynamic switch (EXPERIMENTAL)**: right-click built track (dynamic or standard static, not road) > Create
  dynamic switch. The clicked point on its centre line becomes the sever point and the first spike of a new track spike
  path (a path being edited is applied first). Click the next spike: it decides which way along the track the switch
  leaves (direction agnostic), and the path runs through your spikes as usual (within 10 m of the sever point spikes need
  only 25% of the spike clearance, 10-20 m 50%). Apply builds it: the track is cut at the sever point, a junction takes
  up to the Longest spike switch (Settings > Track, 20 m; less on a short piece, down to 5 m), its continuing path is the original track over that length, its
  diverging path is the new path's first metres; the original track and the new path carry on after it. One undo step.
  - **Static track**: ORE takes the piece's lines, curves and grade from tsection.dat, removes the piece and lays dynamic
    track in the same place: before the junction, and after it. On a double (or triple) piece the other tracks become
    dynamic track too. Rails and ballast then look as the route's track profile, not as the old shape. Not possible on
    switches, crossings, tunnels, rack track, turntables and pieces with more than 4 tracks; the message says why.
  - **One object**: the switch draws itself. ORE makes its shape from the route's track profile and Save puts it in the route's own
    SHAPES folder as ORE_<route>_Switch<number>.s (with .sd). The world file and the route's OpenRails\TSECTION.DAT name it
    there, so nothing outside the route changes and the switch goes along when you copy the route. Switches made before with a
    shape in Global\SHAPES are brought in when the route is opened, and also after the route folder got a new name: a message
    tells how many, and Save keeps it. The old files in Global\SHAPES stay where they are. The points don't move. Only with a track profile that uses 3D templates is the switch still drawn by two overlay dynamic tracks.
  - **Make switch one object** (right-click a switch made before, or its overlay track): gives it its own shape and removes
    the two overlay tracks. One undo step; the junction keeps its UiD and place, so the track database does not change.
  - The switch lies on the one track piece at the sever point. Where that piece or the new path is shorter than the set
    length, the switch is shorter too; it needs at least 5 m on the side the path leaves to. A click within 0.5 m of the piece's end is the end.
  - The parts keep the profile of the dynamic track that was cut; the new path has the profile of the Spike path pane.
  - Switches must be at least 0.5 m apart. The switch TrackShape (200000 up) goes to `<route>\OpenRails\TSECTION.DAT` (a
    new file includes the global tsection.dat; MSTS ignores it), its path sections are ordinary dynamic sections in
    `<route>\TSECTION.DAT`. Two dynamic tracks drawn over the paths show the rails (no moving points) and stay out of the
    track database (`<route>\ORE-spikeswitches.txt`). Restore point: ORE/Archive/*-before-dynswitch-20261220-1806.zip.
- **Spike path** (Tools > Spike path..., View > Spike path; its own pane, Settings > General > Spike path pane position):
  choose Track, Road or Objects and press Start (the pane opens by itself whenever spiking starts: Start, Smooth, Edit spike
  path). In the 3D view a click on the ground adds a spike and selects it; it goes where it lengthens the path least
  (before the first, after the last or between two). The track runs exactly through every spike: each gap between two
  spikes is one or two curves (or a straight) that meet the next gap's curves at the same angle, on one grade from spike height to spike height. The first spike near an open end starts the path on it, a later one
  near another open end ends the path there (directions kept). The path only changes when you click or drag a spike; the
  spike at the pointer is shown as a cylinder but doesn't pull the path. Spikes keep 4 m (Settings > Track > Spike clearance)
  from other track (road for a road path) centre lines; drop one right on a centre line (within 0.75 m) to cross that track.
  Right-click: Spike path Start (when none is running; Track / Road / Objects as last chosen in the pane), and while
  spiking Pause / Resume, Apply, Cancel. The spike at the pointer snaps onto any open track /
  road end within the snap radius (4 m; pending pieces too), shown by a yellow post; other open ends have cyan posts. The marker is at the pointer from the start, before the first click. Spikes are solid cylinders 0.5 m in radius and 1 m high standing at the spike's height (a thin line to the ground when lifted). Click a spike to select it (white, with a ring and the
  3-axis gizmo): drag an arrow to move it along that axis only (X / Z keep its height above the ground, the green Y arrow
  changes its height), drag the white square or the spike itself to move it along the ground. Del or the pane's Delete
  spike removes the selected spike, Esc unselects it, Shift+click deletes any spike, Backspace removes the last added, NumPad 9 / 3 (or the pane's box) set the next spike's height above the ground, so track
  can be lofted over terrain or objects. The path is shown live as an orange band as wide as the gauge (track profile, else
  the .trk, else 1 m) and 0.1 m thick (0.3 to 0.4 m above the track line); red with the reason in the pane when it
  crosses itself, doubles back or is longer than the maximum (2000 m) - such spikes are refused. The edges of the band and
  the spike posts are also drawn through the ground and objects, so a path that lies under the terrain can be seen. Pause leaves the path
  drawn while the mouse selects as usual; Apply makes it; Cancel leaves without building.
  Track / Road: small dynamic track steps (Settings > Track: step length 5 m, max curvature change 1 degree
  per step; grade per dynamic track within the max grade change), cut into dynamic tracks of up to 5 sections within 2
  tiles (sections per dynamic track: Settings > Track > Max sections per dynamic track, 5 = what Open Rails reads today;
  empty = no limit, only for an Open Rails without the 5-section cap - ORE itself can't read such track back yet), ending exactly on a chosen open end; pending TDB / RDB adds, one undo step, with the chosen track profile.
  Objects: the entry chosen in the Objects tab is repeated every Spacing metres along the line, Side offset to
  the right (negative = left), facing along the path, at the spikes' height above the ground (poles, fences ...). Wires
  between poles are not made (Open Rails telepoles are a separate object kind).
  "Top-down view while spiking" turns the camera to look straight down while the tool runs (remembered).
  **More tracks left / right** (Track only): how many parallel tracks run on that side, as seen from the camera, 0 to 20 each.
  Track spacing is the distance between the center lines (4 m; the default is Settings > Track). The
  curves are concentric and the heights are those of the path beside it. Looked at from the other end, the numbers change places
  and the tracks stay. All tracks are one spike path: one undo step, and Edit spike path opens, changes and replaces them together.
  A path with a curve too tight for the inner track is refused. Paths of a dynamic switch keep a single track.
  **Keys and menus**: while a path is being made or edited, any key of the key list (E, P, Q, Ctrl+S, Ctrl+Z, ...) and any menu
  item outside the spike commands cancels the path without building, as Cancel does, and then does its own job. The camera
  keys, the spike keys above and Esc don't cancel. While paused nothing cancels it.
- **Smooth curve / Smooth angle** (Tools menu, right-click > Track): select a connected run of plain track and / or dynamic track (no junctions)
  first. The selected pieces are taken as one line: joints between them that are open, out of line or overlap (up to 100 m and
  60 degrees) are closed, and the message tells how many. Its pieces become spikes in the Spike path pane with both ends fixed; adjust them if you like and press Stop.
  Smooth curve eases the curvature (and the grade within its limit). The run is replaced
  by small dynamic track sections; pieces in the TDB are taken out (Z) automatically. One undo step.
- **Smooth angle with fixed track pieces** in the run: every piece stays the piece it is and gets a new grade; both ends stay at their
  height. Done at once, one undo step; the message tells the largest change of grade before and after. The pieces have to be joined
  (Smooth curve closes open joints). One run of dynamic track only becomes a spike path, as above, with only the grade eased.
- **Several tracks**: Smooth angle, Track follows terrain and Set grade take pieces with 2 to 9 tracks; all tracks of a piece keep together.
  Smooth angle and Track follows terrain also take several lines at once: single tracks side by side, single pieces between double ones, runs
  on both sides of a switch. Each line keeps its own ends, and the message tells how many lines. When one track in the middle of the
  run is joined to track that is not selected, ORE names the piece: select that track too, or end the selection there.
- **Smooth curve and Straighten track with several tracks**: select any track of a spike path that has more tracks beside it, and all its tracks
  go along for the stretch that is selected. The same works for up to 41 single tracks side by side and for pieces with 2 to 9 tracks (they
  become dynamic track). The tracks have to begin and end beside each other, at one spacing and one height. The path's own track
  leads, else the middle one; the others follow it at the same spacing. Every track begins and ends where it did. More tracks left / right
  can still be changed before Apply. Tracks on the inside of a curve need the room: 20 tracks at 4 m need a radius over 90 m.
- **Track follows terrain...** (Tools menu, right-click > Track, below Smooth angle): the selected joined pieces (no junctions, up to 400) rise
  and dip with the ground. The pieces stay the pieces they are, each with one grade. **Largest change of grade over the run** counts
  from the steepest climb to the steepest fall of the whole run (1.5 %), and is spread over the joints. **Track above the ground** starts
  with the ballast depth of the Terrain pane. An end joined to other track stays, and its grade counts; a loose end follows the
  ground unless the tick is set. The window tells the grades, how far the track moves, and the bank and cutting that are left for
  Cut and fill to track. Signals, posts and other items go along; roads, scenery and the ground do not. One undo step.
  Tracks side by side (up to 15 m from one to the next) share the average ground, so they stay level with each other.
- **Ruling grade**: Smooth angle and Track follows terrain make no grade steeper than Settings > Track > Ruling grade (1 in 75). When the ends
  of the run can't be met with it, ORE works out the gentlest grade that does it and asks first.
- **Right-click Edit joined spike paths (n)**: shown when the path joins other spike paths end to end. They open as one path, also when
  one runs the other way: all spikes are there, and More tracks left / right go along all of them. The line stays as it is; the
  direction at a joint is kept until you change that spike or one next to it. Apply replaces them by one path, one undo step; undo
  gives the separate paths back. The maximum length counts once for each path. Only paths of the same kind and track profile that
  still have the pieces they were built with; not runs from Smooth curve, Smooth angle or Straighten track, nor over a switch.
- **Straighten track** (Tools menu, right-click > Track, below Smooth angle): the selected run, chosen as for Smooth curve, becomes
  one straight line between its two ends, on one even grade. One curve at each end turns from the direction of the track there into
  the line. Its radius is End curve radius in the Spike path pane (500 m; Settings > Track): larger is gentler and longer. Where
  the line would be less than a third of the whole, a smaller radius is used and the pane says which. A spike added in between
  bends the line to it. Apply replaces the run, one undo step; Edit spike path opens it again.
- **Right-click Edit spike path** (an object built by a spike path): its spikes go back in the pane, on the track where it lies
  now, also after it was moved, laid on the ground or regraded; Apply rebuilds the path and replaces what it built. **Right-click Track profile**: the selected dynamic tracks (not locked) get one of the route's
  track profiles (TrackProfiles folder) or the route default; one undo step.

## Track items and signals (P4)

- **Library**: classes "(Signals)" (sigcfg.dat signal shapes), "(Speed posts)" (speedpost.dat sets: limit, warning,
  resume, mile post) and "(Track items)" (Platform, Siding, Car spawner, Sound region). .ref entries of kind Signal,
  LevelCr, Pickup, Hazard, CarSpawner, Platform, Siding are placeable too.
- **Place (Q)**: click within the item snap distance (Settings > Items, 4 m) of a track line (road line for car
  spawners). A lime post shows where it goes. Signals and posts stand at the lineside offset (3 m) on the route's side
  (right by default), facing trains running in the track node's direction. Platforms / sidings / car spawners get two
  items, centred on the click. The object and its track database items are one Undo step.
- **Items tab** (Objects tab): "also on tracks alongside" makes a speed / mile post give items on other
  tracks within the post span distance (15 m).
- **Ctrl+F** on selected signals / posts: flipped (turned 180, items face the other way) -> shifted (other side of the
  track) -> shifted + flipped -> original. The lineside offset setting is used only when placing; shifting mirrors the
  shape's actual distance from the centre line (e.g. 2.1 m stays 2.1 m on the other side).
- **Moving** an item object (platform, siding, post...) slides it along its track node (the gizmo shows only the
  along-track arrow); its items move with it. A position typed in F2 or pasted (Paste position) moves the items too,
  along the track centre line only.
- **Signals:** the shape moves freely in all three directions (full gizmo); its items (start marker) stay where they are.
  Click the **start marker** on the track (or press on it and drag) to slide it along the signal path: the gizmo shows
  only the along-track arrow at the marker, all of the signal's heads move together, head 0 is linked again, and the
  shape follows at the same offset from the track. Click the shape again to go back to moving the shape alone.
  The start marker always stands where the item is in ORE's track database, so it shows changes before Ctrl+S.
- **Delete** removes the object and turns its items into placeholders (ids kept).
- **Right-click > Track items / signal links...**: the object's items. Columns: Head (head number, sigcfg.dat matrix
  and description, [primary] = head 0, [back] = back-facing), item id, node, distance, editable name / value (platform
  "station | platform | wait seconds | passengers", siding name, speed post value; Apply = one Undo step) and Signal link
  ("J24 route 1 -> node 57" = the node beyond that junction route). Clicking a head row draws a yellow box round that
  sub-object in the 3D view.
  For a signal the list has one row per sigcfg.dat sub-object (heads, plates, decor): tick On
  to turn it on or off (greyed = not optional in sigcfg.dat). A head turned on gets a track item (it lights up after
  Ctrl+S), a head turned off becomes a placeholder, and plate flags on the heads follow what is on. Only junction
  heads (JN_LINK) have a link - Open Rails reads no other links.
  For a signal the schematic below runs bottom to top: the signal's own track at the bottom, the main route straight up
  from each switch, left-diverging routes to the left, right-diverging to the right. Boxes are named by their first
  track node. Click a box: that path is drawn as a dashed green line in the 3D view from the signal to where protection
  ends. Double-click a box (or "Link head to path") links the selected head to it (green box = linked).
  Auto-link head 0, Unlink head.
- **Tools > Auto-place signals...**: with a "(Signals)" entry chosen, lists places with no facing signal: before facing
  junctions (one head per route, each linked, main route first) and past platform ends. Tick, choose "Primary head
  only" if wanted, Place ticked.
- **Tools > Gantry > Selected track / This tile / All tiles**: one window for placing and removing gantries. "This tile" is
  the camera's tile; "Selected track" runs between two junctions or ends.
  - **Gantry set**: the sets of the route's `gantry.dat` (as MSTS uses it; the .trk's GantrySet number is chosen first), or
    the shape chosen in the Objects tab ("Library: ...") standing over the number of **Tracks** you give. Spacing comes from
    the file and can be changed.
  - The shape is chosen by **track width**: the distance between the outer tracks + 5 m, so about 5, 10, 15 and 20 m for 1 to
    4 tracks. It is centred over tracks up to 7.5 m apart. More tracks than the widest shape covers get two rows side by side.
  - **Single track**: as the file's Style (2 = pairs), one, pairs, or one with its pole on the outside of curves.
  - **Height** and **Side** per shape (metres from rail level / the tracks' middle), kept in ORE-route.ini [Gantries]. Put one
    gantry right by hand, select it and press **Take offsets from selected gantry**; all later ones of that shape follow.
  - **Count** shows what would be placed. **Place** is one Undo step. A track that already has a gantry there gets no second
    one, so a run can be repeated.
  - **Legs stay off track and road**: every leg keeps 1.6 m from the centre line of any track and 2.5 m from any road path
    (.rdb), as Open Rails keeps forest trees off them. The legs are read from the shape. A gantry that would stand on one, or in a
    bridge up to 8 m above the rails, moves along the track by up to 35% of the spacing; if no place is clear, it is left out.
    Count and Place tell how many moved or were left out. Gantries already standing are not changed: remove the run and place
    it again. A shape with its pole at its origin needs a **Side** offset, else it would stand on its own track.
  - The list shows the gantries of the area by run (date and time), area, set and shape. Tick rows and **Remove ticked**. "No
    reference" = placed by hand, copied, or placed by another editor.
  - The reference is a line in each Gantry block of the .w file: `Comment ( "ORE gantry 20261222-131500 tile First Route" )`.
    Open Rails skips it. Saving the tile in another editor may drop it; the gantry then shows under "No reference".
- **Check TDB** also lists junction heads with no link, broken platform / siding pairs and speed limits / warnings with
  no value, and (group ".w item ids") .w item objects whose TrItemId is missing from the .tdb / .rdb item table or is an
  empty placeholder. Fix "delete the object" deletes the object (and any of its items that do exist), one Undo step.
- New signals and posts show in the 3D view after Ctrl+S (the track database reloads in place).

## Terrain (P5)

- **B** turns the terrain brush on and off. It opens the **Terrain** tab of the tool pane when needed. While the brush is
  on, the pointer is a paint brush (a cross for Samples and Holes), a yellow ring shows its size on the ground, the button at the
  top of the pane is yellow, and left clicks and drags edit the terrain instead of selecting objects. **B** again, **E** or the
  button turns it off. Showing the Terrain tab alone doesn't turn it on. The camera works as usual.
- **1-6** choose the tool (while the brush is on), as the tabs of the pane do: 1 Height, 2 Samples, 3 Patch, 4 Materials, 5 Holes, 6 Water.
- **[ / ]** brush smaller / larger; **Shift+[ / ]** intensity down / up. A yellow ring shows the brush on the ground
  (orange-red while Shift lowers).
- **Height**: drag to raise, **Shift**+drag lowers. Pane Mode: Raise, Lower, Raise to limit (stops at the start height
  plus the intensity), Set height (towards the pane value; **Alt+click** picks it from the ground), Flatten (towards
  the height where the stroke began), Smooth. Falloff smooth / linear / flat. One stroke (button down to up) = one undo.
  **Track lock** (on by default) keeps the ground under TDB track unchanged (1.5 m each side + margin, Settings >
  Terrain). **Keep 8 m heights** on a finer grid edits only the samples between the old 8 m ones.
- **Samples**: click selects the nearest sample (cyan post), **drag** selects a rectangle, **Shift** adds / removes; the
  pane sets the selected samples to a height, raises or lowers them, smooths them or flattens them to their average.
- **Patch** (patch textures, 128 m patches): **Alt+click** picks a patch's texture and mapping, or choose a TERRTEX
  file in the pane; click / drag puts it on the patches under the brush (white squares). Rotate 90, Mirror X / Y,
  tiling (repeats across the patch) and error bias act on the patch under the pointer.
- **Blocks of patches** (Patch tab): **Copy block** and **Paste block** copy a square of patches with their mapping (the
  patch under the pointer is the north-west corner). **Random turns** turns and mirrors patches by chance to hide the
  repeats of a texture. **Texture for route...** puts the chosen texture everywhere, or only in place of the one under
  the pointer, on tiles that have a .w file or lie next to one.
- **Materials** (procedural painting, Open Rails unstable): choose a material in the pane, or **Browse...** for any texture (**From Patch**
  takes the one chosen on the Patch tab); drag paints it into the tile's `.pmap` (4096 x 4096 = 0.5 m texels by
  default). **Shift** paints "imagery" (id 0) back, which shows the patch texture (later: the map imagery of P8).
  **Brush type**: Solid (full paint inside the ring) or Airbrush (builds up with the intensity while you hold).
  **Eraser** (**7**, or the tick on the tab): the brush takes painted materials off, so the map picture or patch texture under them shows
  again; the chosen material stays chosen. Holding **Shift** does the same for one stroke. The outline is orange-red while paint is taken off.
  It doesn't change textures put on patches with the Patch tab: **Patch > Restore imagery** undoes those. Track lock keeps the ground under track
  as it is, for paint and eraser.
  **Stroke** (**9**, or the line icon in the bar): Freehand, or Line. Click where the line starts; it follows the pointer until the
  second click. Then drag the handles at its ends, or the middle handle (or the line itself) to move it whole. Size, intensity, type,
  shape, material and eraser can still be changed. A click elsewhere, **Enter**, another tool, brush off or a save paints it as one
  undo step; **Escape** or **Ctrl+Z** drops it. **Ctrl** keeps the line along or across the view. Shift at the first click makes a line that
  takes paint off. Solid gives a full strip, Airbrush a soft one with the intensity as cover in the middle; a second line adds to it.
  Round brush: round ends. Square: ends cut off at the two places. Track lock keeps the ground under track free, as for the brush.
  **Brush shape** (**8**): Round, or Square with its sides along and across the view. Turn the camera to line up an edge; a stroke keeps the angle
  it began with. Hold **Ctrl** in a stroke to keep it on a straight line. Close to the camera Open Rails roughens the borders between
  materials by about a foot; the painted area itself is straight.
  **Alt+click** picks the material under the pointer. Open Rails shows materials only on the 3 x 3 tiles round the camera.
- **Paint merged on save**: every terrain save (Ctrl+S) draws the paint into the terrain textures, so it also shows farther
  away. Each painted 128 m patch gets its own texture `<tile>_paint_<east>_<south>.dds` in TERRTEX: its present texture or map
  imagery with the paint over it, also in Snow, Spring and Autumn when a texture has a version there. Textures that other patches use are
  not changed. The paint layer stays: paint more, erase or undo, and the next save makes the texture again from the
  original. `<route>\ORE-paintmerge.txt` keeps the originals; do not delete it. Unchanged patches are not written again.
  Settings > Terrain: **Merge paint on save** (off = the originals come back when a tile is saved) and **Merged texture size**.
  Paint saved before this version is merged when its tile is saved after any terrain edit.
- **Capture** (Materials): makes a material of the ground inside the brush. Three ways: the **Capture** button, then a click in the 3D view
  (white outline, Escape cancels); key **0** for the ground under the pointer; right-click > **Here > Paint > Pick for painting** for the
  right-clicked place, in every mode (turns the brush on). Size and shape of the brush say how much is taken, up to 128 m radius. The map
  picture, the patch texture and paint count; objects, water and overlays don't. The texture `captured_001.dds` (next free number) goes into
  TERRTEX at once, also into Snow, Spring and Autumn when the ground has textures there; Ctrl+S writes the material. It keeps its true size.
  The capture is mixed over the 128 m that a material covers, so grass, gravel or fields come out even; a single thing such as a road line is
  repeated all over. Ground painted all over with one material: that material is chosen, nothing new is made.
- **Paint along**: right-click > **Here > Paint** (in every mode) > **Selected object** (any type; several at once too),
  **Nearest track** or **Nearest road**: the whole TDB or RDB vector closest to the right-clicked point, however far; the
  menu shows its number, length and distance. The first line shows the brush: material, size and type are the ones set
  in the Terrain tab under Materials, with its intensity. With no material chosen it removes paint. Track and roads are painted along their centre line, platforms and sidings
  along the track between their ends, buildings and walls along their longer side, single places as a spot. One undo
  step. The pane has a **Paint along selected** button too, and above it the direction and size of the texture for every pass along something, also
  from the menu: **Match vector heading / shape orientation** (the top of the texture points along the line, or the way the shape faces; off = north),
  **Rotation** (clockwise, on top of that) and **Texture size** (100 % = once over 128 m, 5 to 400 %). Open Rails can't turn a material, so ORE makes
  turned copies of the texture in TERRTEX at once (`name_turn035_size050`), with Snow, Spring and Autumn versions, each a material of its own that Ctrl+S writes.
  They belong to the route. On a curve the texture turns in steps of 5 degrees or more, because Open Rails draws at most 5 materials on a 128 m
  patch. The copies are not in the material list; Alt+click on the ground picks one. The free brush paints the texture as it is.
- **Texture and material pictures**: right of the lists on the Patch and Materials tabs, with the file name and size under them and the buttons below. A material's row shows its name, the row's tip its texture (View > Object thumbnails turns them off).
- **Browse...** (Patch and Materials) chooses an .ace, .dds or .png in any folder and copies it into the route's TERRTEX folder, with
  the versions in Snow, Spring and Autumn folders beside it. A file already in TERRTEX is used where it is. When the
  route has another texture of that name, ORE asks: copy under a new name or use the route's own; nothing is
  overwritten. On the Materials tab the texture becomes the material the brush paints. The copy is made at
  once, not at Ctrl+S, and Undo does not remove it.
- **Holes**: click marks the corner of the clicked triangle nearest the pointer; the triangles that go with it show
  orange (red = already hidden, white = the triangle under the pointer). **Shift+click** marks a hidden corner to come
  back (green). **Enter** (or Apply) cuts / restores the marked corners in one undo step; **Esc** drops the marks.
  Open Rails hides every triangle touching a flagged corner, so a hole is up to six triangles; a finer grid gives
  tighter holes. Tools > Restore all triangles on tile brings back every hole of the tile under the pointer.
- **Water**: drag turns water on for the patches under the brush (blue squares), **Shift** turns it off. **Water on, whole
  tile** and **Water off, whole tile** in the pane do every patch of the tile the pointer was last over. **Alt+click**
  sets the tile's water level (all four corners) to the ground height there; the pane sets a typed level, or a level
  for each corner. The boxes are in feet or metres as in the Settings. A tile that never had a level gets one when water is
  turned on: that of the neighbour's water, else 0.5 m over the low ground there. A warning says when water lies under
  the ground, where it can't be seen. A sloping river: **Slope from here** and **Slope to here** set the level at two places, and every
  tile with water between them slopes evenly.
- **Y** (any mode, with track pieces, buildings or platforms selected; for an object the ground is fitted to its
  footprint, without the ballast): **cut and fill** to the selected track, at once: flat formation
  (3 m each side) at rail level minus ballast (0.5 m), cut slope 1:1 where the ground is above, fill slope 1.5:1 where
  it is below, out to the reach (40 m), in one undo step (Ctrl+Z), on every tile the slopes touch, also off the view.
  **Alt+Y** = terrain to track (only the formation). To look first: **Preview cut and fill** or **Preview terrain to track** on
  the Terrain pane, Height tab. Posts show the change: red = cut, green = fill, orange = slope steepened to meet the ground
  at the reach (a hint for a bridge or wall); **Enter** applies, **Esc** drops the preview. The values are in the pane and Settings > Terrain. A
  negative **Ballast below rail** puts the ground above the rail. **Preset 1** to **Preset 3** under the values: a click uses the preset,
  **Ctrl + click** saves the values shown to it. The brush has three presets of its own (size, intensity, falloff). Their values and the
  names on the buttons can be changed in Settings > Presets. Also Tools > Cut and fill to track / Terrain to track.
- **Shift+Y** (brush on, any terrain tool): **cut and fill inside the brush**, at once, with the values of the pane. It works on the track of
  the track database inside the circle, also when nothing is selected; if track or a building inside the circle is selected, only that counts.
  The formation stays inside the circle. The side slopes go past it as far as they need to meet the ground, up to the reach. One undo step.
- **Tools > Terrain grid > 8 / 4 / 2 / 1 m** resamples the tile under the pointer; the ground keeps its shape (finer
  grids: Open Rails only; MSTS reads 8 m tiles only).
- **Tools > Create terrain tile** makes a tile where the tile under the pointer has none (heights blended from the
  neighbours' edges, layout and texture from a neighbour); the quad tree gets it on save.
- **Settings > Route Files > Use quad tree** (on): every save makes the `TD` folder (`td_idx.dat`, `.td`) when it is missing
  and puts it in step with the tiles in `TILES`, `.bak` first. Open Rails doesn't need it, MSTS does. Off = ORE never writes it.
- **View > Terrain wireframe** draws the sample grid and its triangles near the pointer.
- Material paint shows as you brush; the first stroke on a tile without paint takes a moment longer. Other terrain
  edits show within a quarter second, and the old ground stays on screen until the new one is ready (ORE keeps live copies of edited tiles in
  `%TEMP%\ORE-live\<process>` until you save). **Ctrl+S** writes the edited tiles (`.t`, `_y.raw`, `_f.raw`, `.pmap`),
  the quad tree in `TD` and `terrainmaterials.dat`, each `.bak` first. `_n.raw` / `_e.raw` are never
  written. **Ctrl+Z / Ctrl+Y** undo / redo terrain steps with the other edits.

## Height import (P7)

- **Tools > Import heights...** fills route tiles with real-world heights. Nothing is typed in: every terrain sample's
  latitude / longitude comes from the MSTS tile grid plus the route offset set on the Map tab.
- **Area**: tile under the pointer, tiles within N m of the track (default 1000 m), a rectangle of tiles (x z to x z), or
  every tile with terrain. **Create missing tiles** makes new tiles inside the area (TD\td_idx.dat updated on save).
- **Source**: Best available (finest wins, LIDAR first), USGS LIDAR point clouds, USGS 3DEP GeoTIFF (1 m where
  available), Canadian HRDEM (1 m where available, bare ground, Natural Resources Canada), Terrain tiles (about 10 m, worldwide), SRTM (30 m), or Local files only. Local files are read from the
  heights folder (Settings > Terrain, default UserData\Heights) and geoPath (as in TSRE's settings.txt): .hgt, .tif / .tiff
  (latitude / longitude, Web Mercator, UTM, State Plane, Albers, Canada Atlas Lambert; metres or US feet), .las / .laz (ground points gridded,
  cached in the cache subfolder).
- **Check sources** lists the local files and what would be downloaded, with sizes. **Download** fetches it into the
  heights folder (a second import costs nothing). LIDAR downloads only the parts of the USGS point cloud over each tile.
  Canadian HRDEM downloads 30 to 60 MB per tile (the tile's part of Canada's large height files, found by itself through a search service) and keeps about half of that; tiles it does not cover are left out of the list.
- **Terrain grid**: keep each tile's grid, or 4 / 2 / 1 m (Open Rails only; MSTS reads 8 m tiles).
- **Height offset**: No offset (true heights, then fit the track with F), Median at the track, or a typed value.
- **Preview** draws the change: posts every 32 m, red = ground goes up, blue = down, grey = under 0.2 m; tile outlines
  yellow. The report lists each tile's sources, largest rise / fall, and the places where the track and the new ground
  differ by more than 5 m (likely bridge, embankment or cutting).
- **Apply** keeps the heights under the track and blends the import in over the cut and fill reach (40 m). Tiles outside
  the area are not changed; imported tiles fade back to them over 64 m. **Replace and refit** writes the import
  everywhere and then runs cut and fill along the track. Either is one undo step; **Ctrl+S** saves with .bak backups.
- **Cancel** stops a check, download or preview. **Drop preview** removes the drawing.

## Map imagery (P8)

- **Tools > Map imagery...** makes an aerial-photo texture for each terrain tile and lays it on the tile's patches. Nothing
  is typed in: each tile's latitude / longitude comes from the MSTS tile grid.
- **Area**: tile under the pointer (default), tiles within N m of the track, a rectangle of tiles, or every tile with
  terrain; Settings > Imagery > Default area chooses what it starts with, and Imagery service there, a list of the saved services, the service. The tile
  is named beside the choice; with the pointer over a pane it is the tile where the pointer was last in the 3D view. Only tiles that have terrain get imagery.
- **Service**: USGS NAIP (public domain, no key), Google Maps (key), Mapbox (key, zoom offset -1), OpenStreetMap (for the
  overlay), Canadian HRDEM (elevation of Canada as a colored picture, no key; with dtm-hillshade instead of dtm in the URL
  it shows shaded relief), or your own: any URL with {lat} {lon} {zoom} {res} (static images), {x} {y} {z} (map tiles) or {xmin} {ymin}
  {xmax} {ymax} {width} {height} (ArcGIS export, Web Mercator metres) or {minlat} {minlon}
  {maxlat} {maxlon} {width} {height} (WMS, the corners in degrees; {minlong} / {maxlong} work too). {key} is replaced by the key.
  With corners the zoom settings are not used: the picture is as fine as the texture size chosen. A WMS GetMap address with
  numbers in it can be pasted as it is; ORE puts the placeholders in. Each service keeps its
  zoom offset, size limit and logo trim. **Save service** stores them (keys go to ImageryKeys.ini, apart from the list in
  ImageryServices.ini, both in UserData; a typed key is kept right away). Services and keys from a TSRE settings.txt:
  Settings > General > Import TSRE settings.
- **Texture**: 2048 (default, about 1 m per pixel), 4096 or 8192 px; dds (DXT1 + mipmaps, default), ace (the same
  compression, and the file is packed as well: the smallest) or png (Open Rails only, large). An .ace made before 2026-12-24
  is not compressed; tick "Make textures again" to replace it, from the cached images. **Reference zoom** 17 on Google's definition; the service's zoom offset is added.
  **Higher resolution**: raise both together: 2048 px with zoom 17 (about 1 m per pixel), 4096 px with 18 (0.5 m), 8192 px
  with 19 (0.25 m). Each step needs about four times the images. Leave the service's zoom offset alone. Beyond what the
  service has, the picture only gets larger, not sharper. Mapbox: `{res}x{res}@2x` in the URL gets the same detail with a
  quarter of the requests.
- **Clear cache...** deletes the downloaded images of the service, or of all services, for this route. It is not needed
  after a change of size, zoom or URL: Start then makes the textures again (the old file is kept as .bak).
- **Check** lists the tiles in job order with the images each needs, how many are cached and which textures exist.
- **Start** runs in the background: largest .w first, then outward from the route start, tiles without .w last. Each tile's
  images are downloaded (cached per route and service), stitched and warped onto the tile, written to
  TERRTEX\<tile>_map_<service>.dds (an old file is kept as .bak) and laid on the patches as they finish. **Pause** /
  **Resume**, **Cancel**. Finished tiles are skipped next time unless "Make textures again" is ticked. The whole run is
  one undo step; **Ctrl+S** saves the .t files.
- Painted patches: when a tile already shows imagery, patches painted with other textures keep them (untick "Keep patches
  painted" to cover them too). **Terrain pane > Patch > Restore imagery** puts the imagery back on the patch under the
  pointer. Material painting (Materials, id 0 = imagery) draws on top of the imagery.
- **Use source** repoints the area's imagery patches to another service's saved textures, with no download.
- **Detail texture**: the ground's fine grain (microtex) repeats 32 times per patch over imagery. Imagery laid by
  ORE build 100 or older has it far too large (coarse grain): run Start or Use source on those tiles once, then Ctrl+S.
  Textures already made with the same settings are used again, without a download.
  **Microtex grain** off lays the plain picture without that grain, also in Open Rails (a small grey ORE_flat.ace goes into
  TERRTEX). To change imagery already on the ground: tick or untick it, then **Use source** (no download). The starting value
  is in Settings > Imagery.
- **Status bar** (along the bottom; View > Status bar hides it): the tile, X and Z, latitude and longitude, and the altitude of the ground under the pointer, in the 3D view and in the plan view. The last field is the compass heading of the 3D camera (0 = north, 90 = east). X and Z are metres from the middle of the tile. Away from both, the last place stays. The save reminder opens above it.
- **Wheel and keys over a pane**: the wheel scrolls the pane, also over a list or a number box. A list changes with the wheel only while it is open, a number box only after it was clicked. After a choice from a list, and after a button that starts a job, the keys go to the 3D view again.
- **Packed and binary .w files** (MSTS wrote its world files that way, also the empty ones): ORE reads them, and the save writes the ones you changed as text. The original goes to the backups. A file with something ORE does not know in it is left alone, and the save says so.
- **Icon bar** (under the menu; View > Tool icons hides it): **Open**, **Save**, **Undo**, **Redo**, then the tools, and a gear for **Settings** at the right.
  The lit tool is the one the pointer has: select, place, auto-place, rotate; terrain height, samples, patch, materials, holes, water; spike path; consist.
  A click on an icon changes to that tool, a click on the lit one goes back to Select (the spike path's icon only shows its pane). Changing to another
  tool cancels a spike path that is being edited, as its key does. Rest the pointer on an icon for its name and key; Save, Undo and Redo are grey when there is nothing to do.
- **View > OSM overlay**: OpenStreetMap over the tiles around the camera, editor only (not saved). **View > OSM overlay
  opacity** sets 25 to 100 % at once; the same value is in Settings > Imagery (last row). It uses the route offset, and is drawn again when the offset is saved.
- **Latitude / longitude origin** (Settings > Route Files; belongs to the chosen or open route): openrails (default, new routes) or alternate, for a
  route whose terrain or track was placed with an editor that starts the grid 11 m further east and 16 m further south. Imagery, height imports, map overlays, marker flags and coordinates all follow it.
  The two are 11 m east-west and 16 m north-south apart. Imagery and heights already in the route stay until they are run again.
- **View > USGS topo maps** (United States only): scanned topographic maps of the US Geological Survey, 1879 to 2006, over the tiles around the camera,
  editor only (not saved). They are a layer of their own above the OSM overlay; show either one or both. **View > Topo map options** lists the scales and years
  there are at the camera. Choose Newest, Oldest or a year; a place without a sheet of that year shows the nearest year. The scale stays the one you chose, and
  where it has no sheet nothing is drawn. **Opacity** (25 to 100 %; Settings > Imagery > Topo map opacity) sets how strongly they cover the ground or the OSM map.
  **Offset...** moves them, because old sheets are off by some metres, some by much more: show the OSM overlay below them, find a crossing of old roads, slide
  the opacity to and fro and change East and North until both maps agree. **Move this sheet only** moves the sheet under the camera, since each one is off by
  its own amount; **Move all sheets of this route** gives all the same offset and replaces those of single sheets. **Reset** takes the offset away. The most is
  1,500 m (4,921 ft). It comes on top of the route's imagery offset and moves only the topo maps. Scale, year and offsets belong to the route (ORE-route.ini).
  The first use fetches a list of 17 MB, then each sheet once (3 to 12 MB). They are kept in UserData\Imagery\Topo; Clear cache leaves them there, and you may
  delete the folder. The address of the list is in Settings > Services.
- **View > OpenRailwayMap lines**: railway lines on the ground, 1 m wide along the middle of each track, in the colors of the map, alone
  or on top of the OSM overlay, editor only (not saved). They are traced from the map's pictures: names, kilometre numbers and level crossing signs are left
  out and the line is carried on under them (a sharp curve under a long name can leave a gap). The tile under the camera comes first. The plan view has the same lines.
  The title bar names the map makers while a map is shown.
- A running job carries on when the tool pane is closed; closing the editor cancels it.

## Keys, layout, plan view, route properties, save checks (P6)

### Changing keys
- **File > Settings > Keys** lists every editor command: group, command, key, mode, what it does, and the MSTS Route Editor (MSRE) name where there is one. Type in **Search** to filter.
- **Change...** (or double-click a row): press the new key. Hold Ctrl, Shift or Alt with it to make them part of the key. "Any modifiers" = the command works with Shift / Ctrl held too (it reads them itself, for example Ctrl = fine step). "Add as an extra key" keeps the current keys.
- **Unbind** takes the key away; **Reset** puts back the preset's key for that command; **Reset all** for every command. Changed keys are **bold**.
- **Clashes** show in red with the other command named. The same key may be used in different modes (for example 1 = Terrain height tool and 1 = a nudge key in Select mode), but not twice in one mode or together with a Global key. **Save** is refused while a clash remains.
- **Preset**: ORE (default, today's keys), MSRE (MSTS Route Editor keys for the commands ORE shares with it) or Classic (ORE's keys, and the number row 8 2 4 6 9 3 7 also moves and turns objects). An ORE key that clashes with a preset key is left unbound and listed under the list.
- **Use Open Rails camera keys**: camera forward / back / left / right / up / down / fast / slow come from Open Rails' own key settings (Camera Zoom In / Out, Pan Left / Right / Up / Down, Move Fast / Slow) instead of ORE's keys. Off by default, so the camera keys stay as they were.
- **Export...** / **Import...** save or load the whole key map as a text file (to share it or move it to another PC). **Import MSTS editor.iom...** takes the keys of an MSTS Route Editor key file (Global\editor.iom) for the shared commands; where MSRE uses one key for two ORE commands (NumPad = camera and object move) the camera keeps it.
- Stored in ORE.ini [Keys]: Preset, UseOrtsCameraKeys and only the commands that differ from the preset. Menus show the current keys.
- **Help > Keys** shows the key map in force right now.
- Ctrl+S both saves and, if S is a camera key, moves the camera back slowly while held (as before P6). This is not counted as a clash.

### Default keys (ORE preset)
#### File

| Key (ORE) | Command | Mode | What it does | MSRE name |
|---|---|---|---|---|
| Ctrl+S | EditSave | Global | Save every changed file (with the save checks) | EditSave |

#### Edit

| Key (ORE) | Command | Mode | What it does | MSRE name |
|---|---|---|---|---|
| Ctrl+Z | EditUndo | Global | Undo | EditUndo |
| Ctrl+Y | EditRedo | Global | Redo |  |
| Delete | Delete | Select | Delete the selection | delete |
| Ctrl+X | Cut | Global | Cut the selected objects |  |
| Ctrl+C | Copy | Global | Copy the selected objects | Copy |
| Ctrl+V | Paste | Global | Paste at the pointer | Paste |

#### View

| Key (ORE) | Command | Mode | What it does | MSRE name |
|---|---|---|---|---|
| Ctrl+L | SaveLocation | Global | Keep the camera's place in the route's saved locations |  |

#### Windows

| Key (ORE) | Command | Mode | What it does | MSRE name |
|---|---|---|---|---|
| F2 | PropertiesWindow | Global | Properties pane (F2) on / off | EditorEdit |
| F5 | PositionWindow | Global | Position pane on / off |  |
| F10 | WarningsWindow | Global | Warnings window on / off |  |
| F3 | PlanView | Global | Plan view pane on / off |  |

#### Modes

| Key (ORE) | Command | Mode | What it does | MSRE name |
|---|---|---|---|---|
| E | EditorSelect | Global | Select mode (also leaves terrain mode) | EditorSelect |
| Q | EditorPlace | Global | Place one (as P, never ends Place mode) | EditorPlace |
| P | PlaceToggle | Global | Place one: after a placement the pointer selects again; also ends Place mode |  |
| Alt+P | PlaceRepeat | Global | Place many: the piece stays ready after each placement; again = end |  |
| R | RotateDragToggle | Global | Rotate-drag mode on / off | EditorRotate |

#### Placement

| Key (ORE) | Command | Mode | What it does | MSRE name |
|---|---|---|---|---|
| Ctrl+G | SnapToGridToggle | Global | Grid snap on / off | Snap to grid Toggle |
| Any+NumPad7 | RotateLeft | Place | Rotate the object being placed left |  |
| Any+NumPad1 | RotateRight | Place | Rotate the object being placed right |  |
| H | AlignGround | Global | Selected objects to ground height |  |
| N | AlignSlope | Global | Selected objects square to the ground slope |  |
| O | AlignReset | Global | Reset pitch and roll of the selected objects |  |
| Any+NumPad8 | TiltForward | Rotate | Rotate mode: front of the selected objects down (Ctrl = fine) |  |
| Any+NumPad2 | TiltBack | Rotate | Rotate mode: front of the selected objects up (Ctrl = fine) |  |
| Any+NumPad4 | TiltLeft | Rotate | Rotate mode: lean the selected objects to their left (Ctrl = fine) |  |
| Any+NumPad6 | TiltRight | Rotate | Rotate mode: lean the selected objects to their right (Ctrl = fine) |  |

#### Camera

| Key (ORE) | Command | Mode | What it does | MSRE name |
|---|---|---|---|---|
| Any+W, Any+Up | CameraForward | Global | Camera forward (Space + key = up) | EditUp |
| Any+S, Any+Down | CameraBack | Global | Camera back (Space + key = down) | EditDown |
| Any+A, Any+Left | CameraLeft | Global | Camera left | EditLeft |
| Any+D, Any+Right | CameraRight | Global | Camera right | EditRight |
| Any+Space | CameraVertical | Global | Held: forward / back keys move up / down |  |
| Any+PageUp | CameraUp | Global | Camera up | zplus |
| Any+PageDown | CameraDown | Global | Camera down | zminus |
| Any+LeftShift, Any+RightShift | CameraFast | Global | Held: camera 4 times faster (keys, wheel, straight up / down) |  |
| Any+LeftControl, Any+RightControl | CameraSlow | Global | Held: camera 10 times slower (keys, wheel, straight up / down) |  |
| C | CameraSnapToggle | Global | Camera follows the track on / off |  |
| . | CameraLockHeight | Global | Lock the camera height on / off |  |
| / | EditorCameraCollisionToggle | Global | Camera sticks to the terrain on / off | EditorCameraCollisionToggle |

#### Track database

| Key (ORE) | Command | Mode | What it does | MSRE name |
|---|---|---|---|---|
| Z | TdbToggle | Global | Selected track pieces in / out of the TDB (cycle) |  |
| Alt+Z | TdbToggleNode | Global | Whole track nodes of the selection out of / back into the TDB |  |
| G | ThrowSwitchAhead | Global | Throw the switch ahead of the camera |  |
| Shift+G | ThrowSwitchBehind | Global | Throw the switch behind the camera |  |

#### Consist

| Key (ORE) | Command | Mode | What it does | MSRE name |
|---|---|---|---|---|
| Any+= | ConsistForward | Global | Held: slide the placed consist forward (Shift fast, Ctrl slow) |  |
| Any+- | ConsistBack | Global | Held: slide the placed consist back (Shift fast, Ctrl slow) |  |

#### Track laying

| Key (ORE) | Command | Mode | What it does | MSRE name |
|---|---|---|---|---|
| Alt+N | SelectNextTrack | Global | Add the next track piece to the selection, the way the camera looks |  |
| Ctrl+N | SelectPreviousTrack | Global | Add the next track piece at the other end of the selection, against the way the camera looks |  |
| X | SnapNextEnd | Global | Track piece: snap to the next open end / next attach end | EditorObjectSnappingToggle |
| Shift+X | SnapBothEnds | Global | Selected track piece: join both ends with the current end |  |

#### Track items

| Key (ORE) | Command | Mode | What it does | MSRE name |
|---|---|---|---|---|
| Ctrl+F | ItemFlipCycle | Global | Signals / posts: flipped, shifted, both, original |  |

#### Object move

| Key (ORE) | Command | Mode | What it does | MSRE name |
|---|---|---|---|---|
| Any+NumPad8 | NudgeForward | Select | Nudge the selection away from the camera (Ctrl = fine) | EditUp |
| Any+NumPad2 | NudgeBack | Select | Nudge the selection towards the camera (Ctrl = fine) | EditDown |
| Any+NumPad4 | NudgeLeft | Select | Nudge the selection left (Ctrl = fine) | EditLeft |
| Any+NumPad6 | NudgeRight | Select | Nudge the selection right (Ctrl = fine) | EditRight |
| Any+NumPad9 | NudgeUp | Select | Raise the selection (Ctrl = fine) |  |
| Any+NumPad3 | NudgeDown | Select | Lower the selection (Ctrl = fine) |  |

#### Spike path

| Key (ORE) | Command | Mode | What it does | MSRE name |
|---|---|---|---|---|
| Any+NumPad9 | SpikeHeightUp | Spike | Spike height up (Ctrl = 0.1 m) |  |
| Any+NumPad3 | SpikeHeightDown | Spike | Spike height down (Ctrl = 0.1 m) |  |
| Backspace | SpikeRemoveLast | Spike | Remove the last spike |  |
| Delete | SpikeDelete | Spike | Delete the selected spike |  |

#### Terrain

| Key (ORE) | Command | Mode | What it does | MSRE name |
|---|---|---|---|---|
| Y | CutFillToTrack | Global | Cut and fill to the selected track, at once | TModify |
| Alt+Y | TerrainToTrack | Global | Terrain to track (no side slopes), at once |  |
| Shift+Y | CutFillInBrush | Terrain | Cut and fill for the track inside the brush, at once |  |
| B | BrushToggle | Global | Terrain brush on / off (painting, height, water) |  |
| Enter | TerrainApply | Terrain | Apply the cut and fill / holes preview, paint the line |  |
| Escape | TerrainCancel | Terrain | Drop the cut and fill / holes preview, or the line |  |
| 1 | TerrainToolHeight | Terrain | Terrain tool: Height |  |
| 2 | TerrainToolSamples | Terrain | Terrain tool: Samples | EditorSampleSelect |
| 3 | TerrainToolPaint | Terrain | Terrain tool: Patch | EditorPencil |
| 4 | TerrainToolMaterials | Terrain | Terrain tool: Materials |  |
| 5 | TerrainToolHoles | Terrain | Terrain tool: Holes |  |
| 6 | TerrainToolWater | Terrain | Terrain tool: Water |  |
| 7 | TerrainEraser | Terrain | Materials: eraser on / off (takes paint off) |  |
| 8 | PaintBrushShape | Terrain | Materials: brush round / square |  |
| 9 | PaintLineToggle | Terrain | Materials: line between two clicks / freehand |  |
| 0 | PaintCapture | Terrain | Materials: capture the ground inside the brush |  |
| [ | BrushSmaller | Terrain | Brush smaller |  |
| ] | BrushLarger | Terrain | Brush larger |  |
| Shift+[ | BrushWeaker | Terrain | Brush intensity down |  |
| Shift+] | BrushStronger | Terrain | Brush intensity up |  |


### Plan view (F3, View > Plan view)
- A top-down map in its own pane, drawn from ORE's working copy of the track database: track yellow, roads blue, pieces toggled in with Z orange, junctions red dots, track items small purple squares, the tile grid (tiles with a .w file shaded, tile numbers when zoomed in); tile colors: **cream** = map textures and heights, **pale blue** = terrain without map textures (both paler where there is no .w file), grey-green = a .w file but no terrain, map textures on ground that is flat all over, or a tile file that is only online, object footprints (on by default; boxes once the shape has been read, else 4 m squares; signals red, track grey) and the camera as a green arrow.
- Drag (left or right button) = pan, wheel = zoom at the pointer, click = select the object under the pointer (the same selection as the 3D view; F2 shows it), double-click = move the camera there (same height, heading and pitch). **Camera** centres on the camera; **Follow camera** keeps it centred. **Objects** / **Items** ticks hide footprints / items.
- Footprints only draw when zoomed in (more than 0.05 px per metre) and are read tile by tile in the background.

**OpenRailwayMap** (tick, kept as Settings > General): the railway lines of OpenRailwayMap in blue-green under the route's own track, never drawn
wider than track. Only the part in the window is asked for, once the map has stood still; the top right corner says when it is loading or the server gives no
answer (asked again after a minute). They follow the route's imagery offset and latitude / longitude origin.

**OSM map** and **USGS topo** (ticks, kept as Settings > General): the street map and the USGS topo maps under the route's track, the topo maps above the street
map. **Topo map...** has the scales and years at the middle of the map, Opacity and Offset...; all of it is the same as in the 3D view. The top right corner says
when a map is loading, when the server gives no answer (asked again after a minute), when there is no topo sheet of that scale here, and when to zoom in.

### Marks on the tiles in the plan view

- **Year** at the bottom of a tile: the date of its map texture file in TERRTEX (not the date the picture was taken). Two years, such as 2019-2024, when the tile shows several files. The line under the map has the whole date for the tile under the pointer. Zoom in when no years show.
- **Four-way arrow** at the top right of a tile: it was moved with Lift and shift tile. The arrow goes away with Finish shifting there, or when the move is undone. The line under the map says how far the tile was moved.

### Tile jobs in the plan view

**Several tiles at once**: hold **Shift** and draw a box, every tile it touches is selected; hold **Ctrl** and click to select or let go single tiles. Both add to
what is selected. The selection stays while you drag, zoom or click the map. A right-click on a selected tile then acts on all of them, a right-click
beside them on that tile only (Lift and shift is there for the selected ones as well). The number of selected tiles stands at the top left of the map.
A box over more than 5000 squares, such as the whole route, takes the tiles that have a .w file. The button **Select tiles with objects** selects every tile of the route that has objects, track or sounds,
and lets go of the rest; empty tiles stay out. **Esc** in the plan view, or right-click > Clear tile selection, lets them go. Clear imagery and Remove leave out tiles without
terrain; a download of 50 tiles or more asks first.

Right-click a tile. Each entry is switched on and off by clicking it; the tick shows what the tile has been asked for (a filled box: only some of the selected ones).

- **Download heights and imagery**: with the settings of the Height and Map tabs as they are at that moment (source, grid, service, size). Heights under track are kept as with Apply. A tile without terrain is made. When only one of the two can be had, that one is laid and the tile keeps a red frame with the reason.
- **Clear imagery**: the map pictures give way to the ground texture used most on the tile (or beside it). Their files in TERRTEX are deleted at the save. Downloaded images stay in the cache (Map tab > Clear cache).
- **Remove tile (terrain and imagery)**: the tile's files in TILES and TERRTEX are deleted at the save and the quad tree (TD) is updated. The .w file with its objects and track stays.
- **Stop all tile jobs** empties the queue.
- **Lift and shift tiles...**: opens Tools > Lift and shift tile for the selected tiles; nothing moves until you click Move there.

You can mark as many tiles as you like and go on working; they are done one after the other, also with the plan view closed. Waiting tiles have a frame, the running one shows how far it is, removed ones are crossed until the save. Each tile is one Ctrl+Z step, and nothing is deleted before Ctrl+S. **Deleted files have no backup**: after the save, undo can bring the terrain back but not the pictures (download them again). Jobs wait while the Height or Map tab is working. Leaving the route asks when tiles are still waiting.

**Downloads after ORE is closed**: when tiles are still waiting, or a download started on the Map tab still runs, ORE asks as you leave. From the Map tab only the pictures go on; the heights stay as they are. **Yes** hands them to a small program, `ORE-Downloads.exe`, and ORE closes. Its
window shows how many tiles are downloaded; **Hide**, or closing the window, puts it in the notification area (double-click the icon to see it again), **Stop** ends it. A
tile that fails is tried again after 1, 5, 15, 30 and 60 minutes. The program only downloads: it changes nothing in the route. Open the route in ORE again and
the tiles are laid, the downloaded ones first, each as one Ctrl+Z step; **Ctrl+S saves them**. You can open the route before the downloads are done: ORE takes over the rest.
The list is kept when you stop the program or switch the computer off: start `ORE-Downloads.exe` in ORE's folder to go on, or open the route.
**No** drops the waiting tiles. File > Reopen keeps them without asking. The list and the program's log are in `UserData\Downloads`.

### Service addresses (Settings > Services)

Every internet service ORE asks has its address there: OpenStreetMap data and export page, railway map, the height services, and the imagery services of the Map tab. Change one when a service moves; it is used at once. Empty, or **Reset Tab**, gives the address ORE came with.
Addresses have the same keywords as the imagery services: `{z} {x} {y}`, `{xmin} {ymin} {xmax} {ymax}`, `{minlat} {minlon} {maxlat} {maxlon}`, `{width} {height}`, `{lat} {lon} {zoom}`; SRTM heights also use `{band}` and `{cell}` (N45, N45W088). Save says when an address lacks a keyword it needs. Heights downloaded before are used again.

### OpenStreetMap track and forests (experimental)

Plan view, right-click > **OpenStreetMap (experimental)**. Try it on a copy of a route. Settings > Track > "Experimental: OpenStreetMap" hides it.

- **Download map data for this tile** (or for all selected tiles): fetches railways, roads, water, woods and buildings and opens them at once. 64 tiles at most, counted over the box
  around the selected ones. The service (Settings > Services) is free and shared: when it is busy, ORE waits and asks again for up to 5 minutes; the same entry stops it.
  The files are kept in `UserData\OpenStreetMap` and used again for a week.
- **Get a map file** (by hand, when the service does not answer): opens openstreetmap.org's export page in your browser with the map at the tile you clicked. Choose Export there (small areas only).
- **Open map file (.osm)**: the file you downloaded. Until map data is there, the entries below are grey. The map's railways are drawn violet, its switches as diamonds, its woods green.
- **Click on a map line**: a small menu offers to make it a spike path. It works on the violet lines and on the lines of the OpenRailwayMap tick; there ORE downloads the tile's map data first and
  opens the path when it is there. On a switch it offers the dynamic switch too. A click on the route's own track selects it as before.
- **Spike path along this map line** (right-click on a violet line): the line in that tile becomes spikes, with heights from the ground, smoothed and never steeper than the setting (1.5 %). It joins open track ends it meets. Change the spikes as you like; Apply builds the track. Go on in the next tile.
- **Existing track**: a map line that runs beside track within 25 m is taken for that track, placed a little off, and nothing is built there. Settings > Track >
  "OpenStreetMap: distance from existing track" changes it; 0 counts only track that lies on the line. A second track or siding close beside is therefore not
  added from the map: use the spike path's extra tracks. A path that goes on from an open end is led over to the map's line gently.
- **Dynamic switch here** (right-click on a diamond): lay the through line first. The branch becomes a switch path from the track that is there. Apply builds the switch.
- **Forests on this tile** (or on all selected tiles): forest objects of different sizes over the map's woods, each with a random entry of the route's forests.dat; bigger ones have a second kind of tree mixed in. They keep clear of track, roads, water, buildings and forests that are there. One Ctrl+Z step.

Where the map has no woods, no forests are made; many areas are not mapped yet. OpenStreetMap's data is under the Open Database License: a route you publish with it must name OpenStreetMap contributors.

### Train paths (.pat) in the plan view
The row of buttons above the map. The path is a magenta line with arrows; it is dashed while it has no end.
- **Create path**, then click the track where the train starts (or right-click the track > **Start a train path here**). The path runs on over the main leg of every switch until the track ends.
- **Flip start direction**: the train leaves the other way. The switches, stops and end you had set further on are dropped, because the train no longer comes past them.
- **Switches**: a green dot = main, an orange dot = diverging. Click a dot to change it; everything after it follows the new track. Switches passed from the other side have no dot, there is nothing to choose. Where the path passes a switch more than once, right-click lists each pass.
- **Reverse point**, then click the path where the train turns back. Put it far enough past a switch for the whole train to clear it.
- **Waiting point...**, then click the path. Only AI trains in activities obey it, not timetables. Choices: wait some seconds, wait until a time of day, uncouple and keep the front or the rear cars, blow the horn, horn for a level crossing, join the train ahead, ask to pass a signal at red.
- **End path**, then click the path where it ends. Without an end the path can't be saved.
- **Remove point**, then click the marks to take out, as many as you like: reverse point, waiting point, end, passing path, or a switch set to diverging (it goes back to main). **Stop removing** ends it. The start can't be left out, so after a click on it you click where the train starts instead: on the path, or on track that leads to it. Points the train no longer passes are dropped and named. Undo puts everything back.
- **Right-click** the path: reverse point, waiting point or end right there. Right-click a mark: remove or change it. Right-click a switch dot: **Add passing path over the other track** (teal dashes), where Open Rails lets AI trains meet; it works where the other track comes back to the path.
- **Undo** steps back within the path (Ctrl+Z stays with the 3D view's edits). **Close path** takes it off the map. Leaving with an unsaved path asks first.
- **Open path...** loads a .pat of the route. If the track has changed since and the path no longer fits, it loads up to the fault and says at which point.
- **Save path...** asks for the name in the list, "starting at" and "heading to" (suggested from platforms and sidings), the file name, and whether Open Rails offers it to the player. It writes `PATHS\<file name>.pat`; an existing file is kept as `<file name>.pat.YYYYMMDD-HHMM.bak`. Services refer to a path by its file name, so changing that breaks them; the name in the list can change freely.
- Paths follow the track database as it is in ORE now: save the route (Ctrl+S) too when you made a path over new track.

### Layout (Window menu)
- ORE remembers which panes are open, their sides (left / right / floating), floating window places and sizes, pane heights and side widths, and restores them at the next start. The tool pane opens on its Objects tab (the Terrain tab switches terrain mode on).
- **Hide all panes** / **Show panes again** (the ones Hide all closed; with none, every pane). **Reset layout**: tool pane and Position open, everything else closed, sizes and sides back to the defaults.
- **Save layout as...** keeps the current layout under a name (ORE.ini [Layout.<name>]); **Layouts** applies one; **Delete layout** removes one.
- **Layout for this route only**: the route keeps its own layout in its ORE-route.ini [Layout] (used when it opens, saved when it closes). Untick to go back to the global layout.

### Route > Properties
- The route's .trk in tabs: General (RouteID read-only, Name, Description, file name, route start with **Use camera position**, km mileposts, thumbnail, loading screens), Track (speed limits, gauge, rail joints, sleepers, superelevation), Electrification, Tunnels and forest, Sounds, and a read-only tab with the nested blocks (Environment, ORTSSuperElevation...).
- Empty box = the field is left out of the file (Open Rails' default). Numbers may carry a unit (80mph, 1435mm).
- **Save** writes only the fields you changed (each keeps its line), keeps the file's encoding, makes `<name>YYYYMMDD-HHMM.bak` first and writes through a temp file. A read-only .trk asks first. Open Rails reads the .trk when a route opens, so the changes apply from the next open.

### Save checks (Ctrl+S)
Before anything is written:
1. **Read-only files** (.w files of edited tiles, .tdb / .rdb / .tit / .rit when the databases changed): "Make writable and save?" Yes or No (nothing saved).
2. **Files in use** by another program (Open Rails with the route loaded, an editor): Retry or Cancel.
3. **Cannot-save report**: rows that would be saved broken. Save stays off until every row is fixed or ticked **Ignore** (**Ignore all** ticks every row). **Go to** closes the report and takes the camera there; fix it and press Ctrl+S again. **Check again** re-runs the checks. Rows:
   - an edited or pasted object whose position is outside its own tile;
   - an edited or pasted item object (signal, speed post, platform, siding, level crossing, pickup, hazard, car spawner) whose item id is missing, an empty placeholder (deleted item) or on no track node;
   - a piece toggled into the TDB with Z that can't be laid (unknown shape or section).

## Menus (top of the 3D window)

- **File > Save** (Ctrl+S): writes every edited object into its .w file. Only the
  changed lines of those objects are rewritten; the rest of the file is untouched. Before writing, the original is
  copied beside it as `<file>.YYYYMMDD-HHMM.bak` (local time of the save), and the route's .tdb and .rdb are backed
  up the same way. Packed and binary .w files are written as text.
- **File > Open...**: close the route and go back to the launcher (asks to save first).
- **File > Reopen**: open the same route again where the camera is, abandoning unsaved changes (asks first).
- **File > Exit**: close ORE (asks to save first). Closing the window does the same.
- **Deleting roads**: Del deletes a road at once, without Z first, and its blue line goes with it. The road database is changed at the next
  Rebuild TDB or save; one Undo brings back the road and its line. Lines of roads that were deleted earlier and kept their line
  are listed by Check TDB under Stale; tick them and press Fix.
- **Edit > Delete** (Del): deletes the selected objects; File > Save removes them from the .w file. TrackObj and
  dynamic track are locked while they are in the track database (TDB status is the lock). Out of it, or waiting
  for a Z toggle, they can be moved (drag, NumPad), rotated and edited in F2 (moving table rows only apply while in
  the TDB) and deleted. Ends join when they are within 0.19 m and 1 degree (Settings > Placement). A single piece
  dragged with the mouse snaps onto a nearby open end when it is released (see Track laying).
- **Right-click > Hide object** (Hide 5 objects when more are selected): leaves the selection out of the 3D view, so you can see and
  click what is behind it. Nothing is deleted or saved: the objects stay in the route, in the plan view and in the track database, whose
  lines and flags stay in the view. Works for everything that can be selected, sound sources too. **View > Restore hidden objects** shows
  all of them again and tells how many there are. Hiding ends when the route is closed or reopened (File > Reopen).
- **View > Hide terrain (show grid)**: the terrain and water are not drawn, so objects under the ground can be seen
  and clicked; a wire grid follows the ground shape around the camera (600 m, 8 m squares, tile edges in yellow;
  Settings > Viewport). While it is on, the camera goes through the ground ("stick to terrain" off); unticking it puts
  the camera setting back. The / key still turns stick to terrain on and off by hand.
- **View > .w file boundaries**: red lines on the ground along the 2048 m square of each .w file; the terrain tile has the
  same edge. **View > Terrain tile boundaries (patches)**: gray lines along the 16 x 16 patch squares of each terrain tile
  (128 m on a usual tile), for the camera's tile and the ones around it. Both are remembered. Width in pixels (1 to 10)
  and color of each: Settings > Viewport.
- **View > Overlapping track (not in the TDB)**: a see-through salmon band over each track piece that is not in the track
  database and lies over its whole length on track that is. Such a piece joins nothing: it is decoration or left over.
  Not shaded: track in the TDB, roads, the rails of a dynamic switch and new track waiting for the save. Tiles around the
  camera; remembered. Color: Settings > Viewport.
- **View > Node labels: UiD** puts "UiD: n" on the blue pole of each TDB and RDB end node (the UiD of the track piece
  in its .w, to find a piece that can't be clicked). **View > Node labels: TrNode** puts "TrNode: n" on the red
  (junction) and blue (end) poles ("(road)" for RDB nodes). With both on the labels stack. Road nodes get red / blue
  poles while a label option is on. Nodes within 2 tiles of the camera; numbers follow Rebuild TDB.
- **View > Show all track items** turns every kind on or off; each kind below has its own tick. Level crossings =
  orange markers; crossovers = one black marker per crossing, labelled "TR:id/id"; hazards = magenta markers labelled with the item id.
- **Click a track item marker** to select the item (it turns yellow). **F2** or right-click > Properties shows its values,
  track node and linked item. **Del** or right-click > Delete removes it, a crossover with both its items; Ctrl+Z brings it
  back. An item that belongs to a signal, platform or other object selects that object, and Del then deletes the object.
  Click the same spot again for what is behind the marker.
- **Z and Rebuild TDB** take out crossover items that no longer fit: on no track, or where the tracks no longer cross.
- **View > track items** (colours): platforms = green line along the track between
  the two ends, emerald markers, label "Station:Platform"; sidings = orange line and markers, yellow name label;
  speed posts = grey markers, label = speed limit (green) or mile post number (blue).
- **Signals > All clear / All stop**: every signal head to its least / most restrictive aspect. One signal: right-click
  it > Signal aspect. **Show signal arrows**: for each signal not at Stop, a green arrow along the route the switches
  are set for to the next signal (3 km max), red arrows along the other branches of facing switches; routes of a switch
  named in a head's link are green when that head is clear. Every signal has a symbol on the track (bar across the
  rails, arrow the way it protects): green clear, red Stop. Aspects and switch positions are not saved.
- **Edit > Cut / Copy / Paste** (Ctrl+X / Ctrl+C / Ctrl+V): Copy keeps the selected objects; Paste puts copies on the
  ground under the mouse pointer (the middle of the 3D view if the pointer is elsewhere), keeping their spacing,
  rotation and height above the ground, each with a new UiD in the tile it lands in; the copies are selected so you
  can move them straight away. Cut = Copy + Delete. One Undo step per paste; File > Save inserts the copies into
  the .w files (with the usual .bak). Can be copied: static objects, gantries, forests, transfers, telegraph poles
  and sound sources. Not: track pieces and objects with track database items (signals, speed posts, level
  crossings, platforms, sidings, car spawners, pickups, hazards) - they need track database changes first.
  Pasting into a tile that has no .w file is refused.
- **Edit > Undo / Redo** (Ctrl+Z / Ctrl+Y): step back / forward through object edits. Undoing back to the saved
  state clears the object's unsaved mark.
- **Locations > Save current location** (Ctrl+L, also right-click > Here): keeps the camera's exact place,
  heading and pitch, named "Location YYYY-MM-DD HH:MM". The saved locations are listed below it: click one to go back
  there. **Edit saved locations...** opens Settings > Saved Locations to rename (double-click, F2) or delete (Del)
  them; the launcher's Settings has the same tab for the chosen route. **Position window** = F5. They are stored in the route's `ORE-route.ini` and also written to `ORE-saved.mkr`, so the launcher's Marker list shows
  them too (opening the route there, same view).
- **Tools > Test track database round-trip**: reads the route's .tdb, .rdb, .tit and .rit, writes an exact copy and
  an MSTS-layout copy of each to `%TEMP%\ORE round-trip\<route>` and reports OK/FAILED per file in a window that does
  not block the 3D view. The route itself is not changed.
- **Tools > Check turntables...**: reads every .w file of the route (in the background) and compares the turntable /
  transfer table track pieces with openrails\turntables.dat and the track database: count on the first line, entries
  whose .w file / UiD is gone, TrackShapeIndex not the piece's own or not in tsection.dat, Animation not a part of the
  shape, offsets / diameter off from the shape, animated pieces with no entry, and .tdb sections naming a path the
  shape doesn't have (Open Rails stops loading the route then). Tick rows and **Fix ticked** applies their fixes
  (undoable; Ctrl+S saves turntables.dat with a .bak). Double-click a row to go there. **Check again** re-reads.
- **Progress window**: Check TDB, Rebuild TDB, their fixes, Check route objects and the first Find object show the step, a bar and the time
  when they take longer than half a second. **Hide** only puts the window away; the work goes on.
- **Track profile folder**: Open Rails reads track profiles only from <route>\TrackProfiles. Check TDB and Check route objects list a folder
  with nearly that name (TrackProfile, Track Profiles) that holds .stf or .xml files; Fix ticked renames it at once (not part of Undo). With a filled
  TrackProfiles beside it nothing is touched. File > Reopen shows the track with the profile.
- **Tools > Check TDB...**: reads every .w file (in the background) and checks the track and road databases: pins
  (count, broken links, one-way links), sections turned the wrong way round (a flipped first section), gaps
  between sections, unknown section numbers, .w track pieces not in the database (fix: add = pending, orange) and
  database pieces no longer in the .w files (fix: take out), wrong shapes, items not on a node / on two nodes / past
  the node end / far from their position (fix: put back on the track), signal links to something that is not a
  junction (fix: drop link), .tit/.rit out of step with the .tdb/.rdb (fix: write again). Junction ends with no
  track beyond them (left by Z) are listed for information. Rows are grouped; at most 500 per group.
  Tick rows (or **Tick all fixes**) and **Fix ticked**: one Undo step; Ctrl+S saves. Double-click a row to look at the place;
  the track piece gets a yellow band (another object, or a place without a piece, a yellow box) until you go to another row,
  the list is made again or the window closes. Check route objects does the same.
- **Tools > Rebuild TDB...**: **Toggled pieces** rebuilds only the nodes around the pieces toggled with Z (plus the
  end nodes and switches next to them) and re-lands the items on them; node numbers elsewhere stay. **Whole route**
  reads every .w file and builds both databases again the MSTS way: every track and road piece in the .w files, including
  pieces missing from the databases now, minus pending Z removes; nodes are numbered again in order, item numbers stay.
  Items go back by their distance along the track (what Open Rails uses); a noted position that does not agree, often a
  platform's second marker, is corrected. Ends joined in the saved database stay joined, before any other track lying
  there; other ends join within 0.19 m and 5 degrees (Settings > Placement). Track or road missing from the
  databases that lies exactly on track or road in them, often decoration, stays out. The report and Check TDB list it as an overlap for information, not as a problem (Z still puts it in).
  **Small gaps** (Settings > Track > Smooth small gaps in the TDB, on; Smoothing limit, 0.15 m, can be changed): where two adjoining track
  pieces lie up to that far apart, the line in the TDB goes through the middle and the angle is spread over at least 10 m of
  the pieces on each side, so trains make no abrupt jump sideways. The pieces do not move. A whole-route rebuild smooths every
  such joint; adding pieces smooths theirs. Lengths come from tsection.dat, so the part of a gap that runs along the track stays,
  and an angle between two long straights gets only a little smaller. Not for roads. Off + a rebuild gives the lines of the pieces again.
  Items that can't be put back within 0.5 m
  (Settings > Placement) stay in the item table, unattached - never deleted - and are listed in the report. Both
  run in the background; a report window lists what changed (nodes replaced, items moved / left unattached, signal
  links dropped, new open ends); problem rows also go to the Warnings window (F10). One Undo step.
  Near-miss rows (ends within the join gap but up to 30 degrees out of line) can be ticked: **Approve ticked joins**
  links them as they are, kink kept, rebuilds the two pieces and remembers the join for later rebuilds (saved by
  Ctrl+S in ). Check TDB still lists the kink. One Undo step.
- **Saving the track database** (Ctrl+S): pending Z toggles are rebuilt first and a summary asks whether to save. The
  .tdb, .rdb, .tit and .rit that changed are written with `.YYYYMMDD-HHMM.bak` backups. The 3D view (signals,
  switches, camera snap, item markers, labels) then reloads the saved files in place, no restart; the status line says
  "Track database reloaded in the 3D view". If that reload fails, the old copy stays and the message says to use File > Reopen.
- Track database settings (Settings > Placement): join gap 0.19 m and heading 1 degree (when two track ends count as
  joined), re-land distance 0.5 m, pending colour orange.

Selected objects get a cyan box. A click picks the object whose shape is actually under the pointer (not just its box);
the Properties header says how many objects are under it. Dynamic track is selected by a box around its sections.

### Order of the Tools and right-click menus

- **Tools**: Find object, Shape viewer | checks (TDB, route objects, turntables, round-trip, unused and missing files, tsection.dat, tile cleanup) | track (Rebuild TDB, Set grade) | Spike path,
  Smooth curve, Smooth angle, Track follows terrain, Straighten track | placing (signals, gantries, consist) | the tile (Lift and shift, Create, Terrain grid, Repair
  drop-outs, Restore all triangles) | Cut and fill, Terrain to track, Import heights, Map imagery | Settings.
- **Right-click**: Properties and Track items | switch, signal aspect, level crossing | **Track** (select the node, next piece, elevation
  profile, Replace track piece, Smooth curve / angle, Track follows terrain, Straighten track, Set grade, Cut and fill, Terrain to track) | Spike path, Create dynamic
  switch, Make switch one object, Track profile | Align, Rotate 90, **Position and rotation** (copy and paste), Animate |
  Pick for placement, favorites | **Here**, the ground under the pointer (Paint, Add sound source, Posts at intervals,
  Measure, Save current location) | Hide object | Delete. What does not fit the clicked object is not shown.

### Tools > Shape viewer...

A window of its own that shows shapes (`.s`), engines and wagons (`.eng`, `.wag`) and consists (`.con`) from any folder. The list on
the left goes anywhere: **Browse...**, **Up** or Backspace, or a folder typed in the box.
Click a file to show it; Ctrl or Shift click shows several, **Keep the shown ones and add** also takes files of other folders. They
stand in one place, or side by side when you choose that. An entry of the Objects tab opens there too: right-click > **Show in the shape viewer**, or
double-click its picture.

- **Left drag**: orbit. **Wheel**: zoom (Shift faster, Ctrl slower).
- **Right or middle drag, Shift + left drag**: move the focal point, the place the view turns round. **Double-click on the model**
  puts it there.
- **Arrow keys**: orbit; with Shift they move the focal point. **PgUp / PgDn** or **+ / -**: zoom. **F** or **Home**: everything in view.
- Buttons for the views from six sides, the texture version (season, night), the detail level, grid, wireframe, back faces, light and
  background. Below the picture: size, triangles, texture files and what is missing.
- **Track**: none, **Dynamic track** (with the track profile of the route), or the **Track shape** named in Settings > Track > Shape
  viewer track shape. It is repeated until it is as long as the model. Another one: right-click a straight track shape in the list >
  **Use as the track shape**. The track lies 0.3 m lower than the model, so the top of its rails is height 0 of the model.
- **Wire**: an overhead wire above the model, with its height beside it (also Settings > Track > Shape viewer wire height, 6 m at first).
  The height counts from the foot of the track, as OverheadWireHeight in the route's `.trk` file.
- **More shapes**: right-click a file in the list > **Add to the shown shapes**. The pane on the right then has a slider and a number for
  the offset of each one: **Side** (+ to the right of the model), **Up**, **Along** (+ forward). The track stays where it is when a
  shape is moved. A new shape starts with all its offsets at 0. **Remove** takes one out. Choosing **Side by side** or **In one place** again puts them all back.
- **Animations** are below the offsets, one line for each: **Off** (at rest), **On** (goes to its other end and stays there; wheels keep
  turning) or **Loop** (over and over), with a slider and a number for the speed in percent (100 = as Open Rails plays it).
- **To PNG...** above the parts, or right-click > **Convert to PNG...**: saves the chosen texture as a PNG picture, with its transparency and
  in the version that is shown (summer, snow, night). With a part, a shape, "Textures" or a file chosen, all of its .ace and .dds
  textures go into the folder you pick; pictures that are there already are replaced only after a question. The textures stay as they are.
- **Parts**: a tree of the files, their shapes, the named parts and the textures of each part. Untick one to take it out of the picture;
  what hangs on a part goes with it. Under **Textures** a texture is switched off everywhere in the shape: its faces are then plain, or
  not drawn (**Texture off**). A chosen entry gets a box in the picture. Right-click: **Show only this**, **Everything on**, **Expand
  all below**. **All on** brings everything back. The detail level that is shown is the one in the tree.
- **Bar at the bottom**: a button for each moving part that Open Rails works with a key (pantographs 1 to 4, doors, windows, mirrors,
  wipers, bell, items 1 and 2, unloading, hand brake, brakes), with the key from your Open Rails settings; **Wheels** has none. The keys
  work while the picture has the focus. A button is grey when nothing shown has such a part.
- **By itself**: `ORE-ShapeViewer.exe` in ORE's folder, or **Shape viewer...** on the launcher. It takes the content folder and route chosen
  last in the launcher, and a file dropped on it or given behind its name is shown. No route is opened and nothing is written to one.
- **Log**: `ORE-ShapeViewer.txt` in the log folder (button **Log**) lists errors and warnings of the shapes, engines, wagons and consists
  that were shown, each once per start: files that can't be read, missing shapes, engines, wagons and textures.

### Tools > Unused and missing files...

Reads the saved files of the route, from the .trk to the .w files, shapes, tiles, sounds, activities, services, paths and consists.
Save first; nothing is changed by the look.

- **Not used**: files that showing and playing the route, activities included, does not need, by kind: ORE backups and other backups,
  heights and maps in TILES whose .t file is gone, tiles without a .w file, map pictures and ground textures in TERRTEX that no tile uses,
  shapes that are not placed, textures, sounds, environments, services and traffic, paths, a second .ace beside a used .dds, files only
  the editor's library names, and other files. Nothing is ticked at first. Tick a kind or single files (Space ticks the selected ones).
- **Move ticked files...** puts them in a new folder outside the route, with their subfolders. To undo it, copy them back.
  **Delete ticked files...** deletes them for good, without backups. Moving first and running the route is the safer way.
- **Missing**: files the route asks for that are not there, with the files that ask for them. They are written to the log too.
- Double-click a shape to see it in the shape viewer, another file to see it in its folder. **Save list...** writes both lists as text.
- When a file of the route can't be read, a line in bold says so: files that only it uses are then listed as not used.

### Tools > Clean up tsection.dat...

Every edit of a spike path or a smoothed curve makes new track sections in the route's tsection.dat, and the old ones stay behind. This
command takes out sections and paths that nothing uses. Save first.

- Kept is what the TDB, the RDB, any .w file or a track shape in the route's OpenRails\TSECTION.DAT uses, with the mirror of each curve
  and all sections of a path in use. Numbers below 40000 are left alone.
- When one .w file can't be read, nothing is changed and the file is named.
- One Undo step; Ctrl+S writes the file, .bak first. If a later Undo brings back track that needs a section, the section comes back too.

### Tools > Tile cleanup...

Looks for tiles by their distance to the nearest tile with track (of the TDB or a .w file). Save first; nothing is changed by the look.

- **Keep tiles this near to a tile with track**: 5000 m at first, 3000 m or more, measured between the edges of the tiles. The lists
  follow at once. **Roads count as track** also keeps the tiles around far roads. Both are kept as settings (Settings > Terrain).
- **Too far from track**: terrain files in TILES, the pictures made for the tile in TERRTEX (and its season folders) and the .w file if
  it has no object. All start ticked. **Remove ticked tiles...** takes them out as one Undo step; Ctrl+S deletes the files, without
  backups, and updates the quadtree. A .w file with objects stays; **Untick tiles with objects** keeps their ground. A picture that
  another tile shows stays. Tiles of 4 km and the distant mountains (LO_TILES) are not touched.
- Removed tiles have a cross in the plan view until the save. When you leave the route without saving, ORE tells how many files of
  removed tiles the save would delete; answer No and the tiles are back the next time.
- **Not in the quadtree**: tiles within the distance that the TD folder does not list. **Add ticked to the quadtree** is for those that
  have terrain, **Download heights and imagery...** for those without.
- A .w file whose name is not that of a tile (blank.w, a copy) is never listed or removed.
- **Empty .w files near track**: nothing is ticked at first. A tile that has track in the database may have lost its objects.
- **Mark in the plan view**: purple = too far from track, orange = near track without terrain, green = near track with terrain, but not
  in the quadtree. The marks stay until the tick is taken off or the route is closed.
- Double-click a tile to go there. Click the head of the first column to tick or untick all.
- Around a .w file that can't be read, nothing is listed as too far.

### Tools > Lift and shift tile...

For a tile whose objects were placed off: moves everything in the tile's .w and .ws files, with track, dynamic track, roads,
signals, forests and sounds, and its places in the track and road databases.

- **Tile**: follows the camera; untick **Follow the camera** to type one. The line below tells what the tile holds.
- **East + / west -**, **North + / south -** (up to 500 m) and **Vertical** (up to 200 m). The values stay for the next tile and
  the next session (ORE-route.ini [TileShift]).
- **Move tile**: one Undo step; Ctrl+S saves. The tiles moved so far are listed, and a tile in the list is only moved again after
  a question.
- **Several tiles**: select them in the plan view (**Select tiles with objects** for the whole route, Ctrl + click, or Shift and a box), right-click one of them > **Lift and shift tiles...**.
  They move together in one Undo step, and the track between them stays joined. ORE asks what to do with tiles that were moved before;
  tiles without objects are left out. **One tile instead** goes back to the tile under the camera.
- **TDB nodes**: every section, junction, end node and track item on the moved pieces goes along. Node numbers, links and signal
  links stay, so nothing needs a rebuild. Track into the next tile has a gap until that tile is moved by the same offsets; the
  window names the tiles that wait.
- **Move train paths too** (tick; on when several tiles come from the plan view): each point of the .pat files goes with the track it lies on, in the
  same Undo step. A point on no track goes with the tile it is in. Points that earlier moves left behind on tiles in the list are brought along.
  Ctrl+S writes the files, each with a backup.
- **Bring paths along**: only that last part, for tiles moved before without their paths. Do it before Finish shifting, which empties the list.
- **Repair joints after each move** (tick, on): the moved tile's joints are repaired in the same Undo step: open ends where the
  next tile has not been moved, linked again once it has.
- **Repair joints between tiles...**: all of them at once, for when the tick is off: after the last tile. Where moved track meets a tile that was not moved, both sides get an
  open end; open ends of two tiles that meet are linked. It counts first and asks. One Undo step.
- **Over the border**: at the next Ctrl+S, objects past the border of their tile go to the .w file of the tile they stand in, with
  their TDB and RDB entries (one Undo step of its own). They get a mark for the tile they started in: the last digit of
  StaticFlags, 1 to 8 = the neighbour tile (1 north, then clockwise), 9 = further away. The tiles can so be shifted in any order
  and at any time: a marked object stays when the tile it is in now is shifted, and goes along when the tile it started in is
  shifted again. An object dragged over the border by hand after its tile was shifted is marked too. The line below the tile
  tells how many there are.
- These stay in their .w file and still move once: sounds, turntables and transfer tables, dynamic switches and overlay track. Signals, platforms and posts go along like other objects.
- A new object placed in a tile that is still to be shifted moves with that tile.
- **Find shifted tiles**: for tiles that are missing in the list. Compares the .w files saved in the last days (2 to start with) with their
  backups; a tile whose objects nearly all moved by the same distance was shifted. It shows what it found and asks before it adds them.
  No object is moved. It needs the backups; tiles that were finished are found too.
- **Finish shifting...**: after the last tile, its save and the joint repair. Takes the marks off and empties the list.
- **Not moved**: terrain and its textures, activities, the start position in the .trk, markers, consists placed in
  ORE, and the start and end points of telegraph pole lines. Not while a spike path is being edited.

## Tools from the MSTS guide comparison

None of these has a key; they are menu items.

- **Right-click > Here > Measure from here**, then **Measure to here** at the other place: straight, on the map and along the
  track (as a train can run), height, grade, bearing, and the distance square to the first track (track spacing). A
  click within 3 m of a track or road line counts as on it. **Clear measuring line** removes the pink line.
- **Right-click > Here > Posts at intervals...** (with a speed or mile post chosen in the Objects tab): first number, step,
  distance in the route's miles or kilometres, direction. At switches it goes on along the straightest way. One Undo step.
- **Right-click > Track > Replace track piece...**: the library shapes with the same track paths. Place, UiD, database nodes and
  items stay. Not for a piece still waiting to go into the database, and not for dynamic track.
- **Tools > Set grade of selected run...** (also right-click > Track): one grade over the selected, connected pieces. Choose the end to
  start at, then type a **Starting elevation** and an **Ending elevation**, or the starting elevation and the grade; the third value
  follows. They begin with the elevations as they are now, so the run gets an even grade between its ends. The ending elevation is
  that of the end furthest along. With the tick, the track joined before the start and after the end moves up or down with it. The
  window tells how far both ends move and how many pieces go along. Signals, posts and other items follow; roads,
  scenery and the ground do not. Loops are refused.
- **Tools > Find object...**: every object of the route by words of its file name, UiD or kind. Double-click or **Go to**
  moves the camera; **Select** and **Select all listed** (2,000 at most) select them.
- **Tools > Check route objects...**: sound regions not closed by a second region of their type or standing on a switch,
  platforms and sidings across a switch or over 2 km, the same object twice in one place (Fix deletes the later one,
  not track or objects with items), season and night textures a shape's .sd asks for that are missing, and tiles with
  more than 1,500 objects. The plan view shows the count in each tile, red above 1,500.
  Objects more than 100 m below the ground are listed too (Settings > Route Files > deepObjectDepth, 0 = off); track in tunnels is left out.
- **.w clean-up on save** (Settings > Route Files): MSTS view spheres out, objects grouped by StaticDetailLevel (one `Tr_Watermark` a level, all above 10 under 10) and in order. Only files being saved.
- **File > Import objects from another route...**: tick objects; ORE lists new, equal, different and missing files, then
  copies shapes, .sd, textures of all seasons and the .ref entries. Different files of this route stay unless you tick
  replace (each keeps a .bak). Not signals, speed posts or track. Written at once; Undo does not take it back.
- **File > Restore from backup...**: tick dated .bak files, or choose a save to take the whole route back to before it.
  Save or undo changes first. The files replaced are kept as new backups, and the route reopens.
- **View > Show location flags (pink)**: shows or hides the named flags at the places of the route's .mkr and .kml files.
  ORE remembers the choice.
- **Position window (F5) > To tile**: type a tile's X and Z (-12308 14105, with or without a comma), then Enter or
  Jump. The camera goes to the middle of the tile.
- **Position window (F5) > Place**: type latitude longitude (36.0123 -106.0456), or tile x z and metres in the tile
  (-12308 14105 250 -430; "tile" in front for small numbers), then Enter or Jump.
- **Edit window (F2)**, property table under the rotation (Enter or Apply applies): static flags (hex), grade of track, shadow, terrain object, collision and detail level of an object; width and
  height of a transfer; platform side; warning time, distance and other values of a level crossing; type, speed and
  rate of a pickup. Collision of a static object: None, Switched off, Immovable or Buffer. Shadow type, terrain object
  and collision have no effect in Open Rails; they are for MSTS. StaticDetailLevel takes any whole number, below 0 too,
  and can be changed for track, dynamic track and forests as well, also while the track is in the TDB / RDB.
  A save groups all objects of the .w file by it, one `Tr_Watermark` a level, with everything above 10 under 10 (StaticDetailLevel itself stays
  as typed). Open Rails reads the `Tr_Watermark`: it draws the object when World object density is at least
  the level (else it is not drawn, in ORE too), and track at level 2 or 3 has no overhead wire.

## What you see

- **Yellow lines**: track database (.tdb) nodes. **Blue lines**: road database (.rdb) nodes.
  Both are drawn "TDB line height" above the track/road (Settings, default 6.8 m). They show ORE's own copy of the
  databases (with rebuilds and fixes not yet saved).
- **Orange lines**: track pieces waiting to go into the database (Z). A piece waiting to come out has no line.
- **Vertical markers** (TDB, from the track up to the line height):
  yellow = section break, red = junction, blue = end of track.
- The window is resizable (drag an edge or use Maximize); its position, size and maximized state are remembered
  (ORE.ini `[ViewportWindow]`). The Open Rails full-screen setting is not used or changed.
- Settings > General > **3D window size**: `auto` or empty (default) = resizable as above, or a fixed size such as `1600x900` (also `1600 x 900` or `1600,900`).
  OreLog.txt shows which size was used ("Viewport: window ..."). Takes effect the next time a route is opened.

## Camera snap (C)

With snap on, moving forward/back (W/S, arrows, wheel) within 1 m (sideways) of a yellow line locks the camera
to the track. It then follows the track round curves, facing along it, at the height it had (PgUp/PgDn still
change the height). At a facing junction it takes the straighter (non-diverging) branch.
Only the yellow lines of the saved track database count: not orange lines (track not saved yet) and not the blue road
lines. The height above the track does not matter. New track counts a moment after Ctrl+S. With movable objects selected the wheel raises and
lowers them instead of moving the camera; use W / S or the arrows then.
A/D or right-drag looking breaks away; it will not lock on again until the camera has been more than 1 m from the track.

With the key held the camera **stops at the end of the track line** (the blue pole) instead of flying on. While it is
locked to the track the camera goes through the ground, so it follows the track into tunnels; it may look around and
leave the track inside a tunnel without being pushed up to the surface.

## Consist on track

Shows trains on the track to check clearances, platforms and sidings. Every consist you place is stored with the route.

- **Tools > Consist on track...** opens the pane. Choose a consist (.con; the box filters the list), press **Place** and
  click a track, or **Place at camera**. Esc cancels Place. Each Place adds another consist.
- **On this route** lists the stored consists. Click one in the list, or click a car in the 3D view, to select it.
  Double-click or **Go to** takes the camera there. **Rename** (F2), **Hide** / **Show**, **Remove**, and a note per consist.
- Slide the selected consist along the track and through junctions: drag a car with the left button, hold **=** (forward) or
  **-** (back), or hold the pane's **Back** / **Forward** buttons at the speed in the m/s box. Shift = 10x, Ctrl = 0.1x. It
  stops at the end of the track.
- **Flip** turns the whole train end for end where it stands (after placing only).
- **Switch ahead** / **Switch behind** throw the next switch either side of the train. A switch under a train is locked.
- Place, slide, flip, rename, note, hide and remove can each be undone (Ctrl+Z).
- **Ctrl+S** writes them to `<route>\ORE-consists.dat` (a `.bak` is kept). The world files and the track database are not
  touched, and Open Rails does not read the file. It holds the .con name, not its cars, so a changed .con shows here too.
- Consists are loaded when the camera comes within the viewing distance. After a rebuild of the track database each one
  goes back to its place on the track. The State column says when that is not possible ("off track", "missing ...");
  such a consist stays in the list. The switches under a train are set to suit it when it is put down.
- Cars whose files are missing are left out and listed in the Warnings window (F10).

## Save reminder

A yellow bar appears along the bottom of the window after **25 unsaved changes**, or after **15 minutes of active use**
with something unsaved. **Save now** does the same as Ctrl+S; the bar goes away after a save. Time counts only while an
ORE window is in front and the mouse or keyboard was used in the last minute. Settings > General: Save reminder: changed
items / active minutes (0 = off).

## Content in Dropbox or OneDrive

- These programs can keep files online-only (a cloud sign in File Explorer). Each such file is downloaded when it is first
  needed, so the first load of a route takes minutes, and so does moving to a new area. In File Explorer, right-click the
  route folder and the Global folder and choose *Make available offline* (Dropbox) or *Always keep on this device* (OneDrive).
- ORE counts these files when a route opens and shows the number in the log and the Warnings window (F10). After the first
  picture it downloads the online-only `.w` files in the background, eight at a time, nearest to the camera first. A file
  that takes over 15 seconds is skipped. Signals are read after 30 seconds with the files that are here, and again when
  the downloads are done. Until then a signal on a far tile may show no lights. Skipped files are tried again at the next opening.

## Import of a TSRE settings.txt

- **Settings > General > Import TSRE settings...**: choose the settings.txt. A list shows each value ORE has too and that
  differs: the ORE setting, its value now, the new value and the line in the file. Untick what you don't want, **Use ticked
  values**, look at the tabs, then **Save** (Cancel drops everything).
- Below the list: values ORE can't use, with the reason, and names that have nothing like them in ORE. Lines that start with
  `#` or `//` are not read.

| In settings.txt | ORE setting |
|---|---|
| numRecentItems, useImperial, writeEnabled, deleteViewDbSpheres, legacySupport, sortTileObjects, useQuadTree, defaultMoveStep, maxAutoPlacement, snapableRadius, snapableOnlyRot, geoPath, cameraSpeedStd, mouseSpeed, wireLineHeight, selectedColor, selectedWidth | the setting of the same name |
| logFileMax, logFileDays | Logs to keep, Delete logs older than |
| debugOutput, extendedDebug | Log level: debug when one is on, else normal |
| deepUnderground (-100) | Deep object depth (100) |
| trackGap | TDB join gap |
| sigOffset | Lineside offset |
| markerLines | Location flags |
| terrainBrushSize, terrainRadius (samples of 8 m) | Brush size, Reach (metres) |
| terrainBrushIntensity (percent) | Brush intensity (metres per step, 70 = 7) |
| terrainSize (samples of 8 m) | Formation width (metres each side) |
| terrainCut, terrainEmbankment (metres per sample) | Cut slope, Fill slope (nearest H:V choice; 1 to 3 are flatter than ORE offers and are left out) |
| mapImageResolution (2048, 4096 or 8192) | Texture size |
| imageMapsUrl, imageMapsZoomOffset, MapAPIKey (also with Mapbox or Google in front), mapEngine | The map service with its key, and Imagery service |
| gameRoot | Folder list of the launcher |

## Cleanup and log level

- **Settings > Cleanup > Logs to keep** (20) and **Delete logs older than** (30 days): old OreLog files are deleted in the
  background when ORE starts. 0 turns a rule off. Other files in the log folder are left alone.
- **Backup folder**: empty = `.bak` files stay beside their files. With a folder set, every backup goes there under the
  file's own path, for example `<folder>\C\ORTSContent\ROUTES\UB_MidDivision\WORLD\`. Backups ORE made earlier move there
  in the background, 30 seconds after their route is opened. If the folder can't be written, the backup is made beside the
  file. File > Restore from backup finds them in both places. `.bak` files of other programs are not touched.
- **Delete backups older than (days)** (30, 0 = never) and **Ask before deleting backups** (on): when a route is opened, ORE
  asks about its older backups, once in 30 days for each route. With the tick off they are deleted in the background.
- **File > Clean up backups...** shows count and size and deletes at once. The newest backup of every file is always kept.
  Tools > Unused and missing files lists them one by one, the newest ones too.
- **Settings > General > Log level**: *minimal* = ORE's own steps and errors, no warnings (F10 still lists them);
  *normal* = warnings too; *debug* = also settings in use, keys, menu clicks, edits, selections, track database states,
  dialogs, files written, slow frames, memory and every exception, marked `[debug ...]` in the same log.

## Windows

- **Properties panel**: removed (the F6 key is Open Rails' platform/siding labels again). Object details will come
  back in the planned Object panel; until then use the Edit window (F2, or right-click > Properties).
- **Edit (F2)** (also right-click > Properties, Edit > Properties...): change File name, Position X Y Z (metres in
  the tile), Heading (compass degrees, clockwise from north) / Pitch / Roll, or the property table (Static flags...), then press Enter
  or Apply; the 3D view updates. Esc puts the boxes back; **Revert** puts the object back as it is in the
  .w file (Undo brings the edit back). **Copy Pos** and **Copy Pos/Rot** copy the object's applied values; **Paste Pos/Rot** puts the shown object there (not track in the TDB), as does
  Paste position / rotation on another object's right-click menu. Edited objects show * in the lists. Undoable;
  saved with File > Save (Ctrl+S). Track in the TDB / RDB can't be moved here (Z takes it out).
  Car spawners have three more rows in the table: Car every (seconds), Car speed (m/s, km/h shown beside it) and
  Car list (ORTSListName in carspawn.dat; empty = the default list).
  Forests have eight: Tree texture (route TEXTURES folder), Trees (Population), Tree scale min / max, Area X / Z (metres) and
  Tree width / height (metres). All values must be above 0 and min <= max. Applied, undone
  and saved like the other values; the 3D view and the forest's selection box update after Apply.
  **File name of track**: type a shape's name, or choose it with **...**; also for track in the TDB / RDB. It is looked up in the route's
  SHAPES folder first, then in GLOBAL\SHAPES. Open Rails looks for track shapes in GLOBAL\SHAPES only, so one of the route is
  written with the way there: `../../ROUTES/<route folder>/SHAPES/name.s`. The box shows the name only; hold the pointer on it to see which folder it is from. When both folders have the name,
  choose the one of GLOBAL\SHAPES with **...**. A name in neither folder is refused.
  Track pieces have moving-table rows in the table (openrails\turntables.dat), changed while the piece is in the TDB: **Moving table**
  (No / Turntable / Transfer table) and, when it is one, **Animation** (matrix name in the shape, e.g. BRIDGE), **Shape index** (a new
  table takes the piece's own), **Diameter** and **Max angle** (degrees, empty = none) for a turntable or **Length**
  and **Vertical** (true/false) for a transfer table. The offsets are not shown: Apply keeps those in the file, and a new table gets
  them from the shape. Apply changes only that table's
  lines; a new table is added at the end and the count on the first line goes up by one; choosing No
  removes it and the count goes down. Undoable; Ctrl+S writes the file (with a .bak). **Revert**
  puts turntables.dat back as saved. The 3D view uses the new values after File > Reopen.
  A piece not yet in the file is filled from its shape: the animated part (rotating = turntable, moving = transfer
  table) gives Animation and the offsets, tsection.dat gives the diameter / length; choose the kind and Apply.
  **From shape** (shown when the shape has such a part) fills the rows and the offsets from the shape again. The header shows
  "Animated=True" when Open Rails found the table's animation in the shape (False with the reason otherwise).
- **Placing a forest**: the entries of the route's forests.dat are in the object list, class **(forest)**, with a picture of the tree. Choose one:
  the **Forest** tab of the Placement pane comes up with **Width**, **Depth** and **Trees** (first values: Settings > Placement). Place (P) and
  click the ground: the box under the pointer is the area. Tree picture, tree size and scale range come from forests.dat. The new
  forest is selected, so its handles are there at once. Auto-place works too, for a row of forests along the track.
- **Forest handles**: select one forest and nine handle poles appear, standing on the ground and reaching 3 m above
  the tallest tree with a diamond on top, and the area is outlined in green. Grab a pole or its diamond: left-drag the
  **centre** marker (yellow) to move the forest, an **edge** marker (green) to stretch that side while the opposite
  side stays put, a **corner** marker (orange) to rotate the forest round its centre. The new outline shows in white
  while dragging; releasing applies it as one undoable edit (Ctrl+Z), saved with Ctrl+S.
- **Car spawners** (View > Car spawners): a purple line along the road between the spawner's two road items
  (purple markers), and a purple anchor box (3 m) at the spawner itself, labelled with its car list name or
  "Car spawner <UiD>". Click the box, or either end marker, to select the spawner; F2 edits it, wheel raises/lowers
  it. A selected spawner turns light purple and the clicked end's marker is drawn bigger; the Edit window (F2) edits it
  road items with the clicked end marked. The road items themselves can't be moved yet (that needs the .rdb writer).
- **Sound sources** (View > Sound sources): click a yellow post to select it; F2 opens it in the Edit window,
  position and .sms files (with where each was found, or "missing").
  **Edit (F2)**: File name = the .sms file(s), comma separated; Position X Y Z = metres in the tile. Apply (Enter),
  Revert to saved. **Del** deletes the selected sound sources. **Right-click > Here > Add sound source here...** asks for a
  .sms file and puts a new sound source on the ground under the pointer (it is selected, F2 to adjust).
  All undoable (Ctrl+Z / Ctrl+Y); File > Save (Ctrl+S) writes the tile's `.ws` file after a backup
  `<file>.YYYYMMDD-HHMM.bak`, and the tile is reloaded so the new sounds play (before saving you hear the old ones).
  Unsaved sound sources show * in front of their label.
- **Sound regions** (View > Sound regions): light blue box at the region's marker, a marker at each of its track items
  and a line to each; label = track type from the route's ttype.dat. Click the box or an item marker to select it;
  Properties shows the track type (with its sounds), direction and items, the clicked item marked. Drag the box to
  move the marker freely; click an item marker and drag it (gizmo arrow along the track) to slide that track item
  along its track, the marker stays. **Del** deletes the region: its .ws entry goes and its track items become
  placeholders (ids kept), one Undo step.
  **Recently selected** (length = Settings > General > Recent items, oldest dropped): click to reselect, double-click to also move the camera there.

- **Position (F5)** (top left), compact: **Pointer** = x / y / z and tile of the ground
  under the mouse (captions above the boxes); **Geo** = its latitude / longitude; **View** = camera heading, pitch,
  camera snap. Boxes can be selected and copied. **Go to**: one list with the path starts ("Path: ...") and the
  stations, platforms and sidings, plus **Jump**. **To tile**: a typed tile. **Saved**: the saved locations, plus **Jump**. Closing it only
  hides it.
- **Warnings (F10)**: every warning and error since ORE started, grouped by kind with counts (numbers shown as #).
  Open a group to see each different message once (xN = repeated). Click a message to move the camera to its
  place (world object by tile + UiD, track node, or tile). Grey messages name no place. Docked along the bottom
  of the 3D view; untick Docked or drag it away to float it.

## Files

- Program folder: `ORE.exe`, `ORE-Downloads.exe` (tile downloads after ORE is closed), `ORE-ShapeViewer.exe` (the shape viewer by itself), `INSTALL.txt`, `Reference\` (this file and the beta test script), `Libraries\` (everything
  the program needs, nothing to change there) and
  `UserData\` (everything ORE writes for you: settings, map services and keys, logs, downloads). Keep `UserData` when
  you update. Files of earlier versions in %AppData%\Open Rails\ORE and an ORE.ini beside ORE.exe are moved there at
  the first start; downloads over 200 MB on another drive stay and heights there are still read.
- Log: `UserData\Logs\OreLog-YYYYMMDD-HHMM.txt` (one file per run, named by start date and time)
- Track database: `<route>\<name>.tdb/.rdb/.tit/.rit` (written by File > Save after a rebuild or fixes; `.bak` first).
- World sound files: `<route>\WORLD\w-XXXXXX+ZZZZZZ.ws` (written by File > Save when sound sources change).
- Route preferences: `<route>\ORE-route.ini` - [Favorites], [RecentlyUsed], [Locations], [Settings] (latitude / longitude origin).
  A `.bak` copy is made when anything but the recently used list changes. An older `ORE-favorites.txt` is taken over
  and renamed `.migrated`; an older `ORE-saved.mkr` is taken over on the first location change.
- Saved locations export: `<route>\ORE-saved.mkr` (standard Marker lines plus ORE's exact view in Skip blocks), written
  again on every location change for the launcher's Marker list and other marker readers.
- ORE settings: `UserData\ORE.ini` (only changed values); defaults in `ORE.defaults.ini`.
- Route track sections: `<route>\TSECTION.DAT` - new sections and TrackPaths for dynamic track (ids above the global
  ones; identical sections are reused, nothing is deleted). Written by Ctrl+S before the .w files, `.bak` first.
- Terrain: `<route>\TILES\<tile>.t`, `_y.raw`, `_f.raw` (holes), `<tile>.pmap` (materials), `<route>\terrainmaterials.dat`,
  `<route>\TD\td_idx.dat` and `.td` (kept in step with TILES). Written by Ctrl+S, `.bak` first.
  Merged paint: `<route>\TERRTEX\<tile>_paint_xx_zz.dds` (made again when needed, no `.bak`) and `<route>\ORE-paintmerge.txt`.
- Height files (Import heights): `UserData\Heights\` (or the heights folder setting) - `SRTM\`,
  `Tiles\14\x\y.tif`, `3DEP\`, `LIDAR\<project>_<tileX>_<tileZ>_<grid>m.oregrid` (gridded LIDAR) and `cache\` (gridded
  .las / .laz). Your own .hgt / .tif / .las / .laz files can go anywhere in that folder.
- Map imagery: textures `<route>\TERRTEX\<tile>_map_<service>.dds` (or .ace / .png; the .t names them .ace, Open Rails
  loads the .dds); downloaded images `UserData\Imagery\<route>\<service>\` (or the cache setting);
  services `UserData\ImageryServices.ini`, keys `ImageryKeys.ini` beside it.
- Placed consists: `<route>\ORE-consists.dat` (`.bak` kept).
- Spike paths: `<route>\ORE-splines.dat` - per path its kind, profile, tracks beside it and their spacing, fixed ends, spikes and built objects (tile + UiD),
  so a path can be edited again. Written by Ctrl+S, `.bak` first.
- Undo data of terrain edits: `ORE-live\<number>\undo` in the Windows temp folder, gone when ORE closes; what a crash leaves is
  removed at the next start.
