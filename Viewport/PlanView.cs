// ORE - Other Route Editor
// File: Viewport/PlanView.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-21 23:44 UTC  Created (P6 plan view, user: a pane, .w footprints on by default). A top-down 2D map of the
//                         route drawn from the editor's own TDB / RDB copy (TdbSession): track yellow, roads blue,
//                         pending Z adds orange, junctions red, track items as small ticks, the tile grid (tiles with
//                         a .w shaded), object footprints from the editor's .w copies (moved objects show where they
//                         are now; boxes once the shape is read, else a 4 m square), selected objects highlighted,
//                         the camera as an arrow. Drag = pan, wheel = zoom at the pointer, click = select the object
//                         under the pointer (shared with the 3D view), double-click = move the camera there,
//                         Home = centre on the camera, Follow tick keeps it centred. Lines are rebuilt in the
//                         background when the TDB copy changes (TdbSession.Version).
//   2026-12-22 20:08 UTC  Number of objects in each tile (red above 1500, the MSTS guide's limit).
//   2026-12-23 22:56 UTC  The Objects tick follows Settings while the route is open.
//   2026-12-26 18:50 UTC  Fixed: no track when the pane was opened after the track database had loaded. The lines were
//                         made while the pane had no window yet, handing them over failed, and they were never made
//                         again. They are now made once the pane is shown, and the tick takes them over.
//   2026-12-26 19:08 UTC  Train paths (user): the path row, right click = path menu (PlanPathTool).
//   2026-12-26 19:17 UTC  Drawn only when something changed, and faster on large routes.
//   2026-12-26 20:49 UTC  User: tiles with map pictures and heights are cream, terrain without map pictures is pale blue (TerrainCover).
//   2026-12-27 04:01 UTC  User: OpenRailwayMap as a layer (tick OpenRailwayMap, kept as planViewRailways). Its lines lie under the route's
//                         own track, in one colour of their own, and are never drawn wider than track.
//   2026-12-27 04:38 UTC  User: right-click a tile to have its heights and imagery downloaded, its imagery cleared, or its terrain and pictures taken
//                         out of the route (TileJobs). Tiles in the queue have a colored frame and their state; tiles taken out are crossed until the save.
//   2026-12-27 05:09 UTC  EXPERIMENTAL-OSM: the woods, railways and switches of an OpenStreetMap file, and its entries in the tile menu.
//   2026-12-27 13:44 UTC  User: several tiles selected with Ctrl (one by one) or a Shift box; they stay while the map moves, and right-click on them acts on all.
//   2026-12-27 17:52 UTC  User: the year of the map texture (file date) at the bottom of a tile, and a four-way arrow on tiles that were lifted or
//                         shifted until Finish shifting. The line under the map has the whole date and the offsets of the tile under the pointer.
//   2026-12-27 17:55 UTC  PointerPlace, for the status bar.
//   2026-12-27 18:53 UTC  No PointerPlace before the map is centred: its place then is tile 0 0, far off the route.
//   2026-12-27 19:16 UTC  Crosses on removed tiles: the waiting files are looked through once per drawing, not once per tile.
//   2026-12-27 20:19 UTC  User: a click on a line of the map data or of OpenRailwayMap offers to make it a spike path; on a track piece it selects as before.
//   2026-12-27 20:22 UTC  Objects placed on a tile that has no .w file yet are shown and can be selected before the save.
//   2026-12-29 14:28 UTC  User: USGS historical topo maps (tick USGS topo, kept as planViewTopo; Sheets = scale and year). They lie under everything else.
//   2026-12-29 14:46 UTC  User: OSM as a key below the topo maps: tick OSM map (planViewStreets). The topo maps have their own opacity and offset (button Topo map...).
//   2026-12-30 04:51 UTC  User: tiles found by Tools > Tile cleanup are marked: too far from track, or near track and not in the quadtree.
//   2026-12-30 05:31 UTC  Fixed (user): tiles whose empty .w file was removed by Tools > Tile cleanup stayed pale green until the route was opened again.
//                         They have the cross of a removed tile until the save, also when they had no terrain.
//   2026-12-31 02:14 UTC  User: right-click > Lift and shift tiles, for the selected ones.
//   2026-12-31 04:19 UTC  Fixed (user: no sign of tiles being selected): a box over more than 5000 squares selected nothing. It now takes the route's own
//                         tiles in it. The number of selected tiles stands on the map, and the menu beside them offers Lift and shift for them too.
//   2026-12-31 04:22 UTC  User: button Select tiles with objects.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Orts.Viewer3D;
using ORE.Imagery;
using ORE.Terrain;
using ORE.TrackDb;
using XVector3 = Microsoft.Xna.Framework.Vector3;

namespace ORE
{
    public sealed class PlanView : UserControl, IPlanSurface
    {
        /// <summary>Train paths: the row of buttons, the mouse and the drawing.</summary>
        public PlanPathTool PathTool { get; }
        double IPlanSurface.Scale => scale;
        (double East, double North) IPlanSurface.ToWorld(Point p) => ToWorld(p);
        PointF IPlanSurface.ToScreen(double east, double north) => ToScreen(east, north);
        void IPlanSurface.Redraw() => canvas?.Invalidate();
        float? IPlanSurface.CameraHeading => cameraPlace()?.Heading;
        Control IPlanSurface.Canvas => canvas;

        // ------------------------------------------------------------------ selected tiles

        readonly Button withObjects;
        /// <summary>Tiles selected with Ctrl or Shift. They stay selected while the map is moved or zoomed; Esc or the menu lets them go.</summary>
        readonly HashSet<(int X, int Z)> marked = new HashSet<(int X, int Z)>();
        /// <summary>The corners of the box being drawn with Shift, in the window.</summary>
        Point? boxFrom;
        Point boxTo;
        static readonly Color MarkColor = Color.FromArgb(0, 150, 255);

        (int X, int Z) TileAt(Point p)
        {
            var (east, north) = ToWorld(p);
            return ((int)Math.Floor((east + 1024) / 2048), (int)Math.Floor((north + 1024) / 2048));
        }

        /// <summary>Every tile the box touches.</summary>
        List<(int X, int Z)> TilesInBox()
        {
            var a = TileAt(new Point(Math.Min(boxFrom.Value.X, boxTo.X), Math.Max(boxFrom.Value.Y, boxTo.Y)));
            var b = TileAt(new Point(Math.Max(boxFrom.Value.X, boxTo.X), Math.Min(boxFrom.Value.Y, boxTo.Y)));
            var tiles = new List<(int X, int Z)>();
            // A large box: only the tiles the route has, not the empty squares between them.
            if ((long)(b.X - a.X + 1) * (b.Z - a.Z + 1) > MostTiles) return worldTiles.Where(t => t.Item1 >= a.X && t.Item1 <= b.X && t.Item2 >= a.Z && t.Item2 <= b.Z).Select(t => (X: t.Item1, Z: t.Item2)).ToList();
            for (var x = a.X; x <= b.X; x++) for (var z = a.Z; z <= b.Z; z++) tiles.Add((x, z));
            return tiles;
        }

        /// <summary>A box over more squares than this takes only the tiles that have a .w file.</summary>
        const int MostTiles = 5000;
        /// <summary>From here on a download asks first.</summary>
        const int ManyTiles = 50;

        /// <summary>Opens Lift and shift tile for these tiles.</summary>
        public Action<IReadOnlyCollection<(int X, int Z)>> ShiftTiles;

        void ClearMarked()
        {
            if (marked.Count == 0 && boxFrom == null) return;
            marked.Clear(); boxFrom = null;
            canvas.Capture = false;
            ShowMarked();
        }

        /// <summary>Selects every tile of the route that has objects, track or sounds, with the unsaved changes; the rest is let go.</summary>
        async void SelectTilesWithObjects()
        {
            withObjects.Enabled = false;
            info.Text = "Looking for tiles with objects...";
            try
            {
                var tiles = await Task.Run(() => WorldFileFacts.TilesWithObjects(routeFolder));
                if (IsDisposed) return;
                foreach (var tile in WorldEdits.Snapshot().Keys)
                    if (selection.ObjectsInTile(tile.Item1, tile.Item2).Count > 0) tiles.Add(tile); else tiles.Remove(tile);
                tiles.ExceptWith(ORE.Terrain.TileFileList.WaitingWorlds);
                boxFrom = null;
                marked.Clear();
                marked.UnionWith(tiles);
                ShowMarked(tiles.Count == 0 ? "No tiles with objects" : null);
            }
            catch (Exception error)
            {
                OreLog.Write("Plan view: tiles with objects: " + error);
                if (!IsDisposed) ShowMarked("That did not work: " + error.Message);
            }
            finally { if (!IsDisposed) withObjects.Enabled = true; }
        }

        void ShowMarked(string text = null)
        {
            info.Text = text ?? (marked.Count == 0 ? "No tiles selected" : marked.Count == 1 ? "1 tile selected" : marked.Count + " tiles selected");
            canvas.Invalidate();
        }

