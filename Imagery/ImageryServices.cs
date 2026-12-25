// ORE - Other Route Editor
// File: Imagery/ImageryServices.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-21 17:31 UTC  Created (P8 map imagery, build step 1). Imagery services (user 2026-12-21: NAIP, Mapbox, Google Maps,
//                         OpenStreetMap plus any latitude / longitude / zoom service, each with its own API key, URL
//                         template, zoom offset and size limit; Google zoom 17 is the reference). Three request kinds
//                         follow from the template's placeholders:
//                           static  {lat} {lon} {zoom} {res} {key}   imageMapsUrl form of TSRE's settings.txt: one centred image per request
//                           tiles   {x} {y} {z} ({key})              256 px Web Mercator tiles (OSM, XYZ / TMS services)
//                           export  {xmin} {ymin} {xmax} {ymax} {width} {height}  an area in Web Mercator metres (ArcGIS
//                                   MapServer export, used for USGS NAIP)
//                         ImageryServiceStore keeps the list in %AppData%\Open Rails\ORE\ImageryServices.ini (presets
//                         written on first use) and the keys apart in ImageryKeys.ini, never in route files or logs.
//                         ReadSettingsTxt takes imageMapsZoomOffset (the user's "EFO Adjustment for MapBox") and
//                         imageMapsUrl from a TSRE settings.txt.
//   2026-12-23 22:03 UTC  User: services that take the corners of the area in degrees instead of a zoom (WMS GetMap, e.g. the Canadian
//                         elevation service): corners  {minlat} {minlon} {maxlat} {maxlon} {width} {height}. TemplateOf turns a
//                         pasted GetMap address into a template.
//   2026-12-23 22:10 UTC  User: Canadian HRDEM in the list, also added once to a list saved by an earlier version.
//   2026-12-23 22:36 UTC  User: ORE writes to UserData beside ORE.exe, not to AppData\Roaming (ProgramFolders).
//                         Keys are read also when only ImageryKeys.ini exists; SaveKeys writes them on their own.
//   2026-12-23 22:44 UTC  User: resolution. Density: @2x / scale=2 pictures; Fingerprint moved here from the planner.
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-25 03:20 UTC  User: ReadSettingsTxt renamed.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ORE.Imagery
{
    public enum ImageryRequestKind { Static, Tiles, Export, Corners }
    public enum ImageryUse { Imagery, Overlay }

    public sealed class ImageryService
    {
        public string Name = "";
        public string Url = "";
        public string Key = "";
        public int ZoomOffset;
        public int SizeLimit = 640;
        public ImageryUse Use = ImageryUse.Imagery;
        /// <summary>Pixels trimmed from each edge of static images (logos, attribution) before stitching.</summary>
        public int Trim;

        public ImageryRequestKind Kind
        {
            get
            {
                string u = Url.ToLowerInvariant();
                if (u.Contains("{xmin}")) return ImageryRequestKind.Export;
                if (u.Contains("{minlat}")) return ImageryRequestKind.Corners;
                if (u.Contains("{x}") && u.Contains("{y}")) return ImageryRequestKind.Tiles;
                return ImageryRequestKind.Static;
            }
        }

        /// <summary>Picture pixels per {res} pixel: 2 for "@2x" (Mapbox) or "scale=2" (Google) in the address, else 1.</summary>
        public int Density => Url.IndexOf("@2x", StringComparison.OrdinalIgnoreCase) >= 0 || Regex.IsMatch(Url, @"[?&]scale=2(&|$)", RegexOptions.IgnoreCase) ? 2 : 1;

        /// <summary>Short code of the address: another address (layer, style, density) is another picture.</summary>
        public string Fingerprint
        {
            get
            {
                uint hash = 2166136261;
                foreach (var c in Url) hash = unchecked((hash ^ c) * 16777619);
                return hash.ToString("x8", CultureInfo.InvariantCulture);
            }
        }

        /// <summary>Lower-case letters and digits of the name, used in file names (e.g. "naip", "mapbox").</summary>
        public string Slug
        {
            get
            {
                var s = new string(Name.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
                if (s.StartsWith("usgs")) s = s.Substring(4);
                if (s.Length > 12) s = s.Substring(0, 12);
                return s.Length == 0 ? "map" : s;
            }
        }

        public bool NeedsKey => Url.IndexOf("{key}", StringComparison.OrdinalIgnoreCase) >= 0;

        static string Rep(string s, string token, string value)
        {
            int i;
            while ((i = s.IndexOf(token, StringComparison.OrdinalIgnoreCase)) >= 0) s = s.Substring(0, i) + value + s.Substring(i + token.Length);
            return s;
        }

        static string F(double v) => v.ToString("0.#########", CultureInfo.InvariantCulture);

        public string StaticUrl(double lat, double lon, int zoom, int res) =>
            Rep(Rep(Rep(Rep(Rep(Url, "{lat}", F(lat)), "{lon}", F(lon)), "{zoom}", zoom.ToString(CultureInfo.InvariantCulture)), "{res}", res.ToString(CultureInfo.InvariantCulture)), "{key}", Key ?? "");

        public string TileUrl(int x, int y, int z) =>
            Rep(Rep(Rep(Rep(Url, "{x}", x.ToString(CultureInfo.InvariantCulture)), "{y}", y.ToString(CultureInfo.InvariantCulture)), "{z}", z.ToString(CultureInfo.InvariantCulture)), "{key}", Key ?? "");

        public string ExportUrl(double xmin, double ymin, double xmax, double ymax, int w, int h) =>
            Rep(Rep(Rep(Rep(Rep(Rep(Rep(Url, "{xmin}", F(xmin)), "{ymin}", F(ymin)), "{xmax}", F(xmax)), "{ymax}", F(ymax)), "{width}", w.ToString(CultureInfo.InvariantCulture)), "{height}", h.ToString(CultureInfo.InvariantCulture)), "{key}", Key ?? "");

        /// <summary>User 2026-12-23 (WMS): an area by its corners in degrees; {minlong} / {maxlong} are the same as {minlon} / {maxlon}.</summary>
        public string CornersUrl(double minLat, double minLon, double maxLat, double maxLon, int w, int h)
        {
            var url = Url;
            foreach (var (token, value) in new[] { ("{minlat}", F(minLat)), ("{minlon}", F(minLon)), ("{minlong}", F(minLon)), ("{maxlat}", F(maxLat)), ("{maxlon}", F(maxLon)), ("{maxlong}", F(maxLon)),
                ("{width}", w.ToString(CultureInfo.InvariantCulture)), ("{height}", h.ToString(CultureInfo.InvariantCulture)), ("{key}", Key ?? "") })
                url = Rep(url, token, value);
            return url;
        }

        /// <summary>A working WMS GetMap address with numbers in it, as copied from a browser, turned into a template: BBOX, WIDTH and
        /// HEIGHT become placeholders in the order the version and CRS ask for. Any other address comes back as it was.</summary>
        public static string TemplateOf(string url)
        {
            url = (url ?? "").Trim().Replace("&amp;", "&");
            string Value(string name) { var v = Regex.Match(url, @"[?&]" + name + @"=([^&]*)", RegexOptions.IgnoreCase); return v.Success ? Uri.UnescapeDataString(v.Groups[1].Value) : ""; }
            if (!Regex.IsMatch(Value("bbox"), @"^\s*-?[\d.]+(\s*,\s*-?[\d.]+){3}\s*$") || !Value("request").Equals("GetMap", StringComparison.OrdinalIgnoreCase)) return url;
            var crs = (Value("crs") + Value("srs")).ToUpperInvariant();
            string box;
            if (crs == "EPSG:4326" && Value("version").StartsWith("1.3")) box = "{minlat},{minlon},{maxlat},{maxlon}";
            else if (crs == "EPSG:4326" || crs == "CRS:84") box = "{minlon},{minlat},{maxlon},{maxlat}";
            else if (crs == "EPSG:3857" || crs == "EPSG:900913" || crs == "EPSG:102100") box = "{xmin},{ymin},{xmax},{ymax}";
            else return url;
            url = Regex.Replace(url, @"([?&]bbox=)[^&]*", "$1" + box, RegexOptions.IgnoreCase);
            url = Regex.Replace(url, @"([?&]width=)[^&]*", "$1{width}", RegexOptions.IgnoreCase);
            return Regex.Replace(url, @"([?&]height=)[^&]*", "$1{height}", RegexOptions.IgnoreCase);
        }

        /// <summary>The URL with the key hidden, for messages and logs.</summary>
        public string SafeText(string url) => string.IsNullOrEmpty(Key) ? url : url.Replace(Key, "***");

        public ImageryService Clone() => (ImageryService)MemberwiseClone();
        public override string ToString() => Name;
    }

    public sealed class ImageryServiceStore
    {
        public readonly List<ImageryService> Services = new List<ImageryService>();
        public readonly string Folder;
        public string ServicesPath => Path.Combine(Folder, "ImageryServices.ini");
        public string KeysPath => Path.Combine(Folder, "ImageryKeys.ini");

        public static string DefaultFolder => ProgramFolders.UserData;

        public ImageryServiceStore(string folder = null) { Folder = folder ?? DefaultFolder; }

        /// <summary>The preset list (user 2026-12-21). Google is the zoom reference (offset 0); Mapbox static images use 512 px
        /// tiles, so the same ground needs one zoom less (-1) unless imageMapsZoomOffset is read in from TSRE's settings.txt.</summary>
        const string CanadianHrdem = "Canadian HRDEM";
        /// <summary>In a saved list: Canadian HRDEM has been offered, so it does not come back after Remove.</summary>
        const string HrdemOffered = "; offered: Canadian HRDEM";

        public static List<ImageryService> Presets() => new List<ImageryService>
        {
            new ImageryService { Name = "USGS NAIP", Url = "https://basemap.nationalmap.gov/arcgis/rest/services/USGSImageryOnly/MapServer/export?bbox={xmin},{ymin},{xmax},{ymax}&bboxSR=3857&imageSR=3857&size={width},{height}&format=jpg&f=image", SizeLimit = 4096, ZoomOffset = 0 },
            new ImageryService { Name = "Google Maps", Url = "https://maps.googleapis.com/maps/api/staticmap?center={lat},{lon}&zoom={zoom}&size={res}x{res}&maptype=satellite&format=jpg&key={key}", SizeLimit = 640, ZoomOffset = 0, Trim = 24 },
            new ImageryService { Name = "Mapbox", Url = "https://api.mapbox.com/styles/v1/mapbox/satellite-v9/static/{lon},{lat},{zoom},0/{res}x{res}?attribution=false&logo=false&access_token={key}", SizeLimit = 1280, ZoomOffset = -1 },
            new ImageryService { Name = CanadianHrdem, Url = "https://datacube.services.geo.ca/ows/elevation?SERVICE=WMS&VERSION=1.3.0&REQUEST=GetMap&LAYERS=dtm&STYLES=&CRS=EPSG:4326&BBOX={minlat},{minlon},{maxlat},{maxlon}&WIDTH={width}&HEIGHT={height}&FORMAT=image/png", SizeLimit = 4096, ZoomOffset = 0 },
            new ImageryService { Name = "OpenStreetMap", Url = "https://tile.openstreetmap.org/{z}/{x}/{y}.png", SizeLimit = 256, ZoomOffset = 0, Use = ImageryUse.Overlay },
        };

        public ImageryService Find(string name) => Services.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase))
                                                 ?? Services.FirstOrDefault(s => string.Equals(s.Slug, name, StringComparison.OrdinalIgnoreCase));

        public void Load()
        {
            Services.Clear();
            if (File.Exists(ServicesPath)) ReadServices();
            if (Services.Count == 0) Services.AddRange(Presets());
            if (!File.Exists(KeysPath)) return;
            foreach (var raw in File.ReadAllLines(KeysPath))
            {
                int eq = raw.IndexOf('=');
                if (eq <= 0) continue;
                var s = Find(raw.Substring(0, eq).Trim());
                if (s != null) s.Key = raw.Substring(eq + 1).Trim();
            }
        }

        void ReadServices()
        {
            ImageryService cur = null;
            var lines = File.ReadAllLines(ServicesPath);
            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#")) continue;
                if (line.StartsWith("[") && line.EndsWith("]")) { cur = new ImageryService { Name = line.Substring(1, line.Length - 2).Trim() }; Services.Add(cur); continue; }
                int eq = line.IndexOf('=');
                if (cur == null || eq < 0) continue;
                string k = line.Substring(0, eq).Trim().ToLowerInvariant(), v = line.Substring(eq + 1).Trim();
                switch (k)
                {
                    case "url": cur.Url = v; break;
                    case "zoomoffset": int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out cur.ZoomOffset); break;
                    case "sizelimit": int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out cur.SizeLimit); break;
                    case "trim": int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out cur.Trim); break;
                    case "use": cur.Use = v.Equals("overlay", StringComparison.OrdinalIgnoreCase) ? ImageryUse.Overlay : ImageryUse.Imagery; break;
                }
            }
            if (Services.Count > 0 && !lines.Any(l => l.Trim().Equals(HrdemOffered, StringComparison.OrdinalIgnoreCase)) && !Services.Any(s => s.Name.Equals(CanadianHrdem, StringComparison.OrdinalIgnoreCase)))
                Services.Add(Presets().First(s => s.Name == CanadianHrdem));
        }

        public void Save()
        {
            Directory.CreateDirectory(Folder);
            var sb = new StringBuilder();
            sb.AppendLine("; ORE imagery services (Tools > Map imagery > Services). API keys are kept in ImageryKeys.ini.");
            sb.AppendLine("; Url placeholders: {lat} {lon} {zoom} {res} {key} | {x} {y} {z} | {xmin} {ymin} {xmax} {ymax} {width} {height} (Web Mercator metres) | {minlat} {minlon} {maxlat} {maxlon} {width} {height} (WMS, degrees)");
            sb.AppendLine(HrdemOffered);
            foreach (var s in Services)
            {
                sb.AppendLine();
                sb.AppendLine("[" + s.Name + "]");
                sb.AppendLine("url = " + s.Url);
                sb.AppendLine("zoomOffset = " + s.ZoomOffset.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("sizeLimit = " + s.SizeLimit.ToString(CultureInfo.InvariantCulture));
                if (s.Trim > 0) sb.AppendLine("trim = " + s.Trim.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("use = " + (s.Use == ImageryUse.Overlay ? "overlay" : "imagery"));
            }
            File.WriteAllText(ServicesPath, sb.ToString());
            SaveKeys();
        }

        /// <summary>The keys only (a key typed in the window is kept without Save service).</summary>
        public void SaveKeys()
        {
            Directory.CreateDirectory(Folder);
            var keys = new StringBuilder();
            foreach (var s in Services.Where(s => !string.IsNullOrEmpty(s.Key))) keys.AppendLine(s.Name + " = " + s.Key);
            File.WriteAllText(KeysPath, keys.ToString());
        }

        /// <summary>Reads imageMapsZoomOffset and imageMapsUrl from a TSRE settings.txt. Returns what was found.</summary>
        public static (int? Offset, string Url) ReadSettingsTxt(string path)
        {
            int? offset = null; string url = null;
            foreach (var raw in File.ReadAllLines(path))
            {
                var line = raw.Trim();
                if (line.StartsWith("#") || line.StartsWith("//")) continue;
                int eq = line.IndexOf('=');
                if (eq < 0) continue;
                string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                if (k.Equals("imageMapsZoomOffset", StringComparison.OrdinalIgnoreCase) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int o)) offset = o;
                if (k.Equals("imageMapsUrl", StringComparison.OrdinalIgnoreCase)) url = v;
            }
            return (offset, url);
        }
    }
}
