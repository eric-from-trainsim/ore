// ORE - Other Route Editor
// File: Viewport/EditWindow.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-16 01:40 UTC  Created. Edit window (F2) for the focused object, moved out of the Properties window: file name,
//                         position X Y Z, heading / pitch / roll, static flags; Enter or Apply changes the object
//                         (undoable, saved with File > Save). Opened by F2, by right-click > Properties in the 3D view
//                         and by clicking an object in the Recently selected list. Track pieces are read-only.
//   2026-12-16 01:46 UTC  Opens at the bottom left of the 3D view (Position window is at the top left).
//   2026-12-16 02:38 UTC  Revert to saved: puts the object back as it is in the .w file (undoable); before it only reset the boxes.
//   2026-12-16 21:18 UTC  Car spawner row (only for car spawners): new car every (s), average speed (m/s, km/h shown), car list
//                         (ORTSListName). Applied, undone and saved with the other values.
//   2026-12-16 23:27 UTC  Sound sources (.ws) show as read-only with their own message.
//   2026-12-16 23:30 UTC  Sound sources can be edited: File name = their .sms file(s) (comma separated) and Position X Y Z;
//                         Apply / Revert to saved go through WorldSoundEdits (undoable, saved with Ctrl+S). Rotation and
//                         flags don't apply to them. Sound regions are read-only (they need track database changes).
//   2026-12-17 00:07 UTC  Forest rows (ForestObj only, user): tree texture, population, scale range min/max, area X/Z
//                         and tree size width/height; applied, undone and saved with the other values. The window
//                         grows to show them.
//   2026-12-17 04:55 UTC  Esc anywhere in the window clears the selection (user) and returns to the 3D window.
//   2026-12-17 05:19 UTC  Header shows "Turntable  Animated=True" (or False with the reason) for a turntable / transfer table (user).
//   2026-12-17 05:26 UTC  Moving table rows for track objects (user): not a moving table / turntable / transfer table,
//                         animation, TrackShapeIndex, diameter or length, max angle or vertical, offset X Y Z. Apply
//                         changes openrails\turntables.dat (TurntableEdits: block lines patched, count line kept right),
//                         File > Save writes it with a .bak. Revert puts turntables.dat back as saved.
//   2026-12-17 05:27 UTC  A track piece not yet in turntables.dat gets its table values from its shape (user):
//                         animated matrix name, offsets from that matrix, size from tsection.dat, kind from rotate /
//                         move; "From shape" button fills them again for a table already in the file.
//   2026-12-17 05:35 UTC  From shape keeps the Y offset box unless the shape gives a Y offset (it usually doesn't).
//   2026-12-17 05:48 UTC  Window grows to fit the visible rows (the moving table rows were below the bottom edge at
//                         high DPI, user report), and the rows scroll if the screen is too short.
//   2026-12-17 17:53 UTC  P1: header shows a track piece's track database state (in TDB / not in TDB / pending
//                         add (orange) / pending remove), updated when Z toggles it, without touching typed values.
//   2026-12-17 20:36 UTC  Track pieces out of the TDB (or waiting for a Z toggle) can be edited like other objects; in the
//                         TDB only the moving table rows apply (user: TDB status is the lock).
//   2026-12-18 00:41 UTC  User: F2 Properties is a dockable pane (EditorLayout.DockHost, below the Placement pane when on
//                         the same side, or floating). MakePane() turns the window into a child control; F2, Esc and
//                         the close button go through the pane.
//   2026-12-18 14:14 UTC  P3: Grade row for track and road pieces and dynamic track (in the Settings > Track grade unit; Apply
//   2026-12-22 03:37 UTC  Track profile list shows the route default by its file id (TrProfile) instead of "(route default)".
//                         sets the pitch that gives that grade). Sections box for dynamic track: one line per section,
//                         "straight <length m>" or "curve <angle deg> <radius m>" (up to 5); Apply replaces the Dyntrack with
//                         one made of those sections (one undo step). Curves under the minimum radius are reported (allowed).
//   2026-12-18 19:14 UTC  User: dynamic track sections editable one by one in the Properties pane. The Sections box is now a
//                         grid (Type Straight / Curve, Length, Angle, Radius; a curve's length follows its angle and radius,
//                         typing a length changes the angle), up to 5 rows, Del removes a row; Track profile drop-down
//                         (route TrackProfiles). Apply makes the new dynamic track (one undo step); locked when in the TDB.
//   2026-12-18 20:08 UTC  Sections grid row limit and help follow Settings > Track > Max sections per dynamic track (empty = none).
//   2026-12-18 23:10 UTC  User: dynamic track sections preview live in the 3D view while typed (ObjectSelection.SetDynPreview); Apply
//                         makes the change.
//   2026-12-22 19:58 UTC  Property table (MSTS guide gaps G7 to G9): shadow, terrain object, detail level, transfer size, platform side,
//                         level crossing and pickup values.
//   2026-12-23 19:00 UTC  The title shows the key mapped now.
//   2026-12-26 00:44 UTC  The note of a locked road says that Del deletes it.
//   2026-12-26 02:17 UTC  The note of a locked road: Del removes its RDB line too.
//   2026-12-26 23:04 UTC  Undo after a save brings the old value of a table row back into the .w file.
//   2026-12-27 13:41 UTC  User: grades as 1 in X, shown and typed.
//   2026-12-30 18:11 UTC  A close of this window is told to EditorLayout, so that a second click does not close ORE.
//   2026-12-30 21:05 UTC  User: StaticDetailLevel can be changed for every object of the .w file, track in the TDB / RDB too.
//   2026-12-31 01:37 UTC  User: static flags and grade are rows of the property table, which is under the rotation now; the moving table rows are last.
//                         Enter in the table applies.
//                         User: Copy position and Copy position + rotation buttons (PoseClipboard.cs, as on the right-click menu).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Orts.Formats.Msts;
using Orts.Viewer3D;

namespace ORE
{
    class EditWindow : Form
    {
        readonly Viewer Viewer;
        readonly Form GameForm;
        readonly Label Header;
        readonly TableLayoutPanel EditPanel;
        readonly TextBox EditFileName, EditX, EditY, EditZ, EditHeading, EditPitch, EditRoll;
        readonly TextBox EditCarFrequency, EditCarSpeed, EditCarList;
        readonly TextBox EditTreeTexture, EditPopulation, EditScaleMin, EditScaleMax, EditAreaX, EditAreaZ, EditTreeWidth, EditTreeHeight;
        readonly Label[] ForestLabels;
        readonly Label CarLabel;
        readonly Button ApplyButton, RevertButton, FromShapeButton, CopyPositionButton, CopyPoseButton;
        readonly Label EditStatus;
        readonly ComboBox TableKind;
        readonly TextBox EditTableAnimation, EditTableShape, EditTableSize, EditTableExtra, EditTableX, EditTableY, EditTableZ;
        readonly Label[] TableLabels;
        int ShownTableVersion = -1;
        int ShownTdbVersion = -1;
        static readonly string[] TableKindNames = { "(not a moving table)", "Turntable", "Transfer table" };
        readonly Timer RefreshTimer;
        EditorObject EditTarget;
        string FilledHeading, FilledPitch, FilledRoll;
        int ShownVersion = -1;
        int ShownEditVersion = -1;
        int ShownSoundVersion = -1;
        bool ShownOnce;

        /// <summary>The pane this window lives in (set by MakePane), or null for the old floating window.</summary>
        public EditorLayout.DockHost Host { get; private set; }

        /// <summary>Make this window the contents of a dockable pane.</summary>
        public EditorLayout.DockHost MakePane(int order, string settingKey)
        {
            TopLevel = false;
            FormBorderStyle = FormBorderStyle.None;
            Dock = DockStyle.Fill;
            MinimumSize = Size.Empty;
            AutoScroll = true;
            Host = new EditorLayout.DockHost(this, "Properties", "Properties", order, settingKey).WithKey("Properties", "PropertiesWindow");
            Show();
            return Host;
        }

        /// <summary>Shown to the user (pane visible, or the floating window visible)?</summary>
        bool Showing => Host != null ? Host.Visible : Visible;

        /// <summary>Hide the pane (or the window).</summary>
        public void HidePane()
        {
            if (Host != null) Host.Hide(); else Hide();
        }

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        TextBox[] Boxes => new[] { EditFileName, EditX, EditY, EditZ, EditHeading, EditPitch, EditRoll, EditCarFrequency, EditCarSpeed, EditCarList,
            EditTreeTexture, EditPopulation, EditScaleMin, EditScaleMax, EditAreaX, EditAreaZ, EditTreeWidth, EditTreeHeight };

