# ORE build 143

**ORE-143.zip** is the program, ready to run. The user guide is there as a PDF (**ORE-User-Guide.pdf**, also in the program's Reference folder), for e-readers (**ORE-User-Guide.epub**) and as text with pictures (**ORE-User-Guide.zip**). This is a beta: keep a copy of your route before you edit it.

New since build 142:
- Edit window (F2) is as narrow as the Position window (F5). The values of moving tables, car spawners and forests are rows of the table; the table offsets are no longer shown and stay as they are.
- Edit window (F2): Copy Pos, Copy Pos/Rot and Paste Pos/Rot.
- The file name of track can be a shape in the route's SHAPES folder, typed or chosen with the button "...", also while the track is in the track database. ORE writes the path that Open Rails needs.
- Plan view: a box (Shift) works over the whole route, the number of selected tiles stands on the map, and there is a button Select tiles with objects.
- Lift and shift tile: signals, mileposts and platforms that pass a border go to the .w file of the next tile at the save. "Outside its tile" no longer comes up for them.
- The user guide is still the one of build 140.

New in build 142:
- Tools > Lift and shift tile: several tiles at once. Select them in the plan view (Ctrl + click, or Shift and a box), then right-click > Lift and shift tiles. One Undo step, and the track between them stays joined.
- A move repairs the joints with the tiles next to it by itself (tick in the window).
- Train paths go along with a move (tick; on for several tiles). Bring paths along does it for tiles that were moved before.
- Names and lines of platforms, sidings and speed posts follow a move before the save.
- Only the 9 tiles round the camera are loaded, and no distant mountains (setting onlyNearTiles).
- Edit window (F2): static flags and grade are in the table, the fields of moving tables are at the end, and there are buttons for Copy position and Copy position + rotation.
- The user guide is still the one of build 140.

New in build 141:
- Edit window (F2): StaticDetailLevel can be typed as any whole number, for every object of the .w file. Track that is in the track database can be changed too.
- A saved .w file has its objects grouped by StaticDetailLevel, one `Tr_Watermark` a level, with everything above 10 under 10. Open Rails reads the `Tr_Watermark`: track with a StaticDetailLevel of 2 or 3 has no overhead wire. The setting Delete Tr watermarks is gone.
- Copies of an object keep its detail level.
- Tools > Check TDB: a double-click on a row also shows the piece in yellow.
- The user guide is still the one of build 140.

New in build 140:
- Fixed: an error while typing in the search box of the object list. The same kind of error is ruled out in Find object and in the shape viewer.

New in build 139:
- Closing ORE while a download from the Map tab is running now asks whether to go on. The small program ORE-Downloads.exe then gets the rest of the pictures, and ORE lays them when the route is opened again. Before, the rest was dropped without a question.
- File > Reopen goes on with such a download.

New in build 138:
- Fixed: a double click on the close button of a floating pane could close ORE too, when ORE's own close button lay below it.
- Fixed: Tools > Tile cleanup removed `WORLD\blank.w`, an empty template. Files without the name of a tile now stay.
- The plan view crosses out every removed tile until the save, also tiles that only had an empty .w file, and its colors are right after an undo and after the save.
- When you leave without saving, ORE tells how many files of removed tiles the save would delete.
- The guide shows how to cut a hole for a tunnel.

New in build 137:
- Tools > Clean up tsection.dat: takes out track sections and paths that neither the track databases nor the .w files use any more.
- Tools > Tile cleanup: finds tiles too far from track (terrain, TERRTEX pictures and empty .w files) to remove, and tiles near track that are not in the quadtree. The plan view marks them. The distance is a setting, 3000 m or more. Removed files are deleted at the save, without backups.
- ORE should close within seconds after long editing, and the route is free for the next start.
- Fixed: an error in the shape viewer's filter when the list was scrolled.

New in build 136:
- Capture the ground inside the brush as a material (Terrain > Materials > Capture, key 0), or right-click the ground: Here > Paint > Pick for painting.
- A click on track or road that is not in the track database adds it. Ctrl+Z takes that back. Switch: Settings > Track > Re-add to TDB on TrackObj Select.

**Install:** unzip into a new folder, not into the Open Rails folder, and run ORE.exe. It needs Windows 64-bit and the .NET 6 Desktop Runtime.
**Update:** close ORE, then unzip over the old folder. Your settings are in the UserData folder; leave it as it is.

The program is not signed, so Windows can show a warning at the first start.

License: GPL 3 or later. The source of build 143 is commit 3dfd0b2 (branch claude/f2-static-detail-level); licenses of the libraries are in THIRD-PARTY-NOTICES.txt.

SHA256 of ORE-143.zip: 0e919088a018c6d21826467712bec2e9caa6b5d63baaf3653df41516af47a44d