        void DrawMarked(Graphics g)
        {
            var box = boxFrom.HasValue ? TilesInBox() : new List<(int X, int Z)>();
            if (marked.Count > 0 || box.Count > 0)
                using (var fill = new SolidBrush(Color.FromArgb(55, MarkColor)))
                using (var pen = new Pen(MarkColor, 2))
                    foreach (var (x, z) in marked.Union(box))
                    {
                        var a = ToScreen(x * 2048.0 - 1024, z * 2048.0 + 1024); var b = ToScreen(x * 2048.0 + 1024, z * 2048.0 - 1024);
                        if (b.X < 0 || b.Y < 0 || a.X > canvas.Width || a.Y > canvas.Height) continue;
                        g.FillRectangle(fill, a.X, a.Y, b.X - a.X, b.Y - a.Y);
                        g.DrawRectangle(pen, a.X, a.Y, b.X - a.X, b.Y - a.Y);
                    }
            var all = marked.Count + box.Count(t => !marked.Contains(t));
            if (all > 0)
                using (var font = new Font("Segoe UI", 10f, FontStyle.Bold))
                using (var back = new SolidBrush(Color.FromArgb(230, MarkColor)))
                {
                    var text = all + (all == 1 ? " tile" : " tiles") + (boxFrom != null ? "" : " selected");
                    var size = g.MeasureString(text, font);
                    g.FillRectangle(back, 6, 6, size.Width + 10, size.Height + 6);
                    g.DrawString(text, font, Brushes.White, 11, 9);
                }
            if (boxFrom == null) return;
            using (var pen = new Pen(Color.Black) { DashStyle = DashStyle.Dash })
                g.DrawRectangle(pen, Math.Min(boxFrom.Value.X, boxTo.X), Math.Min(boxFrom.Value.Y, boxTo.Y), Math.Abs(boxTo.X - boxFrom.Value.X), Math.Abs(boxTo.Y - boxFrom.Value.Y));
        }

