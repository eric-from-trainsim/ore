// ORE - Other Route Editor
// File: Viewport/ShapeViewerOffsets.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-28 06:11  Created. User: sliders with values for the offset of every shape that is added in the shape viewer.
//   2026-12-28 06:31 UTC  User: the animations of a shape are switched here too: off, on, loop and a speed.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace ORE
{
    /// <summary>The shown shapes with their offsets: to the side, up and along, each with a slider and a number.</summary>
    sealed class OffsetsPane : Panel
    {
        /// <summary>One slider with its number; the number may go farther than the slider, which then grows.</summary>
        sealed class Line
        {
            readonly TrackBar Slider = new TrackBar { TickStyle = TickStyle.None, AutoSize = false, Height = 24, Dock = DockStyle.Fill, Margin = Padding.Empty, SmallChange = 5, LargeChange = 50 };
            readonly UnitBox Number = new UnitBox { DecimalPlaces = 2, Increment = 0.1m, Minimum = -5000, Maximum = 5000, Width = 72, Margin = new Padding(0, 1, 0, 1) };
            readonly Func<float> Get;
            bool Filling;

            public Line(TableLayoutPanel table, string name, float reach, Func<float> get, Action<float> set, ToolTip tips, string tip)
            {
                Get = get;
                Slider.Maximum = (int)(reach * 100); Slider.Minimum = -Slider.Maximum;
                var row = table.RowCount++;
                table.Controls.Add(UnitBox.Follow(new Label { Text = name, AutoSize = true, Margin = new Padding(3, 5, 0, 0) }), 0, row);
                table.Controls.Add(Slider, 1, row);
                table.Controls.Add(Number, 2, row);
                tips.SetToolTip(Slider, tip); tips.SetToolTip(Number, tip);
                Slider.ValueChanged += (s, e) => { if (!Filling) Number.Value = Slider.Value / 100m; };
                Number.ValueChanged += (s, e) => { ShowSlider(); if (!Filling) set((float)Number.Value); };
                Follow();
            }

            void ShowSlider()
            {
                var was = Filling; Filling = true;
                var at = (int)Math.Round(Number.Value * 100);
                if (Math.Abs(at) > Slider.Maximum) { Slider.Maximum = Math.Abs(at) * 5 / 4; Slider.Minimum = -Slider.Maximum; }
                Slider.Value = at;
                Filling = was;
            }

            public void Follow()
            {
                Filling = true;
                Number.Value = Math.Max(Number.Minimum, Math.Min(Number.Maximum, Math.Round((decimal)Get(), 4)));
                ShowSlider();
                Filling = false;
            }
        }

        readonly List<Line> Lines = new List<Line>();
        readonly Panel Inside = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        readonly ToolTip Tips = new ToolTip();
        List<ShownFile> Listed = new List<ShownFile>();

        public event Action Moved;
        public event Action<ShownFile> Removed;

        public OffsetsPane()
        {
            Controls.Add(Inside);
            Controls.Add(new Label { Text = "Offsets and animations", Dock = DockStyle.Top, Height = 24, Padding = new Padding(5, 5, 0, 0), Font = new Font("Segoe UI", 9f, FontStyle.Bold) });
        }

        /// <summary>One shape alone needs no offset, unless there is track below it or something in it moves. Returns how many are listed.</summary>
        public int Set(List<ShownFile> files, bool track)
        {
            var list = files.Count > 1 || files.Count == 1 && (track || files[0].Motions.Count > 0) ? files.ToList() : new List<ShownFile>();
            if (list.SequenceEqual(Listed)) { Follow(); return list.Count; }
            Listed = list;
            Inside.SuspendLayout();
            foreach (var old in Inside.Controls.Cast<Control>().ToList()) old.Dispose();
            Lines.Clear(); Modes.Clear();
            // Docked at the top: the last one added is the first one shown. A long list would only slow the window down.
            foreach (var f in list.Take(40).Reverse()) Inside.Controls.Add(Box(f, list.Count > 1));
            Inside.ResumeLayout();
            return list.Count;
        }

        /// <summary>Height of everything in it.</summary>
        public int Wanted => 26 + Inside.Controls.Cast<Control>().Sum(c => c.Height);

        Control Box(ShownFile file, bool removable)
        {
            var table = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, RowCount = 1, Padding = new Padding(2, 4, 2, 6) };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var name = new Label { Text = file.File.Name, AutoEllipsis = true, Dock = DockStyle.Fill, Height = 20, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };
            Tips.SetToolTip(name, file.File.File);
            table.Controls.Add(name, 0, 0);
            table.SetColumnSpan(name, removable ? 2 : 3);
            if (removable)
            {
                var remove = new Button { Text = "Remove", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty };
                Tips.SetToolTip(remove, "Take this shape out of the view");
                // After the click is done: the button goes with its box.
                remove.Click += (s, e) => BeginInvoke(new Action(() => Removed?.Invoke(file)));
                table.Controls.Add(remove, 2, 0);
            }
            var size = file.File.Pieces.Count == 0 ? Microsoft.Xna.Framework.Vector3.Zero : file.File.Box(0).Max - file.File.Box(0).Min;
            void Add(string title, float reach, Func<float> get, Action<float> set, string tip) => Lines.Add(new Line(table, title, reach, get, v => { set(v); Moved?.Invoke(); }, Tips, tip));
            Add("Side (m)", Math.Max(10, size.X * 2), () => file.Side, v => file.Side = v, "To the right of the middle; negative = to the left");
            Add("Up (m)", Math.Max(5, size.Y), () => file.Up, v => file.Up = v, "Higher; negative = lower");
            Add("Along (m)", Math.Max(20, size.Z), () => file.Along, v => file.Along = v, "Forward; negative = backward");
            foreach (var m in file.Motions) Animation(table, m);
            return table;
        }

        public event Action Animated;

        /// <summary>Two lines: the name, then off / on / loop with the speed.</summary>
        void Animation(TableLayoutPanel table, ShownMotion motion)
        {
            var name = new Label { Text = motion.Name, AutoEllipsis = true, Dock = DockStyle.Fill, Height = 18, TextAlign = ContentAlignment.BottomLeft, UseMnemonic = false, Margin = new Padding(3, 4, 0, 0) };
            table.Controls.Add(name, 0, table.RowCount);
            table.SetColumnSpan(name, 3);
            table.RowCount++;
            var mode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 62, Margin = new Padding(3, 0, 0, 2) };
            mode.Items.AddRange(new object[] { "Off", "On", "Loop" });
            mode.SelectedIndex = (int)motion.Mode;
            var slider = new TrackBar { TickStyle = TickStyle.None, AutoSize = false, Height = 24, Dock = DockStyle.Fill, Margin = Padding.Empty, Minimum = 1, Maximum = 400, SmallChange = 5, LargeChange = 50 };
            var number = new NumericUpDown { Minimum = 1, Maximum = 2000, Increment = 10, Width = 72, Margin = new Padding(0, 1, 0, 1) };
            slider.Value = (int)Math.Min(slider.Maximum, motion.Percent);
            number.Value = (decimal)motion.Percent;
            Tips.SetToolTip(mode, "Off = at rest, On = once to the other position (open, down), where it stays; wheels turn once. Loop = again and again");
            const string speed = "Speed in percent; 100 = the frame rate in the shape, one turn a second for plain wheels, 3 seconds for gates and doors of a few frames";
            Tips.SetToolTip(slider, speed); Tips.SetToolTip(number, speed);
            Modes.Add((mode, motion));
            mode.SelectedIndexChanged += (s, e) => { motion.Mode = (MotionMode)mode.SelectedIndex; Animated?.Invoke(); };
            slider.Scroll += (s, e) => number.Value = slider.Value;
            number.ValueChanged += (s, e) => { motion.Percent = (float)number.Value; slider.Value = (int)Math.Min(slider.Maximum, number.Value); };
            var row = table.RowCount++;
            table.Controls.Add(mode, 0, row); table.Controls.Add(slider, 1, row); table.Controls.Add(number, 2, row);
        }

        /// <summary>The offsets were changed somewhere else.</summary>
        public void Follow() { foreach (var l in Lines) l.Follow(); foreach (var (mode, motion) in Modes) if (mode.SelectedIndex != (int)motion.Mode) mode.SelectedIndex = (int)motion.Mode; }
        readonly List<(ComboBox Box, ShownMotion Motion)> Modes = new List<(ComboBox, ShownMotion)>();

        protected override void Dispose(bool disposing) { if (disposing) Tips.Dispose(); base.Dispose(disposing); }
    }
}
