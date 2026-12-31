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
//   2026-12-31 04:47 UTC  User: as narrow as the Position window: moving table, car and forest values are rows of the property table, the table
//                         offset rows are gone (the offsets come from the shape and stay as they are in turntables.dat). Copy Pos, Copy Pos/Rot,
//                         Paste Pos/Rot. The "Applied" message stays.
//   2026-12-31 04:56 UTC  User: the file name of track is shown without the way to it; the way is put in and kept silently. The file name of track can be a shape of the route (TrackShapeName.cs), in the TDB / RDB too; button ... .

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
        readonly Button ApplyButton, RevertButton, FromShapeButton, CopyPositionButton, CopyPoseButton, PasteButton, BrowseButton;
        readonly Label EditStatus;
        int ShownTableVersion = -1;
        int ShownTdbVersion = -1;
        static readonly string[] TableKindNames = { "No", "Turntable", "Transfer table" };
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

        TextBox[] Boxes => new[] { EditFileName, EditX, EditY, EditZ, EditHeading, EditPitch, EditRoll };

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
        /// <summary>Moving table rows (turntables.dat) of a track piece, or null.</summary>
        DataGridViewRow TableKind, TableAnimation, TableShape, TableSize, TableExtra;
        /// <summary>Not shown: from turntables.dat, or from the shape for a table that is not in it yet.</summary>
        float TableX, TableY, TableZ;
        string FilledTable;
        /// <summary>Car spawner and forest rows, by their label in AddCarRows / AddForestRows.</summary>
        readonly Dictionary<string, DataGridViewRow> ValueRows = new Dictionary<string, DataGridViewRow>();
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
            Font = new Font("Segoe UI", 8.25f);
            Size = new Size(280, 460);
            MinimumSize = new Size(240, 200);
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

            Header = new Label { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(4, 4, 4, 0), Text = "Nothing selected" };

            EditFileName = EditBox();
            EditX = EditBox(); EditY = EditBox(); EditZ = EditBox();
            EditHeading = EditBox(); EditPitch = EditBox(); EditRoll = EditBox();
            var tips = new ToolTip();
            SectionsGrid = MakeSectionsGrid();
            SectionsLabel = new Label { Text = "Sections", AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Top, Margin = new Padding(3, 6, 3, 0) };
            ProfileLabel = new Label { Text = "Track profile", AutoSize = true, Anchor = AnchorStyles.Left };
            EditProfile = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
            tips.SetToolTip(EditProfile, "Track profile used to draw this dynamic track (route TrackProfiles folder; ShapeTemplate in the .w)");
            SectionsNote = new Label { AutoSize = true, ForeColor = SystemColors.GrayText, Text = SectionsHelp() };
            tips.SetToolTip(SectionsNote, "Type, then Length, or Angle and Radius (metres, degrees). A curve's Length changes its angle.\nThe new shape shows in the 3D view as you type (lime band); Apply makes the change.");
            ApplyButton = new Button { Text = "Apply", AutoSize = true, Margin = new Padding(0, 2, 2, 0) };
            RevertButton = new Button { Text = "Revert", AutoSize = true, Margin = new Padding(0, 2, 2, 0) };
            new ToolTip().SetToolTip(RevertButton, "Revert to saved: put the object back as it is in the .w file (Esc only resets the boxes). Undo brings the edit back.");
            FromShapeButton = new Button { Text = "From shape", AutoSize = true, Margin = new Padding(0, 2, 0, 0) };
            new ToolTip().SetToolTip(FromShapeButton, "Fill the moving table rows from the track piece's shape: the animated part, its offset (not shown), and the size from tsection.dat");
            FromShapeButton.Click += (s, e) => FillTableFromShape();
            ApplyButton.Click += (s, e) => ApplyEdit();
            RevertButton.Click += (s, e) => Revert();
            EditStatus = new Label { AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Top, ForeColor = Color.DarkRed, Padding = new Padding(0, 6, 0, 0) };

            EditPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, Padding = new Padding(4), AutoScroll = true };
            EditPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            for (var i = 0; i < 3; i++)
                EditPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.3f));
            BrowseButton = new Button { Text = "...", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0), Visible = false };
            tips.SetToolTip(BrowseButton, "Choose a shape from the route's SHAPES folder or from GLOBAL\\SHAPES");
            BrowseButton.Click += (s, e) => BrowseTrackShape();
            FileRow = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0) };
            FileRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            FileRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            FileRow.Controls.Add(EditFileName, 0, 0);
            FileRow.Controls.Add(BrowseButton, 1, 0);
            FileTip = tips;
            EditRow(0, "File", FileRow, null, null, 3);
            tips.SetToolTip(EditRow(1, "X Y Z", EditX, EditY, EditZ, 1), "Position in the tile, metres");
            tips.SetToolTip(EditRow(2, "H P R", EditHeading, EditPitch, EditRoll, 1), "Heading (compass), pitch and roll, degrees");
            Button Small(string text, string tip, Action click)
            {
                var b = new Button { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 1, 2, 1) };
                tips.SetToolTip(b, tip);
                b.Click += (s, e) => click();
                return b;
            }
            CopyPositionButton = Small("Copy Pos", "Copy the object's position (applied values), also to the Windows clipboard as text", () => CopyPose(false));
            CopyPoseButton = Small("Copy Pos/Rot", "Copy the object's position and heading, pitch, roll (applied values), also to the Windows clipboard as text", () => CopyPose(true));
            PasteButton = Small("Paste Pos/Rot", "Put this object at what was copied: the position, and the rotation when that was copied too. One Undo step", PastePose);
            var copyButtons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0), Dock = DockStyle.Fill };
            copyButtons.Controls.AddRange(new Control[] { CopyPositionButton, CopyPoseButton, PasteButton });
            AddWide(copyButtons, 3);
            FieldsGrid = new FieldsTable(ApplyEdit)
            {
                AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false, RowHeadersVisible = false, Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 2), ScrollBars = ScrollBars.None, RowTemplate = { Height = 21 },
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = SystemColors.Window, EditMode = DataGridViewEditMode.EditOnEnter,
            };
            FieldsGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Property", ReadOnly = true, FillWeight = 55, SortMode = DataGridViewColumnSortMode.NotSortable });
            FieldsGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Value", FillWeight = 45, SortMode = DataGridViewColumnSortMode.NotSortable });
            FieldsGrid.DataError += (s, e) => e.ThrowException = false;
            FieldsGrid.CellValueChanged += (s, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex != 1) return;
                var row = FieldsGrid.Rows[e.RowIndex];
                row.Cells[1].Style.BackColor = Color.Empty;
                if (row == TableKind) ShowTableRows();
                else if (ValueRows.TryGetValue(CarSpeed, out var speed) && row == speed) UpdateCarLabel();
            };
            // The rows of a moving table come and go as soon as its kind is chosen.
            FieldsGrid.CurrentCellDirtyStateChanged += (s, e) =>
            {
                if (FieldsGrid.IsCurrentCellDirty && FieldsGrid.CurrentCell is DataGridViewComboBoxCell cell && cell.OwningRow == TableKind) FieldsGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            AddWide(FieldsGrid, 4);
            AddWide(SectionsLabel, 5);
            AddWide(SectionsGrid, 6);
            AddWide(SectionsNote, 7);
            EditRow(8, ProfileLabel, EditProfile, null, null, 3);
            var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0), Dock = DockStyle.Fill };
            buttons.Controls.AddRange(new Control[] { ApplyButton, RevertButton, FromShapeButton });
            AddWide(buttons, 9);
            AddWide(EditStatus, 10);
            void Wrap()
            {
                Header.MaximumSize = new Size(Math.Max(100, ClientSize.Width), 0);
                EditStatus.MaximumSize = SectionsNote.MaximumSize = new Size(Math.Max(100, EditPanel.ClientSize.Width - EditPanel.Padding.Horizontal - 6), 0);
            }
            EditPanel.ClientSizeChanged += (s, e) => Wrap();

            Controls.Add(EditPanel);
            Controls.Add(Header);
            SetEnabled(false);
            FromShapeButton.Visible = false;
            Wrap();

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

        /// <summary>Paste Pos/Rot: what was copied, onto the shown object.</summary>
        void PastePose()
        {
            var clip = ObjectSelection.PoseClip;
            if (EditTarget == null || Viewer.EditorSelection == null) return;
            if (!clip.HasPosition && !clip.HasRotation) { EditStatus.Text = "Nothing copied yet: Copy Pos or Copy Pos/Rot first"; return; }
            var target = EditTarget;
            var (changed, _) = Viewer.EditorSelection.PastePose(new[] { target });
            var text = changed == 0 ? target.IsTrackLocked ? "Not pasted: in the TDB / RDB, so locked (Z takes it out to move it)" : "Not pasted: this object can't be moved there"
                : clip.HasPosition && clip.HasRotation ? "Position and rotation pasted" : clip.HasPosition ? "Position pasted (no rotation was copied)" : "Rotation pasted (no position was copied)";
            ShownVersion = -1;
            RefreshFromSelection();
            EditStatus.Text = text;
        }

        readonly TableLayoutPanel FileRow;
        readonly ToolTip FileTip;

        /// <summary>The button ... of track: a shape of the route, or one of GLOBAL\SHAPES.</summary>
        void BrowseTrackShape()
        {
            var route = Viewer.Simulator.RoutePath;
            using (var dialog = new OpenFileDialog
            {
                Title = "Track shape", Filter = "Shapes (*.s)|*.s", CheckFileExists = true, RestoreDirectory = true,
                InitialDirectory = ORE.Formats.MstsReferenceStore.ShapesFolder(route) ?? ORE.Formats.MstsReferenceStore.GlobalShapesFolder(route) ?? "",
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                var name = TrackShapeName.Resolve(dialog.FileName, route, out var problem);
                if (name == null) { EditStatus.Text = problem; return; }
                ShowFileName(name);
                EditStatus.Text = "Apply to change the shape";
            }
        }

        /// <summary>The FileName behind the box: for track the box has the name only, without the way to a shape of the route.</summary>
        string FileNameBehind = "";

        void ShowFileName(string name)
        {
            FileNameBehind = name;
            var track = EditTarget?.Source is TrackObj;
            EditFileName.Text = track ? BareName(name) : name;
            FileTip.SetToolTip(EditFileName, !track || name.Length == 0 ? name : BareName(name) == name ? "From GLOBAL\\SHAPES" : "Not from GLOBAL\\SHAPES: a shape of the route");
        }

        static string BareName(string name) => name.Substring(name.LastIndexOfAny(new[] { '/', '\\' }) + 1);

        /// <summary>The typed file name as the .w file gets it; for track the way to a shape of the route is put in. False = no such name.</summary>
        bool ReadFileName(EditorObject obj, out string name)
        {
            name = EditFileName.Text.Trim();
            // Not typed over: what is behind the box, which "..." may have changed.
            if (name == (obj.Source is TrackObj ? BareName(FileNameBehind) : FileNameBehind).Trim()) { name = FileNameBehind; return true; }
            string problem = null;
            if (obj.Source is TrackObj) name = TrackShapeName.Resolve(name, Viewer.Simulator.RoutePath, out problem);
            else if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) problem = "Fix the red boxes";
            if (problem == null) return true;
            EditFileName.BackColor = Color.MistyRose;
            EditStatus.Text = problem;
            return false;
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
            // The scroll bar of a longer object before this one goes.
            if (EditPanel.VerticalScroll.Visible || EditPanel.HorizontalScroll.Visible)
            {
                var at = EditPanel.AutoScrollPosition;
                EditPanel.AutoScroll = false;
                EditPanel.AutoScroll = true;
                EditPanel.AutoScrollPosition = new Point(-at.X, -at.Y);
            }
        }

        TextBox EditBox()
        {
            var box = new TextBox { Dock = DockStyle.Fill, Font = new Font("Consolas", 8.25f), Margin = new Padding(0, 1, 2, 1) };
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

        Label EditRow(int row, string label, Control a, Control b, Control c, int spanA) =>
            EditRow(row, new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }, a, b, c, spanA);

        Label EditRow(int row, Label label, Control a, Control b, Control c, int spanA)
        {
            label.Margin = new Padding(0, 3, 2, 0);
            EditPanel.Controls.Add(label, 0, row);
            var column = 1;
            foreach (var box in new[] { a, b, c })
            {
                if (box == null) continue;
                box.Margin = new Padding(0, 1, 2, 1);
                EditPanel.Controls.Add(box, column++, row);
            }
            EditPanel.SetColumnSpan(a, spanA);
            return label;
        }

        /// <summary>A control over the whole width.</summary>
        void AddWide(Control control, int row)
        {
            EditPanel.Controls.Add(control, 0, row);
            EditPanel.SetColumnSpan(control, 4);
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

        // ---------------------------------------------------------------- moving table rows (turntables.dat)

        DataGridViewRow[] TableRows => new[] { TableAnimation, TableShape, TableSize, TableExtra };
        int KindIndex => TableKind == null ? 0 : Math.Max(0, Array.IndexOf(TableKindNames, CellText(TableKind)));
        string TableText() => KindIndex == 0 ? "" : KindIndex + "|" + string.Join("|", TableRows.Select(CellText)) + string.Format(Inv, "|{0:R}|{1:R}|{2:R}", TableX, TableY, TableZ);

        /// <summary>The rows and their labels follow the chosen kind: a piece that is no moving table has the first row only.</summary>
        void ShowTableRows()
        {
            var kind = KindIndex;
            foreach (var row in TableRows) if (row != null) row.Visible = kind > 0;
            TableSize.Cells[0].Value = kind == 2 ? "Length (m)" : "Diameter (m)";
            TableExtra.Cells[0].Value = kind == 2 ? "Vertical (true/false)" : "Max angle (°)";
            FitGrid();
        }

        void FitGrid() => FieldsGrid.Height = FieldsGrid.ColumnHeadersHeight + FieldsGrid.Rows.Cast<DataGridViewRow>().Where(r => r.Visible).Sum(r => r.Height) + 4;

        /// <summary>Track object: the moving table rows from turntables.dat (as edited), last in the table.</summary>
        void AddTableRows(EditorObject obj, TrackObj track)
        {
            var values = TurntableEdits.Find(obj.WorldFileName, (int)track.UID);
            var fromShape = values == null ? TurntableEdits.FromShape(obj.ShapePath, track.SectionIdx, out _) : null;
            var free = !obj.IsTrackLocked;
            DataGridViewRow Add(string label, string help)
            {
                var row = AddValueRow(label, "", help + (free ? ". Can be changed while the track is in the TDB (Z)" : ""), false);
                row.Cells[1].ReadOnly = free;
                if (free) row.Cells[1].Style.ForeColor = SystemColors.GrayText;
                return row;
            }
            var kindRow = Add("Moving table", "Is this track piece a turntable or transfer table in openrails\\turntables.dat?");
            var combo = new DataGridViewComboBoxCell { FlatStyle = FlatStyle.Flat, DisplayStyleForCurrentCellOnly = free };
            combo.Items.AddRange(TableKindNames);
            var help2 = kindRow.Cells[1].ToolTipText;
            kindRow.Cells[1] = combo;
            combo.ToolTipText = help2;
            combo.Value = TableKindNames[values == null ? 0 : values.Kind == TurntableEdits.TransferKind ? 2 : 1];
            combo.ReadOnly = free;
            TableAnimation = Add("Animation", "Name of the animated matrix in the shape (Animation), e.g. BRIDGE or TRACKPIECE");
            TableShape = Add("Shape index", "Track shape index in tsection.dat (TrackShapeIndex); new tables take the piece's own");
            TableSize = Add("Diameter (m)", "Turntable: Diameter (m). Transfer table: Length (m)");
            TableExtra = Add("Max angle (°)", "Turntable: MaxAngle in degrees (empty = none). Transfer table: VerticalTransfer true / false");
            TableKind = kindRow;
            TableX = TableY = TableZ = 0;
            TableShape.Cells[1].Value = track.SectionIdx.ToString(Inv);
            if (values != null)
            {
                TableAnimation.Cells[1].Value = values.Animation;
                TableShape.Cells[1].Value = values.TrackShapeIndex.ToString(Inv);
                TableSize.Cells[1].Value = values.Size.ToString("0.#####", Inv);
                TableExtra.Cells[1].Value = values.Kind == TurntableEdits.TransferKind ? (values.VerticalTransfer ? "true" : "false")
                    : values.MaxAngle.HasValue ? values.MaxAngle.Value.ToString("0.#####", Inv) : "";
                TableX = values.XOffset; TableY = values.YOffset; TableZ = values.ZOffset;
            }
            else if (fromShape != null)
            {
                // Not in turntables.dat yet: take what the shape says, so choosing the kind and Apply adds it.
                ShowShapeValues(fromShape);
                if (!free) EditStatus.Text = "Shape has a " + (fromShape.Kind == TurntableEdits.TransferKind ? "moving" : "rotating") + " part \"" + fromShape.Animation
                    + "\": choose " + (fromShape.Kind == TurntableEdits.TransferKind ? "Transfer table" : "Turntable") + " at Moving table and Apply to add it to turntables.dat";
            }
            ShowTableRows();
            FilledTable = TableText();
            FromShapeButton.Visible = !free && (values != null || fromShape != null);
            if (!free) ApplyButton.Enabled = RevertButton.Enabled = true;
        }

        /// <summary>Put shape-derived values in the table rows (the kind is left to the user).</summary>
        void ShowShapeValues(TurntableEdits.TableValues v)
        {
            TableAnimation.Cells[1].Value = v.Animation;
            TableShape.Cells[1].Value = v.TrackShapeIndex.ToString(Inv);
            if (v.Size > 0)
                TableSize.Cells[1].Value = v.Size.ToString("0.#####", Inv);
            TableX = v.XOffset;
            // YOffset is usually not in the shape: keep what is there unless the shape gives one.
            if (v.YOffset != 0) TableY = v.YOffset;
            TableZ = v.ZOffset;
        }

        /// <summary>"From shape": fill the table rows from the track piece's shape again (Apply keeps them).</summary>
        void FillTableFromShape()
        {
            var obj = EditTarget;
            if (!(obj?.Source is TrackObj track) || TableKind == null) return;
            FieldsGrid.EndEdit();
            var values = TurntableEdits.FromShape(obj.ShapePath, track.SectionIdx, out var note);
            if (values == null)
            {
                EditStatus.Text = "From shape: " + note;
                return;
            }
            if (KindIndex == 0)
                TableKind.Cells[1].Value = TableKindNames[values.Kind == TurntableEdits.TransferKind ? 2 : 1];
            ShowShapeValues(values);
            EditStatus.Text = string.Format(Inv, "Filled from the shape, offset {0:0.###} {1:0.###} {2:0.###} - Apply to keep", TableX, TableY, TableZ);
        }

        /// <summary>The moving table rows as values (null = no moving table). False = a wrong value, in red.</summary>
        bool ReadTable(out TurntableEdits.TableValues values)
        {
            values = null;
            if (KindIndex == 0) return true;
            values = new TurntableEdits.TableValues { Kind = KindIndex == 2 ? TurntableEdits.TransferKind : TurntableEdits.TurntableKind, XOffset = TableX, YOffset = TableY, ZOffset = TableZ };
            var ok = ReadCell(TableSize, out values.Size, true);
            if (!int.TryParse(CellText(TableShape), NumberStyles.Integer, Inv, out values.TrackShapeIndex) || values.TrackShapeIndex < 0) ok = Red(TableShape);
            values.Animation = CellText(TableAnimation).Trim('"');
            if (values.Animation.Length == 0 || values.Animation.IndexOfAny(new[] { '"', '(', ')' }) >= 0) ok = Red(TableAnimation);
            var extra = CellText(TableExtra);
            if (values.Kind == TurntableEdits.TransferKind)
            {
                if (extra.Length == 0 || extra.Equals("false", StringComparison.OrdinalIgnoreCase) || extra == "0")
                    values.VerticalTransfer = false;
                else if (extra.Equals("true", StringComparison.OrdinalIgnoreCase) || extra == "1")
                    values.VerticalTransfer = true;
                else ok = Red(TableExtra);
            }
            else if (extra.Length > 0)
            {
                if (ReadCell(TableExtra, out var max)) values.MaxAngle = max;
                else ok = false;
            }
            if (!ok) EditStatus.Text = "Fix the red boxes";
            return ok;
        }

        /// <summary>Apply the moving table rows to turntables.dat (written by File > Save).</summary>
        void ApplyTable(EditorObject obj, TrackObj track, TurntableEdits.TableValues values)
        {
            var description = (values == null ? "remove moving table " : "change moving table ") + track.UID + " (turntables.dat)";
            var error = TurntableEdits.Set(obj.WorldFileName, (int)track.UID, values, description);
            Fill(obj);
            EditStatus.Text = error != null ? "Not applied: " + error : "Applied - Ctrl+S writes turntables.dat; File > Reopen shows it in 3D";
        }

        static bool Red(DataGridViewRow row) { row.Cells[1].Style.BackColor = Color.MistyRose; return false; }

        /// <summary>A number of the table; red when it is none, or not above 0 where it has to be.</summary>
        static bool ReadCell(DataGridViewRow row, out float value, bool aboveZero = false)
        {
            var text = CellText(row);
            var ok = (float.TryParse(text, NumberStyles.Float, Inv, out value) || float.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value))
                && !float.IsNaN(value) && !float.IsInfinity(value) && (!aboveZero || value > 0);
            return ok || Red(row);
        }

        // ---------------------------------------------------------------- car spawner and forest rows

        const string CarEvery = "Car every (s)", CarSpeed = "Car speed (m/s)", CarList = "Car list";
        const string TreeTexture = "Tree texture", TreeCount = "Trees (population)", ScaleMin = "Tree scale min", ScaleMax = "Tree scale max",
            AreaX = "Area X (m)", AreaZ = "Area Z (m)", TreeWidth = "Tree width (m)", TreeHeight = "Tree height (m)";

        void AddCarRows(CarSpawnerObj spawner, bool locked)
        {
            void Add(string label, string value, string help) => ValueRows[label] = AddValueRow(label, value, help, locked);
            Add(CarEvery, spawner.CarFrequency.ToString("0.###", Inv), "A new car every ... seconds (CarFrequency)");
            Add(CarSpeed, spawner.CarAvSpeed.ToString("0.###", Inv), "Average car speed in metres per second (CarAvSpeed)");
            Add(CarList, spawner.ListName ?? "", "Car list name from carspawn.dat / openrails\\carspawn.dat (ORTSListName); empty = default list");
            UpdateCarLabel();
        }

        void AddForestRows(ForestObj forest, bool locked)
        {
            void Add(string label, string value, string help) => ValueRows[label] = AddValueRow(label, value, help, locked);
            var f = ForestValues.Read(forest);
            string N(float v) => v.ToString("0.###", Inv);
            Add(TreeTexture, f.TreeTexture ?? "", "Tree texture (.ace / .dds) in the route's TEXTURES folder (TreeTexture)");
            Add(TreeCount, f.Population.ToString(Inv), "Number of trees in the area (Population)");
            Add(ScaleMin, N(f.ScaleMin), "Smallest tree scale (ScaleRange first value)");
            Add(ScaleMax, N(f.ScaleMax), "Largest tree scale (ScaleRange second value)");
            Add(AreaX, N(f.AreaX), "Forest area width in metres along its X axis (Area)");
            Add(AreaZ, N(f.AreaZ), "Forest area depth in metres along its Z axis (Area)");
            Add(TreeWidth, N(f.TreeWidth), "Tree width in metres before scaling (TreeSize)");
            Add(TreeHeight, N(f.TreeHeight), "Tree height in metres before scaling (TreeSize)");
        }

        void UpdateCarLabel()
        {
            var row = ValueRows[CarSpeed];
            row.Cells[0].Value = float.TryParse(CellText(row), NumberStyles.Float, Inv, out var speed) ? string.Format(Inv, "Car m/s ({0:0} km/h)", speed * 3.6f) : CarSpeed;
        }

        static string HeaderText(EditorObject obj)
        {
            var name = obj.Source is TrackObj ? obj.Source.FileName : null;
            var text = (string.IsNullOrEmpty(name) ? obj.ToString() : obj.ToString().Replace(name, BareName(name))) + "   (" + obj.WorldFileName + ")";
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
                BrowseButton.Visible = false;
                FillTrackRows(null);
                FillFields(null);
                SetEnabled(false);
                CopyPositionButton.Enabled = CopyPoseButton.Enabled = PasteButton.Enabled = false;
                return;
            }
            Header.Text = HeaderText(obj);
            var soundSource = obj.Source is SoundSourceObj;
            SetEnabled(!obj.IsTrackLocked || soundSource);
            CopyPositionButton.Enabled = CopyPoseButton.Enabled = true; // locked track too
            PasteButton.Enabled = !obj.IsTrackLocked && !obj.IsSound;
            // The databases don't hold the shape's file name. The shape of a dynamic switch is made for it.
            var shapeFree = obj.Source is TrackObj && !ORE.Formats.RouteAccess.ReadOnly && !TdbSession.IsSwitchPart(new ORE.TrackDb.PieceKey(obj.TileX, obj.TileZ, (int)obj.Source.UID)); // EXPERIMENTAL-SPIKESWITCH
            BrowseButton.Visible = shapeFree;
            if (obj.Source is TrackObj) EditFileName.Enabled = shapeFree;
            if (shapeFree) ApplyButton.Enabled = true;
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
                    : obj.Source is TrackObj ? "In the TDB, so locked: file name, StaticDetailLevel and moving table can be changed (Z takes it out to move it)"
                    : "In the TDB, so locked: only StaticDetailLevel can be changed (Z takes it out to move it)";
            else if (obj.Source is TrackObj || obj.Source is DyntrackObj)
                EditStatus.Text = "Out of the TDB: position and rotation can be changed";
            ShowFileName(w.FileName ?? "");
            EditX.Text = Exact(w.Position.X);
            EditY.Text = Exact(w.Position.Y);
            EditZ.Text = Exact(w.Position.Z);
            var hpr = ObjectSelection.HeadingPitchRoll(obj);
            EditHeading.Text = FilledHeading = hpr.X.ToString("0.###", Inv);
            EditPitch.Text = FilledPitch = hpr.Y.ToString("0.###", Inv);
            EditRoll.Text = FilledRoll = hpr.Z.ToString("0.###", Inv);
            foreach (var box in Boxes)
                box.BackColor = SystemColors.Window;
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
                RowTemplate = { Height = 21 },
                AllowUserToResizeRows = false,
                RowHeadersWidth = 26,
                Margin = new Padding(0),
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                SelectionMode = DataGridViewSelectionMode.CellSelect,
                EditMode = DataGridViewEditMode.EditOnEnter,
                BackgroundColor = SystemColors.Window,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
            };
            var type = new DataGridViewComboBoxColumn { HeaderText = "Type", FillWeight = 135, FlatStyle = FlatStyle.Flat, DisplayStyleForCurrentCellOnly = true };
            type.Items.AddRange("Straight", "Curve");
            grid.Columns.Add(type);
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Length", ToolTipText = "Metres" });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Angle °", ToolTipText = "Degrees, + = to the right" });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Radius", ToolTipText = "Metres" });
            void Fit() => grid.Height = grid.ColumnHeadersHeight + Math.Min(6, Math.Max(2, grid.Rows.Count)) * grid.RowTemplate.Height + 4;
            grid.RowsAdded += (s, e) => Fit();
            grid.RowsRemoved += (s, e) => Fit();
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
            return (limit > 0 ? "Up to " + limit + " rows" : "Any number of rows") + "; Del removes one. More: hold the pointer here.";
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
            TableKind = TableAnimation = TableShape = TableSize = TableExtra = null;
            ValueRows.Clear();
            FromShapeButton.Visible = false;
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
                if (w is CarSpawnerObj spawner) AddCarRows(spawner, obj.IsTrackLocked);
                if (w is ForestObj forest) AddForestRows(forest, obj.IsTrackLocked);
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
            if (w is TrackObj track && !obj.Deleted) AddTableRows(obj, track);
            var any = FieldsGrid.Rows.Count > 0;
            FieldsGrid.Visible = any;
            if (any) ApplyButton.Enabled = true; // locked track has this table only
            if (any) FitGrid();
            if (any) GrowToFit();
            var again = current == null ? null : FieldsGrid.Rows.Cast<DataGridViewRow>().FirstOrDefault(r => r.Visible && current.Equals(r.Cells[0].Value));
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
                if (gridRow.Tag == null) continue; // static flags, grade, moving table, cars, forest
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

        /// <summary>The file name and property table of track in the TDB / RDB (the shape and StaticDetailLevel, which the databases do not hold). False = a wrong value.</summary>
        bool ApplyLockedFields(EditorObject obj, out bool changed)
        {
            changed = false;
            var flags = obj.Source.StaticFlags;
            if (!ReadFileName(obj, out var fileName) || !ReadFields(obj.Source, ref flags, out var fields)) return false;
            if (fields == null && fileName == (obj.Source.FileName ?? "")) return true;
            changed = true;
            Viewer.EditorSelection.ApplyFields(obj, fields, fileName);
            ShowFileName(fileName);
            EditStatus.Text = "Applied - Ctrl+S saves";
            return true;
        }

        /// <summary>Apply, and show the object as it is now; the message about it stays.</summary>
        void ApplyEdit()
        {
            var before = (WorldEdits.Version, WorldSoundEdits.Version, TurntableEdits.Version, Viewer.EditorSelection?.Version);
            ApplyNow();
            if (before == (WorldEdits.Version, WorldSoundEdits.Version, TurntableEdits.Version, Viewer.EditorSelection?.Version)) return;
            var text = EditStatus.Text;
            RefreshFromSelection();
            EditStatus.Text = text;
        }

        void ApplyNow()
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
                // In the TDB: only the shape, StaticDetailLevel and the moving table rows can change.
                FieldsGrid.EndEdit();
                if (!ReadTable(out var table)) return;
                var tableChanged = TableKind != null && TableText() != FilledTable;
                if (!ApplyLockedFields(obj, out _)) return;
                if (tableChanged) ApplyTable(obj, track, table);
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
                ok &= ReadCell(ValueRows[CarEvery], out var frequency, true) & ReadCell(ValueRows[CarSpeed], out var speed, true);
                carSpawner = (frequency, speed, CellText(ValueRows[CarList]));
            }
            ForestValues forestValues = null;
            if (obj.Source is ForestObj)
            {
                var forestOk = ReadCell(ValueRows[ScaleMin], out var scaleMin, true) & ReadCell(ValueRows[ScaleMax], out var scaleMax, true)
                    & ReadCell(ValueRows[AreaX], out var areaX, true) & ReadCell(ValueRows[AreaZ], out var areaZ, true)
                    & ReadCell(ValueRows[TreeWidth], out var treeWidth, true) & ReadCell(ValueRows[TreeHeight], out var treeHeight, true);
                if (!int.TryParse(CellText(ValueRows[TreeCount]), NumberStyles.Integer, Inv, out var population) || population < 0) forestOk = Red(ValueRows[TreeCount]);
                if (forestOk && scaleMin > scaleMax) forestOk = Red(ValueRows[ScaleMax]);
                var texture = CellText(ValueRows[TreeTexture]).Trim('"');
                if ((texture.Length == 0 && ((ForestObj)obj.Source).TreeTexture != null) || texture.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) forestOk = Red(ValueRows[TreeTexture]);
                ok &= forestOk;
                forestValues = new ForestValues
                {
                    TreeTexture = texture.Length == 0 ? null : texture, Population = population, ScaleMin = scaleMin, ScaleMax = scaleMax,
                    AreaX = areaX, AreaZ = areaZ, TreeWidth = treeWidth, TreeHeight = treeHeight,
                };
            }
            if (!ok)
            {
                EditStatus.Text = "Fix the red boxes";
                return;
            }
            if (!ReadFileName(obj, out var fileName)) return;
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
