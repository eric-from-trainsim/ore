// ORE - Other Route Editor
// File: Viewport/RouteMarkers.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-16 06:16 UTC  Created. Markers from the .mkr and .kml files in a route's root folder
//                         (.mkr: Marker ( lon lat "name" type ); .kml: Placemark name + Point
//                         coordinates "lon,lat[,alt]"; lines and polygons are skipped). Latitude/longitude go to MSTS
//                         tiles with the interrupted Goode homolosine (IGH) projection MSTS uses.
//                         Height is not known: the
//                         camera starts at 0 m and is lifted above the terrain.
//   2026-12-16 22:40 UTC  ORE-saved.mkr (SavedLocations) gives its exact saved views: place, height, heading, pitch.
//   2026-12-20 16:53 UTC  User rule: names, keys and file names compare case-insensitively (no case-sensitive lookups).
//   2026-12-22 20:13 UTC  ParseCoordinates: typed latitude longitude or tile x z (Position window, G11).
//   2026-12-23 11:59 UTC  Flags and typed coordinates use the same conversion as imagery and heights (MstsGeo) on the route's grid
//                         origin. They followed the second grid origin (GridOrigin) before, up to 19 m from the imagery.
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-27 19:29 UTC  ParseTile: a typed tile (Position window, To tile).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;

