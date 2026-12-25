// ORE - Other Route Editor
// File: Viewport/GantryWindow.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-22 18:17 UTC  Created (user, 12-22): the window behind Tools > Gantry > Selected track / This tile / All tiles.
//                         Top: the area, the gantry set (gantry.dat, or the entry chosen in the library), spacing, how
//                         single-track gantries stand, height and side offset per shape, Count and Place. Bottom: the
//                         gantries standing in the area by run and shape, with ticks and Remove ticked.
//   2026-12-25 03:20 UTC  User: hint reworded.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using ORE.Formats;
using ORE.TrackDb;
using Orts.Viewer3D;

namespace ORE
{
    public sealed class GantryWindow : Form
    {
        readonly ObjectSelection Selection;
        readonly string RoutePath;
        readonly Func<(int, int)> TileHere;
        readonly RadioButton TrackArea, TileArea, AllArea;
        readonly ComboBox SetBox, SinglesBox;
        readonly NumericUpDown Spacing, SpanTracks;
        readonly DataGridView ShapeGrid;
        readonly ListView Standing;
        readonly Label Status;
        readonly GantryShapes Shapes;
        readonly List<Button> Buttons = new List<Button>();
        int? NodeId;
        (int X, int Z) Tile;
        bool filling;

        /// <summary>The set made from the entry chosen in the library.</summary>
        sealed class LibrarySet
        {
            public LibraryEntry Entry;
            public override string ToString() => "Library: " + Entry.DisplayName;
        }

        public GantryWindow(ObjectSelection selection, string routePath, Func<(int, int)> tileHere)
        {
            Selection = selection; RoutePath = routePath; TileHere = tileHere;
            Shapes = GantryShapes.Read(routePath);
            Text = "ORE - gantries";
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Font;
            Font = new Font("Segoe UI", 9f);
            ClientSize = new Size(620, 640);
            MinimumSize = new Size(480, 460);
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape && !ShapeGrid.IsCurrentCellInEditMode) { e.Handled = true; Close(); } };
            var tips = new ToolTip();

