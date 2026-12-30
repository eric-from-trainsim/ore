// ORE - Other Route Editor
// File: Imagery/ImageryJob.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-21 17:40 UTC  Created (P8 map imagery, build step 4). MercatorPixels (Web Mercator pixel space, 256 px tiles),
//   2026-12-22 02:46 UTC  Tile footprints shift by ImageryOffset (route-level lat / lon offset in metres).
//                         TileFootprint (lat/lon of a 33 x 33 node grid over an MSTS tile, from MstsGeo = ORTS WorldLatLon),
//                         ImageryPlanner (request lists for static, XYZ tile and ArcGIS export services: static images are
//                         trimmed and laid edge to edge at the reference zoom, URL zoom = reference + offset; tile and export
//                         services work at reference + offset), ImageryFetcher (HTTP with a per-route, per-service cache,
//                         refuses error pages, hides keys in messages), ImageryBuilder (mosaic, then warp to an S x S tile
//                         texture, north row first), ImageryTextures (TERRTEX names <tile>_map_<service>.ace|.png, backup of
//                         an existing file, .dds / .ace / .png writing), ImageryPatches (imagery shader + uv on patches, Restore
//                         imagery, Use source) and ImageryJob (whole-route background job: largest .w first, then outward from
//                         the start tile, tiles without .w last; pause, resume, cancel; finished tiles are skipped).
//   2026-12-23 11:16 UTC  User: backups go through BackupStore (Settings > Cleanup > Backup folder).
//   2026-12-23 11:31 UTC  T1: asks RouteAccess first (read-only route).
//   2026-12-23 22:03 UTC  User: requests by corner latitude / longitude (WMS); their pixel size follows the texture size, not a zoom.
//   2026-12-23 22:36 UTC  User: ORE writes to UserData beside ORE.exe, not to AppData\Roaming (ProgramFolders).
//   2026-12-23 22:44 UTC  User: a changed resolution did not show. Textures made with another size, zoom, address or offset are made
//                         again (ImageryRecord); cached pictures are kept apart by address; ImageryCache clears them. @2x / scale=2.
//   2026-12-24 16:12 UTC  User: imagery saved as .ace is compressed (TextureWriters.WriteAceCompressed).
//   2026-12-25 01:45 UTC  User: imagery looked grainy. The detail texture (microtex) repeats per width of the main texture, so over one
//                         picture per tile it was drawn far too large. FitDetail sets 32 repeats per patch; also
//                         for imagery laid before (Start or Use source on the tile, no download).
//   2026-12-25 01:59 UTC  User: microtex is optional over imagery. Without it the shader names ORE_flat.ace, an even grey.
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-27 16:01 UTC  ImageryBuilder.FetchAsync: only gets a tile's images into the cache (download program).
//   2026-12-29 14:49 UTC  Two tiles that need the same map picture at the same time no longer get in each other's way (a tile of the street map stayed empty).
//   2026-12-30 18:43 UTC  User: no offer of the download program with a Map tab download running. FailedTiles tells which tiles a job has tried in vain.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using ORE.Geo;
using ORE.Terrain;

namespace ORE.Imagery
{
    /// <summary>Web Mercator pixel space with 256 px tiles (Google / OSM zoom levels).</summary>
    public static class MercatorPixels
    {
        public const double Half = 20037508.342789244;
        public static double World(int z) => 256.0 * Math.Pow(2, z);
        public static double X(double lon, int z) => (lon + 180.0) / 360.0 * World(z);
        public static double Y(double lat, int z)
        {
            var s = Math.Sin(Math.Max(-85.05112878, Math.Min(85.05112878, lat)) * Math.PI / 180.0);
            return (0.5 - Math.Log((1 + s) / (1 - s)) / (4 * Math.PI)) * World(z);
        }
        public static double Lon(double x, int z) => x / World(z) * 360.0 - 180.0;
        public static double Lat(double y, int z) => 180.0 / Math.PI * Math.Atan(Math.Sinh(Math.PI - 2 * Math.PI * y / World(z)));
        /// <summary>Metres per pixel at the equator (EPSG 3857 units).</summary>
        public static double MetresPerPixel(int z) => 2 * Half / World(z);
    }

    /// <summary>Lat/lon of a node grid over one MSTS tile; node (i east, j south) from the north-west corner.</summary>
    public sealed class TileFootprint
    {
        public const int Cells = 32;
        public const int Nodes = Cells + 1;
        public readonly int TileX, TileZ;
        readonly double[] lat = new double[Nodes * Nodes], lon = new double[Nodes * Nodes];

        public TileFootprint(int tileX, int tileZ)
        {
            TileX = tileX; TileZ = tileZ;
            for (int j = 0; j < Nodes; j++)
                for (int i = 0; i < Nodes; i++)
                {
                    // The photo for a ground point comes from the place the route's imagery offset points at (ImageryOffset).
                    var p = ImageryOffset.PlaceOf(tileX, tileZ, -1024.0 + i * 2048.0 / Cells, 1024.0 - j * 2048.0 / Cells);
                    lat[j * Nodes + i] = p.Lat; lon[j * Nodes + i] = p.Lon;
                }
        }

        public LatLon Centre => ImageryOffset.PlaceOf(TileX, TileZ, 0, 0);

        /// <summary>Global pixel coordinates of every node at zoom z.</summary>
        public (double[] X, double[] Y) Pixels(int z)
        {
            var x = new double[lat.Length]; var y = new double[lat.Length];
            for (int k = 0; k < lat.Length; k++) { x[k] = MercatorPixels.X(lon[k], z); y[k] = MercatorPixels.Y(lat[k], z); }
            return (x, y);
        }

