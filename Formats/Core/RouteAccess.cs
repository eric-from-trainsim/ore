// ORE - Other Route Editor
// File: Formats/Core/RouteAccess.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-23 11:31 UTC  Created (user 2026-12-23, T1: open a route read-only). Settings > Route Files > Write enabled off
//                         (all routes or this route), or the launcher's Read-only tick. Every writer asks Demand() first.
//   2026-12-28 21:59 UTC  Read-only too while another ORE has the route (RouteLock).

using System;
using System.IO;

namespace ORE.Formats
{
    /// <summary>May ORE write into the open route? Changes can still be tried in the 3D view; nothing reaches the route's files.</summary>
    public static class RouteAccess
    {
        public const string Message = "This route is open read-only: nothing is written to it.";
        public static string HowTo => RouteLock.Blocked && !Ticked && WriteEnabled()
            ? (RouteLock.Holder != null ? RouteLock.Holder.Who + " is editing it. " : "") + "File > Reopen opens it for editing when it is free, and lets you take it over when it is not."
            : "To save, turn Settings > Route Files > Write enabled on, or open the route without the launcher's Read-only tick.";

        /// <summary>The open route's folder (null = no route open: nothing is held back).</summary>
        public static string RoutePath { get; private set; }

        /// <summary>The launcher's tick, for this opening only.</summary>
        public static bool Ticked { get; private set; }

        /// <summary>The setting (replaced in tests).</summary>
        public static Func<bool> WriteEnabled = () => EditorSettings.Current.GetBool("writeEnabled", true);

        public static bool ReadOnly => RoutePath != null && (Ticked || !WriteEnabled() || RouteLock.Blocked);

        public static void Open(string routePath, bool readOnly)
        {
            RoutePath = string.IsNullOrEmpty(routePath) ? null : Path.GetFullPath(routePath).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            Ticked = readOnly;
        }

        public static void Close() => Open(null, false);

        /// <summary>Stops a write (or delete) of a file of a read-only route. ORE-route.ini may be changed
        /// (favorites, saved locations), but not while another ORE has the route.</summary>
        public static void Demand(string path)
        {
            var route = RoutePath;
            if (route == null || !Path.GetFullPath(path).StartsWith(route, StringComparison.OrdinalIgnoreCase) || !ReadOnly) return;
            if (!RouteLock.Blocked && string.Equals(Path.GetFileName(path), RoutePreferences.FileName, StringComparison.OrdinalIgnoreCase)) return;
            throw new UnauthorizedAccessException(Message + " (" + Path.GetFileName(path) + ")");
        }
    }
}
