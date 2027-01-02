// ORE - Other Route Editor
// File: Viewport/ShapeViewerProgram.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-28 06:36  Created. User: the shape viewer gets its own link on the launcher and its own log for errors in shapes, engines,
//                         wagons and consists; a separate program if that is easier. ORE-ShapeViewer.exe starts the same library as
//                         ORE.exe; no route is loaded, only its track profile and tsection.dat are read for the track under a model.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Orts.Formats.Msts;
using Orts.Viewer3D;

namespace ORE
{
    public static class ShapeViewerProgram
    {
        public const string ProgramName = "ORE-ShapeViewer.exe";

        /// <summary>ORE.exe and ORE-ShapeViewer.exe start the same library; the name tells which one it is.</summary>
        public static bool IsThis => string.Equals(Path.GetFileName(Environment.ProcessPath ?? ""), ProgramName, StringComparison.OrdinalIgnoreCase);

        const string ContentArgument = "--content", RouteArgument = "--route";

        /// <summary>Starts the program from the launcher; returns what went wrong, or null.</summary>
        public static string Start(string content, string route)
        {
            var info = new ProcessStartInfo(Path.Combine(ProgramFolders.Root, ProgramName)) { UseShellExecute = false, WorkingDirectory = ProgramFolders.Root };
            if (!string.IsNullOrEmpty(content)) { info.ArgumentList.Add(ContentArgument); info.ArgumentList.Add(content); }
            if (!string.IsNullOrEmpty(route)) { info.ArgumentList.Add(RouteArgument); info.ArgumentList.Add(route); }
            try { using (Process.Start(info)) { } return null; }
            catch (Exception error) when (error is System.ComponentModel.Win32Exception || error is IOException || error is InvalidOperationException) { return info.FileName + "\n" + error.Message; }
        }

        public static void Run(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Stopped(e.ExceptionObject as Exception);
            Application.ThreadException += (s, e) => Stopped(e.Exception);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            try { Open(args); }
            catch (Exception error) { Stopped(error); }
        }

