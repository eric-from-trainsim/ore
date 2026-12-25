// ORE - Other Route Editor
// File: Heights/HeightDownload.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-21 17:12 UTC  Created (P7 height import, build step 3; user 2026-12-21: download heights for the area unless
//                         stored locally). Download sources, each saved under the heights folder so a second import
//                         costs nothing:
//                           LIDAR   USGS 3DEP point clouds from the public AWS copy (usgs-lidar-public, Entwine EPT):
//                                   project outlines from resources.geojson, then only the EPT nodes over each route tile
//                                   down to the depth the grid spacing needs, ground points gridded per route tile and
//                                   saved as LIDAR\<project>_<tileX>_<tileZ>_<spacing>m.oregrid.
//                           3DEP    USGS 3DEP elevation service exportImage (GeoTIFF, 1 m where LIDAR exists), one file per
//                                   route tile (3DEP\3dep_<tileX>_<tileZ>.tif).
//                           Tiles   AWS Terrain Tiles GeoTIFF, zoom 14 (about 4 m pixels; 3DEP 10 m in the US, SRTM and
//                                   others elsewhere): Tiles\14\<x>\<y>.tif.
//                           SRTM    1 arc-second HGT from the AWS Terrain Tiles skadi mirror (no login): SRTM\N36W107.hgt.
//                         Plan() lists what is missing and the size (HEAD request or point-count estimate) before
//                         anything is fetched; Run() downloads with progress and cancel.
//   2026-12-22 17:51 UTC  The route's lat / lon offset (ImageryOffset) moves the area fetched for each tile;
//                         per-tile files made with an offset carry it in their name.
//   2026-12-23 22:15 UTC  User: Canadian HRDEM heights (Natural Resources Canada, WCS): HRDEM\hrdem_<tileX>_<tileZ>.tif, 1 m,
//                         one file per route tile; tiles the mosaic does not cover are found first with a coarse request.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using laszip.net;
using ORE.Geo;
using ORE.Imagery;

namespace ORE.Heights
{
    public enum DownloadKind { Lidar, Dep3, TerrainTiles, Srtm, Hrdem }

    public sealed class DownloadItem
    {
        public DownloadKind Kind;
        public string Url = "";
        public string Target = "";
        public long Bytes;          // known or estimated size
        public bool Estimated;
        public string Description = "";
        // LIDAR (EPT) only
        public string EptBase = "";
        public List<string> EptNodes = new List<string>();
        public double[] EptBox;     // xmin ymin xmax ymax in EPT coordinates
        public int EptSrs;
        public double GridMetres;
        public int TileX, TileZ;
        public override string ToString() => $"{Kind} {Description} ({FormatSize(Bytes)}{(Estimated ? " est." : "")})";
        public static string FormatSize(long b) => b >= 1 << 30 ? $"{b / (double)(1 << 30):0.0} GB" : b >= 1 << 20 ? $"{b / (double)(1 << 20):0.0} MB" : $"{Math.Max(1, b / 1024)} KB";
    }

    public sealed class HeightDownloader : IDisposable
    {
        public const string SrtmUrl = "https://s3.amazonaws.com/elevation-tiles-prod/skadi/{0}/{1}.gz";
        public const string TerrainTileUrl = "https://s3.amazonaws.com/elevation-tiles-prod/geotiff/{0}/{1}/{2}.tif";
        public const string Dep3Url = "https://elevation.nationalmap.gov/arcgis/rest/services/3DEPElevation/ImageServer/exportImage";
        /// <summary>Natural Resources Canada, HRDEM mosaic, WCS 1.1.1: bare-ground heights in metres as a GeoTIFF.</summary>
        public const string HrdemUrl = "https://datacube.services.geo.ca/ows/elevation";
        /// <summary>Box around Canada: outside it the service is not asked.</summary>
        static readonly GeoBox Canada = new GeoBox(41.6, -141.1, 83.6, -52.3);
        public const string LidarIndexUrl = "https://raw.githubusercontent.com/hobuinc/usgs-lidar/master/boundaries/resources.geojson";
        public const int TerrainTileZoom = 14;
        /// <summary>Compressed bytes per EPT point (measured on USGS 3DEP EPT nodes).</summary>
        public static double EptBytesPerPoint = 3.6;

