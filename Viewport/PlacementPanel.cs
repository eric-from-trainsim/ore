// ORE - Other Route Editor
// File: Viewport/PlacementPanel.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-17 22:33 UTC  Created (P2 object placement). The Object Placement panel, docked left or right inside the 3D window
//                         or floating (user preference, View > Object Placement and Settings > Placement dockSide):
//                           mode buttons  Select / Place (P) / Auto-place / Rotate (R), and the dock side
//                           Library tab   the route's .ref entries and the shapes in route SHAPES (and subfolders)
//                                         not in the .ref; search, class filter, placeable-only; a fixed
//                                         perspective thumbnail with the shape's size; Add to favorites; Add to .ref
//                           Place tab     stick target, rotation only, random rotation/offset, grid / angle snap,
//                                         place rotation, rotate around selection centre, Align commands
//                           Auto-place    range, step, one/two-point rotation, target, offsets and rotation,
//                                         Delete last placed
//                           bottom tabs   Recently used (library entries placed), Recently selected (objects picked,
//                                         from the old F6 panel), Favorites (kept in ORE-favorites.txt; since 2026-12-18 in ORE-route.ini)
//                         Typing in the panel does not move the camera (EditorLayout.KeyboardCaptured).
//   2026-12-18 00:33 UTC  User: the Dock selector and its label are gone; three small buttons at the panel's top right
//                         dock it left, dock it right or float it (also saved as Settings > General > Tool panel position).
//   2026-12-18 00:40 UTC  User: split in two panes that dock on their own (EditorLayout.DockHost): this control is the
//                         Object library (library list, thumbnail, Recently used / Recently selected / Favorites) and
//                         PlacementPane holds the mode buttons and the Place / Auto-place settings. The dock buttons
//                         moved to each pane's title strip. A click in Recently used, Favorites or Recently selected
//                         makes that entry (for an object: the library entry of its shape) the one to place.
//   2026-12-18 01:32 UTC  User: lists show the description (file name when none): Recently selected via Format, Recently used /
//                         Favorites via LibraryEntry.ToString. Thumbnails of track / Global shapes use their full path.
//   2026-12-18 01:33 UTC  User: library and placement are one pane again: library top, placement (modes + Place / Auto-place) middle,
//                         list tabs at the very bottom, with two remembered splitters. Thumbnail smaller (160 x 120).
//   2026-12-18 01:34 UTC  Random heading and random offset side by side with captions on top (user).
//   2026-12-18 02:01 UTC  User: class drop-down only had "(all classes)" (the library-loaded notice was lost before the panel had a
//                         handle): refilled whenever a new library appears. File column dropped; Name = description or file.
//   2026-12-18 02:09 UTC  Textured thumbnail (user): grey at once, textured after the entry stays chosen 2 s (ShapeThumbnailsTextured,
//                         JPG cache). ThumbnailsChanged() for View > Object thumbnails.
//   2026-12-18 05:20 UTC  Grid snap and Angle snap hidden (PlaceTool.ShowSnapOptions; user). Stick to "Snapable objects"
//                         stays (05:21, user: it comes from the shape's .sd ESD_Snapable).

//   2026-12-18 14:09 UTC  P3: Track tab (Snap to open ends, Match angle / grade of the joined section, Follow terrain, the attach
//                         end and what the track tool is doing). "Placeable now only" now includes track shapes.
//   2026-12-19 19:38 UTC  P4: Items tab (post span tick, how-to); a track item entry switches to it.
//   2026-12-22 18:51 UTC  Align buttons: With grade, Centre.
//   2026-12-23 11:34 UTC  T6 (user): lengths follow Settings > General > Use imperial units (Units, UnitBox).
//   2026-12-23 19:00 UTC  User: Select, Place and Rotate show the keys mapped now; Place many while Alt+P is on.
//   2026-12-23 22:57 UTC  The auto-placement and track boxes follow Settings while the route is open.
//   2026-12-24 22:47 UTC  User: in a low window the list tabs at the bottom give way, the library list always shows at least three rows
//                         (LibraryPaneHeights). Spike track and Spike road in the library start a spike path.
//   2026-12-27 13:48 UTC  User: no Class column in the library list (the class is in the tip of a row), the picture and its buttons to the right of the list.
//   2026-12-28 04:44 UTC  User: right-click > Show in the shape viewer, also a double-click on the picture.
//   2026-12-28 04:57 UTC  The right-click menu of the entries also opens in the big list.
//   2026-12-29 02:37 UTC  User: entries of forests.dat, class "(forest)": the tree picture beside the list, and a Forest tab with the size and number of trees.
//   2026-12-30 19:47 UTC  User: error in the search box of the object list. The number of rows is set by VirtualRows.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Orts.Viewer3D;
using ORE.Formats;

namespace ORE
{
    public sealed class PlacementPanel : UserControl
    {
        readonly Viewer Viewer;

        // Mode strip.
        readonly RadioButton SelectMode, PlaceMode, AutoMode, RotateMode;
        readonly Label TrackHelp, ItemHelp;
        readonly ToolStripMenuItem PlaceItem;
        /// <summary>Mode buttons and Place / Auto-place settings: the Placement pane (docks on its own).</summary>
        public Control PlacementPane { get; }
        readonly Label ModeLabel;

        // Library.
        readonly TextBox Search;
        readonly ComboBox ClassFilter;
        readonly CheckBox PlaceableOnly;
        readonly ListView LibraryList;
        readonly PictureBox Thumbnail;
        readonly Label EntryInfo;
        readonly Button FavoriteButton, AddToRefButton;
        List<LibraryEntry> Shown = new List<LibraryEntry>();

        // Place tab.
        readonly ComboBox StickBox;
        readonly CheckBox RotationOnlyBox, RefRandomBox, GridBox, AngleSnapBox, AroundCentreBox;
        readonly NumericUpDown RandomHeadingBox, RandomOffsetBox, HeadingBox;

        // Track tab (P3).
        readonly CheckBox TrackSnapBox, MatchGradeBox, FollowTerrainBox;
        readonly Label TrackStatusLabel;

        // Auto-place tab.
        readonly ComboBox RangeBox, TargetBox;
        readonly NumericUpDown StepBox, OffX, OffY, OffZ, RotX, RotY, RotZ;
        readonly CheckBox TwoPointBox;
        readonly Button DeleteLastButton;

        // Forest tab.
        readonly NumericUpDown ForestWidthBox, ForestDepthBox, ForestTreesBox;
        readonly Label ForestInfo;

        // Bottom lists.
        readonly ListBox RecentUsedList, RecentSelectedList, FavoritesList;
        readonly ContextMenuStrip EntryMenu;

        bool Filling;
        int LastSelectionVersion = -1;
        int LastListsShown = -1;
        readonly Timer Refresh;

        public EditorLayout.DockHost Host { get; private set; }

