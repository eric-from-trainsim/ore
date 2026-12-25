// ORE - Other Route Editor
// File: Imagery/MapTiles.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-23 11:41 UTC  Created (user 2026-12-23: pick a new route's place on an OpenStreetMap world map; OpenRailwayMap as a
//                         map option). MapViewport is the arithmetic of a map on the screen (centre, zoom, pan, zoom at the
//                         pointer, visible tiles). MapTileSource gets one tile at a time for what is on the screen, two requests
//                         at once, with a disk cache: a tile is kept 7 days, then asked for again only if it changed. A server
//                         that refuses or fails is left alone for a while. RailwayMap holds OpenRailwayMap's address and lays
//                         its transparent lines over a tile of the 3D map overlay. Both servers forbid bulk downloads, so
//                         nothing is fetched ahead.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using ORE.Geo;

namespace ORE.Imagery
{
    /// <summary>A Web Mercator map in a window: which place is where, at which zoom.</summary>
    public sealed class MapViewport
    {
        public const int MinZoom = 1, MaxZoom = 19;
        public int Zoom { get; private set; } = 2;
        public int Width { get; private set; } = 1;
        public int Height { get; private set; } = 1;
        /// <summary>Map pixel at the middle of the window, at the current zoom.</summary>
        double CentreX = MercatorPixels.World(2) / 2, CentreY = MercatorPixels.World(2) / 2;

        public LatLon Centre => new LatLon(MercatorPixels.Lat(CentreY, Zoom), MercatorPixels.Lon(CentreX, Zoom));

        public void Resize(int width, int height) { Width = Math.Max(1, width); Height = Math.Max(1, height); Keep(); }

        public void Show(LatLon place, int zoom)
        {
            Zoom = Math.Max(MinZoom, Math.Min(MaxZoom, zoom));
            CentreX = MercatorPixels.X(place.Lon, Zoom);
            CentreY = MercatorPixels.Y(place.Lat, Zoom);
            Keep();
        }

        public void Pan(double dx, double dy) { CentreX -= dx; CentreY -= dy; Keep(); }

        /// <summary>Zooms by whole steps; the place under the given window point stays there.</summary>
        public void ZoomAt(double x, double y, int steps)
        {
            var zoom = Math.Max(MinZoom, Math.Min(MaxZoom, Zoom + steps));
            if (zoom == Zoom) return;
            var scale = Math.Pow(2, zoom - Zoom);
            double offX = x - Width / 2.0, offY = y - Height / 2.0;
            CentreX = (CentreX + offX) * scale - offX;
            CentreY = (CentreY + offY) * scale - offY;
            Zoom = zoom;
            Keep();
        }

        /// <summary>The map goes round in longitude and stops at its north and south edge.</summary>
        void Keep()
        {
            var world = MercatorPixels.World(Zoom);
            CentreX -= Math.Floor(CentreX / world) * world;
            CentreY = world <= Height ? world / 2 : Math.Max(Height / 2.0, Math.Min(world - Height / 2.0, CentreY));
        }

        public LatLon PlaceAt(double x, double y)
        {
            var world = MercatorPixels.World(Zoom);
            double mx = CentreX + x - Width / 2.0, my = Math.Max(0, Math.Min(world, CentreY + y - Height / 2.0));
            mx -= Math.Floor(mx / world) * world;
            return new LatLon(MercatorPixels.Lat(my, Zoom), MercatorPixels.Lon(mx, Zoom));
        }

        /// <summary>Window point of a place: the copy of the world nearest the middle of the window.</summary>
        public (double X, double Y) PointOf(LatLon place)
        {
            var world = MercatorPixels.World(Zoom);
            var dx = MercatorPixels.X(place.Lon, Zoom) - CentreX;
            dx -= Math.Round(dx / world) * world;
            return (dx + Width / 2.0, MercatorPixels.Y(place.Lat, Zoom) - CentreY + Height / 2.0);
        }

        /// <summary>The tiles in the window with the window point of their corner, nearest the middle first.</summary>
        public List<(int X, int Y, double Left, double Top)> Tiles()
        {
            var n = 1 << Zoom;
            double left = CentreX - Width / 2.0, top = CentreY - Height / 2.0;
            var list = new List<(int X, int Y, double Left, double Top)>();
            for (var ty = Math.Max(0, (int)Math.Floor(top / 256)); ty <= Math.Min(n - 1, (int)Math.Floor((top + Height - 1) / 256)); ty++)
                for (var tx = (int)Math.Floor(left / 256); tx <= (int)Math.Floor((left + Width - 1) / 256); tx++)
                    list.Add((((tx % n) + n) % n, ty, tx * 256 - left, ty * 256 - top));
            return list.OrderBy(t => Math.Abs(t.Left + 128 - Width / 2.0) + Math.Abs(t.Top + 128 - Height / 2.0)).ToList();
        }
    }

