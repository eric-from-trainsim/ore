// ORE - Other Route Editor
// File: Downloads/DownloadProgram.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-27 16:01 UTC  Created. User: the downloads of the plan view go on in a separate program after ORE is closed.
//                         ORE-Downloads.exe: a small window with how far it is and a Stop button; closing or minimizing the window
//                         puts it in the notification area. It gets height files and map images for the lists in UserData\Downloads
//                         and leaves a route alone as soon as ORE takes its list back.
//   2026-12-28 06:02 UTC  User: one file in five hours. The log tells when a tile starts, how long it took and every try again; the computer does not
//                         //                         go to sleep while a tile is fetched.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using ORE.Heights;
using ORE.Imagery;

namespace ORE.Downloads
{
    public static class DownloadProgram
    {
        /// <summary>ORE.exe and ORE-Downloads.exe start the same library; the name tells which one it is.</summary>
        public static bool IsThis => string.Equals(Path.GetFileName(Environment.ProcessPath ?? ""), DownloadQueue.ProgramName, StringComparison.OrdinalIgnoreCase);

        public static void Run(string[] args)
        {
            var data = DownloadQueue.DataFrom(args);
            if (data == null)
            {
                // Started by hand from ORE's folder: goes on from its own copy.
                var problem = DownloadQueue.Start();
                if (problem != null) MessageBox.Show("The download program did not start:\n" + problem, "ORE downloads", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            ProgramFolders.UseData(data);
            using (var running = DownloadQueue.TryRun())
            {
                if (running == null) { File.WriteAllText(DownloadQueue.ShowFile, ""); return; }
                File.Delete(DownloadQueue.ShowFile);
                DownloadLog.Write(BuildInfo.Title("ORE downloads") + " started");
                using (var worker = new DownloadWorker())
                using (var window = new DownloadWindow(worker))
                {
                    worker.Start();
                    Application.Run(window);
                }
                DownloadLog.Write("ended");
            }
        }
    }

    static class DownloadLog
    {
        static readonly object Lock = new object();
        public static string FilePath => Path.Combine(DownloadQueue.Folder, "ORE-Downloads.txt");

        public static void Write(string text)
        {
            try
            {
                lock (Lock)
                {
                    if (File.Exists(FilePath) && new FileInfo(FilePath).Length > 2 << 20) File.Delete(FilePath);
                    File.AppendAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + text + Environment.NewLine);
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { }
        }
    }

    /// <summary>Gets the files, one tile after the other, on a thread of its own.</summary>
    public sealed class DownloadWorker : IDisposable
    {
        /// <summary>Waiting times before a tile that did not work is tried again (the connection may be down for a while).</summary>
        public static TimeSpan[] Pauses = { TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(30), TimeSpan.FromHours(1) };

        readonly CancellationTokenSource stop = new CancellationTokenSource();
        readonly Dictionary<(string, int, int), (int Tries, DateTime Next)> failed = new Dictionary<(string, int, int), (int, DateTime)>();
        Thread thread;

        // What the window shows.
        public volatile string Route = "", Step = "", Trouble = "";
        public volatile float Progress;
        public volatile int Total, Ready, Wrong;
        /// <summary>Nothing is left to get.</summary>
        public volatile bool Finished;

        public void Start()
        {
            thread = new Thread(Work) { IsBackground = true, Name = "ORE downloads" };
            thread.Start();
        }

        /// <summary>Ends the work and waits a moment for it, so that no half file stays behind.</summary>
        public void Dispose()
        {
            stop.Cancel();
            thread?.Join(5000);
        }

        void Work()
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    if (Next()) continue;
                }
                catch (OperationCanceledException) { }
                catch (Exception error)
                {
                    DownloadLog.Write("Problem: " + error);
                    Trouble = error.Message;
                    stop.Token.WaitHandle.WaitOne(10000);
                }
                stop.Token.WaitHandle.WaitOne(1000);
            }
        }

        /// <summary>One tile. False when there is nothing to do right now.</summary>
        bool Next()
        {
            var routes = DownloadQueue.All();
            var tiles = routes.SelectMany(q => q.Tiles.Where(t => t.Settings >= 0).Select(t => (Queue: q, Tile: t))).ToList();
            bool GivenUp(QueuedRoute q, QueuedTile t) => failed.TryGetValue((q.RoutePath, t.X, t.Z), out var f) && f.Tries > Pauses.Length;
            var open = tiles.Where(p => p.Tile.ToFetch && !GivenUp(p.Queue, p.Tile)).ToList();
            Total = tiles.Count;
            Ready = tiles.Count(p => p.Tile.Fetched);
            Wrong = tiles.Count(p => !p.Tile.Fetched && failed.ContainsKey((p.Queue.RoutePath, p.Tile.X, p.Tile.Z)));
            Finished = open.Count == 0;
            if (Finished) { Step = ""; Progress = 0; return false; }
            var now = DateTime.UtcNow;
            foreach (var (queue, tile) in open)
            {
                if (failed.TryGetValue((queue.RoutePath, tile.X, tile.Z), out var f) && f.Next > now) continue;
                using (var held = DownloadQueue.TryWork(queue.RoutePath))
                {
                    if (held == null) continue;   // ORE is just closing or opening the route
                    if (!DownloadQueue.Waiting(queue.RoutePath)) continue;
                    StayAwake(true);
                    try { Fetch(queue, tile); } finally { StayAwake(false); }
                    return true;
                }
            }
            Step = "waiting to try again";
            Progress = 0;
            return false;
        }