        void IPlanSurface.TileItems(ContextMenuStrip menu, Point p)
        {
            var (east, north) = ToWorld(p);
            var (tx, tz) = TileAt(p);
            // On one of the selected tiles the menu is for all of them, beside them for the tile under the pointer.
            var tiles = marked.Contains((tx, tz)) ? marked.OrderBy(t => t.X).ThenBy(t => t.Z).ToList() : new List<(int X, int Z)> { (tx, tz) };
            var several = tiles.Count > 1;
            var job = several ? null : TileJobs.Of(tx, tz);
            menu.Items.Add(new ToolStripMenuItem(several ? tiles.Count + " selected tiles" : "Tile " + tx + " " + tz + (job == null ? "" : ": " + job.State)) { Enabled = false });
            void Item(string text, TileJobKind kind, string tip)
            {
                // Among several, tiles without terrain have nothing to clear or remove.
                var wanted = several && kind != TileJobKind.Download ? tiles.Where(t => cover.Of(t.X, t.Z) != null || TileJobs.Of(t.X, t.Z) != null).ToList() : tiles;
                var have = wanted.Count(t => TileJobs.Of(t.X, t.Z) is TileJob j && j.Problem == null && j.Kind == kind);
                var item = new ToolStripMenuItem(text + (several ? " (" + wanted.Count + ")" : ""))
                {
                    CheckState = have == 0 ? CheckState.Unchecked : have == wanted.Count ? CheckState.Checked : CheckState.Indeterminate,
                    Enabled = wanted.Count > 0, ToolTipText = tip,
                };
                item.Click += (s, e) =>
                {
                    if (kind == TileJobKind.Download && have < wanted.Count && wanted.Count - have >= ManyTiles &&
                        MessageBox.Show(this, "Download heights and imagery for " + (wanted.Count - have) + " tiles? Tiles without terrain are made. This can take long and use much disk space.", "ORE", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                    if (several) TileJobs.Toggle(wanted, kind); else TileJobs.Toggle(tx, tz, kind);
                    canvas.Invalidate();
                };
                menu.Items.Add(item);
            }
            Item("Download heights and imagery", TileJobKind.Download, "With the settings of the Height and Map tabs; a tile without terrain is made. Click again to take it off the queue.");
            Item("Clear imagery", TileJobKind.ClearImagery, "Ground texture instead of the map pictures; their files in TERRTEX are deleted at the save, without backups.");
            Item(several ? "Remove tiles (terrain and imagery)" : "Remove tile (terrain and imagery)", TileJobKind.Remove, "The files in TILES and TERRTEX are deleted at the save, without backups, and the quad tree is updated. The .w file with its objects stays.");
            var wrong = tiles.Select(t => TileJobs.Of(t.X, t.Z)).Where(j => j?.Problem != null).ToList();
            if (wrong.Count > 0)
            {
                var item = new ToolStripMenuItem("Forget what went wrong" + (several ? " (" + wrong.Count + ")" : ""));
                item.Click += (s, e) => { foreach (var j in wrong) TileJobs.Drop(j); };
                menu.Items.Add(item);
            }
            if (ShiftTiles != null)
            {
                // Beside the selected tiles too: in a large selection it is easy to miss them.
                if (!several && marked.Count > 0 && !marked.Contains((tx, tz)))
                {
                    var chosen = marked.OrderBy(t => t.X).ThenBy(t => t.Z).ToList();
                    var them = new ToolStripMenuItem("Lift and shift the " + (chosen.Count == 1 ? "selected tile..." : chosen.Count + " selected tiles...")) { Enabled = !ORE.Formats.RouteAccess.ReadOnly };
                    them.Click += (s, e) => ShiftTiles(chosen);
                    menu.Items.Add(new ToolStripSeparator());
                    menu.Items.Add(them);
                }
                var shift = new ToolStripMenuItem(several ? "Lift and shift " + tiles.Count + " tiles..." : "Lift and shift tile...")
                {
                    ToolTipText = "Move their objects, track, roads and signals by the same distance, in one Undo step. Terrain stays", Enabled = !ORE.Formats.RouteAccess.ReadOnly,
                };
                shift.Click += (s, e) => ShiftTiles(tiles);
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add(shift);
            }
            // EXPERIMENTAL-OSM
            if (OsmTool.On) menu.Items.Add(new ToolStripSeparator());
            if (OsmTool.On) menu.Items.Add(OsmTool.Menu(selection, Path.GetDirectoryName(worldFolder), new ORE.Osm.MapPoint(east, north), Math.Max(6, 12 / scale), LookAt, canvas.Invalidate, tiles));
            var count = TileJobs.Count;
            if (count == 0 && marked.Count == 0) return;
            menu.Items.Add(new ToolStripSeparator());
            if (marked.Count > 0)
            {
                var none = new ToolStripMenuItem("Clear tile selection (" + marked.Count + ")") { ToolTipText = "Also with Esc in the plan view" };
                none.Click += (s, e) => ClearMarked();
                menu.Items.Add(none);
            }
            if (count == 0) return;
            var all = new ToolStripMenuItem("Stop all tile jobs (" + count + ")");
            all.Click += (s, e) => TileJobs.DropAll();
            menu.Items.Add(all);
        }

        /// <summary>The camera goes to a place of the map when it is far from it.</summary>
        void LookAt(ORE.Osm.MapPoint p) // EXPERIMENTAL-OSM
        {
            var c = cameraPlace();
            if (c != null && p.DistanceTo(new ORE.Osm.MapPoint(c.Value.TileX * 2048.0 + c.Value.X, c.Value.TileZ * 2048.0 + c.Value.Z)) < 1000) return;
            moveCamera(p.TileX, p.TileZ, (float)(p.E - p.TileX * 2048.0), (float)(p.N - p.TileZ * 2048.0));
        }

        static Color JobColor(TileJob job) => job.Problem != null ? Color.FromArgb(200, 40, 40) : job.Kind == TileJobKind.ClearImagery ? Color.FromArgb(200, 110, 0) : job.Kind == TileJobKind.Remove ? Color.FromArgb(150, 40, 120) : Color.FromArgb(20, 90, 200);

        /// <summary>Frames and states of the tiles in the queue, and a cross on tiles taken out of the route.</summary>
        void DrawTileJobs(Graphics g)
        {
            RectangleF Place(int x, int z)
            {
                var a = ToScreen(x * 2048.0 - 1024, z * 2048.0 + 1024); var b = ToScreen(x * 2048.0 + 1024, z * 2048.0 - 1024);
                return RectangleF.FromLTRB(a.X, a.Y, b.X, b.Y);
            }
            var waiting = ORE.Terrain.TileFileList.WaitingTiles;
            using (var cross = new Pen(Color.FromArgb(150, 150, 40, 120), 1.5f))
                foreach (var (x, z) in ORE.Terrain.TileFileList.RemovedTiles.Where(waiting.Contains).Union(ORE.Terrain.TileFileList.WaitingWorlds))
                {
                    var r = Place(x, z);
                    g.DrawLine(cross, r.Left, r.Top, r.Right, r.Bottom); g.DrawLine(cross, r.Left, r.Bottom, r.Right, r.Top);
                }
            using (var font = new Font("Segoe UI", 8f))
                foreach (var job in TileJobs.All)
                {
                    var r = Place(job.X, job.Z);
                    if (r.Right < 0 || r.Bottom < 0 || r.Left > canvas.Width || r.Top > canvas.Height) continue;
                    var color = JobColor(job);
                    using (var fill = new SolidBrush(Color.FromArgb(job.Running ? 70 : 35, color))) g.FillRectangle(fill, r);
                    if (job.Running && job.Progress > 0) using (var bar = new SolidBrush(Color.FromArgb(90, color))) g.FillRectangle(bar, r.X, r.Bottom - r.Height * Math.Min(1, job.Progress), r.Width, r.Height * Math.Min(1, job.Progress));
                    using (var pen = new Pen(color, job.Running ? 3 : 2)) g.DrawRectangle(pen, r.X + 1, r.Y + 1, Math.Max(1, r.Width - 2), Math.Max(1, r.Height - 2));
                    if (r.Width < 70) continue;
                    var box = RectangleF.Inflate(r, -4, -4);
                    if (r.Width > 90) { box.Y += 24; box.Height -= 24; }
                    using (var text = new SolidBrush(color)) g.DrawString(job.State, font, text, box);
                }
        }

        static readonly Color FarColor = Color.FromArgb(150, 40, 120), NoTerrainColor = Color.FromArgb(205, 60, 0), NotListedColor = Color.FromArgb(0, 130, 130);

        /// <summary>What Tools > Tile cleanup found: hatched and framed.</summary>
        void DrawTags(Graphics g)
        {
            foreach (var (tiles, color, style) in new[] { (ORE.Terrain.TileTags.Far, FarColor, HatchStyle.WideUpwardDiagonal), (ORE.Terrain.TileTags.NoTerrain, NoTerrainColor, HatchStyle.WideDownwardDiagonal), (ORE.Terrain.TileTags.NotListed, NotListedColor, HatchStyle.DiagonalCross) })
            {
                if (tiles.Count == 0) continue;
                using (var fill = new HatchBrush(style, Color.FromArgb(95, color), Color.Transparent))
                using (var plain = new SolidBrush(Color.FromArgb(80, color)))
                using (var pen = new Pen(Color.FromArgb(190, color)))
                    foreach (var (x, z) in tiles)
                    {
                        var a = ToScreen(x * 2048.0 - 1024, z * 2048.0 + 1024); var b = ToScreen(x * 2048.0 + 1024, z * 2048.0 - 1024);
                        if (b.X < 0 || b.Y < 0 || a.X > canvas.Width || a.Y > canvas.Height || ORE.Terrain.TileFileList.IsRemoved(x, z)) continue;
                        // Hatching can't be seen on small tiles.
                        g.FillRectangle(b.X - a.X < 14 ? plain : (Brush)fill, a.X, a.Y, b.X - a.X, b.Y - a.Y);
                        if (b.X - a.X >= 6) g.DrawRectangle(pen, a.X, a.Y, b.X - a.X, b.Y - a.Y);
                    }
            }
        }

        /// <summary>Where the pointer is on the map (metres east and north), null when it is elsewhere.</summary>
        internal static (double East, double North)? PointerPlace { get; private set; }

        int drawnJobs = -1, drawnShifts = -1, drawnTags = -1;

        // ------------------------------------------------------------------ year of the map texture, shifted tiles

        /// <summary>For the line under the map: the texture's date and how far the tile was moved.</summary>
        string TileNotes(int x, int z)
        {
            var text = ORE.Terrain.TileTags.Far.Contains((x, z)) ? "   too far from track" : ORE.Terrain.TileTags.NoTerrain.Contains((x, z)) || ORE.Terrain.TileTags.NotListed.Contains((x, z)) ? "   not in the quadtree" : "";
            if (cover.PicturesOf(x, z) is (DateTime First, DateTime Last) d)
                text += "   texture " + d.First.ToString("yyyy-MM-dd") + (d.First.Date == d.Last.Date ? "" : " to " + d.Last.ToString("yyyy-MM-dd"));
            if (ORE.TrackDb.TileShiftStore.Tiles.TryGetValue((x, z), out var by))
            {
                var ways = new[] { (by.X, "E", "W"), (by.Z, "N", "S"), (by.Y, "up", "down") }.Where(w => Math.Abs(w.Item1) >= 0.0005f)
                    .Select(w => Units.Length(Math.Abs(w.Item1), 2) + " " + (w.Item1 > 0 ? w.Item2 : w.Item3));
                text += "   shifted " + string.Join(", ", ways);
            }
            return text;
        }

        /// <summary>Four arrows from the middle, on a light plate so that they show on every ground.</summary>
        static void DrawShiftIcon(Graphics g, float x, float y, float size)
        {
            var c = size / 2;
            var tip = size * 0.44f; var neck = size * 0.24f; var wing = size * 0.17f;
            using (var plate = new SolidBrush(Color.FromArgb(215, 250, 250, 250))) g.FillRectangle(plate, x, y, size, size);
            using (var pen = new Pen(Color.FromArgb(50, 50, 50), Math.Max(1, size / 11)))
            using (var dark = new SolidBrush(Color.FromArgb(50, 50, 50)))
            {
                g.DrawLine(pen, x + c - neck, y + c, x + c + neck, y + c);
                g.DrawLine(pen, x + c, y + c - neck, x + c, y + c + neck);
                foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                    g.FillPolygon(dark, new[]
                    {
                        new PointF(x + c + dx * tip, y + c + dy * tip),
                        new PointF(x + c + dx * neck - dy * wing, y + c + dy * neck + dx * wing),
                        new PointF(x + c + dx * neck + dy * wing, y + c + dy * neck - dx * wing),
                    });
            }
        }

        /// <summary>Tiles narrower than this have no room for a year.</summary>
        const float YearWidth = 30;

        void DrawTileNotes(Graphics g, double west, double south, double east, double north)
        {
            var width = (float)(2048 * scale);
            var shifted = ORE.TrackDb.TileShiftStore.Tiles;
            if (width >= YearWidth && cover.AnyPictures)
                using (var font = new Font("Segoe UI", width > 90 ? 8f : 7f))
                using (var brush = new SolidBrush(Color.FromArgb(105, 95, 70)))
                    for (var x = (int)Math.Floor((west + 1024) / 2048); x <= (int)Math.Floor((east + 1024) / 2048); x++)
                        for (var z = (int)Math.Floor((south + 1024) / 2048); z <= (int)Math.Floor((north + 1024) / 2048); z++)
                        {
                            if (!(cover.PicturesOf(x, z) is (DateTime First, DateTime Last) d)) continue;
                            var text = d.First.Year == d.Last.Year || width < 60 ? d.Last.Year.ToString() : d.First.Year + "-" + d.Last.Year;
                            var at = ToScreen(x * 2048.0 - 1024, z * 2048.0 - 1024);
                            g.DrawString(text, font, brush, at.X + 1, at.Y - font.Height - 1);
                        }
            if (width < 8) return;
            var size = Math.Max(8, Math.Min(18, width * 0.35f));
            foreach (var (x, z) in shifted.Keys)
            {
                var at = ToScreen(x * 2048.0 + 1024, z * 2048.0 + 1024);
                if (at.X < 0 || at.Y > canvas.Height || at.X - width > canvas.Width || at.Y + width < 0) continue;
                DrawShiftIcon(g, at.X - size - 2, at.Y + 2, size);
            }
        }
        void IPlanSurface.ShowArea(double west, double south, double east, double north)
        {
            follow.Checked = false; centred = true;
            centreE = (west + east) / 2; centreN = (south + north) / 2;
            scale = Math.Max(0.002, Math.Min(2, 0.9 * Math.Min(canvas.Width / Math.Max(50, east - west), canvas.Height / Math.Max(50, north - south))));
            canvas.Invalidate();
        }

        sealed class Line { public PointF[] Points; public int Kind; }   // 0 track, 1 road, 2 pending
        sealed class Footprint { public EditorObject Object; public PointF[] Corners; public PointF Centre; public int Kind; }   // 0 other, 1 track, 2 signal

        readonly ObjectSelection selection;
        readonly Func<(int TileX, int TileZ, float X, float Z, float Heading)?> cameraPlace;
        readonly Action<int, int, float, float> moveCamera;
        readonly string worldFolder;

        // View: world metres (east, north) at the control's centre; pixels per metre.
        double centreE, centreN;
        double scale = 0.25;
        bool centred;
        Point dragFrom; bool dragging, dragMoved;

        volatile List<Line> lines = new List<Line>();
        volatile List<PointF> junctions = new List<PointF>();
        volatile List<PointF> items = new List<PointF>();
        int linesVersion = int.MinValue;
        bool linesBusy;
        /// <summary>Lines made in the background, taken over by the next tick.</summary>
        sealed class LineSet { public List<Line> Lines = new List<Line>(); public List<PointF> Junctions = new List<PointF>(), Items = new List<PointF>(); public PathGraph Graph; public int Version; }
        volatile LineSet linesMade;
        readonly HashSet<(int, int)> worldTiles = new HashSet<(int, int)>();
        readonly Dictionary<(int, int), List<Footprint>> footprints = new Dictionary<(int, int), List<Footprint>>();
        readonly HashSet<(int, int)> footprintsLoading = new HashSet<(int, int)>();
        int footprintWorldVersion = -1;

        readonly CheckBox showObjects, showItems, showRailways, showStreets, showTopo, follow;
        readonly PlanMapLayer topo = PlanMapLayer.Topo(), streets;
        float topoStrength;
        readonly string routeFolder;
        ((double, double) Middle, double Scale) topoSeen;
        readonly Label info;
        readonly PictureBox canvas;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 300 };

        bool following;

        /// <summary>Settings were changed: the tick follows, without being saved again.</summary>
        public void SettingsChanged(ICollection<string> changed)
        {
            if (!changed.Contains("planViewObjects") && !changed.Contains("planViewRailways") && !changed.Contains("planViewTopo") && !changed.Contains("planViewStreets"))
            {
                if (changed.Contains("topoOverlayOpacity")) canvas.Invalidate();
                return;
            }
            following = true;
            try
            {
                showObjects.Checked = EditorSettings.Current.GetBool("planViewObjects", true);
                showRailways.Checked = EditorSettings.Current.GetBool("planViewRailways", false);
                showStreets.Checked = EditorSettings.Current.GetBool("planViewStreets", false);
                showTopo.Checked = EditorSettings.Current.GetBool("planViewTopo", false);
            }
            finally { following = false; }
        }

        public PlanView(ObjectSelection selection, string routePath, Func<(int, int, float, float, float)?> cameraPlace, Action<int, int, float, float> moveCamera, Action topoOffset = null)
        {
            streets = PlanMapLayer.Streets(routePath);
            this.selection = selection;
            this.cameraPlace = cameraPlace;
            this.moveCamera = moveCamera;
            worldFolder = Path.Combine(routePath, "WORLD");
            routeFolder = routePath;
            ReadWorldTiles();
            cover = new TerrainCover(routePath);
            ORE.TrackDb.TileShiftStore.Open(routePath);

            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true };
            showObjects = new CheckBox { Text = "Objects", Checked = EditorSettings.Current.GetBool("planViewObjects", true), AutoSize = true };
            showItems = new CheckBox { Text = "Items", Checked = true, AutoSize = true };
            showRailways = new CheckBox { Text = "OpenRailwayMap", Checked = EditorSettings.Current.GetBool("planViewRailways", false), AutoSize = true };
            showTopo = new CheckBox { Text = "USGS topo", Checked = EditorSettings.Current.GetBool("planViewTopo", false), AutoSize = true };
            showStreets = new CheckBox { Text = "OSM map", Checked = EditorSettings.Current.GetBool("planViewStreets", false), AutoSize = true };
            void Map(CheckBox tick, string key, PlanMapLayer layer) => tick.CheckedChanged += (s, e) =>
            {
                if (!following)
                {
                    EditorSettings.Current.TrySetText(key, tick.Checked ? "true" : "false", out _);
                    try { EditorSettings.Current.Save(); } catch (Exception) { }
                }
                if (!tick.Checked) layer.Clear();
                canvas.Invalidate();
            };
            Map(showStreets, "planViewStreets", streets); Map(showTopo, "planViewTopo", topo);
            var sheets = new Button { Text = "Topo map...", AutoSize = true };
            var sheetMenu = new ContextMenuStrip();
            sheets.Click += (s, e) =>
            {
                TopoMenu.Fill(sheetMenu.Items, ORE.Geo.MstsGeo.WorldToLatLon(centreE - ImageryOffset.EastM, centreN - ImageryOffset.NorthM), routeFolder, () => { showTopo.Checked = true; canvas.Invalidate(); }, () => topoOffset?.Invoke());
                sheetMenu.Show(sheets, new Point(0, sheets.Height));
            };
            Disposed += (s, e) => { sheetMenu.Dispose(); topo.Dispose(); streets.Dispose(); };
            follow = new CheckBox { Text = "Follow camera", Checked = false, AutoSize = true };
            showObjects.CheckedChanged += (s, e) =>
            {
                if (following) { canvas.Invalidate(); return; }
                EditorSettings.Current.TrySetText("planViewObjects", showObjects.Checked ? "true" : "false", out _);
                try { EditorSettings.Current.Save(); } catch (Exception) { }
                canvas.Invalidate();
            };
            showItems.CheckedChanged += (s, e) => canvas.Invalidate();
            showRailways.CheckedChanged += (s, e) =>
            {
                if (!following)
                {
                    EditorSettings.Current.TrySetText("planViewRailways", showRailways.Checked ? "true" : "false", out _);
                    try { EditorSettings.Current.Save(); } catch (Exception) { }
                }
                if (!showRailways.Checked) { railwaysWanted?.Cancel(); railwaysAsked = null; }
                canvas.Invalidate();
            };
            follow.CheckedChanged += (s, e) => { if (follow.Checked) CentreOnCamera(); };
            var home = new Button { Text = "Camera", AutoSize = true };
            home.Click += (s, e) => CentreOnCamera();
            withObjects = new Button { Text = "Select tiles with objects", AutoSize = true };
            withObjects.Click += (s, e) => SelectTilesWithObjects();
            new ToolTip().SetToolTip(withObjects, "Selects every tile that has objects, track or sounds; empty tiles stay out. Then right-click the map > Lift and shift. Esc lets them go");
            bar.Controls.AddRange(new Control[] { showObjects, showItems, showRailways, showStreets, showTopo, sheets, follow, home, withObjects });
            info = new Label { Dock = DockStyle.Bottom, AutoSize = false, Height = 18, TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Segoe UI", 8f) };
            canvas = new DoubleBufferedBox { Dock = DockStyle.Fill, BackColor = Color.FromArgb(236, 236, 228) };
            canvas.Paint += (s, e) => PaintMap(e.Graphics);
            canvas.MouseDown += (s, e) =>
            {
                if (e.Button != MouseButtons.Left && e.Button != MouseButtons.Right) return;
                canvas.Focus();
                if (boxFrom != null) return;
                if (e.Button == MouseButtons.Left && !dragging && (ModifierKeys & Keys.Shift) != 0) { boxFrom = boxTo = e.Location; canvas.Invalidate(); return; }
                dragFrom = e.Location; dragging = true; dragMoved = false;
            };
            canvas.MouseLeave += (s, e) => PointerPlace = null;
            canvas.VisibleChanged += (s, e) => PointerPlace = null;
            canvas.MouseMove += (s, e) =>
            {
                var (east, north) = ToWorld(e.Location);
                PointerPlace = centred ? (east, north) : null;
                var tx = (int)Math.Floor((east + 1024) / 2048); var tz = (int)Math.Floor((north + 1024) / 2048);
                info.Text = string.Format(CultureInfo.InvariantCulture, "Tile {0} {1}   x {2:F0}  z {3:F0}   {4:F2} px/m", tx, tz, east - tx * 2048.0, north - tz * 2048.0, scale) + (TileJobs.Of(tx, tz) is TileJob job ? "   " + job.State : "") + TileNotes(tx, tz)
                    + (marked.Count == 0 ? "" : marked.Count == 1 ? "   1 tile selected" : "   " + marked.Count + " tiles selected");
                if (boxFrom != null)
                {
                    boxTo = e.Location;
                    var n = TilesInBox().Count;
                    ShowMarked(n == 0 ? "No tiles of the route here" : n == 1 ? "1 tile" : n + " tiles");
                    return;
                }
                if (!dragging) return;
                if (Math.Abs(e.X - dragFrom.X) + Math.Abs(e.Y - dragFrom.Y) > 3) dragMoved = true;
                if (!dragMoved) return;
                centreE -= (e.X - dragFrom.X) / scale;
                centreN += (e.Y - dragFrom.Y) / scale;
                dragFrom = e.Location;
                follow.Checked = false;
                canvas.Invalidate();
            };
            canvas.MouseUp += (s, e) =>
            {
                if (boxFrom != null)
                {
                    if (e.Button != MouseButtons.Left) return;
                    boxTo = e.Location;
                    marked.UnionWith(TilesInBox());
                    boxFrom = null;
                    ShowMarked();
                    return;
                }
                var click = dragging && !dragMoved;
                dragging = false;
                if (click && e.Button == MouseButtons.Left && (ModifierKeys & Keys.Control) != 0)
                {
                    var tile = TileAt(e.Location);
                    if (!marked.Remove(tile)) marked.Add(tile);
                    ShowMarked();
                    return;
                }
                if (click && e.Button == MouseButtons.Right) PathTool.Menu(e.Location);
                else if (click && e.Button == MouseButtons.Left && !PathTool.Click(e.Location) && !OfferMapLine(e.Location)) SelectAt(e.Location);
            };
            canvas.MouseDoubleClick += (s, e) =>
            {
                // Two quick clicks with Ctrl or Shift are two tiles.
                if (e.Button != MouseButtons.Left || (ModifierKeys & (Keys.Control | Keys.Shift)) != 0) return;
                var (east, north) = ToWorld(e.Location);
                var tx = (int)Math.Floor((east + 1024) / 2048); var tz = (int)Math.Floor((north + 1024) / 2048);
                moveCamera(tx, tz, (float)(east - tx * 2048.0), (float)(north - tz * 2048.0));
            };
            canvas.MouseWheel += (s, e) =>
            {
                var before = ToWorld(e.Location);
                scale = Math.Max(0.002, Math.Min(20, scale * (e.Delta > 0 ? 1.25 : 0.8)));
                var after = ToWorld(e.Location);
                centreE += before.East - after.East;
                centreN += before.North - after.North;
                canvas.Invalidate();
            };
            canvas.KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) ClearMarked(); };
            canvas.MouseCaptureChanged += (s, e) => { if (boxFrom != null && MouseButtons == MouseButtons.None) { boxFrom = null; canvas.Invalidate(); } };
            canvas.Resize += (s, e) => canvas.Invalidate();
            Controls.Add(canvas);
            Controls.Add(info);
            PathTool = new PlanPathTool(this, routePath);
            Controls.Add(PathTool.Bar);
            Controls.Add(bar);
            timer.Tick += (s, e) => Tick();
            VisibleChanged += (s, e) => timer.Enabled = Visible;
            timer.Enabled = true;
        }