        /// <summary>Integer pixel box (x0, y0 inclusive, x1, y1 exclusive) covering the tile at zoom z, with a margin.</summary>
        public (int X0, int Y0, int X1, int Y1) Box(int z, int margin = 2)
        {
            var (x, y) = Pixels(z);
            return ((int)Math.Floor(x.Min()) - margin, (int)Math.Floor(y.Min()) - margin, (int)Math.Ceiling(x.Max()) + margin, (int)Math.Ceiling(y.Max()) + margin);
        }

        /// <summary>Bilinear between nodes: (u, v) in 0..1 across the tile (east, south).</summary>
        public static void Interpolate(double[] node, double u, double v, out double value)
        {
            double gu = Math.Max(0, Math.Min(Cells, u * Cells)), gv = Math.Max(0, Math.Min(Cells, v * Cells));
            int i = Math.Min(Cells - 1, (int)gu), j = Math.Min(Cells - 1, (int)gv);
            double tu = gu - i, tv = gv - j;
            int k = j * Nodes + i;
            value = (node[k] * (1 - tu) + node[k + 1] * tu) * (1 - tv) + (node[k + Nodes] * (1 - tu) + node[k + Nodes + 1] * tu) * tv;
        }
    }

    /// <summary>One image to fetch and where it goes in global pixel space.</summary>
    public sealed class ImageryRequest
    {
        public string Url;
        public string CacheKey;
        public int Left, Top, Width, Height;   // global pixels covered by the whole image
        public int Crop;                       // pixels to drop on every side (static images: logos)
    }

    public sealed class ImageryPlan
    {
        public int PixelZoom;                  // zoom of the mosaic pixel space
        public (int X0, int Y0, int X1, int Y1) Box;
        public List<ImageryRequest> Requests = new List<ImageryRequest>();
        public double MetresPerPixelHere;      // ground size of a mosaic pixel at the tile
    }

    public static class ImageryPlanner
    {
        public const int DefaultReferenceZoom = 17;

        public static ImageryPlan Plan(ImageryService service, TileFootprint tile, int referenceZoom = DefaultReferenceZoom, int textureSize = 2048)
        {
            var kind = service.Kind;
            var plan = new ImageryPlan { PixelZoom = kind == ImageryRequestKind.Static ? referenceZoom : referenceZoom + service.ZoomOffset };
            // Asked for by its corners: no zoom in the address, so the picture is as fine as the texture to make.
            if (kind == ImageryRequestKind.Corners)
                plan.PixelZoom = Math.Max(1, Math.Min(23, (int)Math.Round(Math.Log(MercatorPixels.MetresPerPixel(0) * Math.Cos(tile.Centre.Lat * Math.PI / 180) * textureSize / 2048.0, 2))));
            int z = plan.PixelZoom;
            if (z < 1 || z > 23) throw new ArgumentException("zoom " + z + " is out of range (1-23)");
            plan.Box = tile.Box(z);
            plan.MetresPerPixelHere = MercatorPixels.MetresPerPixel(z) * Math.Cos(tile.Centre.Lat * Math.PI / 180);
            var (x0, y0, x1, y1) = plan.Box;
            string zs = z.ToString(CultureInfo.InvariantCulture);
            string source = service.Fingerprint;
            switch (kind)
            {
                case ImageryRequestKind.Tiles:
                    {
                        int n = 1 << z;
                        for (int ty = Math.Max(0, Floor256(y0)); ty <= Math.Min(n - 1, Floor256(y1 - 1)); ty++)
                            for (int tx = Math.Max(0, Floor256(x0)); tx <= Math.Min(n - 1, Floor256(x1 - 1)); tx++)
                                plan.Requests.Add(new ImageryRequest { Url = service.TileUrl(tx, ty, z), CacheKey = $"z{zs}/t_{tx}_{ty}_{source}", Left = tx * 256, Top = ty * 256, Width = 256, Height = 256 });
                        break;
                    }
                case ImageryRequestKind.Export:
                    {
                        int limit = Math.Max(256, service.SizeLimit);
                        double mpp = MercatorPixels.MetresPerPixel(z);
                        for (int top = y0; top < y1; top += limit)
                            for (int left = x0; left < x1; left += limit)
                            {
                                int w = Math.Min(limit, x1 - left), h = Math.Min(limit, y1 - top);
                                double xmin = left * mpp - MercatorPixels.Half, xmax = (left + w) * mpp - MercatorPixels.Half;
                                double ymax = MercatorPixels.Half - top * mpp, ymin = MercatorPixels.Half - (top + h) * mpp;
                                plan.Requests.Add(new ImageryRequest { Url = service.ExportUrl(xmin, ymin, xmax, ymax, w, h), CacheKey = $"z{zs}/e_{left}_{top}_{w}_{h}_{source}", Left = left, Top = top, Width = w, Height = h });
                            }
                        break;
                    }
                case ImageryRequestKind.Corners:
                    {
                        // The answer is even in degrees, the mosaic in Mercator: over one tile they differ by about 0.1 pixel.
                        int limit = Math.Max(256, service.SizeLimit);
                        for (int top = y0; top < y1; top += limit)
                            for (int left = x0; left < x1; left += limit)
                            {
                                int w = Math.Min(limit, x1 - left), h = Math.Min(limit, y1 - top);
                                plan.Requests.Add(new ImageryRequest
                                {
                                    Url = service.CornersUrl(MercatorPixels.Lat(top + h, z), MercatorPixels.Lon(left, z), MercatorPixels.Lat(top, z), MercatorPixels.Lon(left + w, z), w, h),
                                    CacheKey = $"z{zs}/c_{left}_{top}_{w}_{h}_{source}", Left = left, Top = top, Width = w, Height = h,
                                });
                            }
                        break;
                    }
                default:
                    {
                        // A double density picture has twice the pixels for the same ground, so it is asked for one zoom lower:
                        // the same detail in a quarter of the requests.
                        int density = service.Density;
                        int res = Math.Max(64, service.SizeLimit);
                        int side = res * density;
                        int crop = Math.Max(0, Math.Min(side / 4, service.Trim * density));
                        int step = side - 2 * crop;
                        int urlZoom = referenceZoom + service.ZoomOffset - (density == 2 ? 1 : 0);
                        for (int cy = y0 + step / 2; cy - step / 2 < y1; cy += step)
                            for (int cx = x0 + step / 2; cx - step / 2 < x1; cx += step)
                            {
                                double lat = MercatorPixels.Lat(cy, z), lon = MercatorPixels.Lon(cx, z);
                                plan.Requests.Add(new ImageryRequest
                                {
                                    Url = service.StaticUrl(lat, lon, urlZoom, res),
                                    CacheKey = $"z{zs}/s_{cx}_{cy}_{res}_{urlZoom}_{source}",
                                    Left = cx - side / 2, Top = cy - side / 2, Width = side, Height = side, Crop = crop,
                                });
                            }
                        break;
                    }
            }
            return plan;
        }

