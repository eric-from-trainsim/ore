// ORE - Other Route Editor
// File: Osm/OsmDownload.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// EXPERIMENTAL-OSM: OpenStreetMap track and forests.
//
// Change history:
//   2026-12-27 15:05 UTC  Created (user: is there no service to pull the map file from?). Downloads the map data of some tiles from an Overpass service
//                         (setting osmDataService), only the kinds ORE reads, into UserData\OpenStreetMap as an .osm file. One request per click;
//                         An address with {minlat} {minlon} {maxlat} {maxlon} is asked for that box as it is. openstreetmap.org's own servers ask programs not to download from them, so they are not used.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ORE.Imagery;

namespace ORE.Osm
{
    /// <summary>Map data of some tiles from an Overpass service. Problems come as exceptions with a text for the user.</summary>
    public static class OsmDownload
    {
        /// <summary>The box round the tiles may be this many tiles at most.</summary>
        public const int MostTiles = 64;
        const long MostBytes = 300L * 1024 * 1024;
        /// <summary>Lines are fetched this far beyond the tiles, so that track goes on over the border (m).</summary>
        const double Margin = 300;
        /// <summary>A busy service asks to wait 10 seconds before the next request; it gets longer each time.</summary>
        static readonly TimeSpan[] Waits = new[] { 10, 15, 25, 40, 60 }.Select(s => TimeSpan.FromSeconds(s)).ToArray();

        /// <summary>Map data that was downloaded for the same tiles is used again for this long, to spare the service.</summary>
        static readonly TimeSpan KeepFor = TimeSpan.FromDays(7);

        static (int West, int South, int East, int North) Around(IList<(int X, int Z)> tiles) => (tiles.Min(t => t.X), tiles.Min(t => t.Z), tiles.Max(t => t.X), tiles.Max(t => t.Z));

        public static int TilesIn(IList<(int X, int Z)> tiles) { var (w, s, e, n) = Around(tiles); return (e - w + 1) * (n - s + 1); }

        /// <summary>South, west, north and east in degrees, round the tiles and the margin.</summary>
        public static (double S, double W, double N, double E) Box(IList<(int X, int Z)> tiles)
        {
            var (west, south, east, north) = Around(tiles);
            const double Half = 1024 + Margin;
            var places = new[] { ImageryOffset.PlaceOf(west, south, -Half, -Half), ImageryOffset.PlaceOf(west, north, -Half, Half), ImageryOffset.PlaceOf(east, south, Half, -Half), ImageryOffset.PlaceOf(east, north, Half, Half) };
            return (places.Min(p => p.Lat), places.Min(p => p.Lon), places.Max(p => p.Lat), places.Max(p => p.Lon));
        }

        /// <summary>The kinds OsmFile reads, with the points and outlines they need.</summary>
        public static string Query(IList<(int X, int Z)> tiles)
        {
            var (s, w, n, e) = Box(tiles);
            const string Natural = "[natural~\"^(wood|scrub|water)$\"]", Landuse = "[landuse~\"^(forest|reservoir|basin)$\"]", Area = "relation[type=multipolygon]";
            return string.Format(CultureInfo.InvariantCulture, "[out:xml][timeout:90][bbox:{0:0.000000},{1:0.000000},{2:0.000000},{3:0.000000}];", s, w, n, e)
                + "(way[railway~\"^(rail|light_rail|narrow_gauge|preserved|disused)$\"];way[highway];way[waterway~\"^(river|canal|stream|ditch|drain|riverbank)$\"];way[building];"
                + "way" + Natural + ";way" + Landuse + ";" + Area + Natural + ";" + Area + Landuse + ";" + Area + "[waterway=riverbank];" + Area + "[building];);(._;>;);out;";
        }

        public static string FileFor(string folder, IList<(int X, int Z)> tiles)
        {
            var (w, s, e, n) = Around(tiles);
            return Path.Combine(folder, string.Format(CultureInfo.InvariantCulture, w == e && s == n ? "tile {0} {1}{4}.osm" : "tiles {0} {1} to {2} {3}{4}.osm", w, s, e, n, ImageryOffset.FileTag));
        }

