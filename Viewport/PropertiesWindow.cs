// ORE - Other Route Editor
// File: Viewport/PropertiesWindow.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-15 22:16 UTC  Created. Properties window (F6) for the selected objects: list of the selection, and for the
//                         focused object its .w entry (every field Open Rails reads), shape file and .sd contents.
//                         Opens by itself the first time something is selected; closing only hides it.
//   2026-12-15 22:34 UTC  Header also says how many objects are under the pointer (click again to step through them).
//   2026-12-15 23:18 UTC  Recently selected list: click reselects the object, double-click also moves the camera to it.
//   2026-12-15 23:17 UTC  Renamed: ORE = Other Route Editor.
//   2026-12-16 01:12 UTC  Edit box for the focused object: file name, position X Y Z, heading / pitch / roll and static
//                         flags; Enter or Apply changes the object and the 3D view (unsaved, shown in the header).
//   2026-12-16 01:26 UTC  Ctrl+S here also saves (File > Save).
//   2026-12-16 01:28 UTC  Ctrl+Z / Ctrl+Y here undo / redo object edits (outside the text boxes, which keep their own).
//   2026-12-16 01:38 UTC  Del deletes the selection (outside text boxes). Track pieces (TrackObj, DynTrack) cannot be edited.
//   2026-12-16 01:41 UTC  Edit box moved to its own Edit window (F2). Clicking an object in Recently selected also opens it.
//   2026-12-16 01:43 UTC  Docking: docked at the right or left edge of the 3D view it fills the full height and shows
//                         everything (Selected / Recent lists and details); floating it is a reduced view (details only,
//                         "Lists" shows the lists). Drag it away to float; drop it at an edge of the 3D view to dock.
//   2026-12-16 02:02 UTC  Showing it again while open (right-click > Details) no longer throws.
//   2026-12-16 02:26 UTC  Docked = beside the 3D window, not over it: when there is no room on the screen the 3D window
//                         is made narrower (un-maximized if needed) and put back when the panel floats or is hidden.
//                         Not done with a fixed 3D window size (Settings > General); then it may overlap.
//   2026-12-16 22:40 UTC  Car spawners: "Car spawner road items" group with both .rdb items, the clicked end marked.
//   2026-12-16 23:27 UTC  Sound sources (.ws): number in the .ws file instead of a UiD; .sms files and where they were found.
//   2026-12-16 23:30 UTC  Sound regions: track type (ttype.dat label and sounds), direction, and each track item with the
//                         clicked one marked.
//   2026-12-30 18:11 UTC  A close of this window is told to EditorLayout, so that a second click does not close ORE.
//   2026-12-30 21:05 UTC  The detail level Open Rails uses is named for what it is (Tr_Watermark); an edited StaticDetailLevel has its own line.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using Orts.Formats.Msts;
using Orts.Viewer3D;

namespace ORE
{
    class PropertiesWindow : Form
    {
        readonly Viewer Viewer;
        readonly Form GameForm;
        readonly ListBox SelectionList;
        readonly ListBox RecentList;
        readonly ListView Details;
        readonly Label Header;
        readonly Timer RefreshTimer;
        int ShownVersion = -1;
        int ShownEditVersion = -1;
        bool Filling;
        bool ShownOnce;

        // Docking at an edge of the 3D view.
        enum DockSide { Floating, Right, Left }
        DockSide Side = DockSide.Right;
        readonly ComboBox DockCombo;
        readonly CheckBox ListsBox;
        SplitContainer Split;
        bool Snapping;
        int DockedWidth = 420;
        Size FloatingSize = new Size(420, 380);
        const int SnapDistance = 24;
        // 3D window size before it was narrowed for the docked panel (null = not narrowed).
        Rectangle? GameFormBefore;
        bool GameFormWasMaximized;

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public PropertiesWindow(Viewer viewer, Form gameForm)
        {
            Viewer = viewer;
            GameForm = gameForm;

            Text = "Properties (F6)";
            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                if (e.Control && e.KeyCode == Keys.S)
                {
                    e.SuppressKeyPress = true;
                    Orts.Viewer3D.Processes.GameStateOreEditor.Current?.Save();
                }
                else if (e.KeyCode == Keys.Delete && !e.Control && !(ActiveControl is TextBox))
                {
                    e.SuppressKeyPress = true;
                    Orts.Viewer3D.Processes.GameStateOreEditor.Current?.DeleteSelected();
                }
                else if (e.Control && (e.KeyCode == Keys.Z || e.KeyCode == Keys.Y) && !(ActiveControl is TextBox))
                {
                    e.SuppressKeyPress = true;
                    if (e.KeyCode == Keys.Z)
                        Orts.Viewer3D.Processes.GameStateOreEditor.Current?.Undo();
                    else
                        Orts.Viewer3D.Processes.GameStateOreEditor.Current?.Redo();
                }
            };
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.Font;
            Font = new Font("Segoe UI", 9f);
            Size = new Size(460, 560);
            MinimumSize = new Size(300, 250);

