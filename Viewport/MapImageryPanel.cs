// ORE - Other Route Editor
// File: Viewport/MapImageryPanel.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-21 17:45 UTC  Created (P8 map imagery, build step 5). Tools > Map imagery: area (tile under the pointer, tiles
//   2026-12-22 02:46 UTC  Imagery offset row (north / east metres, Save offset to route) at the service settings.
//                         within N m of the track, a rectangle, every tile with terrain), service (USGS NAIP, Google Maps,
//                         Mapbox, OpenStreetMap or any lat/lon/zoom, XYZ tile or ArcGIS export URL, each with its own key,
//                         zoom offset, size limit and logo trim; import from TSRE's settings.txt), texture size / format, reference
//                         zoom. Check lists the tiles in job order with the images each needs and how many are cached;
//                         Start runs the whole-route job in the background (Pause / Resume / Cancel) and lays each finished
//                         texture on its tile's patches; the whole run is one undo step, Ctrl+S saves the .t files. Use
//                         source repoints the area's imagery patches to another service's saved textures (no download).
//   2026-12-22 17:51 UTC  Saving the route offset reloads the OSM overlay at once; the offset also moves
//                         height imports.
//   2026-12-22 17:52 UTC  Renamed from MapImageryForm: a page of the tabbed tool pane (ToolTabs, user
//                         12-22) instead of its own window; stacks in one column when the pane is narrow.
//   2026-12-23 11:31 UTC  T1: asks RouteAccess first (read-only route).
//   2026-12-23 22:03 UTC  User: WMS services by corner latitude / longitude; a pasted GetMap address becomes a template.
//   2026-12-23 22:36 UTC  User: a key is kept as soon as it is typed or pasted.
//   2026-12-23 22:44 UTC  User: Clear cache button; textures of another size, zoom or address are made again and shown at once; Check says
//                         which Reference zoom fits the texture size.
//   2026-12-23 22:56 UTC  SettingsChanged: values changed in Settings show here at once.
//   2026-12-25 01:45 UTC  Start on a tile that already shows the picture corrects its detail texture (ImageryPatches.FitDetail).
//   2026-12-25 01:59 UTC  Microtex grain tick (user: optional), for Start and Use source.
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-25 03:20 UTC  User: names in the settings.txt import changed.
//   2026-12-25 22:01 UTC  User: the settings.txt import moved to Settings > General; ReloadServices shows what it changed.
//   2026-12-27 04:37 UTC  Choice: the settings shown, for the tile jobs of the plan view; one waits for the other.
//   2026-12-27 20:11 UTC  User: Area starts with the tile under the pointer (Settings > Imagery > Default area).
//   2026-12-27 20:12 UTC  The tile under the pointer is named beside the choice.
//   2026-12-28 22:00 UTC  The offset is not saved while another ORE edits the route.
//   2026-12-30 18:43 UTC  User: no offer of the download program with a Map tab download running. What is left of a job goes to the queue on leaving (ToQueue); start, end and hand-over are in the log. No tile is laid during the save or the questions on leaving.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using ORE.Imagery;
using ORE.Terrain;

namespace ORE
{
    public sealed class MapImageryPanel : UserControl
    {
        readonly Func<(int X, int Z)> hereTile;
        readonly Func<(int X, int Z)> startTile;
        readonly Action<string, bool> message;
        readonly ImageryServiceStore services = new ImageryServiceStore();
        readonly RadioButton rbHere, rbTrack, rbRect, rbAll;
        readonly NumericUpDown numTrack, numX0, numZ0, numX1, numZ1, numZoom, numOffset, numLimit, numTrim, numNorthM, numEastM;
        readonly ComboBox cbService, cbSize, cbFormat;
        readonly TextBox txtUrl, txtKey, report;
        readonly System.Windows.Forms.Timer keyTimer = new System.Windows.Forms.Timer { Interval = 700 };
        readonly CheckBox chkOverwrite, chkKeepPainted, chkMicrotex;
        readonly Button btnCheck, btnStart, btnPause, btnCancel, btnUse, btnSaveService, btnNew, btnRemove, btnFolder, btnClear;
        readonly ProgressBar progress;
        readonly Label status;
        ImageryJob job;
        MstsTerrainStore.Snapshot jobUndo;
        int jobLaid;
        /// <summary>The settings of the running job, and its tiles that are laid.</summary>
        ImageryChoice jobChoice;
        readonly HashSet<(int X, int Z)> jobHandled = new HashSet<(int X, int Z)>();
        /// <summary>Tiles that came in during the save or the questions on leaving; laid after it.</summary>
        readonly List<Action> jobLate = new List<Action>();
        readonly System.Windows.Forms.Timer lateTimer = new System.Windows.Forms.Timer { Interval = 300 };
        bool filling;

