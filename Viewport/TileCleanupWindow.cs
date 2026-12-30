// ORE - Other Route Editor
// File: Viewport/TileCleanupWindow.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-30 04:51 UTC  Created. User: Tools > Tile cleanup. Tiles too far from track (terrain, TERRTEX pictures, empty .w files) to remove, tiles near
//                         track that are not in the quadtree, and empty .w files near track. What is found is marked in the plan view.
//   2026-12-30 05:31 UTC  A removal is noted in the log.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using ORE.Formats;
using ORE.Terrain;
using Orts.Viewer3D;
using TerrainTile = ORE.Terrain.TerrainTile;
using Timer = System.Windows.Forms.Timer;

namespace ORE
{
    public sealed class TileCleanupWindow : Form
    {
        readonly string RoutePath;
        /// <summary>Why a look or a change can't be made now (unsaved changes ...), or null.</summary>
        readonly Func<string> Blocked;
        readonly Func<Func<DialogResult>, DialogResult> Modal;
        readonly Func<TileCleanup> Read;
        readonly Action<int, int> GoTo;
        readonly UnitBox Distance;
        readonly CheckBox Roads, Mark;
        readonly TabControl Tabs = new TabControl { Dock = DockStyle.Fill };
        readonly List Far, Missing, Empty;
        readonly Label Status;
        readonly Button Again, Remove_, Untick, Add_, Download_, Delete_;
        readonly Timer Watch = new Timer { Interval = 400 };
        TileCleanup Facts;
        TileCleanup.Result Result;
        DateTime LookedAt;
        bool judge;
        int jobs = -1;

        static string N(int n) => n.ToString("N0", CultureInfo.InvariantCulture);
        static string TileCount(int n) => N(n) + (n == 1 ? " tile" : " tiles");

        /// <summary>A page with a list of tiles to tick.</summary>
        sealed class List
        {
            public readonly TabPage Page;
            public readonly DataGridView Grid;
            public readonly HashSet<TileFacts> Ticked = new HashSet<TileFacts>();
            public List<TileFacts> Rows = new List<TileFacts>();
            readonly (string Name, int Width, Func<TileFacts, string> Text, Func<TileFacts, IComparable> Order)[] Columns;
            readonly string Title;
            int by; bool down;
            public Action Changed = () => { };

