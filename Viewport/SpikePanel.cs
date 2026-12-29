// ORE - Other Route Editor
// File: Viewport/SpikePanel.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-18 14:27 UTC  Created (P3). The Spike path pane, separate from Object placement (user: "Spikes may require a
//                         form separate from the object library form"): kind Track / Road / Objects, Start / Pause /
//                         Stop (build) / Cancel, track profile, object spacing and side offset, height of the next spike
//                         above the ground, top-down view option (remembered), mouse help and the status line (red when
//                         the path is refused or breaks a limit). Docks left / right / floats like the other panes
//                         (Settings spikeDockSide).
//   2026-12-18 19:58 UTC  Selected spike line (number, height above ground) with a Delete spike button; help text
//   2026-12-22 02:51 UTC  Button renamed Stop (build) -> Apply (user, 12-22).
//   2026-12-22 02:51 UTC  Path length (approximate, between spikes) shown in the pane's mode line.
//                         explains selecting, the 3-axis arrows and deleting.
//   2026-12-23 11:34 UTC  T6 (user): lengths follow Settings > General > Use imperial units (Units, UnitBox).
//   2026-12-23 22:57 UTC  The side offset follows Settings while the route is open.
//   2026-12-24 21:31 UTC  User: no more flicker while spiking. The measurements have their own lines with fixed room (nothing moves
//                         when a number gets longer), are drawn at most about 3 times a second, and only when they changed.
//   2026-12-26 17:11 UTC  User: no route-specific settings (text).
//   2026-12-27 02:34 UTC  User: ticks for another track on the left / right of the path as the camera sees it, and the track spacing.
//   2026-12-27 02:48 UTC  User: Straighten track: End curve radius, shown while it runs.
//   2026-12-28 23:35 UTC  Apply asks when Smooth angle goes over the ruling grade.

using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Orts.Viewer3D;

namespace ORE
{
    public sealed class SpikePanel : UserControl
    {
        readonly ObjectSelection Selection;
        readonly ComboBox KindBox, ProfileBox;
        readonly Button StartButton, PauseButton, StopButton, CancelButton, DeleteSpikeButton;
        readonly Label SelectedLabel;
        readonly NumericUpDown SpacingBox, OffsetBox, HeightBox;
        readonly CheckBox TopDownBox;
        readonly Label ModeLabel, LengthLabel, ObjectLabel, StatusLabel, HelpLabel;
        readonly Label ProfileCaption, SpacingCaption, OffsetCaption, SidesCaption, TrackSpacingCaption;
        readonly CheckBox LeftBox, RightBox;
        readonly FlowLayoutPanel SidesRow;
        readonly UnitBox TrackSpacingBox;
        readonly Label EndRadiusCaption;
        readonly UnitBox EndRadiusBox;
        bool filling;

        /// <summary>User: measurements are drawn at most this often (milliseconds), so they can be read and don't flicker.</summary>
        const int RedrawEvery = 300;
        readonly Timer Later = new Timer();
        DateTime lastRefresh = DateTime.MinValue;
        (bool, bool, SpikeKind, SpikeMode, int, int) shownState;

        /// <summary>A table that draws in one go.</summary>
        sealed class SteadyTable : TableLayoutPanel
        {
            public SteadyTable() { DoubleBuffered = true; }
        }

        /// <summary>A measurement line on the full width of the pane with its own fixed height: a longer or shorter number moves nothing.</summary>
        Label Fixed(int lines, Font font = null)
        {
            var label = new Label { AutoSize = false, AutoEllipsis = lines == 1, Width = 100, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 4, 0, 2) };
            if (font != null) label.Font = font;
            label.Height = LinesHigh(label, lines);
            return label;
        }

        int LinesHigh(Label label, int lines) => (label.Font ?? Font).Height * lines + 4;

        /// <summary>Text that is the same is not set again: setting it draws the pane anew.</summary>
        static void Put(Control control, string text)
        {
            if (control.Text != text) control.Text = text;
        }