            Header = new Label { Dock = DockStyle.Top, Height = 44, Padding = new Padding(4, 4, 4, 0), Text = "Nothing selected. Left click an object (Shift+click adds, drag selects an area)." };

            SelectionList = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, Font = new Font("Consolas", 9f) };
            SelectionList.SelectedIndexChanged += (s, e) =>
            {
                if (!Filling && SelectionList.SelectedItem is EditorObject obj)
                    Viewer.EditorSelection?.SetFocus(obj);
            };

            RecentList = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, Font = new Font("Consolas", 9f) };
            RecentList.Click += (s, e) =>
            {
                if (!Filling && RecentList.SelectedItem is EditorObject obj)
                {
                    Viewer.EditorSelection?.SelectOnly(obj);
                    Orts.Viewer3D.Processes.GameStateOreEditor.Current?.ShowEditWindow();
                }
            };
            RecentList.DoubleClick += (s, e) =>
            {
                if (RecentList.SelectedItem is EditorObject obj && obj.Source.Position != null)
                    Viewer.EditorCamera?.LookAt(new ORTS.Common.WorldLocation(obj.TileX, obj.TileZ, obj.Source.Position.X, obj.Source.Position.Y, obj.Source.Position.Z));
            };

            Details = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                HeaderStyle = ColumnHeaderStyle.Nonclickable,
                ShowItemToolTips = true,
            };
            Details.Columns.Add("Property", 150);
            Details.Columns.Add("Value", 280);
            Details.KeyDown += (s, e) =>
            {
                // Ctrl+C copies the selected rows as "name<TAB>value".
                if (e.Control && e.KeyCode == Keys.C && Details.SelectedItems.Count > 0)
                {
                    var text = new StringBuilder();
                    foreach (ListViewItem item in Details.SelectedItems)
                        text.AppendLine(item.Text + "\t" + item.SubItems[1].Text);
                    Clipboard.SetText(text.ToString());
                }
            };
            Details.Resize += (s, e) => Details.Columns[1].Width = Math.Max(120, Details.ClientSize.Width - Details.Columns[0].Width - 4);

            // Top: Selected | Recently selected side by side; bottom: details of the focused object.
            var lists = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical };
            lists.Panel1.Controls.Add(SelectionList);
            lists.Panel1.Controls.Add(new Label { Dock = DockStyle.Top, Height = 18, Text = "Selected" });
            lists.Panel2.Controls.Add(RecentList);
            lists.Panel2.Controls.Add(new Label { Dock = DockStyle.Top, Height = 18, Text = "Recently selected (double-click: go there)" });
            var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterDistance = 120 };
            split.Panel1.Controls.Add(lists);
            split.Panel2.Controls.Add(Details);
            Split = split;

            // Dock bar: where the window sits; floating it shows the details only unless "Lists" is ticked.
            DockCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110, Margin = new Padding(0, 2, 8, 0) };
            DockCombo.Items.AddRange(new object[] { "Floating", "Docked right", "Docked left" });
            DockCombo.SelectedIndex = (int)Side;
            DockCombo.SelectedIndexChanged += (s, e) => SetSide((DockSide)DockCombo.SelectedIndex);
            ListsBox = new CheckBox { Text = "Lists", AutoSize = true, Margin = new Padding(0, 5, 0, 0) };
            ListsBox.CheckedChanged += (s, e) => UpdateLayout();
            var dockBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 28, Padding = new Padding(4, 2, 4, 0), WrapContents = false };
            dockBar.Controls.Add(DockCombo);
            dockBar.Controls.Add(ListsBox);

            Controls.Add(split);
            Controls.Add(Header);
            Controls.Add(dockBar);
            GameForm.Move += (s, e) => SnapToGameForm();
            GameForm.Resize += (s, e) => SnapToGameForm();
            UpdateLayout();

            RefreshTimer = new Timer { Interval = 200 };
            RefreshTimer.Tick += (s, e) => RefreshFromSelection();
            RefreshTimer.Start();
        }

        /// <summary>Show at the right of the 3D view, below the position window's usual place.</summary>
        public void ShowBeside()
        {
            if (!ShownOnce)
            {
                var area = GameForm.RectangleToScreen(GameForm.ClientRectangle);
                if (Side == DockSide.Floating)
                    Location = new Point(Math.Max(area.Left, area.Right - Width - 12), area.Top + 300);
                ShownOnce = true;
            }
            if (!Visible)
                Show(GameForm);
            else
                Activate();
            SnapToGameForm();
        }

        void SetSide(DockSide side)
        {
            if (side == Side)
                return;
            if (Side == DockSide.Floating)
                FloatingSize = Size;
            Side = side;
            if (DockCombo.SelectedIndex != (int)side)
                DockCombo.SelectedIndex = (int)side;
            UpdateLayout();
            if (side == DockSide.Floating)
            {
                RestoreGameForm();
                Snapping = true;
                Size = FloatingSize;
                Snapping = false;
            }
            else
                SnapToGameForm();
        }

        /// <summary>Docked: everything. Floating: the details only, unless Lists is ticked.</summary>
        void UpdateLayout()
        {
            var showLists = Side != DockSide.Floating || ListsBox.Checked;
            ListsBox.Visible = Side == DockSide.Floating;
            Split.Panel1Collapsed = !showLists;
            if (showLists && Split.Height > 300)
                Split.SplitterDistance = Math.Max(120, Split.Height / 3);
        }

        /// <summary>
        /// Keep a docked panel beside its edge of the 3D window, as tall as the 3D view. When the screen has no room
        /// for it there, narrow the 3D window so nothing of the view is covered.
        /// </summary>
        void SnapToGameForm()
        {
            if (Snapping || Side == DockSide.Floating || !Visible || GameForm.WindowState == FormWindowState.Minimized)
                return;
            Snapping = true;
            try
            {
                var screen = Screen.FromControl(GameForm).WorkingArea;
                var width = Math.Max(MinimumSize.Width, Math.Min(DockedWidth, screen.Width / 2));
                var outer = GameForm.Bounds;
                var maximized = GameForm.WindowState == FormWindowState.Maximized;
                var fits = !maximized && (Side == DockSide.Right ? outer.Right + width <= screen.Right : outer.Left - width >= screen.Left);
                if (!fits && !ViewportWindowSettings.FixedClientSize.HasValue)
                {
                    if (GameFormBefore == null)
                    {
                        GameFormBefore = maximized ? GameForm.RestoreBounds : outer;
                        GameFormWasMaximized = maximized;
                    }
                    if (maximized)
                    {
                        GameForm.WindowState = FormWindowState.Normal;
                        outer = screen;
                    }
                    var left = Side == DockSide.Right ? Math.Max(screen.Left, outer.Left) : Math.Max(screen.Left + width, outer.Left);
                    var right = Side == DockSide.Right ? Math.Min(screen.Right - width, outer.Right) : Math.Min(screen.Right, outer.Right);
                    var top = Math.Max(screen.Top, outer.Top);
                    var bottom = Math.Min(screen.Bottom, outer.Bottom);
                    GameForm.Bounds = new Rectangle(left, top, Math.Max(320, right - left), Math.Max(240, bottom - top));
                    outer = GameForm.Bounds;
                }
                var area = GameForm.RectangleToScreen(GameForm.ClientRectangle);
                var viewTop = area.Top + ObjectSelection.TopMarginPixels;
                var x = Side == DockSide.Right ? outer.Right : outer.Left - width;
                Bounds = new Rectangle(x, viewTop, width, Math.Max(MinimumSize.Height, area.Bottom - viewTop));
            }
            finally
            {
                Snapping = false;
            }
        }

        /// <summary>Give the 3D window back the size it had before it was narrowed for the docked panel.</summary>
        void RestoreGameForm()
        {
            if (GameFormBefore == null)
                return;
            var before = GameFormBefore.Value;
            GameFormBefore = null;
            Snapping = true;
            try
            {
                if (GameFormWasMaximized)
                    GameForm.WindowState = FormWindowState.Maximized;
                else
                    GameForm.Bounds = before;
            }
            finally
            {
                Snapping = false;
            }
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible)
                RestoreGameForm();
        }

        protected override void OnMove(EventArgs e)
        {
            base.OnMove(e);
            // Dragged away by the user: float.
            if (!Snapping && Visible && Side != DockSide.Floating && MouseButtons == MouseButtons.Left)
            {
                var size = FloatingSize;
                SetSide(DockSide.Floating);
                Snapping = true;
                Size = size;
                Snapping = false;
            }
        }

        protected override void OnResizeEnd(EventArgs e)
        {
            base.OnResizeEnd(e);
            var area = GameForm.RectangleToScreen(GameForm.ClientRectangle);
            if (Side != DockSide.Floating)
            {
                // Docked width changed by the user.
                DockedWidth = Width;
                SnapToGameForm();
                return;
            }
            FloatingSize = Size;
            // Dropped near (or against) an edge of the 3D window: dock there.
            var outer = GameForm.Bounds;
            if (Math.Abs(Right - area.Right) <= SnapDistance || Math.Abs(Left - outer.Right) <= SnapDistance)
                SetSide(DockSide.Right);
            else if (Math.Abs(Left - area.Left) <= SnapDistance || Math.Abs(Right - outer.Left) <= SnapDistance)
                SetSide(DockSide.Left);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                EditorLayout.WindowClosed();
                return;
            }
            RefreshTimer.Stop();
            base.OnFormClosing(e);
        }

        void RefreshFromSelection()
        {
            var selection = Viewer.EditorSelection;
            if (selection == null || (selection.Version == ShownVersion && WorldEdits.Version == ShownEditVersion))
                return;
            ShownEditVersion = WorldEdits.Version;

            List<EditorObject> objects, recent;
            EditorObject focus;
            lock (selection.Lock)
            {
                ShownVersion = selection.Version;
                objects = selection.Selected.ToList();
                recent = selection.Recent.ToList();
                focus = selection.Focus;
            }

            // Open by itself the first time anything is selected.
            if (objects.Count > 0 && !ShownOnce)
                ShowBeside();

            Filling = true;
            SelectionList.BeginUpdate();
            SelectionList.Items.Clear();
            foreach (var obj in objects)
                SelectionList.Items.Add(obj);
            if (focus != null)
                SelectionList.SelectedItem = focus;
            SelectionList.EndUpdate();
            RecentList.BeginUpdate();
            RecentList.Items.Clear();
            foreach (var obj in recent)
                RecentList.Items.Add(obj);
            if (focus != null && recent.Contains(focus))
                RecentList.SelectedItem = focus;
            RecentList.EndUpdate();
            Filling = false;

            Header.Text = objects.Count == 0 ? "Nothing selected. Left click an object (Shift+click adds, drag selects an area)."
                : objects.Count == 1 ? "1 object selected - " + selection.PickInfo
                : objects.Count + " objects selected (pick one in the list for its details)";
            var edited = WorldEdits.EditedObjectCount;
            if (edited > 0)
                Header.Text += Environment.NewLine + string.Format(Inv, "Unsaved edits: {0} object(s) in {1} tile(s)", edited, WorldEdits.EditedTileCount);
            ShowDetails(focus);
        }

        void ShowDetails(EditorObject obj)
        {
            Details.BeginUpdate();
            Details.Items.Clear();
            Details.Groups.Clear();
            if (obj != null)
            {
                try
                {
                    FillDetails(obj);
                }
                catch (Exception error)
                {
                    Add(Group("Error"), "Error", error.Message);
                }
            }
            Details.EndUpdate();
        }

        void FillDetails(EditorObject obj)
        {
            var w = obj.Source;
            var g = Group("Object (.w)");
            Add(g, "Type", obj.Kind);
            if (w is SoundSourceObj sound)
                Add(g, "Sound source", sound.Number.ToString(Inv) + " in " + Path.GetFileName(sound.WorldSoundFile) + ", UiD " + sound.WsUid.ToString(Inv));
            else if (w is SoundRegionObj soundRegion)
                Add(g, "Sound region", soundRegion.Number.ToString(Inv) + " in " + Path.GetFileName(soundRegion.WorldSoundFile) + ", UiD " + soundRegion.WsUid.ToString(Inv) + " (read-only)");
            else
                Add(g, "UiD", w.UID.ToString(Inv));
            Add(g, "File name", string.IsNullOrEmpty(w.FileName) ? "-" : w.FileName);
            Add(g, "World file", obj.WorldFileName);
            Add(g, "Tile X / Z", obj.TileX.ToString(Inv) + " / " + obj.TileZ.ToString(Inv));
            if (w.Position != null)
                Add(g, "Position X Y Z", Num(w.Position.X) + "  " + Num(w.Position.Y) + "  " + Num(w.Position.Z));
            if (w.QDirection != null)
                Add(g, "QDirection A B C D", Num(w.QDirection.A) + "  " + Num(w.QDirection.B) + "  " + Num(w.QDirection.C) + "  " + Num(w.QDirection.D));
            if (w.Matrix3x3 != null)
            {
                var m = w.Matrix3x3;
                Add(g, "Matrix3x3", string.Join("  ", new[] { m.AX, m.AY, m.AZ, m.BX, m.BY, m.BZ, m.CX, m.CY, m.CZ }.Select(Num)));
            }
            Add(g, "Heading", HeadingDegrees(obj).ToString("F1", Inv) + "°");
            Add(g, "StaticFlags", w.StaticFlags.ToString("X8", Inv) + FlagNames(w.StaticFlags));
            if (WorldFields.Of(w)?.TryGetValue("StaticDetailLevel", out var level) == true) Add(g, "StaticDetailLevel", level);
            Add(g, "Detail level (Tr_Watermark)", w.StaticDetailLevel.ToString(Inv));
            Add(g, "VDbId", w.VDbId.ToString(Inv));

            // Everything else Open Rails read for this kind of object.
            var shown = new HashSet<string> { "FileName", "UID", "Position", "QDirection", "Matrix3x3", "StaticFlags", "StaticDetailLevel", "VDbId" };
            var more = Group(obj.Kind + " fields");
            foreach (var member in Members(w.GetType()))
            {
                if (shown.Contains(member.Name))
                    continue;
                Add(more, member.Name, Describe(GetValue(member, w), 0));
            }

            if (w is CarSpawnerObj spawner)
                AddCarSpawnerEnds(obj, spawner);
            if (w is SoundRegionObj region)
                AddSoundRegion(obj, region);

            var s = Group("Shape");
            Add(s, "Shape file", obj.ShapePath ?? "-");
            Add(s, "Found", obj.ShapePath == null ? "-" : obj.ShapeExists ? "yes" : "NO (missing)");
            Add(s, "Selection box", obj.BoxReady ? obj.BoxSource : "-");
            if (obj.BoxReady)
            {
                var size = obj.Box.Max - obj.Box.Min;
                Add(s, "Box size X Y Z (m)", Num(size.X) + "  " + Num(size.Y) + "  " + Num(size.Z));
            }

            if (obj.ShapePath != null)
            {
                var sdPath = obj.ShapePath + "d";
                var sd = Group("Shape descriptor (.sd)");
                Add(sd, "File", sdPath);
                if (obj.ShapeDescriptor == null)
                    Add(sd, "Found", File.Exists(sdPath) ? "yes (not read yet)" : "no");
                else
                    foreach (var member in Members(obj.ShapeDescriptor.GetType()))
                        Add(sd, member.Name, Describe(GetValue(member, obj.ShapeDescriptor), 0));
            }
        }

        /// <summary>The car spawner's two road database (.rdb) items; the clicked end is marked.</summary>
        void AddCarSpawnerEnds(EditorObject obj, CarSpawnerObj spawner)
        {
            var g = Group("Car spawner road items (.rdb)");
            var items = Viewer.Simulator.RDB?.RoadTrackDB?.TrItemTable;
            for (var end = 0; end < 2; end++)
            {
                var id = spawner.getTrItemID(end);
                var name = "End " + (end + 1) + (obj.PickedEnd == end ? " (clicked)" : "");
                if (items == null || id < 0 || id >= items.Length || items[id] == null)
                {
                    Add(g, name, "road item " + id.ToString(Inv) + " - NOT in the road database");
                    continue;
                }
                var item = items[id];
                Add(g, name, string.Format(Inv, "road item {0}  tile {1} {2}  X Y Z {3}  {4}  {5}", id, item.TileX, item.TileZ, Num(item.X), Num(item.Y), Num(item.Z)));
            }
        }

        /// <summary>A sound region's track type and its track items; the clicked item is marked.</summary>
        void AddSoundRegion(EditorObject obj, SoundRegionObj region)
        {
            var g = Group("Sound region");
            var types = Viewer.TrackTypes;
            var type = types != null && region.TrackType >= 0 && region.TrackType < types.Count ? types[region.TrackType] : null;
            Add(g, "Track type", region.TrackType.ToString(Inv) + (type != null ? "  " + type.Label + "  (inside " + type.InsideSound + ", outside " + type.OutsideSound + ")" : "  - not in ttype.dat"));
            var heading = region.RotY * 180 / Math.PI % 360;
            Add(g, "SoundregionRoty", Num(region.RotY) + " rad (" + (heading < 0 ? heading + 360 : heading).ToString("F1", Inv) + "°)");
            var items = Viewer.EditorSelection?.MarkerItems(region);
            for (var i = 0; i < region.Items.Count; i++)
            {
                var (database, id) = region.Items[i];
                var name = "Item " + (i + 1) + (obj.PickedEnd == i ? " (clicked)" : "");
                var item = items != null && i < items.Count ? items[i] : null;
                var where = database == 0 ? "track item " : "road item ";
                if (item == null)
                    Add(g, name, where + id.ToString(Inv) + " - NOT in the database");
                else
                {
                    var text = string.Format(Inv, "{0}{1}  tile {2} {3}  X Y Z {4}  {5}  {6}", where, id, item.TileX, item.TileZ, Num(item.X), Num(item.Y), Num(item.Z));
                    if (item is SoundRegionItem sr)
                        text += string.Format(Inv, "  SRData {0} {1} {2}", sr.SRData1, sr.SRData2, Num(sr.SRData3));
                    else
                        text += "  (not a SoundRegionItem: " + item.GetType().Name + ")";
                    Add(g, name, text);
                }
            }
        }

        static float HeadingDegrees(EditorObject obj)
        {
            // Direction of the object's +Z (MSTS forward) on the ground: XNA -Z column of the placement.
            var m = obj.XnaMatrix;
            var x = -m.M31;
            var z = m.M33; // MSTS north = -XNA Z, and the XNA forward is -Z
            var degrees = (float)(Math.Atan2(x, z) * 180 / Math.PI);
            return degrees < 0 ? degrees + 360 : degrees;
        }

        static string FlagNames(uint flags)
        {
            var names = Enum.GetValues(typeof(StaticFlag)).Cast<StaticFlag>()
                .Where(f => f != StaticFlag.AnyShadow && (flags & (uint)f) == (uint)f && (uint)f != 0)
                .Select(f => f.ToString()).ToList();
            return names.Count == 0 ? "" : "  (" + string.Join(", ", names) + ")";
        }

        ListViewGroup Group(string name)
        {
            var group = new ListViewGroup(name, name);
            Details.Groups.Add(group);
            return group;
        }

        void Add(ListViewGroup group, string name, string value)
        {
            var item = new ListViewItem(new[] { name, value ?? "" }, group) { ToolTipText = value };
            Details.Items.Add(item);
        }

        static IEnumerable<MemberInfo> Members(Type type)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
            foreach (var field in type.GetFields(flags))
                yield return field;
            foreach (var property in type.GetProperties(flags))
                if (property.GetIndexParameters().Length == 0 && property.CanRead)
                    yield return property;
        }

        static object GetValue(MemberInfo member, object target)
        {
            try
            {
                return member is FieldInfo field ? field.GetValue(target) : ((PropertyInfo)member).GetValue(target);
            }
            catch (Exception error)
            {
                return "(" + error.GetType().Name + ")";
            }
        }

        static string Num(float value) => value.ToString("0.###", Inv);
        static string Num(double value) => value.ToString("0.###", Inv);

        /// <summary>A readable one-line value: numbers, text, lists (first items) and small objects (their fields).</summary>
        static string Describe(object value, int depth)
        {
            switch (value)
            {
                case null: return "-";
                case string text: return text;
                case float f: return Num(f);
                case double d: return Num(d);
                case bool b: return b ? "true" : "false";
                case Enum e: return e.ToString();
                case IFormattable formattable when value.GetType().IsPrimitive: return formattable.ToString(null, Inv);
            }
            var type = value.GetType();
            if (value is IEnumerable list)
            {
                var items = list.Cast<object>().ToList();
                if (depth > 1)
                    return items.Count + " items";
                var shownItems = items.Take(6).Select(i => Describe(i, depth + 1));
                return items.Count + ": " + string.Join(" | ", shownItems) + (items.Count > 6 ? " | ..." : "");
            }
            if (depth > 1)
                return type.Name;
            // Small object: its public fields and properties.
            var parts = Members(type).Take(10).Select(m => m.Name + "=" + Describe(GetValue(m, value), depth + 1)).ToList();
            if (parts.Count == 0)
                return value.ToString();
            return string.Join(", ", parts);
        }
    }
}
