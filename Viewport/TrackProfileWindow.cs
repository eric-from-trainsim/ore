// ORE - Other Route Editor
// File: Viewport/TrackProfileWindow.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-24 21:24 UTC  Created (user). Right-click selected track: "Select all track on this node" and "Show elevation profile...", a
//                         window beside the 3D view with height and grade along the selected pieces, end to end.
//   2026-12-25 22:17 UTC  User: both items are in right-click > Track now.
//   2026-12-25 22:53 UTC  User: Select next track piece (right-click > Track, Alt+N).
//   2026-12-26 01:53 UTC  User: Ctrl+N selects track pieces the opposite way of Alt+N. Both go on from their own end of the selected run, so they can be
//                         mixed; which way is ahead is set by the camera at the first press.
//   2026-12-27 13:41 UTC  User: grades as 1 in X when that is the grade unit.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using ORE.TrackDb;
using ORTS.Common;

namespace Orts.Viewer3D
{
    /// <summary>Height along the selected track, end to end.</summary>
    public sealed class TrackProfileWindow : Form
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>A panel that redraws without flicker.</summary>
        sealed class ChartPanel : Panel
        {
            public ChartPanel() { DoubleBuffered = true; ResizeRedraw = true; }
        }

        readonly Viewer Viewer;
        readonly ChartPanel Chart = new ChartPanel { Dock = DockStyle.Fill, BackColor = Color.White };
        readonly Label Summary = new Label { Dock = DockStyle.Top, Height = 40, Padding = new Padding(8, 4, 8, 0) };
        readonly Label Place = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(8, 0, 0, 0) };
        ElevationProfile Profile;
        double? Hover;
        float Low, High;
        double From, To;

        public TrackProfileWindow(Viewer viewer, ElevationProfile profile)
        {
            Viewer = viewer;
            Text = "ORE - elevation profile";
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            Font = new Font("Segoe UI", 9f);
            Size = new Size(1000, 420);
            MinimumSize = new Size(480, 260);
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) { e.Handled = true; Close(); } };

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 36 };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, Padding = new Padding(0, 4, 4, 0) };
            var again = new Button { Text = "Read selection again", AutoSize = true };
            var close = new Button { Text = "Close", AutoSize = true };
            again.Click += (s, e) =>
            {
                var now = Viewer.EditorSelection?.SelectedProfile(out _);
                if (now == null) { Place.Text = "No track is selected."; return; }
                Show(now);
            };
            close.Click += (s, e) => Close();
            buttons.Controls.Add(again);
            buttons.Controls.Add(close);
            bottom.Controls.Add(Place);
            bottom.Controls.Add(buttons);
            Controls.Add(Chart);
            Controls.Add(Summary);
            Controls.Add(bottom);
            Chart.Paint += (s, e) => Draw(e.Graphics);
            Chart.MouseMove += (s, e) => { Hover = AlongAt(e.X); Say(); Chart.Invalidate(); };
            Chart.MouseLeave += (s, e) => { Hover = null; Say(); Chart.Invalidate(); };
            Chart.MouseDoubleClick += (s, e) => LookAt(AlongAt(e.X));
            Action units = () => Show(Profile);
            ORE.Units.Changed += units;
            FormClosed += (s, e) => ORE.Units.Changed -= units;
            Show(profile);
        }

        void Show(ElevationProfile profile)
        {
            Profile = profile;
            Hover = null;
            var points = profile.Points.ToList();
            From = points[0].Along;
            To = Math.Max(points[points.Count - 1].Along, From + 1);
            Low = points.Min(p => p.Height);
            High = points.Max(p => p.Height);
            var grades = profile.Runs.SelectMany(r => r.Grades).ToList();
            double up = grades.Sum(g => Math.Max(0, g.HeightTo - g.HeightFrom)), down = grades.Sum(g => Math.Max(0, g.HeightFrom - g.HeightTo));
            var steepest = grades.Where(g => g.To - g.From >= 1).OrderByDescending(g => Math.Abs(g.Percent)).FirstOrDefault();
            var pieces = profile.Runs.Sum(r => r.Pieces.Count);
            var steps = profile.Runs.SelectMany(r => r.Steps).ToList();
            var text = pieces + (pieces == 1 ? " piece, " : " pieces, ") + ORE.Units.Length(profile.Length, 1) + ".  Height " + ORE.Units.Length(Low, 2) + " to " + ORE.Units.Length(High, 2)
                + ", up " + ORE.Units.Length(up, 2) + ", down " + ORE.Units.Length(down, 2) + ".  Steepest " + Percent(Math.Abs(steepest.Percent), false) + ".";
            var more = new List<string>();
            if (profile.Runs.Count > 1) more.Add(profile.Runs.Count + " runs that do not join (selected track branches or has gaps), drawn one after the other");
            if (steps.Count > 0) more.Add(steps.Count + " joint(s) with a height step, the largest " + ORE.Units.Length(steps.Max(s => Math.Abs(s.Step)), 2) + " (red)");
            if (profile.Unknown > 0) more.Add(profile.Unknown + " piece(s) with an unknown shape left out");
            Summary.Text = text + (more.Count > 0 ? Environment.NewLine + string.Join(".  ", more) + "." : "");
            Say();
            Chart.Invalidate();
        }

        static string Percent(double value, bool sign) => ORE.GradeUnits.IsOneIn ? ORE.GradeUnits.OneInText((float)(value / 100)) : (sign && value > 0.005 ? "+" : "") + value.ToString("0.00", Inv) + " %";

        void Say()
        {
            ElevationProfile.Grade grade = default;
            var at = Hover.HasValue ? Profile.At(Hover.Value, out grade) : null;
            Place.Text = at == null ? "Point at the line for height and grade; double-click to look at the place."
                : ORE.Units.Length(at.Value.Along - From, 1) + " along, height " + ORE.Units.Length(at.Value.Height, 2) + ", grade " + Percent(grade.Percent, true)
                + " over " + ORE.Units.Length(grade.To - grade.From, 1) + ", piece " + at.Value.Piece;
        }

        void LookAt(double along)
        {
            var at = Profile.At(along, out _);
            if (at == null) return;
            var p = at.Value.Pose;
            Viewer.EditorCamera?.LookAt(new WorldLocation(p.TileX, p.TileZ, p.P.X, p.P.Y, p.P.Z));
        }

        // ---------------------------------------------------------------- drawing

        Rectangle Plot => new Rectangle(74, 24, Math.Max(10, Chart.ClientSize.Width - 94), Math.Max(10, Chart.ClientSize.Height - 58));

        double AlongAt(int x) => From + (x - Plot.Left) / (double)Plot.Width * (To - From);

        /// <summary>A round step (1, 2 or 5 times a power of ten) that gives at most this many lines.</summary>
        static double Step(double range, int most)
        {
            var raw = Math.Max(range, 1e-6) / Math.Max(1, most);
            var power = Math.Pow(10, Math.Floor(Math.Log10(raw)));
            return new[] { 1, 2, 5, 10 }.Select(f => f * power).First(s => s >= raw * 0.999);
        }

        void Draw(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var plot = Plot;
            var unit = ORE.Units.Imperial ? 0.3048 : 1.0;
            var name = ORE.Units.Imperial ? " ft" : " m";
            // At least 1 m of height is shown, so level track is a level line and not noise.
            var room = Math.Max(1.0, High - Low) * 0.12 + Math.Max(0, 1.0 - (High - Low)) / 2;
            double low = Low - room, high = High + room;
            float X(double along) => (float)(plot.Left + (along - From) / (To - From) * plot.Width);
            float Y(double height) => (float)(plot.Bottom - (height - low) / (high - low) * plot.Height);
            using (var grid = new Pen(Color.FromArgb(225, 225, 225)))
            using (var joint = new Pen(Color.FromArgb(170, 190, 210)) { DashStyle = DashStyle.Dot })
            using (var line = new Pen(Color.FromArgb(0, 90, 160), 2f))
            using (var bad = new Pen(Color.Red, 2f))
            using (var gray = new SolidBrush(Color.FromArgb(90, 90, 90)))
            using (var dark = new SolidBrush(Color.FromArgb(0, 60, 110)))
            using (var small = new Font(Font.FontFamily, 8f))
            {
                var stepY = Step((high - low) / unit, Math.Max(2, plot.Height / 32));
                for (var v = Math.Ceiling(low / unit / stepY) * stepY; v <= high / unit; v += stepY)
                {
                    var y = Y(v * unit);
                    g.DrawLine(grid, plot.Left, y, plot.Right, y);
                    var label = v.ToString(stepY < 0.1 ? "0.00" : stepY < 1 ? "0.0" : "0", Inv) + name;
                    g.DrawString(label, small, gray, plot.Left - 6 - g.MeasureString(label, small).Width, y - 7);
                }
                var stepX = Step((To - From) / unit, Math.Max(2, plot.Width / 90));
                for (var v = 0.0; v <= (To - From) / unit + 1e-6; v += stepX)
                {
                    var x = X(From + v * unit);
                    g.DrawLine(grid, x, plot.Top, x, plot.Bottom);
                    var label = v.ToString(stepX < 1 ? "0.0" : "0", Inv) + name;
                    g.DrawString(label, small, gray, x - g.MeasureString(label, small).Width / 2, plot.Bottom + 6);
                }
                foreach (var run in Profile.Runs)
                {
                    foreach (var j in run.Joints) g.DrawLine(joint, X(j), plot.Top, X(j), plot.Bottom);
                    var pts = run.Points.Select(p => new PointF(X(p.Along), Y(p.Height))).ToArray();
                    if (pts.Length >= 2) g.DrawLines(line, pts);
                    foreach (var s in run.Steps)
                        g.DrawEllipse(bad, X(s.Along) - 5, Y(run.Points.First(p => p.Along >= s.Along - 1e-6).Height) - 5, 10, 10);
                    var free = float.MinValue;
                    foreach (var grade in run.Grades)
                    {
                        var text = Percent(grade.Percent, true);
                        var width = g.MeasureString(text, small).Width;
                        var middle = X((grade.From + grade.To) / 2);
                        // Labels only where they fit on their own stretch.
                        if (X(grade.To) - X(grade.From) < width || middle - width / 2 < free) continue;
                        g.DrawString(text, small, dark, middle - width / 2, plot.Top - 18);
                        free = middle + width / 2 + 4;
                    }
                }
                g.DrawRectangle(Pens.Gray, plot);
                if (!Hover.HasValue) return;
                var at = Profile.At(Hover.Value, out _);
                if (at == null) return;
                g.DrawLine(Pens.Gray, X(at.Value.Along), plot.Top, X(at.Value.Along), plot.Bottom);
                g.FillEllipse(Brushes.OrangeRed, X(at.Value.Along) - 4, Y(at.Value.Height) - 4, 8, 8);
            }
        }
    }

    public sealed partial class ObjectSelection
    {
        List<EditorObject> SelectedTrack()
        {
            lock (Lock)
                return Selected.Where(o => o != null && !o.Deleted && TdbSession.IsTrackPiece(o.Source)).ToList();
        }

        /// <summary>Is a track or road piece selected?</summary>
        public bool AnyTrackSelected => SelectedTrack().Count > 0;

        /// <summary>Right-click > Select all track on this node. Returns the message to show.</summary>
        public string SelectTrackNodes(out bool ok)
        {
            ok = false;
            var track = SelectedTrack();
            if (track.Count == 0) return "Select a track piece first.";
            if (!TdbSession.Ready) return "The track database is still loading; try again in a moment.";
            EditorObject focus;
            lock (Lock) focus = Focus;
            var keys = TdbSession.NodePieces(track, out var nodes, out var shared, out var outside);
            // Track that is not in the database yet (just laid, smoothed or toggled out): the plain track joined to it.
            foreach (var obj in outside)
            {
                var piece = TdbSession.PieceOf(obj);
                if (piece == null || keys.Contains(piece.Key)) continue;
                keys.UnionWith(ElevationProfile.ConnectedRun(piece, (x, z) => ObjectsInTile(x, z).Where(o => TdbSession.IsTrackPiece(o.Source)
                    && !TdbSession.KeptOut(new PieceKey(o.TileX, o.TileZ, (int)o.Source.UID))).Select(TdbSession.PieceOf), TdbSession.Catalog));
            }
            if (keys.Count == 0) return "The selected pieces could not be read.";
            var count = SelectByKeys(keys.ToList());
            lock (Lock)
                if (focus != null && Selected.Contains(focus)) { Focus = focus; Version++; }
            ok = true;
            return count + (count == 1 ? " track piece" : " track pieces") + " selected"
                + (nodes > 0 ? " on " + (nodes == 1 ? "the track node" : nodes + " track nodes") : "")
                + (outside.Count > 0 ? (nodes > 0 ? ", and" : ":") + " the track joined to " + outside.Count + " piece(s) that are not in the track database yet" : "")
                + (shared > 0 ? "; " + shared + " switch or crossing piece(s) shared with other nodes are left out" : "");
        }

        /// <summary>Right-click > Track > Select next track piece, Alt+N, and the other way, Ctrl+N: adds the piece that follows the selected run ahead (the way the
        /// camera looks) or back. Returns the message to show.</summary>
        public string SelectNextTrack(bool back, out bool ok)
        {
            ok = false;
            var catalog = TdbSession.Catalog;
            if (catalog == null) return "The track database is still loading; try again in a moment.";
            var track = SelectedTrack();
            if (track.Count == 0) return "Select a track piece first.";
            var last = track[track.Count - 1];
            var piece = TdbSession.PieceOf(last);
            if (piece == null) return "The selected piece could not be read.";
            var taken = new HashSet<PieceKey>(track.Select(o => new PieceKey(o.TileX, o.TileZ, (int)o.Source.UID)));
            var heading = Microsoft.Xna.Framework.MathHelper.ToRadians(Viewer.EditorCamera?.HeadingDegrees ?? 0);
            var look = new Microsoft.Xna.Framework.Vector3((float)Math.Sin(heading), 0, (float)Math.Cos(heading));
            var side = TrackRun.Side(TrackPieces.Layout(piece, catalog), track.Select(TdbSession.PieceOf).Where(p => p != null).Select(p => TrackPieces.Layout(p, catalog)).ToList(), look, back, RunEnds, out var ends);
            var none = "No track piece follows that way. " + ORE.EditorKeys.BindingText(back ? "SelectNextTrack" : "SelectPreviousTrack") + " selects the other way.";
            if (side.Count == 0) return none;
            var around = new Dictionary<PieceKey, EditorObject>();
            lock (Lock)
                foreach (var o in ObjectsAround(side[0].Outward.TileX, side[0].Outward.TileZ))
                {
                    if (o.IsSound || !TdbSession.IsTrackPiece(o.Source)) continue;
                    var key = new PieceKey(o.TileX, o.TileZ, (int)o.Source.UID);
                    if (!taken.Contains(key) && !TdbSession.KeptOut(key)) around[key] = o;
                }
            var next = TrackRun.Next(side, around.Values.Select(TdbSession.PieceOf).Where(p => p != null).Select(p => TrackPieces.Layout(p, catalog)), back ? -look : look);
            if (next == null || !around.TryGetValue(next.Value, out var found)) return none;
            RunEnds = back ? (ends.Ahead, next.Value) : (next.Value, ends.Back);
            int count;
            lock (Lock)
            {
                Selected.Add(found);
                Focus = found;
                FlagFocus = null;
                RememberRecent(found);
                Version++;
                count = Selected.Count;
            }
            ok = true;
            return (found.Source as Orts.Formats.Msts.TrackObj)?.FileName is string name ? "Next: " + name + ", " + count + " selected" : "Next: dynamic track, " + count + " selected";
        }

        /// <summary>The pieces at both ends of the run that Alt+N / Ctrl+N made, so ahead stays ahead (TrackRun.Side).</summary>
        (PieceKey Ahead, PieceKey Back)? RunEnds;

        /// <summary>Height along the selected track; null with the reason when there is none.</summary>
        public ElevationProfile SelectedProfile(out string problem)
        {
            problem = null;
            var track = SelectedTrack();
            var catalog = TdbSession.Catalog;
            if (track.Count == 0) { problem = "Select track first."; return null; }
            if (catalog == null) { problem = "The track database is still loading; try again in a moment."; return null; }
            var layouts = track.Where(o => !TdbSession.KeptOut(new PieceKey(o.TileX, o.TileZ, (int)o.Source.UID)))
                .Select(TdbSession.PieceOf).Where(p => p != null).Select(p => TrackPieces.Layout(p, catalog)).ToList();
            var profile = ElevationProfile.Build(layouts);
            if (profile.Runs.Count == 0) { problem = "The shape of the selected track is not known (tsection.dat)."; return null; }
            // Some empty chart between runs that do not join.
            return profile.Runs.Count == 1 ? profile : ElevationProfile.Build(layouts, Math.Max(5, profile.Length * 0.03));
        }
    }
}

