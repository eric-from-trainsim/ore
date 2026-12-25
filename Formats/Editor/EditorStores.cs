// ORE - Other Route Editor
// File: Formats/Editor/EditorStores.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-17 19:08 UTC  Created (P1 storage layer). The stores for everything else ORE writes, and RouteStores, the
//                         one place the editor gets its stores from:
//                           IWorldStore       .w object edits (MSTS: WorldFileWriter, patches only changed blocks)
//                           IWorldSoundStore  .ws sound sources (MSTS: WorldSoundEdits documents)
//                           ITurntableStore   moving tables (MSTS: openrails\turntables.dat via TurntableEdits)
//                           ILocationStore    saved camera places (MSTS: ORE-saved.mkr marker file)
//                         The MSTS writers are unchanged (same bytes as before); the editor now reaches them only
//                         through these interfaces, so another store can replace one without touching the editor.
//                         Reading stays with the Open Rails readers (Orts.Formats.Msts) wherever they lose nothing.
//   2026-12-17 22:28 UTC  P2: References (object library, .ref) and Favorites (ORE-favorites.txt) stores registered.
//   2026-12-18 04:58 UTC  Saved locations live in the per-route preferences file ORE-route.ini [Locations]
//                         ("name" tileX tileZ x y z heading pitch lat lon). ORE-saved.mkr is still written on every change
//                         (launcher Marker list and other marker readers use it) and is read when the new file has no
//                         [Locations] section yet (migration).
//   2026-12-23 11:37 UTC  T8 (user): what the .w clean-up did goes into the log.
//   2026-12-23 11:59 UTC  Saved markers without an exact view follow the route's grid origin.
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Orts.Viewer3D;

namespace ORE.Formats
{
    /// <summary>Saves the editor's unsaved .w object edits (WorldEdits).</summary>
    public interface IWorldStore
    {
        string Name { get; }
        StoreResult SaveEdits(string routePath);
    }

    /// <summary>Saves the editor's unsaved world sound edits (WorldSoundEdits).</summary>
    public interface IWorldSoundStore
    {
        string Name { get; }
        StoreResult SaveEdits();
    }

    /// <summary>Saves the editor's unsaved moving-table edits (TurntableEdits).</summary>
    public interface ITurntableStore
    {
        string Name { get; }
        StoreResult SaveEdits();
    }

    /// <summary>Reads and writes the saved camera places of a route.</summary>
    public interface ILocationStore
    {
        string Name { get; }
        List<SavedLocations.Entry> Read(string routePath);
        void Write(string routePath, List<SavedLocations.Entry> entries);
    }

    /// <summary>The stores in use. Today all are the MSTS file stores.</summary>
    public static class RouteStores
    {
        public static ITrackNetworkStore Network = new MstsTrackNetworkStore();
        public static IWorldStore World = new MstsWorldStore();
        public static IWorldSoundStore WorldSound = new MstsWorldSoundStore();
        public static ITurntableStore Turntables = new MstsTurntableStore();
        public static ILocationStore Locations = new MstsLocationStore();
        public static IReferenceStore References = new MstsReferenceStore();
        public static IFavoritesStore Favorites = new MstsFavoritesStore();

        /// <summary>One line for the log: which store writes what.</summary>
        public static string Describe() => "Stores: network = " + Network.Name + "; world = " + World.Name + "; sound = " + WorldSound.Name
            + "; turntables = " + Turntables.Name + "; locations = " + Locations.Name + "; library = " + References.Name + "; favorites = " + Favorites.Name;
    }

    public sealed class MstsWorldStore : IWorldStore
    {
        public string Name => "MSTS .w files";

        public StoreResult SaveEdits(string routePath)
        {
            var saved = WorldFileWriter.SaveAll(routePath);
            var result = new StoreResult { FilesWritten = saved.FilesSaved, ObjectsSaved = saved.ObjectsSaved };
            result.Backups.AddRange(saved.Backups);
            result.Problems.AddRange(saved.Problems);
            foreach (var line in saved.Cleaned) OreLog.Step("Save: cleaned " + line);
            return result;
        }
    }

