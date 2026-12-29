// ORE - Other Route Editor
// File: TrackDb/ProfileFolder.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-28 17:45 UTC  Created. User: some routes have their track profiles in a folder with the wrong name (TrackProfile);
//                         Check TDB and Check route objects list it, the fix gives it the right name.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ORE.Formats;

namespace ORE.TrackDb
{
    /// <summary>The route folder with the track profiles. Open Rails reads only the folder TrackProfiles; under any other name the
    /// profiles in it are passed over without a word and dynamic track has the default look.</summary>
    public static class ProfileFolder
    {
        public const string RightName = "TrackProfiles";
        const string Group = "Track profile folder";

        static bool HasProfiles(string folder) => Directory.EnumerateFiles(folder).Any(f =>
            f.EndsWith(".stf", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".xml", StringComparison.OrdinalIgnoreCase));

        /// <summary>TrackProfile, Track Profiles, track_profile ...: the right words, the wrong name.</summary>
        static bool IsWrongName(string name)
        {
            if (name.Equals(RightName, StringComparison.OrdinalIgnoreCase)) return false;
            var plain = name.Replace(" ", "").Replace("_", "").Replace("-", "");
            return plain.Equals("TrackProfile", StringComparison.OrdinalIgnoreCase) || plain.Equals(RightName, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The route's folders with track profiles under a wrong name.</summary>
        public static List<string> Wrong(string routePath) => Directory.Exists(routePath)
            ? Directory.EnumerateDirectories(routePath).Where(d => IsWrongName(Path.GetFileName(d)) && HasProfiles(d)).OrderBy(d => d, StringComparer.OrdinalIgnoreCase).ToList()
            : new List<string>();

        static string Right(string routePath) => Directory.EnumerateDirectories(routePath)
            .FirstOrDefault(d => Path.GetFileName(d).Equals(RightName, StringComparison.OrdinalIgnoreCase));

        /// <summary>One row for each such folder. The fix is offered for one folder, when TrackProfiles is not there or is empty.</summary>
        public static List<TdbFinding> Check(string routePath)
        {
            var list = new List<TdbFinding>();
            var wrong = Wrong(routePath);
            if (wrong.Count == 0) return list;
            var right = Right(routePath);
            var free = right == null || !Directory.EnumerateFileSystemEntries(right).Any();
            foreach (var folder in wrong)
            {
                var name = Path.GetFileName(folder);
                var can = free && wrong.Count == 1;
                list.Add(new TdbFinding
                {
                    Database = "files", Group = Group, Fix = can ? TdbFix.RenameProfiles : TdbFix.None,
                    Text = "Track profiles in folder " + name + " are not used. "
                        + (can ? "Renamed to " + RightName + ", they change how dynamic track looks" : free ? "There are " + wrong.Count + " such folders; keep one and name it " + RightName
                            : RightName + " is there too; move the files you want into it by hand"),
                });
            }
            return list;
        }

        /// <summary>Gives the folder its right name. Returns null, or why it was not done. Nothing in the files changes.</summary>
        public static string Rename(string routePath)
        {
            try
            {
                var wrong = Wrong(routePath);
                if (wrong.Count == 0) return "the folder is not there any more";
                if (wrong.Count > 1) return "there are " + wrong.Count + " such folders";
                var target = Path.Combine(routePath, RightName);
                RouteAccess.Demand(target);
                var right = Right(routePath);
                if (right != null)
                {
                    if (Directory.EnumerateFileSystemEntries(right).Any()) return RightName + " is there too and is not empty";
                    Directory.Delete(right);   // empty, else this fails
                }
                Directory.Move(wrong[0], target);
                return null;
            }
            catch (Exception error) { return error.Message; }
        }
    }
}