        public PlacementPanel(Viewer viewer)
        {
            Viewer = viewer;
            Font = new Font("Segoe UI", 9f);
            Padding = new Padding(2);

            // ---------------------------------------------------------- mode strip
            var modes = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Padding = new Padding(0, 2, 0, 0) };
            SelectMode = new RadioButton { Text = "Select", AutoSize = true, Checked = true, Appearance = Appearance.Button };
            PlaceMode = new RadioButton { Text = "Place", AutoSize = true, Appearance = Appearance.Button };
            AutoMode = new RadioButton { Text = "Auto-place", AutoSize = true, Appearance = Appearance.Button };
            RotateMode = new RadioButton { Text = "Rotate", AutoSize = true, Appearance = Appearance.Button };
            foreach (var r in new[] { SelectMode, PlaceMode, AutoMode, RotateMode })
            {
                r.CheckedChanged += (s, e) => { if (!Filling && ((RadioButton)s).Checked) SetMode(ModeOf((RadioButton)s)); };
                modes.Controls.Add(r);
            }
            var modeTips = new ToolTip();
            modeTips.SetToolTip(PlaceMode, "Place one, then the pointer selects again. The Place many key keeps the piece ready.");
            var header = new Panel { Dock = DockStyle.Top, Height = 32 };
            modes.Dock = DockStyle.Fill;
            header.Controls.Add(modes);
            ModeLabel = new Label { Dock = DockStyle.Top, AutoSize = false, Height = 34, ForeColor = Color.DarkGreen, Padding = new Padding(2, 2, 2, 0) };

            // ---------------------------------------------------------- library tab
            var library = new TabPage("Library");
            var filterRow = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 2, AutoSize = true };
            filterRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
            filterRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
            Search = new TextBox { Dock = DockStyle.Fill, PlaceholderText = "Search" };
            Search.TextChanged += (s, e) => FillLibrary();
            ClassFilter = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
            ClassFilter.SelectedIndexChanged += (s, e) => { if (!Filling) FillLibrary(); };
            PlaceableOnly = new CheckBox { Text = "Placeable now only", AutoSize = true, Checked = true };
            PlaceableOnly.CheckedChanged += (s, e) => FillLibrary();
            filterRow.Controls.Add(Search, 0, 0);
            filterRow.Controls.Add(ClassFilter, 1, 0);
            filterRow.Controls.Add(PlaceableOnly, 0, 1);
            filterRow.SetColumnSpan(PlaceableOnly, 2);

