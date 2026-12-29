// ORE - Other Route Editor
// File: Geo/OldDatum.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-29 14:26 UTC  Created (user: USGS historical topo maps). The polyconic projection most of the old sheets are drawn in, the
//                         Clarke 1866 ellipsoid, and the shift between today's latitude / longitude and that of the old surveys
//                         (three offsets of the earth's centre, published by the US mapping agencies; good to some 5 to 10 m).

using System;
using System.Collections.Generic;
using System.Globalization;

namespace ORE.Geo
{
    /// <summary>American polyconic projection (Snyder, USGS paper 1395, equations 18-12 to 18-22).</summary>
    public sealed class Polyconic : Projection
    {
        const double D2R = Math.PI / 180, R2D = 180 / Math.PI;
        readonly Ellipsoid ell;
        readonly double lon0, m0, fe, fn, c0, c2, c4, c6;

        public Polyconic(Ellipsoid ell, double lat0Deg, double lon0Deg, double feMetres, double fnMetres)
        {
            this.ell = ell; lon0 = lon0Deg * D2R; fe = feMetres; fn = fnMetres;
            double e2 = ell.E2, e4 = e2 * e2, e6 = e4 * e2;
            c0 = 1 - e2 / 4 - 3 * e4 / 64 - 5 * e6 / 256; c2 = 3 * e2 / 8 + 3 * e4 / 32 + 45 * e6 / 1024; c4 = 15 * e4 / 256 + 45 * e6 / 1024; c6 = 35 * e6 / 3072;
            m0 = Meridian(lat0Deg * D2R);
        }

        /// <summary>Length of the meridian from the equator.</summary>
        double Meridian(double lat) => ell.A * (c0 * lat - c2 * Math.Sin(2 * lat) + c4 * Math.Sin(4 * lat) - c6 * Math.Sin(6 * lat));

        public override void Forward(double latDeg, double lonDeg, out double e, out double n)
        {
            double lat = latDeg * D2R, dl = lonDeg * D2R - lon0, sin = Math.Sin(lat);
            if (Math.Abs(sin) < 1e-12) { e = fe + ell.A * dl; n = fn - m0; return; }
            double radius = ell.A / Math.Sqrt(1 - ell.E2 * sin * sin) * Math.Cos(lat) / sin, turn = dl * sin;
            e = fe + radius * Math.Sin(turn);
            n = fn + Meridian(lat) - m0 + radius * (1 - Math.Cos(turn));
        }

        /// <summary>Newton steps on the forward formulas.</summary>
        public override LatLon Inverse(double e, double n)
        {
            double lat = (n - fn + m0) / (ell.A * c0) * R2D, lon = lon0 * R2D + (e - fe) / (ell.A * Math.Cos(lat * D2R)) * R2D;
            for (var turn = 0; turn < 12; turn++)
            {
                Forward(lat, lon, out var e0, out var n0);
                double de = e - e0, dn = n - n0;
                if (Math.Abs(de) + Math.Abs(dn) < 1e-5) break;
                const double h = 1e-5;
                Forward(lat + h, lon, out var eLat, out var nLat); Forward(lat, lon + h, out var eLon, out var nLon);
                double a = (eLat - e0) / h, b = (eLon - e0) / h, c = (nLat - n0) / h, d = (nLon - n0) / h, det = a * d - b * c;
                lat += (de * d - b * dn) / det; lon += (a * dn - de * c) / det;
            }
            return new LatLon(lat, lon);
        }

        public override string Describe() => string.Format(CultureInfo.InvariantCulture, "polyconic (lon0 {0:0.######})", lon0 * R2D);
    }

    /// <summary>Latitude / longitude of an older survey.</summary>
    public sealed class OldDatum
    {
        public static readonly Ellipsoid Clarke1866 = new Ellipsoid("Clarke 1866", 6378206.4, 294.9786982139006);
        public readonly string Name;
        public readonly Ellipsoid Ellipsoid;
        /// <summary>Added to the old survey's place seen from the earth's centre to get today's, in metres.</summary>
        readonly double dx, dy, dz;

        OldDatum(string name, Ellipsoid ellipsoid, double dx, double dy, double dz) { Name = name; Ellipsoid = ellipsoid; this.dx = dx; this.dy = dy; this.dz = dz; }

        static readonly OldDatum Nad27 = new OldDatum("NAD27", Clarke1866, -8, 160, 176), Nad27Alaska = new OldDatum("NAD27, Alaska", Clarke1866, -5, 135, 172),
            PuertoRico = new OldDatum("Puerto Rico", Clarke1866, 11, 72, -101), Hawaii = new OldDatum("Old Hawaiian", Clarke1866, 61, -285, -181),
            Guam = new OldDatum("Guam 1963", Clarke1866, -100, -248, 259), Samoa = new OldDatum("American Samoa 1962", Clarke1866, -115, 118, 426),
            Today = new OldDatum("NAD83", Ellipsoid.Grs80, 0, 0, 0);

        /// <summary>By the number a GeoTIFF names (GeographicTypeGeoKey) and the longitude; null when ORE does not know it.</summary>
        public static OldDatum Of(int epsg, double lonDeg)
        {
            switch (epsg)
            {
                case 4267: return lonDeg < -129 || lonDeg > 0 ? Nad27Alaska : Nad27;
                case 4139: return PuertoRico;
                case 4135: return Hawaii;
                case 4675: return Guam;
                case 4169: return Samoa;
                case 4269: case 4326: return Today;
                default: return null;
            }
        }

        /// <summary>The old survey's latitude / longitude of a place given in today's.</summary>
        public LatLon FromToday(LatLon p)
        {
            if (dx == 0 && dy == 0 && dz == 0) return p;
            Centred(Ellipsoid.Wgs84, p, out var x, out var y, out var z);
            return Around(Ellipsoid, x - dx, y - dy, z - dz);
        }

        public LatLon ToToday(LatLon p)
        {
            if (dx == 0 && dy == 0 && dz == 0) return p;
            Centred(Ellipsoid, p, out var x, out var y, out var z);
            return Around(Ellipsoid.Wgs84, x + dx, y + dy, z + dz);
        }

        static void Centred(Ellipsoid ell, LatLon p, out double x, out double y, out double z)
        {
            double lat = p.Lat * Math.PI / 180, lon = p.Lon * Math.PI / 180, sin = Math.Sin(lat), radius = ell.A / Math.Sqrt(1 - ell.E2 * sin * sin);
            x = radius * Math.Cos(lat) * Math.Cos(lon); y = radius * Math.Cos(lat) * Math.Sin(lon); z = radius * (1 - ell.E2) * sin;
        }

        static LatLon Around(Ellipsoid ell, double x, double y, double z)
        {
            double flat = Math.Sqrt(x * x + y * y), lat = Math.Atan2(z, flat * (1 - ell.E2));
            for (var turn = 0; turn < 6; turn++)
            {
                double sin = Math.Sin(lat), radius = ell.A / Math.Sqrt(1 - ell.E2 * sin * sin);
                lat = Math.Atan2(z + ell.E2 * radius * sin, flat);
            }
            return new LatLon(lat * 180 / Math.PI, Math.Atan2(y, x) * 180 / Math.PI);
        }
    }
}