        readonly HttpClient http;
        public readonly string Folder;
        public Action<string> Log = s => { };

        public HeightDownloader(string heightsFolder, HttpClient client = null)
        {
            Folder = heightsFolder;
            http = client ?? new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            if (client == null) http.DefaultRequestHeaders.UserAgent.ParseAdd("ORE-OtherRouteEditor/1.0");
        }
        public void Dispose() => http.Dispose();

        /// <summary>Latitude / longitude box the data for an MSTS tile comes from (route offset included), with a margin in metres.</summary>
        public static GeoBox TileBox(int tileX, int tileZ, double margin = 0)
        {
            var b = GeoBox.Empty;
            double h = 1024 + margin;
            for (int i = 0; i <= 4; i++)
            {
                double t = -h + 2 * h * i / 4;
                foreach (var (x, z) in new[] { (t, -h), (t, h), (-h, t), (h, t) }) b = b.Add(ImageryOffset.PlaceOf(tileX, tileZ, x, z));
            }
            return b;
        }

        // ------------------------------------------------------------------ planning

        public List<DownloadItem> Plan(IEnumerable<(int X, int Z)> tiles, DownloadKind kind, HeightLibrary have, double lidarMetres = 1, CancellationToken ct = default)
        {
            var items = new List<DownloadItem>();
            var list = tiles.Distinct().ToList();
            switch (kind)
            {
                case DownloadKind.Srtm:
                    foreach (var cell in list.SelectMany(t => DegreeCells(TileBox(t.X, t.Z, 50))).Distinct())
                    {
                        string name = HgtSource.NameFor(cell.Lat, cell.Lon);
                        if (have != null && have.HasFile(name)) continue;
                        string url = string.Format(SrtmUrl, name.Substring(0, 3), name);
                        items.Add(new DownloadItem { Kind = kind, Url = url, Target = Path.Combine(Folder, "SRTM", name), Description = name, Bytes = HeadSize(url, 12_000_000, out bool est), Estimated = est });
                    }
                    break;
                case DownloadKind.TerrainTiles:
                    foreach (var (x, y) in list.SelectMany(t => MercatorTiles(TileBox(t.X, t.Z, 50), TerrainTileZoom)).Distinct())
                    {
                        string target = Path.Combine(Folder, "Tiles", TerrainTileZoom.ToString(), x.ToString(), y + ".tif");
                        if (File.Exists(target)) continue;
                        items.Add(new DownloadItem { Kind = kind, Url = string.Format(TerrainTileUrl, TerrainTileZoom, x, y), Target = target, Description = $"terrain tile {TerrainTileZoom}/{x}/{y}", Bytes = 400_000, Estimated = true });
                    }
                    break;
                case DownloadKind.Dep3:
                    foreach (var t in list)
                    {
                        string target = Path.Combine(Folder, "3DEP", $"3dep_{t.X}_{t.Z}{ImageryOffset.FileTag}.tif");
                        if (File.Exists(target)) continue;
                        var (url, w, h) = Dep3Request(t.X, t.Z, 1.0);
                        items.Add(new DownloadItem { Kind = kind, Url = url, Target = target, Description = $"3DEP 1 m GeoTIFF for tile {t.X} {t.Z}", Bytes = (long)w * h * 4, Estimated = true, TileX = t.X, TileZ = t.Z });
                    }
                    break;
                case DownloadKind.Hrdem:
                    items.AddRange(PlanHrdem(list, ct));
                    break;
                case DownloadKind.Lidar:
                    items.AddRange(PlanLidar(list, lidarMetres, ct));
                    break;
            }
            return items;
        }

