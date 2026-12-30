// ORE - Other Route Editor
// File: Viewport/ToolTabs.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-22 17:52 UTC  Created (user, 12-22: Object Placement, Terrain, Height and Map in one tabbed window).
//                         One pane with four pages: Objects (PlacementPanel), Terrain (TerrainPanel), Height
//                         (ImportHeightsPanel) and Map (MapImageryPanel). The last two are made when first shown. Terrain
//                         mode follows the Terrain page: on when it is shown, off when another page is chosen or the
//                         pane is closed.
//   2026-12-23 17:05 UTC  User: showing the Terrain page no longer turns terrain mode on; B or its button does.
//   2026-12-23 22:56 UTC  SettingsChanged: changed settings reach the Height and Map pages.
//   2026-12-25 22:01 UTC  ReloadMapServices: map services imported on the Settings page.
//   2026-12-27 04:37 UTC  HeightChoice, ImageryChoice and Working for the tile jobs of the plan view.
//   2026-12-27 20:12 UTC  FollowTile: the choice Tile under the pointer names the tile.
//   2026-12-30 18:43 UTC  User: no offer of the download program with a Map tab download running. MapTilesLeft, MapToQueue.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace ORE
{
    public enum ToolPage { Objects, Terrain, Height, Map }

    public sealed class ToolTabs : UserControl
    {
        readonly TabControl tabs;
        readonly Func<Control>[] makers;
        readonly TabPage[] pages;
        ToolPage shown = ToolPage.Objects;
        bool open;

        /// <summary>objects and terrain are ready-made (terrain may be null); height and map are made when first shown.</summary>
        public ToolTabs(Control objects, Control terrain, Func<Control> height, Func<Control> map)
        {
            Dock = DockStyle.Fill;
            Font = new Font("Segoe UI", 9f);
            tabs = new TabControl { Dock = DockStyle.Fill };
            makers = new[] { () => objects, () => terrain, height, map };
            pages = new[] { "Objects", "Terrain", "Height", "Map" }.Select(t => new TabPage(t) { Padding = Padding.Empty }).ToArray();
            tabs.TabPages.AddRange(pages);
            Fill(ToolPage.Objects);
            tabs.SelectedIndexChanged += (s, e) => PageShown();
            Controls.Add(tabs);
        }

        public ToolPage Page
        {
            get => (ToolPage)Math.Max(0, tabs.SelectedIndex);
            set
            {
                if (Page != value) tabs.SelectedIndex = (int)value;
            }
        }

        void Fill(ToolPage page)
        {
            var target = pages[(int)page];
            if (target.Controls.Count > 0) return;
            Control content;
            try
            {
                content = makers[(int)page]();
            }
            catch (Exception error)
            {
                OreLog.Write("Tool pane, " + page + ": " + error);
                content = null;
            }
            content ??= new Label { Text = page + " tools are not available (see the log).", AutoSize = false, TextAlign = ContentAlignment.MiddleCenter };
            content.Dock = DockStyle.Fill;
            target.Controls.Add(content);
        }

        void PageShown()
        {
            var page = Page;
            Fill(page);
            if (page == shown) return;
            var before = shown;
            shown = page;
            if (!open) return;
            // The brush is only turned on by B or the button on the page (user, 12-23), never by looking at the page.
            if (before == ToolPage.Terrain) SetTerrainMode(false);
        }

        /// <summary>The pane was opened or closed (DockHost.VisibleChanged).</summary>
        public void PaneShown(bool visible)
        {
            open = visible;
            if (!visible && Page == ToolPage.Terrain) SetTerrainMode(false);
            if (!visible) pages[(int)ToolPage.Height].Controls.OfType<ImportHeightsPanel>().FirstOrDefault()?.DropPreview();
        }

        /// <summary>Settings were changed: the Height and Map pages take over the changed starting values.</summary>
        public void SettingsChanged(ICollection<string> changed)
        {
            pages[(int)ToolPage.Height].Controls.OfType<ImportHeightsPanel>().FirstOrDefault()?.SettingsChanged(changed);
            pages[(int)ToolPage.Map].Controls.OfType<MapImageryPanel>().FirstOrDefault()?.SettingsChanged(changed);
        }

        T PageOf<T>(ToolPage page) where T : Control
        {
            Fill(page);
            return pages[(int)page].Controls.OfType<T>().FirstOrDefault();
        }

        /// <summary>What the Height and Map pages are set to (they are made when they were not shown yet).</summary>
        public HeightChoice HeightChoice() => PageOf<ImportHeightsPanel>(ToolPage.Height)?.Choice();
        public ImageryChoice ImageryChoice() => PageOf<MapImageryPanel>(ToolPage.Map)?.Choice();

        MapImageryPanel MapPanel => pages[(int)ToolPage.Map].Controls.OfType<MapImageryPanel>().FirstOrDefault();
        /// <summary>Tiles a running Map tab download still has to do.</summary>
        public int MapTilesLeft => MapPanel?.TilesLeft ?? 0;
        /// <summary>Ends the Map tab download and puts its other tiles in the queue.</summary>
        public void MapToQueue() => MapPanel?.ToQueue();

        /// <summary>One of the two is downloading or importing.</summary>
        public bool Working => pages[(int)ToolPage.Height].Controls.OfType<ImportHeightsPanel>().Any(p => p.Working) || pages[(int)ToolPage.Map].Controls.OfType<MapImageryPanel>().Any(p => p.Working);

        /// <summary>The list of map services was changed on the Settings page.</summary>
        public void ReloadMapServices() => pages[(int)ToolPage.Map].Controls.OfType<MapImageryPanel>().FirstOrDefault()?.ReloadServices();

        static void SetTerrainMode(bool on)
        {
            if (TerrainSession.Active == on) return;
            TerrainSession.Active = on;
            TerrainSession.NotifyChanged();
        }

        const int WideFrom = 680;       // two group boxes side by side from this width
        const int NarrowWidth = 470;    // the widest row of one group box; less than this scrolls sideways
        const int ReportHeight = 180;

        /// <summary>The choice "Tile under the pointer" of a page shows which tile that is now, so it can be seen before Start.</summary>
        public static void FollowTile(RadioButton choice, Func<(int X, int Z)> here)
        {
            var text = choice.Text;
            var timer = new Timer { Interval = 250, Enabled = true };
            timer.Tick += (s, e) =>
            {
                if (!choice.Visible) return;
                string now;
                try { var (x, z) = here(); now = text + ": " + x + " " + z; }
                catch (Exception) { now = text; }   // the route is just closing
                if (choice.Text != now) choice.Text = now;
            };
            choice.Disposed += (s, e) => timer.Dispose();
        }

        /// <summary>Lay a page out for its width: the two group boxes of "top" side by side (the first taking firstPercent) or
        /// one under the other, and a scroll bar once the report would get smaller than ReportHeight.</summary>
        public static void FitToWidth(UserControl page, TableLayoutPanel top, int firstPercent, Control report)
        {
            var second = top.GetControlFromPosition(1, 0);
            var narrow = false;
            void Arrange()
            {
                if (page.ClientSize.Width <= 0) return;
                var want = page.ClientSize.Width < WideFrom;
                if (want != narrow)
                {
                    narrow = want;
                    top.SuspendLayout();
                    top.RowCount = narrow ? 2 : 1;
                    top.SetCellPosition(second, narrow ? new TableLayoutPanelCellPosition(0, 1) : new TableLayoutPanelCellPosition(1, 0));
                    top.ColumnStyles[0].Width = narrow ? 100 : firstPercent;
                    top.ColumnStyles[1].Width = narrow ? 0 : 100 - firstPercent;
                    top.ResumeLayout(true);
                }
                var needed = page.Controls.Cast<Control>().Where(c => c != report).Sum(c => c.Height) + ReportHeight;
                var size = new Size(NarrowWidth, needed);
                if (page.AutoScrollMinSize != size) page.AutoScrollMinSize = size;
            }
            page.SizeChanged += (s, e) => Arrange();
            foreach (Control c in page.Controls) if (c != report) c.SizeChanged += (s, e) => Arrange();
            Arrange();
        }
    }
}
