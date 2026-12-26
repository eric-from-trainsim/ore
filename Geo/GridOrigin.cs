// ORE - Other Route Editor
// File: Geo/GridOrigin.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-23 11:59 UTC  Created (user 2026-12-23: which latitude / longitude origin a route uses is a route setting, Open
//                         Rails' for new routes). Route editors do not all start the MSTS tile grid at the same
//                         corner: on the second grid a latitude / longitude lands 11 m further east and 16 m further south. Setting
//                         gridOrigin; every conversion goes through MstsGeo, so imagery, height imports, the map
//                         overlays, marker flags and typed or shown coordinates always agree.
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-25 03:20 UTC  User: the second grid is called alternate in settings and code; the older name in a route is still understood.
//   2026-12-26 17:11 UTC  User: no route-specific settings. The origin is a fact about the route, so it is still kept with it; the Settings row shows the chosen route's.
//   2026-12-26 17:19 UTC  User: values of a route are stored in the route folder, so they go with it. A route that follows the program's setting gets it written down.

using System;

namespace ORE.Geo
{
    /// <summary>Which program's tile grid the route in use follows for latitude / longitude.</summary>
    public static class GridOrigin
    {
        public const string Key = "gridOrigin", OpenRails = "openrails", Alternate = "alternate";
        /// <summary>The second grid seen from Open Rails': metres east and north that a place moves by.</summary>
        public const double AlternateEast = 11, AlternateNorth = -16;

        /// <summary>The setting's text for a route: its own value, else the one for all routes.</summary>
        public static Func<string, string> ValueFor = routePath => Own(routePath) ?? EditorSettings.Current.GetText(Key);

        /// <summary>The origin kept in the route's ORE-route.ini, or null.</summary>
        public static string Own(string routePath)
        {
            if (string.IsNullOrEmpty(routePath) || !ORE.Formats.RoutePreferences.ReadSettings(routePath).TryGetValue(Key, out var own)) return null;
            return IsAlternateText(own) ? Alternate : OpenRails;
        }

        /// <summary>Keeps the origin with a route. Other values left in that section by older builds go.</summary>
        public static void Keep(string routePath, string value)
        {
            var own = Own(routePath);
            // Open Rails' grid needs no entry, unless the program's setting says otherwise on some computer.
            if (own == null && !IsAlternateText(value) && !IsAlternateText(ValueFor(routePath))) return;
            if (string.Equals(own, value, StringComparison.OrdinalIgnoreCase)) return;
            var result = ORE.Formats.RoutePreferences.WriteSettings(routePath, new System.Collections.Generic.Dictionary<string, string> { [Key] = value });
            if (!result.Ok) throw new System.IO.IOException(string.Join("\n", result.Problems));
        }

        /// <summary>A route without an origin of its own that follows the program's setting: writes it into the route folder, so the route means
        /// the same on another computer.</summary>
        public static void WriteDown(string routePath)
        {
            if (Own(routePath) == null && IsAlternateText(ValueFor(routePath))) Keep(routePath, Alternate);
        }

        /// <summary>True when the route in use follows the second grid, not Open Rails'.</summary>
        public static bool IsAlternate { get => alternate; private set => alternate = value; }
        static volatile bool alternate;

        /// <summary>True for "alternate" and for the name earlier builds saved for the second grid: anything but openrails or nothing.</summary>
        public static bool IsAlternateText(string text) =>
            !string.IsNullOrWhiteSpace(text) && !string.Equals(text.Trim(), OpenRails, StringComparison.OrdinalIgnoreCase);

        /// <summary>Takes over a route's setting (null = Open Rails). True when that changed something.</summary>
        public static bool Use(string routePath)
        {
            var was = alternate;
            alternate = !string.IsNullOrEmpty(routePath) && IsAlternateText(ValueFor(routePath));
            return was != alternate;
        }

        internal static double East => alternate ? AlternateEast : 0;
        internal static double North => alternate ? AlternateNorth : 0;
    }
}