        sealed class DoubleBufferedBox : PictureBox
        {
            public DoubleBufferedBox() { DoubleBuffered = true; SetStyle(ControlStyles.Selectable, true); TabStop = true; }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { cover.Stop(); railwaysWanted?.Cancel(); timer.Dispose(); picture?.Dispose(); }
            base.Dispose(disposing);
        }

        int filesSeen = -1;

        /// <summary>The tiles with a .w file, as the folder is now; one that goes at the next save counts as gone, so its shade does not stay behind.</summary>
        void ReadWorldTiles()
        {
            filesSeen = ORE.Terrain.TileFileList.Changes;
            try
            {
                if (!Directory.Exists(worldFolder)) return;
                worldTiles.Clear();
                foreach (var file in Directory.EnumerateFiles(worldFolder, "w*.w"))
                {
                    var name = Path.GetFileNameWithoutExtension(file);
                    if (name.Length == 15 && int.TryParse(name.Substring(1, 7), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var x)
                        && int.TryParse(name.Substring(8, 7), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var z))
                        worldTiles.Add((x, z));
                }
            }
            catch (Exception error) { OreLog.Write("Plan view: world folder not read: " + error.Message); }
            worldTiles.ExceptWith(ORE.Terrain.TileFileList.WaitingWorlds);
            worldTiles.UnionWith(WorldEdits.Snapshot().Keys);
        }