        /// <summary>The file with the map data of the tiles. Fresh = downloaded now, not kept from before.</summary>
        public static async Task<(string Path, bool Fresh)> Get(string service, IList<(int X, int Z)> tiles, string folder, CancellationToken stop, TimeSpan? timeout = null, TimeSpan[] waits = null)
        {
            waits = waits ?? Waits;
            if (TilesIn(tiles) > MostTiles) throw new InvalidDataException("the area is too large, " + MostTiles + " tiles at most");
            var path = FileFor(folder, tiles);
            if (File.Exists(path) && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < KeepFor) return (path, false);
            if (!Uri.TryCreate((service ?? "").Trim(), UriKind.Absolute, out var address) || address.Scheme != "https" && address.Scheme != "http")
                throw new InvalidDataException("the address of the map data service in Settings > Services is not a web address");
            // A service that takes the box in its address gives all it has; an Overpass service is told what ORE reads.
            var boxed = ServiceAddresses.Has(service, "{minlat}");
            if (boxed)
            {
                var (s, w, n, e) = Box(tiles);
                string F(double v) => ServiceAddresses.Number(v, "0.000000");
                address = new Uri(ServiceAddresses.Fill(service.Trim(), ("{minlat}", F(s)), ("{minlon}", F(w)), ("{minlong}", F(w)), ("{maxlat}", F(n)), ("{maxlon}", F(e)), ("{maxlong}", F(e))));
            }
            Directory.CreateDirectory(folder);
            var part = path + ".part";
            try
            {
                using (var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan })
                using (var limit = CancellationTokenSource.CreateLinkedTokenSource(stop))
                {
                    limit.CancelAfter(timeout ?? TimeSpan.FromMinutes(5));
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("ORE-route-editor/1.0");
                    try
                    {
                        for (var turn = 0; ; turn++)
                        {
                            using (var request = boxed ? new HttpRequestMessage(HttpMethod.Get, address) : new HttpRequestMessage(HttpMethod.Post, address) { Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["data"] = Query(tiles) }) })
                            using (var answer = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false))
                            {
                                if (answer.StatusCode == HttpStatusCode.TooManyRequests || answer.StatusCode == HttpStatusCode.GatewayTimeout || answer.StatusCode == HttpStatusCode.ServiceUnavailable)
                                {
                                    if (turn >= waits.Length) throw new InvalidDataException(address.Host + " is busy (" + (int)answer.StatusCode + "): try again in a few minutes, or with fewer tiles");
                                }
                                else if (!answer.IsSuccessStatusCode) throw new InvalidDataException(address.Host + " refused the request (" + (int)answer.StatusCode + ")");
                                else
                                {
                                    using (var from = await answer.Content.ReadAsStreamAsync().ConfigureAwait(false))
                                    using (var to = File.Create(part))
                                    {
                                        var buffer = new byte[81920]; long all = 0; int read;
                                        while ((read = await from.ReadAsync(buffer, 0, buffer.Length, limit.Token).ConfigureAwait(false)) > 0)
                                        {
                                            if ((all += read) > MostBytes) throw new InvalidDataException("more than 300 MB of map data: take fewer tiles");
                                            await to.WriteAsync(buffer, 0, read, limit.Token).ConfigureAwait(false);
                                        }
                                    }
                                    break;
                                }
                            }
                            await Task.Delay(waits[turn], limit.Token).ConfigureAwait(false);
                        }
                    }
                    catch (OperationCanceledException) when (!stop.IsCancellationRequested) { throw new InvalidDataException(address.Host + " did not answer in time: try again later, or with fewer tiles"); }
                    catch (HttpRequestException error) { throw new InvalidDataException(address.Host + " can't be reached: " + (error.InnerException ?? error).Message, error); }
                }
                // A request that ran out of time or memory there still comes as a success, with a remark at the end and part of the data.
                var remark = Remark(part);
                if (remark != null) throw new InvalidDataException("the service stopped (" + remark + "): try again later, or with fewer tiles");
                File.Move(part, path, true);
                return (path, true);
            }
            finally { try { File.Delete(part); } catch (IOException) { } }
        }

        /// <summary>What went wrong according to the end of the file, null when it is whole.</summary>
        static string Remark(string path)
        {
            using (var file = File.OpenRead(path))
            {
                file.Seek(-Math.Min(file.Length, 4096), SeekOrigin.End);
                using (var reader = new StreamReader(file, Encoding.UTF8))
                {
                    var end = reader.ReadToEnd();
                    var at = end.LastIndexOf("<remark>", StringComparison.OrdinalIgnoreCase);
                    if (at >= 0)
                    {
                        var text = end.Substring(at + 8); var to = text.IndexOf("</remark>", StringComparison.OrdinalIgnoreCase);
                        return WebUtility.HtmlDecode(to < 0 ? text : text.Substring(0, to)).Trim();
                    }
                    return end.TrimEnd().EndsWith("</osm>", StringComparison.OrdinalIgnoreCase) || end.TrimEnd().EndsWith("/>", StringComparison.Ordinal) ? null : "the answer is not whole map data";
                }
            }
        }
    }
}
