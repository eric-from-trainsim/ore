// ORE - Other Route Editor
// File: BuildInfo.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-24 22:05 UTC  Created (user: a build number in the window bar). BuildNumber.txt (number, date and time) is in
//                         ORE.dll; pack.sh counts it up for each published build.

using System;
using System.IO;

namespace ORE
{
    /// <summary>Which build of ORE this is.</summary>
    public static class BuildInfo
    {
        /// <summary>The build number, or 0 when it is not known.</summary>
        public static readonly int Number;
        /// <summary>When it was built, as "2026-12-24 22:02 UTC" (empty when not known).</summary>
        public static readonly string Date = "";

        static BuildInfo()
        {
            try
            {
                using (var stream = typeof(BuildInfo).Assembly.GetManifestResourceStream("ORE.BuildNumber.txt"))
                using (var reader = new StreamReader(stream))
                    Parse(reader.ReadToEnd(), out Number, out Date);
            }
            catch (Exception) { }
        }

        public static void Parse(string text, out int number, out string date)
        {
            var parts = (text ?? "").Trim().Split(new[] { ' ' }, 2);
            date = parts.Length > 1 ? parts[1].Trim() : "";
            if (!int.TryParse(parts[0], out number)) { number = 0; date = ""; }
        }

        /// <summary>A name with the build number behind it, for a window bar: "Other Route Editor build 100".</summary>
        public static string Title(string name) => Number > 0 ? name + " build " + Number : name;
    }
}
