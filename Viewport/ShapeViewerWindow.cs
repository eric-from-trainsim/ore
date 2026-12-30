// ORE - Other Route Editor
// File: Viewport/ShapeViewerWindow.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-28 04:42 UTC  Created. User: Tools > Shape viewer, a window of its own that shows one or more .s files, or a .eng, .wag or .con,
//                         from any side, with a focal point that can be moved. Files are chosen from a list that goes anywhere on
//                         the computer. Files are read in the background (ShapeViewerModel.cs) and drawn by ShapeView.cs.
//   2026-12-28 06:11 UTC  User: a track under the model (dynamic track, or the track shape of the settings), and offsets with sliders for the shown
//                         //                         shapes (ShapeViewerOffsets.cs). Right-click in the list: add a shape, use one as the track.
//   2026-12-28 06:28 UTC  User: a tree of the named parts and their textures with check boxes, right of the view (ShapeViewerParts.cs).
//   2026-12-28 06:36 UTC  User: also a program of its own (ORE-ShapeViewer.exe), with a log for errors in what is shown and a button that opens it.
//   2026-12-28 06:37 UTC  User: a button bar at the bottom with the Open Rails keys of the named parts that move (ShapeViewerKeys.cs).
//   2026-12-28 06:41 UTC  Started by itself without a content folder, GLOBAL is looked for above the shown file.
//   2026-12-28 12:40 UTC  User: a Browse... button for the folder instead of the list of places; overhead wire with its height; several files start in one place.
//   2026-12-29 00:34 UTC  User: Convert to PNG in the Parts list.
//   2026-12-29 23:51 UTC  Filtering a list that is scrolled down no longer fails (user's log, build 128).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace ORE
{
    public sealed class ShapeViewerWindow : Form
    {
        sealed class Row { public string Name, Path; public bool Folder; public long Size; }

        const string FolderKey = "ShapeViewerFolder", TrackKey = "ShapeViewerTrack", ShapeSetting = "viewerTrackShape", WireKey = "ShapeViewerWire", WireSetting = "viewerWireHeight";
        readonly CheckBox Wire;
        readonly UnitBox WireHeight;
        readonly string RoutePath;
        string BasePath;
        readonly ComboBox Kind, Versions, Levels, Arrange;
        readonly TextBox Address, Filter, Details;
        readonly ListView List;
        readonly CheckBox Keep;
        readonly ShapeView View3D;
        readonly Label Status;
        readonly SplitContainer Split;
        readonly Timer Choose = new Timer { Interval = 250 };
        readonly Timer Watch = new Timer { Interval = 100 };
        string Folder;
        List<Row> All = new List<Row>(), Listed = new List<Row>();
        List<ShownFile> Shown = new List<ShownFile>();
        readonly ComboBox TrackChoice;
        readonly OffsetsPane Offsets;
        readonly PartsPane Parts;
        readonly MotionKeysBar MotionKeys = new MotionKeysBar();
        /// <summary>Right of the view: the offsets when there are any, the parts below them.</summary>
        readonly SplitContainer Side = new SplitContainer { Dock = DockStyle.Right, Width = 280, Orientation = Orientation.Horizontal, Panel1MinSize = 60, Panel2MinSize = 80, Visible = false };
        /// <summary>The splitter is set for the number of files, until the next number.</summary>
        int SideFor;
        Orts.Formats.Msts.TrackSectionsFile Sections;
        /// <summary>The route's profile of dynamic track, or null.</summary>
        readonly Func<Orts.Viewer3D.TrProfile> Profile;
        CancellationTokenSource Reading, Listing;
        // Handed over by background work, taken in Watch.
        volatile List<ViewedFile> Read;
        volatile Tuple<string, List<Row>, string> Found;
        volatile Tuple<string, ViewedTrack, string> TrackRead;
        volatile string Busy;
        /// <summary>The track that is shown or being read ("" = none), and what went wrong with it.</summary>
        string TrackAsked = "", TrackProblem;
        /// <summary>The next choice is added to the shown shapes.</summary>
        bool AddNext;
        bool Fill;
        /// <summary>Selected in the list as soon as the folder is read.</summary>
        string Pick;

        public ShapeViewerWindow(string routePath, string basePath, int samples, Orts.Formats.Msts.TrackSectionsFile sections, Func<Orts.Viewer3D.TrProfile> profile)
        {
            RoutePath = routePath; BasePath = basePath; Sections = sections; Profile = profile;
            Text = "ORE - shape viewer";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            ShowInTaskbar = false; ShowIcon = false;
            AutoScaleMode = AutoScaleMode.Font;
            Font = new Font("Segoe UI", 9f);
            ClientSize = new Size(Math.Min(1260, Screen.PrimaryScreen.WorkingArea.Width - 40), Math.Min(760, Screen.PrimaryScreen.WorkingArea.Height - 60));
            MinimumSize = new Size(640, 420);
            var tips = new ToolTip();
            Button Button_(string text, string tip, Action click)
            {
                var b = new Button { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 3, 4, 3) };
                tips.SetToolTip(b, tip);
                b.Click += (s, e) => { click(); View3D.Focus(); };
                return b;
            }
            CheckBox Tick(string text, string tip, bool on, Action<bool> changed)
            {
                var c = new CheckBox { Text = text, AutoSize = true, Checked = on, Margin = new Padding(4, 6, 6, 3) };
                tips.SetToolTip(c, tip);
                c.CheckedChanged += (s, e) => changed(c.Checked);
                return c;
            }
            ComboBox Choice(int width, string tip, params string[] items)
            {
                var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = width, Margin = new Padding(0, 4, 6, 3) };
                c.Items.AddRange(items);
                if (items.Length > 0) c.SelectedIndex = 0;
                tips.SetToolTip(c, tip);
                return c;
            }
            TrackBar Slider(string tip, int value, Action<int> changed)
            {
                var t = new TrackBar { Minimum = 0, Maximum = 100, Value = value, TickStyle = TickStyle.None, AutoSize = false, Width = 90, Height = 26, Margin = new Padding(0, 4, 6, 0) };
                tips.SetToolTip(t, tip);
                t.ValueChanged += (s, e) => changed(t.Value);
                return t;
            }
            // A caption stays in the same row as what it names.
            Control With(string caption, Control what)
            {
                var pair = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
                pair.Controls.Add(Caption(caption)); pair.Controls.Add(what);
                return pair;
            }
            Label Caption(string text) => new Label { Text = text, AutoSize = true, Margin = new Padding(2, 8, 2, 3) };

            View3D = new ShapeView(samples) { Dock = DockStyle.Fill };

            // Left: the files.
            var browse = new Button { Text = "Browse...", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            tips.SetToolTip(browse, "Choose the folder whose files the list shows");
            browse.Click += (s, e) => Browse();
            Address = new TextBox { Dock = DockStyle.Fill };
            tips.SetToolTip(Address, "Type or paste a folder, or a file, and press Enter");
            var up = new Button { Text = "Up", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            tips.SetToolTip(up, "The folder above (Backspace in the list)");
            up.Click += (s, e) => Up();
            Filter = new TextBox { Dock = DockStyle.Fill };
            tips.SetToolTip(Filter, "Only names with this text in them");
            Kind = Choice(100, "Which files the list shows", "Shapes and trains", "Shapes (.s)", "Engines and wagons", "Consists (.con)");
            Kind.Dock = DockStyle.Fill;
            List = new ListView { Dock = DockStyle.Fill, View = View.Details, VirtualMode = true, FullRowSelect = true, HideSelection = false, MultiSelect = true };
            List.Columns.Add("Name", 210); List.Columns.Add("Size", 70, HorizontalAlignment.Right);
            Keep = new CheckBox { Text = "Keep the shown ones and add", AutoSize = true, Dock = DockStyle.Bottom, Padding = new Padding(4, 2, 0, 4) };
            tips.SetToolTip(Keep, "The next choice is shown as well, also from another folder. Several files of one folder: Ctrl or Shift click");
            var top = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(4, 4, 4, 0) };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var folders = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
            folders.Controls.Add(browse); folders.Controls.Add(up);
            top.Controls.Add(Caption("Folder:"), 0, 0); top.Controls.Add(Address, 1, 0);
            top.Controls.Add(folders, 1, 1);
            top.Controls.Add(Caption("Show:"), 0, 2); top.Controls.Add(Kind, 1, 2);
            top.Controls.Add(Caption("Filter:"), 0, 3); top.Controls.Add(Filter, 1, 3);

            // Right: the view, its buttons above, the facts below.
            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6, 1, 0, 1) };
            const float side = Microsoft.Xna.Framework.MathHelper.PiOver2;
            bar.Controls.AddRange(new Control[]
            {
                Button_("Fit", "The whole model in view, turning round its middle (F)", View3D.Fit),
                Button_("Front", "From the front (the end that leads when a train runs forward)", () => View3D.LookFrom(0, 0)),
                Button_("Back", "From the back", () => View3D.LookFrom(2 * side, 0)),
                Button_("Left", "The left side", () => View3D.LookFrom(-side, 0)),
                Button_("Right", "The right side", () => View3D.LookFrom(side, 0)),
                Button_("Top", "From above", () => View3D.LookFrom(side, side)),
                Button_("Bottom", "From below", () => View3D.LookFrom(side, -side)),
                Button_("Log", "ORE-ShapeViewer.txt: errors and warnings of the shapes, engines, wagons and consists that were shown", ShowLog),
            });
            Versions = Choice(110, "Textures from the season and night folders; where there is no such file, the summer one", new[] { "Summer" }.Concat(ORE.Formats.ObjectImport.Versions).ToArray());
            Versions.SelectedIndexChanged += (s, e) => View3D.TextureVersion = Versions.SelectedIndex <= 0 ? "" : Versions.Text;
            Levels = Choice(150, "Detail level: Open Rails takes a simpler model farther away");
            Levels.SelectedIndexChanged += (s, e) => { if (!Fill) { View3D.Level = Math.Max(0, Levels.SelectedIndex); Parts.Set(Shown, View3D.Level); Describe(); } };
            Arrange = Choice(110, "Several files: all at the same place, or next to each other. The offsets on the right start from there", "In one place", "Side by side");
            // Also when the same entry is chosen again: it puts moved shapes back.
            Arrange.SelectionChangeCommitted += (s, e) =>
            {
                View3D.SideBySide = Arrange.SelectedIndex == 1;
                View3D.Arrange(Shown);
                foreach (var f in Shown) f.Up = f.Along = 0;
                View3D.Moved(); View3D.Fit();
                Offsets.Follow();
            };
            TrackChoice = Choice(150, "Track under the model, as long as the model. The top of its rails is height 0 of the model", "No track", "Dynamic track", "Track shape");
            TrackChoice.SelectedIndex = Math.Max(0, Math.Min(2, ViewportWindowSettings.ReadInt(TrackKey) ?? 0));
            TrackChoice.DropDownWidth = 260;
            TrackChoice.SelectedIndexChanged += (s, e) => ViewportWindowSettings.WriteInt(TrackKey, TrackChoice.SelectedIndex);
            Wire = Tick("Wire (m)", "Overhead wire above the model. Height above the foot of the track, as OverheadWireHeight in the route's .trk file", ViewportWindowSettings.ReadInt(WireKey) == 1, on => { View3D.ShowWire = on; WireHeight.Enabled = on; ViewportWindowSettings.WriteInt(WireKey, on ? 1 : 0); });
            UnitBox.Follow(Wire);
            WireHeight = new UnitBox { DecimalPlaces = 2, Increment = 0.1m, Minimum = 1, Maximum = 30, Width = 66, Margin = new Padding(0, 4, 6, 3), Enabled = Wire.Checked };
            View3D.ShowWire = Wire.Checked;
            FollowWire();
            WireHeight.ValueChanged += (s, e) =>
            {
                View3D.WireHeight = (float)WireHeight.Value;
                WireTyped = EditorSettings.Current.TrySetText(WireSetting, WireHeight.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), out _);
            };
            WireHeight.Leave += (s, e) => SaveWire();
            var wire = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
            wire.Controls.Add(Wire); wire.Controls.Add(WireHeight);
            bar.Controls.AddRange(new Control[]
            {
                With("Textures:", Versions), With("Detail:", Levels), Arrange, With("Track:", TrackChoice), wire,
                Tick("Grid", "Lines at height 0, or at the foot of the track, a yard or a meter apart, every tenth one stronger", true, on => View3D.ShowGrid = on),
                Tick("Back faces", "Also draw the backs of faces, which Open Rails leaves out", false, on => View3D.BothSides = on),
                Tick("Wireframe", "Only the edges of the triangles", false, on => View3D.Wireframe = on),
                With("Light:", Slider("Light on the model", 50, v => View3D.Brightness = 0.4f + v / 100f * 1.2f)),
                With("Background:", Slider("Dark to light", 45, v => View3D.Shade = v / 100f)),
            });
            Details = new TextBox { Dock = DockStyle.Bottom, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Height = 92, BackColor = SystemColors.Window };
            Status = new Label { Dock = DockStyle.Bottom, Height = 22, AutoEllipsis = true, Padding = new Padding(6, 3, 6, 0), Text = "Left drag: orbit    Wheel: zoom    Right or middle drag: move the focal point    Double-click the model: focal point there    F: fit" };

            Split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, Width = 1080, SplitterDistance = 300 };
            Split.Panel1.Controls.Add(List);
            Split.Panel1.Controls.Add(Keep);
            Split.Panel1.Controls.Add(top);
            Offsets = new OffsetsPane { Dock = DockStyle.Fill };
            Parts = new PartsPane(View3D) { Dock = DockStyle.Fill, Modal = show => Modal(show), Say = text => Status.Text = text };
            Side.Panel1.Controls.Add(Offsets);
            Side.Panel2.Controls.Add(Parts);
            Offsets.Moved += () => { View3D.Moved(); };
            Offsets.Animated += () => { View3D.Animate(); MotionKeys.Follow(); };
            MotionKeys.Switched += () => { View3D.Animate(); Offsets.Follow(); };
            Offsets.Removed += file => { Shown.Remove(file); ShowFiles(); };
            Split.Panel2.Controls.Add(View3D);
            Split.Panel2.Controls.Add(new Splitter { Dock = DockStyle.Right, Width = 5, MinExtra = 200, MinSize = 200 });
            Split.Panel2.Controls.Add(Side);
            Split.Panel2.Controls.Add(bar);
            Split.Panel2.Controls.Add(MotionKeys);
            Split.Panel2.Controls.Add(Status);
            Split.Panel2.Controls.Add(Details);
            Controls.Add(Split);

            Address.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Typed(); } };
            Filter.TextChanged += (s, e) => Sift();
            Kind.SelectedIndexChanged += (s, e) => Sift();
            List.RetrieveVirtualItem += (s, e) =>
            {
                var row = e.ItemIndex < Listed.Count ? Listed[e.ItemIndex] : new Row { Name = "" };
                e.Item = new ListViewItem(new[] { row.Folder ? "[" + row.Name + "]" : row.Name, row.Folder ? "" : (row.Size + 1023) / 1024 + " kB" });
            };
            // The right button only opens the menu.
            void Chosen() { Choose.Stop(); if (MouseButtons != MouseButtons.Right) Choose.Start(); }
            List.SelectedIndexChanged += (s, e) => Chosen();
            List.VirtualItemsSelectionRangeChanged += (s, e) => Chosen();
            var menu = new ContextMenuStrip();
            var add = menu.Items.Add("Add to the shown shapes", null, (s, e) => { AddNext = true; LoadSelected(); });
            var useAsTrack = menu.Items.Add("Use as the track shape", null, (s, e) => UseAsTrack());
            menu.Opening += (s, e) =>
            {
                var rows = Selected().Where(r => !r.Folder).ToList();
                e.Cancel = rows.Count == 0;
                add.Enabled = Shown.Count > 0;
                useAsTrack.Enabled = rows.Count == 1 && rows[0].Name.EndsWith(".s", StringComparison.OrdinalIgnoreCase);
            };
            List.ContextMenuStrip = menu;
            List.ItemActivate += (s, e) => { var row = Selected().FirstOrDefault(r => r.Folder); if (row != null) Go(row.Path); };
            List.KeyDown += (s, e) => { if (e.KeyCode == Keys.Back) { e.Handled = e.SuppressKeyPress = true; Up(); } };
            List.Resize += (s, e) => { if (List.ClientSize.Width > 150) List.Columns[0].Width = List.ClientSize.Width - List.Columns[1].Width - 4; };
            Choose.Tick += (s, e) => { Choose.Stop(); LoadSelected(); };
            Watch.Tick += (s, e) => TakeOver();
            View3D.Changed += Describe;
            Units.Changed += UnitsChanged;
            FormClosed += (s, e) =>
            {
                Units.Changed -= UnitsChanged;
                Choose.Dispose(); Watch.Dispose();
                Reading?.Cancel(); Listing?.Cancel();
                if (Folder != null) ViewportWindowSettings.WriteText(FolderKey, Folder);
                SaveWire();
            };
            Watch.Start();
        }

        bool WireTyped;
        /// <summary>The height typed here goes into the settings, once it is complete.</summary>
        void SaveWire()
        {
            if (!WireTyped) return;
            WireTyped = false;
            try { EditorSettings.Current.Save(WireSetting); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Status.Text = "The setting was not saved: " + e.Message; }
        }

        /// <summary>The height of the settings, also when it is changed there while this window is open.</summary>
        void FollowWire()
        {
            if (WireHeight.ContainsFocus) return;
            var height = Math.Max(WireHeight.Minimum, Math.Min(WireHeight.Maximum, (decimal)EditorSettings.Current.GetFloat(WireSetting, 6)));
            if (WireHeight.Value != height) WireHeight.Value = height;
            View3D.WireHeight = (float)height;
        }

        /// <summary>How a dialog is shown: in ORE the 3D view has to know that it waits.</summary>
        public Func<Func<DialogResult>, DialogResult> Modal = show => show();

        void Browse()
        {
            using (var dialog = new FolderBrowserDialog { Description = "Folder with shapes, engines, wagons or consists", UseDescriptionForTitle = true, ShowNewFolderButton = false })
            {
                if (Folder != null && Directory.Exists(Folder)) dialog.SelectedPath = Folder;
                if (Modal(() => dialog.ShowDialog(this)) == DialogResult.OK) { Pick = null; Go(dialog.SelectedPath); }
            }
        }

        /// <summary>The program itself, not a window of ORE.</summary>
        public bool Alone
        {
            set
            {
                if (!value) return;
                alone = true;
                ShowInTaskbar = ShowIcon = true;
                StartPosition = FormStartPosition.CenterScreen;
                Text = BuildInfo.Title(Text);
                try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath); } catch (Exception) { }
            }
        }
        bool alone;

        void ShowLog()
        {
            var path = ShapeViewerLog.FilePath;
            if (!File.Exists(path)) { Status.Text = "No errors were found so far, there is no log yet: " + path; return; }
            try { using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true })) { } }
            catch (Exception error) when (error is System.ComponentModel.Win32Exception || error is IOException) { Status.Text = path + ": " + error.Message; }
        }

        void UnitsChanged() { View3D.Invalidate(); Describe(); }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape && !alone) { Close(); return true; }
            // Not while something is typed or chosen in a list.
            if ((View3D.Focused || MotionKeys.ContainsFocus) && MotionKeys.Press(keyData)) return true;
            return base.ProcessCmdKey(ref msg, keyData);
        }

        #region Folders
        /// <summary>The folder used last, else the shapes of the route.</summary>
        public void Start()
        {
            var last = ViewportWindowSettings.ReadText(FolderKey);
            var places = new[] { last, RoutePath == null ? null : Path.Combine(RoutePath, "SHAPES"), BasePath == null ? null : Path.Combine(BasePath, "TRAINS", "TRAINSET"), BasePath, Path.GetPathRoot(Environment.CurrentDirectory) };
            Go(places.First(p => !string.IsNullOrEmpty(p) && Directory.Exists(p)));
        }

        /// <summary>Show this file, and its folder in the list.</summary>
        public void Open(string file)
        {
            Pick = Path.GetFileName(file);
            Filter.Text = "";
            Kind.SelectedIndex = 0;
            Go(Path.GetDirectoryName(file));
        }

        void Typed()
        {
            var text = Address.Text.Trim().Trim('"');
            if (File.Exists(text)) Open(Path.GetFullPath(text));
            else if (Directory.Exists(text)) Go(Path.GetFullPath(text));
            else Status.Text = "There is no such folder or file: " + text;
        }

        void Up()
        {
            var above = Folder == null ? null : Path.GetDirectoryName(Folder.Length > 3 ? Folder.TrimEnd('\\', '/') : Folder);
            if (above != null) { Pick = null; Go(above); }
        }

        void Go(string folder)
        {
            Folder = folder;
            Address.Text = folder;
            Listing?.Cancel();
            var stop = Listing = new CancellationTokenSource();
            Task.Run(() =>
            {
                var rows = new List<Row>();
                string problem = null;
                try
                {
                    foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
                    {
                        if (stop.IsCancellationRequested) return;
                        if (entry is DirectoryInfo d) { if ((d.Attributes & (FileAttributes.System | FileAttributes.Hidden)) != (FileAttributes.System | FileAttributes.Hidden)) rows.Add(new Row { Name = d.Name, Path = d.FullName, Folder = true }); }
                        else if (ShapeViewerLoader.CanShow(entry.Name)) rows.Add(new Row { Name = entry.Name, Path = entry.FullName, Size = ((FileInfo)entry).Length });
                    }
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is System.Security.SecurityException) { problem = error.Message; }
                rows = rows.OrderByDescending(r => r.Folder).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
                if (!stop.IsCancellationRequested) Found = Tuple.Create(folder, rows, problem);
            });
        }

        void Sift()
        {
            var text = Filter.Text.Trim();
            bool Fits(Row r)
            {
                if (r.Folder) return text.Length == 0 || r.Name.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;
                var type = Path.GetExtension(r.Name).ToLowerInvariant();
                if (Kind.SelectedIndex == 1 && type != ".s" || Kind.SelectedIndex == 2 && type != ".eng" && type != ".wag" || Kind.SelectedIndex == 3 && type != ".con") return false;
                return text.Length == 0 || r.Name.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;
            }
            List.SelectedIndices.Clear();
            Listed = All.Where(Fits).ToList();
            // Scrolled down, a shorter list made Windows Forms ask for a row that is gone (NullReferenceException in set_TopItem).
            if (List.IsHandleCreated && List.VirtualListSize > 0 && Listed.Count < List.VirtualListSize) List.EnsureVisible(0);
            List.VirtualListSize = Listed.Count;
            List.Invalidate();
        }

        IEnumerable<Row> Selected() => List.SelectedIndices.Cast<int>().Where(i => i < Listed.Count).Select(i => Listed[i]);
        #endregion

        #region Reading
        void LoadSelected()
        {
            var files = Selected().Where(r => !r.Folder).Select(r => r.Path).ToList();
            if (files.Count == 0) { AddNext = false; return; }
            // Started without a content folder: the one that holds the first shown file.
            if (BasePath == null && RoutePath == null && (BasePath = ShapeViewerLoader.ContentAbove(files[0])) != null) TrackAsked = null;
            var adding = AddNext || Keep.Checked;
            AddNext = false;
            if (adding) files = Shown.Select(f => f.File.File).Concat(files).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            Adding = adding;
            Reading?.Cancel();
            var stop = Reading = new CancellationTokenSource();
            var had = Shown.Select(f => f.File).ToDictionary(f => f.File, StringComparer.OrdinalIgnoreCase);
            var shapes = Shown.SelectMany(f => f.File.Pieces).Select(p => p.Shape).Distinct().ToList();
            Busy = "Reading...";
            Task.Run(() =>
            {
                try
                {
                    var loader = new ShapeViewerLoader(shapes, stop.Token) { RoutePath = RoutePath, ContentPath = BasePath };
                    var result = new List<ViewedFile>();
                    foreach (var file in files)
                    {
                        if (files.Count > 1) Busy = "Reading " + (result.Count + 1) + " of " + files.Count + "...";
                        result.Add(had.TryGetValue(file, out var known) ? known : loader.Load(file));
                    }
                    if (!stop.IsCancellationRequested) Read = result;
                }
                catch (OperationCanceledException) { }
            });
        }

        /// <summary>The read that is under way adds to the shown shapes, which stay where they are.</summary>
        bool Adding;

        /// <summary>The chosen shape goes into the settings and under the model.</summary>
        void UseAsTrack()
        {
            var row = Selected().FirstOrDefault(r => !r.Folder);
            if (row == null) return;
            var global = RoutePath != null ? ORE.Formats.MstsReferenceStore.GlobalShapesFolder(RoutePath) : BasePath == null ? null : Path.Combine(BasePath, "GLOBAL", "SHAPES");
            var name = global != null && string.Equals(Path.GetFullPath(Path.GetDirectoryName(row.Path)), Path.GetFullPath(global), StringComparison.OrdinalIgnoreCase) ? row.Name : row.Path;
            if (EditorSettings.Current.TrySetText(ShapeSetting, name, out var error))
                try { EditorSettings.Current.Save(ShapeSetting); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { error = e.Message; }
            if (error != null) Status.Text = "The setting was not saved: " + error;
            TrackChoice.SelectedIndex = 2;
        }

        /// <summary>Reads the track when another one is chosen, here or in the settings.</summary>
        void LookAtTrack()
        {
            var shape = EditorSettings.Current.GetString(ShapeSetting, "A1t10mStrt.s").Trim();
            var entry = "Track shape (" + (shape.Length == 0 ? "none chosen" : Path.GetFileName(shape)) + ")";
            if ((string)TrackChoice.Items[2] != entry && !TrackChoice.DroppedDown) TrackChoice.Items[2] = entry;
            var asked = TrackChoice.SelectedIndex <= 0 ? "" : TrackChoice.SelectedIndex == 1 ? "dynamic" : "shape " + shape;
            if (asked == TrackAsked) return;
            TrackAsked = asked;
            TrackProblem = null;
            if (asked.Length == 0) { TakeTrack(null); return; }
            var dynamic = TrackChoice.SelectedIndex == 1;
            if (!dynamic && BasePath == null && RoutePath == null && !Path.IsPathRooted(shape)) { TrackProblem = "no GLOBAL folder is known: choose the content folder in ORE's launcher"; TakeTrack(null); return; }
            var content = BasePath;
            var profile = dynamic ? Profile?.Invoke() : null;
            Task.Run(() =>
            {
                try
                {
                    var loader = new ShapeViewerLoader(new ViewedShape[0], CancellationToken.None) { RoutePath = RoutePath, ContentPath = content };
                    if (content != null) Sections ??= ShapeViewerProgram.Sections(RoutePath, content);
                    if (dynamic && profile == null) throw new InvalidDataException("the route has no track profile");
                    TrackRead = Tuple.Create(asked, dynamic ? loader.DynamicTrack(profile) : loader.TrackShape(shape, Sections), (string)null);
                }
                catch (Exception error) { ShapeViewerLog.Problems("Track under the model", new[] { "Error: " + error.Message }); TrackRead = Tuple.Create(asked, (ViewedTrack)null, error.Message); }
            });
        }

        void TakeTrack(ViewedTrack track)
        {
            View3D.Track = track;
            // Next to each other they need room for their tracks; shapes moved by hand stay.
            if (Shown.Count > 1 && Arrange.SelectedIndex == 1 && Shown.All(f => f.Up == 0 && f.Along == 0)) { View3D.Arrange(Shown); View3D.Moved(); View3D.Fit(); }
            ShowSide();
            Describe();
        }

        void ShowFiles()
        {
            FillLevels();
            View3D.Show(Shown, true);
            ShowSide();
            Describe();
        }

        void ShowSide()
        {
            Side.Visible = Shown.Any(f => f.File.Pieces.Count > 0);
            var offsets = Offsets.Set(Shown, View3D.Track != null);
            Side.Panel1Collapsed = offsets == 0;
            if (offsets > 0 && offsets != SideFor) Side.SplitterDistance = Math.Max(Side.Panel1MinSize, Math.Min(Side.Height / 2, Offsets.Wanted));
            SideFor = offsets;
            Parts.Set(Shown, View3D.Level);
            MotionKeys.Set(Shown);
        }

        void TakeOver()
        {
            var found = Found;
            if (found != null)
            {
                Found = null;
                if (found.Item1 == Folder)
                {
                    All = found.Item2;
                    Sift();
                    if (found.Item3 != null) Status.Text = found.Item3;
                    var at = Pick == null ? -1 : Listed.FindIndex(r => !r.Folder && r.Name.Equals(Pick, StringComparison.OrdinalIgnoreCase));
                    if (Pick != null && at < 0 && found.Item3 == null) Status.Text = Pick + " is not in this folder";
                    Pick = null;
                    if (at >= 0) { List.SelectedIndices.Add(at); List.EnsureVisible(at); }
                    else if (Listed.Count > 0) List.EnsureVisible(0);
                }
            }
            LookAtTrack();
            FollowWire();
            var track = TrackRead;
            if (track != null)
            {
                TrackRead = null;
                if (track.Item1 == TrackAsked) { TrackProblem = track.Item3; TakeTrack(track.Item2); }
            }
            var read = Read;
            if (read != null)
            {
                Read = null; Busy = null;
                // The same view for the next shape of a row of alike ones would hide a small one: always fit.
                var stay = Adding ? Shown : new List<ShownFile>();
                Shown = stay.Concat(read.Where(f => !stay.Any(o => o.File == f)).Select(f => new ShownFile { File = f })).ToList();
                View3D.Arrange(Shown, stay.Count);
                ShowFiles();
                if (DebugLog.On) DebugLog.Write("shape viewer", string.Join(", ", Shown.Select(f => f.File.Name)));
            }
            else if (Busy != null) Details.Text = Busy;
        }

        void FillLevels()
        {
            var deepest = Shown.SelectMany(f => f.File.Pieces).Select(p => p.Shape).OrderByDescending(s => s.Levels.Count).FirstOrDefault();
            Fill = true;
            Levels.Items.Clear();
            for (var i = 0; i < (deepest?.Levels.Count ?? 0); i++) Levels.Items.Add((i + 1) + ": up to " + Units.Length(deepest.Levels[i].Distance, 0));
            if (Levels.Items.Count > 0) Levels.SelectedIndex = 0;
            Levels.Enabled = Levels.Items.Count > 1;
            Fill = false;
            View3D.Level = 0;
        }

        void Describe()
        {
            if (Shown.Count == 0) { Details.Text = TrackProblem ?? ""; return; }
            var level = Math.Max(0, Levels.SelectedIndex);
            var lines = new List<string>();
            foreach (var f in Shown.Select(f => f.File))
            {
                if (f.Pieces.Count > 0)
                {
                    var size = f.Box(level); var s = size.Max - size.Min;
                    lines.Add(f.Name + ": " + Units.Length(s.Z, 2) + " long, " + Units.Length(s.X, 2) + " wide, " + Units.Length(s.Y, 2) + " high; "
                        + f.Pieces.Sum(p => p.Shape.Level(level).Triangles).ToString("N0") + " triangles" + (f.Cars > 1 ? "; " + f.Cars + " cars" : f.Pieces.Count > 1 ? "; " + f.Pieces.Count + " shapes" : ""));
                }
                lines.AddRange(f.Problems.Distinct());
                if (f.Warnings.Count > 0) lines.Add(f.Name + ": " + (f.Warnings.Count == 1 ? "1 warning" : f.Warnings.Count + " warnings") + " in the log");
            }
            if (TrackProblem != null) lines.Add("Track: " + TrackProblem);
            else if (View3D.Track is ViewedTrack t)
            {
                lines.Add("Track: " + t.Name + (t.PieceText == null ? "" : ", " + t.PieceText + ", " + View3D.TrackCount + (View3D.TrackCount == 1 ? " piece" : " pieces")));
                if (t.Note != null) lines.Add(t.Note);
            }
            if (View3D.TexturesWaiting == 0) foreach (var f in Shown) ShapeViewerLog.Problems(f.File.File, View3D.TextureProblems(f));
            var missing = View3D.MissingTextures;
            var unread = View3D.UnreadTextures;
            lines.Add(View3D.TextureCount + " texture files" + (View3D.TexturesWaiting > 0 ? ", loading..." : ""));
            if (missing.Count > 0) lines.Add("Missing textures: " + string.Join(", ", missing));
            if (unread.Count > 0) lines.Add("Textures that can't be read: " + string.Join(", ", unread));
            var text = string.Join(Environment.NewLine, lines);
            if (Details.Text != text) Details.Text = text;
        }
        #endregion
    }
}