        /// <summary>The computer does not go to sleep by itself in the middle of a tile; the screen may still turn off. For this thread.</summary>
        static void StayAwake(bool on)
        {
            try { SetThreadExecutionState(on ? 0x80000001 : 0x80000000); }
            catch (Exception error) when (error is DllNotFoundException || error is EntryPointNotFoundException) { }
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern uint SetThreadExecutionState(uint state);

        void Fetch(QueuedRoute queue, QueuedTile tile)
        {
            Route = Path.GetFileName(Path.TrimEndingDirectorySeparator(queue.RoutePath));
            Step = "tile " + tile.X + " " + tile.Z;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            DownloadLog.Write(Route + ", tile " + tile.X + " " + tile.Z + ": started");
            using (var cancel = CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
            using (var watch = new System.Threading.Timer(_ => { try { if (!DownloadQueue.Waiting(queue.RoutePath)) cancel.Cancel(); } catch (ObjectDisposedException) { } }, null, 300, 300))
            {
                string problem;
                try { problem = Get(queue, tile, queue.Settings[tile.Settings], cancel.Token); }
                catch (OperationCanceledException) when (cancel.IsCancellationRequested)
                {
                    DownloadLog.Write(Route + ", tile " + tile.X + " " + tile.Z + ": left" + (stop.IsCancellationRequested ? "" : ", ORE has the route open"));
                    return;
                }
                catch (Exception error) { problem = (error is AggregateException a ? a.GetBaseException() : error).Message; }
                DownloadQueue.Mark(queue.RoutePath, tile.X, tile.Z, problem == null, problem);
                var key = (queue.RoutePath, tile.X, tile.Z);
                if (problem == null) failed.Remove(key);
                else
                {
                    var tries = failed.TryGetValue(key, out var f) ? f.Tries + 1 : 1;
                    failed[key] = (tries, DateTime.UtcNow + Pauses[Math.Min(tries, Pauses.Length) - 1]);
                    Trouble = "Tile " + tile.X + " " + tile.Z + ": " + problem;
                }
                DownloadLog.Write(Route + ", tile " + tile.X + " " + tile.Z + ": " + (problem ?? "downloaded") + " (" + clock.Elapsed.ToString(@"h\:mm\:ss") + ")");
            }
        }

        /// <summary>The files of one tile. Returns what is missing, or null.</summary>
        string Get(QueuedRoute queue, QueuedTile tile, QueuedSettings settings, CancellationToken cancel)
        {
            // The route's own origin and imagery offset say which ground a tile covers.
            ORE.Geo.GridOrigin.Use(queue.RoutePath);
            ImageryOffset.Load(queue.RoutePath);
            var name = "tile " + tile.X + " " + tile.Z + ", ";
            var troubles = new List<string>();
            if (settings.Downloads.Count > 0)
            {
                Step = name + "looking for heights";
                using (var library = TileFetch.Library(queue.HeightFolders))
                    TileFetch.Heights(tile.X, tile.Z, settings.Downloads, settings.LidarMetres, library, text => Step = name + text, f => Progress = (float)f, troubles, cancel, text => DownloadLog.Write("  " + text));
                cancel.ThrowIfCancellationRequested();
            }
            var service = settings.Service();
            Step = name + "imagery, " + service.Name;
            using (var fetcher = new ImageryFetcher(ImageryFetcher.CacheFor(settings.CacheRoot, queue.RoutePath, service)))
                if (ImageryBuilder.FetchAsync(service, tile.X, tile.Z, settings.Size, fetcher, cancel, settings.Zoom, f => Progress = (float)f).GetAwaiter().GetResult() == 0)
                    troubles.Add("the service has no imagery here");
            Progress = 0;
            return troubles.Count == 0 ? null : string.Join("; ", troubles.Take(3));
        }
    }

    /// <summary>The program's window and its icon in the notification area.</summary>
    public sealed class DownloadWindow : Form
    {
        readonly DownloadWorker worker;
        readonly Label count = new Label(), step = new Label(), trouble = new Label();
        readonly ProgressBar bar = new ProgressBar { Maximum = 1000 };
        readonly Button hide = new Button { Text = "Hide" }, stop = new Button { Text = "Stop" };
        readonly NotifyIcon tray = new NotifyIcon();
        readonly ToolTip tips = new ToolTip();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 500 };
        bool leaving, told, toldHidden, hadTiles;
        DateTime hiddenDone = DateTime.MaxValue;

        public DownloadWindow(DownloadWorker worker)
        {
            this.worker = worker;
            Text = BuildInfo.Title("ORE downloads");
            AutoScaleMode = AutoScaleMode.Font;
            Font = SystemFonts.MessageBoxFont;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            var icon = Path.Combine(AppContext.BaseDirectory, "Resources", "OpenRailEditor.ico");
            Icon = File.Exists(icon) ? new Icon(icon) : SystemIcons.Application;

            foreach (var label in new[] { count, step, trouble }) { label.AutoSize = false; label.AutoEllipsis = true; label.Dock = DockStyle.Fill; label.TextAlign = ContentAlignment.MiddleLeft; label.UseMnemonic = false; }
            var height = Font.Height;
            var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            foreach (var button in new[] { stop, hide }) { button.AutoSize = true; buttons.Controls.Add(button); }
            bar.Dock = DockStyle.Fill;
            var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(height / 2) };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (var (control, high) in new (Control, float)[] { (count, 1.7f), (step, 1.7f), (bar, 1.5f), (trouble, 2.8f), (buttons, 2.6f) })
            {
                table.RowStyles.Add(new RowStyle(SizeType.Absolute, height * high));
                table.Controls.Add(control);
            }
            Controls.Add(table);
            ClientSize = new Size(height * 30, (int)(height * 11.6f));
            tips.SetToolTip(hide, "The downloads go on; the icon in the notification area brings the window back");
            tips.SetToolTip(stop, "Ends the downloads. The list is kept: the rest is downloaded when the route is opened in ORE");

            hide.Click += (s, e) => Away();
            stop.Click += (s, e) => Leave();
            Resize += (s, e) => { if (WindowState == FormWindowState.Minimized) Away(); };
            tray.Icon = Icon;
            tray.DoubleClick += (s, e) => Back();
            tray.BalloonTipClicked += (s, e) => Back();
            tray.ContextMenuStrip = new ContextMenuStrip();
            tray.ContextMenuStrip.Items.Add("Show", null, (s, e) => Back());
            tray.ContextMenuStrip.Items.Add("Stop", null, (s, e) => Leave());
            tray.Visible = true;
            timer.Tick += (s, e) => Update(DateTime.UtcNow);
            timer.Start();
            Update(DateTime.UtcNow);
        }