            FlowLayoutPanel Row(params Control[] controls)
            {
                var row = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 2, 8, 2) };
                foreach (var c in controls) { c.Margin = new Padding(0, c is Label ? 7 : 3, 6, 3); row.Controls.Add(c); }
                return row;
            }
            Label Text_(string text) => new Label { Text = text, AutoSize = true };
            Button Button_(string text, string tip, Action click)
            {
                var b = new Button { Text = text, AutoSize = true };
                tips.SetToolTip(b, tip);
                b.Click += (s, e) => click();
                Buttons.Add(b);
                return b;
            }

            TrackArea = new RadioButton { AutoSize = true };
            TileArea = new RadioButton { AutoSize = true };
            AllArea = new RadioButton { AutoSize = true, Text = "All tiles" };
            foreach (var r in new[] { TrackArea, TileArea, AllArea }) r.CheckedChanged += (s, e) => { if (((RadioButton)s).Checked && !filling) RefreshList(); };
            var here = Button_("Use selection / tile here", "Take the track piece selected now and the tile under the pointer or camera now", () => { TakePlace(); RefreshList(); });

            SetBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230 };
            SetBox.SelectedIndexChanged += (s, e) => SetChosen();
            Spacing = new NumericUpDown { Minimum = 5, Maximum = 500, DecimalPlaces = 1, Width = 65 };
            SpanTracks = new NumericUpDown { Minimum = 1, Maximum = 12, Width = 45 };
            tips.SetToolTip(SpanTracks, "How many tracks the library entry stands over (gantry.dat sets choose by width instead)");
            SinglesBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230 };
            SinglesBox.Items.AddRange(new object[] { "As gantry.dat (Style)", "One", "Pairs facing each other", "One, pole outside of curves" });
            SinglesBox.SelectedIndex = 0;

            ShapeGrid = new DataGridView
            {
                Dock = DockStyle.Top, Height = 130, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = SystemColors.Window, EditMode = DataGridViewEditMode.EditOnEnter,
            };
            void Column(string name, string header, int weight, bool readOnly, string tip)
            {
                var c = new DataGridViewTextBoxColumn { Name = name, HeaderText = header, FillWeight = weight, ReadOnly = readOnly, ToolTipText = tip, SortMode = DataGridViewColumnSortMode.NotSortable };
                ShapeGrid.Columns.Add(c);
            }
            Column("Shape", "Shape", 45, true, "Red = the shape file is not in the route's SHAPES folder");
            Column("Width", "Up to width (m)", 20, true, "Used up to this width: outer tracks + 5 m, so 5, 10, 15, 20 m for 1 to 4 tracks");
            Column("Height", "Height (m)", 17, false, "Metres above (or below, negative) rail level");
            Column("Side", "Side (m)", 17, false, "Metres to the right of the tracks' middle, as the gantry faces");
            ShapeGrid.CellEndEdit += (s, e) => ReadGrid();

            Standing = new ListView { Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true, HideSelection = false };
            Standing.Columns.Add("Placed", 150); Standing.Columns.Add("Area", 90); Standing.Columns.Add("Set", 120); Standing.Columns.Add("Shape", 150); Standing.Columns.Add("Number", 65, HorizontalAlignment.Right);
            Status = new Label { Dock = DockStyle.Bottom, Height = 44, Padding = new Padding(8, 5, 8, 4) };

            Controls.Add(Standing);
            Controls.Add(Status);
            var below = Row(Button_("Remove ticked", "Delete the gantries of the ticked rows (one Undo step)", RemoveTicked),
                Button_("Tick all with a reference", "Every run ORE placed; gantries placed by hand or by another editor stay unticked", () => { foreach (ListViewItem i in Standing.Items) i.Checked = ((GantryGroup)i.Tag).Tag != null; }),
                Button_("List again", "Read the gantries of the area again", RefreshList));
            below.Dock = DockStyle.Bottom;
            Controls.Add(below);
            // Top rows: the last added docks first.
            Controls.Add(Row(Text_("Standing in this area:")));
            Controls.Add(Row(Button_("Count", "How many would be placed, and which shapes; nothing is changed", () => Place(true)),
                Button_("Place", "Place them (one Undo step). Tracks that already have a gantry there are left alone", () => Place(false)),
                Button_("Take offsets from selected gantry", "Move one gantry by hand until it is right, select it and press this: its height and side offset are used for every gantry of that shape", TakeOffsets)));
            Controls.Add(ShapeGrid);
            Controls.Add(Row(Text_("Single track:"), SinglesBox));
            Controls.Add(Row(Text_("Gantry set:"), SetBox, Text_("Spacing (m):"), Spacing, Text_("Tracks:"), SpanTracks));
            Controls.Add(Row(TrackArea, TileArea, AllArea, here));
            TakePlace();
        }

        /// <summary>From the menu: choose the area, read gantry.dat again and list what stands there.</summary>
        public void Open(GantryArea area)
        {
            filling = true;
            TakePlace();
            FillSets();
            TrackArea.Checked = area == GantryArea.Track;
            TileArea.Checked = area == GantryArea.Tile;
            AllArea.Checked = area == GantryArea.All;
            filling = false;
            RefreshList();
        }

        void TakePlace()
        {
            NodeId = Selection.GantryNode(out var problem);
            Tile = TileHere();
            TrackArea.Text = NodeId == null ? "Selected track (none)" : "Selected track (node " + NodeId + ")";
            TileArea.Text = "This tile (" + Tile.X + " " + Tile.Z + ")";
        }

        void FillSets()
        {
            var old = SetBox.SelectedItem?.ToString();
            SetBox.Items.Clear();
            string note = null;
            try
            {
                foreach (var set in GantryFile.Read(RoutePath)) SetBox.Items.Add(set);
                if (SetBox.Items.Count == 0) note = "This route has no gantry.dat: choose a gantry in the Objects tab to use that one shape.";
            }
            catch (Exception error)
            {
                note = "gantry.dat can't be read: " + error.Message;
            }
            var entry = PlaceTool.Entry;
            if (entry != null && !entry.IsTrackShape && !entry.IsDynamic && entry.Filename.EndsWith(".s", StringComparison.OrdinalIgnoreCase)
                && LibraryEntry.PlaceableKinds.Contains(entry.Kind))
                SetBox.Items.Add(new LibrarySet { Entry = entry });
            var index = SetBox.Items.Cast<object>().ToList().FindIndex(i => i.ToString() == old);
            if (index < 0) index = Math.Min(RouteSetNumber(), SetBox.Items.Count - 1);
            SetBox.SelectedIndex = index;
            if (SetBox.Items.Count == 0) SetChosen();
            if (note != null) Status.Text = note;
        }

        /// <summary>The .trk's GantrySet ( n ).</summary>
        int RouteSetNumber()
        {
            try { return int.TryParse(RouteTrkFile.Read(RouteTrkFile.Find(RoutePath)).Get("GantrySet"), out var n) && n >= 0 && n < SetBox.Items.Count ? n : 0; }
            catch (Exception) { return 0; }
        }

        GantrySet CurrentSet()
        {
            if (SetBox.SelectedItem is GantrySet set)
                return new GantrySet { Name = set.Name, Style = set.Style, Separation = (float)Spacing.Value, Table = set.Table };
            if (SetBox.SelectedItem is LibrarySet lib)
                return new GantrySet
                {
                    Name = lib.Entry.DisplayName, Separation = (float)Spacing.Value,
                    Table = new List<GantryTableEntry> { new GantryTableEntry { FileName = lib.Entry.Filename, Distance = 5 * (float)SpanTracks.Value } },
                };
            return null;
        }

        void SetChosen()
        {
            SpanTracks.Enabled = SetBox.SelectedItem is LibrarySet;
            var spacing = (SetBox.SelectedItem as GantrySet)?.Separation ?? ItemSettings.GantryInterval;
            Spacing.Value = Math.Max(Spacing.Minimum, Math.Min(Spacing.Maximum, (decimal)spacing));
            ShapeGrid.Rows.Clear();
            var folder = MstsReferenceStore.ShapesFolder(RoutePath);
            foreach (var entry in CurrentSet()?.Table ?? new List<GantryTableEntry>())
            {
                var o = Shapes[entry.FileName];
                var row = ShapeGrid.Rows[ShapeGrid.Rows.Add(entry.FileName, entry.Distance.ToString("0.###"), o.Height.ToString("0.###"), o.Side.ToString("0.###"))];
                if (folder == null || !File.Exists(Path.Combine(folder, entry.FileName))) row.Cells[0].Style.ForeColor = Color.Red;
            }
        }

        static bool Number(object value, out float number)
        {
            var text = (value?.ToString() ?? "").Trim();
            if (text.Length == 0) { number = 0; return true; }
            return float.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out number) || float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number);
        }

        void ReadGrid()
        {
            foreach (DataGridViewRow row in ShapeGrid.Rows)
            {
                var name = row.Cells[0].Value.ToString();
                var old = Shapes[name];
                if (Number(row.Cells[2].Value, out var height) && Number(row.Cells[3].Value, out var side))
                    Shapes[name] = new GantryShapes.Offset { Height = height, Side = side };
                else
                {
                    row.Cells[2].Value = old.Height.ToString("0.###"); row.Cells[3].Value = old.Side.ToString("0.###");
                    Status.Text = "Type a number of metres";
                }
            }
            try { Shapes.Write(RoutePath); }
            catch (Exception error) { Status.Text = "The offsets could not be kept in ORE-route.ini: " + error.Message; }
        }

        void TakeOffsets()
        {
            var measured = Selection.MeasureGantry(CurrentSet(), out var problem);
            if (measured == null) { Status.Text = "No offsets taken: " + problem; return; }
            foreach (DataGridViewRow row in ShapeGrid.Rows)
                if (row.Cells[0].Value.ToString().Equals(measured.Value.FileName, StringComparison.OrdinalIgnoreCase))
                {
                    row.Cells[2].Value = measured.Value.Offset.Height.ToString("0.###");
                    row.Cells[3].Value = measured.Value.Offset.Side.ToString("0.###");
                }
            ReadGrid();
            Status.Text = measured.Value.FileName + ": height and side offset taken. They apply to gantries placed from now on.";
        }

        GantryArea Area => TrackArea.Checked ? GantryArea.Track : TileArea.Checked ? GantryArea.Tile : GantryArea.All;

        GantryRequest Request(out string problem)
        {
            problem = null;
            if (Area == GantryArea.Track && NodeId == null) { problem = "Select a piece of track, then press Use selection / tile here."; return null; }
            // The background work gets its own copy of the offsets.
            var shapes = new GantryShapes();
            var set = CurrentSet();
            foreach (var entry in set?.Table ?? new List<GantryTableEntry>()) shapes[entry.FileName] = Shapes[entry.FileName];
            return new GantryRequest { Area = Area, NodeId = NodeId ?? 0, Tile = Tile, Set = set, Shapes = shapes, Singles = (GantrySingles)SinglesBox.SelectedIndex };
        }

        void Busy(bool started, string what)
        {
            Status.Text = started ? what : "Still busy with the last request";
            if (started) foreach (var b in Buttons) b.Enabled = false;
        }

        bool Ended()
        {
            if (IsDisposed) return false;
            foreach (var b in Buttons) b.Enabled = true;
            return true;
        }

        void Place(bool count)
        {
            ShapeGrid.EndEdit();
            var request = Request(out var problem);
            if (request == null) { Status.Text = problem; return; }
            if (request.Set == null) { Status.Text = "No gantry set: the route needs a gantry.dat, or choose a gantry in the Objects tab and open this window again."; return; }
            if (!count && ShapeGrid.Rows.Cast<DataGridViewRow>().Any(r => r.Cells[0].Style.ForeColor == Color.Red)
                && MessageBox.Show(this, "The shapes in red are not in the route's SHAPES folder and will not show. Place anyway?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return;
            request.DryRun = count;
            Busy(Selection.PlaceGantries(request, message => { if (!Ended()) return; if (count) Status.Text = message; else RefreshList(message); }), count ? "Counting..." : "Placing...");
        }

        void RefreshList() => RefreshList(null);

        void RefreshList(string message)
        {
            Standing.Items.Clear();
            var request = Request(out var problem);
            if (request == null) { Status.Text = problem; return; }
            Busy(Selection.ListGantries(request, groups =>
            {
                if (!Ended()) return;
                Standing.BeginUpdate();
                foreach (var g in groups)
                {
                    var item = new ListViewItem(g.Tag == null ? "No reference" : g.Tag.When) { Tag = g };
                    item.SubItems.Add(g.Tag == null ? "" : g.Tag.Area == "track" ? "Selected track" : g.Tag.Area == "tile" ? "One tile" : "All tiles");
                    item.SubItems.Add(g.Tag?.Set ?? "");
                    item.SubItems.Add(g.FileName);
                    item.SubItems.Add(g.Objects.Count.ToString());
                    Standing.Items.Add(item);
                }
                Standing.EndUpdate();
                Status.Text = message ?? groups.Sum(g => g.Objects.Count) + " gantries stand in this area";
            }, error => { if (Ended()) Status.Text = error; }), "Looking for gantries...");
        }

        void RemoveTicked()
        {
            var ticked = Standing.CheckedItems.Cast<ListViewItem>().Select(i => (GantryGroup)i.Tag).ToList();
            if (ticked.Count == 0) { Status.Text = "Tick the rows to remove first"; return; }
            var removed = 0;
            void Work() => removed = Selection.RemoveGantries(ticked);
            var state = Orts.Viewer3D.Processes.GameStateOreEditor.Current;
            if (state != null) state.RunGuarded(Work); else Work();
            RefreshList("Removed " + removed + " gantries. Undo brings them back; Ctrl+S saves");
        }
    }
}
