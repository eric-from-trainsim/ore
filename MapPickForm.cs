// ORE - Other Route Editor
// File: MapPickForm.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-23 11:41 UTC  Created (user 2026-12-23: a basic OpenStreetMap world map to zoom and give a new route's place).
//                         Opened by Map... in the New route window. Drag moves the map, the wheel zooms at the pointer, a
//                         click sets the place; the terrain tiles the route starts with are outlined. Railway lines from
//                         OpenRailwayMap can be laid over it.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using ORE.Geo;
using ORE.Imagery;

namespace ORE
{
    /// <summary>World map on which the user picks a place.</summary>
    public sealed class MapPickForm : Form
    {
        sealed class Canvas : Control
        {
            public Canvas()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            }
        }

        /// <summary>One map server and the pictures it gave.</summary>
        sealed class Layer : IDisposable
        {
            const int Most = 300;
            public readonly MapTileSource Source;
            public readonly Dictionary<(int Z, int X, int Y), Bitmap> Pictures = new Dictionary<(int Z, int X, int Y), Bitmap>();
            public readonly HashSet<(int Z, int X, int Y)> Waiting = new HashSet<(int Z, int X, int Y)>();
            public Layer(ImageryService service, string cache) { Source = new MapTileSource(service, cache); }

            /// <summary>Lets go of pictures far from what is shown.</summary>
            public void Trim(int zoom, HashSet<(int Z, int X, int Y)> shown)
            {
                if (Pictures.Count <= Most) return;
                foreach (var key in Pictures.Keys.Where(k => !shown.Contains(k)).OrderByDescending(k => Math.Abs(k.Z - zoom)).Take(Pictures.Count - Most / 2).ToList())
                {
                    Pictures[key].Dispose();
                    Pictures.Remove(key);
                }
            }

            public void Dispose()
            {
                Source.Dispose();
                foreach (var picture in Pictures.Values) picture.Dispose();
                Pictures.Clear();
            }
        }