            public List(string title, Action<int, int> goTo, params (string, int, Func<TileFacts, string>, Func<TileFacts, IComparable>)[] columns)
            {
                Title = title; Columns = columns; Page = new TabPage(title);
                Grid = new DataGridView
                {
                    Dock = DockStyle.Fill, VirtualMode = true, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false, RowHeadersVisible = false,
                    MultiSelect = true, SelectionMode = DataGridViewSelectionMode.FullRowSelect, BackgroundColor = SystemColors.Window, BorderStyle = BorderStyle.None, CellBorderStyle = DataGridViewCellBorderStyle.None,
                    ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize, StandardTab = true,
                };
                Grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "", Width = 28, Resizable = DataGridViewTriState.False });
                foreach (var c in Columns)
                {
                    var column = new DataGridViewTextBoxColumn { HeaderText = c.Name, Width = c.Width, SortMode = DataGridViewColumnSortMode.Programmatic };
                    if (c.Width == 0) { column.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill; column.MinimumWidth = 140; }
                    Grid.Columns.Add(column);
                }
                Grid.CellValueNeeded += (s, e) =>
                {
                    if (e.RowIndex < 0 || e.RowIndex >= Rows.Count) return;
                    if (e.ColumnIndex == 0) e.Value = Ticked.Contains(Rows[e.RowIndex]); else e.Value = Columns[e.ColumnIndex - 1].Text(Rows[e.RowIndex]);
                };
                void TickRow(int row) { if (row < 0 || row >= Rows.Count) return; if (!Ticked.Remove(Rows[row])) Ticked.Add(Rows[row]); Grid.Invalidate(); Changed(); }
                Grid.CellContentClick += (s, e) => { if (e.ColumnIndex == 0) TickRow(e.RowIndex); };
                Grid.CellContentDoubleClick += (s, e) => { if (e.ColumnIndex == 0) TickRow(e.RowIndex); };
                Grid.CellDoubleClick += (s, e) => { if (e.ColumnIndex > 0 && e.RowIndex >= 0 && e.RowIndex < Rows.Count) goTo(Rows[e.RowIndex].X, Rows[e.RowIndex].Z); };
                Grid.KeyDown += (s, e) => { if (e.KeyCode == Keys.Space) { TickSelected(null); e.Handled = true; } };
                Grid.ColumnHeaderMouseClick += (s, e) => { if (e.ColumnIndex == 0) { Tick(Rows, Rows.Any(t => !Ticked.Contains(t))); return; } down = by == e.ColumnIndex && !down; by = e.ColumnIndex; Show(Rows, false); };
                var menu = new ContextMenuStrip();
                menu.Items.Add("Tick the selected tiles", null, (s, e) => TickSelected(true));
                menu.Items.Add("Untick the selected tiles", null, (s, e) => TickSelected(false));
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("Tick all", null, (s, e) => Tick(Rows, true));
                menu.Items.Add("Untick all", null, (s, e) => Tick(Rows, false));
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("Go to this tile", null, (s, e) => { if (Grid.CurrentRow != null && Grid.CurrentRow.Index < Rows.Count) goTo(Rows[Grid.CurrentRow.Index].X, Rows[Grid.CurrentRow.Index].Z); });
                Grid.ContextMenuStrip = menu;
                Grid.CellMouseDown += (s, e) => { if (e.Button == MouseButtons.Right && e.RowIndex >= 0 && !Grid.Rows[e.RowIndex].Selected) { Grid.ClearSelection(); Grid.CurrentCell = Grid[1, e.RowIndex]; } };
            }

            void TickSelected(bool? on)
            {
                var rows = Grid.SelectedRows.Cast<DataGridViewRow>().Select(r => r.Index).Where(i => i < Rows.Count).Select(i => Rows[i]).ToList();
                Tick(rows, on ?? !rows.All(Ticked.Contains));
            }

            public void Tick(IEnumerable<TileFacts> tiles, bool on) { foreach (var t in tiles.ToList()) if (on) Ticked.Add(t); else Ticked.Remove(t); Grid.Invalidate(); Changed(); }

            /// <summary>tick = every tile that was not in the list before starts ticked.</summary>
            public void Show(List<TileFacts> tiles, bool tick)
            {
                var before = new HashSet<TileFacts>(Rows);
                if (tick) foreach (var t in tiles) if (!before.Contains(t)) Ticked.Add(t);
                Ticked.IntersectWith(tiles);
                var list = tiles.ToList();
                if (by > 0) { list = list.OrderBy(Columns[by - 1].Order).ToList(); if (down) list.Reverse(); }
                for (var i = 1; i < Grid.Columns.Count; i++) Grid.Columns[i].HeaderCell.SortGlyphDirection = i != by ? SortOrder.None : down ? SortOrder.Descending : SortOrder.Ascending;
                Grid.RowCount = 0; Rows = list; Grid.RowCount = list.Count;
                Page.Text = Title + " (" + N(list.Count) + ")";
                Changed();
            }

