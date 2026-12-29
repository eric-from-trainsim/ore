# ORE build 129

**ORE-129.zip** is the program, ready to run. The user guide is in **ORE-User-Guide.zip**. This is a beta: keep a copy of your route before you edit it.

New since build 126:
- Entries of forests.dat are in the object list, class "(forest)", and can be placed with a width, depth and number of trees.
- Shape viewer: Convert to PNG for .ace and .dds textures, transparency kept.
- Track follows terrain. Smooth angle keeps fixed track pieces. Ruling grade of 1 in 75, with a question before it is exceeded.
- Routes on shared drives: the first one to open a route edits, others open it read-only.
- Progress window for database checks and rebuilds, compass heading on the status bar.
- Routes open without a Sound or Trains folder. A crash while drawing was fixed.

**Install:** unzip into a new folder, not into the Open Rails folder, and run ORE.exe. It needs Windows 64-bit and the .NET 6 Desktop Runtime.
**Update:** close ORE, then unzip over the old folder. Your settings are in the UserData folder; leave it as it is.

The program is not signed, so Windows can show a warning at the first start.

License: GPL 3 or later. The source of this build is in the main branch, commit bc16e16; licenses of the libraries are in THIRD-PARTY-NOTICES.txt.

SHA256 of ORE-129.zip: 50bd257b7c10976a33da6c52152d1115063c857b49314e67a418a85d9c7c3b4f
