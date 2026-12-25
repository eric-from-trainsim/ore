// ORE - Other Route Editor
// File: Imagery/ImageryOffset.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-22 02:45 UTC  Created (user, 12-22: imagery mapping needs an offset in metres on lat and long, saved at route level).
//                         Route-level offset in ORE-route.ini [Imagery] (latOffsetM = north, lonOffsetM = east, metres).
//                         The photo for a ground point p is taken from the place p minus the offset, so a positive value
//                         moves the imagery north / east on the ground. Used by every map-imagery tile footprint and by the
//                         OSM overlay, so both line up with the terrain.
//   2026-12-22 17:51 UTC  PlaceOf and FileTag, shared with the height download and import (user: every
//                         map overlay, LIDAR included, uses the same route offset).
//   2026-12-23 11:59 UTC  Downloads for the second grid origin (GridOrigin) have their own file names.
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-25 03:20 UTC  User: file name tag of the second grid is _alt.

using System;
using System.Globalization;
using ORE.Formats;
using ORE.Geo;

namespace ORE.Imagery
{
    public static class ImageryOffset
    {
        const string Section = "Imagery";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>Metres east (+) and north (+) added to the imagery mapping for the open route.</summary>
        public static volatile float EastM, NorthM;

        /// <summary>Latitude / longitude the data for a ground point (metres in the tile) is taken from.</summary>
        public static LatLon PlaceOf(int tileX, int tileZ, double x, double z) => MstsGeo.ToLatLon(tileX, tileZ, x - EastM, z - NorthM);

        /// <summary>Part of a per-tile download's file name: empty without an offset, so files made for one offset are not
        /// taken for another ("" or "_n5e-12.5").</summary>
        public static string FileTag => (GridOrigin.IsAlternate ? "_alt" : "") + (EastM == 0 && NorthM == 0 ? "" :
            "_n" + NorthM.ToString("0.###", Inv) + "e" + EastM.ToString("0.###", Inv));

        /// <summary>Read the route's offset (zero when none is saved). Call when a route opens.</summary>
        public static void Load(string routePath)
        {
            EastM = 0; NorthM = 0;
            if (routePath == null || !RoutePreferences.Exists(routePath)) return;
            foreach (var line in RoutePreferences.Read(routePath).Get(Section))
            {
                var eq = line.IndexOf('=');
                if (eq <= 0) continue;
                var key = line.Substring(0, eq).Trim();
                var text = line.Substring(eq + 1).Trim();
                if (!float.TryParse(text, NumberStyles.Float, Inv, out var value)) continue;
                if (key.Equals("lonOffsetM", StringComparison.OrdinalIgnoreCase)) EastM = value;
                else if (key.Equals("latOffsetM", StringComparison.OrdinalIgnoreCase)) NorthM = value;
            }
        }

        /// <summary>Save the offset into the route's ORE-route.ini (its own section, other sections kept).</summary>
        public static void Save(string routePath, float northM, float eastM)
        {
            RoutePreferences.Update(routePath, prefs => prefs.Set(Section, new[]
            {
                "latOffsetM = " + northM.ToString("0.###", Inv),
                "lonOffsetM = " + eastM.ToString("0.###", Inv),
            }));
            EastM = eastM; NorthM = northM;
        }
    }
}
