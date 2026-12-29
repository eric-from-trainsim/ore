// ORE - Other Route Editor
// File: Viewport/TopoLayer.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-29 14:28 UTC  Created (user: USGS historical topo maps). The menu with the sheets of a place (3D view and plan view), and
//                         the plan view's pictures of the tiles in its window, two at a time, nearest the middle first.
//   2026-12-29 14:46 UTC  User: a layer of its own, with opacity and offset (menu); the plan view's pictures serve the street map too (PlanMapLayer).

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using ORE.Geo;
using ORE.Imagery;
using Orts.Viewer3D;

namespace ORE
{
    public static class TopoMenu
    {
        static readonly int[] Strengths = { 25, 40, 55, 70, 85, 100 };

        /// <summary>The setting, 0 to 1.</summary>
        public static float OpacitySet => Math.Max(0, Math.Min(100, EditorSettings.Current.GetInt("topoOverlayOpacity", 70))) / 100f;

        public static void KeepOpacity(int percent)
        {
            OsmOverlay.TopoOpacity = percent / 100f;
            EditorSettings.Current.TrySetText("topoOverlayOpacity", percent.ToString(System.Globalization.CultureInfo.InvariantCulture), out _);
            try { EditorSettings.Current.Save(); } catch (Exception error) { OreLog.Write("Setting topoOverlayOpacity not saved: " + error.Message); }
        }

        /// <summary>Fills a menu with the scales and years there are at a place, the opacity and the offset. chosen runs after a choice was made.</summary>
        public static void Fill(ToolStripItemCollection items, LatLon place, string routePath, Action chosen, Action offset)
        {
            foreach (var old in items.Cast<ToolStripItem>().ToList()) old.Dispose();
            items.Clear();
            FillSheets(items, place, routePath, chosen);
            items.Add(new ToolStripSeparator());
            var opacity = new ToolStripMenuItem("Opacity") { ToolTipText = "How strongly the topo maps cover the ground, or the street map below them. Kept as Settings > Imagery > Topo map opacity" };
            var set = (int)Math.Round(OpacitySet * 100);
            foreach (var percent in Strengths)
                opacity.DropDownItems.Add(new ToolStripMenuItem(percent + " %", null, (s, e) =>
                {
                    KeepOpacity(percent);
                    chosen();
                }) { Checked = percent == set });
            items.Add(opacity);
            items.Add(new ToolStripMenuItem("Offset...", null, (s, e) => { chosen(); offset(); }) { ToolTipText = "Move the topo maps until they lie on the street map or the imagery; kept with the route" });
        }

        static void FillSheets(ToolStripItemCollection items, LatLon place, string routePath, Action chosen)
        {
            void Line(string text) => items.Add(new ToolStripMenuItem(text) { Enabled = false });
            var sheets = TopoMaps.At(OsmOverlay.CacheRoot(), place, out var problem);
            if (sheets == null) { Line(problem == null ? "The list of USGS sheets is being read. Open this menu again in a moment" : "No list of sheets: " + problem); return; }
            if (sheets.Count == 0) { Line("USGS has no scanned sheet of this place (United States only)"); return; }
            var now = TopoMaps.Choice;
            if (sheets.All(s => s.Scale != now.Scale)) Line("Chosen: " + TopoMaps.Describe(now) + ", none of this place");
            void Choose(int scale, int year)
            {
                try { TopoMaps.Choose(routePath, scale, year); }
                catch (Exception error) when (error is System.IO.IOException || error is UnauthorizedAccessException || error is InvalidOperationException) { OreLog.Write("Topo maps: the choice was not kept with the route: " + error.Message); }
                chosen();
            }
            foreach (var scale in sheets.GroupBy(s => s.Scale).OrderBy(g => g.Key))
            {
                var years = scale.Select(s => s.Year).Distinct().OrderByDescending(y => y).ToList();
                var menu = new ToolStripMenuItem(TopoMaps.ScaleText(scale.Key) + "  (" + (years.Count == 1 ? years[0].ToString() : years.Last() + " to " + years[0]) + ")") { Checked = scale.Key == now.Scale };
                void Entry(string text, int year) => menu.DropDownItems.Add(new ToolStripMenuItem(text, null, (s, e) => Choose(scale.Key, year)) { Checked = scale.Key == now.Scale && year == now.Year });
                Entry("Newest", TopoMaps.Newest); Entry("Oldest", TopoMaps.Oldest);
                menu.DropDownItems.Add(new ToolStripSeparator());
                foreach (var year in years) Entry(year + "  " + string.Join(", ", scale.Where(s => s.Year == year).Select(s => s.Name).Distinct().Take(3)).Replace("&", "&&"), year);
                items.Add(menu);
            }
        }
    }

