// ORE - Other Route Editor
// File: OreStartLocation.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-15 19:58 UTC  Created. Start position for the viewport, read from the first node of a path
//                         (.pat) with Open Rails' PathFile, or "route default" (the .trk RouteStart).
//   2026-12-15 23:17 UTC  Renamed: ORE = Other Route Editor.
//   2026-12-16 22:40 UTC  HasPitch / PitchDeg (saved locations restore the view pitch too).

//   2026-12-20 14:07 UTC  User: last camera place saved per route (ORE-route.ini [LastCamera]); SaveLastCamera / LastCamera.
using System;
using Orts.Formats.Msts;

namespace ORE
{
    /// <summary>
    /// Where the editor camera starts. When <see cref="HasStart"/> is false the viewport uses the
    /// route's default start from the .trk file (RouteStart).
    /// </summary>
    public sealed class OreStartLocation
    {
        /// <summary>False = use the .trk default start.</summary>
        public bool HasStart;
        public int TileX;
        public int TileZ;
        /// <summary>Metres within the tile (MSTS local coordinates, -1024..1024).</summary>
        public float X;
        public float Y;
        public float Z;
        /// <summary>True when <see cref="HeadingDeg"/> is known.</summary>
        public bool HasHeading;
        /// <summary>Compass heading along the path from its first node: 0 = north (+Z), 90 = east (+X).</summary>
        public float HeadingDeg;
        /// <summary>True when <see cref="PitchDeg"/> is known (saved locations).</summary>
        public bool HasPitch;
        /// <summary>View pitch: positive = looking up, negative = looking down.</summary>
        public float PitchDeg;
        /// <summary>What the start is, for display and the log.</summary>
        public string Description = "Route default start (.trk)";

        /// <summary>The route's default start from its .trk file.</summary>
        public static OreStartLocation RouteDefault() => new OreStartLocation();

        static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;

        /// <summary>Remember the camera's place for the route (ORE-route.ini [LastCamera]: tileX tileZ x y z heading pitch).</summary>
        public static void SaveLastCamera(string routePath, OreStartLocation place)
        {
            if (string.IsNullOrEmpty(routePath) || place == null || !place.HasStart) return;
            try
            {
                var line = string.Format(Inv, "{0} {1} {2:0.###} {3:0.###} {4:0.###} {5:0.##} {6:0.##}",
                    place.TileX, place.TileZ, place.X, place.Y, place.Z, place.HasHeading ? place.HeadingDeg : 0f, place.HasPitch ? place.PitchDeg : 0f);
                ORE.Formats.RoutePreferences.Update(routePath, prefs => prefs.Set(ORE.Formats.RoutePreferences.LastCameraSection, new[] { line }));
            }
            catch (Exception error)
            {
                System.Diagnostics.Trace.TraceWarning("ORE: last camera place not saved: {0}", error.Message);
            }
        }

        /// <summary>The camera's place when the editor last closed on this route, or null.</summary>
        public static OreStartLocation LastCamera(string routePath)
        {
            try
            {
                if (!ORE.Formats.RoutePreferences.Exists(routePath)) return null;
                var lines = ORE.Formats.RoutePreferences.Read(routePath).Get(ORE.Formats.RoutePreferences.LastCameraSection);
                var parts = lines.Count > 0 ? lines[0].Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries) : new string[0];
                if (parts.Length < 5) return null;
                var place = new OreStartLocation
                {
                    HasStart = true,
                    TileX = int.Parse(parts[0], Inv),
                    TileZ = int.Parse(parts[1], Inv),
                    X = float.Parse(parts[2], Inv),
                    Y = float.Parse(parts[3], Inv),
                    Z = float.Parse(parts[4], Inv),
                    Description = "Last camera position",
                };
                if (parts.Length >= 6) { place.HasHeading = true; place.HeadingDeg = float.Parse(parts[5], Inv); }
                if (parts.Length >= 7) { place.HasPitch = true; place.PitchDeg = float.Parse(parts[6], Inv); }
                return place;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Start at the first node of a path, heading towards the next main node.
        /// Returns the route default when the path cannot be read or has no nodes.
        /// </summary>
        public static OreStartLocation FromPath(string patFilePath, string startName)
        {
            try
            {
                var pat = new PathFile(patFilePath);
                if (pat.TrPathNodes.Count == 0 || pat.TrackPDPs.Count == 0)
                    return RouteDefault();

                var first = pat.TrPathNodes[0];
                if (first.fromPDP >= pat.TrackPDPs.Count)
                    return RouteDefault();
                var pdp = pat.TrackPDPs[(int)first.fromPDP];

                var start = new OreStartLocation
                {
                    HasStart = true,
                    TileX = pdp.TileX,
                    TileZ = pdp.TileZ,
                    X = pdp.X,
                    Y = pdp.Y,
                    Z = pdp.Z,
                    Description = "Path start: " + startName + " (" + System.IO.Path.GetFileName(patFilePath) + ")",
                };

                // Heading: towards the next main node of the path.
                if (first.HasNextMainNode && first.nextMainNode < pat.TrPathNodes.Count)
                {
                    var nextNode = pat.TrPathNodes[(int)first.nextMainNode];
                    if (nextNode.fromPDP < pat.TrackPDPs.Count)
                    {
                        var next = pat.TrackPDPs[(int)nextNode.fromPDP];
                        var dx = (next.TileX - pdp.TileX) * 2048f + (next.X - pdp.X);
                        var dz = (next.TileZ - pdp.TileZ) * 2048f + (next.Z - pdp.Z);
                        if (Math.Abs(dx) > 0.01f || Math.Abs(dz) > 0.01f)
                        {
                            var heading = (float)(Math.Atan2(dx, dz) * 180.0 / Math.PI);
                            start.HeadingDeg = heading < 0 ? heading + 360f : heading;
                            start.HasHeading = true;
                        }
                    }
                }
                return start;
            }
            catch (Exception)
            {
                return RouteDefault();
            }
        }

        public override string ToString()
        {
            if (!HasStart)
                return Description;
            return Description + $"  tile {TileX}, {TileZ}  x {X:0.0} z {Z:0.0}" + (HasHeading ? $"  heading {HeadingDeg:0}°" : "");
        }
    }
}
