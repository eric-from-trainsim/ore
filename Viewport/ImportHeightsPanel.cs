// ORE - Other Route Editor
// File: Viewport/ImportHeightsPanel.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-21 17:25 UTC  Created (P7 height import, build step 4). Tools > Import heights: area (tile under the pointer,
//                         tiles within N m of the track (default 1000 m), a rectangle of tiles, every tile with terrain;
//                         create missing tiles), source (best available / LIDAR / 3DEP / terrain tiles / SRTM / local files
//                         only; downloads allowed or not; LIDAR grid), grid (keep, 4 / 2 / 1 m), height offset (none /
//                         median at the track / typed). Check sources lists the local files and what would be downloaded
//                         with sizes; Download fetches it; Preview works out the import in the background and draws it
//                         (red = higher, blue = lower) with a report; Apply keeps the track heights and blends; Replace
//                         and refit writes everything and runs cut and fill along the track. One undo step; Ctrl+S saves.
//   2026-12-22 17:52 UTC  Renamed from ImportHeightsForm: a page of the tabbed tool pane (ToolTabs, user
//                         12-22) instead of its own window; stacks in one column when the pane is narrow.
//   2026-12-23 22:15 UTC  User: source Canadian HRDEM; Best available uses it too where it has heights.
//   2026-12-23 22:56 UTC  SettingsChanged: values changed in Settings show here at once.
//   2026-12-23 23:09 UTC  Tick "Repair drop-outs and spikes" (on; Settings > Terrain).
//   2026-12-27 04:37 UTC  Choice: the settings shown, for the tile jobs of the plan view; one waits for the other.
//   2026-12-27 20:12 UTC  The tile under the pointer is named beside the choice.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using ORE.Heights;
using ORE.Terrain;

namespace ORE
{
    public sealed class ImportHeightsPanel : UserControl
    {
        readonly Func<(int X, int Z)> hereTile;
        readonly Action<string, bool> message;
        readonly RadioButton rbHere, rbTrack, rbRect, rbAll;
        readonly NumericUpDown numTrack, numX0, numZ0, numX1, numZ1, numOffset;
        readonly CheckBox chkCreate, chkDownload, chkRepair;
        readonly ComboBox cbSource, cbLidarGrid, cbGrid, cbOffset;
        readonly Button btnCheck, btnDownload, btnPreview, btnApply, btnRefit, btnDrop, btnCancel, btnFolder;
        readonly ProgressBar progress;
        readonly Label status;
        readonly TextBox report;
        CancellationTokenSource cts;
        List<DownloadItem> pending = new List<DownloadItem>();
        ImportPlan plan;
        HeightLibrary library;

        static readonly string[] SourceKeys = { "best", "lidar", "3dep", "hrdem", "tiles", "srtm", "local" };