    public sealed class MstsWorldSoundStore : IWorldSoundStore
    {
        public string Name => "MSTS .ws files";

        public StoreResult SaveEdits()
        {
            var saved = WorldSoundEdits.SaveAll();
            var result = new StoreResult { FilesWritten = saved.FilesSaved };
            result.Backups.AddRange(saved.Backups);
            result.Problems.AddRange(saved.Problems);
            result.Tiles.AddRange(saved.Tiles);
            return result;
        }
    }

    public sealed class MstsTurntableStore : ITurntableStore
    {
        public string Name => "openrails\\turntables.dat";

        public StoreResult SaveEdits()
        {
            var (saved, backup, problem) = TurntableEdits.Save();
            var result = new StoreResult { FilesWritten = saved ? 1 : 0 };
            if (backup != null) result.Backups.Add(backup);
            if (problem != null) result.Problems.Add(problem);
            return result;
        }
    }

    /// <summary>Saved locations: ORE-route.ini [Locations] first; ORE-saved.mkr in the route folder is the export (standard
    /// Marker lines read by marker readers and the launcher, plus ORE's exact view in Skip ( ORE_View ( ... ) ) blocks,
    /// UTF-16 with the MSTS text header) and the source when the preferences file has no locations yet.</summary>
    public sealed class MstsLocationStore : ILocationStore
    {
        const string Header = "SIMISA@@@@@@@@@@JINX0M0t______";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public string Name => RoutePreferences.FileName + " [Locations] + ORE-saved.mkr";

        public List<SavedLocations.Entry> Read(string routePath)
        {
            var prefs = RoutePreferences.Read(routePath);
            if (!prefs.Has(RoutePreferences.LocationsSection))
                return ReadMarkers(routePath);
            var result = new List<SavedLocations.Entry>();
            foreach (var line in prefs.Get(RoutePreferences.LocationsSection))
            {
                var match = PrefsLine.Match(line);
                if (!match.Success) continue;
                var v = match.Groups["v"].Value.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(t => double.Parse(t, NumberStyles.Float, Inv)).ToArray();
                if (v.Length < 9) continue;
                var name = match.Groups["name"].Value;
                result.Add(new SavedLocations.Entry
                {
                    Name = name,
                    Latitude = v[7],
                    Longitude = v[8],
                    Place = new OreStartLocation
                    {
                        HasStart = true,
                        TileX = (int)v[0],
                        TileZ = (int)v[1],
                        X = (float)v[2],
                        Y = (float)v[3],
                        Z = (float)v[4],
                        HasHeading = true,
                        HeadingDeg = (float)v[5],
                        HasPitch = true,
                        PitchDeg = (float)v[6],
                        Description = "Saved location " + name,
                    },
                });
            }
            return result;
        }

        static readonly Regex PrefsLine = new Regex(@"^\s*""(?<name>[^""]*)""\s+(?<v>[-+0-9.eE\s]+)$");

        public void Write(string routePath, List<SavedLocations.Entry> entries)
        {
            var lines = entries.Select(e =>
            {
                var p = e.Place;
                return string.Format(Inv, "\"{0}\" {1} {2} {3:0.000} {4:0.000} {5:0.000} {6:0.0} {7:0.0} {8:0.0000000} {9:0.0000000}",
                    e.Name, p.TileX, p.TileZ, p.X, p.Y, p.Z, p.HasHeading ? p.HeadingDeg : 0, p.HasPitch ? p.PitchDeg : 0, e.Latitude, e.Longitude);
            }).ToList();
            RoutePreferences.Update(routePath, prefs => prefs.Set(RoutePreferences.LocationsSection, lines));
            WriteMarkers(routePath, entries);
        }

