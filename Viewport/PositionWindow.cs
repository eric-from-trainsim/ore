// ORE - Other Route Editor
// File: Viewport/PositionWindow.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-15 18:53 UTC  Created. Floating window showing where the camera is in the world:
//                         tile X/Z, X/Y/Z within the tile, ground height, compass heading, pitch,
//                         latitude/longitude. F2 shows/hides it.
//   2026-12-15 19:21 UTC  Toggle key is now F5.
//   2026-12-15 20:55 UTC  Track snap row: off / on / following.
//   2026-12-15 20:56 UTC  Row renamed Camera snap (C).
//   2026-12-15 23:17 UTC  Renamed: ORE = Other Route Editor.
//   2026-12-16 01:46 UTC  Go to: the launcher's drop-downs (Starting at = path starts, Location = stations, platforms,
//                         sidings) and a Jump button that moves the camera there. Opens at the top left of the 3D view
//                         (the Properties window docks on the right).
//   2026-12-16 22:40 UTC  Saved locations (user): type a name (or leave it empty for "Location <date time>") and press
//                         Save current to keep the camera's exact place, heading and pitch in the route's
//                         ORE-saved.mkr (SavedLocations). Pick one and press Go to return, Delete to remove it. The
//                         list also shows in the Locations menu and the launcher's Marker list.
//   2026-12-17 03:39 UTC  Top section is a grid (user): Pointer and Camera rows with x / y / z
//                         and tile, then lat / lon, then ground / heading / pitch and camera snap. Values are in
//                         read-only boxes (can be selected and copied). Pointer = the ground point under the mouse in
//                         the 3D view (kept while the mouse is elsewhere).
//   2026-12-17 03:53 UTC  Compact layout, about half the size (user): x / y / z / tile captions above the boxes, Camera
//                         row removed (lat / lon are now the pointer's; heading, pitch and snap stay in a View row).
//                         Go to is one drop-down (path starts prefixed "Path:", then stations, platforms and sidings)
//                         with Jump; Saved is its own drop-down with Jump. Name box, Save current and Delete removed:
//                         saving is on the right-click menu and Locations menu (Ctrl+L, dated name), renaming and
//                         deleting are in Settings > Saved Locations.
//   2026-12-17 04:55 UTC  Esc clears the selection (user) and returns to the 3D window.
//   2026-12-17 22:28 UTC  Pointer position in 3D view coordinates (EditorLayout), so it stays right with docked panels.
//   2026-12-18 01:05 UTC  User: dockable like the other panes (MakePane: title strip buttons dock left / right / float,
//                         Settings > General > Position pane position, default floating at the top left of the 3D
//                         view). Tile X, Z moved down to its own row under the pointer; window narrower (4 columns,
//                         shorter Go to / Saved drop-downs).
//   2026-12-22 20:08 UTC  Place box: jump to typed coordinates, latitude longitude or tile x z (G11).
//   2026-12-23 11:34 UTC  T6 (user): the height under the pointer follows Settings > General > Use imperial units.
//   2026-12-23 11:59 UTC  Latitude / longitude follow the route's grid origin.
//   2026-12-23 19:00 UTC  Title and hint show the keys mapped now.
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-27 03:27 UTC  User: the pointer rows stayed empty: they were only filled when the window had an owner, which it has not as a pane.
//                         Tile = the tile the camera is over, always up to date; the pointer's tile has its own row (Ptr tile). Esc and Jump
//                         give the keys back to the 3D view.
//   2026-12-27 19:29 UTC  User: a box to type a tile to jump to (To tile), under Go to.
//   2026-12-30 18:11 UTC  A close of this window is told to EditorLayout, so that a second click does not close ORE.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using Orts.Common;
using Orts.Viewer3D;

namespace ORE
{
    /// <summary>
    /// Floating tool window over the 3D view: where the mouse pointer is on the ground, the camera's view, and quick
    /// jumps to path starts, track locations and saved locations. Refreshed 10 times a second. It belongs to the 3D
    /// window (stays above it, closes with it) and closing it only hides it.
    /// </summary>
    class PositionWindow : Form
    {
        readonly Viewer Viewer;
        readonly Timer RefreshTimer;
        readonly TextBox PointerX, PointerY, PointerZ, CameraTile, PointerTile, Latitude, Longitude, Heading, Pitch, Snap;
        readonly ComboBox GoToCombo, SavedCombo;
        readonly TextBox CoordinatesBox, TileBox;
        readonly Button JumpButton, JumpSavedButton;
        readonly ToolTip Tips = new ToolTip();
        const string RouteDefaultStart = "Path: (route default start)";
        const int BoxWidth = 62;

