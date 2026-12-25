// ORE - Other Route Editor
// File: OreSettings.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-15 17:20 UTC  Created. LastContentFolder / LastRoutePath kept in ORE.ini via Open Rails' INI store.
//   2026-12-15 17:22 UTC  Added RecentContentFolders.
//   2026-12-15 18:45 UTC  Added EnsureFileExists (shared with EditorSettings). Recent list length now comes
//                         from the numRecentItems editor setting (default in ORE.defaults.ini).
//   2026-12-15 19:58 UTC  Added LastStartAt, LastPathFile, LastTime, LastSeason, LastWeather (Menu.exe-style launcher).
//   2026-12-15 23:17 UTC  Renamed: ORE = Other Route Editor.
//   2026-12-15 23:38 UTC  Added LastLocation (launcher Location drop-down).
//   2026-12-16 06:16 UTC  Added LastMarker (launcher Marker drop-down).
//   2026-12-23 22:36 UTC  User: ORE writes to UserData beside ORE.exe, not to AppData\Roaming (ProgramFolders).
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ORTS.Common;

namespace ORE
{
    /// <summary>
    /// ORE's own settings, saved in UserData\ORE.ini under the program folder.
    /// The file is read and written with Open Rails' own INI store (SettingsStoreLocalIni),
    /// the same mechanism Open Rails uses for OpenRails.ini, so values are stored in the
    /// Open Rails typed form, e.g.  LastContentFolder=string:D%3A%5CTrainsim
    /// Open Rails' own settings are never touched.
    /// </summary>
    public sealed class OreSettings
    {
        public const string FileName = "ORE.ini";
        const string LauncherSection = "Launcher";

        /// <summary>How many recent content folders to keep;
        /// set by the numRecentItems editor setting.</summary>
        public static int MaxRecentContentFolders => Math.Max(1, EditorSettings.Current.GetInt("numRecentItems", 10));

        /// <summary>Full path of ORE.ini.</summary>
        public static string FilePath => Path.Combine(ProgramFolders.UserData, FileName);

        readonly SettingsStore Launcher;

        public OreSettings()
        {
            EnsureFileExists();
            Launcher = SettingsStore.GetSettingStore(FilePath, null, LauncherSection);
        }

        /// <summary>The Open Rails INI store only opens a file that already exists, so create an empty ORE.ini when needed.</summary>
        public static void EnsureFileExists()
        {
            if (!File.Exists(FilePath))
                File.WriteAllText(FilePath, "; ORE - Other Route Editor settings. Defaults are in " + EditorSettings.DefaultsFileName +
                    "; only values you change are written here." + Environment.NewLine);
        }

        /// <summary>The parent content folder used last time.</summary>
        public string LastContentFolder
        {
            get => Launcher.GetUserValue("LastContentFolder", typeof(string)) as string ?? "";
            set => Launcher.SetUserValue("LastContentFolder", value ?? "");
        }

        /// <summary>The route folder (full path) opened last time.</summary>
        public string LastRoutePath
        {
            get => Launcher.GetUserValue("LastRoutePath", typeof(string)) as string ?? "";
            set => Launcher.SetUserValue("LastRoutePath", value ?? "");
        }

        /// <summary>The "Starting at" place chosen last time (empty = route default start).</summary>
        public string LastLocation
        {
            get => Launcher.GetUserValue("LastLocation", typeof(string)) as string ?? "";
            set => Launcher.SetUserValue("LastLocation", value ?? "");
        }

        /// <summary>The launcher Marker chosen last time (.mkr / .kml), empty = none.</summary>
        public string LastMarker
        {
            get => Launcher.GetUserValue("LastMarker", typeof(string)) as string ?? "";
            set => Launcher.SetUserValue("LastMarker", value ?? "");
        }

        public string LastStartAt
        {
            get => Launcher.GetUserValue("LastStartAt", typeof(string)) as string ?? "";
            set => Launcher.SetUserValue("LastStartAt", value ?? "");
        }

        /// <summary>The path (.pat, full path) chosen under "Heading to" last time.</summary>
        public string LastPathFile
        {
            get => Launcher.GetUserValue("LastPathFile", typeof(string)) as string ?? "";
            set => Launcher.SetUserValue("LastPathFile", value ?? "");
        }

        /// <summary>Start time chosen last time, as text like "12:00".</summary>
        public string LastTime
        {
            get => Launcher.GetUserValue("LastTime", typeof(string)) as string ?? "12:00";
            set => Launcher.SetUserValue("LastTime", value ?? "12:00");
        }

        /// <summary>Season chosen last time (Open Rails SeasonType number; 1 = Summer).</summary>
        public int LastSeason
        {
            get => Launcher.GetUserValue("LastSeason", typeof(int)) is int i ? i : 1;
            set => Launcher.SetUserValue("LastSeason", value);
        }

        /// <summary>Weather chosen last time (Open Rails WeatherType number; 0 = Clear).</summary>
        public int LastWeather
        {
            get => Launcher.GetUserValue("LastWeather", typeof(int)) is int i ? i : 0;
            set => Launcher.SetUserValue("LastWeather", value);
        }

        /// <summary>Recently used content folders, most recent first.</summary>
        public string[] RecentContentFolders
        {
            get => (Launcher.GetUserValue("RecentContentFolders", typeof(string[])) as string[] ?? new string[0])
                .Where(f => !string.IsNullOrWhiteSpace(f))
                .ToArray();
            set => Launcher.SetUserValue("RecentContentFolders", value ?? new string[0]);
        }

        /// <summary>Put a folder at the top of the recent list, removing duplicates and trimming the list.</summary>
        public void AddRecentContentFolder(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder))
                return;
            var normalized = folder.Trim().TrimEnd('\\', '/');
            var list = new List<string> { normalized };
            list.AddRange(RecentContentFolders.Where(f => !string.Equals(f.TrimEnd('\\', '/'), normalized, StringComparison.OrdinalIgnoreCase)));
            RecentContentFolders = list.Take(MaxRecentContentFolders).ToArray();
        }
    }
}
