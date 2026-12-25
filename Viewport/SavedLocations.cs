// ORE - Other Route Editor
// File: Viewport/SavedLocations.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-16 22:40 UTC  Created. Camera places saved by the user (Position window > Save current, Locations menu),
//                         kept in the route's root folder as ORE-saved.mkr so the launcher's Marker list and
//                         other marker readers see them too. Each entry is a standard marker line
//                           Marker ( lon lat "name" 0 )
//                         followed by ORE's exact view in a Skip block, which marker readers ignore:
//                           Skip ( ORE_View ( "name" tileX tileZ x y z heading pitch ) )
//                         (x y z = MSTS metres within the tile, y = ground-level camera height minus 2 m as the
//                         launcher's starts; heading = compass degrees; pitch = degrees, up positive).
//                         Written as UTF-16 with the MSTS text header, the same as MSTS marker files.
//   2026-12-17 03:55 UTC  Rename() for Settings > Saved Locations.
//   2026-12-17 19:08 UTC  The file itself is read and written by the location store (ORE.Formats.MstsLocationStore,
//                         code moved unchanged); this class keeps the names, the lock and the Changed event.
//   2026-12-18 05:00 UTC  The store now keeps them in the per-route ORE-route.ini [Locations] and writes ORE-saved.mkr as
//                         an export (PathFor still names the .mkr).
//   2026-12-20 16:53 UTC  User rule: names, keys and file names compare case-insensitively (no case-sensitive lookups).
//   2026-12-23 11:59 UTC  Latitude / longitude follow the route's grid origin.
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Xna.Framework;
using Orts.Common;

namespace ORE
{
    public static class SavedLocations
    {
        public const string FileName = "ORE-saved.mkr";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly object Sync = new object();

        /// <summary>Raised (on the thread that saved or deleted) after the file changes.</summary>
        public static event Action Changed;

        public class Entry
        {
            public string Name;
            public double Latitude, Longitude;
            public OreStartLocation Place;
        }

        public static string PathFor(string routePath) => Path.Combine(routePath, FileName);

        /// <summary>The saved locations of a route, in file order (oldest first). Read through the location store.</summary>
        public static List<Entry> Read(string routePath)
        {
            lock (Sync)
                return ORE.Formats.RouteStores.Locations.Read(routePath);
        }

        /// <summary>A name not used yet: the given one, or "Location YYYY-MM-DD HH:MM" when empty; " (2)" etc. added if taken.</summary>
        public static string UniqueName(string routePath, string wanted)
        {
            var name = Clean(wanted);
            if (name.Length == 0)
                name = "Location " + DateTime.Now.ToString("yyyy-MM-dd HH:mm", Inv);
            var taken = new HashSet<string>(Read(routePath).Select(e => e.Name), StringComparer.OrdinalIgnoreCase);
            var result = name;
            for (var n = 2; taken.Contains(result); n++)
                result = name + " (" + n.ToString(Inv) + ")";
            return result;
        }

        /// <summary>Quotes and brackets would break the file, so they are dropped from names.</summary>
        static string Clean(string name) => new string((name ?? "").Where(c => c != '"' && c != '(' && c != ')' && !char.IsControl(c)).ToArray()).Trim();

        /// <summary>Add the place under a new name; returns the name used.</summary>
        public static string Add(string routePath, string wantedName, OreStartLocation place)
        {
            string name;
            lock (Sync)
            {
                name = UniqueName(routePath, wantedName);
                var entries = Read(routePath);
                ORE.Geo.GridOrigin.Use(routePath);
                var at = ORE.Geo.MstsGeo.ToLatLon(place.TileX, place.TileZ, place.X, place.Z);
                place.Description = "Saved location " + name;
                entries.Add(new Entry { Name = name, Latitude = at.Lat, Longitude = at.Lon, Place = place });
                Write(routePath, entries);
            }
            Changed?.Invoke();
            return name;
        }

        /// <summary>Remove a saved location by name.</summary>
        public static bool Delete(string routePath, string name)
        {
            lock (Sync)
            {
                var entries = Read(routePath);
                if (entries.RemoveAll(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)) == 0)
                    return false;
                Write(routePath, entries);
            }
            Changed?.Invoke();
            return true;
        }

        /// <summary>Rename a saved location; returns the name used (made unique), or null when it was not found.</summary>
        public static string Rename(string routePath, string oldName, string newName)
        {
            string name;
            lock (Sync)
            {
                var entries = Read(routePath);
                var entry = entries.Find(e => string.Equals(e.Name, oldName, StringComparison.OrdinalIgnoreCase));
                if (entry == null)
                    return null;
                var cleaned = Clean(newName);
                if (cleaned.Length == 0 || cleaned == oldName)
                    return oldName;
                var taken = new HashSet<string>(entries.Where(e => e != entry).Select(e => e.Name), StringComparer.OrdinalIgnoreCase);
                name = cleaned;
                for (var n = 2; taken.Contains(name); n++)
                    name = cleaned + " (" + n.ToString(Inv) + ")";
                entry.Name = name;
                entry.Place.Description = "Saved location " + name;
                Write(routePath, entries);
            }
            Changed?.Invoke();
            return name;
        }

        /// <summary>Write through the location store (under Sync).</summary>
        static void Write(string routePath, List<Entry> entries) => ORE.Formats.RouteStores.Locations.Write(routePath, entries);
    }
}
