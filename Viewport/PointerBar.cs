// ORE - Other Route Editor
// File: Viewport/PointerBar.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-27 17:55 UTC  Created. User: the tile, the pointer's x and z, latitude and longitude, and the altitude under the pointer on
//                         a status bar along the bottom of the window. Also for the pointer in the plan view. View > Status bar.
//   2026-12-27 18:53 UTC  No latitude and longitude for a place outside the world map.
//   2026-12-28 16:08 UTC  User: compass heading of the camera beside the altitude.

using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using ORE.Terrain;
using Orts.Viewer3D;

namespace ORE
{
    /// <summary>The status bar. All calls on the UI (render) thread.</summary>
    public sealed class PointerBar : IDisposable
    {
        readonly Viewer Viewer;
        readonly StatusStrip Strip;
        readonly ToolStripStatusLabel Tile, Place, Degrees, Altitude, Heading;
        readonly Stopwatch Clock = Stopwatch.StartNew();
        double NextLook;

        public PointerBar(Form gameForm, Viewer viewer)
        {
            Viewer = viewer;
            // A tool strip never takes the keyboard focus, so the 3D view keeps its keys.
            Strip = new StatusStrip { Name = "OrePointerBar", Dock = DockStyle.Bottom, SizingGrip = false, ShowItemToolTips = true };
            // Fixed widths: the values change all the time and must not push each other about.
            ToolStripStatusLabel Add(string widest, string tip)
            {
                var label = new ToolStripStatusLabel("") { AutoSize = false, TextAlign = ContentAlignment.MiddleLeft, ToolTipText = tip, BorderSides = ToolStripStatusLabelBorderSides.Right };
                label.Size = new Size(TextRenderer.MeasureText(widest, Strip.Font).Width + 14, label.Height);
                Strip.Items.Add(label);
                return label;
            }
            Tile = Add("Tile -99999 99999", "Tile under the pointer (3D view or plan view)");
            Place = Add("X -1024.00  Z -1024.00", "The pointer's place in that tile: metres east (X) and north (Z) of its middle");
            Degrees = Add("Lat -89.999999  Lon -179.999999", "Latitude and longitude under the pointer");
            Altitude = Add("Altitude -99999.9 ft", "Height of the ground under the pointer");
            Heading = Add("Heading 359.9\u00b0 NW", "Compass heading of the 3D camera: degrees clockwise from north");
            gameForm.Controls.Add(Strip);
            EditorLayout.KeepViewLast();
        }

        public bool Visible { get => Strip.Visible; set => Strip.Visible = value; }

        /// <summary>Every frame; looks ten times a second. Away from the maps the last place stays.</summary>
        public void Update()
        {
            if (Strip.IsDisposed || !Strip.Visible || Clock.Elapsed.TotalSeconds < NextLook) return;
            NextLook = Clock.Elapsed.TotalSeconds + 0.1;
            ShowHeading();
            if (PlanView.PointerPlace is (double east, double north))
            {
                int x = (int)Math.Floor((east + 1024) / 2048), z = (int)Math.Floor((north + 1024) / 2048);
                Show(x, z, east - x * 2048.0, north - z * 2048.0, Ground(x, z, east, north));
                return;
            }
            var screen = Control.MousePosition;
            var view = EditorLayout.ViewPointFromScreen(screen);
            var selection = Viewer.EditorSelection;
            if (selection == null || !EditorLayout.InView(view.X, view.Y) || view.Y < ObjectSelection.TopMarginPixels || !EditorLayout.IsViewAt(screen)) return;
            try
            {
                if (selection.GroundAtScreen(view.X, view.Y) is ORTS.Common.WorldLocation g) Show(g.TileX, g.TileZ, g.Location.X, g.Location.Z, g.Location.Y);
            }
            catch (Exception error) { if (DebugLog.On) DebugLog.Write("status bar", error.Message); }
        }

        /// <summary>Where the camera looks, wherever the pointer is.</summary>
        void ShowHeading()
        {
            var camera = Viewer.EditorCamera;
            if (camera == null) return;
            Set(Heading, HeadingText(camera.HeadingDegrees));
        }

        internal static string HeadingText(float degrees)
        {
            var shown = Math.Round(degrees, 1);
            shown = (shown % 360 + 360) % 360;   // 359.96 is north, not 360.0
            return "Heading " + shown.ToString("F1", CultureInfo.InvariantCulture) + "\u00b0 " + PositionWindow.CompassPoint((float)shown);
        }

        void Show(int tileX, int tileZ, double x, double z, float? altitude)
        {
            var inv = CultureInfo.InvariantCulture;
            Set(Tile, "Tile " + tileX.ToString(inv) + " " + tileZ.ToString(inv));
            Set(Place, "X " + x.ToString("F2", inv) + "  Z " + z.ToString("F2", inv));
            var at = ORE.Geo.MstsGeo.ToLatLon(tileX, tileZ, x, z);
            Set(Degrees, ORE.Geo.MstsGeo.OnMap(tileX, tileZ, x, z) ? "Lat " + at.Lat.ToString("F6", inv) + "  Lon " + at.Lon.ToString("F6", inv) : "Lat -  Lon -");
            Set(Altitude, "Altitude " + (altitude.HasValue ? Units.Length(altitude.Value, 1) : "-"));
        }

        static void Set(ToolStripStatusLabel label, string text) { if (label.Text != text) label.Text = text; }

        // ------------------------------------------------------------------ ground under the pointer in the plan view

        /// <summary>The last tile looked at in the plan view, read apart from the editor's tiles so that those don't pile up.</summary>
        volatile Tuple<int, int, MstsTerrainStore> Read;
        volatile bool Reading;

        float? Ground(int x, int z, double east, double north)
        {
            var store = TerrainSession.Store;
            if (store == null) return null;
            if (store.LoadedTiles.Any(t => t.TileX == x && t.TileZ == z))
                lock (TerrainSession.Lock) return store.Elevation(east, north);
            if (TileFileList.IsRemoved(x, z)) return null;
            var read = Read;
            if (read != null && read.Item1 == x && read.Item2 == z) return read.Item3?.Elevation(east, north);
            if (Reading) return null;
            Reading = true;
            var route = TerrainSession.RoutePath;
            Task.Run(() =>
            {
                MstsTerrainStore made = null;
                try
                {
                    // Files that are only online are not fetched for this.
                    if (TileFiles.Terrain(route, x, z).All(f => !OnlineFiles.IsOnlineOnly(new System.IO.FileInfo(f))))
                    {
                        made = new MstsTerrainStore(route);
                        if (made.Tile(x, z) == null) made = null;
                    }
                }
                catch (Exception) { made = null; }   // a broken tile has no height to show
                Read = Tuple.Create(x, z, made);
                Reading = false;
            });
            return null;
        }

        public void Dispose() => Strip.Dispose();
    }
}