        static readonly Regex MarkerLine = new Regex(@"marker\s*\(\s*(?<lon>[-+0-9.eE]+)\s+(?<lat>[-+0-9.eE]+)\s+""(?<name>[^""]*)""", RegexOptions.IgnoreCase);
        static readonly Regex ViewLine = new Regex(@"ORE_View\s*\(\s*""(?<name>[^""]*)""\s+(?<v>(?:[-+0-9.eE]+\s+){6}[-+0-9.eE]+)\s*\)", RegexOptions.IgnoreCase);

        /// <summary>ORE-saved.mkr: the saved locations of a route, in file order (oldest first).</summary>
        public List<SavedLocations.Entry> ReadMarkers(string routePath)
        {
            var result = new List<SavedLocations.Entry>();
            var path = SavedLocations.PathFor(routePath);
            if (!File.Exists(path))
                return result;
            ORE.Geo.GridOrigin.Use(routePath);
            var text = File.ReadAllText(path);
            var views = new Dictionary<string, OreStartLocation>(StringComparer.Ordinal);
            foreach (Match match in ViewLine.Matches(text))
            {
                var v = match.Groups["v"].Value.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(t => double.Parse(t, NumberStyles.Float, Inv)).ToArray();
                var name = match.Groups["name"].Value;
                views[name] = new OreStartLocation
                {
                    HasStart = true,
                    TileX = (int)v[0],
                    TileZ = (int)v[1],
                    X = (float)v[2],
                    Y = (float)v[3],
                    Z = (float)v[4],
                    HasHeading = true,
                    HeadingDeg = (float)v[5],
                    HasPitch = true,
                    PitchDeg = (float)v[6],
                    Description = "Saved location " + name,
                };
            }
            foreach (Match match in MarkerLine.Matches(text))
            {
                if (!double.TryParse(match.Groups["lon"].Value, NumberStyles.Float, Inv, out var lon) ||
                    !double.TryParse(match.Groups["lat"].Value, NumberStyles.Float, Inv, out var lat))
                    continue;
                var name = match.Groups["name"].Value;
                if (!views.TryGetValue(name, out var place))
                {
                    // A marker added by another program: latitude/longitude only.
                    if (!RouteMarkers.ToTile(lat, lon, out var tileX, out var tileZ, out var x, out var z))
                        continue;
                    place = new OreStartLocation { HasStart = true, TileX = tileX, TileZ = tileZ, X = (float)x, Y = 0, Z = (float)z, Description = "Saved location " + name };
                }
                result.Add(new SavedLocations.Entry { Name = name, Latitude = lat, Longitude = lon, Place = place });
            }
            return result;
        }

        /// <summary>ORE-saved.mkr export.</summary>
        public void WriteMarkers(string routePath, List<SavedLocations.Entry> entries)
        {
            var text = new StringBuilder();
            text.Append(Header).Append("\r\n\r\n");
            text.Append("comment ( \"Saved by ORE, Other Route Editor. Each ORE_View block holds the exact camera view.\" )\r\n");
            foreach (var e in entries)
            {
                var p = e.Place;
                text.AppendFormat(Inv, "Marker ( {0:0.0000000} {1:0.0000000} \"{2}\" 0 )\r\n", e.Longitude, e.Latitude, e.Name);
                text.AppendFormat(Inv, "Skip ( ORE_View ( \"{0}\" {1} {2} {3:0.000} {4:0.000} {5:0.000} {6:0.0} {7:0.0} ) )\r\n",
                    e.Name, p.TileX, p.TileZ, p.X, p.Y, p.Z, p.HasHeading ? p.HeadingDeg : 0, p.HasPitch ? p.PitchDeg : 0);
            }
            var path = SavedLocations.PathFor(routePath);
            var temp = path + ".tmp";
            File.WriteAllText(temp, text.ToString(), new UnicodeEncoding(false, true));
            if (File.Exists(path))
                File.Replace(temp, path, null);
            else
                File.Move(temp, path);
        }
    }
}