        (double East, double North) ToWorld(Point p) => (centreE + (p.X - canvas.Width / 2.0) / scale, centreN - (p.Y - canvas.Height / 2.0) / scale);
        PointF ToScreen(double east, double north) => new PointF((float)((east - centreE) * scale + canvas.Width / 2.0), (float)(canvas.Height / 2.0 - (north - centreN) * scale));

        void CentreOnCamera()
        {
            var c = cameraPlace();
            if (c == null) return;
            centreE = c.Value.TileX * 2048.0 + c.Value.X;
            centreN = c.Value.TileZ * 2048.0 + c.Value.Z;
            centred = true;
            canvas.Invalidate();
        }

        int lastSelectionVersion = -1;

        void Tick()
        {
            // A pane that is not in a window yet says Visible too: nothing to do until it is really shown.
            if (!Visible || FindForm() == null) return;
            TakeLines();
            if (OsmTool.Tick()) { OsmTool.StartWanted(selection, LookAt); canvas.Invalidate(); } // EXPERIMENTAL-OSM
            if (!centred) CentreOnCamera();
            if (follow.Checked) CentreOnCamera();
            if (TdbSession.Ready && TdbSession.Version != linesVersion && !linesBusy)
                RebuildLines();
            ReadCover();
            ReadRailways();
            ReadMaps();
            var filesChanged = filesSeen != ORE.Terrain.TileFileList.Changes;
            if (filesChanged) ReadWorldTiles();
            var worldVersion = WorldEdits.Version;
            if (worldVersion != footprintWorldVersion)
            {
                footprintWorldVersion = worldVersion;
                worldTiles.UnionWith(WorldEdits.Snapshot().Keys);
                lock (footprints) footprints.Clear();
            }
            // Drawn again only when something to be seen has changed: a whole large route takes a while.
            var camera = cameraPlace();
            if (!filesChanged && worldVersion == drawnWorldVersion && selection.Version == lastSelectionVersion && Equals(camera, lastCamera) && !CoverToDraw() && drawnJobs == TileJobs.Version && drawnShifts == ORE.TrackDb.TileShiftStore.Version && drawnTags == ORE.Terrain.TileTags.Version && !TileJobs.All.Any(j => j.Running)) return;
            drawnJobs = TileJobs.Version;
            drawnShifts = ORE.TrackDb.TileShiftStore.Version;
            drawnTags = ORE.Terrain.TileTags.Version;
            drawnWorldVersion = worldVersion;
            lastSelectionVersion = selection.Version;
            lastCamera = camera;
            canvas.Invalidate();
        }

        /// <summary>The street map and the topo maps of the window, asked for once the map has stood still for a moment.</summary>
        void ReadMaps()
        {
            if (!showTopo.Checked && !showStreets.Checked || !centred || canvas.Width < 10 || canvas.Height < 10) return;
            var (west, north) = ToWorld(new Point(0, 0));
            var (east, south) = ToWorld(new Point(canvas.Width, canvas.Height));
            var now = ((centreE, centreN), scale);
            var still = now.Equals(topoSeen) && !dragging || follow.Checked;
            topoSeen = now;
            if (showTopo.Checked && topoStrength != OsmOverlay.TopoOpacity) { topoStrength = OsmOverlay.TopoOpacity; canvas.Invalidate(); }
            var news = showStreets.Checked && streets.Tick(west, south, east, north, scale, still);
            if (showTopo.Checked && topo.Tick(west, south, east, north, scale, still) || news) canvas.Invalidate();
        }

        // ------------------------------------------------------------------ OpenRailwayMap (background)

        static readonly Color RailwayColor = Color.FromArgb(0, 140, 130);

        sealed class RailwaySet
        {
            public (int X0, int Y0, int X1, int Y1) Cover;
            public int Zoom;
            public RailwayTracks.Result Result;
            public List<(PointF[] Points, RectangleF Box)> Lines = new List<(PointF[], RectangleF)>();   // metres from the origin below
            public double OriginE, OriginN;
            public long AskAgain;
            /// <summary>The imagery offset and grid origin the lines were placed with.</summary>
            public string Placed;
        }

        volatile RailwaySet railwaysMade;
        RailwaySet railways;
        CancellationTokenSource railwaysWanted;
        ((int, int, int, int) Cover, int Zoom)? railwaysAsked, railwaysSeen;
        string railwaysDrawn;

        /// <summary>Asks for the lines of the part in the window once the map has stood still for a moment. Nothing is asked for ahead.</summary>
        void ReadRailways()
        {
            var made = railwaysMade;
            if (made != null) { railwaysMade = null; railwaysAsked = null; railways = made; canvas.Invalidate(); }
            if (!showRailways.Checked || !centred || canvas.Width < 10 || canvas.Height < 10) return;
            if (RailwayState != railwaysDrawn) canvas.Invalidate();
            var (west, north) = ToWorld(new Point(0, 0));
            var (east, south) = ToWorld(new Point(canvas.Width, canvas.Height));
            ((int X0, int Y0, int X1, int Y1) Cover, int Zoom) want;
            try
            {
                want.Zoom = RailwayTracks.ZoomFor(centreE, centreN, 1 / scale);
                want.Cover = RailwayTracks.Cover(west, south, east, north, want.Zoom);
            }
            catch (Exception) { return; }   // off the edge of the world
            var still = railwaysSeen.HasValue && railwaysSeen.Value.Equals(want) && !dragging;
            railwaysSeen = want;
            if (!still || railwaysAsked.HasValue && railwaysAsked.Value.Equals(want)) return;
            if (railways != null && railways.Placed != ImageryOffset.FileTag) railways = null;
            if (railways != null && railways.Zoom == want.Zoom && Environment.TickCount64 < railways.AskAgain
                && want.Cover.X0 >= railways.Cover.X0 && want.Cover.Y0 >= railways.Cover.Y0 && want.Cover.X1 <= railways.Cover.X1 && want.Cover.Y1 <= railways.Cover.Y1) return;
            // A very large window shows more pictures than are asked for at once: coarser ones do.
            while (want.Zoom > RailwayMap.MinZoom && (want.Cover.X1 - want.Cover.X0 + 1) * (want.Cover.Y1 - want.Cover.Y0 + 1) > 48)
                want.Cover = RailwayTracks.Cover(west, south, east, north, --want.Zoom);
            if (railways != null && railways.Zoom == want.Zoom && railways.Cover.Equals(want.Cover) && Environment.TickCount64 < railways.AskAgain) return;
            railwaysWanted?.Cancel();
            railwaysWanted = new CancellationTokenSource();
            railwaysAsked = railwaysSeen;
            var token = railwaysWanted.Token;
            var before = railways;
            double originE = centreE, originN = centreN;
            Task.Run(async () =>
            {
                var set = new RailwaySet { Cover = want.Cover, Zoom = want.Zoom, OriginE = originE, OriginN = originN, Placed = ImageryOffset.FileTag };
                try { set.Result = await RailwayTracks.LoadAsync(OsmOverlay.CacheRoot(), want.Cover, want.Zoom, token).ConfigureAwait(false); }
                catch (Exception error)
                {
                    if (token.IsCancellationRequested) return;
                    OreLog.Write("Plan view: OpenRailwayMap: " + error.Message);
                    set.Result = new RailwayTracks.Result { Complete = false, Problem = error.Message };
                }
                foreach (var line in set.Result.Lines)
                {
                    var points = line.Points.Select(p => new PointF((float)(p.X - originE), (float)(p.Y - originN))).ToArray();
                    float x0 = points.Min(p => p.X), y0 = points.Min(p => p.Y);
                    set.Lines.Add((points, new RectangleF(x0, y0, points.Max(p => p.X) - x0, points.Max(p => p.Y) - y0)));
                }
                // The lines stay good for the tiles' own time; missing ones are asked for again after a minute.
                set.AskAgain = set.Result.Complete ? long.MaxValue : Environment.TickCount64 + 60000;
                if (!set.Result.Complete && set.Lines.Count == 0 && before != null) { set.Lines = before.Lines; set.OriginE = before.OriginE; set.OriginN = before.OriginN; }
                if (!token.IsCancellationRequested) railwaysMade = set;
            });
        }

