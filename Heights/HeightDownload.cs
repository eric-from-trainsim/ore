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
//   2026-12-27 15:25 UTC  User: the services' addresses are settings (Settings > Services, ServiceAddresses.cs), with the keywords of the imagery services.
//   2026-12-27 15:36 UTC  User: Canadian HRDEM heights from the files that replace the coverage service (it refuses requests and closes on 2027-04-01): the search service names the file for a tile, CloudTiff.cs reads the tile's part of it.
//   2026-12-28 06:02 UTC  User: one file in five hours. A dead connection held the download forever and Stop did not end it: every read now has a time
//                         //                         limit (Silence), is tried three times and can be stopped. LIDAR pieces come six at a time. A project without
//                         //                         points over a tile is remembered and no longer counts as a problem of the tile.
//   2026-12-29 16:46 UTC  The Canadian service was asked for tiles in Wisconsin, Michigan and New York: InCanada follows the border roughly.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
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
        /// <summary>Canadian HRDEM only: the mosaic files round the tile.</summary>
        internal List<CloudTiff> Mosaics;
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
        /// <summary>Box around Canada: outside it the service is not asked.</summary>
        static readonly GeoBox Canada = new GeoBox(41.6, -141.1, 83.6, -52.3);
        /// <summary>Southernmost land of Canada from one longitude to the next, rounded down: (from, latitude).</summary>
        static readonly (double From, double South)[] CanadaSouth =
            { (-141.1, 48.2), (-123, 48.9), (-95.4, 47.9), (-88.4, 46.8), (-84.9, 45.6), (-83.4, 41.6), (-79.1, 42.7), (-78.8, 43.6), (-76.5, 43.9), (-74.8, 44.9), (-71.6, 44.9), (-70.9, 45.2), (-69.3, 46.9), (-68, 44.4), (-67, 43.3), (-52.3, 90) };

        /// <summary>True when the box may hold land of Canada.</summary>
        public static bool InCanada(GeoBox box)
        {
            if (!Canada.Intersects(box)) return false;
            for (var i = 0; i + 1 < CanadaSouth.Length; i++)
                if (box.East >= CanadaSouth[i].From && box.West <= CanadaSouth[i + 1].From && box.North >= CanadaSouth[i].South) return true;
            return false;
        }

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
                        string url = ServiceAddresses.Fill(ServiceAddresses.Get(ServiceAddresses.Srtm), ("{band}", name.Substring(0, 3)), ("{cell}", Path.GetFileNameWithoutExtension(name)));
                        items.Add(new DownloadItem { Kind = kind, Url = url, Target = Path.Combine(Folder, "SRTM", name), Description = name, Bytes = HeadSize(url, 12_000_000, out bool est), Estimated = est });
                    }
                    break;
                case DownloadKind.TerrainTiles:
                    foreach (var (x, y) in list.SelectMany(t => MercatorTiles(TileBox(t.X, t.Z, 50), TerrainTileZoom)).Distinct())
                    {
                        string target = Path.Combine(Folder, "Tiles", TerrainTileZoom.ToString(), x.ToString(), y + ".tif");
                        if (File.Exists(target)) continue;
                        items.Add(new DownloadItem { Kind = kind, Url = ServiceAddresses.Fill(ServiceAddresses.Get(ServiceAddresses.TerrainTiles), ("{z}", TerrainTileZoom.ToString(CultureInfo.InvariantCulture)), ("{x}", x.ToString(CultureInfo.InvariantCulture)), ("{y}", y.ToString(CultureInfo.InvariantCulture))), Target = target, Description = $"terrain tile {TerrainTileZoom}/{x}/{y}", Bytes = 400_000, Estimated = true });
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
            string url = Boxed(ServiceAddresses.Dep3, x0, y0, x1, y1, w, h);
            return (url, w, h);
        }

        /// <summary>A service's address with the area (Web Mercator metres), and size filled in.</summary>
        static string Boxed(string key, double x0, double y0, double x1, double y1, int w, int h) => ServiceAddresses.Fill(ServiceAddresses.Get(key),
            ("{xmin}", ServiceAddresses.Number(x0)), ("{ymin}", ServiceAddresses.Number(y0)), ("{xmax}", ServiceAddresses.Number(x1)), ("{ymax}", ServiceAddresses.Number(y1)),
            ("{width}", w.ToString(CultureInfo.InvariantCulture)), ("{height}", h.ToString(CultureInfo.InvariantCulture)));

        // ------------------------------------------------------------------ Canadian HRDEM (files read in parts)

        /// <summary>Files opened before stay known: their tables serve all tiles.</summary>
        readonly Dictionary<string, CloudTiff> mosaics = new Dictionary<string, CloudTiff>(StringComparer.Ordinal);

        /// <summary>Address of the search for the mosaic files that touch a box.</summary>
        public static string HrdemSearch(GeoBox b) => ServiceAddresses.Fill(ServiceAddresses.Get(ServiceAddresses.Hrdem),
            ("{minlat}", ServiceAddresses.Number(b.South, "0.######")), ("{minlon}", ServiceAddresses.Number(b.West, "0.######")), ("{minlong}", ServiceAddresses.Number(b.West, "0.######")),
            ("{maxlat}", ServiceAddresses.Number(b.North, "0.######")), ("{maxlon}", ServiceAddresses.Number(b.East, "0.######")), ("{maxlong}", ServiceAddresses.Number(b.East, "0.######")));

        /// <summary>Bare-ground files in the answer of the search (STAC, GeoJSON), with the box each covers.</summary>
        public static List<(string Url, GeoBox Box)> HrdemFiles(byte[] answer)
        {
            var list = new List<(string, GeoBox)>();
            using (var doc = JsonDocument.Parse(answer))
            {
                if (!doc.RootElement.TryGetProperty("features", out var features)) throw new InvalidDataException("the search service sent something else than a list of files");
                foreach (var f in features.EnumerateArray())
                {
                    if (!f.TryGetProperty("assets", out var assets) || !assets.TryGetProperty("dtm", out var dtm) || !dtm.TryGetProperty("href", out var href)) continue;
                    if (!f.TryGetProperty("bbox", out var bbox) || !ServiceAddresses.IsWeb(href.GetString())) continue;
                    var b = bbox.EnumerateArray().Select(v => v.GetDouble()).ToArray();
                    if (b.Length == 4) list.Add((href.GetString(), new GeoBox(b[1], b[0], b[3], b[2]))); else if (b.Length == 6) list.Add((href.GetString(), new GeoBox(b[1], b[0], b[4], b[3])));
                }
            }
            return list.OrderBy(f => f.Item1, StringComparer.Ordinal).ToList();
        }

        CloudTiff Mosaic(string url, CancellationToken ct)
        {
            lock (mosaics)
            {
                if (!mosaics.TryGetValue(url, out var file)) mosaics[url] = file = new CloudTiff(url, (from, length) => FetchPart(url, from, length, ct));
                return file;
            }
        }

        /// <summary>The heights round a tile out of all files that have some; the first file gives the grid. Null when there are none.</summary>
        static float[] Cut(List<CloudTiff> files, GeoBox box, double coarse, out CloudTiff.Window window, Action<long> got = null)
        {
            var grid = files[0]; window = grid.Around(box, coarse);
            var cells = new float[window.W * window.H];
            Array.Fill(cells, grid.NoData);
            foreach (var file in files)
            {
                var w = file.Around(box, coarse);
                // The files of the mosaic are parts of one grid: the same cells, whichever file they come from.
                if (w.W != window.W || w.H != window.H) { if (file != grid) continue; }
                file.Fill(w, cells, got);
            }
            return Array.Exists(cells, h => h != grid.NoData) ? cells : null;
        }

        /// <summary>The mosaic has gaps and ends at the border, so each tile is first looked at in the files' coarse copies (a few KB); only
        /// tiles with heights are listed.</summary>
        IEnumerable<DownloadItem> PlanHrdem(List<(int X, int Z)> tiles, CancellationToken ct)
        {
            string Target((int X, int Z) t) => Path.Combine(Folder, "HRDEM", $"hrdem_{t.X}_{t.Z}{ImageryOffset.FileTag}.tif");
            var ask = tiles.Where(t => InCanada(TileBox(t.X, t.Z)) && !File.Exists(Target(t))).ToList();
            if (ask.Count == 0) yield break;
            var all = GeoBox.Empty;
            foreach (var t in ask) { var b = TileBox(t.X, t.Z, 60); all = all.Add(new LatLon(b.South, b.West)).Add(new LatLon(b.North, b.East)); }
            List<(string Url, GeoBox Box)> files;
            try { files = HrdemFiles(Fetch(HrdemSearch(all), null, ct)); }
            catch (Exception ex) when (!(ex is OperationCanceledException)) { throw new IOException("Canadian HRDEM: the search for files failed: " + ex.Message); }
            var found = new DownloadItem[ask.Count];
            int empty = 0, failed = 0, done = 0; string why = null;
            System.Threading.Tasks.Parallel.For(0, ask.Count, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, i =>
            {
                var t = ask[i];
                try
                {
                    var box = TileBox(t.X, t.Z, 60);
                    var here = files.Where(f => f.Box.Intersects(box)).Select(f => Mosaic(f.Url, ct)).Where(m => Cut(new List<CloudTiff> { m }, box, 30, out _) != null).ToList();
                    if (here.Count == 0) Interlocked.Increment(ref empty);
                    else found[i] = new DownloadItem { Kind = DownloadKind.Hrdem, Url = here[0].Url, Mosaics = here, Target = Target(t), Description = $"Canadian HRDEM {here[0].CellX:0.#} m GeoTIFF for tile {t.X} {t.Z}", Bytes = here.Sum(m => m.Bytes(m.Around(box))), TileX = t.X, TileZ = t.Z };
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { why = ex.Message; Interlocked.Increment(ref failed); }
                Log($"Canadian HRDEM: {Interlocked.Increment(ref done)} of {ask.Count} tile(s) checked");
            });
            if (failed > 0) throw new IOException($"Canadian HRDEM did not answer for {failed} of {ask.Count} tile(s): {why}");
            if (DebugLog.On) DebugLog.Write("heights", $"HRDEM: {files.Count} files, {ask.Count} tiles asked, {empty} without heights");
            foreach (var item in found) if (item != null) yield return item;
        }

        void RunHrdem(DownloadItem item, Action<double> progress, CancellationToken ct)
        {
            // Opened again, so that Stop and the requests belong to this run.
            var files = item.Mosaics.Select(m => new CloudTiff(m.Url, (from, length) => FetchPart(m.Url, from, length, ct))).ToList();
            long got = 0;
            var cells = Cut(files, TileBox(item.TileX, item.TileZ, 60), 0, out var window, n => { got += n; progress?.Invoke(Math.Min(1, got / (double)Math.Max(1, item.Bytes))); });
            if (cells == null) throw new InvalidDataException("no heights here");
            files[0].Save(item.Target + ".tmp", window, cells);
            Replace(item.Target);
        }

        /// <summary>A server that sends nothing for this long is given up. Without it a dead connection (the computer slept, the line
        /// was cut) holds the download forever: HttpClient's own time limit ends when the answer begins.</summary>
        public static TimeSpan Silence = TimeSpan.FromSeconds(60);
        /// <summary>Pauses before the next tries of one file.</summary>
        public static TimeSpan[] Again = { TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10) };
        /// <summary>LIDAR pieces fetched at the same time.</summary>
        const int AtOnce = 6;

        /// <summary>One file or a part of one, tried again after a dead or cut line and after a busy server. Stop works at any moment.</summary>
        async Task<byte[]> FetchAsync(string url, (long From, int Length)? part, Action<double> progress, CancellationToken ct)
        {
            for (var tries = 0; ; tries++)
            {
                string problem;
                using (var silence = CancellationTokenSource.CreateLinkedTokenSource(ct))
                    try
                    {
                        silence.CancelAfter(Silence);
                        using (var request = new HttpRequestMessage(HttpMethod.Get, url))
                        {
                            if (part != null) request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(part.Value.From, part.Value.From + part.Value.Length - 1);
                            using (var resp = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, silence.Token).ConfigureAwait(false))
                            {
                                if (part != null && resp.IsSuccessStatusCode && resp.StatusCode != System.Net.HttpStatusCode.PartialContent) throw new InvalidDataException("the server does not send parts of " + url);
                                if (!resp.IsSuccessStatusCode)
                                {
                                    problem = $"{(int)resp.StatusCode} {resp.ReasonPhrase} for {url}";
                                    if ((int)resp.StatusCode < 500 && (int)resp.StatusCode != 429 && (int)resp.StatusCode != 408) throw new InvalidDataException(problem);
                                    throw new IOException(problem);
                                }
                                long total = resp.Content.Headers.ContentLength ?? -1;
                                using (var s = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                                using (var ms = new MemoryStream())
                                {
                                    var buf = new byte[81920];
                                    while (true)
                                    {
                                        silence.CancelAfter(Silence);
                                        var n = await s.ReadAsync(buf, 0, buf.Length, silence.Token).ConfigureAwait(false);
                                        if (n == 0) break;
                                        ms.Write(buf, 0, n);
                                        if (total > 0) progress?.Invoke(ms.Length / (double)total);
                                    }
                                    return ms.ToArray();
                                }
                            }
                        }
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                    catch (OperationCanceledException) { problem = "the server sent nothing for " + Silence.TotalSeconds.ToString("0", CultureInfo.InvariantCulture) + " s: " + url; }
                    catch (InvalidDataException) { throw; }
                    catch (Exception ex) when (ex is IOException || ex is HttpRequestException) { problem = ex.Message; }
                if (tries >= Again.Length) throw new IOException(problem);
                Log("Trying again: " + problem);
                await Task.Delay(Again[tries], ct).ConfigureAwait(false);
            }
        }

        byte[] Fetch(string url, Action<double> progress, CancellationToken ct) => Task.Run(() => FetchAsync(url, null, progress, ct)).GetAwaiter().GetResult();

        /// <summary>Part of a file. A server that would send the whole file is refused: these have hundreds of GB.</summary>
        byte[] FetchPart(string url, long from, int length, CancellationToken ct) => Task.Run(() => FetchAsync(url, (from, length), null, ct)).GetAwaiter().GetResult();

        static void CheckTiff(byte[] data)
        {
            if (data.Length < 8 || !((data[0] == 'I' && data[1] == 'I') || (data[0] == 'M' && data[1] == 'M')))
                throw new InvalidDataException("the server did not send a TIFF (" + System.Text.Encoding.ASCII.GetString(data, 0, Math.Min(200, data.Length)) + ")");
        }

        // ------------------------------------------------------------------ LIDAR (EPT)

        sealed class LidarProject { public string Name = "", Url = ""; public GeoBox Box; public List<List<(double, double)>> Rings = new List<List<(double, double)>>(); }
        List<LidarProject> projects;

        List<LidarProject> LidarProjects(CancellationToken ct = default)
        {
            if (projects != null) return projects;
            string path = Path.Combine(Folder, "LIDAR", "resources.geojson");
            if (!File.Exists(path) || DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > TimeSpan.FromDays(30))
            {
                Log("Downloading the USGS LIDAR project index");
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                try { File.WriteAllBytes(path + ".tmp", Fetch(ServiceAddresses.Get(ServiceAddresses.Lidar), null, ct)); File.Copy(path + ".tmp", path, true); File.Delete(path + ".tmp"); }
                catch (Exception ex) when (!ct.IsCancellationRequested) { if (!File.Exists(path)) throw new IOException("LIDAR project index not available: " + ex.Message); }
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
        public List<(string Name, string EptUrl)> LidarProjectsFor(int tileX, int tileZ, CancellationToken ct = default)
        {
            var b = TileBox(tileX, tileZ);
            var res = new List<(string, string)>();
            foreach (var p in LidarProjects(ct))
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

        /// <summary>Beside the name of a LIDAR grid: this project was fetched and has no points over the tile, so it is not asked again.</summary>
        const string Empty = ".empty";

        IEnumerable<DownloadItem> PlanLidar(List<(int X, int Z)> tiles, double metres, CancellationToken ct)
        {
            foreach (var t in tiles)
            {
                if (ct.IsCancellationRequested) yield break;
                var found = LidarProjectsFor(t.X, t.Z, ct);
                foreach (var (name, url) in found)
                {
                    string target = Path.Combine(Folder, "LIDAR", string.Format(CultureInfo.InvariantCulture, "{0}_{1}_{2}_{3:0.#}m{4}.oregrid", name, t.X, t.Z, metres, ImageryOffset.FileTag));
                    if (File.Exists(target) || File.Exists(target + Empty)) continue;
                    DownloadItem item = null;
                    try { item = PlanEpt(name, url, t.X, t.Z, metres, ct); }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                    catch (Exception ex) { Log($"LIDAR {name}: {ex.Message}"); }
                    if (item == null || item.EptNodes.Count == 0) continue;
                    item.Target = target;
                    yield return item;
                }
            }
        }

        readonly Dictionary<string, JsonDocument> eptInfo = new Dictionary<string, JsonDocument>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, Dictionary<string, long>> hierarchy = new Dictionary<string, Dictionary<string, long>>(StringComparer.OrdinalIgnoreCase);

        Dictionary<string, long> Hierarchy(string baseUrl, string key, CancellationToken ct)
        {
            string url = baseUrl + "ept-hierarchy/" + key + ".json";
            if (hierarchy.TryGetValue(url, out var h)) return h;
            h = new Dictionary<string, long>();
            using (var doc = JsonDocument.Parse(Fetch(url, null, ct)))
                foreach (var p in doc.RootElement.EnumerateObject()) h[p.Name] = p.Value.GetInt64();
            return hierarchy[url] = h;
        }

        public DownloadItem PlanEpt(string name, string eptJsonUrl, int tileX, int tileZ, double metres, CancellationToken ct = default)
        {
            string baseUrl = eptJsonUrl.Substring(0, eptJsonUrl.LastIndexOf('/') + 1);
            if (!eptInfo.TryGetValue(eptJsonUrl, out var info))
                eptInfo[eptJsonUrl] = info = JsonDocument.Parse(Fetch(eptJsonUrl, null, ct));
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
                var h = Hierarchy(baseUrl, hkey, ct);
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
                        {
                            var data = Fetch(item.Url, progress, ct);
                            CheckTiff(data);
                            File.WriteAllBytes(item.Target + ".tmp", data);
                            Replace(item.Target);
                            break;
                        }
                    case DownloadKind.Hrdem:
                        RunHrdem(item, progress, ct);
                        break;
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

        void RunLidar(DownloadItem item, Action<double> progress, CancellationToken ct)
        {
            var crs = Crs.FromEpsg(item.EptSrs, out string err) ?? throw new InvalidDataException(err);
            var b = TileBox(item.TileX, item.TileZ, 40);
            double cos = item.EptSrs == 3857 ? Math.Cos((b.North + b.South) / 2 * Math.PI / 180) : 1;
            double step = item.GridMetres / (crs.IsGeographic ? 111320 : crs.Unit * cos);
            var box = item.EptBox;
            var g = new LidarGridder(box[0], box[1], box[2], box[3], step);
            int done = 0;
            // The next pieces are on their way while one is read; they are used in their order, so the grid is always the same.
            var coming = new Queue<Task<byte[]>>();
            int asked = 0;
            using (var ours = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                try
                {
                    foreach (var key in item.EptNodes)
                    {
                        ct.ThrowIfCancellationRequested();
                        while (coming.Count < AtOnce && asked < item.EptNodes.Count)
                        {
                            var url = item.EptBase + "ept-data/" + item.EptNodes[asked++] + ".laz";
                            coming.Enqueue(Task.Run(() => FetchAsync(url, null, null, ours.Token)));
                        }
                        var data = coming.Dequeue().GetAwaiter().GetResult();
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
                }
                finally
                {
                    // After an error or Stop: nothing goes on behind the back, and no error is left unseen.
                    ours.Cancel();
                    try { Task.WaitAll(coming.ToArray()); } catch (AggregateException) { }
                }
            }
            if (g.GroundPoints + g.OtherPoints == 0)
            {
                // The project's outline is wider than its points. Not a problem of the tile: other projects or services have its heights.
                File.WriteAllText(item.Target + Empty, "no LIDAR points over this tile");
                Log(item.Description + ": no LIDAR points over this tile");
                return;
            }
            var grid = g.Finish();
            string name = Path.GetFileNameWithoutExtension(item.Target);
            var mg = new MemoryGrid(name, crs, "EPSG:" + item.EptSrs, g.W, g.H, g.X0, g.Y0, step, -step, grid, 1) { Lidar = true };
            mg.Save(item.Target);
            Log($"{name}: {g.GroundPoints:N0} ground points, {g.W} x {g.H} grid");
        }
    }
}