    /// <summary>A map in the plan view, a picture for each tile: the street map or the topo maps.</summary>
    sealed class PlanMapLayer : IDisposable
    {
        const int MostTiles = 90;
        const double SmallestTile = 90;   // points on the screen

        sealed class Shot { public Bitmap Picture; public int Size; public bool Loading, None; public long AskAgain; }

        readonly Dictionary<(int X, int Z), Shot> shots = new Dictionary<(int X, int Z), Shot>();
        readonly ConcurrentQueue<(string For, (int X, int Z) Tile, int Size, Bitmap Picture, string Problem)> made = new ConcurrentQueue<(string, (int X, int Z), int, Bitmap, string)>();
        string shownFor;
        int running;
        bool disposed;
        string problem;

        readonly string name;
        readonly Func<string> version, detail;
        readonly Func<float> strength;
        readonly Func<int, int, int, Task<RgbaImage>> make;

        /// <summary>For the legend.</summary>
        public string State { get; private set; }

        /// <summary>version: when it changes the pictures are made anew; detail: said after the name; make: a tile's picture of a size, null = none there.</summary>
        PlanMapLayer(string name, Func<string> version, Func<string> detail, Func<float> strength, Func<int, int, int, Task<RgbaImage>> make)
        {
            this.name = State = name; this.version = version; this.detail = detail; this.strength = strength; this.make = make;
        }

        public static PlanMapLayer Topo() => new PlanMapLayer("USGS topo", () => TopoMaps.Version.ToString(), () => " " + TopoMaps.Describe(TopoMaps.Choice), () => OsmOverlay.TopoOpacity,
            (x, z, size) => TopoMaps.TileAsync(OsmOverlay.CacheRoot(), x, z, size, TopoMaps.Choice));

        /// <summary>The same map, and the same downloads, as View > OSM overlay.</summary>
        public static PlanMapLayer Streets(string routePath) => new PlanMapLayer("OSM map", () => "", () => "", () => 1f, (x, z, size) => OsmOverlay.StreetsAsync(routePath, x, z, size));

        string Now => version() + ImageryOffset.FileTag;

        public void Clear()
        {
            foreach (var shot in shots.Values) shot.Picture?.Dispose();
            shots.Clear(); problem = null;
        }

        /// <summary>Takes over what was made and asks for what is missing in the window. True when there is something new to draw.</summary>
        public bool Tick(double west, double south, double east, double north, double scale, bool still)
        {
            var news = false;
            while (made.TryDequeue(out var got))
            {
                running--;
                if (got.For != shownFor || disposed || !shots.TryGetValue(got.Tile, out var shot)) { got.Picture?.Dispose(); continue; }
                shot.Loading = false;
                problem = got.Problem;
                if (got.Problem != null) { shot.AskAgain = Environment.TickCount64 + 60000; shot.Size = 0; }
                else { shot.Picture?.Dispose(); shot.Picture = got.Picture; shot.Size = got.Size; shot.None = got.Picture == null; }
                news = true;
            }
            // The old pictures stay until the new ones are made.
            if (shownFor != Now) { foreach (var shot in shots.Values) { shot.Size = 0; shot.Loading = shot.None = false; shot.AskAgain = 0; } problem = null; shownFor = Now; news = true; }
            var before = State;
            var side = 2048 * scale;
            int x0 = (int)Math.Floor((west + 1024) / 2048), x1 = (int)Math.Floor((east + 1024) / 2048), z0 = (int)Math.Floor((south + 1024) / 2048), z1 = (int)Math.Floor((north + 1024) / 2048);
            if (side < SmallestTile || (long)(x1 - x0 + 1) * (z1 - z0 + 1) > MostTiles) State = name + " (zoom in)";
            else
            {
                var size = side > 512 ? 1024 : side > 256 ? 512 : 256;
                double middleX = (x0 + x1) / 2.0, middleZ = (z0 + z1) / 2.0;
                var wanted = new List<(int X, int Z)>();
                for (var x = x0; x <= x1; x++) for (var z = z0; z <= z1; z++) wanted.Add((x, z));
                if (still)
                    foreach (var tile in wanted.OrderBy(t => Math.Abs(t.X - middleX) + Math.Abs(t.Z - middleZ)))
                    {
                        if (running >= 2) break;
                        if (!shots.TryGetValue(tile, out var shot)) shots[tile] = shot = new Shot();
                        if (shot.Loading || shot.None || shot.Size >= size || Environment.TickCount64 < shot.AskAgain) continue;
                        shot.Loading = true; running++;
                        Start(tile, size, shownFor);
                    }
                foreach (var far in shots.Where(s => !s.Value.Loading && (s.Key.X < x0 - 3 || s.Key.X > x1 + 3 || s.Key.Z < z0 - 3 || s.Key.Z > z1 + 3)).Select(s => s.Key).ToList()) { shots[far].Picture?.Dispose(); shots.Remove(far); }
                var here = wanted.Where(shots.ContainsKey).Select(t => shots[t]).ToList();
                State = name + detail() + (here.Any(s => s.Loading) ? " (loading)" : problem != null ? " (no answer)" : here.Count == wanted.Count && here.All(s => s.None) ? " (none here, see Sheets)" : "");
            }
            return news || before != State;
        }

