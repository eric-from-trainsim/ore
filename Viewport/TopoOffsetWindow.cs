// ORE - Other Route Editor
// File: Viewport/TopoOffsetWindow.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-29 14:46 UTC  Created (user: older sheets are off, so there must be an offset to adjust, with OSM below as the key). Moves the topo sheet under
//                         the camera, or all sheets, while both maps are looked at; kept in ORE-route.ini.

using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using ORE.Geo;
using ORE.Imagery;
using Orts.Viewer3D;

namespace ORE
{
    public sealed class TopoOffsetWindow : Form
    {
        readonly string RoutePath;
        readonly Func<LatLon> Here;
        readonly UnitBox East, North;
        readonly RadioButton One, All;
        readonly Label Name_, Status;
        readonly Button Reset;
        readonly Timer Watch = new Timer { Interval = 400 };
        TopoSheet Sheet;
        bool Filling, Typed, TypedOne;
        long TypedAt;

        public TopoOffsetWindow(string routePath, Func<LatLon> here)
        {
            RoutePath = routePath; Here = here;
            Text = "ORE - topo map offset";
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Font;
            Font = new Font("Segoe UI", 9f);
            AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) { e.Handled = true; Close(); } };
            var tips = new ToolTip();
            var rows = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8) };

            Name_ = new Label { AutoSize = false, Width = 380, Height = 38 };
            One = new RadioButton { Text = "Move this sheet only", AutoSize = true, Checked = true };
            All = new RadioButton { Text = "Move all sheets of this route", AutoSize = true };
            tips.SetToolTip(One, "Each old sheet is off by its own amount. The sheet is the one drawn under the camera");
            tips.SetToolTip(All, "The same offset for every sheet. Offsets of single sheets are replaced");
            One.CheckedChanged += (s, e) => Fill_();
            UnitBox Metres()
            {
                var box = new UnitBox { Minimum = (decimal)-TopoMaps.MostOffset, Maximum = (decimal)TopoMaps.MostOffset, DecimalPlaces = 1, Increment = 1m, Width = 90 };
                box.ValueChanged += (s, e) => { if (!Filling) { Typed = true; TypedOne = One.Checked; TypedAt = Environment.TickCount64; } };
                return box;
            }
            East = Metres(); North = Metres();
            FlowLayoutPanel Row(string text, Control box)
            {
                var row = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0) };
                row.Controls.Add(UnitBox.Follow(new Label { Text = text, AutoSize = false, Width = 210, Height = 26, TextAlign = ContentAlignment.MiddleLeft }));
                row.Controls.Add(box);
                return row;
            }
            Reset = new Button { Text = "Reset", AutoSize = true };
            tips.SetToolTip(Reset, "Back to where the USGS places it");
            Reset.Click += (s, e) =>
            {
                Typed = false;
                if (All.Checked) Do(() => TopoMaps.Move(RoutePath, null, 0, 0));
                else if (Sheet != null) Do(() => { TopoMaps.Move(RoutePath, Sheet, 0, 0, false); if (TopoMaps.OffsetOf(Sheet) != (0, 0)) TopoMaps.Move(RoutePath, Sheet, 0, 0); });
                Fill_();
            };
            Status = new Label { AutoSize = false, Width = 380, Height = 52, Text = "Show the OSM overlay below the topo maps, look for a crossing of old roads, and change the numbers until both maps agree there. The offset is kept with the route." };
            // Sliding from one map to the other shows best how far they are apart.
            var strength = new TrackBar { Minimum = 0, Maximum = 100, TickStyle = TickStyle.None, AutoSize = false, Width = 160, Height = 26, Value = (int)Math.Round(TopoMenu.OpacitySet * 100) };
            tips.SetToolTip(strength, "Left: the OSM map below, right: the topo map");
            var slid = false;
            strength.ValueChanged += (s, e) => { OsmOverlay.TopoOpacity = strength.Value / 100f; slid = true; };
            FormClosed += (s, e) => { if (slid) TopoMenu.KeepOpacity(strength.Value); };
            rows.Controls.AddRange(new Control[] { Name_, One, All, Row("East + / west - (m)", East), Row("North + / south - (m)", North), Row("Topo map opacity", strength), Reset, Status });
            Controls.Add(rows);

            Watch.Tick += (s, e) => Look();
            FormClosed += (s, e) => { if (Typed) Take(); Watch.Dispose(); tips.Dispose(); };
            Look();
            Watch.Start();
        }

        /// <summary>Takes over what was typed once it has stood still for a moment, else follows the camera.</summary>
        void Look()
        {
            if (Typed) { if (Environment.TickCount64 - TypedAt > 500) Take(); return; }
            var sheet = TopoMaps.Shown(OsmOverlay.CacheRoot(), Here(), out var known, out var problem);
            Name_.Text = sheet != null ? "Sheet under the camera:" + Environment.NewLine + TopoMaps.ScaleText(sheet.Scale) + " " + sheet.Year + "  " + sheet.Name.Replace("&", "&&")
                : known ? "No " + TopoMaps.ScaleText(TopoMaps.Choice.Scale) + " sheet under the camera" : problem != null ? "No list of sheets: " + problem : "The list of USGS sheets is being read";
            if (sheet?.Url == Sheet?.Url && Name_.Tag != null) return;
            Name_.Tag = this; Sheet = sheet;
            Fill_();
        }

        void Fill_()
        {
            if (Typed) Take();
            Filling = true;
            var o = TopoMaps.OffsetOf(One.Checked ? Sheet : null);
            East.Value = (decimal)o.E; North.Value = (decimal)o.N;
            East.Enabled = North.Enabled = Reset.Enabled = All.Checked || Sheet != null;
            Filling = false;
        }

        void Take()
        {
            Typed = false;
            if (TypedOne && Sheet == null) return;
            Do(() => TopoMaps.Move(RoutePath, TypedOne ? Sheet : null, (double)East.Value, (double)North.Value));
        }

        void Do(Action change)
        {
            try { change(); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is InvalidOperationException) { Status.Text = "The offset is not kept with the route: " + error.Message; }
        }
    }
}
