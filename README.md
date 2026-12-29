# ORE build 135

**ORE-135.zip** is the program, ready to run. The user guide is there as a PDF (**ORE-User-Guide.pdf**, also in the program's Reference folder), for e-readers (**ORE-User-Guide.epub**) and as text with pictures (**ORE-User-Guide.zip**). This is a beta: keep a copy of your route before you edit it.

New since build 134:
- A line tool for painted materials (Terrain > Materials, key 9): click both ends, adjust with handles, then paint. Works with Solid, Airbrush and the eraser.
- Right-click > Hide object leaves objects out of the 3D view until the route is closed; View > Restore hidden objects brings them back. The route is not changed.

New in build 134:
- Fixed: with many saved LIDAR heights ORE could take 10 GB of memory and more, and placed objects showed late. Heights are now read only when they are needed.
- Placed objects show before waiting terrain tiles, and the cars of a placed consist show one after another.
- Tile downloads in the United States no longer ask the Canadian heights service.
- The user guide comes with the program as a PDF.

New in build 133:
- USGS historical topo maps (United States, 1879 to 2006), by scale and year: View > USGS topo maps, and in the plan view. They lie above the OSM overlay as a layer of their own, with opacity and an offset for each sheet.
- The plan view can show the OpenStreetMap street map.
- The shapes of dynamic switches are stored with the route. Nothing is written outside the route, and switches from earlier builds are brought in when the route is opened and saved.
- Fixed: a tile of the OSM overlay could stay empty.

**Install:** unzip into a new folder, not into the Open Rails folder, and run ORE.exe. It needs Windows 64-bit and the .NET 6 Desktop Runtime.
**Update:** close ORE, then unzip over the old folder. Your settings are in the UserData folder; leave it as it is.

The program is not signed, so Windows can show a warning at the first start.

License: GPL 3 or later. The main branch has the source of build 135 (commit 3960455); licenses of the libraries are in THIRD-PARTY-NOTICES.txt.

SHA256 of ORE-135.zip: 667e0d335d8ebbdc58e6fee897a10c9a0afd175a12eea80ed6402b8249fd5ecc