        void Start((int X, int Z) tile, int size, string wantedFor)
        {
            Task.Run(async () =>
            {
                Bitmap picture = null; string trouble = null;
                try { var image = await make(tile.X, tile.Z, size).ConfigureAwait(false); if (image != null) picture = ToBitmap(image); }
                catch (Exception error) { trouble = error.Message; OreLog.Write("Plan view: " + name + " " + tile.X + " " + tile.Z + ": " + error.Message); }
                made.Enqueue((wantedFor, tile, size, picture, trouble));
            });
        }

        static Bitmap ToBitmap(RgbaImage image)
        {
            var bitmap = new Bitmap(image.Width, image.Height, PixelFormat.Format32bppPArgb);
            var bits = bitmap.LockBits(new Rectangle(0, 0, image.Width, image.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            var row = new byte[image.Width * 4];
            for (var y = 0; y < image.Height; y++)
            {
                for (int x = 0, o = y * row.Length; x < row.Length; x += 4, o += 4) { row[x] = image.Data[o + 2]; row[x + 1] = image.Data[o + 1]; row[x + 2] = image.Data[o]; row[x + 3] = image.Data[o + 3]; }
                System.Runtime.InteropServices.Marshal.Copy(row, 0, bits.Scan0 + y * bits.Stride, row.Length);
            }
            bitmap.UnlockBits(bits);
            return bitmap;
        }

        public void Draw(Graphics g, Func<double, double, PointF> toScreen, double scale, Size window)
        {
            if (2048 * scale < SmallestTile) return;
            var before = (g.InterpolationMode, g.PixelOffsetMode);
            g.InterpolationMode = InterpolationMode.Bilinear; g.PixelOffsetMode = PixelOffsetMode.Half;
            using (var edges = new ImageAttributes())
            using (var pen = new Pen(Color.FromArgb(120, 120, 120, 110)))
            {
                edges.SetWrapMode(WrapMode.TileFlipXY);   // no pale lines between the tiles
                if (strength() < 0.995f) edges.SetColorMatrix(new ColorMatrix { Matrix33 = strength() });
                foreach (var pair in shots)
                {
                    if (pair.Value.Picture == null) continue;
                    var a = Point.Round(toScreen(pair.Key.X * 2048.0 - 1024, pair.Key.Z * 2048.0 + 1024));
                    var b = Point.Round(toScreen(pair.Key.X * 2048.0 + 1024, pair.Key.Z * 2048.0 - 1024));
                    if (b.X < 0 || b.Y < 0 || a.X > window.Width || a.Y > window.Height) continue;
                    var r = Rectangle.FromLTRB(a.X, a.Y, b.X, b.Y);
                    var p = pair.Value.Picture;
                    g.DrawImage(p, r, 0, 0, p.Width, p.Height, GraphicsUnit.Pixel, edges);
                    g.DrawRectangle(pen, r);
                }
            }
            (g.InterpolationMode, g.PixelOffsetMode) = before;
        }

        public void Dispose() { disposed = true; Clear(); }
    }
}