        string RailwayState => railwaysAsked.HasValue ? "OpenRailwayMap (loading)" : railways?.Result.Complete == false ? "OpenRailwayMap (no answer)" : "OpenRailwayMap";

        /// <summary>Never wider than the route's track, and no wider than 1 m on the ground once that is more than a point.</summary>
        void DrawRailways(Graphics g, float trackWidth, double west, double south, double east, double north)
        {
            var set = railways;
            if (set == null) return;
            using (var pen = new Pen(RailwayColor, (float)Math.Min(trackWidth, Math.Max(1, scale))))
                foreach (var (points, box) in set.Lines)
                {
                    if (set.OriginE + box.Right < west || set.OriginE + box.Left > east || set.OriginN + box.Bottom < south || set.OriginN + box.Top > north) continue;
                    g.DrawLines(pen, points.Select(p => ToScreen(set.OriginE + p.X, set.OriginN + p.Y)).ToArray());
                }
        }

        // ------------------------------------------------------------------ what the ground shows (background)

        static readonly Color MapColor = Color.FromArgb(250, 236, 188), PlainColor = Color.FromArgb(204, 224, 244);
        readonly TerrainCover cover;
        volatile bool coverBusy;
        bool coverRead;
        /// <summary>TerrainSession.Edits when the tiles in the editor were last looked at.</summary>
        int coverEdits = -1;
        int drawnCover;
        DateTime coverDrawn;

        /// <summary>The tile files once, after the track; tiles in the editor again after each change, undo and save.</summary>
        void ReadCover()
        {
            var edits = TerrainSession.Edits;
            if (coverBusy || edits == coverEdits || !TdbSession.Ready) return;
            coverBusy = true;
            coverEdits = edits;
            var all = !coverRead;
            coverRead = true;
            Task.Run(() =>
            {
                try
                {
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    if (all) cover.ReadAll(OnlineFiles.IsOnlineOnly);
                    if (all) DebugLog.Write("plan", "terrain tiles read in " + watch.ElapsedMilliseconds + " ms");
                    var store = TerrainSession.Store;
                    if (store != null) cover.TakeLoaded(store.LoadedTiles, TerrainSession.Lock);
                }
                catch (Exception error) { OreLog.Write("Plan view: terrain tiles not read: " + error.Message); }
                finally { coverBusy = false; }
            });
        }

        /// <summary>New tiles to show; at most once a second while the files are being read.</summary>
        bool CoverToDraw()
        {
            if (cover.Version == drawnCover || coverBusy && (DateTime.UtcNow - coverDrawn).TotalSeconds < 1) return false;
            drawnCover = cover.Version;
            coverDrawn = DateTime.UtcNow;
            return true;
        }

        int drawnWorldVersion = -1;
        (int, int, float, float, float)? lastCamera;
        Bitmap picture;