    /// <summary>Map tiles of one server for the tiles on the screen.</summary>
    public sealed class MapTileSource : IDisposable
    {
        public static readonly TimeSpan KeepFor = TimeSpan.FromDays(7);
        readonly ImageryService Service;
        readonly string Folder;
        readonly HttpClient Http;
        readonly SemaphoreSlim Gate = new SemaphoreSlim(2);
        readonly ConcurrentDictionary<(int, int, int), bool> None = new ConcurrentDictionary<(int, int, int), bool>();
        readonly object Lock = new object();
        DateTime PausedUntil = DateTime.MinValue;
        int Failures;

        /// <summary>Why tiles are missing just now, or null.</summary>
        public string Problem { get; private set; }

        public MapTileSource(ImageryService service, string cacheRoot)
        {
            Service = service;
            Folder = Path.Combine(cacheRoot, "WorldMap", service.Slug);
            Http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            Http.DefaultRequestHeaders.UserAgent.ParseAdd("ORE-route-editor/1.0");
        }

        public string PathOf(int z, int x, int y) => Path.Combine(Folder, "z" + z, x + "_" + y + ".img");

        /// <summary>The tile's picture file, or null when there is none now (see Problem).</summary>
        public async Task<byte[]> GetAsync(int z, int x, int y, CancellationToken ct)
        {
            if (None.ContainsKey((z, x, y))) return null;
            var path = PathOf(z, x, y);
            var kept = Read(path, out var written);
            if (kept != null && DateTime.UtcNow - written < KeepFor) return kept;
            if (Paused) return kept;
            await Gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                ct.ThrowIfCancellationRequested();
                if (Paused) return kept;
                using var request = new HttpRequestMessage(HttpMethod.Get, Service.TileUrl(x, y, z));
                if (kept != null) request.Headers.IfModifiedSince = new DateTimeOffset(written, TimeSpan.Zero);
                using var response = await Http.SendAsync(request, ct).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.NotModified && kept != null) { Good(); Touch(path); return kept; }
                if (response.StatusCode == HttpStatusCode.NotFound) { Good(); None[(z, x, y)] = true; return kept; }
                if (!response.IsSuccessStatusCode)
                {
                    var status = (int)response.StatusCode;
                    var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(60);
                    // Too many requests, or refused: stop asking at once. Other errors: after a few.
                    Bad("HTTP " + status, status == 429 || status == 403 ? wait : (TimeSpan?)null);
                    return kept;
                }
                var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                if (!ImageCodec.LooksLikeImage(bytes)) { Bad("the answer is not a picture", null); return kept; }
                Good();
                Write(path, bytes);
                return bytes;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception error) when (error is HttpRequestException || error is OperationCanceledException || error is IOException) { Bad(error is OperationCanceledException ? "no answer in 15 s" : error.Message, null); return kept; }
            finally { Gate.Release(); }
        }

        bool Paused { get { lock (Lock) return DateTime.UtcNow < PausedUntil; } }

        void Good() { lock (Lock) { Failures = 0; Problem = null; } }

        void Bad(string why, TimeSpan? pause)
        {
            lock (Lock)
            {
                Failures++;
                Problem = Service.Name + ": " + why;
                if (pause == null && Failures < 3) return;
                PausedUntil = DateTime.UtcNow + (pause ?? TimeSpan.FromSeconds(30));
                Failures = 0;
            }
        }

        static byte[] Read(string path, out DateTime written)
        {
            written = DateTime.MinValue;
            try
            {
                if (!File.Exists(path)) return null;
                var bytes = File.ReadAllBytes(path);
                written = File.GetLastWriteTimeUtc(path);
                return ImageCodec.LooksLikeImage(bytes) ? bytes : null;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { return null; }
        }

        // The cache is a help only: a tile that can't be stored is shown all the same.
        static void Write(string path, byte[] bytes)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var part = path + "." + Guid.NewGuid().ToString("N") + ".part";
                File.WriteAllBytes(part, bytes);
                File.Move(part, path, true);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { }
        }

        static void Touch(string path)
        {
            try { File.SetLastWriteTimeUtc(path, DateTime.UtcNow); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { }
        }

        public void Dispose() => Http.Dispose();
    }

    /// <summary>OpenRailwayMap: railway lines of the world on transparent tiles (512 px pictures of 256 px map tiles).</summary>
    public static class RailwayMap
    {
        public const int MinZoom = 2;
        public const string OsmCredit = "\u00A9 OpenStreetMap contributors";
        public const string Credit = "Railways: OpenRailwayMap, CC-BY-SA 2.0";

        public static ImageryService Service => new ImageryService { Name = "OpenRailwayMap", Url = "https://tiles.openrailwaymap.org/standard/{z}/{x}/{y}.png", SizeLimit = 256, Use = ImageryUse.Overlay };

        public static ImageryService OpenStreetMap => ImageryServiceStore.Presets().First(s => s.Use == ImageryUse.Overlay);

        /// <summary>The railway lines over an MSTS tile as a size x size picture, colours multiplied by their alpha, north row first.</summary>
        public static async Task<RgbaImage> LinesAsync(int tileX, int tileZ, int size, ImageryFetcher fetcher, int zoom, CancellationToken ct)
        {
            var service = Service;
            var foot = new TileFootprint(tileX, tileZ);
            var plan = ImageryPlanner.Plan(service, foot, zoom);
            // The 512 px pictures are one zoom level finer than their tile numbers say.
            var fine = zoom + 1;
            var (x0, y0, x1, y1) = foot.Box(fine);
            var mosaic = new RgbaImage(x1 - x0, y1 - y0);
            using var gate = new SemaphoreSlim(2);
            await Task.WhenAll(plan.Requests.Select(async request =>
            {
                await gate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    byte[] bytes;
                    try { bytes = await fetcher.FetchAsync(service, request, ct).ConfigureAwait(false); }
                    catch (ImageryException e) when (e.Missing) { return; }
                    var picture = ImageCodec.Decode(bytes);
                    lock (mosaic) Lay(mosaic, picture, request.Left * 2 - x0, request.Top * 2 - y0, 512);
                }
                finally { gate.Release(); }
            })).ConfigureAwait(false);

            var (nx, ny) = foot.Pixels(fine);
            var lines = new RgbaImage(size, size);
            for (var j = 0; j < size; j++)
                for (var i = 0; i < size; i++)
                {
                    TileFootprint.Interpolate(nx, (i + 0.5) / size, (j + 0.5) / size, out var px);
                    TileFootprint.Interpolate(ny, (i + 0.5) / size, (j + 0.5) / size, out var py);
                    double fx = px - x0 - 0.5, fy = py - y0 - 0.5;
                    int ix = (int)Math.Floor(fx), iy = (int)Math.Floor(fy);
                    if (ix < 0 || iy < 0 || ix + 1 >= mosaic.Width || iy + 1 >= mosaic.Height) continue;
                    double tx = fx - ix, ty = fy - iy;
                    int a = (iy * mosaic.Width + ix) * 4, b = a + 4, c = a + mosaic.Width * 4, d = c + 4, o = (j * size + i) * 4;
                    for (var k = 0; k < 4; k++)
                        lines.Data[o + k] = (byte)Math.Round((mosaic.Data[a + k] * (1 - tx) + mosaic.Data[b + k] * tx) * (1 - ty) + (mosaic.Data[c + k] * (1 - tx) + mosaic.Data[d + k] * tx) * ty);
                }
            return lines;
        }

        /// <summary>Copies a picture to its place, side x side pixels, with its colours multiplied by their alpha.</summary>
        static void Lay(RgbaImage mosaic, RgbaImage picture, int left, int top, int side)
        {
            for (var y = Math.Max(0, -top); y < side && top + y < mosaic.Height; y++)
                for (var x = Math.Max(0, -left); x < side && left + x < mosaic.Width; x++)
                {
                    int s = (y * picture.Height / side * picture.Width + x * picture.Width / side) * 4, d = ((top + y) * mosaic.Width + left + x) * 4;
                    int alpha = picture.Data[s + 3];
                    for (var k = 0; k < 3; k++) mosaic.Data[d + k] = (byte)((picture.Data[s + k] * alpha + 127) / 255);
                    mosaic.Data[d + 3] = (byte)alpha;
                }
        }

        /// <summary>Lays the lines over a map picture of the same size.</summary>
        public static void Over(RgbaImage map, RgbaImage lines)
        {
            for (var o = 0; o < map.Data.Length; o += 4)
            {
                int rest = 255 - lines.Data[o + 3];
                for (var k = 0; k < 4; k++) map.Data[o + k] = (byte)Math.Min(255, lines.Data[o + k] + (map.Data[o + k] * rest + 127) / 255);
            }
        }
    }
}