        long HeadSize(string url, long fallback, out bool estimated)
        {
            estimated = true;
            try
            {
                using (var req = new HttpRequestMessage(HttpMethod.Head, url))
                using (var resp = http.SendAsync(req).GetAwaiter().GetResult())
                    if (resp.IsSuccessStatusCode && resp.Content.Headers.ContentLength is long n) { estimated = false; return n; }
            }
            catch { }
            return fallback;
        }

        public static IEnumerable<(int Lat, int Lon)> DegreeCells(GeoBox b)
        {
            for (int la = (int)Math.Floor(b.South); la <= (int)Math.Floor(b.North); la++)
                for (int lo = (int)Math.Floor(b.West); lo <= (int)Math.Floor(b.East); lo++)
                    yield return (la, lo);
        }

        public static IEnumerable<(int X, int Y)> MercatorTiles(GeoBox b, int z)
        {
            int n = 1 << z;
            int X(double lon) => Math.Max(0, Math.Min(n - 1, (int)Math.Floor((lon + 180) / 360 * n)));
            int Y(double lat) { double r = lat * Math.PI / 180; return Math.Max(0, Math.Min(n - 1, (int)Math.Floor((1 - Math.Log(Math.Tan(r) + 1 / Math.Cos(r)) / Math.PI) / 2 * n))); }
            for (int x = X(b.West); x <= X(b.East); x++)
                for (int y = Y(b.North); y <= Y(b.South); y++)
                    yield return (x, y);
        }

        /// <summary>exportImage request for one route tile (Web Mercator, 60 m margin) at the given ground spacing.</summary>
        public static (string Url, int W, int H) Dep3Request(int tileX, int tileZ, double metres)
        {
            var b = TileBox(tileX, tileZ, 60);
            var wm = new WebMercator();
            wm.Forward(b.South, b.West, out double x0, out double y0);
            wm.Forward(b.North, b.East, out double x1, out double y1);
            double cos = Math.Cos((b.North + b.South) / 2 * Math.PI / 180);
            int w = (int)Math.Ceiling((x1 - x0) * cos / metres), h = (int)Math.Ceiling((y1 - y0) * cos / metres);
            string url = string.Format(CultureInfo.InvariantCulture,
                "{0}?bbox={1:0.###},{2:0.###},{3:0.###},{4:0.###}&bboxSR=3857&imageSR=3857&size={5},{6}&format=tiff&pixelType=F32&noData=-999999&noDataInterpretation=esriNoDataMatchAny&interpolation=RSP_BilinearInterpolation&f=image",
                Dep3Url, x0, y0, x1, y1, w, h);
            return (url, w, h);
        }

        // ------------------------------------------------------------------ Canadian HRDEM (WCS)

        /// <summary>GetCoverage request for one route tile (Web Mercator, 60 m margin) at the given ground spacing.</summary>
        public static (string Url, int W, int H) HrdemRequest(int tileX, int tileZ, double metres)
        {
            var b = TileBox(tileX, tileZ, 60);
            var wm = new WebMercator();
            wm.Forward(b.South, b.West, out double x0, out double y0);
            wm.Forward(b.North, b.East, out double x1, out double y1);
            double step = metres / Math.Cos((b.North + b.South) / 2 * Math.PI / 180);
            int w = (int)Math.Ceiling((x1 - x0) / step), h = (int)Math.Ceiling((y1 - y0) / step);
            string url = string.Format(CultureInfo.InvariantCulture,
                "{0}?SERVICE=WCS&VERSION=1.1.1&REQUEST=GetCoverage&IDENTIFIER=dtm&BOUNDINGBOX={1:0.###},{2:0.###},{3:0.###},{4:0.###},urn:ogc:def:crs:EPSG::3857&GRIDBASECRS=urn:ogc:def:crs:EPSG::3857&GRIDOFFSETS={5:0.######},-{5:0.######}&FORMAT=image/geotiff&RANGESUBSET=contents:bilinear",
                HrdemUrl, x0, y0, x0 + w * step, y0 + h * step, step);
            return (url, w, h);
        }