        public SpikePanel(ObjectSelection selection)
        {
            Selection = selection;
            Dock = DockStyle.Fill;
            AutoScroll = true;
            Font = new Font("Segoe UI", 9f);
            DoubleBuffered = true;
            var table = new SteadyTable { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(6) };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            Label Caption(string text) => UnitBox.Follow(new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 6, 0) });
            void Row(Control left, Control right)
            {
                table.RowCount++;
                if (right == null)
                {
                    table.Controls.Add(left, 0, table.RowCount - 1);
                    table.SetColumnSpan(left, 2);
                }
                else
                {
                    table.Controls.Add(left, 0, table.RowCount - 1);
                    table.Controls.Add(right, 1, table.RowCount - 1);
                }
            }

            KindBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left | AnchorStyles.Right };
            KindBox.Items.AddRange(new object[] { "Track", "Road", "Objects (repeat the chosen library object)" });
            KindBox.SelectedIndex = 0;
            KindBox.SelectedIndexChanged += (s, e) =>
            {
                if (filling) return;
                if (!SpikeTool.Running) SpikeTool.Kind = (SpikeKind)KindBox.SelectedIndex;
                FillProfiles();
                RefreshState();
            };
            Row(Caption("Kind"), KindBox);

            ModeLabel = new Label { AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(0, 2, 0, 4) };
            Row(ModeLabel, null);
            LengthLabel = Fixed(1);
            Row(LengthLabel, null);

            var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
            Button Make(string text, string tip, EventHandler click)
            {
                var b = new Button { Text = text, AutoSize = true, Margin = new Padding(0, 2, 4, 2) };
                new ToolTip().SetToolTip(b, tip);
                b.Click += click;
                buttons.Controls.Add(b);
                return b;
            }
            StartButton = Make("Start", "Start a new spike path: click spikes in the 3D view", (s, e) =>
            {
                SpikeTool.Profile = ProfileValue();
                SpikeTool.Spacing = (float)SpacingBox.Value;
                SpikeTool.SideOffset = (float)OffsetBox.Value;
                Selection?.BeginSpikePath((SpikeKind)KindBox.SelectedIndex);
                EditorLayout.TakeFocusBack();
            });
            PauseButton = Make("Pause", "Pause: the path stays, the mouse selects and the view moves as usual; Resume carries on", (s, e) =>
            {
                SpikeTool.Paused = !SpikeTool.Paused;
                SpikeTool.NotifyChanged();
                EditorLayout.TakeFocusBack();
            });
            StopButton = Make("Apply", "Apply: build the path as dynamic track / road (pending TDB adds, orange) or the repeated objects, as one undo step", (s, e) =>
            {
                SpikeTool.Profile = ProfileValue();
                SpikeTool.Spacing = (float)SpacingBox.Value;
                SpikeTool.SideOffset = (float)OffsetBox.Value;
                SpikeTool.RequestApply();
                EditorLayout.TakeFocusBack();
            });
            CancelButton = Make("Cancel", "Leave without building", (s, e) =>
            {
                SpikeTool.CancelRequested = true;
                EditorLayout.TakeFocusBack();
            });
            Row(buttons, null);

            ProfileBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left | AnchorStyles.Right };
            ProfileBox.SelectedIndexChanged += (s, e) => { if (!filling) SpikeTool.Profile = ProfileValue(); };
            ProfileCaption = Caption("Track profile");
            Row(ProfileCaption, ProfileBox);

            // User: more tracks beside the path, on the side the camera sees them.
            CheckBox Side(string text, string tip, bool left)
            {
                var box = new CheckBox { Text = text, AutoSize = true, Margin = new Padding(0, 2, 10, 2) };
                new ToolTip().SetToolTip(box, tip);
                box.CheckedChanged += (s, e) => { if (!filling) SpikeTool.SetCameraSide(left, box.Checked); };
                return box;
            }
            LeftBox = Side("Left", "One more track on the left of the path, as you see it now. The tracks stay where they are when you turn the camera; seen from the other end the ticks change places", true);
            RightBox = Side("Right", "One more track on the right of the path, as you see it now. The tracks stay where they are when you turn the camera; seen from the other end the ticks change places", false);
            SidesRow = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
            SidesRow.Controls.Add(LeftBox);
            SidesRow.Controls.Add(RightBox);
            SidesCaption = Caption("Another track");
            Row(SidesCaption, SidesRow);
            TrackSpacingBox = new UnitBox { Minimum = 1, Maximum = 100, DecimalPlaces = 2, Increment = 0.1m, Value = (decimal)SpikeTool.TrackSpacing, Width = 80 };
            TrackSpacingBox.ValueChanged += (s, e) => { if (!filling) SpikeTool.SetTrackSpacing((float)TrackSpacingBox.Value); };
            new ToolTip().SetToolTip(TrackSpacingBox, "From the center line of the path to the center line of the track beside it");
            TrackSpacingCaption = Caption("Track spacing (m)");
            Row(TrackSpacingCaption, TrackSpacingBox);
            EndRadiusBox = new UnitBox { Minimum = 20, Maximum = 20000, DecimalPlaces = 0, Increment = 50, Value = (decimal)SpikeTool.EndRadius, Width = 80 };
            EndRadiusBox.ValueChanged += (s, e) => { if (!filling) SpikeTool.SetEndRadius((float)EndRadiusBox.Value); };
            new ToolTip().SetToolTip(EndRadiusBox, "Straighten track: the curve at each end that leads into the straight line. Larger = gentler and longer");
            EndRadiusCaption = Caption("End curve radius (m)");
            Row(EndRadiusCaption, EndRadiusBox);

            ObjectLabel = new Label { AutoSize = true, MaximumSize = new Size(320, 0), Margin = new Padding(0, 4, 0, 2) };
            Row(ObjectLabel, null);
            SpacingBox = new UnitBox { Minimum = 0.5m, Maximum = 1000, DecimalPlaces = 1, Increment = 1, Value = (decimal)Math.Max(0.5f, SpikeTool.Spacing), Width = 80 };
            SpacingBox.ValueChanged += (s, e) => { if (!filling) { SpikeTool.Spacing = (float)SpacingBox.Value; SpikeTool.NotifyChanged(); } };
            SpacingCaption = Caption("Spacing (m)");
            Row(SpacingCaption, SpacingBox);
            OffsetBox = new UnitBox { Minimum = -100, Maximum = 100, DecimalPlaces = 2, Increment = 0.5m, Value = (decimal)Math.Max(-100f, Math.Min(100f, SpikeTool.SideOffset)), Width = 80 };
            OffsetBox.ValueChanged += (s, e) => { if (!filling) { SpikeTool.SideOffset = (float)OffsetBox.Value; SpikeTool.NotifyChanged(); } };
            OffsetCaption = Caption("Side offset (m, + = right)");
            Row(OffsetCaption, OffsetBox);

            SelectedLabel = Fixed(1);
            DeleteSpikeButton = new Button { Text = "Delete spike", AutoSize = true };
            new ToolTip().SetToolTip(DeleteSpikeButton, "Remove the selected spike (Del in the 3D view does the same)");
            DeleteSpikeButton.Click += (s, e) => { SpikeTool.DeleteSpikeRequested = true; EditorLayout.TakeFocusBack(); };
            Row(SelectedLabel, null);
            Row(DeleteSpikeButton, null);

            HeightBox = new UnitBox { Minimum = -200, Maximum = 500, DecimalPlaces = 1, Increment = 0.5m, Value = 0, Width = 80 };
            HeightBox.ValueChanged += (s, e) => { if (!filling) SpikeTool.HeightAboveGround = (float)HeightBox.Value; };
            Row(Caption("Next spike above ground (m)"), HeightBox);

            TopDownBox = new CheckBox { Text = "Top-down view while spiking", AutoSize = true, Checked = SpikeTool.TopDown };
            TopDownBox.CheckedChanged += (s, e) => { if (!filling) SpikeTool.SetTopDown(TopDownBox.Checked); };
            Row(TopDownBox, null);

            StatusLabel = Fixed(StatusLines, new Font("Segoe UI", 9f, FontStyle.Bold));
            Row(StatusLabel, null);

            HelpLabel = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(320, 0),
                ForeColor = SystemColors.GrayText,
                Margin = new Padding(0, 6, 0, 0),
                Text = "Click on the ground: add a spike (it goes where it lengthens the path least) and select it\r\n"
                    + "Click near an open end: start / end the path on it (direction kept)\r\n"
                    + "Click a spike: select it (white, ring, 3 arrows). Drag an arrow: move along that axis only (red X east, green up, blue Z north; Ctrl = 0.1 m steps); drag the white square or the spike: move along the ground\r\n"
                    + "Del or Delete spike: remove the selected spike   Shift+click: remove a spike   Backspace: remove the last added   Esc: unselect\r\n"
                    + "NumPad 9 / 3: next spike up / down 0.5 m (Ctrl 0.1 m)\r\n"
                    + "Another track, Left / Right: parallel tracks beside the path, built, edited and undone together with it\r\n"
                    + "The orange band shows the track, its edges also through the ground; red = refused (crosses itself, doubles back, too long).\r\n"
                    + "Step length, curvature change and the maximum length are in Settings > Track.\r\n"
                    + "Tools > Smooth curve / Smooth angle / Straighten track load a selected run here; right-click Edit spike path reopens a built path.\r\n"
                    + "Keys and menu items of other commands leave the path without building, as Cancel does; camera keys don't. Pause first to do something else in between.",
            };
            Row(HelpLabel, null);

            Controls.Add(table);
            Resize += (s, e) =>
            {
                var width = Math.Max(160, ClientSize.Width - 20);
                foreach (var label in new[] { ObjectLabel, HelpLabel })
                    label.MaximumSize = new Size(width, 0);
                FitStatus(true);
            };
            Later.Tick += (s, e) => { Later.Stop(); RefreshState(); };
            SpikeTool.Changed += OnChanged;
            PlaceTool.Changed += OnChanged;
            Disposed += (s, e) => { SpikeTool.Changed -= OnChanged; PlaceTool.Changed -= OnChanged; Later.Dispose(); };
            FillProfiles();
            RefreshState();
        }

        void OnChanged()
        {
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke((Action)RefreshSoon);
            }
            catch (InvalidOperationException)
            {
            }
        }

        static (bool, bool, SpikeKind, SpikeMode, int, int) StateNow => (SpikeTool.Running, SpikeTool.Paused, SpikeTool.Kind, SpikeTool.Mode, SpikeTool.SpikeCount, SpikeTool.SelectedSpike);

        /// <summary>Start, pause, a new or another selected spike: at once. Only numbers changed: with the next redraw.</summary>
        void RefreshSoon()
        {
            if (IsDisposed || Later.Enabled && StateNow.Equals(shownState)) return;
            var wait = RedrawEvery - (DateTime.UtcNow - lastRefresh).TotalMilliseconds;
            if (wait <= 0 || wait > RedrawEvery || !StateNow.Equals(shownState)) { Later.Stop(); RefreshState(); return; }
            Later.Interval = Math.Max(1, (int)wait);
            Later.Start();
        }

        const int StatusLines = 5;

        /// <summary>Room for the status text: it grows for a long text, and goes back only when no path is running or the pane is resized.</summary>
        void FitStatus(bool shrink)
        {
            var width = Math.Max(160, ClientSize.Width - 20);
            var needed = Math.Max(LinesHigh(StatusLabel, StatusLines), TextRenderer.MeasureText(StatusLabel.Text, StatusLabel.Font, new Size(width, 0), TextFormatFlags.WordBreak).Height + 4);
            if (needed > StatusLabel.Height || shrink && needed != StatusLabel.Height) StatusLabel.Height = needed;
        }

        string ProfileValue() => ProfileBox.SelectedIndex <= 0 ? null : ProfileBox.SelectedItem as string;

        void FillProfiles()
        {
            filling = true;
            try
            {
                var road = KindBox.SelectedIndex == 1;
                var current = SpikeTool.Profile;
                ProfileBox.Items.Clear();
                ProfileBox.Items.Add("(route default)");
                foreach (var name in Selection?.ProfileNames(road) ?? new System.Collections.Generic.List<string>())
                    ProfileBox.Items.Add(name);
                var index = current == null ? 0 : ProfileBox.Items.Cast<object>().ToList().FindIndex(i => string.Equals(i as string, current, StringComparison.OrdinalIgnoreCase));
                ProfileBox.SelectedIndex = index < 0 ? 0 : index;
            }
            finally
            {
                filling = false;
            }
        }

        void RefreshState()
        {
            filling = true;
            lastRefresh = DateTime.UtcNow;
            shownState = StateNow;
            try
            {
                var running = SpikeTool.Running;
                if (running && KindBox.SelectedIndex != (int)SpikeTool.Kind)
                {
                    KindBox.SelectedIndex = (int)SpikeTool.Kind;
                    filling = false;
                    FillProfiles();
                    filling = true;
                }
                KindBox.Enabled = !running;
                StartButton.Enabled = !running;
                PauseButton.Enabled = StopButton.Enabled = CancelButton.Enabled = running;
                Put(PauseButton, SpikeTool.Paused ? "Resume" : "Pause");
                Put(ModeLabel, !running ? "Not running: choose the kind, then Start."
                    : SpikeTool.Mode == SpikeMode.SmoothCurve ? "Smooth curve: easing the curvature of the selected run (ends fixed)"
                    : SpikeTool.Mode == SpikeMode.Straighten ? "Straighten track: a straight line between the ends of the selected run"
                    : SpikeTool.Mode == SpikeMode.SmoothAngle ? "Smooth angle: easing the grade of the selected run (ends fixed)"
                    : SpikeTool.Paused ? "Paused" : "Spiking: click in the 3D view");
                Put(LengthLabel, running && SpikeTool.SpikeCount >= 2
                    ? Units.Say(string.Format(CultureInfo.InvariantCulture, "Path about {0:0} m (between spikes)", SpikeTool.PathLengthM)) : "");
                var objects = KindBox.SelectedIndex == 2;
                ProfileCaption.Visible = ProfileBox.Visible = !objects;
                ObjectLabel.Visible = SpacingCaption.Visible = SpacingBox.Visible = OffsetCaption.Visible = OffsetBox.Visible = objects;
                SidesCaption.Visible = SidesRow.Visible = TrackSpacingCaption.Visible = TrackSpacingBox.Visible = KindBox.SelectedIndex == 0;
                LeftBox.Checked = SpikeTool.CameraLeft;
                RightBox.Checked = SpikeTool.CameraRight;
                var apart = (decimal)Math.Max(1f, Math.Min(100f, SpikeTool.TrackSpacing));
                if (Math.Abs(TrackSpacingBox.Value - apart) > 0.001m) TrackSpacingBox.Value = Math.Round(apart, 3);
                EndRadiusCaption.Visible = EndRadiusBox.Visible = running && SpikeTool.Mode == SpikeMode.Straighten;
                var bend = (decimal)Math.Max(20f, Math.Min(20000f, SpikeTool.EndRadius));
                if (Math.Abs(EndRadiusBox.Value - bend) > 0.001m) EndRadiusBox.Value = Math.Round(bend, 3);
                var entry = PlaceTool.Entry;
                Put(ObjectLabel, entry != null && entry.Placeable && !entry.IsTrackShape
                    ? "Object: " + entry.DisplayName
                    : "Object: choose one in the Object placement pane (poles, fence ...)");
                var height = (decimal)Math.Max(-200f, Math.Min(500f, SpikeTool.HeightAboveGround));
                if (Math.Abs(HeightBox.Value - height) > 0.001m) HeightBox.Value = Math.Round(height, 3); // 3: a typed foot value stays as typed
                if (SpacingBox.Value != (decimal)Math.Max(0.5f, Math.Min(1000f, SpikeTool.Spacing))) SpacingBox.Value = (decimal)Math.Max(0.5f, Math.Min(1000f, SpikeTool.Spacing));
                var side = (decimal)Math.Max(-100f, Math.Min(100f, SpikeTool.SideOffset));
                if (OffsetBox.Value != side) OffsetBox.Value = side;
                TopDownBox.Checked = SpikeTool.TopDown;
                var selected = SpikeTool.SelectedSpike;
                Put(SelectedLabel, running && selected > 0
                    ? Units.Say(string.Format(CultureInfo.InvariantCulture, "Spike {0} of {1} selected, {2:0.0} m above ground", selected, SpikeTool.SpikeCount, SpikeTool.SelectedHeightAboveGround))
                    : "No spike selected (click one)");
                DeleteSpikeButton.Enabled = running && selected > 0;
                Put(StatusLabel, Units.Say(SpikeTool.Status ?? ""));
                FitStatus(!running);
                var color = SpikeTool.StatusBad ? Color.Firebrick : SystemColors.ControlText;
                if (StatusLabel.ForeColor != color) StatusLabel.ForeColor = color;
                var profile = SpikeTool.Profile;
                if (!objects && ProfileValue() != profile)
                {
                    var index = profile == null ? 0 : ProfileBox.Items.Cast<object>().ToList().FindIndex(i => string.Equals(i as string, profile, StringComparison.OrdinalIgnoreCase));
                    if (index >= 0) ProfileBox.SelectedIndex = index;
                }
            }
            finally
            {
                filling = false;
            }
        }

        /// <summary>Profiles may load after the pane is made (Viewer.TRPs); the editor calls this when showing it.</summary>
        public void Reload() => FillProfiles();
    }
}
