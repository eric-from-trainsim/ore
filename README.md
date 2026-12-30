# ORE build 138

**ORE-138.zip** is the program, ready to run. The user guide is there as a PDF (**ORE-User-Guide.pdf**, also in the program's Reference folder), for e-readers (**ORE-User-Guide.epub**) and as text with pictures (**ORE-User-Guide.zip**). This is a beta: keep a copy of your route before you edit it.

New since build 137:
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

New in build 135:
- A line tool for painted materials (Terrain > Materials, key 9): click both ends, adjust with handles, then paint. Works with Solid, Airbrush and the eraser.
- Right-click > Hide object leaves objects out of the 3D view until the route is closed; View > Restore hidden objects brings them back. The route is not changed.

New in build 134:
- Fixed: with many saved LIDAR heights ORE could take 10 GB of memory and more, and placed objects showed late. Heights are now read only when they are needed.
- Placed objects show before waiting terrain tiles, and the cars of a placed consist show one after another.
- Tile downloads in the United States no longer ask the Canadian heights service.
- The user guide comes with the program as a PDF.

**Install:** unzip into a new folder, not into the Open Rails folder, and run ORE.exe. It needs Windows 64-bit and the .NET 6 Desktop Runtime.
**Update:** close ORE, then unzip over the old folder. Your settings are in the UserData folder; leave it as it is.

The program is not signed, so Windows can show a warning at the first start.

License: GPL 3 or later. The main branch has the source of build 138 (commit 2c7579f); licenses of the libraries are in THIRD-PARTY-NOTICES.txt.

SHA256 of ORE-138.zip: 5ba357ffade6ac3cfee866d6d35a4c7ea47fdc41c34c086a1ea262a90caca213
