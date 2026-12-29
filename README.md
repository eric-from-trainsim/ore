# ORE build 133

**ORE-133.zip** is the program, ready to run. The user guide is in **ORE-User-Guide.zip**, and as an e-book for e-readers in **ORE-User-Guide.epub**. This is a beta: keep a copy of your route before you edit it.

New since build 132:
- USGS historical topo maps (United States, 1879 to 2006), by scale and year: View > USGS topo maps, and in the plan view. They lie above the OSM overlay as a layer of their own, with opacity and an offset for each sheet.
- The plan view can show the OpenStreetMap street map.
- The shapes of dynamic switches are stored with the route. Nothing is written outside the route, and switches from earlier builds are brought in when the route is opened and saved.
- Fixed: a tile of the OSM overlay could stay empty.

New in build 132:
- Objects with a .gltf or .glb shape can be selected with the mouse.

New in build 131:
- Spike paths take up to 20 more tracks on each side, with an even track spacing.
- Smooth curve and Straighten track change all tracks of a path together. They also take single tracks side by side and pieces with several tracks.
- Smooth angle, Set grade and Track follows terrain work on pieces with 2 to 9 tracks.

**Install:** unzip into a new folder, not into the Open Rails folder, and run ORE.exe. It needs Windows 64-bit and the .NET 6 Desktop Runtime.
**Update:** close ORE, then unzip over the old folder. Your settings are in the UserData folder; leave it as it is.

The program is not signed, so Windows can show a warning at the first start.

License: GPL 3 or later. The main branch has the source of build 131 (commit 48c5bb0); the source of builds 132 and 133 will follow there; licenses of the libraries are in THIRD-PARTY-NOTICES.txt.

SHA256 of ORE-133.zip: e5070f40109241ac591b5e06a2d8c308e389cb7cc912ccfff0aaeba258048fab