        public PositionWindow(Viewer viewer)
        {
            Viewer = viewer;

            Text = "Position";
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.Font;
            Font = new Font("Segoe UI", 8.25f);
            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                // Esc clears the selection here too (user), unless it is closing an open drop-down list.
                if (e.KeyCode == Keys.Escape && !(ActiveControl is ComboBox open && open.DroppedDown))
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    Viewer.EditorSelection?.RequestClearSelection();
                    BackToView();
                }
            };

            var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Padding = new Padding(4) };
            Controls.Add(stack);

            // Pointer grid, captions above the boxes.
            // Four columns (label + three boxes); tile X, Z has its own row under the pointer (user: narrower window).
            var grid = new TableLayoutPanel { ColumnCount = 4, RowCount = 7, AutoSize = true, Margin = new Padding(0) };
            for (var c = 0; c < 4; c++)
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            grid.Controls.Add(Caption("x"), 1, 0);
            grid.Controls.Add(PointerYLabel = Caption("y"), 2, 0);
            ShowUnits();
            Units.Changed += ShowUnits;
            Disposed += (s, e) => Units.Changed -= ShowUnits;
            grid.Controls.Add(Caption("z"), 3, 0);
            grid.Controls.Add(RowLabel("Pointer"), 0, 1);
            PointerX = AddBox(grid, 1, 1, BoxWidth);
            PointerY = AddBox(grid, 2, 1, BoxWidth);
            PointerZ = AddBox(grid, 3, 1, BoxWidth);
            grid.Controls.Add(RowLabel("Tile"), 0, 2);
            CameraTile = AddBox(grid, 1, 2, BoxWidth, 2);
            grid.Controls.Add(RowLabel("Ptr tile"), 0, 3);
            PointerTile = AddBox(grid, 1, 3, BoxWidth, 2);
            grid.Controls.Add(Caption("lat"), 1, 4);
            grid.Controls.Add(Caption("lon"), 2, 4);
            grid.Controls.Add(RowLabel("Geo"), 0, 5);
            Latitude = AddBox(grid, 1, 5, BoxWidth);
            Longitude = AddBox(grid, 2, 5, BoxWidth);
            grid.Controls.Add(RowLabel("View"), 0, 6);
            Heading = AddBox(grid, 1, 6, BoxWidth);
            Pitch = AddBox(grid, 2, 6, BoxWidth);
            Snap = AddBox(grid, 3, 6, BoxWidth);
            Tips.SetToolTip(CameraTile, "Tile X, Z that the camera is over");
            Tips.SetToolTip(PointerTile, "Tile X, Z of the ground point under the mouse pointer: the pointer's x and z are in this tile");
            Tips.SetToolTip(Latitude, "Latitude of the ground point under the mouse pointer");
            Tips.SetToolTip(Longitude, "Longitude of the ground point under the mouse pointer");
            Tips.SetToolTip(Heading, "Camera heading, degrees clockwise from north");
            Tips.SetToolTip(Pitch, "Camera pitch, degrees");
            ORE.EditorKeys.Follow(Snap, () => Tips.SetToolTip(Snap, "Camera snap to the track" + ORE.EditorKeys.Hint("CameraSnapToggle")));
            stack.Controls.Add(grid);

            // Go to (path starts + track locations) and Saved, each with Jump.
            var jumps = new TableLayoutPanel { ColumnCount = 3, RowCount = 4, AutoSize = true, Margin = new Padding(0, 4, 0, 0) };
            jumps.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            jumps.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            jumps.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            GoToCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150, DropDownWidth = 340, Enabled = false, Margin = new Padding(0, 1, 2, 1), MaxDropDownItems = 25 };
            JumpButton = new Button { Text = "Jump", AutoSize = true, Enabled = false, Margin = new Padding(0, 0, 0, 0) };
            JumpButton.Click += (s, e) => Jump();
            Tips.SetToolTip(GoToCombo, "Path starts (as the launcher's Starting at), then stations, platforms and sidings");
            jumps.Controls.Add(RowLabel("Go to"), 0, 0);
            jumps.Controls.Add(GoToCombo, 1, 0);
            jumps.Controls.Add(JumpButton, 2, 0);
            TileBox = new TextBox { Width = 150, Margin = new Padding(0, 1, 2, 1), PlaceholderText = "tile x  z" };
            var jumpTile = new Button { Text = "Jump", AutoSize = true, Margin = new Padding(0, 0, 0, 0) };
            jumpTile.Click += (s, e) => JumpTyped(TileBox, true);
            TileBox.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.Handled = e.SuppressKeyPress = true; JumpTyped(TileBox, true); } };
            Tips.SetToolTip(TileBox, "Tile X and Z as shown above, such as -12308 14105 or -12308, 14105. Enter jumps to the middle of the tile");
            jumps.Controls.Add(RowLabel("To tile"), 0, 1);
            jumps.Controls.Add(TileBox, 1, 1);
            jumps.Controls.Add(jumpTile, 2, 1);
            SavedCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150, DropDownWidth = 340, Margin = new Padding(0, 1, 2, 1), MaxDropDownItems = 25 };
            JumpSavedButton = new Button { Text = "Jump", AutoSize = true, Margin = new Padding(0, 0, 0, 0) };
            JumpSavedButton.Click += (s, e) => JumpSaved();
            Tips.SetToolTip(SavedCombo, "Saved locations (" + SavedLocations.FileName + "). Save one with right-click > Save current location or Ctrl+L; rename or delete them in Settings > Saved Locations.");
            jumps.Controls.Add(RowLabel("Saved"), 0, 2);
            jumps.Controls.Add(SavedCombo, 1, 2);
            jumps.Controls.Add(JumpSavedButton, 2, 2);
            // G11: typed coordinates (MSTS: Home).
            CoordinatesBox = new TextBox { Width = 150, Margin = new Padding(0, 1, 2, 1) };
            var jumpCoordinates = new Button { Text = "Jump", AutoSize = true, Margin = new Padding(0, 0, 0, 0) };
            jumpCoordinates.Click += (s, e) => JumpTyped(CoordinatesBox, false);
            CoordinatesBox.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.Handled = e.SuppressKeyPress = true; JumpTyped(CoordinatesBox, false); } };
            Tips.SetToolTip(CoordinatesBox, "Latitude longitude (36.0123 -106.0456), or tile x z and metres in the tile (-12308 14105 250 -430; the metres can be left out: 'tile -12308 14105'). Enter jumps");
            jumps.Controls.Add(RowLabel("Place"), 0, 3);
            jumps.Controls.Add(CoordinatesBox, 1, 3);
            jumps.Controls.Add(jumpCoordinates, 2, 3);
            stack.Controls.Add(jumps);

            LoadLocationsInBackground();
            SavedLocations.Changed += OnSavedChanged;
            FillSaved();

            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;

            RefreshTimer = new Timer { Interval = 100 };
            RefreshTimer.Tick += (s, e) => UpdateValues();
            RefreshTimer.Start();
        }

        readonly Label PointerYLabel;

        /// <summary>Height in the chosen units; x and z are places in the tile and stay as the files have them.</summary>
        void ShowUnits() => PointerYLabel.Text = Units.Imperial ? "y (ft)" : "y";

        static Label Caption(string text) => new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Bottom, Margin = new Padding(0, 0, 0, 0), ForeColor = SystemColors.GrayText };

        static Label RowLabel(string text) => new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 3, 4, 0) };

        /// <summary>A read-only value box (can be selected and copied).</summary>
        static TextBox AddBox(TableLayoutPanel table, int column, int row, int width, int span = 1)
        {
            var box = new TextBox
            {
                ReadOnly = true,
                Text = "-",
                Width = width,
                Font = new Font("Consolas", 8.25f),
                BackColor = SystemColors.Window,
                Margin = new Padding(0, 0, 2, 1),
                TabStop = false,
            };
            table.Controls.Add(box, column, row);
            if (span > 1)
            {
                table.SetColumnSpan(box, span);
                box.Dock = DockStyle.Fill;
            }
            return box;
        }

        static void SetText(TextBox box, string text)
        {
            if (box.Text != text && !box.Focused)
                box.Text = text;
        }

        /// <summary>The pane this window lives in (set by MakePane).</summary>
        public EditorLayout.DockHost Host { get; private set; }

        /// <summary>True while the window (or its pane) is on screen.</summary>
        public bool Showing => Host != null ? Host.Visible : Visible;

        /// <summary>Make this window the contents of a dockable pane (left, right or floating, like the other panes).</summary>
        public EditorLayout.DockHost MakePane(int order, string settingKey, Form gameForm)
        {
            AutoSize = false;
            TopLevel = false;
            FormBorderStyle = FormBorderStyle.None;
            Dock = DockStyle.Fill;
            AutoScroll = true;
            var size = PreferredSize;
            Host = new EditorLayout.DockHost(this, "Position", "Position", order, settingKey)
            {
                // Floating: just big enough for the contents, at the top left of the 3D view the first time.
                DefaultFloatSize = new Size(size.Width + 24, size.Height + 24 + 40),
                DefaultFloatPlace = () =>
                {
                    var area = gameForm.RectangleToScreen(gameForm.ClientRectangle);
                    return new Point(area.Left + 12, area.Top + 40);
                },
            }.WithKey("Position", "PositionWindow");
            Show();
            return Host;
        }

        /// <summary>F5 and Locations > Position window.</summary>
        public void TogglePane()
        {
            if (Host != null) Host.Toggle();
            else if (Visible) Hide();
            else Show(Owner);
        }

        /// <summary>Place the window at the top left inside the 3D window the first time it is shown.</summary>
        public void ShowBeside(Form gameForm)
        {
            var area = gameForm.RectangleToScreen(gameForm.ClientRectangle);
            Location = new Point(area.Left + 12, area.Top + 40);
            Show(gameForm);
        }

        /// <summary>Path starts and track locations are read off the UI thread (paths can take a moment).</summary>
        void LoadLocationsInBackground()
        {
            var routePath = Viewer.Simulator.RoutePath;
            System.Threading.Tasks.Task.Run(() =>
            {
                var starts = RouteLocations.PathStarts(routePath);
                var places = RouteLocations.TrackItems(routePath);
                try
                {
                    BeginInvoke((Action)(() => FillLocations(starts, places)));
                }
                catch (InvalidOperationException)
                {
                    // Window closed (or not created yet: filled when it is).
                    HandleCreated += (s, e) => BeginInvoke((Action)(() => FillLocations(starts, places)));
                }
            });
        }

        void FillLocations(List<RouteLocation> starts, List<RouteLocation> places)
        {
            if (IsDisposed || JumpButton.Enabled)
                return;
            GoToCombo.Items.Clear();
            GoToCombo.Items.Add(RouteDefaultStart);
            foreach (var start in starts)
                GoToCombo.Items.Add(new RouteLocation { Text = "Path: " + start.Text, Start = start.Start });
            foreach (var place in places)
                GoToCombo.Items.Add(place);
            GoToCombo.SelectedIndex = 0;
            GoToCombo.Enabled = true;
            JumpButton.Enabled = true;
        }

        /// <summary>Jump to the chosen path start or track location (route default = the .trk RouteStart).</summary>
        void Jump()
        {
            var camera = Viewer.EditorCamera;
            if (camera == null)
                return;
            OreStartLocation target;
            if (GoToCombo.SelectedItem is RouteLocation place)
                target = place.Start;
            else
            {
                var routeStart = Viewer.Simulator.TRK.Tr_RouteFile.RouteStart;
                target = new OreStartLocation { HasStart = true, TileX = (int)routeStart.WX, TileZ = (int)routeStart.WZ, X = (float)routeStart.X, Y = 0, Z = (float)routeStart.Z, HasHeading = true, HeadingDeg = 0 };
            }
            camera.JumpTo(target);
        }

        /// <summary>Jump to the place typed in this box; tile = it holds a tile, never latitude and longitude.</summary>
        void JumpTyped(TextBox box, bool tile)
        {
            var camera = Viewer.EditorCamera;
            if (camera == null) return;
            var target = tile ? RouteMarkers.ParseTile(box.Text, out var problem) : RouteMarkers.ParseCoordinates(box.Text, out problem);
            if (target == null) { Tips.Show(problem, box, 0, box.Height, 4000); return; }
            camera.JumpTo(target);
            BackToView();
        }

        void OnSavedChanged()
        {
            if (IsDisposed || !IsHandleCreated)
                return;
            BeginInvoke((Action)FillSaved);
        }

        /// <summary>Refill the Saved list from the file, keeping the current choice when it is still there.</summary>
        void FillSaved()
        {
            if (IsDisposed)
                return;
            var select = (SavedCombo.SelectedItem as RouteLocation)?.Text;
            SavedCombo.Items.Clear();
            try
            {
                foreach (var entry in SavedLocations.Read(Viewer.Simulator.RoutePath))
                    SavedCombo.Items.Add(new RouteLocation { Text = entry.Name, Start = entry.Place });
            }
            catch (Exception error)
            {
                SavedCombo.Items.Add("(can't read " + SavedLocations.FileName + ": " + error.Message + ")");
            }
            if (SavedCombo.Items.Count == 0)
                SavedCombo.Items.Add("(none saved yet)");
            SavedCombo.SelectedIndex = 0;
            if (select != null)
                for (var i = 0; i < SavedCombo.Items.Count; i++)
                    if (SavedCombo.Items[i] is RouteLocation r && r.Text == select)
                        SavedCombo.SelectedIndex = i;
            var any = SavedCombo.Items[0] is RouteLocation;
            SavedCombo.Enabled = JumpSavedButton.Enabled = any;
        }

        /// <summary>Save the camera's view under a name (empty = dated name). Returns the name used, or null with the error.</summary>
        public static string SaveCurrentLocation(Viewer viewer, string wantedName, out string error)
        {
            error = null;
            var camera = viewer.EditorCamera;
            if (camera == null)
            {
                error = "no camera";
                return null;
            }
            try
            {
                return SavedLocations.Add(viewer.Simulator.RoutePath, wantedName, camera.CurrentAsSaved(wantedName ?? ""));
            }
            catch (Exception e)
            {
                error = e.Message;
                System.Diagnostics.Trace.TraceWarning("ORE saved locations: {0}", e.Message);
                return null;
            }
        }

        void JumpSaved()
        {
            if (SavedCombo.SelectedItem is RouteLocation place)
                Viewer.EditorCamera?.JumpTo(place.Start);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // Closing by the user only hides the window (F5 brings it back); it is disposed with the 3D window.
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                if (Host != null) Host.Hide(); else Hide();
                EditorLayout.WindowClosed();
                return;
            }
            RefreshTimer.Stop();
            SavedLocations.Changed -= OnSavedChanged;
            base.OnFormClosing(e);
        }

        void UpdateValues()
        {
            var camera = Viewer.EditorCamera;
            if (camera == null || !Showing)
                return;
            var inv = CultureInfo.InvariantCulture;

            var tile = TileOf(camera.CameraWorldLocation);
            SetText(CameraTile, tile.X.ToString(inv) + ", " + tile.Z.ToString(inv));
            var heading = camera.HeadingDegrees;
            SetText(Heading, heading.ToString("F1", inv) + " " + CompassPoint(heading));
            SetText(Pitch, camera.PitchDegrees.ToString("F1", inv));
            SetText(Snap, !OreEditorCamera.TrackSnap ? "off" : camera.IsFollowingTrack ? "follow" : "on");

            UpdatePointer(inv);
        }

        /// <summary>The tile a place is over; its x and z may be past the border of the tile it is given in.</summary>
        internal static (int X, int Z) TileOf(ORTS.Common.WorldLocation at) =>
            (at.TileX + (int)Math.Floor((at.Location.X + 1024) / 2048), at.TileZ + (int)Math.Floor((at.Location.Z + 1024) / 2048));

        /// <summary>Back to the 3D view. As a pane this form has no owner.</summary>
        void BackToView()
        {
            if (Host != null) EditorLayout.TakeFocusBack(); else Owner?.Activate();
        }

        /// <summary>Pointer rows: the ground point under the mouse when it is over the 3D view.</summary>
        void UpdatePointer(CultureInfo inv)
        {
            var selection = Viewer.EditorSelection;
            if (selection == null)
                return;
            var client = EditorLayout.ViewPointFromScreen(Control.MousePosition);
            var viewport = Viewer.DefaultViewport;
            if (client.X < 0 || client.X >= viewport.Width || client.Y >= viewport.Height || client.Y < ObjectSelection.TopMarginPixels || Form.ActiveForm == this)
                return;
            try
            {
                var ground = selection.GroundAtScreen(client.X, client.Y);
                if (ground == null)
                    return;
                var g = ground.Value;
                SetText(PointerX, g.Location.X.ToString("F2", inv));
                SetText(PointerY, (g.Location.Y * (Units.Imperial ? Units.FeetPerMetre : 1)).ToString(Units.Imperial ? "F1" : "F2", inv));
                SetText(PointerZ, g.Location.Z.ToString("F2", inv));
                SetText(PointerTile, g.TileX.ToString(inv) + ", " + g.TileZ.ToString(inv));
                var at = ORE.Geo.MstsGeo.ToLatLon(g.TileX, g.TileZ, g.Location.X, g.Location.Z);
                SetText(Latitude, at.Lat.ToString("F6", inv));
                SetText(Longitude, at.Lon.ToString("F6", inv));
            }
            catch (Exception)
            {
            }
        }

        static readonly string[] Points = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };

        internal static string CompassPoint(float headingDegrees)
        {
            return Points[(int)Math.Round(headingDegrees / 45f) % 8];
        }
    }
}