        /// <summary>The reference zoom that gives this texture size its full detail at this latitude.</summary>
        public static int ZoomFor(double latitude, int textureSize)
        {
            double exact = Math.Log(MercatorPixels.MetresPerPixel(0) * Math.Cos(latitude * Math.PI / 180) * textureSize / 2048.0, 2);
            return Math.Max(1, Math.Min(21, (int)Math.Round(exact)));
        }

        static int Floor256(int v) => (int)Math.Floor(v / 256.0);
    }

    /// <summary>Fetches images with a disk cache: <cache>\<route>\<service>\z<zoom>\<key>.img</summary>
    public sealed class ImageryFetcher : IDisposable
    {
        public readonly string CacheFolder;
        readonly HttpClient http;
        public int Downloaded, FromCache;
        public long BytesDownloaded;

        public ImageryFetcher(string cacheFolder, TimeSpan? timeout = null)
        {
            CacheFolder = cacheFolder;
            http = new HttpClient { Timeout = timeout ?? TimeSpan.FromSeconds(60) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("ORE-route-editor/1.0");
        }

        public static string CacheFor(string root, string routePath, ImageryService service) =>
            Path.Combine(root, Path.GetFileName(routePath.TrimEnd('\\', '/')), service.Slug);

        public string CachePath(ImageryRequest r) => Path.Combine(CacheFolder, r.CacheKey.Replace('/', Path.DirectorySeparatorChar) + ".img");

        public bool IsCached(ImageryRequest r) => File.Exists(CachePath(r));

        public async Task<byte[]> FetchAsync(ImageryService service, ImageryRequest r, CancellationToken ct)
        {
            var path = CachePath(r);
            if (File.Exists(path))
            {
                byte[] cached = null;
                try { cached = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false); } catch (IOException) { }   // another job is just writing it
                if (cached != null && ImageCodec.LooksLikeImage(cached)) { Interlocked.Increment(ref FromCache); return cached; }
            }
            Exception last = null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    using var resp = await http.GetAsync(r.Url, ct).ConfigureAwait(false);
                    var bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode)
                    {
                        var text = Preview(bytes);
                        if ((int)resp.StatusCode == 404) throw new ImageryException($"{service.Name}: no image here (404) {service.SafeText(r.Url)}", missing: true);
                        if ((int)resp.StatusCode == 401 || (int)resp.StatusCode == 403)
                            throw new ImageryException($"{service.Name}: refused ({(int)resp.StatusCode}); check the key. {text}", fatal: true);
                        throw new ImageryException($"{service.Name}: HTTP {(int)resp.StatusCode} {text}");
                    }
                    if (!ImageCodec.LooksLikeImage(bytes))
                        throw new ImageryException($"{service.Name}: the answer is not an image: {Preview(bytes)}", fatal: true);
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    // Tiles side by side share map pictures, and the 3D view and the plan view ask at the same time: each writes a file of its own.
                    var tmp = path.Substring(0, path.Length - 4) + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".img.part";
                    await File.WriteAllBytesAsync(tmp, bytes, ct).ConfigureAwait(false);
                    try { File.Move(tmp, path, true); }
                    catch (Exception e) when ((e is IOException || e is UnauthorizedAccessException) && File.Exists(path)) { try { File.Delete(tmp); } catch (IOException) { } }
                    Interlocked.Increment(ref Downloaded);
                    Interlocked.Add(ref BytesDownloaded, bytes.Length);
                    return bytes;
                }
                catch (ImageryException e) when (e.Fatal || e.Missing) { throw; }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception e) { last = e; await Task.Delay(500 * (attempt + 1), ct).ConfigureAwait(false); }
            }
            throw new ImageryException($"{service.Name}: {last?.Message} ({service.SafeText(r.Url)})");
        }

        static string Preview(byte[] b)
        {
            var s = System.Text.Encoding.UTF8.GetString(b, 0, Math.Min(b.Length, 200)).Replace('\r', ' ').Replace('\n', ' ');
            return s.Trim();
        }

        public void Dispose() => http.Dispose();
    }

    /// <summary>The downloaded pictures on disk (user 2026-12-23: a way to clear them).</summary>
    public static class ImageryCache
    {
        static IEnumerable<FileInfo> Files(string folder) => !Directory.Exists(folder) ? Enumerable.Empty<FileInfo>() :
            new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories).Where(f => f.Extension.Equals(".img", StringComparison.OrdinalIgnoreCase) || f.Name.EndsWith(".img.part", StringComparison.OrdinalIgnoreCase));

        public static (int Count, long Bytes) Measure(string folder)
        {
            int n = 0; long bytes = 0;
            foreach (var f in Files(folder)) { n++; bytes += f.Length; }
            return (n, bytes);
        }

        /// <summary>Deletes the downloaded pictures under the folder and the folders left empty; any other file stays.</summary>
        public static (int Count, long Bytes) Clear(string folder)
        {
            int n = 0; long bytes = 0;
            foreach (var f in Files(folder).ToList())
            {
                long length = f.Length;
                try { f.Delete(); n++; bytes += length; } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            }
            if (Directory.Exists(folder))
                foreach (var d in Directory.GetDirectories(folder, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length).Append(folder))
                    ProgramFolders.RemoveIfEmpty(d);
            return (n, bytes);
        }
    }

    /// <summary>With which settings each texture was made (made.txt beside the downloads), so a change of size, zoom or address
    /// makes it again instead of leaving the old one.</summary>
    public sealed class ImageryRecord
    {
        readonly string path;
        readonly Dictionary<string, string> made = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public ImageryRecord(string cacheFolder)
        {
            path = Path.Combine(cacheFolder, "made.txt");
            if (File.Exists(path))
                foreach (var line in File.ReadAllLines(path))
                {
                    int bar = line.IndexOf('|');
                    if (bar > 0) made[line.Substring(0, bar)] = line.Substring(bar + 1);
                }
        }

        public static string Settings(ImageryService service, int size, int referenceZoom) => string.Format(CultureInfo.InvariantCulture, "{0} px, zoom {1}, {2}{3}", size,
            service.Kind == ImageryRequestKind.Corners ? 0 : referenceZoom + service.ZoomOffset, service.Fingerprint, ImageryOffset.FileTag);

        /// <summary>True when the texture exists and was made with these settings. One made by an earlier version of ORE has no
        /// record: then its size decides.</summary>
        public bool IsCurrent(string file, string settings, int size)
        {
            if (!File.Exists(file)) return false;
            if (made.TryGetValue(Path.GetFileName(file), out var was)) return was == settings;
            return DdsWidth(file) is not int width || width == size;
        }

        public void Add(string file, string settings)
        {
            made[Path.GetFileName(file)] = settings;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.AppendAllText(path, Path.GetFileName(file) + "|" + settings + Environment.NewLine);
        }

        static int? DdsWidth(string file)
        {
            var b = new byte[20];
            using (var s = File.OpenRead(file)) if (s.Read(b, 0, 20) < 20) return null;
            return b[0] == 'D' && b[1] == 'D' && b[2] == 'S' && b[3] == ' ' ? BitConverter.ToInt32(b, 16) : (int?)null;
        }
    }

    public sealed class ImageryException : Exception
    {
        public readonly bool Fatal, Missing;
        public ImageryException(string message, bool fatal = false, bool missing = false) : base(message) { Fatal = fatal; Missing = missing; }
    }

    public sealed class ImageryResult
    {
        public RgbaImage Texture;
        public double MissingFraction;
        public int Requests, Missing;
        public double MetresPerPixel;
    }

    public static class ImageryBuilder
    {
        /// <summary>Gets the images over a tile and warps them to an S x S texture (row 0 = north edge).</summary>
        public static async Task<ImageryResult> BuildAsync(ImageryService service, int tileX, int tileZ, int size, ImageryFetcher fetcher,
            CancellationToken ct, int referenceZoom = ImageryPlanner.DefaultReferenceZoom, Action<double> progress = null)
        {
            var foot = new TileFootprint(tileX, tileZ);
            var plan = ImageryPlanner.Plan(service, foot, referenceZoom, size);
            var (bx0, by0, bx1, by1) = plan.Box;
            var mosaic = new RgbaImage(bx1 - bx0, by1 - by0);
            int done = 0, missing = 0;
            using var gate = new SemaphoreSlim(4);
            var tasks = plan.Requests.Select(async r =>
            {
                await gate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    byte[] bytes;
                    try { bytes = await fetcher.FetchAsync(service, r, ct).ConfigureAwait(false); }
                    catch (ImageryException e) when (e.Missing) { Interlocked.Increment(ref missing); return; }
                    var img = ImageCodec.Decode(bytes);
                    lock (mosaic) Paste(mosaic, img, r, bx0, by0);
                }
                finally
                {
                    gate.Release();
                    progress?.Invoke(0.9 * Interlocked.Increment(ref done) / Math.Max(1, plan.Requests.Count));
                }
            }).ToList();
            await Task.WhenAll(tasks).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            var tex = Warp(mosaic, foot, plan.PixelZoom, bx0, by0, size, out double missingFraction);
            progress?.Invoke(1.0);
            return new ImageryResult { Texture = tex, MissingFraction = missingFraction, Requests = plan.Requests.Count, Missing = missing, MetresPerPixel = plan.MetresPerPixelHere };
        }

        /// <summary>Gets the images over a tile into the cache and makes nothing of them. Returns how many there are over the tile.</summary>
        public static async Task<int> FetchAsync(ImageryService service, int tileX, int tileZ, int size, ImageryFetcher fetcher, CancellationToken ct, int referenceZoom, Action<double> progress)
        {
            var plan = ImageryPlanner.Plan(service, new TileFootprint(tileX, tileZ), referenceZoom, size);
            int done = 0, there = 0;
            using var gate = new SemaphoreSlim(4);
            await Task.WhenAll(plan.Requests.Select(async r =>
            {
                await gate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    await fetcher.FetchAsync(service, r, ct).ConfigureAwait(false);
                    Interlocked.Increment(ref there);
                }
                catch (ImageryException e) when (e.Missing) { }
                finally
                {
                    gate.Release();
                    progress?.Invoke(Interlocked.Increment(ref done) / (double)Math.Max(1, plan.Requests.Count));
                }
            }).ToList()).ConfigureAwait(false);
            return there;
        }

        /// <summary>Copies an image into the mosaic at its place, dropping the crop border; resized first if the service sent another size.</summary>
        public static void Paste(RgbaImage mosaic, RgbaImage img, ImageryRequest r, int bx0, int by0)
        {
            if (img.Width != r.Width || img.Height != r.Height) img = ResizeNearest(img, r.Width, r.Height);
            for (int y = r.Crop; y < r.Height - r.Crop; y++)
            {
                int my = r.Top + y - by0;
                if (my < 0 || my >= mosaic.Height) continue;
                for (int x = r.Crop; x < r.Width - r.Crop; x++)
                {
                    int mx = r.Left + x - bx0;
                    if (mx < 0 || mx >= mosaic.Width) continue;
                    int s = (y * img.Width + x) * 4, d = (my * mosaic.Width + mx) * 4;
                    mosaic.Data[d] = img.Data[s]; mosaic.Data[d + 1] = img.Data[s + 1]; mosaic.Data[d + 2] = img.Data[s + 2];
                    mosaic.Data[d + 3] = img.Data[s + 3] == 0 ? (byte)0 : (byte)255;
                }
            }
        }

        static RgbaImage ResizeNearest(RgbaImage img, int w, int h)
        {
            var o = new RgbaImage(w, h);
            for (int y = 0; y < h; y++)
            {
                int sy = Math.Min(img.Height - 1, (int)((y + 0.5) * img.Height / h));
                for (int x = 0; x < w; x++)
                {
                    int sx = Math.Min(img.Width - 1, (int)((x + 0.5) * img.Width / w));
                    Buffer.BlockCopy(img.Data, (sy * img.Width + sx) * 4, o.Data, (y * w + x) * 4, 4);
                }
            }
            return o;
        }

        /// <summary>Texture pixel (i, j) centre = tile local (-1024 + (i + 0.5) * 2048 / S, 1024 - (j + 0.5) * 2048 / S).
        /// Pixels with no image become mid grey.</summary>
        public static RgbaImage Warp(RgbaImage mosaic, TileFootprint foot, int z, int bx0, int by0, int size, out double missingFraction)
        {
            var (nx, ny) = foot.Pixels(z);
            var tex = new RgbaImage(size, size);
            long miss = 0;
            Parallel.For(0, size, () => 0L, (j, _, local) =>
            {
                double v = (j + 0.5) / size;
                for (int i = 0; i < size; i++)
                {
                    double u = (i + 0.5) / size;
                    TileFootprint.Interpolate(nx, u, v, out double px);
                    TileFootprint.Interpolate(ny, u, v, out double py);
                    int o = (j * size + i) * 4;
                    if (mosaic.Sample(px - bx0, py - by0, out byte r, out byte g, out byte b))
                    { tex.Data[o] = r; tex.Data[o + 1] = g; tex.Data[o + 2] = b; }
                    else { tex.Data[o] = tex.Data[o + 1] = tex.Data[o + 2] = 128; local++; }
                    tex.Data[o + 3] = 255;
                }
                return local;
            }, local => Interlocked.Add(ref miss, local));
            missingFraction = miss / (double)((long)size * size);
            return tex;
        }
    }

    public enum ImageryFormat { Dds, Ace, Png }

    public static class ImageryTextures
    {
        public static ImageryFormat ParseFormat(string s) =>
            string.Equals(s, "ace", StringComparison.OrdinalIgnoreCase) ? ImageryFormat.Ace :
            string.Equals(s, "png", StringComparison.OrdinalIgnoreCase) ? ImageryFormat.Png : ImageryFormat.Dds;

        /// <summary>The route's TERRTEX folder (any case), created when missing.</summary>
        public static string TerrTexFolder(string routePath)
        {
            var found = Directory.Exists(routePath) ? Directory.GetDirectories(routePath).FirstOrDefault(d => string.Equals(Path.GetFileName(d), "TERRTEX", StringComparison.OrdinalIgnoreCase)) : null;
            if (found != null) return found;
            var path = Path.Combine(routePath, "TERRTEX");
            Directory.CreateDirectory(path);
            return path;
        }

        public static string BaseName(int tileX, int tileZ, string slug) => TerrainTile.NameOf(tileX, tileZ) + "_map_" + slug;

        /// <summary>The name the .t carries: .ace for .dds and .ace (ORTS loads the .dds when it is there, MSTS-style
        /// names stay valid), .png for png.</summary>
        public static string ShaderName(int tileX, int tileZ, string slug, ImageryFormat format) =>
            BaseName(tileX, tileZ, slug) + (format == ImageryFormat.Png ? ".png" : ".ace");

        public static string FileName(int tileX, int tileZ, string slug, ImageryFormat format) =>
            BaseName(tileX, tileZ, slug) + (format == ImageryFormat.Png ? ".png" : format == ImageryFormat.Ace ? ".ace" : ".dds");

        /// <summary>Saved textures of a tile (any service, any format), file names only.</summary>
        public static List<string> SavedFor(string terrTex, int tileX, int tileZ)
        {
            var prefix = TerrainTile.NameOf(tileX, tileZ) + "_map_";
            if (!Directory.Exists(terrTex)) return new List<string>();
            return Directory.GetFiles(terrTex).Select(Path.GetFileName)
                .Where(f => f.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && IsTextureExt(Path.GetExtension(f))).ToList();
        }

        /// <summary>Service slugs saved for a tile.</summary>
        public static List<string> SavedSlugs(string terrTex, int tileX, int tileZ)
        {
            var prefix = TerrainTile.NameOf(tileX, tileZ) + "_map_";
            return SavedFor(terrTex, tileX, tileZ).Select(f => Path.GetFileNameWithoutExtension(f).Substring(prefix.Length).ToLowerInvariant()).Distinct().ToList();
        }

        static bool IsTextureExt(string e) => string.Equals(e, ".dds", StringComparison.OrdinalIgnoreCase) || string.Equals(e, ".ace", StringComparison.OrdinalIgnoreCase) || string.Equals(e, ".png", StringComparison.OrdinalIgnoreCase);

        /// <summary>Writes the texture; an existing file is first renamed to <name>YYYYMMDD-HHMM.bak. Returns the backup path or null.</summary>
        public static string Write(RgbaImage img, string path, ImageryFormat format, string stamp = null)
        {
            ORE.Formats.RouteAccess.Demand(path);
            string backup = null;
            if (File.Exists(path))
            {
                stamp ??= DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture);
                backup = ORE.Formats.BackupStore.Copy(path, Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path) + Path.GetExtension(path).TrimStart('.') + stamp + ".bak")).Backup;
            }
            var tmp = path + ".part";
            switch (format)
            {
                case ImageryFormat.Ace: TextureWriters.WriteAceCompressed(img, tmp); break;
                case ImageryFormat.Png: ImageCodec.SavePng(img, tmp); break;
                default: TextureWriters.WriteDds(img, tmp); break;
            }
            File.Move(tmp, path, true);
            return backup;
        }
    }

    /// <summary>Imagery on terrain patches: one texture over the whole tile, each patch showing its 1/16 x 1/16 part.</summary>
    public static class ImageryPatches
    {
        public static bool IsImagery(string texture) => texture != null && texture.IndexOf("_map_", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>The imagery texture most patches of the tile show, or null.</summary>
        public static string CurrentImagery(TerrainTile tile)
        {
            var shaders = tile.Shaders();
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            int n = tile.PatchCount;
            for (int pz = 0; pz < n; pz++)
                for (int px = 0; px < n; px++)
                {
                    var p = tile.GetPatch(px, pz);
                    var t = p.ShaderIndex >= 0 && p.ShaderIndex < shaders.Count ? shaders[p.ShaderIndex].MainTexture : null;
                    if (IsImagery(t)) counts[t] = counts.TryGetValue(t, out var c) ? c + 1 : 1;
                }
            return counts.Count == 0 ? null : counts.OrderByDescending(kv => kv.Value).First().Key;
        }

        /// <summary>Puts the imagery uv mapping and texture on one patch (keeps the patch's detail texture, flags and place).</summary>
        public static void SetPatch(MstsTerrainStore.Snapshot undo, TerrainTile tile, int px, int pz, string texture, bool? microtex = null)
        {
            undo?.Keep(tile);
            var shaders = tile.Shaders();
            var p = tile.GetPatch(px, pz);
            var pattern = (p.ShaderIndex >= 0 && p.ShaderIndex < shaders.Count ? shaders[p.ShaderIndex] : shaders.FirstOrDefault())?.Clone()
                ?? new TerrainShader { Name = "DetailTerrain", TexSlots = { ("", 1, 0), ("microtex.ace", 1, 1) }, UvCalcs = { (1, 0, 0, 0), (1, 0, 0, 0) } };
            if (pattern.TexSlots.Count == 0) pattern.TexSlots.Add((texture, 1, 0));
            else pattern.TexSlots[0] = (texture, pattern.TexSlots[0].A, pattern.TexSlots[0].B);
            FitDetail(pattern, tile, microtex ?? HasMicrotex(tile));
            p.ShaderIndex = tile.UseShader(pattern);
            int n = tile.PatchCount;
            p.U0 = px / (float)n; p.V0 = pz / (float)n;
            p.DUX = 1f / tile.SampleCount; p.DUZ = 0;
            p.DVX = 0; p.DVZ = 1f / tile.SampleCount;
            tile.SetPatch(px, pz, p);
        }

        /// <summary>Repeats of the detail texture across one patch (32 * 16 per tile).</summary>
        public const int DetailPerPatch = 32;

        /// <summary>The detail texture repeats per width of the main texture. Imagery is one texture over the whole tile, so the
        /// tile's own value (made for a texture of one or a few patches) would stretch it into coarse grain.</summary>
        static void FitDetail(TerrainShader shader, TerrainTile tile, bool microtex)
        {
            int patchCount = tile.PatchCount;
            if (shader.TexSlots.Count < 2) shader.TexSlots.Add(("microtex.ace", 1, 1));   // Open Rails draws it even when it is not named
            if (shader.UvCalcs.Count == 0) shader.UvCalcs.Add((1, 0, 0, 0));
            if (shader.UvCalcs.Count < 2) shader.UvCalcs.Add((2, 0, 1, 0));
            if (microtex == shader.HasFlatDetail)
                shader.TexSlots[1] = (microtex ? tile.DetailTexture() : TerrainShader.FlatDetail, shader.TexSlots[1].A, shader.TexSlots[1].B);
            var c = shader.UvCalcs[1];
            shader.UvCalcs[1] = (c.A, c.B, c.C, BitConverter.SingleToInt32Bits(DetailPerPatch * patchCount));
        }

        /// <summary>False when the tile's imagery was laid without microtex (true for a tile without imagery).</summary>
        public static bool HasMicrotex(TerrainTile tile) => !tile.Shaders().Any(s => IsImagery(s.MainTexture) && s.HasFlatDetail)
            || Enumerable.Range(0, tile.PatchCount * tile.PatchCount).Select(k => tile.GetPatch(k % tile.PatchCount, k / tile.PatchCount).ShaderIndex).Distinct()
                .Select(i => i >= 0 && i < tile.Shaders().Count ? tile.Shaders()[i] : null).All(s => s == null || !IsImagery(s.MainTexture) || !s.HasFlatDetail);

        /// <summary>Writes the even grey texture to TERRTEX when it is not there (128 * 2 / 255 = no change in Open Rails' shader).</summary>
        public static void EnsureFlatDetail(string terrTex)
        {
            var path = Path.Combine(terrTex, TerrainShader.FlatDetail);
            if (File.Exists(path)) return;
            ORE.Formats.RouteAccess.Demand(path);
            var img = new RgbaImage(16, 16);
            for (int i = 0; i < img.Data.Length; i++) img.Data[i] = (byte)(i % 4 == 3 ? 255 : 128);
            TextureWriters.WriteAce(img, path);   // not compressed: DXT1 has no exact mid grey
        }

        /// <summary>Corrects the detail texture's size on imagery laid by an earlier version of ORE, and puts microtex on or off
        /// (null = as the tile has it). Returns patches changed.</summary>
        public static int FitDetail(MstsTerrainStore.Snapshot undo, TerrainTile tile, bool? microtex = null)
        {
            bool grain = microtex ?? HasMicrotex(tile);
            int n = tile.PatchCount, changed = 0;
            for (int pz = 0; pz < n; pz++)
                for (int px = 0; px < n; px++)
                {
                    var shaders = tile.Shaders();
                    var p = tile.GetPatch(px, pz);
                    if (p.ShaderIndex < 0 || p.ShaderIndex >= shaders.Count || !IsImagery(shaders[p.ShaderIndex].MainTexture)) continue;
                    var s = shaders[p.ShaderIndex].Clone();
                    FitDetail(s, tile, grain);
                    if (s.Key == shaders[p.ShaderIndex].Key) continue;
                    undo?.Keep(tile);
                    p.ShaderIndex = tile.UseShader(s);
                    tile.SetPatch(px, pz, p);
                    changed++;
                }
            return changed;
        }

        /// <summary>Lays imagery on the tile. When the tile already shows imagery, only the patches showing it change
        /// (painted patches stay) unless overwritePainted. Returns the patches changed.</summary>
        public static int Apply(MstsTerrainStore.Snapshot undo, TerrainTile tile, string texture, bool overwritePainted = false, bool? microtex = null)
        {
            var shaders = tile.Shaders();
            bool hasImagery = CurrentImagery(tile) != null, grain = microtex ?? HasMicrotex(tile);
            int n = tile.PatchCount, changed = 0;
            for (int pz = 0; pz < n; pz++)
                for (int px = 0; px < n; px++)
                {
                    var p = tile.GetPatch(px, pz);
                    var t = p.ShaderIndex >= 0 && p.ShaderIndex < shaders.Count ? shaders[p.ShaderIndex].MainTexture : null;
                    if (hasImagery && !overwritePainted && !IsImagery(t)) continue;
                    SetPatch(undo, tile, px, pz, texture, grain);
                    changed++;
                }
            return changed;
        }

        /// <summary>Puts the tile's imagery back on a patch painted with a classic texture. False when the tile has no imagery.</summary>
        public static bool Restore(MstsTerrainStore.Snapshot undo, TerrainTile tile, int px, int pz, string terrTex = null)
        {
            var texture = CurrentImagery(tile);
            if (texture == null && terrTex != null)
            {
                var saved = ImageryTextures.SavedFor(terrTex, tile.TileX, tile.TileZ).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
                if (saved != null) texture = Path.GetExtension(saved).Equals(".png", StringComparison.OrdinalIgnoreCase) ? saved : Path.ChangeExtension(saved, ".ace");
            }
            if (texture == null) return false;
            SetPatch(undo, tile, px, pz, texture);
            return true;
        }

        /// <summary>Repoints the patches showing imagery to another saved service's texture (no download). Returns patches changed.</summary>
        public static int UseSource(MstsTerrainStore.Snapshot undo, TerrainTile tile, string texture, bool? microtex = null)
        {
            bool grain = microtex ?? HasMicrotex(tile);
            int n = tile.PatchCount, changed = FitDetail(undo, tile, grain);
            var shaders = tile.Shaders();
            for (int pz = 0; pz < n; pz++)
                for (int px = 0; px < n; px++)
                {
                    var p = tile.GetPatch(px, pz);
                    var t = p.ShaderIndex >= 0 && p.ShaderIndex < shaders.Count ? shaders[p.ShaderIndex].MainTexture : null;
                    if (!IsImagery(t) || string.Equals(t, texture, StringComparison.OrdinalIgnoreCase)) continue;
                    var s = shaders[p.ShaderIndex].Clone();
                    s.TexSlots[0] = (texture, s.TexSlots[0].A, s.TexSlots[0].B);
                    FitDetail(s, tile, grain);
                    undo?.Keep(tile);
                    p.ShaderIndex = tile.UseShader(s);
                    tile.SetPatch(px, pz, p);
                    shaders = tile.Shaders();
                    changed++;
                }
            return changed;
        }
    }

    /// <summary>Whole-route imagery: textures are made in the background; each finished tile is handed to TileReady
    /// (the editor lays it on the patches with undo).</summary>
    public sealed class ImageryJob
    {
        public readonly ImageryService Service;
        public readonly string RoutePath, TerrTex;
        public readonly int Size;
        public readonly ImageryFormat Format;
        public readonly int ReferenceZoom;
        public bool Overwrite;
        public readonly List<(int X, int Z)> Tiles;

        public event Action<int, int, string, ImageryResult> TileReady;   // tileX, tileZ, shader texture name, result
        public event Action<string> Message;
        public event Action<int, int, double> Progress;                    // done, total, part of current tile

        public int Done, Skipped, Failed;
        /// <summary>Tiles that were tried and got no picture.</summary>
        public readonly System.Collections.Concurrent.ConcurrentDictionary<(int X, int Z), bool> FailedTiles = new System.Collections.Concurrent.ConcurrentDictionary<(int X, int Z), bool>();
        public volatile bool Paused;
        readonly CancellationTokenSource cancel = new CancellationTokenSource();
        public bool Cancelled => cancel.IsCancellationRequested;
        public readonly string CacheFolder;

        public ImageryJob(ImageryService service, string routePath, IEnumerable<(int X, int Z)> tiles, (int X, int Z) start,
            int size = 2048, ImageryFormat format = ImageryFormat.Dds, string cacheRoot = null, int referenceZoom = ImageryPlanner.DefaultReferenceZoom)
        {
            Service = service; RoutePath = routePath; Size = size; Format = format; ReferenceZoom = referenceZoom;
            TerrTex = ImageryTextures.TerrTexFolder(routePath);
            CacheFolder = ImageryFetcher.CacheFor(cacheRoot ?? DefaultCacheRoot, routePath, service);
            Tiles = Order(routePath, tiles, start);
        }

        public static string DefaultCacheRoot => Path.Combine(ProgramFolders.UserData, "Imagery");

        /// <summary>User 2026-12-21: largest .w first, smallest last, working outward from the start tile; tiles without .w last.</summary>
        public static List<(int X, int Z)> Order(string routePath, IEnumerable<(int X, int Z)> tiles, (int X, int Z) start)
        {
            var world = Directory.Exists(routePath) ? Directory.GetDirectories(routePath).FirstOrDefault(d => string.Equals(Path.GetFileName(d), "WORLD", StringComparison.OrdinalIgnoreCase)) : null;
            var sizes = new Dictionary<(int, int), long>();
            if (world != null)
                foreach (var f in Directory.GetFiles(world, "*.w"))
                    if (TryParseWorldName(Path.GetFileNameWithoutExtension(f), out int x, out int z)) sizes[(x, z)] = new FileInfo(f).Length;
            double Dist((int X, int Z) t) => Math.Sqrt((double)(t.X - start.X) * (t.X - start.X) + (double)(t.Z - start.Z) * (t.Z - start.Z));
            var list = tiles.Distinct().ToList();
            var withW = list.Where(t => sizes.ContainsKey(t)).OrderByDescending(t => sizes[t]).ThenBy(Dist).ToList();
            var without = list.Where(t => !sizes.ContainsKey(t)).OrderBy(Dist).ToList();
            return withW.Concat(without).ToList();
        }

        /// <summary>w-012308+014105 -> (-12308, 14105).</summary>
        public static bool TryParseWorldName(string name, out int x, out int z)
        {
            x = z = 0;
            if (name == null || name.Length != 15 || char.ToLowerInvariant(name[0]) != 'w') return false;
            return int.TryParse(name.Substring(1, 7), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out x)
                && int.TryParse(name.Substring(8, 7), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out z);
        }

        public void Cancel() => cancel.Cancel();

        public Task RunAsync() => Task.Run(async () =>
        {
            using var fetcher = new ImageryFetcher(CacheFolder);
            var record = new ImageryRecord(CacheFolder);
            var settings = ImageryRecord.Settings(Service, Size, ReferenceZoom);
            for (int k = 0; k < Tiles.Count; k++)
            {
                while (Paused && !cancel.IsCancellationRequested) await Task.Delay(200).ConfigureAwait(false);
                if (cancel.IsCancellationRequested) break;
                var (tx, tz) = Tiles[k];
                var file = Path.Combine(TerrTex, ImageryTextures.FileName(tx, tz, Service.Slug, Format));
                var shaderName = ImageryTextures.ShaderName(tx, tz, Service.Slug, Format);
                try
                {
                    if (!Overwrite && record.IsCurrent(file, settings, Size))
                    {
                        Skipped++;
                        TileReady?.Invoke(tx, tz, shaderName, null);
                        Progress?.Invoke(k + 1, Tiles.Count, 0);
                        continue;
                    }
                    int kk = k;
                    var result = await ImageryBuilder.BuildAsync(Service, tx, tz, Size, fetcher, cancel.Token, ReferenceZoom, f => Progress?.Invoke(kk, Tiles.Count, f)).ConfigureAwait(false);
                    if (result.MissingFraction > 0.999)
                    {
                        Failed++;
                        FailedTiles[(tx, tz)] = true;
                        Message?.Invoke($"{TerrainTile.NameOf(tx, tz)} ({tx} {tz}): {Service.Name} has no imagery here.");
                    }
                    else
                    {
                        var backup = ImageryTextures.Write(result.Texture, file, Format);
                        record.Add(file, settings);
                        Done++;
                        result.Texture = null;
                        Message?.Invoke($"{tx} {tz}: {Path.GetFileName(file)} ({result.Requests} images, {result.MetresPerPixel:0.00} m/px source" +
                                        (result.MissingFraction > 0.001 ? $", {result.MissingFraction:P0} without imagery" : "") + (backup != null ? ", old file kept as " + Path.GetFileName(backup) : "") + ")");
                        TileReady?.Invoke(tx, tz, shaderName, result);
                    }
                }
                catch (OperationCanceledException) when (cancel.IsCancellationRequested) { break; }
                catch (ImageryException e) when (e.Fatal)
                {
                    Failed++;
                    Message?.Invoke(e.Message + " Stopped.");
                    break;
                }
                catch (Exception e)
                {
                    Failed++;
                    FailedTiles[(tx, tz)] = true;
                    Message?.Invoke($"{tx} {tz}: {e.Message}");
                }
                Progress?.Invoke(k + 1, Tiles.Count, 0);
            }
            Message?.Invoke($"Imagery {(cancel.IsCancellationRequested ? "cancelled" : "finished")}: {Done} made, {Skipped} already there with these settings, {Failed} failed; " +
                            $"{fetcher.Downloaded} images downloaded ({fetcher.BytesDownloaded / 1048576.0:0.0} MB), {fetcher.FromCache} from cache.");
        });
    }
}