        /// <summary>The mosaic has gaps and ends at the border, so each tile is first asked for on a coarse grid (a few KB); only
        /// tiles with heights are listed.</summary>
        IEnumerable<DownloadItem> PlanHrdem(List<(int X, int Z)> tiles, CancellationToken ct)
        {
            string Target((int X, int Z) t) => Path.Combine(Folder, "HRDEM", $"hrdem_{t.X}_{t.Z}{ImageryOffset.FileTag}.tif");
            var ask = tiles.Where(t => Canada.Intersects(TileBox(t.X, t.Z)) && !File.Exists(Target(t))).ToList();
            var found = new bool[ask.Count];
            int empty = 0, failed = 0, done = 0; string why = null;
            System.Threading.Tasks.Parallel.For(0, ask.Count, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, i =>
            {
                try { found[i] = HasHeights(Fetch(HrdemRequest(ask[i].X, ask[i].Z, 40).Url, null, ct)); if (!found[i]) Interlocked.Increment(ref empty); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { why = ex.Message; Interlocked.Increment(ref failed); }
                Log($"Canadian HRDEM: {Interlocked.Increment(ref done)} of {ask.Count} tile(s) checked");
            });
            if (failed > 0) throw new IOException($"Canadian HRDEM did not answer for {failed} of {ask.Count} tile(s): {why}");
            if (DebugLog.On) DebugLog.Write("heights", $"HRDEM: {ask.Count} tiles asked, {empty} without heights");
            for (int i = 0; i < ask.Count; i++)
            {
                if (!found[i]) continue;
                var t = ask[i];
                var (url, w, h) = HrdemRequest(t.X, t.Z, 1.0);
                yield return new DownloadItem { Kind = DownloadKind.Hrdem, Url = url, Target = Target(t), Description = $"Canadian HRDEM 1 m GeoTIFF for tile {t.X} {t.Z}", Bytes = (long)w * h * 4, Estimated = true, TileX = t.X, TileZ = t.Z };
            }
        }

        static bool HasHeights(byte[] tiff)
        {
            CheckTiff(tiff);
            string file = Path.GetTempFileName();
            try { File.WriteAllBytes(file, tiff); using (var s = new GeoTiffSource(file)) return s.AnyHeight(); }
            finally { try { File.Delete(file); } catch (IOException) { } }
        }

        static void CheckTiff(byte[] data)
        {
            if (data.Length < 8 || !((data[0] == 'I' && data[1] == 'I') || (data[0] == 'M' && data[1] == 'M')))
                throw new InvalidDataException("the server did not send a TIFF (" + System.Text.Encoding.ASCII.GetString(data, 0, Math.Min(200, data.Length)) + ")");
        }

        // ------------------------------------------------------------------ LIDAR (EPT)

        sealed class LidarProject { public string Name = "", Url = ""; public GeoBox Box; public List<List<(double, double)>> Rings = new List<List<(double, double)>>(); }
        List<LidarProject> projects;

        List<LidarProject> LidarProjects()
        {
            if (projects != null) return projects;
            string path = Path.Combine(Folder, "LIDAR", "resources.geojson");
            if (!File.Exists(path) || DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > TimeSpan.FromDays(30))
            {
                Log("Downloading the USGS LIDAR project index");
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                try { File.WriteAllBytes(path + ".tmp", http.GetByteArrayAsync(LidarIndexUrl).GetAwaiter().GetResult()); File.Copy(path + ".tmp", path, true); File.Delete(path + ".tmp"); }
                catch (Exception ex) { if (!File.Exists(path)) throw new IOException("LIDAR project index not available: " + ex.Message); }
            }
            var list = new List<LidarProject>();
            using (var doc = JsonDocument.Parse(File.ReadAllBytes(path)))
                foreach (var f in doc.RootElement.GetProperty("features").EnumerateArray())
                {
                    var props = f.GetProperty("properties");
                    var p = new LidarProject { Name = props.GetProperty("name").GetString(), Url = props.GetProperty("url").GetString(), Box = GeoBox.Empty };
                    if (!f.TryGetProperty("geometry", out var g) || g.ValueKind != JsonValueKind.Object) continue;
                    var coords = g.GetProperty("coordinates");
                    IEnumerable<JsonElement> polys = g.GetProperty("type").GetString() == "Polygon" ? new[] { coords } : coords.EnumerateArray();
                    foreach (var poly in polys)
                        foreach (var ring in poly.EnumerateArray().Take(1))
                        {
                            var r = new List<(double, double)>();
                            foreach (var pt in ring.EnumerateArray()) { double lo = pt[0].GetDouble(), la = pt[1].GetDouble(); r.Add((lo, la)); p.Box = p.Box.Add(new LatLon(la, lo)); }
                            p.Rings.Add(r);
                        }
                    list.Add(p);
                }
            return projects = list;
        }

        static bool InRings(List<List<(double, double)>> rings, double lon, double lat)
        {
            foreach (var r in rings)
            {
                bool inside = false;
                for (int i = 0, j = r.Count - 1; i < r.Count; j = i++)
                {
                    var (xi, yi) = r[i]; var (xj, yj) = r[j];
                    if ((yi > lat) != (yj > lat) && lon < (xj - xi) * (lat - yi) / (yj - yi) + xi) inside = !inside;
                }
                if (inside) return true;
            }
            return false;
        }

        /// <summary>LIDAR projects whose outline touches the tile.</summary>
        public List<(string Name, string EptUrl)> LidarProjectsFor(int tileX, int tileZ)
        {
            var b = TileBox(tileX, tileZ);
            var res = new List<(string, string)>();
            foreach (var p in LidarProjects())
            {
                if (!p.Box.Intersects(b)) continue;
                bool hit = false;
                for (int i = 0; i <= 4 && !hit; i++)
                    for (int j = 0; j <= 4 && !hit; j++)
                        hit = InRings(p.Rings, b.West + (b.East - b.West) * i / 4, b.South + (b.North - b.South) * j / 4);
                if (hit) res.Add((p.Name, p.Url));
            }
            return res;
        }

        IEnumerable<DownloadItem> PlanLidar(List<(int X, int Z)> tiles, double metres, CancellationToken ct)
        {
            foreach (var t in tiles)
            {
                if (ct.IsCancellationRequested) yield break;
                var found = LidarProjectsFor(t.X, t.Z);
                foreach (var (name, url) in found)
                {
                    string target = Path.Combine(Folder, "LIDAR", string.Format(CultureInfo.InvariantCulture, "{0}_{1}_{2}_{3:0.#}m{4}.oregrid", name, t.X, t.Z, metres, ImageryOffset.FileTag));
                    if (File.Exists(target)) continue;
                    DownloadItem item = null;
                    try { item = PlanEpt(name, url, t.X, t.Z, metres); }
                    catch (Exception ex) { Log($"LIDAR {name}: {ex.Message}"); }
                    if (item == null || item.EptNodes.Count == 0) continue;
                    item.Target = target;
                    yield return item;
                }
            }
        }

        readonly Dictionary<string, JsonDocument> eptInfo = new Dictionary<string, JsonDocument>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, Dictionary<string, long>> hierarchy = new Dictionary<string, Dictionary<string, long>>(StringComparer.OrdinalIgnoreCase);

        Dictionary<string, long> Hierarchy(string baseUrl, string key)
        {
            string url = baseUrl + "ept-hierarchy/" + key + ".json";
            if (hierarchy.TryGetValue(url, out var h)) return h;
            h = new Dictionary<string, long>();
            using (var doc = JsonDocument.Parse(http.GetByteArrayAsync(url).GetAwaiter().GetResult()))
                foreach (var p in doc.RootElement.EnumerateObject()) h[p.Name] = p.Value.GetInt64();
            return hierarchy[url] = h;
        }

        public DownloadItem PlanEpt(string name, string eptJsonUrl, int tileX, int tileZ, double metres)
        {
            string baseUrl = eptJsonUrl.Substring(0, eptJsonUrl.LastIndexOf('/') + 1);
            if (!eptInfo.TryGetValue(eptJsonUrl, out var info))
                eptInfo[eptJsonUrl] = info = JsonDocument.Parse(http.GetByteArrayAsync(eptJsonUrl).GetAwaiter().GetResult());
            var root = info.RootElement;
            var cube = root.GetProperty("bounds").EnumerateArray().Select(e => e.GetDouble()).ToArray();
            int span = root.GetProperty("span").GetInt32();
            int srs = 3857;
            if (root.TryGetProperty("srs", out var s) && s.TryGetProperty("horizontal", out var hz) && int.TryParse(hz.GetString(), out int code)) srs = code;
            var crs = Crs.FromEpsg(srs, out string err) ?? throw new InvalidDataException("EPT srs: " + err);
            var b = TileBox(tileX, tileZ, 40);
            double bx0 = double.MaxValue, by0 = double.MaxValue, bx1 = double.MinValue, by1 = double.MinValue;
            foreach (var p in new[] { new LatLon(b.South, b.West), new LatLon(b.South, b.East), new LatLon(b.North, b.West), new LatLon(b.North, b.East) })
            {
                crs.Forward(p, out double x, out double y);
                bx0 = Math.Min(bx0, x); by0 = Math.Min(by0, y); bx1 = Math.Max(bx1, x); by1 = Math.Max(by1, y);
            }
            double cos = crs.IsGeographic ? 1 : srs == 3857 ? Math.Cos((b.North + b.South) / 2 * Math.PI / 180) : 1;
            double unitM = crs.IsGeographic ? 111320 : crs.Unit * cos;
            int maxDepth = 0;
            while ((cube[3] - cube[0]) / (1 << maxDepth) / span * unitM > 0.8 * metres && maxDepth < 30) maxDepth++;
            var item = new DownloadItem { Kind = DownloadKind.Lidar, EptBase = baseUrl, EptBox = new[] { bx0, by0, bx1, by1 }, EptSrs = srs, GridMetres = metres, TileX = tileX, TileZ = tileZ, Estimated = true };
            long points = 0;
            void Walk(string hkey, int d, int x, int y, int z)
            {
                var h = Hierarchy(baseUrl, hkey);
                string key = $"{d}-{x}-{y}-{z}";
                if (!h.TryGetValue(key, out long n)) return;
                double w = (cube[3] - cube[0]) / (1 << d);
                double nx0 = cube[0] + x * w, ny0 = cube[1] + y * w;
                if (nx0 > bx1 || nx0 + w < bx0 || ny0 > by1 || ny0 + w < by0) return;
                if (n == -1) { if (hkey != key) Walk(key, d, x, y, z); return; } // the node and its children live in their own hierarchy file
                if (n > 0) { item.EptNodes.Add(key); points += n; }
                if (d >= maxDepth) return;
                for (int i = 0; i < 8; i++) Walk(hkey, d + 1, 2 * x + (i & 1), 2 * y + ((i >> 1) & 1), 2 * z + ((i >> 2) & 1));
            }
            Walk("0-0-0-0", 0, 0, 0, 0);
            item.Bytes = (long)(points * EptBytesPerPoint);
            item.Description = $"LIDAR {name} for tile {tileX} {tileZ}: {item.EptNodes.Count} pieces, {points:N0} points, {metres:0.#} m grid";
            return item;
        }

        // ------------------------------------------------------------------ download

        public bool Run(DownloadItem item, Action<double> progress, CancellationToken ct, out string error)
        {
            error = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(item.Target));
                switch (item.Kind)
                {
                    case DownloadKind.Srtm:
                        {
                            var gz = Fetch(item.Url, progress, ct);
                            using (var src = new GZipStream(new MemoryStream(gz), CompressionMode.Decompress))
                            using (var dst = File.Create(item.Target + ".tmp")) src.CopyTo(dst);
                            Replace(item.Target);
                            break;
                        }
                    case DownloadKind.TerrainTiles:
                    case DownloadKind.Dep3:
                    case DownloadKind.Hrdem:
                        {
                            var data = Fetch(item.Url, progress, ct);
                            CheckTiff(data);
                            File.WriteAllBytes(item.Target + ".tmp", data);
                            Replace(item.Target);
                            break;
                        }
                    case DownloadKind.Lidar:
                        RunLidar(item, progress, ct);
                        break;
                }
                return true;
            }
            catch (OperationCanceledException) { error = "cancelled"; return false; }
            catch (Exception ex) { error = ex.Message; return false; }
        }

