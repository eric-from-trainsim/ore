// ORE - Other Route Editor
// File: LogCleanup.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-23 11:16 UTC  Created (user 2026-12-23: only keep N logs and prune logs older than NN days). Settings > Cleanup.
//                         Runs once in the background when ORE starts. Only ORE's own dated logs in its log folder are
//                         looked at; the log being written is never deleted.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace ORE
{
    public static class LogCleanup
    {
        static readonly Regex Name = new Regex(@"^OreLog-(?<stamp>\d{8}-\d{4})(-[0-9a-f]{1,6})?\.txt$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>The logs to delete: all but the newest keep, and all older than days. 0 = that rule is off.</summary>
        public static List<string> ToDelete(string folder, int keep, int days, string current, DateTime now)
        {
            if (!Directory.Exists(folder)) return new List<string>();
            var logs = new List<(string Path, DateTime Time)>();
            foreach (var path in Directory.EnumerateFiles(folder, "OreLog-*.txt"))
            {
                var m = Name.Match(Path.GetFileName(path));
                if (m.Success && DateTime.TryParseExact(m.Groups["stamp"].Value, "yyyyMMdd-HHmm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
                    logs.Add((path, time));
            }
            return logs.OrderByDescending(l => string.Equals(l.Path, current, StringComparison.OrdinalIgnoreCase)).ThenByDescending(l => l.Time).ThenByDescending(l => File.GetLastWriteTimeUtc(l.Path))
                .Where((l, i) => i > 0 || !string.Equals(l.Path, current, StringComparison.OrdinalIgnoreCase))
                .Where((l, i) => (keep > 0 && i >= keep - 1) || (days > 0 && l.Time < now.AddDays(-days)))
                .Select(l => l.Path).ToList();
        }

        public static void Start()
        {
            var thread = new Thread(Run) { Name = "ORE log cleanup", IsBackground = true, Priority = ThreadPriority.BelowNormal };
            thread.Start();
        }

        static void Run()
        {
            try
            {
                var deleted = 0;
                foreach (var path in ToDelete(Path.GetDirectoryName(OreLog.FilePath), EditorSettings.Current.GetInt("logKeepCount", 20), EditorSettings.Current.GetInt("logKeepDays", 30), OreLog.FilePath, DateTime.Now))
                {
                    // A log another ORE is writing can't be deleted; it goes next time.
                    try { File.Delete(path); deleted++; }
                    catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { }
                }
                if (deleted > 0) OreLog.Write("Log cleanup: " + deleted + " old log(s) deleted");
            }
            catch (Exception error)
            {
                OreLog.Write("Log cleanup failed: " + error.Message);
            }
        }
    }
}