namespace ORE
{
    public static class RouteMarkers
    {
        /// <summary>Every marker in the route folder's *.mkr and *.kml files, sorted by name.</summary>
        public static List<RouteLocation> Read(string routePath)
        {
            var result = new List<RouteLocation>();
            if (string.IsNullOrEmpty(routePath) || !Directory.Exists(routePath))
                return result;
            ORE.Geo.GridOrigin.Use(routePath);
            foreach (var file in Directory.EnumerateFiles(routePath))
            {
                var extension = Path.GetExtension(file).ToLowerInvariant();
                try
                {
                    if (string.Equals(Path.GetFileName(file), SavedLocations.FileName, StringComparison.OrdinalIgnoreCase))
                        foreach (var saved in SavedLocations.Read(routePath))
                            result.Add(new RouteLocation { Text = saved.Name + "  (" + SavedLocations.FileName + ")", Start = saved.Place });
                    else if (extension == ".mkr")
                        ReadMkr(file, result);
                    else if (extension == ".kml")
                        ReadKml(file, result);
                }
                catch (Exception error)
                {
                    System.Diagnostics.Trace.TraceWarning("ORE markers {0}: {1}", file, error.Message);
                }
            }
            return result.OrderBy(r => r.Text, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        static readonly Regex MkrMarker = new Regex(@"marker\s*\(\s*(?<lon>[-+0-9.eE]+)\s+(?<lat>[-+0-9.eE]+)\s+(?:""(?<qname>[^""]*)""|(?<name>[^\s)]+))",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        static void ReadMkr(string file, List<RouteLocation> output)
        {
            var text = File.ReadAllText(file); // detects the UTF-16 BOM MSTS files usually have
            var source = Path.GetFileName(file);
            foreach (Match match in MkrMarker.Matches(text))
            {
                if (!double.TryParse(match.Groups["lon"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var lon) ||
                    !double.TryParse(match.Groups["lat"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var lat))
                    continue;
                var name = match.Groups["qname"].Success ? match.Groups["qname"].Value : match.Groups["name"].Value;
                Add(output, name, source, lat, lon);
            }
        }

        static void ReadKml(string file, List<RouteLocation> output)
        {
            var document = new XmlDocument();
            document.Load(file);
            var source = Path.GetFileName(file);
            foreach (XmlNode placemark in document.GetElementsByTagName("Placemark"))
            {
                string name = null, coordinates = null;
                foreach (XmlNode child in placemark.ChildNodes)
                {
                    if (string.Equals(child.LocalName, "name", StringComparison.OrdinalIgnoreCase))
                        name = child.InnerText.Trim();
                    else if (string.Equals(child.LocalName, "Point", StringComparison.OrdinalIgnoreCase))
                        foreach (XmlNode pointChild in child.ChildNodes)
                            if (string.Equals(pointChild.LocalName, "coordinates", StringComparison.OrdinalIgnoreCase))
                                coordinates = pointChild.InnerText.Trim();
                }
                if (coordinates == null)
                    continue; // lines and polygons are not places
                var parts = coordinates.Split(new[] { ',', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2 ||
                    !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var lon) ||
                    !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat))
                    continue;
                Add(output, string.IsNullOrEmpty(name) ? "(unnamed)" : name, source, lat, lon);
            }
        }

        static void Add(List<RouteLocation> output, string name, string source, double lat, double lon)
        {
            if (!ToTile(lat, lon, out var tileX, out var tileZ, out var x, out var z))
                return;
            output.Add(new RouteLocation
            {
                Text = name + "  (" + source + ")",
                Start = new OreStartLocation { HasStart = true, TileX = tileX, TileZ = tileZ, X = (float)x, Y = 0, Z = (float)z, Description = "Marker " + name + " (" + source + ")" },
            });
        }

        /// <summary>"tileX tileZ": the middle of that tile. Null with the problem.</summary>
        public static OreStartLocation ParseTile(string text, out string problem)
        {
            var numbers = (text ?? "").Trim();
            if (numbers.StartsWith("tile", StringComparison.OrdinalIgnoreCase)) numbers = numbers.Substring(4);
            var parts = numbers.Split(new[] { ' ', ',', ';', '\t', ':' }, StringSplitOptions.RemoveEmptyEntries);
            problem = "Type the tile's X and Z, such as -12308 14105";
            if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var tileX)
                || !int.TryParse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var tileZ)) return null;
            if (!ORE.Geo.MstsGeo.OnMap(tileX, tileZ, 0, 0)) { problem = "Tile " + tileX + " " + tileZ + " is not on the MSTS map"; return null; }
            problem = null;
            return new OreStartLocation { HasStart = true, TileX = tileX, TileZ = tileZ, X = 0, Y = 0, Z = 0, Description = "Typed tile" };
        }

        /// <summary>"lat lon" (degrees, also with N S E W) or "tileX tileZ [x z]"; whole numbers beyond 180 are tiles. Null with the problem.</summary>
        public static OreStartLocation ParseCoordinates(string text, out string problem)
        {
            problem = "Type latitude longitude, or tile x z and metres x z";
            var t = (text ?? "").Trim().ToUpperInvariant();
            var tile = t.StartsWith("TILE", StringComparison.Ordinal);
            if (tile) t = t.Substring(4);
            // 36.0123, -106.0456 and 36.0123 -106.0456; a decimal comma can't be told from a separator.
            var parts = t.Split(new[] { ' ', ',', ';', '\t', ':', '\u00B0' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            for (var i = parts.Count - 1; i > 0; i--)
                if (parts[i] == "N" || parts[i] == "S" || parts[i] == "E" || parts[i] == "W") { parts[i - 1] += parts[i]; parts.RemoveAt(i); }
            var numbers = new List<double>();
            foreach (var part in parts)
            {
                var p = part; var sign = 1;
                if (p.Length > 1 && "NSEW".IndexOf(p[p.Length - 1]) >= 0) { if ("SW".IndexOf(p[p.Length - 1]) >= 0) sign = -1; p = p.Substring(0, p.Length - 1); }
                if (!double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) { problem = "'" + part + "' is not a number"; return null; }
                numbers.Add(sign * v);
            }
            int tx, tz; double x = 0, z = 0;
            if (numbers.Count == 4 || numbers.Count == 2 && (tile || Math.Abs(numbers[0]) > 180 || Math.Abs(numbers[1]) > 180))
            {
                if (numbers[0] != Math.Floor(numbers[0]) || numbers[1] != Math.Floor(numbers[1])) { problem = "Tile numbers are whole numbers"; return null; }
                tx = (int)numbers[0]; tz = (int)numbers[1];
                if (numbers.Count == 4) { x = numbers[2]; z = numbers[3]; }
                if (Math.Abs(x) > 1024 || Math.Abs(z) > 1024) { problem = "Metres in the tile run from -1024 to 1024"; return null; }
            }
            else if (numbers.Count == 2)
            {
                if (Math.Abs(numbers[0]) > 90) { problem = "Latitude comes first, -90 to 90"; return null; }
                if (!ToTile(numbers[0], numbers[1], out tx, out tz, out x, out z)) { problem = "That place is not on the MSTS map"; return null; }
            }
            else return null;
            problem = null;
            return new OreStartLocation { HasStart = true, TileX = tx, TileZ = tz, X = (float)x, Z = (float)z, Y = 0, Description = "Typed coordinates" };
        }

        /// <summary>Latitude/longitude (degrees) to MSTS tile and local X/Z (metres, -1024..1024, Z north), on the grid the route follows (GridOrigin).</summary>
        public static bool ToTile(double latDeg, double lonDeg, out int tileX, out int tileZ, out double x, out double z)
        {
            tileX = tileZ = 0;
            x = z = 0;
            if (!(Math.Abs(latDeg) <= 90) || !(Math.Abs(lonDeg) <= 360))
                return false;
            ORE.Geo.MstsGeo.LatLonToWorld(new ORE.Geo.LatLon(latDeg, lonDeg), out var worldX, out var worldZ);
            if (double.IsNaN(worldX) || double.IsNaN(worldZ))
                return false;
            tileX = (int)Math.Floor((worldX + 1024) / 2048);
            tileZ = (int)Math.Floor((worldZ + 1024) / 2048);
            x = worldX - tileX * 2048.0;
            z = worldZ - tileZ * 2048.0;
            return true;
        }
    }
}
