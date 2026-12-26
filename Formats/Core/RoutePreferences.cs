// ORE - Other Route Editor
// File: Formats/Core/RoutePreferences.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-18 04:57 UTC  Created (user: one per-route preferences file). <route>\ORE-route.ini holds everything ORE
//                         keeps for one route, one INI-style section per subject:
//                           [Favorites]     library favorites, one entry key per line (kind|file|description)
//                           [RecentlyUsed]  library entries placed recently, newest first
//                           [Locations]     saved camera views: "name" tileX tileZ x y z heading pitch lat lon
//                           [Settings]      route overrides of ORE.ini values: key = value (normalized text)
//                         Sections ORE doesn't know are kept as they are. UTF-8 text, CRLF. Written through a temp
//                         file; a .YYYYMMDD-HHMM.bak copy is made first when anything but [RecentlyUsed] changes.
//                         First use migrates the older files: ORE-favorites.txt (renamed to ORE-favorites.txt.migrated
//                         once its lists are in the new file) and ORE-saved.mkr (kept, and written again on every
//                         location change, because the launcher's Marker list and other marker readers read it).
//   2026-12-20 14:07 UTC  [LastCamera] section: the camera's place when the editor last closed (no backup made for it, like
//                         RecentlyUsed).
//   2026-12-23 11:16 UTC  [Cleanup] section: the day ORE last asked about old backups (no backup made for it).
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-26 17:11 UTC  User: no route-specific settings; [Settings] holds the grid origin only.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ORE.Formats
{
    /// <summary>The per-route preferences file, read and written whole; each store changes its own section.</summary>
    public sealed class RoutePreferences
    {
        public const string FileName = "ORE-route.ini";
        public const string FavoritesSection = "Favorites";
        public const string RecentlyUsedSection = "RecentlyUsed";
        public const string LocationsSection = "Locations";
        public const string SettingsSection = "Settings";
        public const string LastCameraSection = "LastCamera";
        /// <summary>When ORE last asked about old backups.</summary>
        public const string CleanupSection = "Cleanup";

        static readonly object Sync = new object();

        /// <summary>Section names in file order, each with its lines (comments and blank lines dropped).</summary>
        readonly List<KeyValuePair<string, List<string>>> Sections = new List<KeyValuePair<string, List<string>>>();

        public static string PathFor(string routePath) => Path.Combine(routePath, FileName);

        public static bool Exists(string routePath) => routePath != null && File.Exists(PathFor(routePath));

        public bool Has(string section) => Sections.Any(s => string.Equals(s.Key, section, StringComparison.OrdinalIgnoreCase));

        /// <summary>The lines of a section (a copy; empty when the section is not there).</summary>
        public List<string> Get(string section)
        {
            var found = Sections.FirstOrDefault(s => string.Equals(s.Key, section, StringComparison.OrdinalIgnoreCase));
            return found.Value == null ? new List<string>() : found.Value.ToList();
        }

        /// <summary>Replace a section's lines (the section is added at the end when new).</summary>
        public void Set(string section, IEnumerable<string> lines)
        {
            var list = lines.Where(l => l != null).Select(l => l.Replace("\r", " ").Replace("\n", " ")).ToList();
            var index = Sections.FindIndex(s => string.Equals(s.Key, section, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
                Sections[index] = new KeyValuePair<string, List<string>>(Sections[index].Key, list);
            else
                Sections.Add(new KeyValuePair<string, List<string>>(section, list));
        }

        /// <summary>Read the route's file (empty preferences when there is none).</summary>
        public static RoutePreferences Read(string routePath)
        {
            lock (Sync)
                return ReadUnlocked(routePath);
        }

        static RoutePreferences ReadUnlocked(string routePath)
        {
            var prefs = new RoutePreferences();
            var path = PathFor(routePath);
            if (!File.Exists(path))
                return prefs;
            List<string> into = null;
            foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";"))
                    continue;
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    var name = line.Substring(1, line.Length - 2).Trim();
                    var index = prefs.Sections.FindIndex(s => string.Equals(s.Key, name, StringComparison.OrdinalIgnoreCase));
                    if (index < 0)
                    {
                        prefs.Sections.Add(new KeyValuePair<string, List<string>>(name, new List<string>()));
                        index = prefs.Sections.Count - 1;
                    }
                    into = prefs.Sections[index].Value;
                    continue;
                }
                into?.Add(line);
            }
            return prefs;
        }

        /// <summary>Read, let change() alter one or more sections, write back (one locked step, so two stores never
        /// overwrite each other's sections). Returns the backup made, if any.</summary>
        public static StoreResult Update(string routePath, Action<RoutePreferences> change)
        {
            var result = new StoreResult();
            lock (Sync)
            {
                var path = PathFor(routePath);
                var prefs = ReadUnlocked(routePath);
                var before = prefs.Text(false);
                change(prefs);
                var after = prefs.Text(false);
                var full = prefs.Text(true);
                if (File.Exists(path) && full == File.ReadAllText(path, Encoding.UTF8))
                    return result;
                if (File.Exists(path) && before != after)
                {
                    var (backup, made) = RouteFileRules.Backup(path, RouteFileRules.Stamp());
                    if (made) result.Backups.Add(backup);
                }
                RouteFileRules.WriteReplacing(path, new UTF8Encoding(false).GetBytes(full));
                result.FilesWritten = 1;
            }
            return result;
        }

        /// <summary>The file text; without the recently used list when comparing for a backup.</summary>
        string Text(bool withRecent)
        {
            var sb = new StringBuilder();
            sb.Append("# ORE (Other Route Editor) preferences for this route: library favorites and recently used entries,\r\n");
            sb.Append("# saved camera locations (also written to ORE-saved.mkr for marker readers) and the grid origin.\r\n");
            foreach (var section in Sections)
            {
                if (!withRecent && (string.Equals(section.Key, RecentlyUsedSection, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(section.Key, LastCameraSection, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(section.Key, CleanupSection, StringComparison.OrdinalIgnoreCase)))
                    continue;
                sb.Append("\r\n[").Append(section.Key).Append("]\r\n");
                foreach (var line in section.Value)
                    sb.Append(line).Append("\r\n");
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------ [Settings]

        /// <summary>Key -> value text, as written. Only the grid origin is used; older builds kept other settings here too.</summary>
        public static Dictionary<string, string> ReadSettings(string routePath)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (routePath == null) return result;
            foreach (var line in Read(routePath).Get(SettingsSection))
            {
                var equals = line.IndexOf('=');
                if (equals <= 0) continue;
                result[line.Substring(0, equals).Trim()] = line.Substring(equals + 1).Trim();
            }
            return result;
        }

        /// <summary>Replace the values (an empty set removes the section's lines).</summary>
        public static StoreResult WriteSettings(string routePath, IDictionary<string, string> values)
        {
            return Update(routePath, prefs => prefs.Set(SettingsSection, values.OrderBy(v => v.Key, StringComparer.OrdinalIgnoreCase).Select(v => v.Key + " = " + v.Value)));
        }
    }
}