        /// <summary>Through a picture in memory: drawing thousands of lines straight to a window's buffer is several times slower.</summary>
        void PaintMap(Graphics screen)
        {
            if (canvas.Width < 1 || canvas.Height < 1) return;
            if (picture == null || picture.Width != canvas.Width || picture.Height != canvas.Height)
            {
                picture?.Dispose();
                picture = new Bitmap(canvas.Width, canvas.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            }
            using (var g = Graphics.FromImage(picture))
            {
                g.Clear(canvas.BackColor);
                Draw(g);
            }
            screen.DrawImageUnscaled(picture, 0, 0);
        }

        // ------------------------------------------------------------------ track lines (background)

        void RebuildLines()
        {
            linesBusy = true;
            var made = new LineSet { Version = TdbSession.Version };
            Task.Run(() =>
            {
                try
                {
                    lock (TdbSession.Lock)
                    {
                        made.Version = TdbSession.Version;
                        var hidden = TdbSession.PendingExcludeKeys();
                        var catalog = TdbSession.Catalog;
                        made.Graph = new PathGraph(TdbSession.Tdb, catalog);
                        AddModel(made.Lines, made.Junctions, made.Items, catalog, TdbSession.Tdb, hidden, 0);
                        AddModel(made.Lines, made.Junctions, null, catalog, TdbSession.Rdb, hidden, 1);
                        List<PieceLayout> pending = null;
                        try { pending = TdbSession.PendingIncludeLayouts(); } catch (Exception) { }
                        if (pending != null)
                            foreach (var layout in pending)
                                foreach (var segment in layout.Segments)
                                    AddSection(made.Lines, segment.Start, segment.Geom, 2);
                    }
                }
                catch (Exception error)
                {
                    OreLog.Write("Plan view: track lines not drawn: " + error.Message);
                }
                // Not BeginInvoke: that fails when the pane has no window at this moment (closed, docked elsewhere).
                linesMade = made;
            });
        }

        /// <summary>Show the lines the background work has made (window thread).</summary>
        void TakeLines()
        {
            var made = linesMade;
            if (made == null) return;
            linesMade = null;
            lines = made.Lines; junctions = made.Junctions; items = made.Items;
            linesVersion = made.Version;
            linesBusy = false;
            PathTool.SetGraph(made.Graph);
            canvas.Invalidate();
            DebugLog.Write("plan", lines.Count + " track lines, " + junctions.Count + " junctions, " + items.Count + " items");
        }

        static void AddModel(List<Line> lines, List<PointF> junctions, List<PointF> items, TsectionCatalog catalog, TdbModel model, HashSet<PieceKey> hidden, int kind)
        {
            if (model == null || catalog == null) return;
            foreach (var node in model.AllNodes)
            {
                if (node.Kind != TdbNodeKind.Vector)
                {
                    if (node.Kind == TdbNodeKind.Junction && !hidden.Contains(node.Piece))
                        junctions.Add(new PointF(node.Pose.TileX * 2048f + node.Pose.P.X, node.Pose.TileZ * 2048f + node.Pose.P.Z));
                    continue;
                }
                foreach (var section in node.Sections)
                {
                    if (hidden.Contains(section.Piece)) continue;
                    try { AddSection(lines, section.Start, catalog.Section(section.SectionIndex), kind); }
                    catch (Exception) { }
                }
            }
            if (items == null) return;
            foreach (var item in model.Items)
            {
                var data = item?.Block("TrItemRData");
                if (data == null) continue;
                var v = data.Values.Select(x => x.Raw).ToList();
                if (v.Count >= 5 && float.TryParse(v[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                    && float.TryParse(v[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var z)
                    && int.TryParse(v[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var tx)
                    && int.TryParse(v[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var tz))
                    items.Add(new PointF(tx * 2048f + x, tz * 2048f + z));
            }
        }

        static void AddSection(List<Line> lines, TrackPose start, SectionGeom geom, int kind)
        {
            if (geom == null) return;
            var steps = geom.IsCurve ? Math.Max(1, (int)Math.Ceiling(Math.Abs(geom.AngleDegrees) / 3.0)) : 1;
            var points = new PointF[steps + 1];
            points[0] = new PointF(start.TileX * 2048f + start.P.X, start.TileZ * 2048f + start.P.Z);
            for (var i = 1; i <= steps; i++)
            {
                var pose = TrackGeometry.Advance(start, geom, geom.Length * i / steps);
                points[i] = new PointF(pose.TileX * 2048f + pose.P.X, pose.TileZ * 2048f + pose.P.Z);
            }
            lines.Add(new Line { Points = points, Kind = kind });
        }

        // ------------------------------------------------------------------ object footprints (background, per tile)

        List<Footprint> TileFootprints(int tileX, int tileZ)
        {
            lock (footprints)
            {
                if (footprints.TryGetValue((tileX, tileZ), out var list)) return list;
                if (!footprintsLoading.Add((tileX, tileZ))) return null;
            }
            Task.Run(() =>
            {
                var list = new List<Footprint>();
                try
                {
                    foreach (var obj in selection.ObjectsInTile(tileX, tileZ))
                        list.Add(MakeFootprint(obj));
                }
                catch (Exception error) { OreLog.Write("Plan view: objects of tile " + tileX + " " + tileZ + " not read: " + error.Message); }
                lock (footprints)
                {
                    footprints[(tileX, tileZ)] = list;
                    footprintsLoading.Remove((tileX, tileZ));
                }
                try { BeginInvoke((Action)(() => canvas.Invalidate())); } catch (Exception) { }
            });
            return null;
        }

        static Footprint MakeFootprint(EditorObject obj)
        {
            var baseE = obj.TileX * 2048f; var baseN = obj.TileZ * 2048f;
            var m = obj.XnaMatrix;
            var kind = obj.Source is Orts.Formats.Msts.SignalObj ? 2 : (obj.Source is Orts.Formats.Msts.TrackObj || obj.Source is Orts.Formats.Msts.DyntrackObj) ? 1 : 0;
            var min = obj.BoxReady ? obj.Box.Min : new XVector3(-2, 0, -2);
            var max = obj.BoxReady ? obj.Box.Max : new XVector3(2, 0, 2);
            if (max.X - min.X < 0.5f) { min.X -= 1; max.X += 1; }
            if (max.Z - min.Z < 0.5f) { min.Z -= 1; max.Z += 1; }
            var local = new[] { new XVector3(min.X, 0, min.Z), new XVector3(max.X, 0, min.Z), new XVector3(max.X, 0, max.Z), new XVector3(min.X, 0, max.Z) };
            // XNA tile coordinates: Z points south, so north = -Z.
            var corners = local.Select(p => { var w = XVector3.Transform(p, m); return new PointF(baseE + w.X, baseN - w.Z); }).ToArray();
            return new Footprint { Object = obj, Corners = corners, Centre = new PointF(baseE + m.Translation.X, baseN - m.Translation.Z), Kind = kind };
        }

        /// <summary>EXPERIMENTAL-OSM: a click on a line of the map shows what can be made of it. False when no line is there, or a track piece is over it.</summary>
        bool OfferMapLine(Point p)
        {
            var (east, north) = ToWorld(p);
            var reach = Math.Max(3, Math.Min(150, 6 / scale));
            var under = showObjects.Checked ? ObjectAt(p) : null;
            if (under != null && under.Kind == 1 || OnTrack(east, north, 4 / scale)) return false;
            var menu = OsmTool.Offer(selection, new ORE.Osm.MapPoint(east, north), reach, showRailways.Checked && OnRailway(east, north, reach), LookAt, canvas.Invalidate,
                under == null ? null : string.IsNullOrEmpty(under.Object.ShapePath) ? "the object here" : Path.GetFileName(under.Object.ShapePath), () => SelectAt(p));
            menu?.Show(canvas, p);
            return menu != null;
        }

        /// <summary>True on the route's own track, also before its save.</summary>
        bool OnTrack(double east, double north, double reach)
        {
            var at = new ORE.Osm.MapPoint(east, north);
            foreach (var line in lines)
            {
                if (line.Kind == 1) continue;
                var points = line.Points;
                for (var i = 0; i + 1 < points.Length; i++)
                    if (ORE.Osm.OsmTracks.Off(at, new ORE.Osm.MapPoint(points[i].X, points[i].Y), new ORE.Osm.MapPoint(points[i + 1].X, points[i + 1].Y), out _) < reach) return true;
            }
            return false;
        }

        /// <summary>True on a line of OpenRailwayMap.</summary>
        bool OnRailway(double east, double north, double reach)
        {
            var set = railways;
            if (set == null) return false;
            double e = east - set.OriginE, n = north - set.OriginN;
            var at = new ORE.Osm.MapPoint(e, n);
            foreach (var (points, box) in set.Lines)
            {
                if (box.Right < e - reach || box.Left > e + reach || box.Bottom < n - reach || box.Top > n + reach) continue;
                for (var i = 0; i + 1 < points.Length; i++)
                    if (ORE.Osm.OsmTracks.Off(at, new ORE.Osm.MapPoint(points[i].X, points[i].Y), new ORE.Osm.MapPoint(points[i + 1].X, points[i + 1].Y), out _) < reach) return true;
            }
            return false;
        }

        void SelectAt(Point p)
        {
            if (!showObjects.Checked) return;
            selection.SelectOnly(ObjectAt(p)?.Object);
            canvas.Invalidate();
        }

        /// <summary>The object a click selects.</summary>
        Footprint ObjectAt(Point p)
        {
            var (east, north) = ToWorld(p);
            var best = (Footprint)null; var bestD = 12 / scale;
            foreach (var fp in VisibleFootprints())
            {
                if (Inside(fp.Corners, (float)east, (float)north)) { best = fp; break; }
                var d = Math.Sqrt((fp.Centre.X - east) * (fp.Centre.X - east) + (fp.Centre.Y - north) * (fp.Centre.Y - north));
                if (d < bestD) { bestD = d; best = fp; }
            }
            return best;
        }

        static bool Inside(PointF[] poly, float x, float y)
        {
            var inside = false;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
                if ((poly[i].Y > y) != (poly[j].Y > y) && x < (poly[j].X - poly[i].X) * (y - poly[i].Y) / (poly[j].Y - poly[i].Y) + poly[i].X)
                    inside = !inside;
            return inside;
        }

        IEnumerable<Footprint> VisibleFootprints()
        {
            if (scale < 0.05) yield break;   // too far out: footprints would be specks
            var (west, north) = ToWorld(new Point(0, 0));
            var (east, south) = ToWorld(new Point(canvas.Width, canvas.Height));
            for (var tx = (int)Math.Floor((west + 1024) / 2048); tx <= (int)Math.Floor((east + 1024) / 2048); tx++)
                for (var tz = (int)Math.Floor((south + 1024) / 2048); tz <= (int)Math.Floor((north + 1024) / 2048); tz++)
                {
                    if (!worldTiles.Contains((tx, tz))) continue;
                    var list = TileFootprints(tx, tz);
                    if (list == null) continue;
                    foreach (var fp in list)
                        if (!fp.Object.Deleted) yield return fp;
                }
        }

        // ------------------------------------------------------------------ drawing

        void Draw(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var (west, north) = ToWorld(new Point(0, 0));
            var (east, south) = ToWorld(new Point(canvas.Width, canvas.Height));

            // Tile grid; tiles with a .w file shaded, tiles with terrain in the color of their ground (paler without a .w file).
            Color Paler(Color c) => Color.FromArgb((c.R + canvas.BackColor.R) / 2, (c.G + canvas.BackColor.G) / 2, (c.B + canvas.BackColor.B) / 2);
            using (var map = new SolidBrush(MapColor))
            using (var plain = new SolidBrush(PlainColor))
            using (var mapOnly = new SolidBrush(Paler(MapColor)))
            using (var plainOnly = new SolidBrush(Paler(PlainColor)))
            using (var shade = new SolidBrush(Color.FromArgb(222, 226, 210)))
            using (var gridPen = new Pen(Color.FromArgb(190, 190, 180)))
            using (var labelBrush = new SolidBrush(Color.FromArgb(150, 150, 140)))
            using (var labelFont = new Font("Segoe UI", 7f))
            {
                var tx0 = (int)Math.Floor((west + 1024) / 2048); var tx1 = (int)Math.Floor((east + 1024) / 2048);
                var tz0 = (int)Math.Floor((south + 1024) / 2048); var tz1 = (int)Math.Floor((north + 1024) / 2048);
                if ((tx1 - tx0) * (tz1 - tz0) < 20000)
                    for (var tx = tx0; tx <= tx1; tx++)
                        for (var tz = tz0; tz <= tz1; tz++)
                        {
                            var a = ToScreen(tx * 2048.0 - 1024, tz * 2048.0 + 1024);
                            var b = ToScreen(tx * 2048.0 + 1024, tz * 2048.0 - 1024);
                            var r = RectangleF.FromLTRB(a.X, a.Y, b.X, b.Y);
                            var world = worldTiles.Contains((tx, tz));
                            var ground = cover.Of(tx, tz);
                            if (ground == GroundCover.Map) g.FillRectangle(world ? map : mapOnly, r);
                            else if (ground == GroundCover.Plain) g.FillRectangle(world ? plain : plainOnly, r);
                            else if (world) g.FillRectangle(shade, r);
                            if (r.Width > 6) g.DrawRectangle(gridPen, r.X, r.Y, r.Width, r.Height);
                            if (r.Width > 90) g.DrawString(tx + " " + tz, labelFont, labelBrush, r.X + 2, r.Y + 2);
                            // C5: objects per tile, once its footprints are read.
                            List<Footprint> there = null;
                            if (r.Width > 90) lock (footprints) footprints.TryGetValue((tx, tz), out there);
                            if (there != null)
                            {
                                var n = there.Count(f => !f.Object.Deleted && !f.Object.IsSound);
                                g.DrawString(n + " objects", labelFont, n > RouteScan.TileLimit ? Brushes.Red : (Brush)labelBrush, r.X + 2, r.Y + 13);
                            }
                        }
            }

            if (showStreets.Checked) streets.Draw(g, ToScreen, scale, canvas.Size);
            if (showTopo.Checked) topo.Draw(g, ToScreen, scale, canvas.Size);
            OsmTool.Draw(g, ToScreen, scale, west, south, east, north, true); // EXPERIMENTAL-OSM
            DrawTags(g);
            DrawTileJobs(g);
            DrawMarked(g);
            DrawTileNotes(g, west, south, east, north);

            // Object footprints, selected ones highlighted.
            HashSet<EditorObject> selected;
            lock (selection.Lock) selected = new HashSet<EditorObject>(selection.Selected);
            if (showObjects.Checked)
                using (var other = new Pen(Color.FromArgb(150, 120, 90)))
                using (var track = new Pen(Color.FromArgb(130, 130, 130)))
                using (var signal = new Pen(Color.FromArgb(200, 40, 40)))
                using (var sel = new Pen(Color.FromArgb(0, 120, 255), 2.5f))
                    foreach (var fp in VisibleFootprints())
                    {
                        var pts = fp.Corners.Select(c => ToScreen(c.X, c.Y)).ToArray();
                        g.DrawPolygon(selected.Contains(fp.Object) ? sel : fp.Kind == 2 ? signal : fp.Kind == 1 ? track : other, pts);
                    }

            // Track and roads.
            if (scale < 0.02) g.SmoothingMode = SmoothingMode.None;
            var lineWidth = (float)Math.Max(1.2, Math.Min(4, 1.435 * scale));
            if (showRailways.Checked) DrawRailways(g, lineWidth, west, south, east, north);
            OsmTool.Draw(g, ToScreen, scale, west, south, east, north, false); // EXPERIMENTAL-OSM
            using (var trackPen = new Pen(Color.FromArgb(210, 160, 0), lineWidth))
            using (var roadPen = new Pen(Color.FromArgb(40, 110, 255), lineWidth))
            using (var pendingPen = new Pen(Color.FromArgb(255, 120, 0), lineWidth + 1))
                foreach (var line in lines)
                {
                    var pts = line.Points;
                    var inView = false;
                    foreach (var p in pts)
                        if (p.X >= west - 100 && p.X <= east + 100 && p.Y >= south - 100 && p.Y <= north + 100) { inView = true; break; }
                    if (!inView) continue;
                    g.DrawLines(line.Kind == 2 ? pendingPen : line.Kind == 1 ? roadPen : trackPen, pts.Select(p => ToScreen(p.X, p.Y)).ToArray());
                }
            using (var junctionBrush = new SolidBrush(Color.FromArgb(220, 30, 30)))
                foreach (var j in junctions)
                {
                    if (j.X < west || j.X > east || j.Y < south || j.Y > north) continue;
                    var p = ToScreen(j.X, j.Y);
                    g.FillEllipse(junctionBrush, p.X - 3, p.Y - 3, 6, 6);
                }
            if (showItems.Checked && scale > 0.05)
                using (var itemBrush = new SolidBrush(Color.FromArgb(120, 0, 160)))
                    foreach (var i in items)
                    {
                        if (i.X < west || i.X > east || i.Y < south || i.Y > north) continue;
                        var p = ToScreen(i.X, i.Y);
                        g.FillRectangle(itemBrush, p.X - 2, p.Y - 2, 4, 4);
                    }

            g.SmoothingMode = SmoothingMode.AntiAlias;
            PathTool.Draw(g, west, south, east, north);

            // Camera arrow.
            var c = cameraPlace();
            if (c != null)
            {
                var p = ToScreen(c.Value.TileX * 2048.0 + c.Value.X, c.Value.TileZ * 2048.0 + c.Value.Z);
                var h = c.Value.Heading * Math.PI / 180;
                PointF At(double angle, float r) => new PointF(p.X + (float)(Math.Sin(h + angle) * r), p.Y - (float)(Math.Cos(h + angle) * r));
                var arrow = new[] { At(0, 14), At(2.5, 9), At(Math.PI, 3), At(-2.5, 9) };
                using (var camBrush = new SolidBrush(Color.FromArgb(220, 0, 160, 60)))
                using (var camPen = new Pen(Color.Black))
                {
                    g.FillPolygon(camBrush, arrow);
                    g.DrawPolygon(camPen, arrow);
                }
            }
            using (var hint = new Font("Segoe UI", 7.5f))
            using (var pale = new SolidBrush(Color.FromArgb(215, canvas.BackColor)))
            {
                if (showTopo.Checked || showStreets.Checked) g.FillRectangle(pale, 0, canvas.Height - 17, canvas.Width, 17);
                g.DrawString("N \u2191   drag pan, wheel zoom, click select, right-click tile menu, double-click move camera, Ctrl + click / Shift + box select tiles", hint, Brushes.DimGray, 4, canvas.Height - 16);
            }
            if (showRailways.Checked || showStreets.Checked || showTopo.Checked || OsmTool.File != null) // EXPERIMENTAL-OSM
                using (var credit = new Font("Segoe UI", 7.5f))
                {
                    var text = showRailways.Checked ? RailwayMap.Credit + ", " + RailwayMap.OsmCredit : showStreets.Checked ? RailwayMap.OsmCredit : OsmTool.File != null ? OsmTool.Credit : null;
                    if (showTopo.Checked) text = TopoMaps.Credit + (text == null ? "" : "; " + text);
                    var size = g.MeasureString(text, credit);
                    var x = Math.Max(4, canvas.Width - size.Width - 4);
                    using (var back = new SolidBrush(Color.FromArgb(190, canvas.BackColor))) g.FillRectangle(back, x, canvas.Height - 31, size.Width, 14);
                    g.DrawString(text, credit, Brushes.DimGray, x, canvas.Height - 31);
                }
            if (showRailways.Checked) railwaysDrawn = RailwayState;
            var left = TileJobs.Count;
            var shifts = ORE.TrackDb.TileShiftStore.Tiles.Count;
            if (cover.Any || showRailways.Checked || showStreets.Checked || showTopo.Checked || left > 0 || shifts > 0 || ORE.Terrain.TileTags.Any || OsmTool.File != null)
                using (var legend = new Font("Segoe UI", 7.5f))
                using (var edge = new Pen(Color.FromArgb(150, 150, 140)))
                {
                    var y = 4f;
                    var rows = new List<(Color, string)>();
                    if (cover.Any) { rows.Add((MapColor, "Map textures and heights")); rows.Add((PlainColor, "Terrain, no map textures")); }
                    if (showRailways.Checked) rows.Add((RailwayColor, railwaysDrawn));
                    if (showStreets.Checked) rows.Add((Color.FromArgb(242, 239, 233), streets.State));
                    if (showTopo.Checked) rows.Add((Color.FromArgb(170, 110, 60), topo.State));
                    rows.AddRange(OsmTool.Legend); // EXPERIMENTAL-OSM
                    foreach (var (tiles, color, text) in new[] { (ORE.Terrain.TileTags.Far, FarColor, "Too far from track"), (ORE.Terrain.TileTags.NoTerrain, NoTerrainColor, "Near track, no terrain, not in the quadtree"), (ORE.Terrain.TileTags.NotListed, NotListedColor, "Near track, not in the quadtree") })
                        if (tiles.Count > 0) rows.Add((color, text + " (" + tiles.Count + ")"));
                    if (left > 0) rows.Add((JobColor(new TileJob()), left + (left == 1 ? " tile job" : " tile jobs")));
                    // Over a map the words need a ground of their own.
                    if (showTopo.Checked || showStreets.Checked)
                        using (var pale = new SolidBrush(Color.FromArgb(215, canvas.BackColor)))
                        {
                            var texts = rows.Select(q => q.Item2).ToList();
                            if (cover.AnyPictures && 2048 * scale >= YearWidth) texts.Add("Year: date of the map texture file");
                            if (shifts > 0) texts.Add("Shifted, not finished");
                            var wide = texts.Max(t => g.MeasureString(t, legend).Width) + 28;
                            g.FillRectangle(pale, canvas.Width - wide, 0, wide, texts.Count * 15 + 8);
                        }
                    foreach (var (color, text) in rows)
                    {
                        var size = g.MeasureString(text, legend);
                        var x = canvas.Width - size.Width - 22;
                        using (var brush = new SolidBrush(color)) g.FillRectangle(brush, x, y + 1, 12, 10);
                        g.DrawRectangle(edge, x, y + 1, 12, 10);
                        g.DrawString(text, legend, Brushes.DimGray, x + 15, y - 1);
                        y += 15;
                    }
                    if (cover.AnyPictures && 2048 * scale >= YearWidth)
                    {
                        const string year = "Year: date of the map texture file";
                        g.DrawString(year, legend, Brushes.DimGray, canvas.Width - g.MeasureString(year, legend).Width - 7, y - 1);
                        y += 15;
                    }
                    if (shifts > 0)
                    {
                        const string moved = "Shifted, not finished";
                        var x = canvas.Width - g.MeasureString(moved, legend).Width - 22;
                        DrawShiftIcon(g, x, y, 13);
                        g.DrawString(moved, legend, Brushes.DimGray, x + 15, y - 1);
                    }
                }
        }
    }
}
