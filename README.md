# ORE build 136

**ORE-136.zip** is the program, ready to run. The user guide is there as a PDF (**ORE-User-Guide.pdf**, also in the program's Reference folder), for e-readers (**ORE-User-Guide.epub**) and as text with pictures (**ORE-User-Guide.zip**). This is a beta: keep a copy of your route before you edit it.

New since build 135:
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

License: GPL 3 or later. The main branch has the source of build 136 (commit 3fe29b2); licenses of the libraries are in THIRD-PARTY-NOTICES.txt.

SHA256 of ORE-136.zip: 04aaa61d02d6a79632d79b3388d9f5b43a994502fd082e5e56dc0c2420b4410c