        void Leave() { leaving = true; Close(); }

        void Away()
        {
            Hide();
            WindowState = FormWindowState.Normal;
            if (toldHidden || worker.Finished) return;
            toldHidden = true;
            tray.ShowBalloonTip(5000, "ORE downloads", "The downloads go on. Double-click this icon for the window.", ToolTipIcon.Info);
        }

        void Back() { Show(); WindowState = FormWindowState.Normal; Activate(); }

        void Update(DateTime now)
        {
            if (File.Exists(DownloadQueue.ShowFile))
            {
                try { File.Delete(DownloadQueue.ShowFile); } catch (IOException) { }
                Back();
            }
            int total = worker.Total, ready = worker.Ready, wrong = worker.Wrong;
            var done = worker.Finished;
            if (total > 0) hadTiles = true;
            // ORE has taken the list back and does the rest itself.
            else if (done && hadTiles) { Leave(); return; }
            count.Text = total == 0 ? (done ? "No tiles are waiting." : "Reading the list...") : ready + " of " + total + (total == 1 ? " tile" : " tiles") + " downloaded" + (worker.Route.Length > 0 ? ", " + worker.Route : "");
            step.Text = !done ? worker.Step : total == 0 ? "" : "Done. Open the route in ORE to lay the tiles on the terrain, then save.";
            trouble.Text = wrong == 0 ? "" : wrong + (wrong == 1 ? " tile" : " tiles") + " with a problem" + (done ? "" : ", tried again later") + ". Last: " + worker.Trouble;
            bar.Value = Math.Max(0, Math.Min(1000, (int)(done ? (total == 0 ? 0 : 1000) : worker.Progress * 1000)));
            stop.Text = done ? "Close" : "Stop";
            var tip = "ORE downloads: " + ready + " of " + total + (done ? ", done" : "");
            if (tray.Text != tip) tray.Text = tip;
            if (!done) { told = false; hiddenDone = DateTime.MaxValue; return; }
            if (!told)
            {
                told = true;
                if (!Visible && total > 0) tray.ShowBalloonTip(10000, "ORE downloads", ready + " of " + total + " tiles downloaded. Open the route in ORE to lay them on the terrain.", ToolTipIcon.Info);
            }
            // Nothing left to do and nobody looking at it: it ends by itself.
            if (Visible) hiddenDone = DateTime.MaxValue;
            else if (hiddenDone == DateTime.MaxValue) hiddenDone = now.AddSeconds(30);
            else if (now > hiddenDone) Leave();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!leaving && !worker.Finished && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Away(); }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { timer.Dispose(); tray.Visible = false; tray.Dispose(); tips.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