        // P3: dynamic track sections.
        /// <summary>Dynamic track sections, one row each (user: editable per section in the Properties window).</summary>
        readonly DataGridView SectionsGrid;
        readonly ComboBox EditProfile;
        readonly Label SectionsLabel, ProfileLabel, SectionsNote;
        string FilledGrade = "", FilledSections = "", FilledProfile = "";
        bool fillingSections;
        // Static flags, grade, and shadow, platform side, crossing times, transfer size... (WorldFields).
        readonly DataGridView FieldsGrid;
        /// <summary>The static flags and grade rows of the table (no FieldRow in their Tag), or null.</summary>
        DataGridViewRow FlagsRow, GradeRow;
        readonly Label FieldsLabel;
        Dictionary<string, string> FieldTexts;

        public EditWindow(Viewer viewer, Form gameForm)
        {
            Viewer = viewer;
            GameForm = gameForm;

            ORE.EditorKeys.Follow(this, () => Text = "Edit object" + ORE.EditorKeys.Hint("PropertiesWindow"));
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.Font;
            Font = new Font("Segoe UI", 9f);
            Size = new Size(460, 260);
            MinimumSize = new Size(360, 200);
            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                var state = Orts.Viewer3D.Processes.GameStateOreEditor.Current;
                if (e.KeyCode == Keys.Escape)
                {
                    // Esc clears the selection here too (user); typed values not yet applied are dropped with it.
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    Viewer.EditorSelection?.RequestClearSelection();
                    if (Host != null) EditorLayout.TakeFocusBack(); else Owner?.Activate();
                }
                else if (e.Control && e.KeyCode == Keys.S)
                {
                    e.SuppressKeyPress = true;
                    state?.Save();
                }
                else if (e.KeyCode == Keys.F2)
                {
                    e.SuppressKeyPress = true;
                    HidePane();
                }
                else if (e.KeyCode == Keys.Delete && !e.Control && !(ActiveControl is TextBox))
                {
                    e.SuppressKeyPress = true;
                    state?.DeleteSelected();
                }
                else if (e.Control && (e.KeyCode == Keys.Z || e.KeyCode == Keys.Y) && !(ActiveControl is TextBox))
                {
                    e.SuppressKeyPress = true;
                    if (e.KeyCode == Keys.Z)
                        state?.Undo();
                    else
                        state?.Redo();
                }
            };

            Header = new Label { Dock = DockStyle.Top, Height = 22, Padding = new Padding(4, 4, 4, 0), Font = new Font("Consolas", 9f), Text = "Nothing selected" };

            EditFileName = EditBox();
            EditX = EditBox(); EditY = EditBox(); EditZ = EditBox();
            EditHeading = EditBox(); EditPitch = EditBox(); EditRoll = EditBox();
            EditCarFrequency = EditBox(); EditCarSpeed = EditBox(); EditCarList = EditBox();
            EditTreeTexture = EditBox(); EditPopulation = EditBox();
            EditTableAnimation = EditBox(); EditTableShape = EditBox(); EditTableSize = EditBox(); EditTableExtra = EditBox();
            EditTableX = EditBox(); EditTableY = EditBox(); EditTableZ = EditBox();
            TableKind = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
            TableKind.Items.AddRange(TableKindNames);
            TableKind.SelectedIndexChanged += (s, e) => UpdateTableLabels();
            EditScaleMin = EditBox(); EditScaleMax = EditBox();
            EditAreaX = EditBox(); EditAreaZ = EditBox();
            EditTreeWidth = EditBox(); EditTreeHeight = EditBox();
            var tips = new ToolTip();
            tips.SetToolTip(EditTreeTexture, "Tree texture (.ace / .dds) in the route's TEXTURES folder (TreeTexture)");
            tips.SetToolTip(EditPopulation, "Number of trees in the area (Population)");
            tips.SetToolTip(EditScaleMin, "Smallest tree scale (ScaleRange first value)");
            tips.SetToolTip(EditScaleMax, "Largest tree scale (ScaleRange second value)");
            tips.SetToolTip(EditAreaX, "Forest area width in metres along its X axis (Area)");
            tips.SetToolTip(EditAreaZ, "Forest area depth in metres along its Z axis (Area)");
            tips.SetToolTip(EditTreeWidth, "Tree width in metres before scaling (TreeSize)");
            tips.SetToolTip(EditTreeHeight, "Tree height in metres before scaling (TreeSize)");
            tips.SetToolTip(TableKind, "Is this track piece a turntable or transfer table in openrails\\turntables.dat?");
            tips.SetToolTip(EditTableAnimation, "Name of the animated matrix in the shape (Animation), e.g. BRIDGE or TRACKPIECE");
            tips.SetToolTip(EditTableShape, "Track shape index in tsection.dat (TrackShapeIndex); new tables take the piece's own");
            tips.SetToolTip(EditTableSize, "Turntable: Diameter (m). Transfer table: Length (m)");
            tips.SetToolTip(EditTableExtra, "Turntable: MaxAngle in degrees (empty = none). Transfer table: VerticalTransfer true / false");
            tips.SetToolTip(EditTableX, "Table centre offset from the shape origin, metres (XOffset)");
            tips.SetToolTip(EditTableY, "Table centre offset from the shape origin, metres (YOffset)");
            tips.SetToolTip(EditTableZ, "Table centre offset from the shape origin, metres (ZOffset)");
            tips.SetToolTip(EditCarFrequency, "A new car every ... seconds (CarFrequency)");
            tips.SetToolTip(EditCarSpeed, "Average car speed in metres per second (CarAvSpeed); km/h is shown on the left");
            tips.SetToolTip(EditCarList, "Car list name from carspawn.dat / openrails\\carspawn.dat (ORTSListName); empty = default list");
            SectionsGrid = MakeSectionsGrid();
            SectionsLabel = new Label { Text = "Sections", AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Top, Margin = new Padding(3, 6, 3, 0) };
            ProfileLabel = new Label { Text = "Track profile", AutoSize = true, Anchor = AnchorStyles.Left };
            EditProfile = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
            tips.SetToolTip(EditProfile, "Track profile used to draw this dynamic track (route TrackProfiles folder; ShapeTemplate in the .w)");
            SectionsNote = new Label { AutoSize = true, ForeColor = SystemColors.GrayText, Text = SectionsHelp() };
            ApplyButton = new Button { Text = "Apply", AutoSize = true };
            RevertButton = new Button { Text = "Revert to saved", AutoSize = true };
            new ToolTip().SetToolTip(RevertButton, "Put the object back as it is in the .w file (Esc only resets the boxes). Undo brings the edit back.");
            FromShapeButton = new Button { Text = "From shape", AutoSize = true };
            new ToolTip().SetToolTip(FromShapeButton, "Fill the moving table rows from the track piece's shape: the animated part, its offsets, and the size from tsection.dat");
            FromShapeButton.Click += (s, e) => FillTableFromShape();
            ApplyButton.Click += (s, e) => ApplyEdit();
            RevertButton.Click += (s, e) => Revert();
            EditStatus = new Label { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Color.DarkRed, Padding = new Padding(0, 6, 0, 0) };

            EditPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, Padding = new Padding(4), AutoScroll = true };
            EditPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            for (var i = 0; i < 3; i++)
                EditPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.3f));
            EditRow(0, "File name", EditFileName, null, null, 3);
            EditRow(1, "Position X Y Z (m)", EditX, EditY, EditZ, 1);
            EditRow(2, "Heading Pitch Roll (°)", EditHeading, EditPitch, EditRoll, 1);
            CopyPositionButton = new Button { Text = "Copy position", AutoSize = true };
            CopyPoseButton = new Button { Text = "Copy position + rotation", AutoSize = true };
            tips.SetToolTip(CopyPositionButton, "Copy the object's place (applied values). Right-click another object > Paste position/rotation puts it there; also on the Windows clipboard as text");
            tips.SetToolTip(CopyPoseButton, "Copy the object's place and heading, pitch, roll (applied values). Right-click another object > Paste position/rotation puts them there; also on the Windows clipboard as text");
            CopyPositionButton.Click += (s, e) => CopyPose(false);
            CopyPoseButton.Click += (s, e) => CopyPose(true);
            var copyButtons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0), WrapContents = false };
            copyButtons.Controls.Add(CopyPositionButton);
            copyButtons.Controls.Add(CopyPoseButton);
            EditPanel.Controls.Add(copyButtons, 0, 3);
            EditPanel.SetColumnSpan(copyButtons, 4); // from the left edge, so both fit a narrow pane
            FieldsLabel = new Label { Text = "Properties", AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Top, Margin = new Padding(3, 6, 3, 0) };
            FieldsGrid = new FieldsTable(ApplyEdit)
            {
                AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false, RowHeadersVisible = false, Dock = DockStyle.Fill,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = SystemColors.Window, EditMode = DataGridViewEditMode.EditOnEnter,
            };
            FieldsGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Property", ReadOnly = true, FillWeight = 55, SortMode = DataGridViewColumnSortMode.NotSortable });
            FieldsGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Value", FillWeight = 45, SortMode = DataGridViewColumnSortMode.NotSortable });
            FieldsGrid.DataError += (s, e) => e.ThrowException = false;
            FieldsGrid.CellValueChanged += (s, e) => { if (e.RowIndex >= 0) FieldsGrid.Rows[e.RowIndex].Cells[1].Style.BackColor = Color.Empty; };
            EditPanel.Controls.Add(FieldsLabel, 0, 4);
            EditPanel.Controls.Add(FieldsGrid, 1, 4);
            EditPanel.SetColumnSpan(FieldsGrid, 3);
            CarLabel = new Label { Text = "Car every (s) / m/s / list", AutoSize = true, Anchor = AnchorStyles.Left };
            EditPanel.Controls.Add(CarLabel, 0, 5);
            EditPanel.Controls.Add(EditCarFrequency, 1, 5);
            EditPanel.Controls.Add(EditCarSpeed, 2, 5);
            EditPanel.Controls.Add(EditCarList, 3, 5);
            EditCarSpeed.TextChanged += (s, e) => UpdateCarLabel();
            ForestLabels = new[]
            {
                new Label { Text = "Tree texture / population", AutoSize = true, Anchor = AnchorStyles.Left },
                new Label { Text = "Scale range min max", AutoSize = true, Anchor = AnchorStyles.Left },
                new Label { Text = "Area X Z (m)", AutoSize = true, Anchor = AnchorStyles.Left },
                new Label { Text = "Tree size W H (m)", AutoSize = true, Anchor = AnchorStyles.Left },
            };
            for (var i = 0; i < ForestLabels.Length; i++)
                EditPanel.Controls.Add(ForestLabels[i], 0, 6 + i);
            EditPanel.Controls.Add(EditTreeTexture, 1, 6);
            EditPanel.SetColumnSpan(EditTreeTexture, 2);
            EditPanel.Controls.Add(EditPopulation, 3, 6);
            EditPanel.Controls.Add(EditScaleMin, 1, 7);
            EditPanel.Controls.Add(EditScaleMax, 2, 7);
            EditPanel.Controls.Add(EditAreaX, 1, 8);
            EditPanel.Controls.Add(EditAreaZ, 2, 8);
            EditPanel.Controls.Add(EditTreeWidth, 1, 9);
            EditPanel.Controls.Add(EditTreeHeight, 2, 9);
            TableLabels = new[]
            {
                new Label { Text = "Moving table / animation / shape", AutoSize = true, Anchor = AnchorStyles.Left },
                new Label { Text = "Diameter (m) / max angle (°)", AutoSize = true, Anchor = AnchorStyles.Left },
                new Label { Text = "Table offset X Y Z (m)", AutoSize = true, Anchor = AnchorStyles.Left },
            };
            var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0), WrapContents = false };
            buttons.Controls.Add(ApplyButton);
            buttons.Controls.Add(RevertButton);
            buttons.Controls.Add(FromShapeButton);
            buttons.Controls.Add(EditStatus);
            EditPanel.Controls.Add(SectionsLabel, 0, 10);
            EditPanel.Controls.Add(SectionsGrid, 1, 10);
            EditPanel.SetColumnSpan(SectionsGrid, 3);
            EditPanel.Controls.Add(SectionsNote, 1, 11);
            EditPanel.SetColumnSpan(SectionsNote, 3);
            EditPanel.Controls.Add(ProfileLabel, 0, 12);
            EditPanel.Controls.Add(EditProfile, 1, 12);
            EditPanel.SetColumnSpan(EditProfile, 3);
            AddTableRows(13);
            EditPanel.Controls.Add(buttons, 1, 16);

            EditPanel.SetColumnSpan(buttons, 3);

            Controls.Add(EditPanel);
            Controls.Add(Header);
            SetEnabled(false);
            ShowTableRows(false);

            RefreshTimer = new Timer { Interval = 200 };
            RefreshTimer.Tick += (s, e) => RefreshFromSelection();
            RefreshTimer.Start();
        }

        /// <summary>The copy buttons: the shown object's position, and rotation too.</summary>
        void CopyPose(bool rotation)
        {
            var text = Viewer.EditorSelection?.CopyPose(EditTarget, true, rotation);
            if (text == null) { EditStatus.Text = "This object has no position to copy"; return; }
            try { Clipboard.SetText(text); } catch (System.Runtime.InteropServices.ExternalException) { } // another program holds it; ORE's own copy is kept
            EditStatus.Text = rotation ? "Position and rotation copied" : "Position copied";
            Viewer.Simulator.Confirmer?.Message(Orts.Simulation.ConfirmLevel.Information, "Copied " + text);
        }

        /// <summary>The moving table rows (turntables.dat), from this row on.</summary>
        void AddTableRows(int row)
        {
            for (var i = 0; i < TableLabels.Length; i++)
                EditPanel.Controls.Add(TableLabels[i], 0, row + i);
            EditPanel.Controls.Add(TableKind, 1, row);
            EditPanel.Controls.Add(EditTableAnimation, 2, row);
            EditPanel.Controls.Add(EditTableShape, 3, row);
            EditPanel.Controls.Add(EditTableSize, 1, row + 1);
            EditPanel.Controls.Add(EditTableExtra, 2, row + 1);
            EditPanel.Controls.Add(EditTableX, 1, row + 2);
            EditPanel.Controls.Add(EditTableY, 2, row + 2);
            EditPanel.Controls.Add(EditTableZ, 3, row + 2);
        }

        /// <summary>The property table; Enter applies, as in the boxes.</summary>
        sealed class FieldsTable : DataGridView
        {
            readonly Action Apply;
            public FieldsTable(Action apply) { Apply = apply; }

            // Later, not inside the key handling: Apply fills the table again.
            bool TakeEnter(Keys key)
            {
                if (key != Keys.Enter) return false;
                EndEdit();
                BeginInvoke(Apply);
                return true;
            }
            protected override bool ProcessDialogKey(Keys keyData) => TakeEnter(keyData) || base.ProcessDialogKey(keyData);
            protected override bool ProcessDataGridViewKey(KeyEventArgs e) => TakeEnter(e.KeyData) || base.ProcessDataGridViewKey(e);
        }

        /// <summary>Show near the top left of the 3D view (first time), then where the user left it.</summary>
        public void ShowNear()
        {
            if (Host != null)
            {
                if (!Host.Visible) Host.ShowSaved();
                ShownVersion = -1;
                RefreshFromSelection();
                return;
            }
            if (!ShownOnce)
            {
                var area = GameForm.RectangleToScreen(GameForm.ClientRectangle);
                Location = new Point(area.Left + 12, Math.Max(area.Top + 40, area.Bottom - Height - 12));
                ShownOnce = true;
            }
            if (!Visible)
                Show(GameForm);
            Activate();
            ShownVersion = -1;
            RefreshFromSelection();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                HidePane();
                EditorLayout.WindowClosed();
                return;
            }
            RefreshTimer.Stop();
            base.OnFormClosing(e);
        }

        void RefreshFromSelection()
        {
            var selection = Viewer.EditorSelection;
            if (!Showing || selection == null)
                return;
            if (selection.Version == ShownVersion && WorldEdits.Version == ShownEditVersion && WorldSoundEdits.Version == ShownSoundVersion
                && TurntableEdits.Version == ShownTableVersion)
            {
                // Only the track database changed (Z, rebuild): the header, not the typed values.
                if (TdbSession.Version != ShownTdbVersion)
                {
                    ShownTdbVersion = TdbSession.Version;
                    // A track piece's lock follows its TDB state, so its boxes are filled (and enabled) again.
                    if (EditTarget?.Source is TrackObj || EditTarget?.Source is DyntrackObj)
                        Fill(EditTarget);
                    else if (EditTarget?.Source != null && !EditTarget.Deleted)
                        Header.Text = HeaderText(EditTarget);
                }
                return;
            }
            ShownTdbVersion = TdbSession.Version;
            ShownTableVersion = TurntableEdits.Version;
            ShownSoundVersion = WorldSoundEdits.Version;
            ShownVersion = selection.Version;
            ShownEditVersion = WorldEdits.Version;
            EditorObject focus;
            lock (selection.Lock)
                focus = selection.Focus;
            Fill(focus);
        }

        TextBox EditBox()
        {
            var box = new TextBox { Dock = DockStyle.Fill, Font = new Font("Consolas", 9f) };
            box.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    ApplyEdit();
                }
                else if (e.KeyCode == Keys.Escape)
                {
                    e.SuppressKeyPress = true;
                    Fill(EditTarget);
                }
            };
            box.TextChanged += (s, e) => box.BackColor = SystemColors.Window;
            return box;
        }

        void EditRow(int row, string label, Control a, Control b, Control c, int spanA)
        {
            EditPanel.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
            EditPanel.Controls.Add(a, 1, row);
            EditPanel.SetColumnSpan(a, spanA);
            if (b != null)
                EditPanel.Controls.Add(b, 2, row);
            if (c != null)
                EditPanel.Controls.Add(c, 3, row);
        }

        void SetEnabled(bool enabled)
        {
            foreach (var box in Boxes)
                box.Enabled = enabled;
            ApplyButton.Enabled = enabled;
            RevertButton.Enabled = enabled;
        }

        /// <summary>Make the window tall enough for every visible row (fixed pixel heights were too small at high DPI).</summary>
        void GrowToFit()
        {
            if (!TopLevel) return;   // in a pane the pane decides the size (the rows scroll)
            EditPanel.PerformLayout();
            var rows = EditPanel.GetRowHeights().Sum();
            var needed = rows + EditPanel.Padding.Vertical + Header.Height + (Height - ClientSize.Height) + 8;
            var screen = Screen.FromControl(this).WorkingArea.Height;
            needed = Math.Min(needed, screen - 40);
            if (Height < needed)
                Height = needed;
        }

        TextBox[] TableBoxes => new[] { EditTableAnimation, EditTableShape, EditTableSize, EditTableExtra, EditTableX, EditTableY, EditTableZ };

        void ShowTableRows(bool show)
        {
            foreach (var label in TableLabels)
                label.Visible = show;
            TableKind.Visible = show;
            FromShapeButton.Visible = show;
            foreach (var box in TableBoxes)
                box.Visible = show;
            if (show)
                GrowToFit();
        }

        /// <summary>Labels and boxes follow the chosen kind.</summary>
        void UpdateTableLabels()
        {
            var kind = TableKind.SelectedIndex;
            TableLabels[1].Text = kind == 2 ? "Length (m) / vertical (true/false)" : "Diameter (m) / max angle (°)";
            foreach (var box in TableBoxes)
                box.Enabled = kind > 0;
        }

        /// <summary>Track object: fill the moving table rows from turntables.dat (as edited).</summary>
        void FillTable(EditorObject obj, TrackObj track)
        {
            ShowTableRows(true);
            var values = TurntableEdits.Find(obj.WorldFileName, (int)track.UID);
            if (values == null)
            {
                // Not in turntables.dat yet: take what the shape says, so choosing the kind and Apply adds it.
                TableKind.SelectedIndex = 0;
                EditTableAnimation.Text = "";
                EditTableShape.Text = track.SectionIdx.ToString(Inv);
                EditTableSize.Text = EditTableExtra.Text = "";
                EditTableX.Text = EditTableY.Text = EditTableZ.Text = "0";
                var fromShape = TurntableEdits.FromShape(obj.ShapePath, track.SectionIdx, out var note);
                if (fromShape != null)
                {
                    ShowShapeValues(fromShape);
                    EditStatus.Text = "Shape has a " + (fromShape.Kind == TurntableEdits.TransferKind ? "moving" : "rotating") + " part \"" + fromShape.Animation
                        + "\": choose " + (fromShape.Kind == TurntableEdits.TransferKind ? "Transfer table" : "Turntable") + " and Apply to add it to turntables.dat";
                }
            }
            else
            {
                TableKind.SelectedIndex = values.Kind == TurntableEdits.TransferKind ? 2 : 1;
                EditTableAnimation.Text = values.Animation;
                EditTableShape.Text = values.TrackShapeIndex.ToString(Inv);
                EditTableSize.Text = values.Size.ToString("0.#####", Inv);
                EditTableExtra.Text = values.Kind == TurntableEdits.TransferKind ? (values.VerticalTransfer ? "true" : "false")
                    : values.MaxAngle.HasValue ? values.MaxAngle.Value.ToString("0.#####", Inv) : "";
                EditTableX.Text = values.XOffset.ToString("0.#####", Inv);
                EditTableY.Text = values.YOffset.ToString("0.#####", Inv);
                EditTableZ.Text = values.ZOffset.ToString("0.#####", Inv);
            }
            UpdateTableLabels();
            TableKind.Enabled = true;
            ApplyButton.Enabled = RevertButton.Enabled = true;
            foreach (var box in TableBoxes)
                box.BackColor = SystemColors.Window;
        }

        /// <summary>Put shape-derived values in the table boxes (the kind combo is left to the user).</summary>
        void ShowShapeValues(TurntableEdits.TableValues v)
        {
            EditTableAnimation.Text = v.Animation;
            EditTableShape.Text = v.TrackShapeIndex.ToString(Inv);
            if (v.Size > 0)
                EditTableSize.Text = v.Size.ToString("0.#####", Inv);
            EditTableX.Text = v.XOffset.ToString("0.#####", Inv);
            // YOffset is usually not in the shape: keep what is there unless the shape gives one.
            if (v.YOffset != 0 || EditTableY.Text.Trim().Length == 0)
                EditTableY.Text = v.YOffset.ToString("0.#####", Inv);
            EditTableZ.Text = v.ZOffset.ToString("0.#####", Inv);
        }

        /// <summary>"From shape": fill the table rows from the track piece's shape again (Apply keeps them).</summary>
        void FillTableFromShape()
        {
            var obj = EditTarget;
            if (obj?.Source is TrackObj track)
            {
                var values = TurntableEdits.FromShape(obj.ShapePath, track.SectionIdx, out var note);
                if (values == null)
                {
                    EditStatus.Text = "From shape: " + note;
                    return;
                }
                if (TableKind.SelectedIndex == 0)
                    TableKind.SelectedIndex = values.Kind == TurntableEdits.TransferKind ? 2 : 1;
                ShowShapeValues(values);
                EditStatus.Text = "Filled from the shape - Apply to keep";
            }
        }

        /// <summary>Apply the moving table rows to turntables.dat (written by File > Save).</summary>
        void ApplyTableEdit(EditorObject obj, TrackObj track)
        {
            foreach (var box in TableBoxes)
                box.BackColor = SystemColors.Window;
            TurntableEdits.TableValues values = null;
            if (TableKind.SelectedIndex > 0)
            {
                values = new TurntableEdits.TableValues { Kind = TableKind.SelectedIndex == 2 ? TurntableEdits.TransferKind : TurntableEdits.TurntableKind };
                var ok = ReadFloat(EditTableSize, out values.Size) & ReadFloat(EditTableX, out values.XOffset)
                    & ReadFloat(EditTableY, out values.YOffset) & ReadFloat(EditTableZ, out values.ZOffset);
                if (ok && values.Size <= 0) { EditTableSize.BackColor = Color.MistyRose; ok = false; }
                if (!int.TryParse(EditTableShape.Text.Trim(), NumberStyles.Integer, Inv, out values.TrackShapeIndex) || values.TrackShapeIndex < 0)
                {
                    EditTableShape.BackColor = Color.MistyRose;
                    ok = false;
                }
                values.Animation = EditTableAnimation.Text.Trim().Trim('"');
                if (values.Animation.Length == 0 || values.Animation.IndexOfAny(new[] { '"', '(', ')' }) >= 0)
                {
                    EditTableAnimation.BackColor = Color.MistyRose;
                    ok = false;
                }
                var extra = EditTableExtra.Text.Trim();
                if (values.Kind == TurntableEdits.TransferKind)
                {
                    if (extra.Length == 0 || extra.Equals("false", StringComparison.OrdinalIgnoreCase) || extra == "0")
                        values.VerticalTransfer = false;
                    else if (extra.Equals("true", StringComparison.OrdinalIgnoreCase) || extra == "1")
                        values.VerticalTransfer = true;
                    else { EditTableExtra.BackColor = Color.MistyRose; ok = false; }
                }
                else if (extra.Length > 0)
                {
                    if (ReadFloat(EditTableExtra, out var max))
                        values.MaxAngle = max;
                    else
                        ok = false;
                }
                if (!ok)
                {
                    EditStatus.Text = "Fix the red boxes";
                    return;
                }
            }
            var description = (values == null ? "remove moving table " : "change moving table ") + track.UID + " (turntables.dat)";
            var error = TurntableEdits.Set(obj.WorldFileName, (int)track.UID, values, description);
            Fill(obj);
            EditStatus.Text = error != null ? "Not applied: " + error : "Applied - Ctrl+S writes turntables.dat; File > Reopen shows it in 3D";
        }

        void ShowCarRow(bool show)
        {
            CarLabel.Visible = EditCarFrequency.Visible = EditCarSpeed.Visible = EditCarList.Visible = show;
        }

        void ShowForestRows(bool show)
        {
            foreach (var label in ForestLabels)
                label.Visible = show;
            EditTreeTexture.Visible = EditPopulation.Visible = EditScaleMin.Visible = EditScaleMax.Visible = show;
            EditAreaX.Visible = EditAreaZ.Visible = EditTreeWidth.Visible = EditTreeHeight.Visible = show;
            if (show)
                GrowToFit();
        }

        void UpdateCarLabel()
        {
            var text = EditCarSpeed.Text.Trim();
            CarLabel.Text = float.TryParse(text, NumberStyles.Float, Inv, out var speed)
                ? string.Format(Inv, "Car every (s) / m/s ({0:0} km/h) / list", speed * 3.6f)
                : "Car every (s) / m/s / list";
        }

        static string HeaderText(EditorObject obj)
        {
            var text = obj.ToString() + "   (" + obj.WorldFileName + ")";
            var tdb = TdbSession.StateText(obj);
            if (tdb != null)
                text += "   " + tdb;
            var table = obj.Source is TrackObj ? Orts.Viewer3D.MovingTableInfo.Describe(obj.WorldFileName, (int)obj.Source.UID) : null;
            if (table != null)
                text += "   " + table;
            return text;
        }

        void Fill(EditorObject obj)
        {
            EditTarget = obj;
            EditStatus.Text = "";
            var w = obj?.Source;
            if (w == null || w.Position == null || obj.Deleted)
            {
                Header.Text = "Nothing selected - left click an object, or right-click > Properties";
                foreach (var box in Boxes)
                    box.Text = "";
                ShowCarRow(false);
                ShowForestRows(false);
                ShowTableRows(false);
                FillFields(null);
                SetEnabled(false);
                CopyPositionButton.Enabled = CopyPoseButton.Enabled = false;
                return;
            }
            Header.Text = HeaderText(obj);
            var soundSource = obj.Source is SoundSourceObj;
            SetEnabled(!obj.IsTrackLocked || soundSource);
            CopyPositionButton.Enabled = CopyPoseButton.Enabled = true; // locked track too
            if (soundSource)
            {
                // Sound sources have a position and .sms files only.
                EditHeading.Enabled = EditPitch.Enabled = EditRoll.Enabled = false;
                EditStatus.Text = "File name = .sms file(s), comma separated";
            }
            else if (TdbSession.CanDeleteRoad(obj) && obj.IsTrackLocked)
                EditStatus.Text = "In the RDB, so locked (Z takes it out to move it). Del deletes the road and its line in the RDB";
            else if (obj.IsTrackLocked)
                EditStatus.Text = obj.Source is SoundRegionObj ? "Sound regions can't be changed yet (they need track database changes)"
                    : obj.Source is TrackObj ? "In the TDB, so locked: only the moving table rows and StaticDetailLevel can be changed (Z takes it out to move it)"
                    : "In the TDB, so locked: only StaticDetailLevel can be changed (Z takes it out to move it)";
            else if (obj.Source is TrackObj || obj.Source is DyntrackObj)
                EditStatus.Text = "Out of the TDB: position and rotation can be changed (moving table rows apply while it is in the TDB)";
            EditFileName.Text = w.FileName ?? "";
            EditX.Text = Exact(w.Position.X);
            EditY.Text = Exact(w.Position.Y);
            EditZ.Text = Exact(w.Position.Z);
            var hpr = ObjectSelection.HeadingPitchRoll(obj);
            EditHeading.Text = FilledHeading = hpr.X.ToString("0.###", Inv);
            EditPitch.Text = FilledPitch = hpr.Y.ToString("0.###", Inv);
            EditRoll.Text = FilledRoll = hpr.Z.ToString("0.###", Inv);
            if (w is CarSpawnerObj spawner)
            {
                ShowCarRow(true);
                EditCarFrequency.Text = spawner.CarFrequency.ToString("0.###", Inv);
                EditCarSpeed.Text = spawner.CarAvSpeed.ToString("0.###", Inv);
                EditCarList.Text = spawner.ListName ?? "";
                UpdateCarLabel();
            }
            else
            {
                ShowCarRow(false);
                EditCarFrequency.Text = EditCarSpeed.Text = EditCarList.Text = "";
            }
            if (w is ForestObj forest)
            {
                ShowForestRows(true);
                var f = ForestValues.Read(forest);
                EditTreeTexture.Text = f.TreeTexture ?? "";
                EditPopulation.Text = f.Population.ToString(Inv);
                EditScaleMin.Text = f.ScaleMin.ToString("0.###", Inv);
                EditScaleMax.Text = f.ScaleMax.ToString("0.###", Inv);
                EditAreaX.Text = f.AreaX.ToString("0.###", Inv);
                EditAreaZ.Text = f.AreaZ.ToString("0.###", Inv);
                EditTreeWidth.Text = f.TreeWidth.ToString("0.###", Inv);
                EditTreeHeight.Text = f.TreeHeight.ToString("0.###", Inv);
            }
            else
            {
                ShowForestRows(false);
                foreach (var box in new[] { EditTreeTexture, EditPopulation, EditScaleMin, EditScaleMax, EditAreaX, EditAreaZ, EditTreeWidth, EditTreeHeight })
                    box.Text = "";
            }
            foreach (var box in Boxes)
                box.BackColor = SystemColors.Window;
            if (w is TrackObj track)
                FillTable(obj, track);
            else
                ShowTableRows(false);
            FillTrackRows(obj);
            FillFields(obj);
        }

        /// <summary>P3: Sections and track profile (dynamic track) rows.</summary>
        void FillTrackRows(EditorObject obj)
        {
            var piece = obj?.Source is TrackObj || obj?.Source is DyntrackObj;
            var dyn = obj?.Source as DyntrackObj;
            SectionsLabel.Visible = SectionsGrid.Visible = SectionsNote.Visible = ProfileLabel.Visible = EditProfile.Visible = dyn != null;
            FillSectionsGrid(dyn);
            FilledSections = dyn != null ? SectionsText(dyn) : "";
            var locked = dyn != null && obj.IsTrackLocked;
            SectionsGrid.ReadOnly = locked;
            SectionsGrid.AllowUserToAddRows = !locked;
            SectionsGrid.AllowUserToDeleteRows = !locked;
            SectionsGrid.DefaultCellStyle.BackColor = locked ? SystemColors.Control : SystemColors.Window;
            SectionsNote.Text = locked
                ? "In the track database, so locked: Z takes it out, then the sections can be edited."
                : SectionsHelp();
            EditProfile.Items.Clear();
            FilledProfile = "";
            if (dyn != null)
            {
                // The route default is shown by its file id (TrackProfiles\TrProfile.stf = TrProfile), not a generic label.
                var defaultId = Viewer.EditorSelection?.DefaultDynProfileId(dyn.IsRoad);
                EditProfile.Items.Add(string.IsNullOrEmpty(defaultId) ? "(route default)" : defaultId);
                foreach (var name in Viewer.EditorSelection?.ProfileNames(dyn.IsRoad) ?? new List<string>())
                    EditProfile.Items.Add(name);
                var current = dyn.ShapeTemplate;
                var index = string.IsNullOrWhiteSpace(current) || current.Trim().Equals("DEFAULT", StringComparison.OrdinalIgnoreCase) ? 0
                    : EditProfile.Items.Cast<object>().ToList().FindIndex(i => string.Equals(i as string, current.Trim(), StringComparison.OrdinalIgnoreCase));
                if (index < 0) { EditProfile.Items.Add(current.Trim()); index = EditProfile.Items.Count - 1; }
                EditProfile.SelectedIndex = index;
                FilledProfile = EditProfile.SelectedItem as string;
                EditProfile.Enabled = !locked;
            }
            if (piece) GrowToFit();
        }

        // ---------------------------------------------------------------- P3: sections grid

        const int ColType = 0, ColLength = 1, ColAngle = 2, ColRadius = 3;

        DataGridView MakeSectionsGrid()
        {
            var grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                Height = 150,
                AllowUserToResizeRows = false,
                RowHeadersWidth = 30,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                SelectionMode = DataGridViewSelectionMode.CellSelect,
                EditMode = DataGridViewEditMode.EditOnEnter,
                BackgroundColor = SystemColors.Window,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
            };
            var type = new DataGridViewComboBoxColumn { HeaderText = "Type", FlatStyle = FlatStyle.Flat, DisplayStyleForCurrentCellOnly = true };
            type.Items.AddRange("Straight", "Curve");
            grid.Columns.Add(type);
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Length (m)" });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Angle (deg, + right)" });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Radius (m)" });
            grid.DefaultValuesNeeded += (s, e) =>
            {
                e.Row.Cells[ColType].Value = "Straight";
                e.Row.Cells[ColLength].Value = "50";
            };
            grid.CurrentCellDirtyStateChanged += (s, e) =>
            {
                if (grid.IsCurrentCellDirty && grid.CurrentCell is DataGridViewComboBoxCell) grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            grid.CellValueChanged += (s, e) => { if (!fillingSections && e.RowIndex >= 0) { SectionCellChanged(grid.Rows[e.RowIndex], e.ColumnIndex); UpdateDynPreview(); } };
            // User: the shape follows the values as they are typed; Apply makes the change.
            grid.EditingControlShowing += (s, e) =>
            {
                if (e.Control is TextBox box && !(box.Tag is string tag && tag == "ore-live"))
                {
                    box.Tag = "ore-live";
                    box.TextChanged += (s2, e2) =>
                    {
                        if (fillingSections || !grid.IsCurrentCellInEditMode || !grid.IsCurrentCellDirty) return;
                        var cell = grid.CurrentCell;
                        if (cell == null || cell.RowIndex < 0) return;
                        var text = box.Text.Trim();
                        if (text.Length == 0 || !float.TryParse(text, NumberStyles.Float, Inv, out _)) return;
                        grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
                    };
                }
            };
            grid.UserAddedRow += (s, e) => { if (SectionLimitReached(grid.Rows.Count - (grid.AllowUserToAddRows ? 1 : 0))) grid.AllowUserToAddRows = false; RowNumbers(grid); UpdateDynPreview(); };
            grid.UserDeletedRow += (s, e) => { if (!grid.ReadOnly) grid.AllowUserToAddRows = true; RowNumbers(grid); UpdateDynPreview(); };
            grid.DataError += (s, e) => e.ThrowException = false;
            return grid;
        }

        /// <summary>Settings > Track maxDynTrackSections (empty = no limit).</summary>
        static bool SectionLimitReached(int rows)
        {
            var limit = ORE.PlaceTool.ApplySectionLimit();
            return limit > 0 && rows >= limit;
        }

        static string SectionsHelp()
        {
            var limit = ORE.PlaceTool.ApplySectionLimit();
            return "Type, then Length, or Angle and Radius. A curve's Length changes its angle. "
                + (limit > 0 ? "Up to " + limit + " rows" : "Any number of rows (no limit set)")
                + "; select a row + Del removes it. The new shape shows in the 3D view as you type (lime band); Apply makes the change.";
        }

        static void RowNumbers(DataGridView grid)
        {
            for (var i = 0; i < grid.Rows.Count; i++)
                grid.Rows[i].HeaderCell.Value = grid.Rows[i].IsNewRow ? "" : (i + 1).ToString(Inv);
        }

        static float? CellFloat(DataGridViewRow row, int column)
        {
            var text = Convert.ToString(row.Cells[column].Value, Inv)?.Trim();
            return !string.IsNullOrEmpty(text) && float.TryParse(text, NumberStyles.Float, Inv, out var v) ? v : (float?)null;
        }

        static bool IsCurveRow(DataGridViewRow row) => string.Equals(row.Cells[ColType].Value as string, "Curve", StringComparison.OrdinalIgnoreCase);

        /// <summary>Keeps a row consistent: a straight has only a length; a curve's length = |angle| x radius.</summary>
        void SectionCellChanged(DataGridViewRow row, int column)
        {
            fillingSections = true;
            try
            {
                var curve = IsCurveRow(row);
                var length = CellFloat(row, ColLength);
                var angle = CellFloat(row, ColAngle);
                var radius = CellFloat(row, ColRadius);
                if (column == ColType && curve)
                {
                    if (!radius.HasValue || radius <= 0) radius = 300;
                    if (!angle.HasValue || angle == 0) angle = length.HasValue && length > 0 ? Microsoft.Xna.Framework.MathHelper.ToDegrees(length.Value / radius.Value) : 10;
                    row.Cells[ColAngle].Value = angle.Value.ToString("0.####", Inv);
                    row.Cells[ColRadius].Value = radius.Value.ToString("0.###", Inv);
                }
                if (curve && column == ColLength && length.HasValue && length > 0 && radius.HasValue && radius > 0)
                {
                    var sign = angle.HasValue && angle < 0 ? -1 : 1;
                    row.Cells[ColAngle].Value = (sign * Microsoft.Xna.Framework.MathHelper.ToDegrees(length.Value / radius.Value)).ToString("0.####", Inv);
                }
                if (curve)
                {
                    angle = CellFloat(row, ColAngle);
                    radius = CellFloat(row, ColRadius);
                    if (angle.HasValue && radius.HasValue)
                        row.Cells[ColLength].Value = (Math.Abs(Microsoft.Xna.Framework.MathHelper.ToRadians(angle.Value)) * radius.Value).ToString("0.###", Inv);
                }
                else if (column == ColType)
                {
                    row.Cells[ColAngle].Value = null;
                    row.Cells[ColRadius].Value = null;
                }
                row.Cells[ColAngle].ReadOnly = row.Cells[ColRadius].ReadOnly = !curve || SectionsGrid.ReadOnly;
                row.Cells[ColAngle].Style.BackColor = row.Cells[ColRadius].Style.BackColor = curve ? Color.Empty : SystemColors.Control;
                foreach (DataGridViewCell cell in row.Cells) cell.ErrorText = "";
            }
            finally
            {
                fillingSections = false;
            }
        }

        /// <summary>Live preview of the grid's sections in the 3D view (no change made; Apply makes it).</summary>
        void UpdateDynPreview()
        {
            var selection = Viewer.EditorSelection;
            var obj = EditTarget;
            if (selection == null) return;
            if (obj == null || !(obj.Source is DyntrackObj) || obj.IsTrackLocked)
            {
                selection.ClearDynPreview();
                return;
            }
            var text = GridSectionsText(out var problem, false);
            if (text == null)
            {
                EditStatus.Text = problem;
                return;
            }
            if (Normalise(text) == Normalise(FilledSections))
            {
                selection.ClearDynPreview();
                EditStatus.Text = "";
                return;
            }
            var sections = ParseSections(text, out var why);
            if (sections == null)
            {
                EditStatus.Text = why;
                return;
            }
            var previewProblem = selection.SetDynPreview(obj, sections);
            EditStatus.Text = previewProblem != null ? "Preview: " + previewProblem
                : string.Format(Inv, "Preview: {0:0.##} m (not applied yet; Apply makes the change)", sections.Sum(x => x.Length));
        }

        void FillSectionsGrid(DyntrackObj dyn)
        {
            Viewer.EditorSelection?.ClearDynPreview();
            fillingSections = true;
            try
            {
                SectionsGrid.Rows.Clear();
                if (dyn?.trackSections == null) return;
                foreach (var s in dyn.trackSections)
                {
                    if (s.UiD >= 1000000 || s.param1 == 0) continue;
                    var curve = s.isCurved != 0;
                    var index = SectionsGrid.Rows.Add(curve ? "Curve" : "Straight",
                        (curve ? Math.Abs(s.param1) * s.param2 : s.param1).ToString("0.###", Inv),
                        curve ? Microsoft.Xna.Framework.MathHelper.ToDegrees(s.param1).ToString("0.####", Inv) : null,
                        curve ? s.param2.ToString("0.###", Inv) : null);
                    var row = SectionsGrid.Rows[index];
                    row.Cells[ColAngle].ReadOnly = row.Cells[ColRadius].ReadOnly = !curve;
                    row.Cells[ColAngle].Style.BackColor = row.Cells[ColRadius].Style.BackColor = curve ? Color.Empty : SystemColors.Control;
                }
                RowNumbers(SectionsGrid);
            }
            finally
            {
                fillingSections = false;
            }
            SectionsGrid.AllowUserToAddRows = !SectionLimitReached(SectionsGrid.Rows.Count);
        }

        /// <summary>The grid as the sections text (same form as SectionsText), or null with the reason.</summary>
        string GridSectionsText(out string problem, bool endEdit = true)
        {
            problem = null;
            if (endEdit) SectionsGrid.EndEdit();
            var lines = new List<string>();
            foreach (DataGridViewRow row in SectionsGrid.Rows)
            {
                if (row.IsNewRow) continue;
                foreach (DataGridViewCell cell in row.Cells) cell.ErrorText = "";
                if (IsCurveRow(row))
                {
                    var angle = CellFloat(row, ColAngle);
                    var radius = CellFloat(row, ColRadius);
                    if (!angle.HasValue || angle == 0) { row.Cells[ColAngle].ErrorText = "angle needed"; problem = "row " + (row.Index + 1) + ": a curve needs an angle"; return null; }
                    if (!radius.HasValue || radius <= 0) { row.Cells[ColRadius].ErrorText = "radius needed"; problem = "row " + (row.Index + 1) + ": a curve needs a radius above 0"; return null; }
                    lines.Add(string.Format(Inv, "curve {0:0.####} {1:0.###}", angle.Value, radius.Value));
                }
                else
                {
                    var length = CellFloat(row, ColLength);
                    if (!length.HasValue || length <= 0) { row.Cells[ColLength].ErrorText = "length needed"; problem = "row " + (row.Index + 1) + ": a straight needs a length above 0"; return null; }
                    lines.Add(string.Format(Inv, "straight {0:0.###}", length.Value));
                }
            }
            return string.Join(Environment.NewLine, lines);
        }

        static string SectionsText(DyntrackObj dyn)
        {
            var lines = new List<string>();
            if (dyn.trackSections != null)
                foreach (var s in dyn.trackSections)
                {
                    if (s.UiD >= 1000000 || s.param1 == 0) continue;
                    lines.Add(s.isCurved != 0
                        ? string.Format(Inv, "curve {0:0.####} {1:0.###}", Microsoft.Xna.Framework.MathHelper.ToDegrees(s.param1), s.param2)
                        : string.Format(Inv, "straight {0:0.###}", s.param1));
                }
            return string.Join(Environment.NewLine, lines);
        }

        static string Normalise(string text) => string.Join("\n", (text ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()));

        /// <summary>Sections typed in the box, or null (with the reason) when they can't be read.</summary>
        static List<ORE.TrackDb.DynSection> ParseSections(string text, out string problem)
        {
            problem = null;
            var list = new List<ORE.TrackDb.DynSection>();
            foreach (var raw in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = raw.Trim().Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) continue;
                var kind = parts[0].ToLowerInvariant();
                if (kind.StartsWith("s") && parts.Length >= 2 && float.TryParse(parts[1], NumberStyles.Float, Inv, out var length) && length > 0)
                    list.Add(ORE.TrackDb.DynSection.Straight(length));
                else if (kind.StartsWith("c") && parts.Length >= 3 && float.TryParse(parts[1], NumberStyles.Float, Inv, out var angle) && angle != 0
                    && float.TryParse(parts[2], NumberStyles.Float, Inv, out var radius) && radius > 0)
                    list.Add(ORE.TrackDb.DynSection.Arc(Microsoft.Xna.Framework.MathHelper.ToRadians(angle), radius));
                else
                {
                    problem = "can't read \"" + raw.Trim() + "\" (straight <length> or curve <angle> <radius>)";
                    return null;
                }
            }
            if (list.Count == 0) problem = "no sections";
            else if (ORE.TrackDb.DynamicTrackBlocks.TooMany(list.Count)) problem = "a dynamic track has at most " + ORE.TrackDb.DynamicTrackBlocks.MaxSections + " sections (Settings > Track > Max sections per dynamic track)";
            return problem == null ? list : null;
        }

        /// <summary>Revert: the object back to its saved (.w file) values, in the 3D view too.</summary>
        /// <summary>The property table: values from the object's .w text (or its pasted block) with the unsaved edits over them.</summary>
        void FillFields(EditorObject obj)
        {
            // Typing goes on in the same row after an Apply with Enter.
            var current = FieldsGrid.ContainsFocus ? FieldsGrid.CurrentRow?.Cells[0].Value as string : null;
            FieldsGrid.Rows.Clear();
            FieldTexts = null;
            FlagsRow = GradeRow = null;
            var w = obj?.Source;
            if (w != null && !obj.Deleted && !obj.IsSound)
            {
                FlagsRow = AddValueRow("Static flags (hex)", w.StaticFlags.ToString("X8", Inv), "StaticFlags of the object, 8 hex digits", obj.IsTrackLocked);
                if (w is TrackObj || w is DyntrackObj)
                {
                    var grade = ObjectSelection.GradeOf(obj);
                    FilledGrade = grade.HasValue ? ORE.GradeUnits.BoxText(grade.Value) : "";
                    GradeRow = AddValueRow("Grade (" + ORE.GradeUnits.Label + ")", FilledGrade,
                        "Grade of the track (first section), in the unit chosen in Settings > Track, or typed as 1 in 80 (-1 in 80 = down, level); Apply sets the pitch", obj.IsTrackLocked);
                }
            }
            if (w != null && !obj.Deleted && !obj.IsSound)
            {
                try
                {
                    var text = WorldEdits.AddedBlockText(obj.TileX, obj.TileZ, w.UID)
                        ?? WorldFileWriter.ObjectBlockText(Path.Combine(Viewer.Simulator.RoutePath, "WORLD", obj.WorldFileName), w.UID);
                    FieldTexts = WorldFileWriter.FieldValues(text);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                if (FieldTexts != null && FieldTexts.Count > 0)
                {
                    foreach (var edited in WorldFields.Of(w) ?? new Dictionary<string, string>()) FieldTexts[edited.Key] = edited.Value;
                    FieldTexts["StaticFlags"] = w.StaticFlags.ToString("x8", Inv);
                    foreach (var row in FieldRow.For(w, FieldTexts.Keys))
                    {
                        FieldTexts.TryGetValue(row.Block, out var values);
                        var shown = row.Shown(values);
                        var i = FieldsGrid.Rows.Add(row.Label, shown);
                        if (row.Choices != null)
                        {
                            var combo = new DataGridViewComboBoxCell { FlatStyle = FlatStyle.Flat };
                            combo.Items.AddRange(row.Choices.Select(c => (object)c.Text).ToArray());
                            FieldsGrid.Rows[i].Cells[1] = combo;
                            combo.Value = shown;
                        }
                        FieldsGrid.Rows[i].Tag = (row, shown);
                        FieldsGrid.Rows[i].Cells[0].ToolTipText = FieldsGrid.Rows[i].Cells[1].ToolTipText = row.Help;
                    }
                }
            }
            var any = FieldsGrid.Rows.Count > 0;
            FieldsLabel.Visible = FieldsGrid.Visible = any;
            if (any) ApplyButton.Enabled = true; // locked track has this table only
            if (any) FieldsGrid.Height = FieldsGrid.ColumnHeadersHeight + FieldsGrid.Rows.Cast<DataGridViewRow>().Sum(r => r.Height) + 4;
            if (any) GrowToFit();
            var again = current == null ? null : FieldsGrid.Rows.Cast<DataGridViewRow>().FirstOrDefault(r => current.Equals(r.Cells[0].Value));
            if (again != null) FieldsGrid.CurrentCell = again.Cells[1];
        }

        /// <summary>A row of the property table that is not a WorldFields one; grey when it can't be changed.</summary>
        DataGridViewRow AddValueRow(string label, string value, string help, bool locked)
        {
            var row = FieldsGrid.Rows[FieldsGrid.Rows.Add(label, value)];
            row.Cells[0].ToolTipText = row.Cells[1].ToolTipText = help + (locked ? ". Locked while the track is in the TDB / RDB (Z takes it out)" : "");
            row.Cells[1].ReadOnly = locked;
            if (locked) row.Cells[1].Style.ForeColor = SystemColors.GrayText;
            return row;
        }

        static string CellText(DataGridViewRow row) => (Convert.ToString(row.Cells[1].Value, Inv) ?? "").Trim();

        /// <summary>Changed rows of the property table: flags go into the static flags, the rest into the edited fields.</summary>
        bool ReadFields(WorldObject w, ref uint flags, out Dictionary<string, string> fields)
        {
            fields = null;
            FieldsGrid.EndEdit();
            var texts = new Dictionary<string, string>(FieldTexts ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
            foreach (DataGridViewRow gridRow in FieldsGrid.Rows)
            {
                if (gridRow.Tag == null) continue; // static flags, grade
                var (row, before) = ((FieldRow, string))gridRow.Tag;
                var now = CellText(gridRow);
                if (now == before) continue;
                var isFlags = row.Block == "StaticFlags";
                texts.TryGetValue(row.Block, out var values);
                var changed = row.Changed(isFlags ? flags.ToString("x8", Inv) : values, now, out var problem);
                if (changed == null) { EditStatus.Text = problem; return false; }
                if (isFlags) { flags = uint.Parse(changed, NumberStyles.HexNumber, Inv); continue; }
                texts[row.Block] = changed;
                if (values == null && row.Block == "StaticDetailLevel") values = w.StaticDetailLevel.ToString(Inv); // none in the file: Undo gives it the level it was under
                // The value as it was goes into the state before the change, so an Undo after a save writes it back.
                if (values != null && WorldFields.Of(w)?.ContainsKey(row.Block) != true) WorldFields.Set(w, WorldFields.With(WorldFields.Of(w), row.Block, values));
                fields = WorldFields.With(fields ?? WorldFields.Of(w), row.Block, changed);
            }
            return true;
        }

        void Revert()
        {
            var obj = EditTarget;
            var selection = Viewer.EditorSelection;
            if (obj == null || selection == null)
                return;
            if (obj.Source is TrackObj)
            {
                var revertedTables = TurntableEdits.RevertAll();
                Fill(obj);
                EditStatus.Text = revertedTables ? "turntables.dat back as saved" : "No unsaved turntables.dat changes to revert";
                return;
            }
            if (obj.Source is SoundSourceObj sound)
            {
                var reverted = WorldSoundEdits.RevertSource(sound, obj.TileX, obj.TileZ);
                Fill(obj);
                EditStatus.Text = reverted ? "Back to the saved values" : "No unsaved changes to revert";
                return;
            }
            if (selection.RevertToSaved(obj))
            {
                Fill(obj);
                EditStatus.Text = "Back to the saved values";
            }
            else
            {
                Fill(obj);
                EditStatus.Text = "No unsaved changes to revert";
            }
        }

        /// <summary>Sound source: .sms file(s) and position, written to the .ws by File > Save.</summary>
        void ApplySoundEdit(EditorObject obj, SoundSourceObj sound)
        {
            var ok = ReadFloat(EditX, out var x) & ReadFloat(EditY, out var y) & ReadFloat(EditZ, out var z);
            var files = EditFileName.Text.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(f => f.Trim().Trim('"')).Where(f => f.Length > 0).ToList();
            if (files.Count == 0 || files.Any(f => f.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
            {
                EditFileName.BackColor = Color.MistyRose;
                ok = false;
            }
            if (!ok)
            {
                EditStatus.Text = "Fix the red boxes";
                return;
            }
            if (files.SequenceEqual(sound.SoundFiles) && x == sound.Position.X && y == sound.Position.Y && z == sound.Position.Z)
                return;
            var error = WorldSoundEdits.SetSource(sound, obj.TileX, obj.TileZ, new Microsoft.Xna.Framework.Vector3(x, y, z), files);
            Fill(obj);
            if (error != null)
                EditStatus.Text = "Not applied: " + error;
            else if (obj.Source is SoundSourceObj updated && updated.SoundFilePaths.Any(p => p.EndsWith(" - missing", StringComparison.Ordinal)))
                EditStatus.Text = "Applied - .sms file not found in the route or base SOUND folder";
            else
                EditStatus.Text = "Applied";
        }

        static string Exact(float value) => value.ToString("R", Inv);

        static bool ReadFloat(TextBox box, out float value)
        {
            var text = box.Text.Trim();
            if (float.TryParse(text, NumberStyles.Float, Inv, out value) || float.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value))
            {
                if (!float.IsNaN(value) && !float.IsInfinity(value))
                    return true;
            }
            box.BackColor = Color.MistyRose;
            return false;
        }

        /// <summary>The property table of track in the TDB / RDB (StaticDetailLevel, which the databases do not hold). False = a wrong value.</summary>
        bool ApplyLockedFields(EditorObject obj, out bool changed)
        {
            changed = false;
            var flags = obj.Source.StaticFlags;
            if (!ReadFields(obj.Source, ref flags, out var fields)) return false;
            if (fields == null) return true;
            changed = true;
            Viewer.EditorSelection.ApplyFields(obj, fields);
            EditStatus.Text = "Applied - Ctrl+S saves";
            return true;
        }

        void ApplyEdit()
        {
            var obj = EditTarget;
            var selection = Viewer.EditorSelection;
            if (obj == null || selection == null)
                return;
            if (obj.Source is SoundSourceObj sound)
            {
                ApplySoundEdit(obj, sound);
                return;
            }
            if (obj.Source is TrackObj track && obj.IsTrackLocked)
            {
                // In the TDB: only the moving table rows and StaticDetailLevel can change.
                if (!ApplyLockedFields(obj, out var changed)) return;
                if (!changed || TableKind.SelectedIndex > 0 || TurntableEdits.Find(obj.WorldFileName, (int)track.UID) != null)
                    ApplyTableEdit(obj, track);
                return;
            }
            if (obj.IsTrackLocked)
            {
                ApplyLockedFields(obj, out _);
                return;
            }
            // P3: changed dynamic track sections replace the Dyntrack (other boxes are not applied with it).
            string gridProblem = null;
            var gridText = obj.Source is DyntrackObj ? GridSectionsText(out gridProblem) : null;
            if (obj.Source is DyntrackObj && gridText == null)
            {
                EditStatus.Text = gridProblem;
                return;
            }
            var profileChosen = obj.Source is DyntrackObj ? EditProfile.SelectedItem as string : null;
            var profileChanged = obj.Source is DyntrackObj && profileChosen != FilledProfile;
            if (obj.Source is DyntrackObj && (Normalise(gridText) != Normalise(FilledSections) || profileChanged))
            {
                var sections = ParseSections(gridText, out var why);
                if (sections == null)
                {
                    EditStatus.Text = why;
                    return;
                }
                // "" = route default; null keeps the object's own profile.
                var profile = profileChanged ? (EditProfile.SelectedIndex <= 0 ? "" : profileChosen) : null;
                var problem = selection.ReplaceDynamic(obj, sections, profile);
                if (problem != null)
                {
                    EditStatus.Text = problem;
                    return;
                }
                var minRadius = ORE.EditorSettings.Current.GetFloat("flexMinRadius", 150f);
                EditStatus.Text = sections.Any(c => c.Curve && c.R < minRadius)
                    ? "Applied - a curve is under the minimum radius (" + minRadius.ToString("0", Inv) + " m); allowed" : "Applied (new dynamic track, one undo step)";
                return;
            }
            var ok = ReadFloat(EditX, out var x) & ReadFloat(EditY, out var y) & ReadFloat(EditZ, out var z)
                & ReadFloat(EditHeading, out var heading) & ReadFloat(EditPitch, out var pitch) & ReadFloat(EditRoll, out var roll);
            FieldsGrid.EndEdit();
            var flagsText = FlagsRow == null ? obj.Source.StaticFlags.ToString("X8", Inv) : CellText(FlagsRow);
            if (flagsText.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                flagsText = flagsText.Substring(2);
            if (!uint.TryParse(flagsText, NumberStyles.HexNumber, Inv, out var flags))
            {
                FlagsRow.Cells[1].Style.BackColor = Color.MistyRose;
                ok = false;
            }
            (float, float, string)? carSpawner = null;
            if (obj.Source is CarSpawnerObj)
            {
                var carOk = ReadFloat(EditCarFrequency, out var frequency) & ReadFloat(EditCarSpeed, out var speed);
                if (carOk && frequency <= 0) { EditCarFrequency.BackColor = Color.MistyRose; carOk = false; }
                if (carOk && speed <= 0) { EditCarSpeed.BackColor = Color.MistyRose; carOk = false; }
                ok &= carOk;
                carSpawner = (frequency, speed, EditCarList.Text.Trim());
            }
            ForestValues forestValues = null;
            if (obj.Source is ForestObj)
            {
                var forestOk = ReadFloat(EditScaleMin, out var scaleMin) & ReadFloat(EditScaleMax, out var scaleMax)
                    & ReadFloat(EditAreaX, out var areaX) & ReadFloat(EditAreaZ, out var areaZ)
                    & ReadFloat(EditTreeWidth, out var treeWidth) & ReadFloat(EditTreeHeight, out var treeHeight);
                if (!int.TryParse(EditPopulation.Text.Trim(), NumberStyles.Integer, Inv, out var population) || population < 0)
                {
                    EditPopulation.BackColor = Color.MistyRose;
                    forestOk = false;
                }
                foreach (var (box, value) in new[] { (EditScaleMin, scaleMin), (EditScaleMax, scaleMax), (EditAreaX, areaX), (EditAreaZ, areaZ), (EditTreeWidth, treeWidth), (EditTreeHeight, treeHeight) })
                    if (forestOk && value <= 0)
                    {
                        box.BackColor = Color.MistyRose;
                        forestOk = false;
                    }
                if (forestOk && scaleMin > scaleMax)
                {
                    EditScaleMax.BackColor = Color.MistyRose;
                    forestOk = false;
                }
                var texture = EditTreeTexture.Text.Trim().Trim('"');
                if ((texture.Length == 0 && ((ForestObj)obj.Source).TreeTexture != null) || texture.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                {
                    EditTreeTexture.BackColor = Color.MistyRose;
                    forestOk = false;
                }
                ok &= forestOk;
                forestValues = new ForestValues
                {
                    TreeTexture = texture.Length == 0 ? null : texture, Population = population, ScaleMin = scaleMin, ScaleMax = scaleMax,
                    AreaX = areaX, AreaZ = areaZ, TreeWidth = treeWidth, TreeHeight = treeHeight,
                };
            }
            var fileName = EditFileName.Text.Trim();
            if (fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                EditFileName.BackColor = Color.MistyRose;
                ok = false;
            }
            if (!ok)
            {
                EditStatus.Text = "Fix the red boxes";
                return;
            }
            if (!ReadFields(obj.Source, ref flags, out var otherFields)) return;
            // Only touch the rotation when one of its boxes was changed (keeps an untouched Matrix3x3 as it is).
            var rotationChanged = EditHeading.Text.Trim() != FilledHeading || EditPitch.Text.Trim() != FilledPitch || EditRoll.Text.Trim() != FilledRoll;
            // P3: a typed grade sets the pitch.
            if (GradeRow != null && CellText(GradeRow) != FilledGrade)
            {
                if (!ORE.GradeUnits.TryParse(CellText(GradeRow), out var gradeRise))
                {
                    GradeRow.Cells[1].Style.BackColor = Color.MistyRose;
                    EditStatus.Text = "Fix the red boxes";
                    return;
                }
                var newPitch = ObjectSelection.PitchForGrade(obj, gradeRise);
                if (newPitch.HasValue)
                {
                    pitch = newPitch.Value;
                    rotationChanged = true;
                }
            }
            selection.ApplyEdit(obj, fileName, new Microsoft.Xna.Framework.Vector3(x, y, z),
                rotationChanged ? new Microsoft.Xna.Framework.Vector3(heading, pitch, roll) : (Microsoft.Xna.Framework.Vector3?)null, flags, carSpawner, forestValues, otherFields);
            if (forestValues?.TreeTexture != null && !File.Exists(Path.Combine(Viewer.Simulator.RoutePath, "TEXTURES", forestValues.TreeTexture)))
                EditStatus.Text = "Applied - tree texture not found in the route's TEXTURES folder";
            if (obj.ShapePath != null && !obj.ShapeExists)
                EditStatus.Text = "Applied - shape file not found";
        }
    }
}
