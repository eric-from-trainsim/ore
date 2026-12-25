# ORE experimental features

## Create dynamic switch (spike switches) - EXPERIMENTAL

Added 2026-12-20 (user request). Restore point from before it: `ORE/Archive/ORE-run-before-dynswitch-20261220-1806.zip`
and `ORE/Archive/ORE-source-before-dynswitch-20261220-1806.zip`.

Since 2026-12-24 it also cuts standard static track (the piece becomes dynamic track).

**Turn it off without code changes:** Settings > Track > "Experimental: Create dynamic switch" (`experimentalDynamicSwitch`
in ORE.ini) hides the right-click item. Switches already made stay in the route files.

**Remove it from the code:**

1. Delete `TrackDb/SpikeSwitch.cs`, `TrackDb/SwitchPlanner.cs`, `TrackDb/SwitchShapeFile.cs`, `Viewport/SpikeSwitchTool.cs` and `Tests/SwitchTests`.
2. Remove every line tagged `// EXPERIMENTAL-SPIKESWITCH` (search the source for that text), in:
   `TrackDb/TrackPieces.cs`, `Viewport/TdbSession.cs`, `Viewport/SpikePath.cs`, `Viewport/ObjectSelection.cs`,
   `Viewport/GameStateOreEditor.cs`, `Orts/Viewer3D/Scenery.cs` (there: without `Locate`, keep the rest of the line). Where a tagged line opens a block (`if (switchPoint.HasValue ...)` in
   SpikePath.BuildSpikePath, `SaveSwitchShapes()` and the `createSwitch` and `oneObject` menu items in GameStateOreEditor,
   `AddSwitchShape` / `SaveSwitchShapes` in TdbSession), remove the whole block. In GameStateOreEditor.Save put back
   `var tsectionOk = SaveRouteTsection();`, and take `createSwitch` and `oneObject` out of the menu's AddRange list. In TdbSession put back
   `UnsavedCount` without `SwitchShapesChanged`, and the `maxShape` lines without `.Where(k => k < SpikeSwitchShapes.FirstId)`.
3. Remove `experimentalDynamicSwitch` and `spikeSwitchLength` from `ORE.defaults.ini`.
4. Remove the "Create dynamic switch" paragraph from KEYS.md.

Kept on purpose (not experimental): `TsectionCatalog.ReadCrossovers` following `include` lines, the Cancel / Del fixes
for spike paths, the compact signal link schematic.

**Route files it writes:** `<route>\OpenRails\TSECTION.DAT` (spike switch TrackShapes from 200000, below ORE's marker
line; a new file includes the global tsection.dat), `<route>\ORE-spikeswitches.txt` (junction and
overlay UiDs, only for switches still drawn by overlay tracks), `Global\SHAPES\ORE_<route>_Switch<number>.s` and `.sd` (the switch's own shape), plus
ordinary dynamic sections in `<route>\TSECTION.DAT` and ordinary .w objects.
