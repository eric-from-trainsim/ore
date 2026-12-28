// ORE - Other Route Editor
// File: Geo/GeoConvert.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-21 17:00 UTC  Created (P7 height import, build step 1). Geo conversion without a PROJ install:
//                         MstsGeo = MSTS tile grid (interrupted Goode homolosine) to and from latitude / longitude, a
//                         double-precision port of ORTS WorldLatLon (which truncates the in-tile position to whole
//                         metres) plus the forward projection; Projection classes for latitude / longitude, Web Mercator,
//                         transverse Mercator (UTM and State Plane, Krueger series, mm accuracy), Lambert conformal conic
//                         (1SP and 2SP) and Albers equal area; Crs = projection + linear unit (metre, US survey foot, foot)
//                         + vertical unit, built from an EPSG code (table below), GeoTIFF GeoKeys or WKT1 / WKT2 text
//                         (LAS 1.4). NAD27 and other non-WGS84/NAD83 datums are refused with a message (NAD83 is taken
//                         as WGS84; the 1-2 m difference is below the height sample spacing).
//   2026-12-23 11:59 UTC  The grid's origin follows the route's setting (GridOrigin).
//   2026-12-23 22:16 UTC  Canada Atlas Lambert (EPSG 3978 / 3979) and NAD83(CSRS) latitude / longitude: Canada's own HRDEM files.
//   2026-12-27 18:53 UTC  AdjustLon no longer loops forever for a place far off the map (the plan view locked up with the pointer over it as it
//                         opened); OnMap() tells such places apart.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace ORE.Geo
{
    /// <summary>Latitude / longitude in degrees.</summary>
    public struct LatLon
    {
        public double Lat, Lon;
        public LatLon(double lat, double lon) { Lat = lat; Lon = lon; }
        public override string ToString() => string.Format(CultureInfo.InvariantCulture, "{0:0.000000} {1:0.000000}", Lat, Lon);
    }

    /// <summary>The MSTS world grid: 2048 m tiles on the interrupted Goode homolosine projection (sphere R 6370997 m).
    /// World X runs east, world Z north; tile (x, z) has its centre at world (x * 2048, z * 2048).</summary>
    public static class MstsGeo
    {
        const double R = 6370997.0;
        const double UlX = -20013965.0;   // -180 deg in Goode
        const double UlY = 8674008.0;     // +90 deg in Goode
        const double TileSize = 2048.0;
        const double Eps = 1e-10;
        static readonly double[] LonCenter = { -1.74532925199, -1.74532925199, 0.523598775598, 0.523598775598, -2.79252680319, -1.0471975512,
                                               -2.79252680319, -1.0471975512, 0.349065850399, 2.44346095279, 0.349065850399, 2.44346095279 };
        static double FEast(int region) => R * LonCenter[region];

        /// <summary>Goode coordinates of a world position (tile and offset from the tile centre, X east, Z north).</summary>
        public static void ToGoode(int tileX, int tileZ, double x, double z, out double gx, out double gy)
        {
            gx = UlX + (tileX + 16384.0) * TileSize + x - GridOrigin.East;
            gy = UlY - (16384.0 - tileZ) * TileSize + z - GridOrigin.North;
        }

        public static LatLon ToLatLon(int tileX, int tileZ, double x, double z)
        {
            ToGoode(tileX, tileZ, x, z, out double gx, out double gy);
            return GoodeInverse(gx, gy);
        }

        /// <summary>World position (absolute metres, X east, Z north, tile centres at multiples of 2048).</summary>
        public static LatLon WorldToLatLon(double worldX, double worldZ)
        {
            int tx = (int)Math.Floor((worldX + 1024) / 2048), tz = (int)Math.Floor((worldZ + 1024) / 2048);
            return ToLatLon(tx, tz, worldX - tx * 2048.0, worldZ - tz * 2048.0);
        }

        public static void LatLonToWorld(LatLon p, out double worldX, out double worldZ)
        {
            GoodeForward(p.Lat * Math.PI / 180, p.Lon * Math.PI / 180, out double gx, out double gy);
            worldX = gx - UlX - 16384.0 * TileSize + GridOrigin.East;
            worldZ = gy - UlY + 16384.0 * TileSize + GridOrigin.North;
        }

        /// <summary>False for a place outside the world map (its latitude and longitude mean nothing).</summary>
        public static bool OnMap(int tileX, int tileZ, double x, double z)
        {
            LatLonToWorld(ToLatLon(tileX, tileZ, x, z), out double east, out double north);
            return Math.Abs(east - (tileX * TileSize + x)) < 1 && Math.Abs(north - (tileZ * TileSize + z)) < 1;
        }

        static int Region(double gx, double gy)
        {
            if (gy >= R * 0.710987989993) return gx <= R * -0.698131700798 ? 0 : 2;
            if (gy >= 0) return gx <= R * -0.698131700798 ? 1 : 3;
            if (gy >= R * -0.710987989993)
            {
                if (gx <= R * -1.74532925199) return 4;
                if (gx <= R * -0.349065850399) return 5;
                if (gx <= R * 1.3962634016) return 8;
                return 9;
            }
            if (gx <= R * -1.74532925199) return 6;
            if (gx <= R * -0.349065850399) return 7;
            if (gx <= R * 1.3962634016) return 10;
            return 11;
        }

        static bool Sinusoidal(int region) => region == 1 || region == 3 || region == 4 || region == 5 || region == 8 || region == 9;

        public static LatLon GoodeInverse(double gx, double gy)
        {
            int region = Region(gx, gy);
            double x = gx - FEast(region), lat, lon;
            if (Sinusoidal(region))
            {
                lat = gy / R;
                lon = Math.Abs(Math.Abs(lat) - Math.PI / 2) > Eps ? LonCenter[region] + x / (R * Math.Cos(lat)) : LonCenter[region];
            }
            else
            {
                double arg = (gy + 0.0528035274542 * R * Math.Sign(gy)) / (1.4142135623731 * R);
                double theta = Math.Asin(Math.Max(-1, Math.Min(1, arg)));
                lon = LonCenter[region] + x / (0.900316316158 * R * Math.Cos(theta));
                lat = Math.Asin(Math.Max(-1, Math.Min(1, (2 * theta + Math.Sin(2 * theta)) / Math.PI)));
            }
            return new LatLon(lat * 180 / Math.PI, AdjustLon(lon) * 180 / Math.PI);
        }

        /// <summary>Forward Goode projection (radians in), the inverse of GoodeInverse.</summary>
        public static void GoodeForward(double lat, double lon, out double gx, out double gy)
        {
            int region;
            if (lat >= 0.710987989993) region = lon <= -0.698131700798 ? 0 : 2;
            else if (lat >= 0) region = lon <= -0.698131700798 ? 1 : 3;
            else if (lat >= -0.710987989993)
                region = lon <= -1.74532925199 ? 4 : lon <= -0.349065850399 ? 5 : lon <= 1.3962634016 ? 8 : 9;
            else
                region = lon <= -1.74532925199 ? 6 : lon <= -0.349065850399 ? 7 : lon <= 1.3962634016 ? 10 : 11;
            double dlon = AdjustLon(lon - LonCenter[region]);
            if (Sinusoidal(region))
            {
                gx = FEast(region) + R * dlon * Math.Cos(lat);
                gy = R * lat;
                return;
            }
            // Mollweide: solve 2t + sin 2t = pi sin(lat).
            double theta = lat, c = Math.PI * Math.Sin(lat);
            for (int i = 0; i < 50; i++)
            {
                double d = -(theta + Math.Sin(theta) - c) / (1 + Math.Cos(theta));
                theta += d;
                if (Math.Abs(d) < 1e-14) break;
            }
            theta /= 2;
            if (Math.PI / 2 - Math.Abs(lat) < Eps) dlon = 0;
            gx = FEast(region) + 0.900316316158 * R * dlon * Math.Cos(theta);
            gy = R * (1.4142135623731 * Math.Sin(theta) - 0.0528035274542 * Math.Sign(lat));
        }

        static double AdjustLon(double x)
        {
            // In one step: taking 2 pi off a very large number again and again never changes it.
            return Math.Abs(x) <= Math.PI ? x : Math.IEEERemainder(x, 2 * Math.PI);
        }
    }

    public sealed class Ellipsoid
    {
        public readonly double A, F, E2, E;
        public readonly string Name;
        public Ellipsoid(string name, double a, double invF) { Name = name; A = a; F = invF == 0 ? 0 : 1 / invF; E2 = F * (2 - F); E = Math.Sqrt(E2); }
        public static readonly Ellipsoid Wgs84 = new Ellipsoid("WGS 84", 6378137, 298.257223563);
        public static readonly Ellipsoid Grs80 = new Ellipsoid("GRS 1980", 6378137, 298.257222101);
    }

    /// <summary>A map projection working in metres.</summary>
    public abstract class Projection
    {
        public abstract void Forward(double latDeg, double lonDeg, out double e, out double n);
        public abstract LatLon Inverse(double e, double n);
        public abstract string Describe();
        protected const double D2R = Math.PI / 180, R2D = 180 / Math.PI;
    }

    public sealed class Geographic : Projection
    {
        public override void Forward(double latDeg, double lonDeg, out double e, out double n) { e = lonDeg; n = latDeg; }
        public override LatLon Inverse(double e, double n) => new LatLon(n, e);
        public override string Describe() => "latitude / longitude";
    }

    public sealed class WebMercator : Projection
    {
        const double A = 6378137.0;
        public override void Forward(double latDeg, double lonDeg, out double e, out double n)
        {
            e = A * lonDeg * D2R;
            n = A * Math.Log(Math.Tan(Math.PI / 4 + latDeg * D2R / 2));
        }
        public override LatLon Inverse(double e, double n) => new LatLon((2 * Math.Atan(Math.Exp(n / A)) - Math.PI / 2) * R2D, e / A * R2D);
        public override string Describe() => "Web Mercator";
    }

    /// <summary>Transverse Mercator on the ellipsoid, Krueger n-series to 4th order (better than a millimetre within a UTM zone).</summary>
    public sealed class TransverseMercator : Projection
    {
        readonly double lat0, lon0, k0, fe, fn, a2, xi0, n;
        readonly double[] alpha, beta, delta;
        readonly Ellipsoid ell;
        public TransverseMercator(Ellipsoid ell, double lat0Deg, double lon0Deg, double k0, double feMetres, double fnMetres)
        {
            this.ell = ell; lat0 = lat0Deg * D2R; lon0 = lon0Deg * D2R; this.k0 = k0; fe = feMetres; fn = fnMetres;
            n = ell.F / (2 - ell.F);
            double n2 = n * n, n3 = n2 * n, n4 = n3 * n;
            a2 = ell.A / (1 + n) * (1 + n2 / 4 + n4 / 64);
            alpha = new[] { 0, n / 2 - 2 * n2 / 3 + 5 * n3 / 16 + 41 * n4 / 180, 13 * n2 / 48 - 3 * n3 / 5 + 557 * n4 / 1440, 61 * n3 / 240 - 103 * n4 / 140, 49561 * n4 / 161280 };
            beta = new[] { 0, n / 2 - 2 * n2 / 3 + 37 * n3 / 96 - n4 / 360, n2 / 48 + n3 / 15 - 437 * n4 / 1440, 17 * n3 / 480 - 37 * n4 / 840, 4397 * n4 / 161280 };
            delta = new[] { 0, 2 * n - 2 * n2 / 3 - 2 * n3 + 116 * n4 / 45, 7 * n2 / 3 - 8 * n3 / 5 - 227 * n4 / 45, 56 * n3 / 15 - 136 * n4 / 35, 4279 * n4 / 630 };
            xi0 = Xi(lat0, 0, out _);
        }
        public static TransverseMercator Utm(Ellipsoid ell, int zone, bool south) => new TransverseMercator(ell, 0, zone * 6 - 183, 0.9996, 500000, south ? 10000000 : 0);

        double Xi(double phi, double dl, out double eta)
        {
            double c = 2 * Math.Sqrt(n) / (1 + n);
            double sp = Math.Sin(phi);
            double t = Math.Sinh(Atanh(sp) - c * Atanh(c * sp));
            double xiP = Math.Atan2(t, Math.Cos(dl));
            double etaP = Atanh(Math.Sin(dl) / Math.Sqrt(1 + t * t));
            double xi = xiP; eta = etaP;
            for (int j = 1; j <= 4; j++)
            {
                xi += alpha[j] * Math.Sin(2 * j * xiP) * Math.Cosh(2 * j * etaP);
                eta += alpha[j] * Math.Cos(2 * j * xiP) * Math.Sinh(2 * j * etaP);
            }
            return xi;
        }
        static double Atanh(double x) => 0.5 * Math.Log((1 + x) / (1 - x));

        public override void Forward(double latDeg, double lonDeg, out double e, out double nn)
        {
            double xi = Xi(latDeg * D2R, lonDeg * D2R - lon0, out double eta);
            e = fe + k0 * a2 * eta;
            nn = fn + k0 * a2 * (xi - xi0);
        }
        public override LatLon Inverse(double e, double nn)
        {
            double xi = (nn - fn) / (k0 * a2) + xi0, eta = (e - fe) / (k0 * a2);
            double xiP = xi, etaP = eta;
            for (int j = 1; j <= 4; j++)
            {
                xiP -= beta[j] * Math.Sin(2 * j * xi) * Math.Cosh(2 * j * eta);
                etaP -= beta[j] * Math.Cos(2 * j * xi) * Math.Sinh(2 * j * eta);
            }
            double chi = Math.Asin(Math.Sin(xiP) / Math.Cosh(etaP));
            double phi = chi;
            for (int j = 1; j <= 4; j++) phi += delta[j] * Math.Sin(2 * j * chi);
            double lam = lon0 + Math.Atan2(Math.Sinh(etaP), Math.Cos(xiP));
            return new LatLon(phi * R2D, lam * R2D);
        }
        public override string Describe() => string.Format(CultureInfo.InvariantCulture, "transverse Mercator (lon0 {0:0.######}, lat0 {1:0.######}, k {2:0.#########})", lon0 * R2D, lat0 * R2D, k0);
    }

    /// <summary>Lambert conformal conic on the ellipsoid (Snyder), one or two standard parallels.</summary>
    public sealed class LambertConic : Projection
    {
        readonly Ellipsoid ell;
        readonly double lon0, fe, fn, nn, bigF, rho0, k0;
        public LambertConic(Ellipsoid ell, double lat1Deg, double lat2Deg, double latOriginDeg, double lon0Deg, double feMetres, double fnMetres, double k0 = 1)
        {
            this.ell = ell; lon0 = lon0Deg * D2R; fe = feMetres; fn = fnMetres; this.k0 = k0;
            double p1 = lat1Deg * D2R, p2 = lat2Deg * D2R, p0 = latOriginDeg * D2R;
            double m1 = M(p1), m2 = M(p2), t1 = T(p1), t2 = T(p2), t0 = T(p0);
            nn = Math.Abs(p1 - p2) < 1e-12 ? Math.Sin(p1) : (Math.Log(m1) - Math.Log(m2)) / (Math.Log(t1) - Math.Log(t2));
            bigF = m1 / (nn * Math.Pow(t1, nn));
            rho0 = ell.A * bigF * k0 * Math.Pow(t0, nn);
        }
        /// <summary>One standard parallel (EPSG 9801): the origin latitude is the standard parallel, scale k0 there.</summary>
        public static LambertConic OneParallel(Ellipsoid ell, double lat0Deg, double lon0Deg, double k0, double fe, double fn) => new LambertConic(ell, lat0Deg, lat0Deg, lat0Deg, lon0Deg, fe, fn, k0);

        double M(double p) => Math.Cos(p) / Math.Sqrt(1 - ell.E2 * Math.Sin(p) * Math.Sin(p));
        double T(double p) { double s = ell.E * Math.Sin(p); return Math.Tan(Math.PI / 4 - p / 2) / Math.Pow((1 - s) / (1 + s), ell.E / 2); }

        public override void Forward(double latDeg, double lonDeg, out double e, out double n)
        {
            double rho = ell.A * bigF * k0 * Math.Pow(T(latDeg * D2R), nn);
            double th = nn * (lonDeg * D2R - lon0);
            e = fe + rho * Math.Sin(th);
            n = fn + rho0 - rho * Math.Cos(th);
        }
        public override LatLon Inverse(double e, double n)
        {
            double x = e - fe, y = rho0 - (n - fn);
            double rho = Math.Sign(nn) * Math.Sqrt(x * x + y * y);
            double t = Math.Pow(rho / (ell.A * bigF * k0), 1 / nn);
            double th = nn < 0 ? Math.Atan2(-x, -y) : Math.Atan2(x, y);
            double phi = Math.PI / 2 - 2 * Math.Atan(t);
            for (int i = 0; i < 30; i++)
            {
                double s = ell.E * Math.Sin(phi);
                double np = Math.PI / 2 - 2 * Math.Atan(t * Math.Pow((1 - s) / (1 + s), ell.E / 2));
                if (Math.Abs(np - phi) < 1e-13) { phi = np; break; }
                phi = np;
            }
            return new LatLon(phi * R2D, (th / nn + lon0) * R2D);
        }
        public override string Describe() => string.Format(CultureInfo.InvariantCulture, "Lambert conformal conic (lon0 {0:0.######})", lon0 * R2D);
    }

    /// <summary>Albers equal-area conic on the ellipsoid (Snyder).</summary>
    public sealed class AlbersConic : Projection
    {
        readonly Ellipsoid ell;
        readonly double lon0, fe, fn, nn, c, rho0;
        public AlbersConic(Ellipsoid ell, double lat1Deg, double lat2Deg, double lat0Deg, double lon0Deg, double feMetres, double fnMetres)
        {
            this.ell = ell; lon0 = lon0Deg * D2R; fe = feMetres; fn = fnMetres;
            double p1 = lat1Deg * D2R, p2 = lat2Deg * D2R, p0 = lat0Deg * D2R;
            double m1 = M(p1), m2 = M(p2), q1 = Q(p1), q2 = Q(p2), q0 = Q(p0);
            nn = Math.Abs(p1 - p2) < 1e-12 ? Math.Sin(p1) : (m1 * m1 - m2 * m2) / (q2 - q1);
            c = m1 * m1 + nn * q1;
            rho0 = ell.A * Math.Sqrt(c - nn * q0) / nn;
        }
        double M(double p) => Math.Cos(p) / Math.Sqrt(1 - ell.E2 * Math.Sin(p) * Math.Sin(p));
        double Q(double p)
        {
            double s = Math.Sin(p), e = ell.E;
            return (1 - ell.E2) * (s / (1 - ell.E2 * s * s) - 1 / (2 * e) * Math.Log((1 - e * s) / (1 + e * s)));
        }
        public override void Forward(double latDeg, double lonDeg, out double e, out double n)
        {
            double rho = ell.A * Math.Sqrt(c - nn * Q(latDeg * D2R)) / nn;
            double th = nn * (lonDeg * D2R - lon0);
            e = fe + rho * Math.Sin(th);
            n = fn + rho0 - rho * Math.Cos(th);
        }
        public override LatLon Inverse(double e, double n)
        {
            double x = e - fe, y = rho0 - (n - fn);
            double rho = Math.Sqrt(x * x + y * y);
            double q = (c - rho * rho * nn * nn / (ell.A * ell.A)) / nn;
            double th = Math.Atan2(x, y);
            double phi = Math.Asin(Math.Max(-1, Math.Min(1, q / 2)));
            double ee = ell.E;
            for (int i = 0; i < 30; i++)
            {
                double s = Math.Sin(phi), one = 1 - ell.E2 * s * s;
                double d = one * one / (2 * Math.Cos(phi)) * (q / (1 - ell.E2) - s / one + 1 / (2 * ee) * Math.Log((1 - ee * s) / (1 + ee * s)));
                phi += d;
                if (Math.Abs(d) < 1e-13) break;
            }
            return new LatLon(phi * R2D, (lon0 + th / nn) * R2D);
        }
        public override string Describe() => string.Format(CultureInfo.InvariantCulture, "Albers equal area (lon0 {0:0.######})", lon0 * R2D);
    }

    /// <summary>A coordinate reference system: projection plus the linear units of its coordinates and heights.</summary>
    public sealed class Crs
    {
        public const double UsFoot = 1200.0 / 3937.0, Foot = 0.3048;
        public Projection Projection;
        /// <summary>Metres per coordinate unit (1, US survey foot, foot). Unused for latitude / longitude.</summary>
        public double Unit = 1;
        /// <summary>Metres per height unit; NaN when the source does not say (the caller then uses Unit or metres).</summary>
        public double VerticalUnit = double.NaN;
        public int Epsg;
        public string Name = "";
        public bool IsGeographic => Projection is Geographic;

        public void Forward(LatLon p, out double x, out double y)
        {
            Projection.Forward(p.Lat, p.Lon, out x, out y);
            if (!IsGeographic) { x /= Unit; y /= Unit; }
        }
        public LatLon Inverse(double x, double y) => IsGeographic ? Projection.Inverse(x, y) : Projection.Inverse(x * Unit, y * Unit);

        /// <summary>Metres per height unit: the vertical unit when given, else the horizontal unit of a projected system, else metres.</summary>
        public double HeightUnit => !double.IsNaN(VerticalUnit) ? VerticalUnit : IsGeographic ? 1 : Unit;

        public string Describe()
        {
            string u = IsGeographic ? "" : Math.Abs(Unit - 1) < 1e-9 ? ", metres" : Math.Abs(Unit - UsFoot) < 1e-9 ? ", US survey feet" : Math.Abs(Unit - Foot) < 1e-9 ? ", feet" : $", unit {Unit} m";
            return (Epsg != 0 ? "EPSG " + Epsg + " " : "") + (Name.Length > 0 ? Name + ": " : "") + Projection.Describe() + u;
        }

        // ------------------------------------------------------------------ EPSG table

        /// <summary>CRS for an EPSG code, or null with the reason when ORE does not know it.</summary>
        public static Crs FromEpsg(int code, out string error)
        {
            error = null;
            Crs Make(Projection p, double unit, string name) => new Crs { Projection = p, Unit = unit, Epsg = code, Name = name };
            var g = Ellipsoid.Grs80; var w = Ellipsoid.Wgs84;
            switch (code)
            {
                case 4326: return Make(new Geographic(), 1, "WGS 84");
                case 4269: case 4759: case 6318: case 4152: case 4617: return Make(new Geographic(), 1, "NAD83");
                case 3857: case 900913: case 3785: case 102100: return Make(new WebMercator(), 1, "Web Mercator");
                case 4267: case 4608: case 4609: error = "NAD27 is not supported (datum shift needed)"; return null;
            }
            if (code >= 32601 && code <= 32660) return Make(TransverseMercator.Utm(w, code - 32600, false), 1, "WGS 84 / UTM zone " + (code - 32600) + "N");
            if (code >= 32701 && code <= 32760) return Make(TransverseMercator.Utm(w, code - 32700, true), 1, "WGS 84 / UTM zone " + (code - 32700) + "S");
            if (code >= 26901 && code <= 26923) return Make(TransverseMercator.Utm(g, code - 26900, false), 1, "NAD83 / UTM zone " + (code - 26900) + "N");
            if (code >= 6330 && code <= 6348) return Make(TransverseMercator.Utm(g, code - 6329, false), 1, "NAD83(2011) / UTM zone " + (code - 6329) + "N");
            if (code >= 3708 && code <= 3726) return Make(TransverseMercator.Utm(g, code - 3707, false), 1, "NAD83(NSRS2007) / UTM zone " + (code - 3707) + "N");
            if (code >= 3740 && code <= 3751) return Make(TransverseMercator.Utm(g, code - 3730, false), 1, "NAD83(HARN) / UTM zone " + (code - 3730) + "N");
            if (code >= 26701 && code <= 26799) { error = "NAD27 is not supported (datum shift needed)"; return null; }

            // State Plane: New Mexico and Utah (the user's routes); other zones come in through GeoKeys / WKT parameters.
            TransverseMercator NmE() => new TransverseMercator(g, 31, -104.333333333333, 0.999909091, 165000, 0);
            TransverseMercator NmC() => new TransverseMercator(g, 31, -106.25, 0.9999, 500000, 0);
            TransverseMercator NmW() => new TransverseMercator(g, 31, -107.833333333333, 0.999916667, 830000, 0);
            LambertConic UtN() => new LambertConic(g, 41.7833333333333, 40.7166666666667, 40.3333333333333, -111.5, 500000, 1000000);
            LambertConic UtC() => new LambertConic(g, 40.65, 39.0166666666667, 38.3333333333333, -111.5, 500000, 2000000);
            LambertConic UtS() => new LambertConic(g, 38.35, 37.2166666666667, 36.6666666666667, -111.5, 500000, 3000000);
            switch (code)
            {
                case 32112: case 6530: case 3619: return Make(NmE(), 1, "New Mexico East");
                case 32113: case 6528: case 3617: return Make(NmC(), 1, "New Mexico Central");
                case 32114: case 6532: case 3621: return Make(NmW(), 1, "New Mexico West");
                case 2257: case 6531: case 3620: return Make(NmE(), UsFoot, "New Mexico East (ftUS)");
                case 2258: case 6529: case 3618: return Make(NmC(), UsFoot, "New Mexico Central (ftUS)");
                case 2259: case 6533: case 3622: return Make(NmW(), UsFoot, "New Mexico West (ftUS)");
                case 32142: case 6620: return Make(UtN(), 1, "Utah North");
                case 32143: case 6619: return Make(UtC(), 1, "Utah Central");
                case 32144: case 6621: return Make(UtS(), 1, "Utah South");
                case 3560: case 6626: return Make(UtN(), UsFoot, "Utah North (ftUS)");
                case 3566: case 6625: return Make(UtC(), UsFoot, "Utah Central (ftUS)");
                case 3567: case 6627: return Make(UtS(), UsFoot, "Utah South (ftUS)");
                case 2921: return Make(UtN(), Foot, "Utah North (ft)");
                case 2922: return Make(UtC(), Foot, "Utah Central (ft)");
                case 2923: return Make(UtS(), Foot, "Utah South (ft)");
                case 3978: case 3979: return Make(new LambertConic(g, 49, 77, 49, -95, 0, 0), 1, "Canada Atlas Lambert");
                case 5070: case 6350: return Make(new AlbersConic(g, 29.5, 45.5, 23, -96, 0, 0), 1, "Conus Albers");
            }
            error = "EPSG " + code + " is not a coordinate system ORE knows";
            return null;
        }

        static double UnitFromEpsg(int code)
        {
            switch (code) { case 9001: return 1; case 9002: return Foot; case 9003: return UsFoot; case 9036: return 1000; default: return double.NaN; }
        }

        // ------------------------------------------------------------------ GeoTIFF GeoKeys

        /// <summary>CRS from GeoTIFF GeoKeys: numbers (short keys) and doubles (double keys) by key id.</summary>
        public static Crs FromGeoKeys(IDictionary<int, double> keys, out string error)
        {
            error = null;
            double K(int id) => keys.TryGetValue(id, out double v) ? v : double.NaN;
            int I(int id) => keys.TryGetValue(id, out double v) ? (int)v : 0;
            int model = I(1024);
            double vert = UnitFromEpsg(I(4099));
            Crs crs = null;
            int datum = I(2050), geog = I(2048);
            if (datum == 6267 || geog == 4267) { error = "NAD27 is not supported (datum shift needed)"; return null; }
            if (model == 2 || (model == 0 && I(3072) == 0 && geog != 0))
            {
                crs = geog != 0 && geog != 32767 ? FromEpsg(geog, out error) : new Crs { Projection = new Geographic(), Name = "geographic" };
                if (crs == null && error != null && error.StartsWith("EPSG")) { error = null; crs = new Crs { Projection = new Geographic(), Name = "geographic" }; }
            }
            else if (model == 1 || I(3072) != 0)
            {
                int pcs = I(3072);
                if (pcs != 0 && pcs != 32767)
                {
                    crs = FromEpsg(pcs, out error);
                    if (crs == null) return null;
                }
                else
                {
                    int proj = I(3074);
                    var ell = I(2048) == 4326 || I(2056) == 7030 ? Ellipsoid.Wgs84 : Ellipsoid.Grs80;
                    if (I(2056) == 7008 || datum == 6267) { error = "NAD27 / Clarke 1866 is not supported"; return null; }
                    double unit = UnitFromEpsg(I(3076)); if (double.IsNaN(unit)) unit = 1;
                    if (proj >= 16001 && proj <= 16060) crs = new Crs { Projection = TransverseMercator.Utm(ell, proj - 16000, false), Name = "UTM zone " + (proj - 16000) + "N" };
                    else if (proj >= 16101 && proj <= 16160) crs = new Crs { Projection = TransverseMercator.Utm(ell, proj - 16100, true), Name = "UTM zone " + (proj - 16100) + "S" };
                    else
                    {
                        int ct = I(3075);
                        double Pick(params int[] ids) { foreach (int id in ids) { double v = K(id); if (!double.IsNaN(v)) return v; } return 0; }
                        double lon0 = Pick(3080, 3084, 3088), lat0 = Pick(3081, 3085, 3089);
                        double fe = Pick(3082, 3086) * unit, fn = Pick(3083, 3087) * unit;
                        double k0 = Pick(3092, 3093); if (k0 == 0) k0 = 1;
                        Projection p = null;
                        switch (ct)
                        {
                            case 1: p = new TransverseMercator(ell, lat0, lon0, k0, fe, fn); break;
                            case 8: p = new LambertConic(ell, K(3078), K(3079), lat0, lon0, fe, fn); break;
                            case 9: p = LambertConic.OneParallel(ell, lat0, lon0, k0, fe, fn); break;
                            case 11: p = new AlbersConic(ell, K(3078), K(3079), lat0, lon0, fe, fn); break;
                            case 7 when I(3076) == 0 || unit == 1: break;
                        }
                        if (p == null) { error = "GeoTIFF projection type " + ct + " is not supported (UTM, transverse Mercator, Lambert, Albers, Web Mercator only)"; return null; }
                        crs = new Crs { Projection = p, Name = "user-defined" };
                    }
                    crs.Unit = unit;
                }
            }
            else
            {
                error = "the GeoTIFF has no coordinate system (GTModelTypeGeoKey missing)";
                return null;
            }
            if (crs != null && !double.IsNaN(vert)) crs.VerticalUnit = vert;
            return crs;
        }

        // ------------------------------------------------------------------ WKT

        sealed class WktNode
        {
            public string Key = "";
            public bool HasBody;
            public List<object> Items = new List<object>(); // string (quoted or number text) or WktNode
            public IEnumerable<WktNode> Children => Items.OfType<WktNode>();
            public WktNode Child(params string[] keys) => Children.FirstOrDefault(c => keys.Any(k => string.Equals(c.Key, k, StringComparison.OrdinalIgnoreCase)));
            public string Text(int i) => i < Items.Count ? Items[i] as string : null;
            public double Num(int i) => double.TryParse(Text(i), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : double.NaN;
            public IEnumerable<WktNode> Descendants() { foreach (var c in Children) { yield return c; foreach (var d in c.Descendants()) yield return d; } }
        }

        static WktNode ParseWkt(string s)
        {
            int i = 0;
            WktNode Node()
            {
                var n = new WktNode();
                int st = i;
                while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++;
                n.Key = s.Substring(st, i - st);
                while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
                if (i >= s.Length || (s[i] != '[' && s[i] != '(')) return n;
                char close = s[i] == '[' ? ']' : ')';
                n.HasBody = true;
                i++;
                while (i < s.Length)
                {
                    while (i < s.Length && (char.IsWhiteSpace(s[i]) || s[i] == ',')) i++;
                    if (i >= s.Length) break;
                    if (s[i] == close || s[i] == ']' || s[i] == ')') { i++; break; }
                    if (s[i] == '"')
                    {
                        var sb = new StringBuilder(); i++;
                        while (i < s.Length) { if (s[i] == '"') { if (i + 1 < s.Length && s[i + 1] == '"') { sb.Append('"'); i += 2; continue; } i++; break; } sb.Append(s[i++]); }
                        n.Items.Add(sb.ToString());
                    }
                    else if (char.IsLetter(s[i]))
                    {
                        var child = Node();
                        if (child.HasBody) n.Items.Add(child);
                        else n.Items.Add(child.Key); // bare word such as an axis direction
                    }
                    else
                    {
                        int st2 = i;
                        while (i < s.Length && s[i] != ',' && s[i] != ']' && s[i] != ')' && !char.IsWhiteSpace(s[i])) i++;
                        n.Items.Add(s.Substring(st2, i - st2));
                    }
                }
                return n;
            }
            while (i < s.Length && !char.IsLetter(s[i])) i++;
            return Node();
        }

        static string Norm(string s) => new string((s ?? "").Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

        static int AuthorityCode(WktNode n)
        {
            var a = n.Children.LastOrDefault(c => c.Key.Equals("AUTHORITY", StringComparison.OrdinalIgnoreCase) || c.Key.Equals("ID", StringComparison.OrdinalIgnoreCase));
            if (a == null || !string.Equals(a.Text(0), "EPSG", StringComparison.OrdinalIgnoreCase)) return 0;
            return int.TryParse(a.Text(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int c) ? c : (int)a.Num(1);
        }

        static double UnitOf(WktNode n)
        {
            var u = n.Children.LastOrDefault(c => c.Key.Equals("UNIT", StringComparison.OrdinalIgnoreCase) || c.Key.Equals("LENGTHUNIT", StringComparison.OrdinalIgnoreCase));
            if (u == null) u = n.Children.Where(c => c.Key.Equals("AXIS", StringComparison.OrdinalIgnoreCase) || c.Key.Equals("CS", StringComparison.OrdinalIgnoreCase))
                                .SelectMany(c => c.Children).FirstOrDefault(c => c.Key.Equals("LENGTHUNIT", StringComparison.OrdinalIgnoreCase) || c.Key.Equals("UNIT", StringComparison.OrdinalIgnoreCase));
            if (u == null) return double.NaN;
            double f = u.Num(1);
            if (double.IsNaN(f)) return double.NaN;
            if (Math.Abs(f - UsFoot) < 1e-9) return UsFoot;
            if (Math.Abs(f - Foot) < 1e-9) return Foot;
            return f;
        }

        /// <summary>CRS from WKT1 or WKT2 text (LAS 1.4 OGC WKT record, .prj files). Compound systems give the vertical unit too.</summary>
        public static Crs FromWkt(string wkt, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(wkt)) { error = "empty WKT"; return null; }
            WktNode root;
            try { root = ParseWkt(wkt.Trim('\0', ' ', '\r', '\n')); }
            catch (Exception ex) { error = "WKT not readable: " + ex.Message; return null; }
            string up = wkt.ToUpperInvariant();
            if (up.Contains("NAD27") || up.Contains("NORTH_AMERICAN_DATUM_1927") || up.Contains("NORTH AMERICAN DATUM 1927")) { error = "NAD27 is not supported (datum shift needed)"; return null; }

            WktNode horiz = root, vert = null;
            if (Norm(root.Key) == "compdcs" || Norm(root.Key) == "compoundcrs")
            {
                horiz = root.Children.FirstOrDefault(c => { string k = Norm(c.Key); return k == "projcs" || k == "projcrs" || k == "projectedcrs" || k == "geogcs" || k == "geogcrs" || k == "geodcrs" || k == "geographiccrs"; });
                vert = root.Children.FirstOrDefault(c => { string k = Norm(c.Key); return k == "vertcs" || k == "vertcrs" || k == "verticalcrs"; });
                if (horiz == null) { error = "compound WKT without a horizontal system"; return null; }
            }
            string key = Norm(horiz.Key);
            Crs crs;
            if (key == "geogcs" || key == "geogcrs" || key == "geodcrs" || key == "geographiccrs")
                crs = new Crs { Projection = new Geographic(), Name = horiz.Text(0) ?? "geographic" };
            else if (key == "projcs" || key == "projcrs" || key == "projectedcrs")
            {
                int code = AuthorityCode(horiz);
                crs = code != 0 ? FromEpsg(code, out string e1) : null;
                if (crs == null)
                {
                    crs = FromWktParameters(horiz, out error);
                    if (crs == null) return null;
                }
                else crs.Name = horiz.Text(0) ?? crs.Name;
            }
            else { error = "WKT type " + horiz.Key + " is not supported"; return null; }
            if (vert != null) crs.VerticalUnit = UnitOf(vert);
            return crs;
        }

        static Crs FromWktParameters(WktNode p, out string error)
        {
            error = null;
            var spheroid = p.Descendants().FirstOrDefault(c => { string k = Norm(c.Key); return k == "spheroid" || k == "ellipsoid"; });
            Ellipsoid ell = Ellipsoid.Grs80;
            if (spheroid != null && !double.IsNaN(spheroid.Num(1)))
            {
                double a = spheroid.Num(1), inv = spheroid.Num(2);
                if (Math.Abs(a - 6378206.4) < 1) { error = "Clarke 1866 (NAD27) is not supported"; return null; }
                ell = new Ellipsoid(spheroid.Text(0) ?? "", a, inv);
            }
            double unit = UnitOf(p);
            if (double.IsNaN(unit)) unit = 1;
            string method = "";
            var proj = p.Child("PROJECTION");
            WktNode paramsHolder = p;
            if (proj != null) method = Norm(proj.Text(0));
            else
            {
                var conv = p.Child("CONVERSION");
                var m = conv?.Child("METHOD", "PROJECTION");
                if (m != null) method = Norm(m.Text(0));
                if (conv != null) paramsHolder = conv;
            }
            var pars = new Dictionary<string, double>();
            foreach (var par in paramsHolder.Children.Where(c => Norm(c.Key) == "parameter"))
            {
                double v = par.Num(1);
                var lu = par.Child("LENGTHUNIT");
                if (lu != null && !double.IsNaN(lu.Num(1))) v = v * lu.Num(1) / unit; // keep everything in CRS units
                pars[Norm(par.Text(0))] = v;
            }
            double Get(params string[] names) { foreach (var n in names) if (pars.TryGetValue(n, out double v)) return v; return double.NaN; }
            double Z(double v, double d = 0) => double.IsNaN(v) ? d : v;
            double lat0 = Z(Get("latitudeoforigin", "latitudeofnaturalorigin", "latitudeoffalseorigin", "latitudeofcenter", "latitudeofprojectioncentre"));
            double lon0 = Z(Get("centralmeridian", "longitudeofnaturalorigin", "longitudeoffalseorigin", "longitudeofcenter", "longitudeoforigin"));
            double k0 = Z(Get("scalefactor", "scalefactoratnaturalorigin"), 1);
            double fe = Z(Get("falseeasting", "eastingatfalseorigin")) * unit;
            double fn = Z(Get("falsenorthing", "northingatfalseorigin")) * unit;
            double sp1 = Get("standardparallel1", "latitudeof1ststandardparallel"), sp2 = Get("standardparallel2", "latitudeof2ndstandardparallel");
            Projection pr = null;
            if (method.Contains("transversemercator")) pr = new TransverseMercator(ell, lat0, lon0, k0, fe, fn);
            else if (method.Contains("lambert") && method.Contains("conformal"))
                pr = !double.IsNaN(sp1) && !double.IsNaN(sp2) ? new LambertConic(ell, sp1, sp2, lat0, lon0, fe, fn) : LambertConic.OneParallel(ell, lat0, lon0, k0, fe, fn);
            else if (method.Contains("albers")) pr = new AlbersConic(ell, Z(sp1), Z(sp2), lat0, lon0, fe, fn);
            else if (method.Contains("popularvisualisation") || method.Contains("pseudomercator")) pr = new WebMercator();
            if (pr == null) { error = "projection '" + method + "' is not supported (UTM, transverse Mercator, Lambert, Albers, Web Mercator only)"; return null; }
            return new Crs { Projection = pr, Unit = unit, Name = p.Text(0) ?? "" };
        }
    }
}