            LibraryList = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                HideSelection = false,
                MultiSelect = false,
                VirtualMode = true,
                HeaderStyle = ColumnHeaderStyle.None,   // one column needs no title
                ShowItemToolTips = true,
            };
            // Name = the .ref description, or the file name when it has none (user: no File column).
            LibraryList.Columns.Add("Name", 220);
            LibraryList.ClientSizeChanged += (s, e) => { var width = LibraryList.ClientSize.Width - 2; if (width > 20 && LibraryList.Columns[0].Width != width) LibraryList.Columns[0].Width = width; };
            LibraryList.RetrieveVirtualItem += (s, e) =>
            {
                var entry = e.ItemIndex >= 0 && e.ItemIndex < Shown.Count ? Shown[e.ItemIndex] : null;
                var item = new ListViewItem(entry == null ? "" : (PlaceTool.Lists.IsFavorite(entry.Key) ? "\u2605 " : "") + entry.DisplayName);
                if (entry != null) item.ToolTipText = entry.DisplayName + "\n" + entry.Class;
                if (entry != null && !entry.Placeable) item.ForeColor = SystemColors.GrayText;
                e.Item = item;
            };
            LibraryList.SelectedIndexChanged += (s, e) =>
            {
                var entry = SelectedLibraryEntry();
                if (entry != null) Choose(entry, false);
            };
            LibraryList.DoubleClick += (s, e) =>
            {
                var entry = SelectedLibraryEntry();
                if (entry != null) Choose(entry, true);
            };

            // Beside the list (user): the picture, what is known of the entry, and its buttons.
            var preview = new TableLayoutPanel { Dock = DockStyle.Right, ColumnCount = 1, RowCount = 4, Width = ShapeThumbnails.Width + 10, Padding = new Padding(4, 0, 0, 0) };
            preview.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            preview.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            preview.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            preview.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            preview.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Thumbnail = new PictureBox { Cursor = Cursors.Hand, Width = ShapeThumbnails.Width, Height = ShapeThumbnails.Height, Margin = new Padding(0, 0, 0, 2), BorderStyle = BorderStyle.FixedSingle, SizeMode = PictureBoxSizeMode.Zoom };
            Thumbnail.DoubleClick += (s, e) => ShowInViewer(PlaceTool.Entry);
            Thumbnail.Visible = EditorSettings.Current.GetBool("previewThumbnails", true);
            EntryInfo = new Label { AutoSize = false, Dock = DockStyle.Fill, AutoEllipsis = true, Margin = new Padding(0) };
            FavoriteButton = new Button { Text = "Add to favorites", Dock = DockStyle.Fill, Height = 26, AutoEllipsis = true, Margin = new Padding(0, 2, 0, 0), Enabled = false };
            FavoriteButton.Click += (s, e) => { var entry = PlaceTool.Entry; if (entry != null) PlaceTool.ToggleFavorite(entry); };
            AddToRefButton = new Button { Text = "Add to .ref...", Dock = DockStyle.Fill, Height = 26, AutoEllipsis = true, Margin = new Padding(0, 2, 0, 0), Enabled = false };
            AddToRefButton.Click += (s, e) => AddToRef();
            preview.Controls.Add(Thumbnail, 0, 0);
            preview.Controls.Add(EntryInfo, 0, 1);
            preview.Controls.Add(FavoriteButton, 0, 2);
            preview.Controls.Add(AddToRefButton, 0, 3);
            // In a narrow pane the list keeps its room and the picture gets smaller.
            void FitPreview(int all)
            {
                var width = Math.Max(90, Math.Min(ShapeThumbnails.Width, all - 180));
                if (Thumbnail.Width == width) return;
                Thumbnail.Size = new Size(width, width * ShapeThumbnails.Height / ShapeThumbnails.Width);
                preview.Width = width + preview.Padding.Horizontal;
            }

            library.Controls.Add(LibraryList);
            library.Controls.Add(preview);
            library.Controls.Add(filterRow);

            // ---------------------------------------------------------- place tab
            var place = new TabPage("Place");
            var placeGrid = NewGrid();
            StickBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
            StickBox.Items.AddRange(new object[] { "Off", "Track", "Road", "Track and road", "Snapable objects" });
            StickBox.SelectedIndex = 0;
            StickBox.SelectedIndexChanged += (s, e) => { if (!Filling) PlaceTool.Stick = (StickTarget)StickBox.SelectedIndex; };
            RotationOnlyBox = new CheckBox { Text = "Rotation only (keep the pointer position)", AutoSize = true };
            RotationOnlyBox.CheckedChanged += (s, e) => PlaceTool.StickRotationOnly = RotationOnlyBox.Checked;
            RefRandomBox = new CheckBox { Text = "Random rotation / offset from the .ref", AutoSize = true, Checked = true };
            RefRandomBox.CheckedChanged += (s, e) => PlaceTool.UseRefRandom = RefRandomBox.Checked;
            RandomHeadingBox = Number(0, 180, 0, 0);
            RandomHeadingBox.ValueChanged += (s, e) => PlaceTool.RandomHeading = (float)RandomHeadingBox.Value;
            RandomOffsetBox = Length(0, 50, 1, 0);
            RandomOffsetBox.ValueChanged += (s, e) => PlaceTool.RandomOffset = (float)RandomOffsetBox.Value;
            GridBox = new CheckBox { Text = "Grid snap", AutoSize = true };
            GridBox.CheckedChanged += (s, e) => { PlaceTool.Grid = GridBox.Checked; UpdateModeLabel(); };
            AngleSnapBox = new CheckBox { Text = "Angle snap", AutoSize = true };
            AngleSnapBox.CheckedChanged += (s, e) => PlaceTool.AngleSnap = AngleSnapBox.Checked;
            AroundCentreBox = new CheckBox { Text = "Rotate around the selection's centre", AutoSize = true };
            AroundCentreBox.CheckedChanged += (s, e) => PlaceTool.RotateAroundCentre = AroundCentreBox.Checked;
            HeadingBox = Number(0, 359.9m, 1, 0);
            HeadingBox.ValueChanged += (s, e) => { if (!Filling) PlaceTool.HeadingDeg = (float)HeadingBox.Value; };
            var resetHeading = new Button { Text = "Reset", AutoSize = true };
            resetHeading.Click += (s, e) => { PlaceTool.HeadingDeg = 0; HeadingBox.Value = 0; };
            var headingRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            headingRow.Controls.Add(HeadingBox);
            headingRow.Controls.Add(resetHeading);

            AddRow(placeGrid, "Stick to", StickBox);
            AddRow(placeGrid, "", RotationOnlyBox);
            AddRow(placeGrid, "Place rotation (deg)", headingRow);
            AddRow(placeGrid, "", RefRandomBox);
            // Random heading and offset side by side, each with its caption on top (user).
            var randomRow = new TableLayoutPanel { ColumnCount = 2, RowCount = 2, AutoSize = true, Margin = Padding.Empty };
            randomRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            randomRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            randomRow.Controls.Add(new Label { Text = "heading +/- (deg)", AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(0, 2, 6, 0) }, 0, 0);
            randomRow.Controls.Add(UnitBox.Follow(new Label { Text = "offset +/- (m)", AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(0, 2, 0, 0) }), 1, 0);
            RandomHeadingBox.Width = 70;
            RandomOffsetBox.Width = 70;
            RandomHeadingBox.Margin = new Padding(0, 0, 6, 0);
            RandomOffsetBox.Margin = Padding.Empty;
            randomRow.Controls.Add(RandomHeadingBox, 0, 1);
            randomRow.Controls.Add(RandomOffsetBox, 1, 1);
            AddRow(placeGrid, "Random", randomRow);
            if (PlaceTool.ShowSnapOptions)
            {
                AddRow(placeGrid, "", GridBox);
                AddRow(placeGrid, "", AngleSnapBox);
            }
            AddRow(placeGrid, "", AroundCentreBox);
            var alignRow = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = Padding.Empty, MaximumSize = new Size(260, 0) };
            foreach (var (text, kind, tip) in new[]
            {
                ("Height", ObjectSelection.AlignKind.Height, "Put each selected object back on the ground (keeps its rotation)"),
                ("Normal", ObjectSelection.AlignKind.Normal, "Tilt each selected object to the terrain slope under it (keeps its heading)"),
                ("Reset rotation", ObjectSelection.AlignKind.ResetRotation, "Pitch and roll back to zero (keeps the heading)"),
                ("To track", ObjectSelection.AlignKind.ToTrack, "Turn each selected object to the nearest track or road heading, level"),
                ("With grade", ObjectSelection.AlignKind.ToTrackGrade, "As To track, and tilt it to the track's or road's grade"),
                ("Centre", ObjectSelection.AlignKind.CentreOnTrack, "Move each selected object sideways onto the centre line of the nearest track or road; its height stays"),
            })
            {
                var button = new Button { Text = text, AutoSize = true };
                new ToolTip().SetToolTip(button, tip);
                var k = kind;
                button.Click += (s, e) =>
                {
                    var n = Viewer.EditorSelection?.Align(k) ?? 0;
                    if (n == 0) Viewer.Simulator.Confirmer?.Message(Orts.Simulation.ConfirmLevel.Information, "Align: select objects first (not track pieces in the TDB)");
                    EditorLayout.TakeFocusBack();
                };
                alignRow.Controls.Add(button);
            }
            AddRow(placeGrid, "Align selection", alignRow);
            place.Controls.Add(placeGrid);

            // ---------------------------------------------------------- auto-place tab
            var auto = new TabPage("Auto-place");
            var autoGrid = NewGrid();
            RangeBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
            RangeBox.Items.AddRange(new object[] { "Whole node", "Forward from click", "Back from click" });
            RangeBox.SelectedIndex = 1;
            RangeBox.SelectedIndexChanged += (s, e) => PlaceTool.AutoRange = RangeBox.SelectedIndex;
            StepBox = Length(0.5m, 1000, 1, 50);
            StepBox.ValueChanged += (s, e) => PlaceTool.AutoStep = (float)StepBox.Value;
            TwoPointBox = new CheckBox { Text = "Two-point rotation (aim at the next point)", AutoSize = true, Checked = true };
            TwoPointBox.CheckedChanged += (s, e) => PlaceTool.AutoTwoPoint = TwoPointBox.Checked;
            TargetBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
            TargetBox.Items.AddRange(new object[] { "Tracks", "Roads", "Tracks and roads" });
            TargetBox.SelectedIndex = 0;
            TargetBox.SelectedIndexChanged += (s, e) => PlaceTool.AutoTarget = TargetBox.SelectedIndex;
            OffX = Length(-500, 500, 2, 0); OffY = Length(-100, 100, 2, 0); OffZ = Length(-500, 500, 2, 0);
            RotX = Number(-180, 180, 1, 0); RotY = Number(-180, 180, 1, 0); RotZ = Number(-180, 180, 1, 0);
            foreach (var box in new[] { OffX, OffY, OffZ })
                box.ValueChanged += (s, e) => PlaceTool.AutoOffset = new Microsoft.Xna.Framework.Vector3((float)OffX.Value, (float)OffY.Value, (float)OffZ.Value);
            foreach (var box in new[] { RotX, RotY, RotZ })
                box.ValueChanged += (s, e) => PlaceTool.AutoRotation = new Microsoft.Xna.Framework.Vector3((float)RotX.Value, (float)RotY.Value, (float)RotZ.Value);
            DeleteLastButton = new Button { Text = "Delete last placed", AutoSize = true };
            DeleteLastButton.Click += (s, e) =>
            {
                var n = Viewer.EditorSelection?.DeleteLastPlaced() ?? 0;
                Viewer.Simulator.Confirmer?.Message(Orts.Simulation.ConfirmLevel.Information, n > 0 ? "Deleted the last " + n + " auto-placed objects" : "Nothing auto-placed to delete");
                EditorLayout.TakeFocusBack();
            };
            AddRow(autoGrid, "Range", RangeBox);
            AddRow(autoGrid, "Step (m)", StepBox);
            AddRow(autoGrid, "", TwoPointBox);
            AddRow(autoGrid, "Target", TargetBox);
            AddRow(autoGrid, "Offset sideways X (m)", OffX);
            AddRow(autoGrid, "Offset up Y (m)", OffY);
            AddRow(autoGrid, "Offset along Z (m)", OffZ);
            AddRow(autoGrid, "Extra rotation X / pitch", RotX);
            AddRow(autoGrid, "Extra rotation Y / heading", RotY);
            AddRow(autoGrid, "Extra rotation Z / roll", RotZ);
            AddRow(autoGrid, "", DeleteLastButton);
            AddRow(autoGrid, "", new Label { Text = "Forward and back runs carry on across junctions: main route when the switch shape names one, otherwise the straightest branch.", AutoSize = true, MaximumSize = new Size(250, 0) });
            auto.Controls.Add(autoGrid);

            // ---------------------------------------------------------- track tab (P3)
            var track = new TabPage("Track");
            var trackGrid = NewGrid();
            TrackSnapBox = new CheckBox { Text = "Snap to open ends (posts)", AutoSize = true, Checked = PlaceTool.TrackSnapOn };
            // User: on by default for track; unticked stays off for this editing session (not saved).
            TrackSnapBox.CheckedChanged += (s, e) => { if (!Filling) PlaceTool.TrackSnapOn = TrackSnapBox.Checked; };
            MatchGradeBox = new CheckBox { Text = "Match angle / grade of the joined section", AutoSize = true, Checked = PlaceTool.MatchGrade };
            MatchGradeBox.CheckedChanged += (s, e) => { if (!Filling) PlaceTool.MatchGrade = MatchGradeBox.Checked; };
            FollowTerrainBox = new CheckBox { Text = "Follow terrain (grade change capped, Settings > Track)", AutoSize = true, Checked = PlaceTool.FollowTerrain };
            FollowTerrainBox.CheckedChanged += (s, e) => { if (!Filling) PlaceTool.FollowTerrain = FollowTerrainBox.Checked; };
            TrackStatusLabel = new Label { AutoSize = true, MaximumSize = new Size(260, 0), ForeColor = Color.DarkGreen };
            AddRow(trackGrid, "", TrackSnapBox);
            AddRow(trackGrid, "", MatchGradeBox);
            AddRow(trackGrid, "", FollowTerrainBox);
            AddRow(trackGrid, "", TrackHelp = new Label { AutoSize = true, MaximumSize = new Size(260, 0), ForeColor = SystemColors.GrayText });
            AddRow(trackGrid, "", TrackStatusLabel);
            track.Controls.Add(trackGrid);

            // ---------------------------------------------------------- items tab (P4)
            var items = new TabPage("Items");
            var itemsGrid = NewGrid();
            var spanBox = new CheckBox { Text = "Speed / mile posts also on tracks alongside (post span, Settings > Items)", AutoSize = true, MaximumSize = new Size(260, 0), Checked = Orts.Viewer3D.ObjectSelection.PostSpanTicked };
            spanBox.CheckedChanged += (s, e) => Orts.Viewer3D.ObjectSelection.PostSpanTicked = spanBox.Checked;
            AddRow(itemsGrid, "", spanBox);
            AddRow(itemsGrid, "", ItemHelp = new Label { AutoSize = true, MaximumSize = new Size(260, 0), ForeColor = SystemColors.GrayText });
            items.Controls.Add(itemsGrid);

            // ---------------------------------------------------------- forest tab
            var forest = new TabPage("Forest");
            var forestGrid = NewGrid();
            ForestWidthBox = Length(1, 2000, 1, (decimal)PlaceTool.ForestWidth);
            ForestDepthBox = Length(1, 2000, 1, (decimal)PlaceTool.ForestDepth);
            ForestTreesBox = Number(1, 10000, 0, PlaceTool.ForestTrees);
            ForestInfo = new Label { AutoSize = true, MaximumSize = new Size(260, 0), ForeColor = SystemColors.GrayText };
            foreach (var box in new[] { ForestWidthBox, ForestDepthBox, ForestTreesBox })
                box.ValueChanged += (s, e) => { if (!Filling) PlaceTool.SetForest((float)ForestWidthBox.Value, (float)ForestDepthBox.Value, (int)ForestTreesBox.Value); ShowForest(); };
            AddRow(forestGrid, "Width (m)", ForestWidthBox);
            AddRow(forestGrid, "Depth (m)", ForestDepthBox);
            AddRow(forestGrid, "Trees", ForestTreesBox);
            AddRow(forestGrid, "", ForestInfo);
            forest.Controls.Add(forestGrid);

            var placeTabs = new TabControl { Dock = DockStyle.Fill };
            placeTabs.TabPages.AddRange(new[] { place, track, items, forest, auto });
            PlaceTool.Changed += () => BeginInvokeSafe(() =>
            {
                if (PlaceTool.Entry?.IsTrackShape == true && placeTabs.SelectedTab == place) placeTabs.SelectedTab = track;
                else if (Orts.Viewer3D.TrackItemLibrary.KindOf(PlaceTool.Entry) != Orts.Viewer3D.ItemKind.None && placeTabs.SelectedTab == place) placeTabs.SelectedTab = items;
                else if (PlaceTool.IsForest(PlaceTool.Entry) && PlaceTool.Entry != ForestShown && placeTabs.SelectedTab != auto) placeTabs.SelectedTab = forest;
                ForestShown = PlaceTool.IsForest(PlaceTool.Entry) ? PlaceTool.Entry : null;
            });
            var placementPane = new Panel { Dock = DockStyle.Fill, Font = Font };
            placementPane.Controls.Add(placeTabs);
            placementPane.Controls.Add(ModeLabel);
            placementPane.Controls.Add(header);
            PlacementPane = placementPane;
            var libraryArea = new Panel { Dock = DockStyle.Fill };
            foreach (var c in library.Controls.Cast<Control>().ToList())
                libraryArea.Controls.Add(c);

            // ---------------------------------------------------------- bottom tabs
            EntryMenu = new ContextMenuStrip();
            var favItem = new ToolStripMenuItem("Add to favorites");
            PlaceItem = new ToolStripMenuItem("Place");
            EntryMenu.Items.Add(PlaceItem);
            EntryMenu.Items.Add(favItem);
            var viewItem = new ToolStripMenuItem("Show in the shape viewer");
            EntryMenu.Items.Add(viewItem);
            viewItem.Click += (s, e) => ShowInViewer(MenuEntry());
            EntryMenu.Opening += (s, e) =>
            {
                var entry = MenuEntry();
                if (entry == null) { e.Cancel = true; return; }
                favItem.Text = PlaceTool.Lists.IsFavorite(entry.Key) ? "Remove from favorites" : "Add to favorites";
                PlaceItem.Enabled = entry.Placeable;
                viewItem.Enabled = ShapeOf(entry) != null;
            };
            favItem.Click += (s, e) => { var entry = MenuEntry(); if (entry != null) PlaceTool.ToggleFavorite(entry); };
            PlaceItem.Click += (s, e) => { var entry = MenuEntry(); if (entry != null) Choose(entry, true); };

            LibraryList.ContextMenuStrip = EntryMenu;
            RecentUsedList = EntryList();
            FavoritesList = EntryList();
            RecentSelectedList = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, Font = new Font("Consolas", 9f) };
            // Description from the library when the object's shape is in it, else the file name (user).
            RecentSelectedList.FormattingEnabled = true;
            RecentSelectedList.Format += (s, e) =>
            {
                if (e.ListItem is EditorObject o && o.Source != null)
                {
                    var known = PlaceTool.EntryFor(o.Source);
                    var name = known != null ? known.DisplayName : System.IO.Path.GetFileNameWithoutExtension((o.Source as Orts.Formats.Msts.ForestObj)?.TreeTexture ?? o.Source.FileName ?? "");
                    e.Value = (o.Edited ? "*" : "") + (name.Length > 0 ? name : o.Kind) + "  (" + o.Kind + " " + o.Source.UID + ")";
                }
            };
            RecentSelectedList.Click += (s, e) =>
            {
                if (!Filling && RecentSelectedList.SelectedItem is EditorObject obj)
                {
                    // User: the object's shape becomes the one to place (until another is chosen).
                    var entry = PlaceTool.EntryFor(obj.Source);
                    if (entry != null && entry.Placeable)
                        Choose(entry, false);
                    else
                        Viewer.Simulator.Confirmer?.Message(Orts.Simulation.ConfirmLevel.Information,
                            (obj.Source.FileName ?? "This object") + " is not in the route's library (.ref or SHAPES), so it can't be placed from here");
                }
            };
            RecentSelectedList.DoubleClick += (s, e) =>
            {
                if (RecentSelectedList.SelectedItem is EditorObject obj)
                    Viewer.EditorSelection?.SelectOnly(obj);
                if (RecentSelectedList.SelectedItem is EditorObject at && at.Source.Position != null)
                    Viewer.EditorCamera?.LookAt(new ORTS.Common.WorldLocation(at.TileX, at.TileZ, at.Source.Position.X, at.Source.Position.Y, at.Source.Position.Z));
            };
            var objectMenu = new ContextMenuStrip();
            var objectFav = new ToolStripMenuItem("Add to favorites");
            objectMenu.Items.Add(objectFav);
            objectMenu.Opening += (s, e) =>
            {
                var entry = (RecentSelectedList.SelectedItem as EditorObject) is EditorObject o ? PlaceTool.EntryFor(o.Source) : null;
                if (entry == null) { e.Cancel = true; return; }
                objectFav.Text = PlaceTool.Lists.IsFavorite(entry.Key) ? "Remove from favorites" : "Add to favorites";
                objectFav.Tag = entry;
            };
            objectFav.Click += (s, e) => { if (objectFav.Tag is LibraryEntry entry) PlaceTool.ToggleFavorite(entry); };
            RecentSelectedList.ContextMenuStrip = objectMenu;

            var bottomTabs = new TabControl { Dock = DockStyle.Fill };
            var usedPage = new TabPage("Recently used");
            usedPage.Controls.Add(RecentUsedList);
            var selectedPage = new TabPage("Recently selected");
            selectedPage.Controls.Add(RecentSelectedList);
            var favoritesPage = new TabPage("Favorites");
            favoritesPage.Controls.Add(FavoritesList);
            bottomTabs.TabPages.AddRange(new[] { usedPage, selectedPage, favoritesPage });

            // One pane, three parts (user): library at the top, placement in the middle, list tabs at the very bottom.
            // Two bars; the shares set with them are remembered (ORE.ini [ViewportWindow] LibrarySplitTop / LibrarySplitBottom / LibrarySplitTotal).
            // User: in a low window the list tabs give way first, and the library list always shows a few rows (LibraryPaneHeights).
            var inner = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = 5, Panel1MinSize = 0, Panel2MinSize = 0 };
            inner.Panel1.Controls.Add(libraryArea);
            inner.Panel2.Controls.Add(placementPane);
            var outer = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = 5, Panel1MinSize = 0, Panel2MinSize = 0 };
            outer.Panel1.Controls.Add(inner);
            outer.Panel2.Controls.Add(bottomTabs);
            double wantLibrary = 0.45, wantPlacement = 0.33;
            var placed = false;
            var arranging = false;
            void Arrange()
            {
                if (arranging || outer.Height < 60) return;
                arranging = true;
                try
                {
                    if (!placed)
                    {
                        // The bars where they were. Saves from before had no total: then the lists had about 22 percent.
                        placed = true;
                        if (ViewportWindowSettings.ReadInt("LibrarySplitTop") is int top && ViewportWindowSettings.ReadInt("LibrarySplitBottom") is int bottom && top > 0 && bottom > top)
                        {
                            var all = Math.Max(bottom + 1, ViewportWindowSettings.ReadInt("LibrarySplitTotal") ?? Math.Max(outer.Height, bottom * 100 / 78));
                            wantLibrary = top / (double)all;
                            wantPlacement = (bottom - top) / (double)all;
                        }
                    }
                    var row = LibraryList.Font.Height + 4;
                    var list = 4 * row + 6;
                    var rows = filterRow.Height + list;
                    FitPreview(outer.Width);
                    // What the column beside the list needs more than four entries: the picture, two lines and the buttons.
                    var beside = Math.Max(0, (Thumbnail.Visible ? Thumbnail.Height + 2 : 0) + 2 * row + 58 - list);
                    var share = LibraryPaneHeights.Share(outer.Height - outer.SplitterWidth - inner.SplitterWidth, wantLibrary, wantPlacement, rows, beside, header.Height + ModeLabel.Height + 90);
                    preview.Visible = share.Preview;
                    outer.Panel2Collapsed = share.Lists == 0;
                    if (share.Lists > 0) outer.SplitterDistance = Math.Min(outer.Height - outer.SplitterWidth, share.Library + inner.SplitterWidth + share.Placement);
                    inner.SplitterDistance = Math.Max(0, Math.Min(inner.Height - inner.SplitterWidth, share.Library));
                }
                catch (InvalidOperationException) { }   // a size in between while the pane is being docked
                finally { arranging = false; }
            }
            // The bars also move by themselves when the pane changes size: only a drag by the user sets new shares.
            var dragged = false;
            void Dragged()
            {
                if (!dragged || arranging) return;
                dragged = false;
                double all = Math.Max(1, outer.Height - outer.SplitterWidth - inner.SplitterWidth);
                double library = inner.SplitterDistance, placement = Math.Max(0, inner.Height - inner.SplitterWidth - inner.SplitterDistance);
                // Hidden list tabs keep their share for when there is room again.
                var forBoth = outer.Panel2Collapsed ? (wantLibrary + wantPlacement) / Math.Max(1, library + placement) : 1 / all;
                wantLibrary = library * forBoth;
                wantPlacement = placement * forBoth;
                ViewportWindowSettings.WriteInt("LibrarySplitTop", (int)Math.Round(wantLibrary * all));
                ViewportWindowSettings.WriteInt("LibrarySplitBottom", (int)Math.Round((wantLibrary + wantPlacement) * all));
                ViewportWindowSettings.WriteInt("LibrarySplitTotal", (int)all);
                Arrange();
            }
            foreach (var bar in new[] { outer, inner })
            {
                bar.SplitterMoving += (s, e) => dragged = true;
                bar.SplitterMoved += (s, e) => Dragged();
            }
            outer.SizeChanged += (s, e) => Arrange();

            Controls.Add(outer);

            PlaceTool.Changed += OnToolChanged;
            EditorKeys.Follow(this, ShowKeys);
            Refresh = new Timer { Interval = 300 };
            Refresh.Tick += (s, e) => RefreshLists();
            Refresh.Start();
            Disposed += (s, e) => { PlaceTool.Changed -= OnToolChanged; Refresh.Stop(); };

            Filling = true;
            TwoPointBox.Checked = PlaceTool.AutoTwoPoint;
            TargetBox.SelectedIndex = Math.Max(0, Math.Min(2, PlaceTool.AutoTarget));
            StepBox.Value = (decimal)Math.Max(0.5f, Math.Min(1000f, PlaceTool.AutoStep));
            RotationOnlyBox.Checked = PlaceTool.StickRotationOnly;
            Filling = false;
            FillClasses();
            FillLibrary();
            UpdateModeLabel();
        }

        public void SetHost(EditorLayout.DockHost host)
        {
            Host = host;
        }

        // ------------------------------------------------------------------ helpers

        static TableLayoutPanel NewGrid()
        {
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoScroll = true, Padding = new Padding(4) };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            return grid;
        }

        static void AddRow(TableLayoutPanel grid, string label, Control control)
        {
            var row = grid.RowCount++;
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            if (label.Length > 0)
                grid.Controls.Add(UnitBox.Follow(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 4, 4, 0) }), 0, row);
            grid.Controls.Add(control, label.Length > 0 ? 1 : 0, row);
            if (label.Length == 0) grid.SetColumnSpan(control, 2);
        }

        static NumericUpDown Number(decimal min, decimal max, int decimals, decimal value) => Fill(new NumericUpDown(), min, max, decimals, value);

        /// <summary>Metres inside, feet on screen when chosen.</summary>
        static NumericUpDown Length(decimal min, decimal max, int decimals, decimal value) => Fill(new UnitBox(), min, max, decimals, value);

        static NumericUpDown Fill(NumericUpDown box, decimal min, decimal max, int decimals, decimal value)
        {
            box.Minimum = min;
            box.Maximum = max;
            box.DecimalPlaces = decimals;
            box.Increment = decimals == 0 ? 1 : decimals == 1 ? 0.5m : 0.1m;
            box.Value = value;
            box.Width = 80;
            return box;
        }

        ListBox EntryList()
        {
            var list = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
            list.Click += (s, e) => { if (!Filling && list.SelectedItem is LibraryEntry entry) Choose(entry, false); };
            list.DoubleClick += (s, e) => { if (list.SelectedItem is LibraryEntry entry) Choose(entry, true); };
            list.MouseDown += (s, e) =>
            {
                if (e.Button != MouseButtons.Right) return;
                var index = list.IndexFromPoint(e.Location);
                if (index >= 0) list.SelectedIndex = index;
            };
            list.ContextMenuStrip = EntryMenu;
            return list;
        }

        LibraryEntry MenuEntry()
        {
            var source = EntryMenu.SourceControl;
            if (source == LibraryList) return SelectedLibraryEntry();
            return (source as ListBox)?.SelectedItem as LibraryEntry;
        }

        LibraryEntry SelectedLibraryEntry()
        {
            if (LibraryList.SelectedIndices.Count == 0) return null;
            var index = LibraryList.SelectedIndices[0];
            return index >= 0 && index < Shown.Count ? Shown[index] : null;
        }

        ToolMode ModeOf(RadioButton r) => r == PlaceMode ? ToolMode.Place : r == AutoMode ? ToolMode.AutoPlace : r == RotateMode ? ToolMode.RotateDrag : ToolMode.Select;

        void SetMode(ToolMode mode)
        {
            if ((mode == ToolMode.Place || mode == ToolMode.AutoPlace) && (PlaceTool.Entry == null || !PlaceTool.Entry.Placeable))
                Viewer.Simulator.Confirmer?.Message(Orts.Simulation.ConfirmLevel.Information, "Choose a library entry to place first");
            if (mode == ToolMode.Place && Viewer.EditorSelection?.StartSpikeEntry() == true) return;
            PlaceTool.Repeat = false;
            PlaceTool.Mode = mode;
            PlaceTool.NotifyChanged();
            EditorLayout.TakeFocusBack();
        }

        /// <summary>Make an entry the one to place; startPlacing also switches to Place mode (double-click).</summary>
        void Choose(LibraryEntry entry, bool startPlacing)
        {
            if (PlaceTool.Entry != entry) PlaceTool.Entry = entry;
            ShowEntry(entry);
            // Spike track and Spike road start a spike path: there is nothing to put under the pointer.
            if (entry.IsSpike && (startPlacing || PlaceTool.Mode == ToolMode.Place))
            {
                Viewer.EditorSelection?.StartSpikeEntry();
                EditorLayout.TakeFocusBack();
                return;
            }
            if (startPlacing && entry.Placeable)
            {
                if (PlaceTool.Mode != ToolMode.Place) PlaceTool.Repeat = false;
                PlaceTool.Mode = PlaceTool.Mode == ToolMode.AutoPlace ? ToolMode.AutoPlace : ToolMode.Place;
                PlaceTool.NotifyChanged();
                EditorLayout.TakeFocusBack();
            }
        }

        void ShowEntry(LibraryEntry entry)
        {
            FavoriteButton.Enabled = entry != null;
            FavoriteButton.Text = entry != null && PlaceTool.Lists.IsFavorite(entry.Key) ? "Remove from favorites" : "Add to favorites";
            AddToRefButton.Enabled = entry != null && entry.Browsed && entry.Filenames.Count > 0;
            if (entry == null)
            {
                EntryInfo.Text = "";
                Thumbnail.Image = null;
                return;
            }
            var lines = new List<string> { entry.Kind + (entry.Placeable ? "" : " (not placeable in P2)"), entry.Filename };
            if (entry.Filenames.Count > 1) lines.Add(entry.Filenames.Count + " files, " + (entry.SelectionMethod.Length > 0 ? entry.SelectionMethod : "first used"));
            if (entry.IsSpike) lines = new List<string> { entry.DisplayName, "Place starts a spike path; its settings are in the Spike path pane" };
            if (entry.Shadow.Length > 0) lines.Add("Shadow " + entry.Shadow);
            var shapePath = ShapePathOf(entry);
            if (shapePath == null)
            {
                Thumbnail.Image = null;
                if (PlaceTool.IsForest(entry))
                {
                    if (entry.Extra.TryGetValue("TreeSize", out var tree) && tree.Split(' ') is string[] p && p.Length == 2)
                        lines.Add("Tree " + string.Join(" x ", p.Select(v => double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var m) ? Units.Length(m, 1) : v)));
                    if (entry.Extra.TryGetValue("ScaleRange", out var scale)) lines.Add("Scale " + scale.Replace(" ", " to "));
                    var on = EditorSettings.Current.GetBool("previewThumbnails", true);
                    if (ForestTypes.PictureFile(Viewer.Simulator.RoutePath, entry.Filename) == null) lines.Add("The picture is missing in TEXTURES");
                    else if (on && (Thumbnail.Image = PictureOfTree(entry)) == null) lines.Add("The picture can't be read");
                }
                EntryInfo.Text = string.Join("\n", lines);
                return;
            }
            if (ShapeThumbnails.TryGet(shapePath, out var image, out var size, () => BeginInvokeSafe(() => { if (PlaceTool.Entry == entry) ShowEntry(entry); })))
            {
                // Textured picture when there is one (memory or disk cache); otherwise grey now and textured once the
                // same entry has stayed chosen for 2 seconds (user).
                if (ShapeThumbnails.TryGetTextured(shapePath, out var textured))
                    Thumbnail.Image = textured;
                else
                {
                    Thumbnail.Image = image;
                    if (!ShapeThumbnails.TexturedFailed(shapePath))
                    {
                        TexturedEntry = entry;
                        TexturedShape = shapePath;
                        TexturedTimer.Stop();
                        TexturedTimer.Start();
                    }
                }
                lines.Add(size);
            }
            else
            {
                Thumbnail.Image = null;
                lines.Add("drawing picture...");
            }
            EntryInfo.Text = string.Join("\n", lines);
        }

        /// <summary>The forest entry the Forest tab came up for: another tab chosen by the user stays.</summary>
        LibraryEntry ForestShown;

        void ShowForest()
        {
            var perHectare = ForestTreesBox.Value * 10000 / (ForestWidthBox.Value * ForestDepthBox.Value);
            ForestInfo.Text = "About " + perHectare.ToString("N0") + " trees per hectare. Choose an entry in \"" + ReferenceLibrary.ForestClass + "\" and use Place" + EditorKeys.Hint("PlaceToggle")
                + ". The placed forest is selected: drag its poles to move, stretch or turn it; F2 changes the trees.";
        }

        string TreeFile;
        Bitmap TreePicture;

        /// <summary>The tree picture of a forest entry on the grey of the shape pictures; null = no such file, or not readable.</summary>
        Bitmap PictureOfTree(LibraryEntry entry)
        {
            var file = ForestTypes.PictureFile(Viewer.Simulator.RoutePath, entry.Filename);
            if (file == null) return null;
            if (file == TreeFile) return TreePicture;
            TreeFile = file; TreePicture = null;
            try
            {
                var image = ORE.Imagery.TextureReader.Read(file, true);
                var bits = new int[image.Width * image.Height];
                for (int i = 0, o = 0; i < bits.Length; i++, o += 4) bits[i] = image.Data[o + 3] << 24 | image.Data[o] << 16 | image.Data[o + 1] << 8 | image.Data[o + 2];
                using (var tree = new Bitmap(image.Width, image.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                {
                    var data = tree.LockBits(new Rectangle(0, 0, image.Width, image.Height), System.Drawing.Imaging.ImageLockMode.WriteOnly, tree.PixelFormat);
                    System.Runtime.InteropServices.Marshal.Copy(bits, 0, data.Scan0, bits.Length);
                    tree.UnlockBits(data);
                    // In the proportions the tree has in the route.
                    float w = image.Width, h = image.Height;
                    if (entry.Extra.TryGetValue("TreeSize", out var size) && size.Split(' ') is string[] p && p.Length == 2
                        && float.TryParse(p[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var tw)
                        && float.TryParse(p[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var th) && tw > 0 && th > 0) { w = tw; h = th; }
                    var scale = Math.Min(ShapeThumbnails.Width / w, ShapeThumbnails.Height / h);
                    TreePicture = new Bitmap(ShapeThumbnails.Width, ShapeThumbnails.Height);
                    using (var g = Graphics.FromImage(TreePicture))
                    {
                        g.Clear(Color.FromArgb(200, 200, 200));
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        g.DrawImage(tree, new RectangleF((ShapeThumbnails.Width - w * scale) / 2, ShapeThumbnails.Height - h * scale, w * scale, h * scale));
                    }
                }
            }
            catch (Exception error) { System.Diagnostics.Trace.TraceWarning("ORE library: {0}: {1}", file, error.Message); }
            return TreePicture;
        }

        LibraryEntry TexturedEntry;
        string TexturedShape;
        Timer texturedTimer;
        Timer TexturedTimer
        {
            get
            {
                if (texturedTimer == null)
                {
                    texturedTimer = new Timer { Interval = 2000 };
                    texturedTimer.Tick += (s, e) =>
                    {
                        texturedTimer.Stop();
                        var entry = TexturedEntry;
                        if (entry == null || PlaceTool.Entry != entry || TexturedShape == null) return;
                        ShapeThumbnails.RequestTextured(TexturedShape, Viewer.Simulator.RoutePath,
                            () => BeginInvokeSafe(() => { if (PlaceTool.Entry == entry) ShowEntry(entry); }));
                    };
                }
                return texturedTimer;
            }
        }

        /// <summary>View > Object thumbnails changed: show or hide the picture.</summary>
        public void ThumbnailsChanged()
        {
            var on = EditorSettings.Current.GetBool("previewThumbnails", true);
            Thumbnail.Visible = on;
            if (!on) TexturedTimer.Stop();
            ShowEntry(PlaceTool.Entry);
        }

        /// <summary>Set by the editor: opens the shape viewer with a file.</summary>
        public Action<string> ViewShape;

        void ShowInViewer(LibraryEntry entry)
        {
            var file = entry == null ? null : ShapeOf(entry);
            if (file != null) ViewShape?.Invoke(file);
        }

        string ShapePathOf(LibraryEntry entry) => EditorSettings.Current.GetBool("previewThumbnails", true) ? ShapeOf(entry) : null;

        /// <summary>The .s file of a library entry; null for entries that have none.</summary>
        string ShapeOf(LibraryEntry entry)
        {
            if (entry.Kind.Equals("Transfer", StringComparison.OrdinalIgnoreCase) || entry.Kind.Equals("Forest", StringComparison.OrdinalIgnoreCase) || entry.Filename.Length == 0)
                return null;
            try
            {
                // Track / Global shapes keep their full path in Source.
                if (entry.Browsed && (entry.Class == ReferenceLibrary.TrackClass || entry.Class == ReferenceLibrary.GlobalClass) && System.IO.File.Exists(entry.Source))
                    return entry.Source;
                var shapes = MstsReferenceStore.ShapesFolder(Viewer.Simulator.RoutePath) ?? System.IO.Path.Combine(Viewer.Simulator.RoutePath, "SHAPES");
                return System.IO.Path.GetFullPath(System.IO.Path.Combine(shapes, entry.Filename));
            }
            catch
            {
                return null;
            }
        }

        void BeginInvokeSafe(Action action)
        {
            try
            {
                if (IsHandleCreated && !IsDisposed) BeginInvoke(action);
            }
            catch (InvalidOperationException) { }
        }

        void OnToolChanged() => BeginInvokeSafe(() =>
        {
            Filling = true;
            SelectMode.Checked = PlaceTool.Mode == ToolMode.Select;
            PlaceMode.Checked = PlaceTool.Mode == ToolMode.Place;
            AutoMode.Checked = PlaceTool.Mode == ToolMode.AutoPlace;
            RotateMode.Checked = PlaceTool.Mode == ToolMode.RotateDrag;
            GridBox.Checked = PlaceTool.Grid;
            TwoPointBox.Checked = PlaceTool.AutoTwoPoint;
            TargetBox.SelectedIndex = Math.Max(0, Math.Min(2, PlaceTool.AutoTarget));
            var step = (decimal)Math.Max(0.5f, Math.Min(1000f, PlaceTool.AutoStep));
            if (StepBox.Value != step) StepBox.Value = step;
            RotationOnlyBox.Checked = PlaceTool.StickRotationOnly;
            MatchGradeBox.Checked = PlaceTool.MatchGrade;
            FollowTerrainBox.Checked = PlaceTool.FollowTerrain;
            ForestWidthBox.Value = Math.Max(1, Math.Min(2000, (decimal)PlaceTool.ForestWidth));
            ForestDepthBox.Value = Math.Max(1, Math.Min(2000, (decimal)PlaceTool.ForestDepth));
            ForestTreesBox.Value = Math.Max(1, Math.Min(10000, PlaceTool.ForestTrees));
            Filling = false;
            ShowForest();
            ShowKeys();
            if (ClassFilter.Items.Count <= 1 && PlaceTool.Library != null) { FillClasses(); FillLibrary(); }
            LastListsShown = -1;
            LibraryList.Invalidate();
            ShowEntry(PlaceTool.Entry);
            UpdateModeLabel();
        });

        /// <summary>The mode buttons with the keys mapped now (Settings > Keys).</summary>
        void ShowKeys()
        {
            SelectMode.Text = "Select" + EditorKeys.Hint("EditorSelect");
            PlaceMode.Text = PlaceTool.Mode == ToolMode.Place && PlaceTool.Repeat ? "Place many" + EditorKeys.Hint("PlaceRepeat") : "Place" + EditorKeys.Hint("PlaceToggle");
            RotateMode.Text = "Rotate" + EditorKeys.Hint("RotateDragToggle");
            GridBox.Text = "Grid snap" + EditorKeys.Hint("SnapToGridToggle");
            PlaceItem.Text = "Place" + EditorKeys.Hint("PlaceToggle");
            var place = "use Place" + EditorKeys.Hint("PlaceToggle");
            TrackHelp.Text = "Choose a shape in \"(Track shapes)\" and " + place + ". " + EditorKeys.BindingText("SnapNextEnd") + " = next attach end (magenta post). Cyan posts = open ends, yellow = the end it joins. Laid pieces go into the TDB / RDB on Save or Tools > Rebuild TDB (orange line until then).";
            ItemHelp.Text = "Choose an entry in \"(Signals)\", \"(Speed posts)\" or \"(Track items)\" and " + place + ": click within the item snap distance of a track (road for car spawners) line. " + EditorKeys.BindingText("ItemFlipCycle") + " = flipped / shifted / both / original. Moving slides along the track. Right-click > Track items / signal links for names, values and head links. Tools > Auto-place signals / gantries.";
            UpdateModeLabel();
        }

        void UpdateModeLabel()
        {
            var text = PlaceTool.ModeText;
            if (PlaceTool.Grid) text += "  [grid " + PlaceTool.GridSize.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " m]";
            ModeLabel.Text = text;
            ModeLabel.ForeColor = PlaceTool.Mode == ToolMode.Select ? SystemColors.ControlText : Color.DarkGreen;
        }

        ReferenceLibrary ShownLibrary;

        void FillClasses()
        {
            Filling = true;
            var keep = ClassFilter.SelectedItem as string;
            ClassFilter.Items.Clear();
            ClassFilter.Items.Add("(all classes)");
            if (PlaceTool.Library != null)
                foreach (var c in PlaceTool.Library.Classes()) ClassFilter.Items.Add(c);
            ClassFilter.SelectedItem = keep != null && ClassFilter.Items.Contains(keep) ? keep : "(all classes)";
            Filling = false;
        }

        void FillLibrary()
        {
            var lib = PlaceTool.Library;
            var cls = ClassFilter.SelectedIndex > 0 ? ClassFilter.SelectedItem as string : null;
            Shown = lib == null ? new List<LibraryEntry>()
                : lib.Search(Search.Text, cls, PlaceableOnly.Checked).ToList();
            VirtualRows.Show(LibraryList, Shown.Count);
        }

        /// <summary>Lists that change from outside (every 300 ms, only when something changed).</summary>
        void RefreshLists()
        {
            var trackText = PlaceTool.Mode == ToolMode.Place && PlaceTool.Entry?.IsTrackShape == true ? PlaceTool.TrackStatus ?? "" : "";
            if (TrackStatusLabel.Text != trackText) TrackStatusLabel.Text = trackText;
            TrackStatusLabel.ForeColor = trackText.StartsWith("Refused") || trackText.Contains("over the grade") ? Color.Firebrick : Color.DarkGreen;
            var lib = PlaceTool.Library;
            var lists = PlaceTool.Lists;
            // The library loads in the background; its "loaded" notice can come before this panel has a window handle
            // and be lost, so the class drop-down and list are refilled whenever a different library object appears.
            if (lib != null && !ReferenceEquals(lib, ShownLibrary))
            {
                ShownLibrary = lib;
                FillClasses();
                FillLibrary();
            }
            var listsKey = (lists.RecentlyUsed.Count * 397) ^ lists.Favorites.Count ^ (lists.RecentlyUsed.FirstOrDefault()?.GetHashCode() ?? 0) ^ (lists.Favorites.LastOrDefault()?.GetHashCode() ?? 0) ^ (lib?.Entries.Count ?? 0);
            if (listsKey != LastListsShown)
            {
                LastListsShown = listsKey;
                Filling = true;
                FillEntryList(RecentUsedList, lists.RecentlyUsed);
                FillEntryList(FavoritesList, lists.Favorites);
                Filling = false;
            }
            var selection = Viewer.EditorSelection;
            if (selection != null && selection.Version != LastSelectionVersion)
            {
                LastSelectionVersion = selection.Version;
                var recent = selection.RecentlySelected();
                Filling = true;
                var keep = RecentSelectedList.SelectedItem;
                RecentSelectedList.BeginUpdate();
                RecentSelectedList.Items.Clear();
                foreach (var obj in recent) RecentSelectedList.Items.Add(obj);
                if (keep != null && RecentSelectedList.Items.Contains(keep)) RecentSelectedList.SelectedItem = keep;
                RecentSelectedList.EndUpdate();
                Filling = false;
            }
            DeleteLastButton.Enabled = (selection?.LastAutoBatchCount ?? 0) > 0;
            if (HeadingBox.Focused == false)
            {
                var heading = (decimal)Math.Round(PlaceTool.HeadingDeg, 1);
                if (heading >= HeadingBox.Minimum && heading <= HeadingBox.Maximum && HeadingBox.Value != heading)
                {
                    Filling = true;
                    HeadingBox.Value = heading;
                    Filling = false;
                }
            }
        }

        void FillEntryList(ListBox list, List<string> keys)
        {
            var lib = PlaceTool.Library;
            var keep = list.SelectedItem;
            list.BeginUpdate();
            list.Items.Clear();
            if (lib != null)
                foreach (var key in keys)
                {
                    var entry = lib.Find(key);
                    if (entry != null) list.Items.Add(entry);
                }
            if (keep != null && list.Items.Contains(keep)) list.SelectedItem = keep;
            list.EndUpdate();
        }

        void AddToRef()
        {
            var entry = PlaceTool.Entry;
            var lib = PlaceTool.Library;
            if (entry == null || !entry.Browsed || lib == null) return;
            var cls = Prompt("Add " + entry.Filename + " to the route's .ref (a backup is made first).\n\nClass (library group):", "Added by ORE");
            if (cls == null) return;
            var oldKey = entry.Key;
            var result = RouteStores.References.AddEntries(lib, Viewer.Simulator.RoutePath, new[] { entry }, cls);
            if (result.Problems.Count > 0)
            {
                MessageBox.Show(this, string.Join("\n", result.Problems), "Add to .ref", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            // Keep favorites / recent pointing at the entry under its new key.
            foreach (var list in new[] { PlaceTool.Lists.Favorites, PlaceTool.Lists.RecentlyUsed })
            {
                var i = list.IndexOf(oldKey);
                if (i >= 0) list[i] = entry.Key;
            }
            PlaceTool.SaveLists();
            FillClasses();
            FillLibrary();
            ShowEntry(entry);
            Viewer.Simulator.Confirmer?.Message(Orts.Simulation.ConfirmLevel.Information, entry.Filename + " added to the .ref under " + entry.Class);
        }

        string Prompt(string text, string value)
        {
            using (var form = new Form { Text = "ORE", FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, ClientSize = new Size(380, 140) })
            {
                var label = new Label { Text = text, Left = 10, Top = 10, Width = 360, Height = 60 };
                var box = new TextBox { Text = value, Left = 10, Top = 74, Width = 360 };
                var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Left = 214, Top = 104, Width = 75 };
                var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = 295, Top = 104, Width = 75 };
                form.Controls.AddRange(new Control[] { label, box, ok, cancel });
                form.AcceptButton = ok;
                form.CancelButton = cancel;
                var editor = Orts.Viewer3D.Processes.GameStateOreEditor.Current;
                var answer = editor != null ? editor.AskModal(() => form.ShowDialog(FindForm())) : form.ShowDialog(FindForm());
                return answer == DialogResult.OK && box.Text.Trim().Length > 0 ? box.Text.Trim() : null;
            }
        }
    }
}