        readonly MapViewport View = new MapViewport();
        readonly Canvas Map = new Canvas { Dock = DockStyle.Fill, BackColor = Color.FromArgb(222, 226, 228), Cursor = Cursors.Cross, TabStop = true };
        readonly Label Note = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 12, 3) };
        readonly CheckBox RailwayBox = new CheckBox { Text = "Railway lines (OpenRailwayMap)", AutoSize = true, Checked = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 12, 3) };
        readonly Button UseButton = new Button { Text = "Use this place", AutoSize = true, Enabled = false, DialogResult = DialogResult.OK };
        readonly Button NoButton = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        readonly System.Windows.Forms.Timer LoadTimer = new System.Windows.Forms.Timer { Interval = 200 };
        readonly System.Windows.Forms.Timer RetryTimer = new System.Windows.Forms.Timer { Interval = 10000 };
        readonly Layer Streets, Railways;
        readonly int Tiles;
        CancellationTokenSource Loading = new CancellationTokenSource();
        Point Last, Pressed;
        bool Down, Dragged;

        /// <summary>The chosen place, or null.</summary>
        public LatLon? Place { get; private set; }

        /// <param name="place">Place to start with, or null for the whole world.</param>
        /// <param name="tiles">Tiles along each side that the route starts with (outlined on the map).</param>
        public MapPickForm(LatLon? place, int tiles)
        {
            Place = place;
            Tiles = Math.Max(1, tiles);
            Text = "ORE - where does the route start?";
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.Font;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(960, 680);
            MinimumSize = new Size(560, 400);
            MinimizeBox = ShowInTaskbar = false;
            CancelButton = NoButton;

            var cache = EditorSettings.Current.GetString("imageryCacheFolder", "");
            if (string.IsNullOrWhiteSpace(cache)) cache = ImageryJob.DefaultCacheRoot;
            Streets = new Layer(RailwayMap.OpenStreetMap, cache);
            Railways = new Layer(RailwayMap.Service, cache);

            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(6) };
            var plus = new Button { Text = "+", Width = 30 };
            var minus = new Button { Text = "-", Width = 30 };
            var world = new Button { Text = "World", AutoSize = true };
            plus.Click += (s, e) => ZoomBy(1);
            minus.Click += (s, e) => ZoomBy(-1);
            world.Click += (s, e) => { View.Show(new LatLon(20, 0), 2); Moved(); };
            bar.Controls.AddRange(new Control[] { UseButton, NoButton, plus, minus, world, RailwayBox, Note });
            Controls.Add(Map);
            Controls.Add(bar);

            Map.Paint += (s, e) => Draw(e.Graphics);
            Map.Resize += (s, e) => { View.Resize(Map.ClientSize.Width, Map.ClientSize.Height); Moved(); };
            Map.MouseDown += (s, e) => { Map.Focus(); if (e.Button != MouseButtons.Left) return; Down = true; Dragged = false; Pressed = Last = e.Location; };
            Map.MouseMove += (s, e) => PointerMoved(e.Location);
            Map.MouseUp += (s, e) =>
            {
                if (e.Button != MouseButtons.Left || !Down) return;
                Down = false;
                Map.Cursor = Cursors.Cross;
                if (!Dragged) { Place = View.PlaceAt(e.X, e.Y); Say(); Map.Invalidate(); }
            };
            Map.MouseWheel += (s, e) => { if (Down) return; View.ZoomAt(e.X, e.Y, Math.Sign(e.Delta)); Moved(); };
            RailwayBox.CheckedChanged += (s, e) => { Say(); Moved(); };
            LoadTimer.Tick += (s, e) => { LoadTimer.Stop(); Load_(); };
            RetryTimer.Tick += (s, e) => Load_();

            View.Resize(Map.ClientSize.Width, Map.ClientSize.Height);
            if (place.HasValue) View.Show(place.Value, 12); else View.Show(new LatLon(20, 0), 2);
            Say();
            Shown += (s, e) => { Load_(); RetryTimer.Start(); };
            FormClosed += (s, e) => { LoadTimer.Stop(); RetryTimer.Stop(); Loading.Cancel(); };
        }

        void ZoomBy(int steps) { View.ZoomAt(Map.ClientSize.Width / 2.0, Map.ClientSize.Height / 2.0, steps); Moved(); }

        void PointerMoved(Point p)
        {
            if (!Down) return;
            if (!Dragged && Math.Abs(p.X - Pressed.X) + Math.Abs(p.Y - Pressed.Y) < 5) return;
            Dragged = true;
            Map.Cursor = Cursors.SizeAll;
            View.Pan(p.X - Last.X, p.Y - Last.Y);
            Last = p;
            Moved();
        }

        /// <summary>The map moved: draw what is there, and ask for tiles once it stands still.</summary>
        void Moved()
        {
            Map.Invalidate();
            LoadTimer.Stop();
            LoadTimer.Start();
        }

        void Say()
        {
            var problem = Streets.Source.Problem ?? (RailwayBox.Checked ? Railways.Source.Problem : null);
            string text = "Click the place. Drag moves the map, the wheel zooms.";
            UseButton.Enabled = false;
            if (Place is LatLon p)
            {
                if (RouteMarkers.ToTile(p.Lat, p.Lon, out var tx, out var tz, out _, out _))
                {
                    UseButton.Enabled = true;
                    text = string.Format(CultureInfo.InvariantCulture, "{0:0.00000} {1:0.00000}, tile {2} {3}", p.Lat, p.Lon, tx, tz);
                }
                else text = "That place is not on the MSTS map";
            }
            Note.Text = problem == null ? text : text + "   (" + problem + ")";
        }

        void Load_()
        {
            if (IsDisposed) return;
            // Tiles that are no longer in the window are not asked for any more.
            Loading.Cancel();
            Loading = new CancellationTokenSource();
            Streets.Waiting.Clear();
            Railways.Waiting.Clear();
            Ask(Streets, Loading.Token);
            if (RailwayBox.Checked && View.Zoom >= RailwayMap.MinZoom) Ask(Railways, Loading.Token);
        }

        void Ask(Layer layer, CancellationToken ct)
        {
            var shown = new HashSet<(int Z, int X, int Y)>(View.Tiles().Select(t => (View.Zoom, t.X, t.Y)));
            layer.Trim(View.Zoom, shown);
            foreach (var t in View.Tiles())
            {
                var key = (View.Zoom, t.X, t.Y);
                if (!layer.Pictures.ContainsKey(key) && layer.Waiting.Add(key)) Get(layer, key, ct);
            }
        }

        async void Get(Layer layer, (int Z, int X, int Y) key, CancellationToken ct)
        {
            try
            {
                var bytes = await layer.Source.GetAsync(key.Z, key.X, key.Y, ct);
                if (ct.IsCancellationRequested || IsDisposed) return;
                if (bytes != null && !layer.Pictures.ContainsKey(key))
                    using (var stream = new MemoryStream(bytes))
                    using (var picture = new Bitmap(stream))
                        layer.Pictures[key] = new Bitmap(picture);
                Say();
                Map.Invalidate();
            }
            catch (OperationCanceledException) { }
            catch (Exception error) when (error is ArgumentException || error is ObjectDisposedException) { OreLog.Step("World map: tile " + key + ": " + error.Message); }
        }

        void Draw(Graphics g)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            DrawLayer(g, Streets);
            if (RailwayBox.Checked && View.Zoom >= RailwayMap.MinZoom) DrawLayer(g, Railways);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            DrawPlace(g);
            DrawCredit(g);
        }

        void DrawLayer(Graphics g, Layer layer)
        {
            foreach (var t in View.Tiles())
            {
                var at = new Rectangle((int)Math.Round(t.Left), (int)Math.Round(t.Top), 256, 256);
                // Until the tile comes, the part of a coarser one that covers it.
                for (int up = 0; up <= 4 && View.Zoom - up >= 0; up++)
                {
                    if (!layer.Pictures.TryGetValue((View.Zoom - up, t.X >> up, t.Y >> up), out var picture)) continue;
                    float part = picture.Width / (float)(1 << up), partHigh = picture.Height / (float)(1 << up);
                    int inside = (1 << up) - 1;
                    using (var wrap = new System.Drawing.Imaging.ImageAttributes())
                    {
                        wrap.SetWrapMode(WrapMode.TileFlipXY); // no pale seams between tiles
                        g.DrawImage(picture, at, (t.X & inside) * part, (t.Y & inside) * partHigh, part, partHigh, GraphicsUnit.Pixel, wrap);
                    }
                    break;
                }
            }
        }

        void DrawPlace(Graphics g)
        {
            if (!(Place is LatLon p)) return;
            var (x, y) = View.PointOf(p);
            if (Math.Abs(x) > 20000 || Math.Abs(y) > 20000) return;
            if (View.Zoom >= 9 && RouteMarkers.ToTile(p.Lat, p.Lon, out var tx, out var tz, out _, out _))
            {
                var half = 1024.0 * Tiles;
                var corners = new[] { (-half, half), (half, half), (half, -half), (-half, -half) }
                    .Select(c => View.PointOf(MstsGeo.ToLatLon(tx, tz, c.Item1, c.Item2))).Select(c => new PointF((float)c.X, (float)c.Y)).ToArray();
                using (var fill = new SolidBrush(Color.FromArgb(40, 200, 30, 90))) g.FillPolygon(fill, corners);
                using (var line = new Pen(Color.FromArgb(200, 30, 90), 2)) g.DrawPolygon(line, corners);
            }
            using (var white = new Pen(Color.White, 5)) { g.DrawLine(white, (float)x - 10, (float)y, (float)x + 10, (float)y); g.DrawLine(white, (float)x, (float)y - 10, (float)x, (float)y + 10); }
            using (var dark = new Pen(Color.FromArgb(200, 30, 90), 2)) { g.DrawLine(dark, (float)x - 9, (float)y, (float)x + 9, (float)y); g.DrawLine(dark, (float)x, (float)y - 9, (float)x, (float)y + 9); }
        }

        /// <summary>Both maps ask for their names to be on the map.</summary>
        void DrawCredit(Graphics g)
        {
            var text = RailwayMap.OsmCredit + (RailwayBox.Checked ? "   " + RailwayMap.Credit : "");
            var size = g.MeasureString(text, Font);
            var box = new RectangleF(Map.ClientSize.Width - size.Width - 8, Map.ClientSize.Height - size.Height - 6, size.Width + 8, size.Height + 6);
            using (var back = new SolidBrush(Color.FromArgb(220, 255, 255, 255))) g.FillRectangle(back, box);
            g.DrawString(text, Font, Brushes.Black, box.X + 4, box.Y + 3);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { Loading.Cancel(); LoadTimer.Dispose(); RetryTimer.Dispose(); Streets.Dispose(); Railways.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
