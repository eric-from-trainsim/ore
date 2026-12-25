// ORE - Other Route Editor
// File: Formats/Core/RouteBackups.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-22 20:06 UTC  Created (MSTS guide gap G13). Lists the dated .bak files ORE's saves leave in a route and puts them back;
//                         the file being replaced is backed up first.
//   2026-12-23 11:16 UTC  User: also lists the backup folder (Settings > Cleanup) and every folder of the route; map textures' backups too.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ORE.Formats
{
    public static class RouteBackups
    {
        public sealed class Entry
        {
            public string BackupPath, OriginalPath;
            public DateTime Time;
            public string Stamp;
            public long Size;
            public bool OriginalExists;
            /// <summary>In Settings > Cleanup > Backup folder, not beside its file.</summary>
            public bool InBackupFolder;
        }

        static readonly Regex Name = new Regex(@"^(?<file>.+?)\.?(?<stamp>\d{8}-\d{4})\.bak$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>Every backup of the route: in the route folder and the folders in it (WORLD, TILES, TERRTEX, ...), and in the backup
        /// folder when one is set. Newest first.</summary>
        public static List<Entry> List(string routePath)
        {
            var list = new List<Entry>();
            // The folder of the files, and the folder their backups are in.
            var folders = new List<(string Of, string In)>();
            void Tree(string place)
            {
                if (!Directory.Exists(place)) return;
                folders.Add((routePath, place));
                folders.AddRange(Directory.GetDirectories(place).Select(d => (Path.Combine(routePath, Path.GetFileName(d)), d)));
            }
            Tree(routePath);
            var kept = BackupStore.PlaceFor(routePath);
            var apart = !string.Equals(kept, routePath, StringComparison.OrdinalIgnoreCase);
            if (apart) Tree(kept);
            foreach (var (of, folder) in folders)
                foreach (var file in Directory.EnumerateFiles(folder, "*.bak"))
                {
                    var m = Name.Match(Path.GetFileName(file));
                    if (!m.Success || !DateTime.TryParseExact(m.Groups["stamp"].Value, "yyyyMMdd-HHmm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) continue;
                    var original = Path.Combine(of, m.Groups["file"].Value);
                    // A map texture's backup is named <tile>_map_<service>dds, the .trk's without its extension.
                    if (!Path.HasExtension(original) && original.IndexOf("_map_", StringComparison.OrdinalIgnoreCase) >= 0
                        && new[] { "dds", "ace", "png" }.Any(x => original.EndsWith(x, StringComparison.OrdinalIgnoreCase)))
                        original = original.Substring(0, original.Length - 3) + "." + original.Substring(original.Length - 3);
                    if (!Path.HasExtension(original))
                    {
                        if (!File.Exists(original + ".trk")) continue;
                        original += ".trk";
                    }
                    list.Add(new Entry { BackupPath = file, OriginalPath = original, Time = time, Stamp = m.Groups["stamp"].Value, Size = new FileInfo(file).Length, OriginalExists = File.Exists(original), InBackupFolder = apart && folder.StartsWith(kept, StringComparison.OrdinalIgnoreCase) });
                }
            return list.OrderByDescending(e => e.Time).ThenBy(e => e.OriginalPath, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>A backup holds a file as it was just before the save at its time. To take the route back to just before a save, every file
        /// changed by that save or a later one needs its first backup from then on.</summary>
        public static List<Entry> RouteBefore(IEnumerable<Entry> all, DateTime time) =>
            all.Where(e => e.Time >= time).GroupBy(e => e.OriginalPath, StringComparer.OrdinalIgnoreCase).Select(g => g.OrderBy(e => e.Time).First()).ToList();

        /// <summary>Puts one backup back. The file it replaces is kept as a new backup. Returns that backup's path (null when there was no file).</summary>
        public static string Restore(Entry e, DateTime now)
        {
            string kept = null;
            if (File.Exists(e.OriginalPath))
            {
                // Its own name even when a save already made a backup this minute.
                for (var i = 0; ; i++)
                {
                    kept = RouteFileRules.BackupName(e.OriginalPath, now.AddMinutes(i).ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture));
                    if (!File.Exists(kept) && !File.Exists(BackupStore.PlaceFor(kept))) break;
                }
                kept = BackupStore.Copy(e.OriginalPath, kept).Backup;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(e.OriginalPath));
            RouteFileRules.WriteReplacing(e.OriginalPath, File.ReadAllBytes(e.BackupPath));
            return kept;
        }
    }
}