        static void Replace(string target)
        {
            if (File.Exists(target)) File.Delete(target);
            File.Move(target + ".tmp", target);
        }

        byte[] Fetch(string url, Action<double> progress, CancellationToken ct)
        {
            using (var resp = http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).GetAwaiter().GetResult())
            {
                if (!resp.IsSuccessStatusCode) throw new IOException($"{(int)resp.StatusCode} {resp.ReasonPhrase} for {url}");
                long total = resp.Content.Headers.ContentLength ?? -1;
                using (var s = resp.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                using (var ms = new MemoryStream())
                {
                    var buf = new byte[81920];
                    int n;
                    while ((n = s.Read(buf, 0, buf.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        ms.Write(buf, 0, n);
                        if (total > 0) progress?.Invoke(ms.Length / (double)total);
                    }
                    return ms.ToArray();
                }
            }
        }

        void RunLidar(DownloadItem item, Action<double> progress, CancellationToken ct)
        {
            var crs = Crs.FromEpsg(item.EptSrs, out string err) ?? throw new InvalidDataException(err);
            var b = TileBox(item.TileX, item.TileZ, 40);
            double cos = item.EptSrs == 3857 ? Math.Cos((b.North + b.South) / 2 * Math.PI / 180) : 1;
            double step = item.GridMetres / (crs.IsGeographic ? 111320 : crs.Unit * cos);
            var box = item.EptBox;
            var g = new LidarGridder(box[0], box[1], box[2], box[3], step);
            int done = 0;
            foreach (var key in item.EptNodes)
            {
                ct.ThrowIfCancellationRequested();
                var data = Fetch(item.EptBase + "ept-data/" + key + ".laz", null, ct);
                var las = new laszip_dll();
                bool compressed = false;
                if (las.laszip_open_reader(new MemoryStream(data), ref compressed, false) != 0) throw new InvalidDataException("EPT piece " + key + ": " + las.laszip_get_error());
                try
                {
                    var h = las.header;
                    long count = h.number_of_point_records != 0 ? h.number_of_point_records : (long)h.extended_number_of_point_records;
                    bool ext = h.point_data_format >= 6;
                    var xyz = new double[3];
                    for (long i = 0; i < count; i++)
                    {
                        if (las.laszip_read_point() != 0) break;
                        las.laszip_get_coordinates(xyz);
                        var p = las.point;
                        g.Add(new LidarPoint { X = xyz[0], Y = xyz[1], Z = xyz[2], Class = ext ? p.extended_classification : (byte)(p.classification & 31) });
                    }
                }
                finally { las.laszip_close_reader(); }
                progress?.Invoke(++done / (double)item.EptNodes.Count);
            }
            if (g.GroundPoints + g.OtherPoints == 0) throw new InvalidDataException("no LIDAR points over this tile");
            var grid = g.Finish();
            string name = Path.GetFileNameWithoutExtension(item.Target);
            var mg = new MemoryGrid(name, crs, "EPSG:" + item.EptSrs, g.W, g.H, g.X0, g.Y0, step, -step, grid, 1) { Lidar = true };
            mg.Save(item.Target);
            Log($"{name}: {g.GroundPoints:N0} ground points, {g.W} x {g.H} grid");
        }
    }
}
