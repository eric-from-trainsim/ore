// ORE - Other Route Editor
// File: Viewport/RouteLocations.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-16 01:44 UTC  Created. Places to start at or jump to, shared by the launcher and the Position window:
//                         path starts (Open Rails ORTS.Menu paths, camera at the first node facing along the path)
//                         and the track database's stations (at their first platform), platforms and sidings.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Orts.Formats.Msts;
using MenuFolder = ORTS.Menu.Folder;
using MenuPath = ORTS.Menu.Path;
using MenuRoute = ORTS.Menu.Route;

namespace ORE
{
    /// <summary>A named place in a route.</summary>
    public sealed class RouteLocation
    {
        public string Text;
        public OreStartLocation Start;
        public override string ToString() => Text;
    }

    public static class RouteLocations
    {
        static readonly object Lock = new object();
        static readonly Dictionary<string, List<RouteLocation>> TrackCache = new Dictionary<string, List<RouteLocation>>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, List<RouteLocation>> PathCache = new Dictionary<string, List<RouteLocation>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Each distinct path start (as Menu.exe's "Starting at"), sorted; the first path from there gives the heading.</summary>
        public static List<RouteLocation> PathStarts(string routePath)
        {
            lock (Lock)
                if (PathCache.TryGetValue(routePath, out var cached))
                    return cached;
            var list = new List<RouteLocation>();
            try
            {
                var full = Path.GetFullPath(routePath).TrimEnd('\\', '/');
                var content = Directory.GetParent(Directory.GetParent(full).FullName).FullName;
                var route = MenuRoute.GetRoutes(new MenuFolder("ORE", content)).FirstOrDefault(r => string.Equals(Path.GetFullPath(r.Path).TrimEnd('\\', '/'), full, StringComparison.OrdinalIgnoreCase));
                if (route != null)
                {
                    var paths = MenuPath.GetPaths(route, true).Where(p => p != null).ToList();
                    foreach (var start in paths.Select(p => p.Start).Distinct().OrderBy(s => s, StringComparer.CurrentCultureIgnoreCase))
                    {
                        var path = paths.Where(p => p.Start == start).OrderBy(p => p.End, StringComparer.CurrentCultureIgnoreCase).First();
                        var location = OreStartLocation.FromPath(path.FilePath, path.Start);
                        if (location.HasStart)
                            list.Add(new RouteLocation { Text = start, Start = location });
                    }
                }
            }
            catch (Exception error)
            {
                OreLog.Write("Locations: could not read the paths of " + routePath + ": " + error.Message);
            }
            lock (Lock)
                PathCache[routePath] = list;
            return list;
        }

        /// <summary>Stations (at their first platform), platforms and sidings from the route's .tdb, each group sorted.</summary>
        public static List<RouteLocation> TrackItems(string routePath)
        {
            lock (Lock)
                if (TrackCache.TryGetValue(routePath, out var cached))
                    return cached;
            var list = new List<RouteLocation>();
            try
            {
                var tdbPath = Directory.GetFiles(routePath, "*.tdb").FirstOrDefault();
                var items = tdbPath != null ? new TrackDatabaseFile(tdbPath).TrackDB?.TrItemTable : null;
                if (items != null)
                {
                    var stations = new Dictionary<string, RouteLocation>(StringComparer.CurrentCultureIgnoreCase);
                    var platforms = new List<RouteLocation>();
                    var sidings = new List<RouteLocation>();
                    var seen = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
                    foreach (var item in items)
                    {
                        if (item is PlatformItem platform)
                        {
                            var station = (platform.Station ?? "").Trim();
                            if (station.Length > 0 && !stations.ContainsKey(station))
                                stations.Add(station, Location("Station: " + station, platform));
                            var name = (platform.ItemName ?? "").Trim();
                            var text = "Platform: " + (name.Length > 0 ? name : "(no name)") + (station.Length > 0 ? "  (" + station + ")" : "");
                            if (seen.Add(text))
                                platforms.Add(Location(text, platform));
                        }
                        else if (item is SidingItem siding)
                        {
                            var name = (siding.ItemName ?? "").Trim();
                            var text = "Siding: " + (name.Length > 0 ? name : "(no name)");
                            if (seen.Add(text))
                                sidings.Add(Location(text, siding));
                        }
                    }
                    list.AddRange(stations.Values.OrderBy(l => l.Text, StringComparer.CurrentCultureIgnoreCase));
                    list.AddRange(platforms.OrderBy(l => l.Text, StringComparer.CurrentCultureIgnoreCase));
                    list.AddRange(sidings.OrderBy(l => l.Text, StringComparer.CurrentCultureIgnoreCase));
                }
            }
            catch (Exception error)
            {
                OreLog.Write("Locations: could not read the track database of " + routePath + ": " + error.Message);
            }
            lock (Lock)
                TrackCache[routePath] = list;
            return list;
        }

        static RouteLocation Location(string text, TrItem item)
        {
            return new RouteLocation
            {
                Text = text,
                Start = new OreStartLocation { HasStart = true, TileX = item.TileX, TileZ = item.TileZ, X = item.X, Y = item.Y, Z = item.Z, Description = text },
            };
        }
    }
}
