// ORE - Other Route Editor
// File: OnlineFiles.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-24 18:51 UTC  Created (user: Packerland in Dropbox loaded very slowly). Dropbox and OneDrive can keep files online-only:
//                         the name is in the folder, the content is downloaded when a program opens it, one file at a
//                         time. ORE says so when a route has such files, and downloads the .w files several at a time on
//                         threads of their own before the signals of the whole route are read.
//   2026-12-24 18:56 UTC  User: fail fast and go on with the next file. A download that takes over 15 s is left behind and the
//                         next file starts; the files nearest the camera come first; the signals are read after 30 s with
//                         the files that are here (CopyLocalWorld) and once more when the other downloads are done.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace ORE
{
    /// <summary>Files that a cloud folder (Dropbox, OneDrive ...) keeps online only.</summary>
    public static class OnlineFiles
    {
        // Offline, RecallOnOpen, RecallOnDataAccess: set by Windows and the cloud program on a file whose content is not here.
        const int NotHere = 0x1000 | 0x40000 | 0x400000;
        const int DownloadThreads = 8;
        const int MaxLeftBehind = 24;

        /// <summary>A download that takes longer is left behind, and the next file starts.</summary>
        internal static int FileLimitMs = 15000;

        /// <summary>The signals are read for the first time after this, with the files that are here by then.</summary>
        internal static int FirstScanMs = 30000;

        /// <summary>Reads a file to its end, which makes the cloud program download it (replaced in tests).</summary>
        internal static Action<string> ReadFile = path =>
        {
            var buffer = new byte[65536];
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                while (stream.Read(buffer, 0, buffer.Length) > 0) { }
        };

        static volatile bool Stopped;

        /// <summary>From the attributes in the folder listing: the file is not opened, so nothing is downloaded.</summary>
        public static bool IsOnlineOnly(FileSystemInfo file) => IsOnlineOnly(file.Attributes, () => file.LinkTarget);

        /// <param name="target">Where a link points to, null for a file that is no link; only asked when needed.</param>
        public static bool IsOnlineOnly(FileAttributes attributes, Func<string> target)
        {
            if (((int)attributes & NotHere) != 0) return true;
            // Older Dropbox versions only mark the file with a reparse point of their own; a real link has a target.
            return (attributes & FileAttributes.ReparsePoint) != 0 && target() == null;
        }

        /// <summary>The online-only files straight in a folder; total counts every file that fits the pattern.</summary>
        public static List<string> Find(string folder, string pattern, ref int total)
        {
            var found = new List<string>();
            try
            {
                if (!Directory.Exists(folder)) return found;
                foreach (var file in new DirectoryInfo(folder).EnumerateFiles(pattern))
                {
                    total++;
                    if (IsOnlineOnly(file)) found.Add(file.FullName);
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                OreLog.Step("Online-only files: " + folder + ": " + e.Message);
            }
            return found;
        }

        /// <summary>Counts the online-only files a route needs and logs them. True when there are any.</summary>
        public static bool Report(string routePath, string contentPath)
        {
            int total = 0, online = 0;
            foreach (var name in new[] { "", "WORLD", "TILES", "TERRTEX", "SHAPES", "TEXTURES" })
                online += Find(Path.Combine(routePath, name), "*", ref total).Count;
            foreach (var name in new[] { "SHAPES", "TEXTURES" })
                online += Find(Path.Combine(contentPath, "GLOBAL", name), "*", ref total).Count;
            if (online == 0) return false;
            OreLog.Step(string.Format("Loading: {0} of {1} route and Global files are online-only (Dropbox, OneDrive)", online, total));
            System.Diagnostics.Trace.TraceWarning("ORE: {0} of {1} files of this route and of Global are online-only (Dropbox, OneDrive). " +
                "Each one is downloaded when it is first needed, so loading is slow. In File Explorer, right-click the route folder " +
                "and the Global folder and choose Make available offline (Dropbox) or Always keep on this device (OneDrive).", online, total);
            return true;
        }

        /// <summary>The route closes: running downloads stop after the file they are at.</summary>
        public static void Stop() => Stopped = true;

        /// <summary>
        /// Downloads the online-only .w files of a route in the background, nearest to the camera first. Calls scan when the
        /// signals can be read: at once when every file is here; otherwise after the downloads, or after FirstScanMs with
        /// what is here and again at the end. Not called once the route closes.
        /// </summary>
        public static Thread FetchWorld(string routePath, int cameraTileX, int cameraTileZ, Action scan)
        {
            Stopped = false;
            var thread = new Thread(() =>
            {
                var total = 0;
                var world = Path.Combine(routePath, "WORLD");
                var files = Find(world, "*.w", ref total);
                files.AddRange(Find(Path.Combine(world, "OpenRails"), "*.w", ref total));
                if (files.Count == 0)
                {
                    if (!Stopped) scan();
                    return;
                }
                files = files.OrderBy(f => Distance(f, cameraTileX, cameraTileZ)).ToList();
                OreLog.Step(string.Format("World files: downloading {0} of {1}, {2} at a time", files.Count, total, DownloadThreads));
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var doneAtScan = -1;
                var done = Fetch(files, soFar =>
                {
                    if (doneAtScan >= 0 || watch.ElapsedMilliseconds < FirstScanMs) return;
                    doneAtScan = soFar;
                    OreLog.Step(string.Format("World files: {0} of {1} downloaded so far; reading the signals of the files that are here", soFar, files.Count));
                    scan();
                });
                if (Stopped) return;
                OreLog.Step(string.Format("World files: {0} downloaded, {1} skipped ({2} ms)", done, files.Count - done, watch.ElapsedMilliseconds));
                if (done != doneAtScan) scan();
            }) { IsBackground = true, Name = "ORE online files" };
            thread.Start();
            return thread;
        }

        /// <summary>Tiles between the camera and a file named w-011573+014631.w.</summary>
        public static int Distance(string file, int tileX, int tileZ)
        {
            var name = Path.GetFileName(file);
            return name.Length == 17 && int.TryParse(name.Substring(1, 7), out var x) && int.TryParse(name.Substring(8, 7), out var z)
                ? Math.Max(Math.Abs(x - tileX), Math.Abs(z - tileZ)) : int.MaxValue;
        }

        sealed class Worker
        {
            public string File;        // being downloaded, null between files
            public long Since;
            public bool Left;          // took too long: another worker has its place
            public bool Ended;
        }

        /// <summary>
        /// Downloads the files several at a time; a file that fails or takes longer than FileLimitMs is skipped. Windows gives no
        /// way to break off such a read, so its thread is left to finish by itself. Returns how many were downloaded in time.
        /// </summary>
        static int Fetch(List<string> files, Action<int> tick)
        {
            var sync = new object();
            int next = 0, done = 0, left = 0;
            var failed = false;
            var workers = new List<Worker>();

            void Start()
            {
                var me = new Worker();
                workers.Add(me);
                new Thread(() =>
                {
                    while (true)
                    {
                        lock (sync)
                        {
                            if (me.Left || Stopped || next >= files.Count) { me.Ended = true; return; }
                            me.File = files[next++];
                            me.Since = Environment.TickCount64;
                        }
                        string error = null;
                        try { ReadFile(me.File); }
                        catch (Exception e) { error = e.Message; }
                        lock (sync)
                        {
                            me.File = null;
                            if (error == null && !me.Left) done++;
                            if (error == null || failed) continue;
                            failed = true;
                        }
                        OreLog.Step("World files: " + error);
                    }
                }) { IsBackground = true, Name = "ORE online file" }.Start();
            }

            lock (sync)
                for (var i = 0; i < Math.Min(DownloadThreads, files.Count); i++) Start();
            while (!Stopped)
            {
                int soFar;
                lock (sync)
                {
                    foreach (var worker in workers.Where(w => !w.Left && w.File != null && Environment.TickCount64 - w.Since > FileLimitMs).ToList())
                    {
                        // With this many reads hanging the cloud program answers nothing: do not pile up more.
                        if (left >= MaxLeftBehind) { next = files.Count; worker.Left = true; continue; }
                        worker.Left = true;
                        left++;
                        DebugLog.Write("online", "skipped, no answer in time: " + worker.File);
                        if (next < files.Count) Start();
                    }
                    workers.RemoveAll(w => w.Ended || w.Left);
                    soFar = done;
                    if (workers.Count == 0) return done;
                }
                tick(soFar);
                Thread.Sleep(100);
            }
            return done;
        }

        /// <summary>
        /// When some .w files of the route are not on this computer: copies the ones that are (and their OpenRails companions)
        /// to folder\WORLD and returns how many are left out. 0 = everything is here and nothing was copied.
        /// </summary>
        public static int CopyLocalWorld(string routePath, string folder)
        {
            var total = 0;
            var world = Path.Combine(routePath, "WORLD");
            var companions = Path.Combine(world, "OpenRails");
            var absent = new HashSet<string>(Find(world, "*.w", ref total), StringComparer.OrdinalIgnoreCase);
            absent.UnionWith(Find(companions, "*.w", ref total));
            if (absent.Count == 0) return 0;
            foreach (var (from, to) in new[] { (world, Path.Combine(folder, "WORLD")), (companions, Path.Combine(folder, "WORLD", "OpenRails")) })
            {
                if (!Directory.Exists(from)) continue;
                Directory.CreateDirectory(to);
                foreach (var file in Directory.GetFiles(from, "*.w"))
                    if (!absent.Contains(file)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)), true);
            }
            return absent.Count;
        }
    }
}
