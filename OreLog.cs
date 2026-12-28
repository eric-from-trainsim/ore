// ORE - Other Route Editor
// File: OreLog.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-15 18:25 UTC  Created. Log file started on the first line of Main, so a failure at any
//                         point (launcher, loading, 3D window) is written down; catches unhandled
//                         exceptions on every thread.
//   2026-12-15 18:26 UTC  Logs the version and .NET target of each Open Rails library in the folder,
//                         to find libraries that do not match the Open Rails build ORE was made for.
//   2026-12-15 18:40 UTC  ORE has its own folder now: lists the bundled Open Rails libraries only.
//   2026-12-15 19:38 UTC  Adds the WarningLog listener first, so all warnings reach the Warnings window.
//   2026-12-15 23:17 UTC  Renamed: ORE = Other Route Editor.
//   2026-12-16 20:49 UTC  Log file name carries the start date and time: OreLog-YYYYMMDD-HHMM.txt (local time), so each
//                         run keeps its own log. A second start in the same minute adds -2, -3, ... Fixes the "could
//                         not write its log file" error on File > Open and Reopen (the new ORE started while the old
//                         one still had OreLog.txt open). The file is opened shared and never overwritten.
//   2026-12-18 23:10 UTC  User: log folder = Settings > General > Logfile folder (empty = %AppData%\Open Rails).

