// ORE - Other Route Editor
// File: Viewport/EditorSession.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-16 01:25 UTC  Created. What happens when the 3D window closes: quit, back to the launcher (File > Open),
//                         or open the same route again (File > Reopen, unsaved changes dropped). Both restart
//                         ORE.exe, so every Open Rails object of the old session is gone; Reopen passes the route,
//                         time, season, weather and the camera's place on the command line (--ore-reopen ...).
//   2026-12-20 16:53 UTC  User rule: names, keys and file names compare case-insensitively (no case-sensitive lookups).
//   2026-12-23 11:31 UTC  T1: asks RouteAccess first (read-only route).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Orts.Formats.Msts;
using Orts.Viewer3D.Processes;

namespace ORE
{
    public enum ViewportExit { Quit, Launcher, Reopen }

    public static class EditorSession
    {
        public const string ReopenArgument = "--ore-reopen";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>Set by the File menu before the 3D window closes.</summary>
        public static volatile ViewportExit Exit = ViewportExit.Quit;
        /// <summary>For Reopen: what to open.</summary>
        public static OreRouteStart ReopenStart;

        /// <summary>Start a new ORE.exe for Open (launcher) or Reopen; called after the 3D window has closed.</summary>
        public static void StartNextIfAsked()
        {
            if (Exit == ViewportExit.Quit)
                return;
            var info = new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false };
            if (Exit == ViewportExit.Reopen && ReopenStart != null)
                foreach (var argument in ToArgs(ReopenStart))
                    info.ArgumentList.Add(argument);
            OreLog.Step("Session: starting ORE again (" + Exit + ")");
            Process.Start(info);
        }

        static IEnumerable<string> ToArgs(OreRouteStart start)
        {
            yield return ReopenArgument;
            yield return "route=" + start.RoutePath;
            yield return "time=" + ((long)start.Time.TotalSeconds).ToString(Inv);
            yield return "season=" + start.Season;
            yield return "weather=" + start.Weather;
            if (start.ReadOnly) yield return "readonly=1";
            var s = start.StartLocation;
            if (s != null && s.HasStart)
                yield return string.Format(Inv, "at={0},{1},{2:R},{3:R},{4:R},{5}", s.TileX, s.TileZ, s.X, s.Y, s.Z, s.HasHeading ? s.HeadingDeg.ToString("R", Inv) : "");
        }

        /// <summary>The route to reopen from the command line, or null when ORE was started normally.</summary>
        public static OreRouteStart FromArgs(string[] args)
        {
            if (args == null || Array.IndexOf(args, ReopenArgument) < 0)
                return null;
            var start = new OreRouteStart();
            foreach (var arg in args)
            {
                var equals = arg.IndexOf('=');
                if (equals < 0)
                    continue;
                var key = arg.Substring(0, equals);
                var value = arg.Substring(equals + 1);
                switch (key.Trim().ToLowerInvariant())
                {
                    case "route": start.RoutePath = value; break;
                    case "time": if (long.TryParse(value, NumberStyles.Integer, Inv, out var seconds)) start.Time = TimeSpan.FromSeconds(seconds); break;
                    case "season": if (Enum.TryParse<SeasonType>(value, true, out var season)) start.Season = season; break;
                    case "weather": if (Enum.TryParse<WeatherType>(value, true, out var weather)) start.Weather = weather; break;
                    case "readonly": start.ReadOnly = value == "1"; break;
                    case "at":
                        var p = value.Split(',');
                        if (p.Length >= 5 && int.TryParse(p[0], NumberStyles.Integer, Inv, out var tx) && int.TryParse(p[1], NumberStyles.Integer, Inv, out var tz)
                            && float.TryParse(p[2], NumberStyles.Float, Inv, out var x) && float.TryParse(p[3], NumberStyles.Float, Inv, out var y) && float.TryParse(p[4], NumberStyles.Float, Inv, out var z))
                        {
                            var at = new OreStartLocation { HasStart = true, TileX = tx, TileZ = tz, X = x, Y = y, Z = z, Description = "Reopened at the camera's last place" };
                            if (p.Length >= 6 && float.TryParse(p[5], NumberStyles.Float, Inv, out var heading))
                            {
                                at.HasHeading = true;
                                at.HeadingDeg = heading;
                            }
                            start.StartLocation = at;
                        }
                        break;
                }
            }
            return string.IsNullOrEmpty(start.RoutePath) ? null : start;
        }
    }
}
