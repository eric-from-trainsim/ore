# ORE build 134

**ORE-134.zip** is the program, ready to run. The user guide is there as a PDF (**ORE-User-Guide.pdf**, also in the program's Reference folder), for e-readers (**ORE-User-Guide.epub**) and as text with pictures (**ORE-User-Guide.zip**). This is a beta: keep a copy of your route before you edit it.

New since build 133:
- Fixed: with many saved LIDAR heights ORE could take 10 GB of memory and more, and placed objects showed late. Heights are now read only when they are needed.
- Placed objects show before waiting terrain tiles, and the cars of a placed consist show one after another.
- Tile downloads in the United States no longer ask the Canadian heights service.
- The user guide comes with the program as a PDF.

New in build 133:
- USGS historical topo maps (United States, 1879 to 2006), by scale and year: View > USGS topo maps, and in the plan view. They lie above the OSM overlay as a layer of their own, with opacity and an offset for each sheet.
- The plan view can show the OpenStreetMap street map.
- The shapes of dynamic switches are stored with the route. Nothing is written outside the route, and switches from earlier builds are brought in when the route is opened and saved.
- Fixed: a tile of the OSM overlay could stay empty.

New in build 132:
- Objects with a .gltf or .glb shape can be selected with the mouse.

**Install:** unzip into a new folder, not into the Open Rails folder, and run ORE.exe. It needs Windows 64-bit and the .NET 6 Desktop Runtime.
**Update:** close ORE, then unzip over the old folder. Your settings are in the UserData folder; leave it as it is.

The program is not signed, so Windows can show a warning at the first start.

License: GPL 3 or later. The main branch has the source of build 134 (commit d9870b6); licenses of the libraries are in THIRD-PARTY-NOTICES.txt.

SHA256 of ORE-134.zip: a6119c225787c7556f6465015fd59fefc6e3e72200157dadcb68959c5f390288