namespace Orts.Viewer3D.Processes
{
    public partial class GameStateOreEditor
    {
        (ToolStripMenuItem SelectNode, ToolStripMenuItem SelectNext, ToolStripMenuItem SelectPrevious, ToolStripMenuItem Profile) TrackNodeItems()
        {
            var node = new ToolStripMenuItem("Select all track on this &node", null, (s, e) => RunGuarded(() =>
            {
                var text = Viewer.EditorSelection.SelectTrackNodes(out var ok);
                Tell(text, !ok);
            })) { ToolTipText = "Every piece on the selected track's node of the track database, from switch to switch" };
            var next = new ToolStripMenuItem("Select ne&xt track piece", null, (s, e) => RunGuarded(() =>
            {
                var text = Viewer.EditorSelection.SelectNextTrack(false, out var ok);
                Tell(text, !ok);
            })) { ToolTipText = "Adds the piece that follows the selected track, the way the camera looks" };
            ORE.EditorKeys.Bind(next, "SelectNextTrack", textOnly: true);
            var previous = new ToolStripMenuItem("Select track piece the &other way", null, (s, e) => RunGuarded(() =>
            {
                var text = Viewer.EditorSelection.SelectNextTrack(true, out var ok);
                Tell(text, !ok);
            })) { ToolTipText = "Adds the piece at the other end of the selected track, against the way the camera looks" };
            ORE.EditorKeys.Bind(previous, "SelectPreviousTrack", textOnly: true);
            var profile = new ToolStripMenuItem("Show elevation prof&ile...", null, (s, e) =>
            {
                ElevationProfile line = null;
                string problem = null;
                RunGuarded(() => line = Viewer.EditorSelection.SelectedProfile(out problem));
                if (line == null) { Tell("Elevation profile: " + problem, true); return; }
                new TrackProfileWindow(Viewer, line).Show(GameForm);
            }) { ToolTipText = "Height and grade along the selected track, end to end" };
            ObjectMenu.Opening += (s, e) => node.Visible = next.Visible = profile.Visible = Viewer.EditorSelection?.AnyTrackSelected ?? false;
            return (node, next, previous, profile);
        }
    }
}