            public List<TileFacts> TickedRows => Rows.Where(Ticked.Contains).ToList();
        }

        public TileCleanupWindow(string routePath, Func<string> blocked, Func<Func<DialogResult>, DialogResult> modal, Func<TileCleanup> read, Action<int, int> goTo)
        {
            RoutePath = routePath; Blocked = blocked; Modal = modal; Read = read; GoTo = goTo;
            Text = "ORE - tile cleanup";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            ShowInTaskbar = false; ShowIcon = false; MaximizeBox = true; MinimizeBox = false;
            AutoScaleMode = AutoScaleMode.Font;
            Font = new Font("Segoe UI", 9f);
            ClientSize = new Size(820, 560);
            MinimumSize = new Size(620, 380);
            var tips = new ToolTip();

            Button Button_(string text, string tip, Action click)
            {
                var b = new Button { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 3, 6, 3) };
                tips.SetToolTip(b, tip);
                b.Click += (s, e) => click();
                return b;
            }

            (string, int, Func<TileFacts, string>, Func<TileFacts, IComparable>) tile = ("Tile", 120, t => t.X + " " + t.Z, t => t.X * 100000L + t.Z);
            (string, int, Func<TileFacts, string>, Func<TileFacts, IComparable>) away = ("From track", 95, t => t.OnTrack ? "has track" : t.Distance == 0 ? "beside it" : Units.Length(t.Distance, 0), t => t.OnTrack ? -1 : t.Distance);
            string World(TileFacts t) => t.World == null ? "none" : t.EmptyWorld ? "empty" : N(t.World.Objects) + (t.World.Objects == 1 ? " object" : " objects");
            (string, int, Func<TileFacts, string>, Func<TileFacts, IComparable>) world = (".w file", 100, World, t => t.World == null ? -1 : t.World.Objects);
            Far = new List("Too far from track", goTo, tile, away,
                ("Terrain", 65, t => t.HasTile ? "yes" : t.Terrain.Count > 0 ? "left over" : "no", t => t.HasTile),
                ("Pictures", 65, t => N(t.Pictures.Count), t => t.Pictures.Count), world,
                ("Goes with it", 0, t => N(t.Files) + (t.Files == 1 ? " file, " : " files, ") + RouteCleanup.Size(t.Bytes) + (t.World != null && !t.EmptyWorld ? "; the .w stays" : ""), t => t.Bytes));
            Missing = new List("Not in the quadtree", goTo, tile, away, world,
                ("What is missing", 0, t => t.HasTile ? "Only the entry: the tile has terrain" : "The terrain", t => t.HasTile));
            Empty = new List("Empty .w files near track", goTo, tile, away, ("File", 0, t => Path.GetFileName(t.World.Path), t => t.World.Path));

            Distance = new UnitBox { Minimum = (decimal)TileCleanup.LeastDistance, Maximum = (decimal)TileCleanup.MostDistance, Increment = 500, DecimalPlaces = 0, Width = 80, Value = (decimal)TileCleanup.DistanceSetting, Margin = new Padding(0, 5, 12, 3) };
            tips.SetToolTip(Distance, "Between the edges of the tiles. " + (int)TileCleanup.LeastDistance + " m is the least");
            Distance.ValueChanged += (s, e) => { Keep("tileCleanupDistance", ((float)Distance.Value).ToString(CultureInfo.InvariantCulture)); judge = true; };
            Roads = new CheckBox { Text = "Roads count as track", AutoSize = true, Checked = TileCleanup.RoadSetting, Margin = new Padding(0, 7, 12, 3) };
            tips.SetToolTip(Roads, "Also keep the tiles around roads that are far from any track");
            Roads.CheckedChanged += (s, e) => { Keep("tileCleanupRoads", Roads.Checked ? "true" : "false"); judge = true; };
            Mark = new CheckBox { Text = "Mark in the plan view", AutoSize = true, Checked = true, Margin = new Padding(0, 7, 12, 3) };
            tips.SetToolTip(Mark, "The marks stay when this window is closed, until this is unticked or the route is closed");
            Mark.CheckedChanged += (s, e) => TileTags.Set(Mark.Checked ? Result : null);
            Again = Button_("Look again", "Reads the route again from its saved files", Look);
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Padding = new Padding(8, 4, 8, 4) };
            top.Controls.AddRange(new Control[] { UnitBox.Follow(new Label { Text = "Keep tiles this near to a tile with track (m)", AutoSize = true, Margin = new Padding(0, 8, 4, 3) }), Distance, Roads, Mark, Again });

            void Fill(List list, params Control[] buttons)
            {
                var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, WrapContents = true, Padding = new Padding(6, 3, 6, 3) };
                bar.Controls.AddRange(buttons);
                list.Page.Controls.Add(list.Grid); list.Page.Controls.Add(bar);
                list.Changed = Buttons;
                Tabs.TabPages.Add(list.Page);
            }
            Remove_ = Button_("Remove ticked tiles...", "Takes them out of the route: terrain, TERRTEX pictures and the empty .w files. The next save deletes the files", Remove);
            Untick = Button_("Untick tiles with objects", "Objects stay in their .w file; without terrain they stand over a hole", () => Far.Tick(Far.Rows.Where(t => t.World != null && !t.EmptyWorld), false));
            Fill(Far, Remove_, Untick);
            Add_ = Button_("Add ticked to the quadtree", "For tiles that have terrain: writes the TD folder now, .bak first", AddToTree);
            Download_ = Button_("Download heights and imagery...", "For ticked tiles without terrain, with the settings of the Height and Map tabs; they join the quadtree at the save", Download);
            Fill(Missing, Add_, Download_);
            Delete_ = Button_("Delete ticked .w files...", "The next save deletes them", DeleteEmpty);
            Fill(Empty, Delete_);

            Status = new Label { Dock = DockStyle.Bottom, AutoSize = false, Height = 40, Padding = new Padding(10, 4, 10, 4), TextAlign = ContentAlignment.MiddleLeft };
            Controls.Add(Tabs); Controls.Add(top); Controls.Add(Status);
            Tabs.SelectedIndexChanged += (s, e) => Status.Text = Summary();
            Watch.Tick += (s, e) =>
            {
                // After a removal, its undo, or a new distance the lists are made again from what was read.
                if (Facts == null || !judge && jobs == Leaving) return;
                Judge();
            };
            Watch.Start();
            Buttons();
            Shown += (s, e) => Look();
        }

        static void Keep(string key, string text)
        {
            if (!EditorSettings.Current.TrySetText(key, text, out _)) return;
            try { EditorSettings.Current.Save(key); } catch (Exception e) { OreLog.Write("Setting " + key + " not saved: " + e.Message); }
        }

        void Say(string text) => Status.Text = text;

        void Look()
        {
            if (Blocked() is string why) { Say(why); return; }
            var offline = WorldFileFacts.FilesOf(RoutePath, true).Concat(Directory.Exists(TerrainTile.FindTilesFolder(RoutePath)) ? Directory.EnumerateFiles(TerrainTile.FindTilesFolder(RoutePath), "*.t") : new string[0])
                .Select(f => new FileInfo(f)).Where(f => OnlineFiles.IsOnlineOnly(f)).ToList();
            if (offline.Count > 20 && Modal(() => MessageBox.Show(this, N(offline.Count) + " files of the route (" + RouteCleanup.Size(offline.Sum(f => f.Length)) + ") are only online. The look has to download them, which can take long.\r\n\r\nGo on?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question)) != DialogResult.Yes)
            {
                Say("Not looked: files are only online."); return;
            }
            LookedAt = DateTime.UtcNow;
            TileCleanup facts = null;
            try { Modal(() => { TdbProgressWindow.Run(this, "ORE - tile cleanup", () => facts = Read()); return DialogResult.OK; }); }
            catch (Exception e) { Trace.TraceWarning("ORE tile cleanup: {0}", e); Say("The look failed: " + e.Message); return; }
            Facts = facts;
            foreach (var p in Facts.Problems) Trace.TraceWarning("ORE tile cleanup: could not read {0}", p);
            Judge();
            OreLog.Step("Tile cleanup: " + Result.TilesWithTrack + " tiles with track, " + Result.Far.Count + " tiles further than " + (int)Distance.Value + " m, " + Result.Missing.Count + " not in the quadtree, " + Result.EmptyWorlds.Count + " empty .w files near track");
        }

        /// <summary>Changes with a removal, its undo and the save.</summary>
        static int Leaving => TileFileList.RemovedTiles.Count * 100003 + TileFileList.Waiting;

        void Judge()
        {
            judge = false;
            jobs = Leaving;
            try { Result = Facts.Judge((double)Distance.Value, Roads.Checked); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Say("The quadtree could not be read: " + e.Message); return; }
            Far.Show(Result.Far, true);
            Missing.Show(Result.Missing, false);
            Empty.Show(Result.EmptyWorlds, false);
            if (Mark.Checked) TileTags.Set(Result);
            Say(Summary());
        }

        string Summary()
        {
            if (Result == null) return "";
            if (Result.TilesWithTrack == 0) return "The route has no tile with track yet, so no tile is too far from it.";
            var unread = Facts.Problems.Count > 0 ? " " + Facts.Problems.Count + " files could not be read (named in F10); their tiles are kept." : "";
            if (Tabs.SelectedTab == Missing.Page)
                return TileCount(Result.Missing.Count) + " near track are not in the quadtree" + (Result.NoIndex ? " (the route has none yet)" : "") + ": " + N(Result.Missing.Count(t => !t.HasTile)) + " without terrain, " + N(Result.Missing.Count(t => t.HasTile)) + " with terrain." + unread;
            if (Tabs.SelectedTab == Empty.Page)
                return N(Result.EmptyWorlds.Count) + " .w files near track have no object" + (Result.EmptyWorlds.Any(t => t.OnTrack) ? "; on " + N(Result.EmptyWorlds.Count(t => t.OnTrack)) + " of these tiles the database has track, so objects may be missing there" : "") + ". Open Rails notes a missing .w file in its log when the camera gets there; ORE makes a new one when something is placed." + unread;
            var ticked = Far.TickedRows;
            return TileCount(Result.TilesWithTrack) + " with track. Too far away: " + TileCount(Result.Far.Count) + ", " + RouteCleanup.Size(Result.Far.Sum(t => t.Bytes)) + ". Ticked: " + N(ticked.Count) + ", " + RouteCleanup.Size(ticked.Sum(t => t.Bytes)) + "." + unread;
        }

        void Buttons()
        {
            if (Status == null || Untick == null || Delete_ == null) return;
            Remove_.Enabled = Far.Ticked.Count > 0;
            Untick.Enabled = Far.Ticked.Any(t => t.World != null && !t.EmptyWorld);
            Add_.Enabled = Missing.Ticked.Any(t => t.HasTile);
            Download_.Enabled = Missing.Ticked.Any(t => !t.HasTile);
            Delete_.Enabled = Empty.Ticked.Count > 0;
            Status.Text = Summary();
        }

        /// <summary>Null = the ticked files can go.</summary>
        string CantChange()
        {
            if (RouteAccess.ReadOnly) return RouteAccess.Message + " " + RouteAccess.HowTo;
            if (TerrainSession.Store == null) return "The route's terrain is not loaded.";
            if (TileJobs.Count > 0) return "Tiles are still in the plan view's queue. Wait until it is empty.";
            return RouteCleanup.ChangedSince(RoutePath, LookedAt) is string changed ? changed + " was written after the look. Press Look again first." : null;
        }

        void Remove()
        {
            // Unsaved work may have put track or objects on these tiles.
            if ((Blocked() ?? CantChange()) is string why) { Say(why); return; }
            var tiles = Far.TickedRows;
            if (tiles.Count == 0) return;
            var files = TileCleanup.Leaving(tiles);
            var objects = tiles.Where(t => t.World != null && !t.EmptyWorld).ToList();
            var text = "Remove " + TileCount(tiles.Count) + " further than " + Units.Length((float)Distance.Value, 0) + " from track?\r\n\r\n"
                + "   " + N(tiles.Count(t => t.HasTile)) + "   terrain tiles\r\n   " + N(tiles.Sum(t => t.Pictures.Count)) + "   pictures in TERRTEX\r\n   " + N(tiles.Count(t => t.EmptyWorld)) + "   empty .w files\r\n\r\n"
                + N(files.Count) + " files, " + RouteCleanup.Size(tiles.Sum(t => t.Bytes)) + ".\r\n\r\n"
                + (objects.Count > 0 ? "Objects on " + (objects.Count == 1 ? "1 of these tiles" : N(objects.Count) + " of these tiles") + ": " + N(objects.Sum(t => t.World.Objects)) + ". Their .w files stay, and the objects then stand over a hole in the ground.\r\n\r\n" : "")
                + "The next save deletes the files for good, without backups. Until then Ctrl+Z takes it back.";
            if (Modal(() => MessageBox.Show(this, text, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2)) != DialogResult.Yes) return;
            TileJobs.RemoveTiles(tiles.Where(t => t.Terrain.Count > 0).Select(t => (t.X, t.Z)).ToList(), files, "tile cleanup, " + TileCount(tiles.Count));
            OreLog.Step("Tile cleanup: " + tiles.Count + " tiles taken out, " + files.Count + " files go at the next save");
            Judge();
            Say(TileCount(tiles.Count) + " taken out. Save (Ctrl+S) deletes " + N(files.Count) + " files; Ctrl+Z takes it back until then.");
        }

        void DeleteEmpty()
        {
            if ((Blocked() ?? CantChange()) is string why) { Say(why); return; }
            var tiles = Empty.TickedRows;
            if (tiles.Count == 0) return;
            if (Modal(() => MessageBox.Show(this, "Delete " + N(tiles.Count) + " empty .w files near track?\r\n\r\nThe terrain stays. The next save deletes the files, without backups. Until then Ctrl+Z takes it back.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question)) != DialogResult.Yes) return;
            TileJobs.RemoveTiles(new List<(int X, int Z)>(), tiles.Select(t => new LeavingFile { Path = t.World.Path, TileX = t.X, TileZ = t.Z }).ToList(), "delete " + N(tiles.Count) + " empty .w files");
            OreLog.Step("Tile cleanup: " + tiles.Count + " empty .w files near track go at the next save");
            Judge();
            Say(N(tiles.Count) + " empty .w files go at the next save (Ctrl+S); Ctrl+Z takes it back until then.");
        }

        void AddToTree()
        {
            if (RouteAccess.ReadOnly) { Say(RouteAccess.Message + " " + RouteAccess.HowTo); return; }
            if (!TdIndex.Enabled()) { Say("Settings > Route Files > Use quad tree is off, so ORE does not write the quadtree. Turn it on first."); return; }
            var before = Result.Missing.Count;
            try
            {
                var (backups, done) = TdIndex.Keep(RoutePath);
                foreach (var b in backups) OreLog.Step("Tile cleanup: backup " + b);
                OreLog.Step("Tile cleanup: quad tree (TD) " + (done ?? "was in step"));
                LookedAt = DateTime.UtcNow;
                Judge();
                Say("The quadtree is in step with the terrain tiles: " + (done ?? "nothing to do") + ". " + TileCount(before - Result.Missing.Count) + " fewer in this list.");
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Say("The quadtree was not written: " + e.Message); }
        }

        void Download()
        {
            if (RouteAccess.ReadOnly) { Say(RouteAccess.Message + " " + RouteAccess.HowTo); return; }
            var tiles = Missing.TickedRows.Where(t => !t.HasTile && TileJobs.Of(t.X, t.Z) == null).Select(t => (t.X, t.Z)).ToList();
            if (tiles.Count == 0) { Say("The ticked tiles are in the queue already."); return; }
            if (Modal(() => MessageBox.Show(this, "Download heights and imagery for " + TileCount(tiles.Count) + "? New terrain tiles are made with the settings of the Height and Map tabs. This can take long and use much disk space.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question)) != DialogResult.Yes) return;
            TileJobs.Toggle(tiles, TileJobKind.Download);
            Say(TileCount(tiles.Count) + " in the queue; the plan view shows how far it is. They go into the quadtree at the save.");
        }

        protected override void OnFormClosed(FormClosedEventArgs e) { Watch.Stop(); base.OnFormClosed(e); }
        protected override void Dispose(bool disposing) { if (disposing) Watch.Dispose(); base.Dispose(disposing); }
    }
}
