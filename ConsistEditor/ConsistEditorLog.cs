using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace ORE.ConsistEditor
{
    /// <summary>
    /// Per-session log for ORE-ConsistEditor.exe:
    /// ORE-ConsistEditor-YYYYMMDD-HHMM.txt in OreLog.Folder().
    /// </summary>
    public static class ConsistEditorLog
    {
        private static readonly object Lock = new object();
        private static string _filePath;
        private static bool _started;

        public static string FilePath
        {
            get
            {
                if (_filePath == null)
                {
                    string stamp = DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture);
                    _filePath = Path.Combine(OreLog.Folder(), $"ORE-ConsistEditor-{stamp}.txt");
                }
                return _filePath;
            }
        }

        public static void Start()
        {
            lock (Lock)
            {
                if (_started) return;
                _started = true;
                Write(BuildInfo.Title("ORE consist editor"));
                Trace.Listeners.Add(new WarningListener());
            }
        }

        public static void Write(string message)
        {
            lock (Lock)
            {
                try
                {
                    string path = FilePath;
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    string time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
                    File.AppendAllText(path, $"{time}  {message}{Environment.NewLine}");
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        public static void Error(string context, Exception error)
        {
            Write($"ERROR ({context}): {error}");
        }

        private sealed class WarningListener : TraceListener
        {
            public override bool IsThreadSafe => true;
            public override void Write(string message) { }
            public override void WriteLine(string message) { }

            public override void TraceEvent(TraceEventCache cache, string source, TraceEventType type, int id, string format, params object[] args)
            {
                if (type > TraceEventType.Warning) return;
                string text;
                try { text = args == null || args.Length == 0 ? format : string.Format(CultureInfo.InvariantCulture, format, args); }
                catch (FormatException) { text = format; }
                ConsistEditorLog.Write($"{type}: {text}");
            }

            public override void TraceEvent(TraceEventCache cache, string source, TraceEventType type, int id, string message)
                => TraceEvent(cache, source, type, id, message, null);
        }
    }
}