        public ImportHeightsPanel(Func<(int X, int Z)> hereTile, Action<string, bool> message)
        {
            this.hereTile = hereTile; this.message = message;
            Dock = DockStyle.Fill;
            AutoScroll = true;
            Font = new Font("Segoe UI", 9f);
            var set = EditorSettings.Current;

            var top = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(6) };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55)); top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));

            // Area
            var area = new GroupBox { Text = "Area", Dock = DockStyle.Fill, AutoSize = true };
            var af = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
            rbHere = new RadioButton { Text = "Tile under the pointer", AutoSize = true };
            ToolTabs.FollowTile(rbHere, hereTile);
            var trackRow = Row();
            rbTrack = new RadioButton { Text = "Tiles within", AutoSize = true, Checked = true };
            numTrack = Num(0, 20000, (decimal)Math.Max(0, set.GetFloat("terrainImportTrackArea", 1000f)), 0, 70);
            trackRow.Controls.AddRange(new Control[] { rbTrack, numTrack, new Label { Text = "m of the track", AutoSize = true, Margin = new Padding(3, 6, 3, 0) } });
            var rectRow = Row();
            rbRect = new RadioButton { Text = "Tiles x", AutoSize = true };
            var (hx, hz) = SafeHere();
            numX0 = Num(-16384, 16384, hx, 0, 62); numZ0 = Num(-16384, 16384, hz, 0, 62); numX1 = Num(-16384, 16384, hx, 0, 62); numZ1 = Num(-16384, 16384, hz, 0, 62);
            rectRow.Controls.AddRange(new Control[] { rbRect, numX0, Lbl("z"), numZ0, Lbl("to x"), numX1, Lbl("z"), numZ1 });
            rbAll = new RadioButton { Text = "Every tile with terrain", AutoSize = true };
            chkCreate = new CheckBox { Text = "Create missing tiles inside the area", AutoSize = true };
            foreach (var rb in new[] { rbHere, rbTrack, rbRect, rbAll }) rb.CheckedChanged += (s, e) => { if (((RadioButton)s).Checked) foreach (var o in new[] { rbHere, rbTrack, rbRect, rbAll }) if (o != s) o.Checked = false; };
            af.Controls.AddRange(new Control[] { rbHere, trackRow, rectRow, rbAll, chkCreate });
            area.Controls.Add(af);

            // Source and result
            var src = new GroupBox { Text = "Source and result", Dock = DockStyle.Fill, AutoSize = true };
            var sf = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true };
            cbSource = Combo("Best available (finest wins, LIDAR first)", "USGS LIDAR point clouds", "USGS 3DEP GeoTIFF (1 m where available)", "Canadian HRDEM (1 m where available)", "Terrain tiles (about 10 m, worldwide)", "SRTM (30 m)", "Local files only");
            int si = Array.IndexOf(SourceKeys, set.GetString("terrainHeightsSource", "best").ToLowerInvariant()); cbSource.SelectedIndex = si < 0 ? 0 : si;
            chkDownload = new CheckBox { Text = "Download what is missing", AutoSize = true, Checked = set.GetBool("terrainHeightsDownload", true) };
            chkRepair = new CheckBox { Text = "Repair drop-outs and spikes", AutoSize = true, Checked = set.GetBool("terrainImportRepair", true) };
            cbLidarGrid = Combo("0.5 m", "1 m", "2 m", "4 m");
            cbLidarGrid.SelectedIndex = Math.Max(0, Array.IndexOf(new[] { "0.5", "1", "2", "4" }, set.GetString("terrainLidarGrid", "1")));
            cbGrid = Combo("Keep each tile's grid", "4 m", "2 m", "1 m");
            cbGrid.SelectedIndex = 0;
            cbOffset = Combo("No offset (true heights)", "Median at the track", "Typed value");
            cbOffset.SelectedIndex = Math.Max(0, Array.IndexOf(new[] { "none", "median", "typed" }, set.GetString("terrainImportOffsetMode", "none").ToLowerInvariant()));
            numOffset = Num(-1000, 1000, (decimal)set.GetFloat("terrainImportOffset", 0f), 2, 70);
            btnFolder = new Button { Text = "Heights folder", AutoSize = true };
            btnFolder.Click += (s, e) => { try { var f = TerrainSession.HeightsFolders()[0]; Directory.CreateDirectory(f); Process.Start(new ProcessStartInfo { FileName = f, UseShellExecute = true }); } catch (Exception ex) { status.Text = ex.Message; } };
            AddRow(sf, "Source", cbSource); AddRow(sf, "", chkDownload); AddRow(sf, "", chkRepair); AddRow(sf, "LIDAR grid", cbLidarGrid); AddRow(sf, "Terrain grid", cbGrid);
            var offRow = Row(); offRow.Controls.AddRange(new Control[] { cbOffset, numOffset, Lbl("m") });
            AddRow(sf, "Height offset", offRow); AddRow(sf, "", btnFolder);
            src.Controls.Add(sf);
            top.Controls.Add(area, 0, 0); top.Controls.Add(src, 1, 0);

            // Buttons
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6, 0, 6, 0) };
            btnCheck = Btn("Check sources", "List the height files for the area and what would be downloaded, with sizes", CheckSources);
            btnDownload = Btn("Download", "Fetch the listed files into the heights folder", Download);
            btnPreview = Btn("Preview", "Work out the import (nothing is changed) and draw it: red = higher, blue = lower", Preview);
            btnApply = Btn("Apply", "Write the preview: track heights kept, import blended over the cut and fill reach (one undo step)", () => ApplyPlan(false));
            btnRefit = Btn("Replace and refit", "Write the import everywhere (track samples too), then cut and fill along the track in the area", () => ApplyPlan(true));
            btnDrop = Btn("Drop preview", "Remove the preview drawing", DropPreview);
            buttons.Controls.AddRange(new Control[] { btnCheck, btnDownload, btnPreview, btnApply, btnRefit, btnDrop });

            var bottom = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 3, Height = 30, Padding = new Padding(6, 2, 6, 2) };
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200)); bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            status = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Text = "Choose an area and a source, then Check sources or Preview." };
            progress = new ProgressBar { Dock = DockStyle.Fill, Maximum = 1000 };
            btnCancel = new Button { Text = "Cancel", AutoSize = true, Enabled = false };
            btnCancel.Click += (s, e) => cts?.Cancel();
            bottom.Controls.Add(status, 0, 0); bottom.Controls.Add(progress, 1, 0); bottom.Controls.Add(btnCancel, 2, 0);

            report = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font("Consolas", 9f) };
            Controls.Add(report); Controls.Add(bottom); Controls.Add(buttons); Controls.Add(top);
            ToolTabs.FitToWidth(this, top, 55, report);
            Disposed += (s, e) => { cts?.Cancel(); TerrainSession.ImportPreview = null; library?.Dispose(); };
            UpdateButtons();
        }

        /// <summary>Settings were changed: take over the changed starting values; the rest stays as chosen here.</summary>
        public void SettingsChanged(ICollection<string> changed)
        {
            var set = EditorSettings.Current;
            void Pick(ComboBox box, string[] keys, string key, string fallback)
            {
                if (changed.Contains(key)) box.SelectedIndex = Math.Max(0, Array.IndexOf(keys, set.GetString(key, fallback).ToLowerInvariant()));
            }
            void Put(NumericUpDown box, string key, float fallback)
            {
                if (changed.Contains(key)) box.Value = Math.Max(box.Minimum, Math.Min(box.Maximum, (decimal)set.GetFloat(key, fallback)));
            }
            Pick(cbSource, SourceKeys, "terrainHeightsSource", "best");
            Pick(cbLidarGrid, new[] { "0.5", "1", "2", "4" }, "terrainLidarGrid", "1");
            Pick(cbOffset, new[] { "none", "median", "typed" }, "terrainImportOffsetMode", "none");
            if (changed.Contains("terrainHeightsDownload")) chkDownload.Checked = set.GetBool("terrainHeightsDownload", true);
            if (changed.Contains("terrainImportRepair")) chkRepair.Checked = set.GetBool("terrainImportRepair", true);
            Put(numTrack, "terrainImportTrackArea", 1000f);
            Put(numOffset, "terrainImportOffset", 0f);
        }

        /// <summary>Forget the worked-out import and its drawing (button, or the pane was closed).</summary>
        public void DropPreview()
        {
            if (Busy) return;
            plan = null;
            TerrainSession.ImportPreview = null;
            UpdateButtons();
        }

        static FlowLayoutPanel Row() => new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        static Label Lbl(string t) => new Label { Text = t, AutoSize = true, Margin = new Padding(3, 6, 3, 0) };
        static NumericUpDown Num(decimal min, decimal max, decimal value, int decimals, int width) =>
            new NumericUpDown { Minimum = min, Maximum = max, Value = Math.Max(min, Math.Min(max, value)), DecimalPlaces = decimals, Width = width, Increment = decimals > 0 ? 0.5m : 1 };
        static ComboBox Combo(params string[] items) { var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 }; c.Items.AddRange(items); return c; }
        static void AddRow(TableLayoutPanel t, string label, Control c) { t.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(3, 6, 3, 0) }); t.Controls.Add(c); }
        Button Btn(string text, string tip, Action click)
        {
            var b = new Button { Text = text, AutoSize = true };
            new ToolTip().SetToolTip(b, tip);
            b.Click += (s, e) => click();
            return b;
        }

        (int, int) SafeHere() { try { return hereTile(); } catch { return (0, 0); } }

        bool Busy => cts != null;
        void UpdateButtons()
        {
            btnCheck.Enabled = !Busy; btnPreview.Enabled = !Busy;
            btnDownload.Enabled = !Busy && pending.Count > 0 && chkDownload.Checked;
            btnApply.Enabled = !Busy && plan != null && plan.Options.KeepTrack;
            btnRefit.Enabled = !Busy && plan != null;
            btnDrop.Enabled = !Busy && plan != null;
            btnCancel.Enabled = Busy;
        }

        // ------------------------------------------------------------------ area and options

        List<(int X, int Z)> AreaTiles(MstsTerrainStore store)
        {
            var set = new HashSet<(int, int)>();
            if (rbHere.Checked) set.Add(SafeHere());
            else if (rbRect.Checked)
            {
                int x0 = (int)Math.Min(numX0.Value, numX1.Value), x1 = (int)Math.Max(numX0.Value, numX1.Value);
                int z0 = (int)Math.Min(numZ0.Value, numZ1.Value), z1 = (int)Math.Max(numZ0.Value, numZ1.Value);
                if ((long)(x1 - x0 + 1) * (z1 - z0 + 1) > 5000) throw new InvalidOperationException("the rectangle holds more than 5000 tiles");
                for (int z = z0; z <= z1; z++) for (int x = x0; x <= x1; x++) set.Add((x, z));
            }
            else if (rbAll.Checked)
            {
                foreach (var f in Directory.Exists(store.TilesFolder) ? Directory.EnumerateFiles(store.TilesFolder, "*.t") : Enumerable.Empty<string>())
                    if (TerrainTile.TryParseName(Path.GetFileNameWithoutExtension(f), out int x, out int z)) set.Add((x, z));
            }
            else
            {
                double n = (double)numTrack.Value;
                var corridor = TerrainSession.TrackCorridorAll(1);
                foreach (var (a, b) in corridor.All)
                    foreach (var p in new[] { a, b })
                    {
                        int r = (int)Math.Ceiling(n / 2048) + 1;
                        int tx = MstsTerrainStore.TileOf(p.X), tz = MstsTerrainStore.TileOf(p.Z);
                        for (int dz = -r; dz <= r; dz++)
                            for (int dx = -r; dx <= r; dx++)
                            {
                                int x = tx + dx, z = tz + dz;
                                double ex = Math.Max(0, Math.Max(x * 2048.0 - 1024 - p.X, p.X - (x * 2048.0 + 1024)));
                                double ez = Math.Max(0, Math.Max(z * 2048.0 - 1024 - p.Z, p.Z - (z * 2048.0 + 1024)));
                                if (ex * ex + ez * ez <= n * n) set.Add((x, z));
                            }
                    }
                if (corridor.Count == 0) throw new InvalidOperationException("no track lines (is the track database loaded?)");
            }
            if (!chkCreate.Checked) set.RemoveWhere(t => !TerrainTile.Exists(store.TilesFolder, t.Item1, t.Item2) && store.Tile(t.Item1, t.Item2) == null);
            return set.OrderBy(t => t.Item2).ThenBy(t => t.Item1).ToList();
        }

        string SourceKey => SourceKeys[Math.Max(0, cbSource.SelectedIndex)];
        HeightKinds Kinds => SourceKey == "lidar" ? HeightKinds.Lidar : SourceKey == "3dep" || SourceKey == "hrdem" || SourceKey == "tiles" ? HeightKinds.GeoTiff : SourceKey == "srtm" ? HeightKinds.Srtm : HeightKinds.All;
        double LidarMetres => new[] { 0.5, 1, 2, 4 }[Math.Max(0, cbLidarGrid.SelectedIndex)];

        ImportOptions Options(bool keepTrack) => new ImportOptions
        {
            Kinds = Kinds,
            Offset = (OffsetMode)Math.Max(0, cbOffset.SelectedIndex),
            TypedOffset = (double)numOffset.Value,
            KeepTrack = keepTrack,
            TrackHalfWidth = 1.5 + TerrainSession.TrackLockMargin,
            Reach = TerrainSession.CutFill.Reach,
            Ballast = TerrainSession.CutFill.Ballast,
            EdgeBand = Math.Max(0, EditorSettings.Current.GetFloat("terrainImportEdgeBand", 64f)),
            Mismatch = Math.Max(0.1, EditorSettings.Current.GetFloat("terrainImportMismatch", 5f)),
            CreateMissing = chkCreate.Checked,
            Grid = new[] { 0f, 4f, 2f, 1f }[Math.Max(0, cbGrid.SelectedIndex)],
            NewTileGrid = TerrainSession.NewTileGrid,
            Repair = chkRepair.Checked,
        };

        /// <summary>The settings as shown, for a tile of the plan view's queue (missing tiles are made there).</summary>
        public HeightChoice Choice()
        {
            var options = Options(true);
            options.CreateMissing = true;
            return new HeightChoice { Source = SourceKey, Downloads = DownloadKinds(), LidarMetres = LidarMetres, Options = options };
        }

        public bool Working => Busy;

        // ------------------------------------------------------------------ background work

        void Run(string what, Func<CancellationToken, Action<double>, Action<string>, string> work, Action after = null)
        {
            var store = TerrainSession.Store;
            if (store == null) { status.Text = "The route's terrain is not loaded."; return; }
            if (TileJobs.Count > 0) { status.Text = "The plan view's tile jobs are running; try again when they are done."; return; }
            cts = new CancellationTokenSource();
            var token = cts.Token;
            UpdateButtons();
            status.Text = what + "...";
            progress.Value = 0;
            Action<double> prog = f => { try { BeginInvoke((Action)(() => progress.Value = Math.Max(0, Math.Min(1000, (int)(f * 1000))))); } catch { } };
            Action<string> stat = t => { try { BeginInvoke((Action)(() => status.Text = t)); } catch { } };
            Task.Run(() =>
            {
                string text;
                try { text = work(token, prog, stat); }
                catch (OperationCanceledException) { text = null; stat(what + " cancelled"); }
                catch (Exception ex) { text = what + " failed: " + ex.Message; OreLog.Step("Import heights: " + ex); }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        cts = null;
                        if (text != null) { report.Text = text.Replace("\n", "\r\n").Replace("\r\r", "\r"); status.Text = what + (token.IsCancellationRequested ? " cancelled" : " done"); }
                        progress.Value = token.IsCancellationRequested ? 0 : 1000;
                        after?.Invoke();
                        UpdateButtons();
                    }));
                }
                catch { }
            });
        }

        HeightLibrary ScanLibrary(Action<string> stat)
        {
            var folders = TerrainSession.HeightsFolders();
            var lib = new HeightLibrary(folders, Path.Combine(folders[0], "cache"));
            stat("Reading height files...");
            lib.Scan();
            var old = library; library = lib; old?.Dispose();
            return lib;
        }

        List<DownloadKind> DownloadKinds()
        {
            switch (SourceKey)
            {
                case "lidar": return new List<DownloadKind> { DownloadKind.Lidar };
                case "3dep": return new List<DownloadKind> { DownloadKind.Dep3 };
                case "hrdem": return new List<DownloadKind> { DownloadKind.Hrdem };
                case "tiles": return new List<DownloadKind> { DownloadKind.TerrainTiles };
                case "srtm": return new List<DownloadKind> { DownloadKind.Srtm };
                case "local": return new List<DownloadKind>();
                default: return new List<DownloadKind> { DownloadKind.Lidar, DownloadKind.Hrdem, DownloadKind.TerrainTiles };
            }
        }

        void CheckSources()
        {
            List<(int X, int Z)> tiles;
            try { tiles = AreaTiles(TerrainSession.Store); } catch (Exception ex) { status.Text = "Area: " + ex.Message; return; }
            if (tiles.Count == 0) { status.Text = "No tiles in the area."; return; }
            bool download = chkDownload.Checked;
            var kinds = DownloadKinds();
            double lidarM = LidarMetres;
            Run("Checking sources", (ct, prog, stat) =>
            {
                var lib = ScanLibrary(stat);
                var sb = new StringBuilder();
                sb.AppendLine($"{tiles.Count} tile(s) in the area. Heights folder(s): {string.Join("; ", lib.Folders)}");
                sb.AppendLine($"{lib.Sources.Count} height file(s) found.");
                foreach (var p in lib.Problems.Take(20)) sb.AppendLine("  not read: " + p);
                int covered = 0;
                foreach (var t in tiles)
                {
                    var c = lib.Covering(HeightDownloader.TileBox(t.X, t.Z), Kinds);
                    if (c.Count > 0) covered++;
                }
                sb.AppendLine($"{covered} of {tiles.Count} tile(s) touched by local files.");
                var items = new List<DownloadItem>();
                if (download && kinds.Count > 0)
                    using (var d = new HeightDownloader(lib.Folders[0]) { Log = s => stat(s) })
                        foreach (var k in kinds)
                        {
                            ct.ThrowIfCancellationRequested();
                            stat("Looking for " + k + " downloads...");
                            try { items.AddRange(d.Plan(tiles, k, lib, lidarM, ct)); }
                            catch (Exception ex) { sb.AppendLine($"{k}: {ex.Message}"); }
                        }
                pending = items;
                if (items.Count == 0) sb.AppendLine(download ? "Nothing to download." : "Downloads are off.");
                else
                {
                    sb.AppendLine($"To download: {items.Count} item(s), {DownloadItem.FormatSize(items.Sum(i => i.Bytes))}{(items.Any(i => i.Estimated) ? " (some sizes estimated)" : "")}:");
                    foreach (var i in items.Take(200)) sb.AppendLine("  " + i);
                    if (items.Count > 200) sb.AppendLine($"  ... {items.Count - 200} more");
                    if (SourceKey == "best") sb.AppendLine("Best available downloads LIDAR where USGS has it, Canadian HRDEM where Canada has it, and terrain tiles as the fallback everywhere.");
                }
                return sb.ToString();
            });
        }

        void Download()
        {
            var items = pending.ToList();
            if (items.Count == 0) return;
            Run("Downloading", (ct, prog, stat) =>
            {
                var sb = new StringBuilder();
                int ok = 0, failed = 0;
                using (var d = new HeightDownloader(TerrainSession.HeightsFolders()[0]) { Log = s => stat(s) })
                    for (int i = 0; i < items.Count; i++)
                    {
                        ct.ThrowIfCancellationRequested();
                        var item = items[i];
                        stat($"Downloading {i + 1} of {items.Count}: {item.Description}");
                        int k = i;
                        if (d.Run(item, f => prog((k + f) / items.Count), ct, out string err)) ok++;
                        else { failed++; sb.AppendLine($"FAILED {item.Description}: {err}"); if (err == "cancelled") break; }
                    }
                pending = new List<DownloadItem>();
                sb.Insert(0, $"Downloaded {ok} of {items.Count} item(s){(failed > 0 ? $", {failed} failed" : "")}.{Environment.NewLine}");
                ScanLibrary(stat);
                sb.AppendLine($"{library.Sources.Count} height file(s) now in the library. Preview next.");
                return sb.ToString();
            });
        }

        void Preview()
        {
            var store = TerrainSession.Store;
            List<(int X, int Z)> tiles;
            try { tiles = AreaTiles(store); } catch (Exception ex) { status.Text = "Area: " + ex.Message; return; }
            if (tiles.Count == 0) { status.Text = "No tiles in the area."; return; }
            var o = Options(true);
            Run("Working out the import", (ct, prog, stat) =>
            {
                var lib = library ?? ScanLibrary(stat);
                if (lib.Sources.Count == 0) return "No height files yet: Check sources, then Download (or put files in the heights folder).";
                var track = TerrainSession.TrackCorridorAll(o.TrackHalfWidth + o.Reach);
                stat($"Reading heights for {tiles.Count} tile(s)...");
                var p = HeightImport.Plan(store, lib, tiles, o, track, TerrainSession.Lock, ct, prog);
                if (p.Cancelled) return null;
                plan = p;
                TerrainSession.ImportPreview = p;
                return p.Report() + Environment.NewLine + "Preview drawn (red = ground goes up, blue = down). Apply keeps the track heights; Replace and refit rewrites them and runs cut and fill.";
            });
        }

        void ApplyPlan(bool refit)
        {
            var p = plan;
            if (p == null) return;
            var store = TerrainSession.Store;
            var o = Options(!refit);
            List<(int X, int Z)> tiles = p.Tiles.Select(t => (t.X, t.Z)).ToList();
            Run(refit ? "Replacing and refitting" : "Applying the import", (ct, prog, stat) =>
            {
                var use = p;
                if (refit && p.Options.KeepTrack)
                {
                    stat("Working out the import without track heights...");
                    use = HeightImport.Plan(store, library, tiles, o, TerrainSession.TrackCorridorAll(o.TrackHalfWidth + o.Reach), TerrainSession.Lock, ct, f => prog(0.6 * f));
                    if (use.Cancelled) return null;
                }
                stat("Writing heights...");
                var undo = new MstsTerrainStore.Snapshot(store);
                int n;
                var cf = TerrainSession.CutFill;
                var settings = new CutFillSettings { FormationHalfWidth = cf.FormationHalfWidth, CutSlope = cf.CutSlope, FillSlope = cf.FillSlope, Reach = cf.Reach, Ballast = cf.Ballast };
                lock (TerrainSession.Lock)
                    n = HeightImport.Apply(store, undo, use, refit ? TerrainSession.TrackCorridorAll(cf.Reach + 1) : null, refit ? settings : null);
                string text = use.Report() + Environment.NewLine + $"Written: {n:N0} samples in {use.Tiles.Count} tile(s){(refit ? ", then cut and fill along the track" : "")}. Edit > Undo takes it back; Ctrl+S saves (with .bak backups).";
                BeginInvoke((Action)(() =>
                {
                    TerrainSession.Done(undo, refit ? "import heights (replace and refit)" : "import heights");
                    message("Heights imported into " + use.Tiles.Count + " tile(s). Ctrl+S saves.", false);
                }));
                plan = null;
                TerrainSession.ImportPreview = null;
                return text;
            });
        }
    }
}