//   2026-12-20 15:02 UTC  Step() also shows the step on the loading splash (OreSplash.Status).
//   2026-12-23 04:06 UTC  The same warning is written the 1st, 10th, 100th ... time only (missing .wav files filled the log).
//   2026-12-23 11:18 UTC  User: log level minimal leaves warnings and information lines out of the file.
//   2026-12-23 22:36 UTC  User: ORE writes to UserData beside ORE.exe, not to AppData\Roaming (ProgramFolders).
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace ORE
{
    /// <summary>
    /// ORE's log: UserData\Logs\OreLog-YYYYMMDD-HHMM.txt, or Settings > General > Logfile folder.
    /// Everything written with Trace (including the Open Rails viewer's own messages) goes there.
    /// </summary>
    static class OreLog
    {
        public static string FilePath { get; private set; } = NewFilePath();

        /// <summary>Open the log for writing. File > Open and Reopen start a new ORE while the old one may still have
        /// its log open, so a file that cannot be opened moves on to the next free name instead of failing.</summary>
        static StreamWriter OpenWriter()
        {
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    var stream = new FileStream(FilePath, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite);
                    return new StreamWriter(stream) { AutoFlush = true };
                }
                catch (IOException) when (attempt < 20)
                {
                    FilePath = NextFreeName(FilePath);
                }
            }
        }

        static string NextFreeName(string path)
        {
            var folder = Path.GetDirectoryName(path);
            var stem = Regex.Replace(Path.GetFileNameWithoutExtension(path), @"-\d{1,2}$", "");
            for (var n = 2; n < 100; n++)
            {
                var candidate = Path.Combine(folder, stem + "-" + n + ".txt");
                if (!File.Exists(candidate))
                    return candidate;
            }
            return Path.Combine(folder, stem + "-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".txt");
        }

        /// <summary>UserData\Logs\OreLog-YYYYMMDD-HHMM.txt for this run (start time, local), not yet used.</summary>
        static string NewFilePath()
        {
            var folder = Folder();
            var stem = "OreLog-" + DateTime.Now.ToString("yyyyMMdd-HHmm", System.Globalization.CultureInfo.InvariantCulture);
            var path = Path.Combine(folder, stem + ".txt");
            for (var n = 2; File.Exists(path) && n < 100; n++)
                path = Path.Combine(folder, stem + "-" + n + ".txt");
            return path;
        }

        /// <summary>Where logs go: UserData\Logs, or the folder chosen in the settings.</summary>
        public static string Folder()
        {
            var folder = Path.Combine(ProgramFolders.UserData, "Logs");
            // Settings > General > Logfile folder (empty = UserData\Logs).
            try
            {
                var chosen = (EditorSettings.Current.GetString("logFolder", "") ?? "").Trim();
                if (chosen.Length > 0)
                {
                    Directory.CreateDirectory(chosen);
                    folder = chosen;
                }
            }
            catch (Exception)
            {
                // A folder that can't be used falls back to the default one.
            }
            return folder;
        }

        static bool Started;

        public static void Start()
        {
            if (Started)
                return;
            Started = true;
            Trace.Listeners.Add(WarningLog.Current); // warnings for the viewport's Warnings window (F10)
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                var writer = OpenWriter();
                Trace.Listeners.Add(new RepeatFilterListener(writer));
                Trace.AutoFlush = true;
            }
            catch (Exception error)
            {
                // A log that cannot be written must not stop the editor; say so once.
                MessageBox.Show("ORE could not write its log file:\n" + FilePath + "\n\n" + error.Message,
                    "ORE - Other Route Editor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }

            Write(BuildInfo.Title("ORE - Other Route Editor " + typeof(OreLog).Assembly.GetName().Version) + (BuildInfo.Date.Length > 0 ? " (" + BuildInfo.Date + ")" : ""));
            Write("Started     = " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            Write("Folder      = " + ProgramFolders.Root);
            Write("User data   = " + ProgramFolders.UserData);
            foreach (var note in ProgramFolders.Notes) Write(note);
            Write("64-bit      = " + Environment.Is64BitProcess);
            Write("Windows     = " + Environment.OSVersion);
            Write(".NET        = " + Environment.Version);
            WriteLibraryVersions();
            Write(new string('-', 60));

            // Any exception nobody caught, on any thread, is logged and shown before the process ends.
            AppDomain.CurrentDomain.UnhandledException += (sender, e) => Fatal("Unhandled exception", e.ExceptionObject as Exception);
            Application.ThreadException += (sender, e) => Fatal("Unhandled exception (UI thread)", e.Exception);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        }

        /// <summary>Version and .NET target (e.g. .NETFramework v4.7.2 or .NETCoreApp v6.0) of the Open Rails libraries.</summary>
        static void WriteLibraryVersions()
        {
            try
            {
                var folder = AppDomain.CurrentDomain.BaseDirectory;
                var names = new[] { "Orts.Common.dll", "Orts.Settings.dll", "Orts.Menu.dll",
                    "Orts.Formats.Msts.dll", "Orts.Formats.OR.dll", "Orts.Parsers.Msts.dll", "Orts.Parsers.OR.dll", "Orts.Content.dll",
                    "Orts.Simulation.dll", "MonoGame.Framework.dll", "GNU.Gettext.dll" };
                var target = new Regex(@"\.NET(Framework|CoreApp|Standard),Version=v[0-9.]+");
                foreach (var name in names)
                {
                    var path = Path.Combine(folder, name);
                    if (!File.Exists(path))
                    {
                        Write(name.PadRight(24) + "missing");
                        continue;
                    }
                    var info = FileVersionInfo.GetVersionInfo(path);
                    var text = Encoding.ASCII.GetString(File.ReadAllBytes(path));
                    var match = target.Match(text);
                    Write(name.PadRight(24) + info.FileVersion + "  " + info.ProductVersion + "  " + (match.Success ? match.Value : "target unknown")
                        + "  " + File.GetLastWriteTime(path).ToString("yyyy-MM-dd HH:mm"));
                }
            }
            catch (Exception error)
            {
                Write("Library versions: " + error.Message);
            }
        }

        public static void Write(string message)
        {
            Trace.WriteLine(message);
        }

        public static void Step(string message)
        {
            Trace.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff") + "  " + message);
            OreSplash.Status(message);
        }

        public static void Fatal(string what, Exception error)
        {
            Write(what + ": " + error);
            MessageBox.Show(what + ":\n\n" + error + "\n\nLog: " + FilePath,
                "ORE - Other Route Editor", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>The log file. The same warning is written the 1st, 10th, 100th, 1000th ... time only (the Warnings window
    /// F10 counts them all); errors and ORE's own lines are always written.</summary>
    class RepeatFilterListener : TextWriterTraceListener
    {
        const int MaxKept = 20000;
        readonly System.Collections.Generic.Dictionary<string, int> Seen = new System.Collections.Generic.Dictionary<string, int>(StringComparer.Ordinal);

        public RepeatFilterListener(TextWriter writer)
            : base(writer)
        {
        }

        public override void TraceEvent(TraceEventCache eventCache, string source, TraceEventType eventType, int id, string format, params object[] args)
        {
            string message;
            try
            {
                message = args == null || args.Length == 0 ? format : string.Format(System.Globalization.CultureInfo.InvariantCulture, format, args);
            }
            catch (FormatException)
            {
                message = format;
            }
            TraceEvent(eventCache, source, eventType, id, message);
        }

        public override void TraceEvent(TraceEventCache eventCache, string source, TraceEventType eventType, int id, string message)
        {
            if (eventType == TraceEventType.Warning || eventType == TraceEventType.Information)
            {
                if (DebugLog.Minimal) return;
                int count;
                lock (Seen)
                {
                    Seen.TryGetValue(message ?? "", out count);
                    count++;
                    if (count > 1 || Seen.Count < MaxKept) Seen[message ?? ""] = count;
                }
                if (count > 1)
                {
                    var step = 10;
                    while (step < count && step < 1000000000) step *= 10;
                    if (step != count) return;
                    message += " (" + count + " times so far)";
                }
            }
            base.TraceEvent(eventCache, source, eventType, id, message);
        }
    }
}