        public MapImageryPanel(Func<(int X, int Z)> hereTile, Func<(int X, int Z)> startTile, Action<string, bool> message)
        {
            this.hereTile = hereTile; this.startTile = startTile; this.message = message;
            Dock = DockStyle.Fill;
            AutoScroll = true;
            Font = new Font("Segoe UI", 9f);
            var set = EditorSettings.Current;
            try { services.Load(); } catch (Exception e) { OreLog.Step("Map imagery: services: " + e.Message); }

            var top = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(6) };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45)); top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));

            // Area
            var area = new GroupBox { Text = "Area", Dock = DockStyle.Fill, AutoSize = true };
            var af = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
            rbHere = new RadioButton { Text = "Tile under the pointer", AutoSize = true };
            ToolTabs.FollowTile(rbHere, hereTile);
            var trackRow = Row();
            rbTrack = new RadioButton { Text = "Tiles within", AutoSize = true };
            numTrack = Num(0, 50000, (decimal)Math.Max(0, set.GetFloat("imageryTrackArea", 1000f)), 0, 70);
            trackRow.Controls.AddRange(new Control[] { rbTrack, numTrack, Lbl("m of the track") });
            var rectRow = Row();
            rbRect = new RadioButton { Text = "Tiles x", AutoSize = true };
            var (hx, hz) = Safe(hereTile);
            numX0 = Num(-16384, 16384, hx, 0, 62); numZ0 = Num(-16384, 16384, hz, 0, 62); numX1 = Num(-16384, 16384, hx, 0, 62); numZ1 = Num(-16384, 16384, hz, 0, 62);
            rectRow.Controls.AddRange(new Control[] { rbRect, numX0, Lbl("z"), numZ0, Lbl("to x"), numX1, Lbl("z"), numZ1 });
            rbAll = new RadioButton { Text = "Every tile with terrain", AutoSize = true };
            var radios = new[] { rbHere, rbTrack, rbRect, rbAll };
            foreach (var rb in radios) rb.CheckedChanged += (s, e) => { if (((RadioButton)s).Checked) foreach (var o in radios) if (o != s) o.Checked = false; };
            var areaKey = set.GetString("imageryArea", "pointer").ToLowerInvariant();
            (areaKey == "pointer" ? rbHere : areaKey == "track" ? rbTrack : areaKey == "rectangle" ? rbRect : rbAll).Checked = true;
            chkOverwrite = new CheckBox { Text = "Make textures again where they exist", AutoSize = true };
            chkKeepPainted = new CheckBox { Text = "Keep patches painted with other textures", AutoSize = true, Checked = set.GetBool("imageryKeepPainted", true) };
            af.Controls.AddRange(new Control[] { rbHere, trackRow, rectRow, rbAll, chkOverwrite, chkKeepPainted });
            area.Controls.Add(af);

            // Service
            var svc = new GroupBox { Text = "Service", Dock = DockStyle.Fill, AutoSize = true };
            var sf = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true };
            cbService = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
            cbService.SelectedIndexChanged += (s, e) => ShowService();
            txtUrl = new TextBox { Width = 330 };
            new ToolTip().SetToolTip(txtUrl, "Static image: {lat} {lon} {zoom} {res}; tiles: {x} {y} {z}; ArcGIS export: {xmin} {ymin} {xmax} {ymax} {width} {height}; WMS by corners in degrees: {minlat} {minlon} {maxlat} {maxlon} {width} {height}; {key} = the key below.\r\nA WMS GetMap address with numbers in it can be pasted as it is: its BBOX, WIDTH and HEIGHT become placeholders.");
            txtUrl.Leave += (s, e) =>
            {
                var template = ImageryService.TemplateOf(txtUrl.Text);
                if (template == txtUrl.Text.Trim()) return;
                txtUrl.Text = template;
                status.Text = "BBOX, WIDTH and HEIGHT replaced by placeholders. Save service keeps it.";
            };
            txtKey = new TextBox { Width = 330, UseSystemPasswordChar = true };
            new ToolTip().SetToolTip(txtKey, "Kept as soon as you stop typing, in " + services.KeysPath);
            keyTimer.Tick += (s, e) => KeepKey();
            txtKey.TextChanged += (s, e) => { keyTimer.Stop(); keyTimer.Start(); };
            txtKey.Leave += (s, e) => KeepKey();
            Disposed += (s, e) => keyTimer.Dispose();
            numOffset = Num(-5, 5, 0, 0, 50); numLimit = Num(64, 8192, 640, 0, 70); numTrim = Num(0, 200, 0, 0, 50);
            var nums = Row(); nums.Controls.AddRange(new Control[] { Lbl("Zoom offset"), numOffset, Lbl("Size limit"), numLimit, Lbl("Trim"), numTrim });
            btnSaveService = Btn("Save service", "Keep the URL, key, zoom offset, size limit and trim (keys go to ImageryKeys.ini)", SaveService);
            btnNew = Btn("New", "Add a service (copy of the one shown)", NewService);
            btnRemove = Btn("Remove", "Remove this service", RemoveService);
            var sb = Row(); sb.Controls.AddRange(new Control[] { btnSaveService, btnNew, btnRemove });
            numNorthM = Num(-2000, 2000, (decimal)ImageryOffset.NorthM, 1, 70); numEastM = Num(-2000, 2000, (decimal)ImageryOffset.EastM, 1, 70);
            var offsets = Row(); offsets.Controls.AddRange(new Control[] { Lbl("Lat (north) m"), numNorthM, Lbl("Lon (east) m"), numEastM,
                Btn("Save offset to route", "Move the imagery north / east by these metres on the ground; saved in this route's ORE-route.ini [Imagery] (all services)", SaveOffset) });
            AddRow(sf, "Service", cbService); AddRow(sf, "URL", txtUrl); AddRow(sf, "Key", txtKey); AddRow(sf, "", nums); AddRow(sf, "", sb);
            AddRow(sf, "Imagery offset", offsets);
            svc.Controls.Add(sf);
            top.Controls.Add(area, 0, 0); top.Controls.Add(svc, 1, 0);

            // Texture
            var tex = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6, 0, 6, 0) };
            cbSize = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 80 }; cbSize.Items.AddRange(new object[] { "2048", "4096", "8192" });
            cbSize.SelectedItem = set.GetString("imagerySize", "2048"); if (cbSize.SelectedIndex < 0) cbSize.SelectedIndex = 0;
            cbFormat = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 70 }; cbFormat.Items.AddRange(new object[] { "dds", "ace", "png" });
            cbFormat.SelectedItem = set.GetString("imageryFormat", "dds").ToLowerInvariant(); if (cbFormat.SelectedIndex < 0) cbFormat.SelectedIndex = 0;
            cbFormat.SelectedIndexChanged += (s, e) => { if ((string)cbFormat.SelectedItem == "png") status.Text = "png: ORTS only, uncompressed (about 4x the memory of dds), no Snow folder fallback."; };
            numZoom = Num(10, 21, set.GetInt("imageryZoom", 17), 0, 50);
            chkMicrotex = new CheckBox { Text = "Microtex grain", AutoSize = true, Checked = set.GetBool("imageryMicrotex", true), Margin = new Padding(6, 5, 3, 0) };
            new ToolTip().SetToolTip(chkMicrotex, "Draw the route's fine ground grain (microtex) over the imagery. For imagery already on the ground: change it, then Use source (no download).");
            btnFolder = Btn("Cache folder", "Open the folder with the downloaded images", OpenCache);
            btnClear = Btn("Clear cache...", "Delete the downloaded images of this service or of all services for this route. Textures in TERRTEX stay.", ClearCache);
            tex.Controls.AddRange(new Control[] { Lbl("Texture"), cbSize, Lbl("px"), cbFormat, Lbl("Reference zoom"), numZoom, chkMicrotex, btnFolder, btnClear });

            // Buttons
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6, 0, 6, 0) };
            btnCheck = Btn("Check", "List the area's tiles in job order: images needed, how many are cached, textures already saved", Check);
            btnStart = Btn("Start", "Download, stitch and warp a texture for every tile, then lay it on the tile's patches (one undo step)", StartJob);
            btnPause = Btn("Pause", "Pause or resume the job", () => { if (job == null) return; job.Paused = !job.Paused; btnPause.Text = job.Paused ? "Resume" : "Pause"; });
            btnUse = Btn("Use source", "Repoint the area's imagery patches to this service's saved textures (no download)", UseSource);
            buttons.Controls.AddRange(new Control[] { btnCheck, btnStart, btnPause, btnUse });

            var bottom = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 3, Height = 30, Padding = new Padding(6, 2, 6, 2) };
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200)); bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            status = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Text = "Choose an area and a service, then Check or Start." };
            progress = new ProgressBar { Dock = DockStyle.Fill, Maximum = 1000 };
            btnCancel = new Button { Text = "Cancel", AutoSize = true, Enabled = false };
            btnCancel.Click += (s, e) => job?.Cancel();
            bottom.Controls.Add(status, 0, 0); bottom.Controls.Add(progress, 1, 0); bottom.Controls.Add(btnCancel, 2, 0);

            report = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font("Consolas", 9f) };
            Controls.Add(report); Controls.Add(bottom); Controls.Add(buttons); Controls.Add(tex); Controls.Add(top);
            ToolTabs.FitToWidth(this, top, 45, report);
            // The job goes on when another page is shown or the pane is closed; it ends with the editor.
            Disposed += (s, e) => { job?.Cancel(); lateTimer.Dispose(); };
            lateTimer.Tick += (s, e) => { if (!TileJobs.Hold) { lateTimer.Stop(); LayLate(); } };
            FillServices(set.GetString("imagerySource", "USGS NAIP"));
            UpdateButtons();
        }

        /// <summary>Route-level imagery offset (metres): saved to ORE-route.ini [Imagery] and used by every service.</summary>
        void SaveOffset()
        {
            var routePath = TerrainSession.RoutePath;
            if (routePath == null) { status.Text = "No route open."; return; }
            if (ORE.Formats.RouteLock.Blocked) { status.Text = ORE.Formats.RouteAccess.Message + " " + ORE.Formats.RouteAccess.HowTo; return; }
            ImageryOffset.Save(routePath, (float)numNorthM.Value, (float)numEastM.Value);
            Orts.Viewer3D.OsmOverlay.Clear();
            status.Text = "Offset (imagery, OSM overlay, height imports) saved for this route: north " + numNorthM.Value.ToString("0.#") + " m, east " + numEastM.Value.ToString("0.#") + " m. The OSM overlay reloads now; run Map imagery or Import heights again on the tiles to apply it there.";
        }

        static FlowLayoutPanel Row() => new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        static Label Lbl(string t) => new Label { Text = t, AutoSize = true, Margin = new Padding(3, 6, 3, 0) };
        static NumericUpDown Num(decimal min, decimal max, decimal value, int decimals, int width) =>
            new NumericUpDown { Minimum = min, Maximum = max, Value = Math.Max(min, Math.Min(max, value)), DecimalPlaces = decimals, Width = width };
        static void AddRow(TableLayoutPanel t, string label, Control c) { t.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(3, 6, 3, 0) }); t.Controls.Add(c); }
        static Button Btn(string text, string tip, Action click)
        {
            var b = new Button { Text = text, AutoSize = true };
            new ToolTip().SetToolTip(b, tip);
            b.Click += (s, e) => click();
            return b;
        }
        static (int, int) Safe(Func<(int X, int Z)> f) { try { return f(); } catch { return (0, 0); } }

        void UpdateButtons()
        {
            bool busy = job != null;
            btnCheck.Enabled = !busy; btnStart.Enabled = !busy; btnUse.Enabled = !busy;
            btnPause.Enabled = busy; btnCancel.Enabled = busy;
            btnClear.Enabled = !busy;
            btnSaveService.Enabled = btnNew.Enabled = btnRemove.Enabled = !busy;
        }

        void Log(string line)
        {
            if (InvokeRequired) { try { BeginInvoke((Action)(() => Log(line))); } catch { } return; }
            report.AppendText(line + Environment.NewLine);
        }

        // ------------------------------------------------------------------ services

        /// <summary>The list of services was changed outside this page (Settings > General > Import TSRE settings).</summary>
        public void ReloadServices()
        {
            keyTimer.Stop();
            var shown = ShownService?.Name;
            try { services.Load(); } catch (Exception e) { OreLog.Step("Map imagery: services: " + e.Message); }
            FillServices(shown);
        }

        /// <summary>Settings were changed: take over the changed starting values; the rest stays as chosen here. A running job keeps its own.</summary>
        public void SettingsChanged(ICollection<string> changed)
        {
            var set = EditorSettings.Current;
            if (changed.Contains("imagerySource") && services.Find(set.GetString("imagerySource", "")) is ImageryService service && cbService.Items.Contains(service)) cbService.SelectedItem = service;
            if (changed.Contains("imagerySize")) cbSize.SelectedItem = set.GetString("imagerySize", "2048");
            if (changed.Contains("imageryFormat")) cbFormat.SelectedItem = set.GetString("imageryFormat", "dds").ToLowerInvariant();
            if (changed.Contains("imageryZoom")) numZoom.Value = Math.Max(numZoom.Minimum, Math.Min(numZoom.Maximum, set.GetInt("imageryZoom", 17)));
            if (changed.Contains("imageryTrackArea")) numTrack.Value = Math.Max(numTrack.Minimum, Math.Min(numTrack.Maximum, (decimal)set.GetFloat("imageryTrackArea", 1000f)));
            if (changed.Contains("imageryKeepPainted")) chkKeepPainted.Checked = set.GetBool("imageryKeepPainted", true);
            if (changed.Contains("imageryMicrotex")) chkMicrotex.Checked = set.GetBool("imageryMicrotex", true);
            if (changed.Contains("imageryArea"))
            {
                var area = set.GetString("imageryArea", "pointer").ToLowerInvariant();
                (area == "pointer" ? rbHere : area == "track" ? rbTrack : area == "rectangle" ? rbRect : rbAll).Checked = true;
            }
        }

        void FillServices(string select)
        {
            filling = true;
            cbService.Items.Clear();
            foreach (var s in services.Services) cbService.Items.Add(s);
            filling = false;
            var pick = services.Find(select ?? "") ?? services.Services.FirstOrDefault();
            cbService.SelectedItem = pick;
            ShowService();
        }

        ImageryService ShownService => cbService.SelectedItem as ImageryService;

        void ShowService()
        {
            if (filling) return;
            var s = ShownService;
            if (s == null) return;
            txtUrl.Text = s.Url; txtKey.Text = s.Key ?? "";
            numOffset.Value = Math.Max(numOffset.Minimum, Math.Min(numOffset.Maximum, s.ZoomOffset));
            numLimit.Value = Math.Max(numLimit.Minimum, Math.Min(numLimit.Maximum, s.SizeLimit));
            numTrim.Value = Math.Max(numTrim.Minimum, Math.Min(numTrim.Maximum, s.Trim));
            status.Text = s.Name + ": " + (s.Kind == ImageryRequestKind.Export ? "ArcGIS export" : s.Kind == ImageryRequestKind.Corners ? "WMS by corners (zoom not used)" : s.Kind == ImageryRequestKind.Tiles ? "map tiles" : "static images") +
                          (s.NeedsKey && string.IsNullOrEmpty(s.Key) ? " - needs a key" : "") + (s.Use == ImageryUse.Overlay ? " (meant for View > OSM overlay)" : "");
        }

        /// <summary>The service as edited on screen (not yet saved).</summary>
        ImageryService Edited()
        {
            var s = ShownService?.Clone() ?? new ImageryService { Name = "Custom" };
            s.Url = ImageryService.TemplateOf(txtUrl.Text); s.Key = txtKey.Text.Trim();
            s.ZoomOffset = (int)numOffset.Value; s.SizeLimit = (int)numLimit.Value; s.Trim = (int)numTrim.Value;
            return s;
        }

        /// <summary>User 2026-12-23 (keys were gone): a typed or pasted key is kept without pressing Save service.</summary>
        void KeepKey()
        {
            keyTimer.Stop();
            var s = ShownService;
            var key = txtKey.Text.Trim();
            if (s == null || (s.Key ?? "") == key) return;
            s.Key = key;
            try { services.SaveKeys(); status.Text = "Key of " + s.Name + (key.Length > 0 ? " kept." : " removed."); }
            catch (Exception ex) { status.Text = "Key not kept: " + ex.Message; }
        }

        void SaveService()
        {
            var s = ShownService;
            if (s == null) return;
            var e = Edited();
            s.Url = e.Url; s.Key = e.Key; s.ZoomOffset = e.ZoomOffset; s.SizeLimit = e.SizeLimit; s.Trim = e.Trim;
            try { services.Save(); status.Text = s.Name + " saved."; } catch (Exception ex) { status.Text = "Save failed: " + ex.Message; }
        }

        void NewService()
        {
            var name = AskText("Name of the new service:", "Custom");
            if (string.IsNullOrWhiteSpace(name)) return;
            if (services.Find(name) != null && string.Equals(services.Find(name).Name, name, StringComparison.OrdinalIgnoreCase)) { status.Text = "A service with that name exists."; return; }
            var s = Edited(); s.Name = name.Trim(); s.Use = ImageryUse.Imagery;
            services.Services.Add(s);
            try { services.Save(); } catch (Exception ex) { status.Text = "Save failed: " + ex.Message; }
            FillServices(s.Name);
        }

        void RemoveService()
        {
            var s = ShownService;
            if (s == null || services.Services.Count <= 1) return;
            if (MessageBox.Show(this, "Remove " + s.Name + "? Saved textures stay in TERRTEX.", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            services.Services.Remove(s);
            try { services.Save(); } catch (Exception ex) { status.Text = "Save failed: " + ex.Message; }
            FillServices(null);
        }

        string AskText(string prompt, string value)
        {
            using var f = new Form { Text = Text, Size = new Size(360, 140), FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false };
            var l = new Label { Text = prompt, Left = 10, Top = 10, AutoSize = true };
            var t = new TextBox { Text = value, Left = 10, Top = 32, Width = 320 };
            var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Left = 174, Top = 62 };
            var no = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = 256, Top = 62 };
            f.Controls.AddRange(new Control[] { l, t, ok, no }); f.AcceptButton = ok; f.CancelButton = no;
            return f.ShowDialog(this) == DialogResult.OK ? t.Text : null;
        }

        string CacheRoot
        {
            get { var c = EditorSettings.Current.GetString("imageryCacheFolder", ""); return string.IsNullOrWhiteSpace(c) ? ImageryJob.DefaultCacheRoot : c; }
        }

        void ClearCache()
        {
            var service = ShownService;
            if (service == null || TerrainSession.RoutePath == null) { status.Text = "No route is open."; return; }
            var own = ImageryFetcher.CacheFor(CacheRoot, TerrainSession.RoutePath, service);
            var all = Path.GetDirectoryName(own);
            var (n, bytes) = ImageryCache.Measure(own);
            var (nAll, bytesAll) = ImageryCache.Measure(all);
            if (nAll == 0) { status.Text = "No downloaded images for this route."; return; }
            string Text1(int count, long size) => string.Format(CultureInfo.InvariantCulture, "{0} image(s), {1:0.0} MB", count, size / 1048576.0);
            var answer = MessageBox.Show(this, "Delete downloaded images of this route?\r\n\r\nYes: only " + service.Name + " (" + Text1(n, bytes) + ")\r\nNo: all services (" + Text1(nAll, bytesAll) +
                ")\r\n\r\nTextures already made stay in TERRTEX. Images needed again are downloaded again; services with a key count that as new requests.", "Clear cached images", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button3);
            if (answer != DialogResult.Yes && answer != DialogResult.No) return;
            var (gone, freed) = ImageryCache.Clear(answer == DialogResult.Yes ? own : all);
            Orts.Viewer3D.OsmOverlay.Clear();
            status.Text = "Deleted " + Text1(gone, freed) + ".";
        }

        void OpenCache()
        {
            try
            {
                var f = ShownService != null && TerrainSession.RoutePath != null ? ImageryFetcher.CacheFor(CacheRoot, TerrainSession.RoutePath, ShownService) : CacheRoot;
                if (!Directory.Exists(f)) f = CacheRoot;
                Directory.CreateDirectory(f);
                Process.Start(new ProcessStartInfo { FileName = f, UseShellExecute = true });
            }
            catch (Exception ex) { status.Text = ex.Message; }
        }

        // ------------------------------------------------------------------ area

        List<(int X, int Z)> AreaTiles(MstsTerrainStore store)
        {
            var set = new HashSet<(int, int)>();
            if (rbHere.Checked) set.Add(Safe(hereTile));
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
                foreach (var t in store.LoadedTiles) set.Add((t.TileX, t.TileZ));
            }
            else
            {
                double n = (double)numTrack.Value;
                var corridor = TerrainSession.TrackCorridorAll(1);
                if (corridor.Count == 0) throw new InvalidOperationException("no track lines (is the track database loaded?)");
                int r = (int)Math.Ceiling(n / 2048) + 1;
                foreach (var (a, b) in corridor.All)
                    foreach (var p in new[] { a, b })
                    {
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
            }
            // Imagery is laid on terrain, so only tiles that have it (on disk or created this session).
            set.RemoveWhere(t => !TerrainTile.Exists(store.TilesFolder, t.Item1, t.Item2) && store.Tile(t.Item1, t.Item2) == null);
            return set.ToList();
        }

        ImageryFormat Format => ImageryTextures.ParseFormat((string)cbFormat.SelectedItem);

        bool Prepare(out MstsTerrainStore store, out List<(int X, int Z)> tiles, out ImageryService service)
        {
            store = TerrainSession.Store; tiles = null; service = Edited();
            if (store == null || TerrainSession.RoutePath == null) { status.Text = "The route's terrain is not loaded."; return false; }
            if (string.IsNullOrWhiteSpace(service.Url)) { status.Text = "The service has no URL."; return false; }
            if (service.NeedsKey && string.IsNullOrEmpty(service.Key)) { status.Text = service.Name + " needs a key (type it, then Save service)."; return false; }
            if (Format == ImageryFormat.Png && !OperatingSystem.IsWindows()) { status.Text = "png needs Windows."; return false; }
            try { tiles = AreaTiles(store); } catch (Exception ex) { status.Text = "Area: " + ex.Message; return false; }
            if (tiles.Count == 0) { status.Text = "No terrain tiles in the area."; return false; }
            return true;
        }

        /// <summary>The settings as shown, for a tile of the plan view's queue.</summary>
        public ImageryChoice Choice()
        {
            var service = Edited();
            return new ImageryChoice
            {
                Service = service, Size = int.Parse((string)cbSize.SelectedItem, CultureInfo.InvariantCulture), Zoom = (int)numZoom.Value, Format = Format, CacheRoot = CacheRoot,
                KeepPainted = chkKeepPainted.Checked, Microtex = chkMicrotex.Checked,
                Problem = string.IsNullOrWhiteSpace(service.Url) ? "the service has no URL" : service.NeedsKey && string.IsNullOrEmpty(service.Key) ? service.Name + " needs a key" : null,
            };
        }

        public bool Working => job != null;

        /// <summary>Tiles the running job still has to do; those without a picture are not tried again.</summary>
        List<(int X, int Z)> Left() => job == null ? new List<(int X, int Z)>() : job.Tiles.Where(t => !jobHandled.Contains(t) && !job.FailedTiles.ContainsKey(t)).ToList();
        public int TilesLeft => Left().Count;

        /// <summary>ORE closes or reopens the route: the job ends and the rest of its tiles joins the plan view's queue.</summary>
        public void ToQueue()
        {
            if (job == null) return;
            var left = Left();
            var choice = jobChoice;
            job.Cancel();
            jobLate.Clear();
            FinishJob();
            TileJobs.AddImagery(left, choice);
            OreLog.Step("Map imagery: " + left.Count + " tiles go to the queue");
        }

        void Late(Action what) { jobLate.Add(what); lateTimer.Start(); }

        void LayLate()
        {
            var late = jobLate.ToList();
            jobLate.Clear();
            foreach (var what in late) what();
        }

        // ------------------------------------------------------------------ check, start, use source

        void Check()
        {
            if (!Prepare(out var store, out var tiles, out var service)) return;
            var routePath = TerrainSession.RoutePath;
            var start = Safe(startTile);
            int zoom = (int)numZoom.Value;
            var cacheRoot = CacheRoot;
            var format = Format;
            int size = int.Parse((string)cbSize.SelectedItem, CultureInfo.InvariantCulture);
            report.Clear();
            status.Text = "Checking...";
            Task.Run(() =>
            {
                var sb = new StringBuilder();
                try
                {
                    var ordered = ImageryJob.Order(routePath, tiles, start);
                    var terrTex = ImageryTextures.TerrTexFolder(routePath);
                    using var fetcher = new ImageryFetcher(ImageryFetcher.CacheFor(cacheRoot, routePath, service));
                    var record = new ImageryRecord(fetcher.CacheFolder);
                    var settings = ImageryRecord.Settings(service, size, zoom);
                    int total = 0, cached = 0, saved = 0, old = 0;
                    sb.AppendLine($"{service.Name}: {ordered.Count} tile(s), job order (largest .w first, then outward from {start.Item1} {start.Item2}; tiles without .w last)");
                    sb.AppendLine("  tile x  tile z  file       images cached  saved");
                    foreach (var (x, z) in ordered)
                    {
                        var plan = ImageryPlanner.Plan(service, new TileFootprint(x, z), zoom, size);
                        int c = plan.Requests.Count(fetcher.IsCached);
                        var file = Path.Combine(terrTex, ImageryTextures.FileName(x, z, service.Slug, format));
                        bool has = File.Exists(file), current = record.IsCurrent(file, settings, size);
                        total += plan.Requests.Count; cached += c; if (has) saved++; if (has && !current) old++;
                        sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "  {0,6}  {1,6}  {2}  {3,6} {4,6}  {5}", x, z, TerrainTile.NameOf(x, z), plan.Requests.Count, c, !has ? "" : current ? "yes" : "yes, other settings: made again"));
                        if (sb.Length > 400000) { sb.AppendLine("  ..."); break; }
                    }
                    var one = ImageryPlanner.Plan(service, new TileFootprint(ordered[0].X, ordered[0].Z), zoom, size);
                    sb.AppendLine();
                    sb.AppendLine($"Images: {total} ({cached} cached, {total - cached} to download); textures already saved: {saved}{(old > 0 ? $", {old} of them with other settings (Start makes them again)" : "")}.");
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "Source pixels at zoom {0}: {1:0.00} m; texture {2} px = {3:0.00} m per pixel.", one.PixelZoom, one.MetresPerPixelHere, size, 2048.0 / size));
                    int fit = ImageryPlanner.ZoomFor(new TileFootprint(ordered[0].X, ordered[0].Z).Centre.Lat, size);
                    if (service.Kind != ImageryRequestKind.Corners && zoom < fit)
                        sb.AppendLine($"The texture can hold more: Reference zoom {fit} gives {size} px its full detail (where {service.Name} has it), with more images to download.");
                    else if (service.Kind != ImageryRequestKind.Corners && zoom > fit && size < 8192)
                        sb.AppendLine($"The images hold more than the texture: choose {size * 2} px, or Reference zoom {fit} for fewer downloads.");
                    sb.AppendLine("First request: " + service.SafeText(one.Requests.FirstOrDefault()?.Url ?? "(none)"));
                }
                catch (Exception ex) { sb.AppendLine("Check failed: " + ex.Message); }
                try { BeginInvoke((Action)(() => { report.Text = sb.ToString(); status.Text = "Check done."; })); } catch { }
            });
        }

        void StartJob()
        {
            if (ORE.Formats.RouteAccess.ReadOnly) { status.Text = ORE.Formats.RouteAccess.Message; return; }
            if (TileJobs.Count > 0) { status.Text = "The plan view's tile jobs are running; try again when they are done."; return; }
            if (!Prepare(out var store, out var tiles, out var service)) return;
            int size = int.Parse((string)cbSize.SelectedItem, CultureInfo.InvariantCulture);
            if (!FlatDetailReady()) return;
            job = new ImageryJob(service, TerrainSession.RoutePath, tiles, Safe(startTile), size, Format, CacheRoot, (int)numZoom.Value) { Overwrite = chkOverwrite.Checked };
            var running = job;
            jobUndo = new MstsTerrainStore.Snapshot(store);
            jobLaid = 0;
            jobHandled.Clear(); jobLate.Clear();
            jobChoice = new ImageryChoice { Service = service, Size = size, Zoom = (int)numZoom.Value, Format = Format, CacheRoot = CacheRoot, KeepPainted = chkKeepPainted.Checked, Microtex = chkMicrotex.Checked, Overwrite = chkOverwrite.Checked };
            bool keepPainted = chkKeepPainted.Checked, microtex = chkMicrotex.Checked;
            report.Clear();
            Log($"{service.Name}: {job.Tiles.Count} tile(s), {size} px {Format.ToString().ToLowerInvariant()}, cache {job.CacheFolder}");
            OreLog.Step($"Map imagery: started, {job.Tiles.Count} tiles, {service.Name}, {size} px");
            if (job.Tiles.Count > 1)
            {
                Log("ORE need not stay open for this: when you close it, it asks whether ORE-Downloads.exe shall go on.");
                message?.Invoke(job.Tiles.Count + " tiles: you can close ORE meanwhile, the download program can go on", false);
            }
            job.Message += Log;
            job.Progress += (done, total, part) => { try { BeginInvoke((Action)(() => { progress.Value = Math.Max(0, Math.Min(1000, (int)((done + part) * 1000.0 / Math.Max(1, total)))); status.Text = $"Tile {Math.Min(total, done + 1)} of {total}"; })); } catch { } };
            job.TileReady += (x, z, name, result) => { try { BeginInvoke((Action)(() => LayIt(x, z, name, result != null))); } catch { } };
            UpdateButtons();
            void LayIt(int x, int z, string name, bool made)
            {
                if (job != running) return;
                if (TileJobs.Hold) { Late(() => LayIt(x, z, name, made)); return; }
                LayOnTile(x, z, name, keepPainted, microtex, made);
                jobHandled.Add((x, z));
            }
            void End()
            {
                if (job != running) return;
                if (TileJobs.Hold) Late(End); else FinishJob();
            }
            running.RunAsync().ContinueWith(t =>
            {
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (t.Exception != null) Log("Job failed: " + t.Exception.GetBaseException().Message);
                        End();
                    }));
                }
                catch { }
            });
        }

        /// <summary>Without microtex the tiles name an even grey texture, which has to be in TERRTEX first.</summary>
        bool FlatDetailReady()
        {
            if (chkMicrotex.Checked) return true;
            if (ORE.Formats.RouteAccess.ReadOnly) { status.Text = ORE.Formats.RouteAccess.Message; return false; }
            try { ImageryPatches.EnsureFlatDetail(ImageryTextures.TerrTexFolder(TerrainSession.RoutePath)); return true; }
            catch (Exception ex) { status.Text = TerrainShader.FlatDetail + " could not be written: " + ex.Message; return false; }
        }

        void LayOnTile(int x, int z, string texture, bool keepPainted, bool microtex, bool made)
        {
            // The 3D view keeps the textures it has read: a file made again has to be read again.
            if (made) Orts.Viewer3D.TerrainViewer.EditorTextures.Enqueue(Path.GetFileNameWithoutExtension(texture));
            var store = TerrainSession.Store;
            if (store == null || jobUndo == null) return;
            int n;
            bool again = false;
            lock (TerrainSession.Lock)
            {
                var tile = store.Tile(x, z);
                if (tile == null) { Log($"{x} {z}: no terrain tile; texture kept in TERRTEX only."); return; }
                if (string.Equals(ImageryPatches.CurrentImagery(tile), texture, StringComparison.OrdinalIgnoreCase) && keepPainted) again = true;
                n = again ? ImageryPatches.FitDetail(jobUndo, tile, microtex) : ImageryPatches.Apply(jobUndo, tile, texture, overwritePainted: !keepPainted, microtex);
            }
            if (n > 0) jobLaid++;
            if (n > 0 || made) TerrainSession.Refresh(new[] { (x, z) });
        }

        void FinishJob()
        {
            var undo = jobUndo;
            jobUndo = null;
            if (undo != null && !undo.Empty)
            {
                TerrainSession.Done(undo, "map imagery (" + jobLaid + " tiles)");
                message?.Invoke($"Map imagery laid on {jobLaid} tile(s); Ctrl+S saves the .t files, Ctrl+Z undoes it", false);
            }
            OreLog.Step("Map imagery: ended, " + jobLaid + " tiles laid");
            job = null;
            btnPause.Text = "Pause";
            progress.Value = 0;
            status.Text = "Done. " + (jobLaid > 0 ? jobLaid + " tile(s) changed (one undo step); Ctrl+S saves." : "No tile changed.");
            UpdateButtons();
        }

        void UseSource()
        {
            if (!Prepare(out var store, out var tiles, out var service)) return;
            if (!FlatDetailReady()) return;
            var terrTex = ImageryTextures.TerrTexFolder(TerrainSession.RoutePath);
            var undo = new MstsTerrainStore.Snapshot(store);
            int changed = 0, missing = 0;
            lock (TerrainSession.Lock)
                foreach (var (x, z) in tiles)
                {
                    var saved = ImageryTextures.SavedFor(terrTex, x, z)
                        .FirstOrDefault(f => string.Equals(Path.GetFileNameWithoutExtension(f), ImageryTextures.BaseName(x, z, service.Slug), StringComparison.OrdinalIgnoreCase));
                    if (saved == null) { missing++; continue; }
                    var name = Path.GetExtension(saved).Equals(".png", StringComparison.OrdinalIgnoreCase) ? saved : Path.ChangeExtension(saved, ".ace");
                    var tile = store.Tile(x, z);
                    if (tile == null) continue;
                    if (ImageryPatches.UseSource(undo, tile, name, chkMicrotex.Checked) > 0) changed++;
                }
            if (TerrainSession.Done(undo, "imagery source " + service.Name))
                message?.Invoke($"Imagery source {service.Name} on {changed} tile(s)", false);
            status.Text = $"{service.Name}: {changed} tile(s) repointed" + (missing > 0 ? $", {missing} without a saved {service.Name} texture (Start makes them)" : "") + ".";
        }
    }
}
