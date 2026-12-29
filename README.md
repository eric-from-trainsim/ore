# ORE build 130

**ORE-130.zip** is the program, ready to run. The user guide is in **ORE-User-Guide.zip**. This is a beta: keep a copy of your route before you edit it.

New since build 129:
- Painted materials: eraser (key 7), and a square brush (key 8) whose sides follow the camera; Ctrl keeps a stroke straight.
- Train paths in the plan view: Remove point takes out every kind of point.
- The brush outline shows on tiles with painted materials too.

New in builds 127 to 129:
- Entries of forests.dat are in the object list, class "(forest)", and can be placed with a width, depth and number of trees.
- Shape viewer: Convert to PNG for .ace and .dds textures, transparency kept.
- Track follows terrain. Smooth angle keeps fixed track pieces. Ruling grade of 1 in 75, with a question before it is exceeded.
- Routes on shared drives: the first one to open a route edits, others open it read-only.
- Progress window for database checks and rebuilds, compass heading on the status bar.
- Routes open without a Sound or Trains folder. A crash while drawing was fixed.

**Install:** unzip into a new folder, not into the Open Rails folder, and run ORE.exe. It needs Windows 64-bit and the .NET 6 Desktop Runtime.
**Update:** close ORE, then unzip over the old folder. Your settings are in the UserData folder; leave it as it is.

The program is not signed, so Windows can show a warning at the first start.

License: GPL 3 or later. The source of this build is in the main branch, commit 0f5a6fb; licenses of the libraries are in THIRD-PARTY-NOTICES.txt.

SHA256 of ORE-130.zip: 263732ac828039d87888fc206b457f785efe51003bfebb859123cd17836cc630