        static void Stopped(Exception error)
        {
            ShapeViewerLog.Write("The shape viewer had an error: " + error);
            MessageBox.Show("The shape viewer had an error:\n\n" + error?.Message + "\n\nLog: " + ShapeViewerLog.FilePath, "ORE - shape viewer", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        static void Open(string[] args)
        {
            string content = null, route = null, file = null;
            for (var i = 0; i < args.Length; i++)
            {
                if (args[i].Equals(ContentArgument, StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) content = args[++i];
                else if (args[i].Equals(RouteArgument, StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) route = args[++i];
                else if (File.Exists(args[i]) && ShapeViewerLoader.CanShow(args[i])) file = Path.GetFullPath(args[i]);
            }
            // Started by itself: the content folder and route the launcher had last.
            var last = new OreSettings();
            content ??= last.LastContentFolder;
            route ??= last.LastRoutePath;
            if (!Directory.Exists(content ?? "")) content = null;
            if (!Directory.Exists(route ?? "")) route = null;
            if (content == null && file != null) content = ShapeViewerLoader.ContentAbove(file);
            Units.Refresh();

            var levels = new[] { 0, 0, 2, 4, 8, 8, 8 };
            var samples = 4;
            try { samples = levels[Math.Max(0, Math.Min(levels.Length - 1, new ORTS.Settings.UserSettings(new string[0]).AntiAliasing))]; }
            catch (Exception error) { ShapeViewerLog.Write("Open Rails' settings were not read: " + error.Message); }

            TRPFiles profiles = null;
            using (var window = new ShapeViewerWindow(route, content, samples, Sections(route, content), () => (profiles ??= new TRPFiles(route)).Default) { Alone = true })
            {
                // From here on: what the readers of the settings say has nothing to do with shapes.
                Trace.Listeners.Add(new ShapeViewerLog.Rest());
                ShapeViewerLog.Write("Started");
                window.Shown += (s, e) => { if (file != null) window.Open(file); else window.Start(); };
                Application.Run(window);
            }
        }

        sealed class TRPFiles
        {
            public readonly TrProfile Default;
            public TRPFiles(string route)
            {
                TRPFile.CreateTrackProfile(null, route ?? ProgramFolders.Root, out var list);
                Default = TRPFile.ResolveDynamicTrackProfile(list, null, false);
            }
        }

        /// <summary>tsection.dat the way Open Rails looks for it: OpenRails and GLOBAL in the route, then GLOBAL; with the route's own sections.</summary>
        internal static TrackSectionsFile Sections(string route, string content)
        {
            try
            {
                var file = (route == null ? null : ShapeViewerLoader.Find(route, "Openrails\\tsection.dat") ?? ShapeViewerLoader.Find(route, "GLOBAL\\tsection.dat")) ?? ShapeViewerLoader.Find(content, "GLOBAL\\tsection.dat");
                if (file == null) return null;
                var sections = new TrackSectionsFile(file);
                var own = route == null ? null : ShapeViewerLoader.Find(route, "tsection.dat");
                if (own != null) sections.AddRouteTSectionDatFile(own);
                return sections;
            }
            catch (Exception error) { ShapeViewerLog.Write("tsection.dat was not read: " + error.Message); return null; }
        }
    }

    /// <summary>ORE-ShapeViewer.txt in the log folder: what is wrong with the shapes, engines, wagons and consists that were shown, by
    /// ORE-ShapeViewer.exe and by Tools > Shape viewer.</summary>
    public static class ShapeViewerLog
    {
        const int Largest = 2 << 20;
        static readonly object Lock = new object();
        static readonly HashSet<string> Said = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static bool begun;
        public static string Folder;
        static readonly string Stamp = DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture);
        public static string FilePrefix = "ORE-ShapeViewer";
        public static string FilePath => Path.Combine(Folder ?? OreLog.Folder(), $"{FilePrefix}-{Stamp}.txt");


        /// <summary>Lines about one file; each is written once as long as the program runs. A file that is all right is not named.</summary>
        public static void Problems(string file, IEnumerable<string> lines)
        {
            lock (Lock)
            {
                var fresh = lines.Where(l => Said.Add(file + "|" + l)).ToList();
                if (fresh.Count > 0) Write(file + string.Concat(fresh.Select(l => Environment.NewLine + "    " + l.Trim().Replace("\r", "").Replace("\n", Environment.NewLine + "        "))));
            }
        }

        public static void Write(string text)
        {
            lock (Lock)
                for (var attempt = 0; attempt < 3; attempt++)
                    try
                    {
                        var path = FilePath;
                        Directory.CreateDirectory(Path.GetDirectoryName(path));
                        if (File.Exists(path) && new FileInfo(path).Length > Largest) File.Move(path, Path.ChangeExtension(path, ".old.txt"), true);
                        var time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
                        File.AppendAllText(path, (begun ? "" : Environment.NewLine + time + "  " + BuildInfo.Title("ORE shape viewer") + Environment.NewLine) + time + "  " + text + Environment.NewLine);
                        begun = true;
                        return;
                    }
                    catch (IOException) { System.Threading.Thread.Sleep(20); } // another viewer is writing
                    catch (UnauthorizedAccessException) { return; }
        }

        /// <summary>Warnings the Open Rails readers give while a file is read on this thread.</summary>
        public sealed class Listener : TraceListener
        {
            [ThreadStatic] static List<string> collecting;
            static readonly Listener Current = new Listener();
            public static bool Collecting => collecting != null;

            public static T Collect<T>(List<string> into, Func<T> read)
            {
                lock (Lock) if (!Trace.Listeners.Contains(Current)) Trace.Listeners.Add(Current);
                var before = collecting;
                collecting = into;
                try { return read(); } finally { collecting = before; }
            }

            public override bool IsThreadSafe => true;
            public override void Write(string message) { }
            public override void WriteLine(string message) { }
            public override void TraceEvent(TraceEventCache cache, string source, TraceEventType type, int id, string format, params object[] args)
            {
                if (type <= TraceEventType.Warning && collecting != null && collecting.Count < 200) collecting.Add(Text(format, args));
            }
            public override void TraceEvent(TraceEventCache cache, string source, TraceEventType type, int id, string message) => TraceEvent(cache, source, type, id, message, null);
            internal static string Text(string format, object[] args)
            {
                try { return args == null || args.Length == 0 ? format : string.Format(CultureInfo.InvariantCulture, format, args); }
                catch (FormatException) { return format; }
            }
        }

        /// <summary>In ORE-ShapeViewer.exe: every other warning goes to this log as well.</summary>
        public sealed class Rest : TraceListener
        {
            public override void Write(string message) { }
            public override void WriteLine(string message) { }
            public override void TraceEvent(TraceEventCache cache, string source, TraceEventType type, int id, string format, params object[] args)
            {
                var text = Listener.Text(format, args) ?? "";
                if (type <= TraceEventType.Warning && !Listener.Collecting && !text.StartsWith(ShapeView.LogMark)) Problems("Warning", new[] { text });
            }
            public override void TraceEvent(TraceEventCache cache, string source, TraceEventType type, int id, string message) => TraceEvent(cache, source, type, id, message, null);
        }
    }
}
