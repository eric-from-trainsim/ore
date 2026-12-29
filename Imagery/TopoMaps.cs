// ORE - Other Route Editor
// File: Imagery/TopoMaps.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-29 14:26 UTC  Created (user: USGS historical topo maps like the street map). The list of all scanned sheets (setting
//                         topoIndexService, 17 MB, fetched once and again after 180 days), the sheets of a place, the scale and year
//                         chosen for the route (ORE-route.ini, section TopoMaps), and the picture of one tile put together from the
//                         sheets. A sheet is fetched when it is first shown, one at a time, and kept in the imagery cache.
//   2026-12-29 14:45 UTC  User: the old sheets are off, so they can be moved: an offset for one sheet or for all, kept in ORE-route.ini (Move, OffsetOf, Shown).

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ORE.Formats;
using ORE.Geo;

namespace ORE.Imagery
{
    /// <summary>One scanned map. The box is in the sheet's own latitude / longitude: the drawn map without its paper margin.</summary>
    public sealed class TopoSheet
    {
        public int Scale, Year;
        public double West, South, East, North;
        public string Name, Url;
        /// <summary>Without contour lines.</summary>
        public bool Planimetric;
        /// <summary>The number the scan carries; a later scan or printing of the same map has a higher one.</summary>
        public long Scan;
        public bool Covers(LatLon p) => p.Lat >= South && p.Lat <= North && p.Lon >= West && p.Lon <= East;
        public string FileName => Uri.UnescapeDataString(Url.Substring(Url.LastIndexOf('/') + 1));
    }

    public static class TopoMaps
    {
        public const string Credit = "USGS Historical Topographic Map Collection";
        /// <summary>Years that stand for the newest and the oldest sheet of a place.</summary>
        public const int Newest = 9999, Oldest = 0;
        const string Section = "TopoMaps";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // ---------------------------------------------------------------- what the route shows

        static volatile Tuple<int, int> choice = Tuple.Create(24000, Newest);
        static int version;
        public static (int Scale, int Year) Choice => (choice.Item1, choice.Item2);
        /// <summary>Goes up when another scale or year is chosen.</summary>
        public static int Version => Volatile.Read(ref version);

        // ---------------------------------------------------------------- where the sheets lie

        /// <summary>Metres to the east and north a sheet is moved by. The old scans are off by different amounts, so each may have its own.</summary>
        public const double MostOffset = 1500;
        const string EverySheet = "*";
        static volatile Dictionary<string, (double E, double N)> offsets = new Dictionary<string, (double E, double N)>(StringComparer.OrdinalIgnoreCase);
        static string KeyOf(TopoSheet sheet) => sheet?.FileName ?? EverySheet;

        /// <summary>The sheet's own offset, else the one for all sheets.</summary>
        public static (double E, double N) OffsetOf(TopoSheet sheet) => offsets.TryGetValue(KeyOf(sheet), out var own) || offsets.TryGetValue(EverySheet, out own) ? own : (0, 0);
        public static bool HasOwnOffset(TopoSheet sheet) => sheet != null && offsets.ContainsKey(KeyOf(sheet));

        /// <summary>Moves one sheet, or all sheets when it is null (then also the ones with an offset of their own). own false = the sheet goes by the offset for all again.</summary>
        public static void Move(string routePath, TopoSheet sheet, double east, double north, bool own = true)
        {
            east = Math.Round(Math.Max(-MostOffset, Math.Min(MostOffset, east)), 2); north = Math.Round(Math.Max(-MostOffset, Math.Min(MostOffset, north)), 2);
            var next = new Dictionary<string, (double E, double N)>(sheet == null ? new Dictionary<string, (double E, double N)>() : offsets, StringComparer.OrdinalIgnoreCase);
            if (sheet == null && east == 0 && north == 0) { }
            else if (own) next[KeyOf(sheet)] = (east, north);
            else next.Remove(KeyOf(sheet));
            offsets = next;
            Interlocked.Increment(ref version);
            Keep(routePath);
        }

        static void Keep(string routePath)
        {
            if (routePath == null || RouteAccess.ReadOnly) return;
            var lines = new List<string> { "scale = " + choice.Item1.ToString(Inv), "year = " + choice.Item2.ToString(Inv) };
            foreach (var o in offsets.OrderBy(o => o.Key, StringComparer.OrdinalIgnoreCase)) lines.Add("offset " + o.Key + " = " + o.Value.E.ToString("0.##", Inv) + " " + o.Value.N.ToString("0.##", Inv));
            RoutePreferences.Update(routePath, prefs => prefs.Set(Section, lines));
        }

        /// <summary>The sheet that is drawn at a place, or null: none there, or the list is not read yet (then problem may tell why).</summary>
        public static TopoSheet Shown(string cacheRoot, LatLon place, out bool known, out string problem)
        {
            known = At(cacheRoot, place, out problem) != null;
            var now = region;
            if (!known || now == null) return null;
            var datum = OldDatum.Of(4267, place.Lon);
            MstsGeo.LatLonToWorld(place, out var x, out var z);
            foreach (var sheet in InOrder(now.Sheets, choice.Item1, choice.Item2))
            {
                var o = OffsetOf(sheet);
                if (sheet.Covers(datum.FromToday(MstsGeo.WorldToLatLon(x - o.E, z - o.N)))) return sheet;
            }
            return null;
        }

        /// <summary>Takes over the route's choice (1:24,000, newest, when it has none) and offsets.</summary>
        public static void Open(string routePath)
        {
            int scale = 24000, year = Newest;
            var moved = new Dictionary<string, (double E, double N)>(StringComparer.OrdinalIgnoreCase);
            if (routePath != null && RoutePreferences.Exists(routePath))
                foreach (var line in RoutePreferences.Read(routePath).Get(Section))
                {
                    var eq = line.LastIndexOf('=');
                    if (eq > 7 && line.StartsWith("offset ", StringComparison.OrdinalIgnoreCase))
                    {
                        var parts = line.Substring(eq + 1).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length == 2 && double.TryParse(parts[0], NumberStyles.Float, Inv, out var e) && double.TryParse(parts[1], NumberStyles.Float, Inv, out var n) && Math.Abs(e) <= MostOffset && Math.Abs(n) <= MostOffset)
                            moved[line.Substring(7, eq - 7).Trim()] = (e, n);
                        continue;
                    }
                    if (eq <= 0 || !int.TryParse(line.Substring(eq + 1).Trim(), NumberStyles.Integer, Inv, out var value) || value < 0) continue;
                    var key = line.Substring(0, eq).Trim();
                    if (key.Equals("scale", StringComparison.OrdinalIgnoreCase) && value > 0) scale = value;
                    else if (key.Equals("year", StringComparison.OrdinalIgnoreCase)) year = value;
                }
            choice = Tuple.Create(scale, year); offsets = moved;
            Interlocked.Increment(ref version);
        }

        /// <summary>Another scale or year; kept in the route's ORE-route.ini unless the route is open read-only.</summary>
        public static void Choose(string routePath, int scale, int year)
        {
            if (choice.Item1 == scale && choice.Item2 == year) return;
            choice = Tuple.Create(scale, year);
            Interlocked.Increment(ref version);
            Keep(routePath);
        }

        public static string ScaleText(int scale) => "1:" + scale.ToString("#,0", Inv);
        public static string Describe((int Scale, int Year) c) => ScaleText(c.Scale) + (c.Year == Newest ? ", newest" : c.Year == Oldest ? ", oldest" : ", " + c.Year.ToString(Inv));

        // ---------------------------------------------------------------- the list of sheets

        const double Reach = 1.5;   // degrees round the place whose sheets are kept in memory
        static readonly TimeSpan KeepFor = TimeSpan.FromDays(180);
        static readonly SemaphoreSlim ListGate = new SemaphoreSlim(1);
        static volatile Region region;
        static volatile string listProblem;
        static long listAgain;   // Environment.TickCount64
        static volatile Task<bool> listLoading;

        sealed class Region { public LatLon Middle; public string Folder, Service; public List<TopoSheet> Sheets; public bool Holds(LatLon p) => Math.Abs(p.Lat - Middle.Lat) < Reach / 2 && Math.Abs(p.Lon - Middle.Lon) < Reach / 2; }

        public static string FolderIn(string cacheRoot) => Path.Combine(cacheRoot, "Topo");

        /// <summary>The sheets that show a place, or null while the list is being read. Problem = why there is no list, else null.</summary>
        public static List<TopoSheet> At(string cacheRoot, LatLon place, out string problem)
        {
            problem = null;
            var now = region;
            if (now != null && now.Folder == cacheRoot && now.Service == ServiceAddresses.Get(ServiceAddresses.Topo) && now.Holds(place)) return now.Sheets.Where(s => s.Covers(place)).ToList();
            problem = listProblem;
            var loading = listLoading;
            if ((loading == null || loading.IsCompleted) && (problem == null || Environment.TickCount64 > Volatile.Read(ref listAgain)))
            {
                problem = null;
                listLoading = Task.Run(async () => { try { await AroundAsync(cacheRoot, place).ConfigureAwait(false); return true; } catch (Exception) { return false; } });
            }
            return null;
        }

        /// <summary>All sheets round a place.</summary>
        static async Task<List<TopoSheet>> AroundAsync(string cacheRoot, LatLon place)
        {
            var service = ServiceAddresses.Get(ServiceAddresses.Topo);
            var now = region;
            if (now != null && now.Folder == cacheRoot && now.Service == service && now.Holds(place)) return now.Sheets;
            await ListGate.WaitAsync().ConfigureAwait(false);
            try
            {
                now = region;
                if (now != null && now.Folder == cacheRoot && now.Service == service && now.Holds(place)) return now.Sheets;
                if (listProblem != null && Environment.TickCount64 < Volatile.Read(ref listAgain)) throw new InvalidDataException(listProblem);
                var list = Path.Combine(FolderIn(cacheRoot), "sheets.txt");
                var first = "ORE list of topo sheets 1\t" + service;
                var good = File.Exists(list) && File.ReadLines(list).FirstOrDefault() == first;
                if (!good || DateTime.UtcNow - File.GetLastWriteTimeUtc(list) > KeepFor)
                    try { await FetchListAsync(service, list, first).ConfigureAwait(false); }
                    catch (Exception error) when (good) { OreLog.Write("Topo maps: the list was not renewed: " + error.Message); File.SetLastWriteTimeUtc(list, DateTime.UtcNow - KeepFor + TimeSpan.FromDays(1)); }
                var sheets = File.ReadLines(list).Skip(1).Select(Parse).Where(s => s != null && s.West < place.Lon + Reach && s.East > place.Lon - Reach && s.South < place.Lat + Reach && s.North > place.Lat - Reach).ToList();
                region = new Region { Middle = place, Folder = cacheRoot, Service = service, Sheets = sheets };
                listProblem = null;
                return sheets;
            }
            catch (Exception error)
            {
                if (listProblem != error.Message || Environment.TickCount64 >= Volatile.Read(ref listAgain))
                {
                    OreLog.Write("Topo maps: list of sheets: " + error.Message);
                    Volatile.Write(ref listAgain, Environment.TickCount64 + 60000);
                }
                listProblem = error.Message;
                throw;
            }
            finally { ListGate.Release(); }
        }

        static TopoSheet Parse(string line)
        {
            var f = line.Split('\t');
            double D(int i) => double.Parse(f[i], NumberStyles.Float, Inv);
            if (f.Length != 10) return null;
            return new TopoSheet { Scale = int.Parse(f[0], Inv), Year = int.Parse(f[1], Inv), West = D(2), South = D(3), East = D(4), North = D(5), Name = f[6], Planimetric = f[7] == "p", Scan = long.Parse(f[8], Inv), Url = f[9] };
        }

        static async Task FetchListAsync(string service, string list, string first)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(list));
            var raw = list + ".download"; var made = list + ".new";
            try
            {
                await FetchAsync(service, raw).ConfigureAwait(false);
                int count;
                using (var file = File.OpenRead(raw))
                {
                    var packed = file.ReadByte() == 'P' && file.ReadByte() == 'K';
                    file.Position = 0;
                    if (packed)
                        using (var zip = new ZipArchive(file, ZipArchiveMode.Read))
                        {
                            var entry = zip.Entries.Where(e => e.Name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)).OrderByDescending(e => e.Length).FirstOrDefault() ?? throw new InvalidDataException("the list of topo sheets has no .csv file");
                            using (var stream = entry.Open()) count = Convert(stream, made, first);
                        }
                    else count = Convert(file, made, first);
                }
                if (count == 0) throw new InvalidDataException("the address of the topo sheets in Settings > Services gives no list ORE can read");
                File.Move(made, list, true);
                OreLog.Write("Topo maps: list of " + count + " sheets");
            }
            finally { foreach (var part in new[] { raw, made }) try { File.Delete(part); } catch (IOException) { } }
        }

        /// <summary>The columns ORE needs of the USGS list. Sheets that are photos are left out.</summary>
        public static int Convert(Stream csv, string path, string first)
        {
            var count = 0;
            using (var reader = new StreamReader(csv, Encoding.UTF8))
            using (var writer = new StreamWriter(path, false, new UTF8Encoding(false)))
            {
                writer.Write(first + "\n");
                var cells = new List<string>();
                Split(reader.ReadLine() ?? "", cells);
                int Column(string name) => cells.FindIndex(c => c.Trim('\uFEFF', ' ').Equals(name, StringComparison.OrdinalIgnoreCase));
                int scale = Column("map_scale"), year = Column("date_on_map"), west = Column("westbc"), south = Column("southbc"), east = Column("eastbc"), north = Column("northbc"),
                    name = Column("map_name"), kind = Column("variations"), scan = Column("scan_id"), url = Column("geotiff_url");
                var needed = new[] { scale, year, west, south, east, north, name, url };
                if (needed.Any(c => c < 0)) return 0;
                var most = Math.Max(needed.Max(), Math.Max(kind, scan));
                for (string line; (line = reader.ReadLine()) != null;)
                {
                    Split(line, cells);
                    if (cells.Count <= most) continue;
                    bool Is(string word) => kind >= 0 && cells[kind].IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;
                    bool Number(int c) => double.TryParse(cells[c], NumberStyles.Float, Inv, out _);
                    if (Is("OrthophotoQuad") || !int.TryParse(cells[scale], NumberStyles.Integer, Inv, out var s) || s <= 0 || !int.TryParse(cells[year], NumberStyles.Integer, Inv, out var y)
                        || !Number(west) || !Number(south) || !Number(east) || !Number(north) || !ServiceAddresses.IsWeb(cells[url])) continue;
                    long.TryParse(scan >= 0 ? cells[scan] : "", NumberStyles.Integer, Inv, out var id);
                    writer.Write(string.Join("\t", s.ToString(Inv), y.ToString(Inv), cells[west], cells[south], cells[east], cells[north], cells[name].Replace('\t', ' '), Is("Planimetric") ? "p" : "", id.ToString(Inv), cells[url]) + "\n");
                    count++;
                }
            }
            return count;
        }

        static void Split(string line, List<string> cells)
        {
            cells.Clear();
            var text = new StringBuilder(); var quoted = false;
            for (var i = 0; i < line.Length; i++)
            {
                var c = line[i];
                if (c == '"') { if (quoted && i + 1 < line.Length && line[i + 1] == '"') { text.Append('"'); i++; } else quoted = !quoted; }
                else if (c == ',' && !quoted) { cells.Add(text.ToString()); text.Clear(); }
                else text.Append(c);
            }
            cells.Add(text.ToString());
        }

        // ---------------------------------------------------------------- downloads

        static readonly HttpClient Http = MakeHttp();
        static HttpClient MakeHttp()
        {
            var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("ORE-route-editor/1.0");
            return http;
        }

        /// <summary>A download gives up when nothing comes for 30 seconds.</summary>
        static async Task FetchAsync(string address, string path)
        {
            var host = new Uri(address).Host;
            using (var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
                try
                {
                    using (var answer = await Http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, stop.Token).ConfigureAwait(false))
                    {
                        if (!answer.IsSuccessStatusCode) throw new InvalidDataException(host + " refused the request (" + (int)answer.StatusCode + ")");
                        long whole = answer.Content.Headers.ContentLength ?? -1, done = 0;
                        using (var from = await answer.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var to = File.Create(path))
                        {
                            var buffer = new byte[81920]; int read;
                            while ((read = await from.ReadAsync(buffer, 0, buffer.Length, stop.Token).ConfigureAwait(false)) > 0)
                            {
                                if ((done += read) > 500L << 20) throw new InvalidDataException("the file from " + host + " is too large");
                                await to.WriteAsync(buffer, 0, read, stop.Token).ConfigureAwait(false);
                                stop.CancelAfter(TimeSpan.FromSeconds(30));
                            }
                        }
                        if (whole >= 0 && done != whole) throw new InvalidDataException("the download from " + host + " was cut off");
                    }
                }
                catch (OperationCanceledException) { throw new InvalidDataException(host + " does not answer"); }
                catch (HttpRequestException error) { throw new InvalidDataException(host + " can't be reached: " + (error.InnerException ?? error).Message, error); }
        }

        static readonly SemaphoreSlim SheetGate = new SemaphoreSlim(1);
        static readonly ConcurrentDictionary<string, TopoSheetFile> Open_ = new ConcurrentDictionary<string, TopoSheetFile>(StringComparer.OrdinalIgnoreCase);
        static readonly ConcurrentDictionary<string, (long Until, string Problem)> Refused = new ConcurrentDictionary<string, (long, string)>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The sheet's file, fetched when it is not here yet.</summary>
        static async Task<TopoSheetFile> SheetAsync(string cacheRoot, TopoSheet sheet)
        {
            var path = Path.Combine(FolderIn(cacheRoot), string.Concat(sheet.FileName.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)));
            if (Open_.TryGetValue(path, out var open) && File.Exists(path)) return open;
            await SheetGate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (Open_.TryGetValue(path, out open) && File.Exists(path)) return open;
                if (Refused.TryGetValue(path, out var no) && Environment.TickCount64 < no.Until) throw new InvalidDataException(no.Problem);
                try
                {
                    if (!File.Exists(path))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(path));
                        await FetchAsync(sheet.Url, path + ".part").ConfigureAwait(false);
                        File.Move(path + ".part", path, true);
                    }
                    open = new TopoSheetFile(path);
                }
                catch (Exception error)
                {
                    Refused[path] = (Environment.TickCount64 + 60000, sheet.Name + " " + sheet.Year.ToString(Inv) + ": " + error.Message);
                    try { File.Delete(path + ".part"); } catch (IOException) { }
                    throw new InvalidDataException(Refused[path].Problem, error);
                }
                Open_[path] = open;
                return open;
            }
            finally { SheetGate.Release(); }
        }

        // ---------------------------------------------------------------- the picture of a tile

        /// <summary>The best sheet of a place first: nearest to the year, with contour lines, newer, later scan.</summary>
        public static List<TopoSheet> InOrder(IEnumerable<TopoSheet> sheets, int scale, int year) => sheets.Where(s => s.Scale == scale)
            .OrderBy(s => Math.Abs(s.Year - year)).ThenBy(s => s.Planimetric).ThenByDescending(s => s.Year).ThenByDescending(s => s.Scan).ToList();

        /// <summary>One tile, north up, size x size pixels, see-through where no sheet of that scale lies; null when none does at all.
        /// The names of the sheets used go into used.</summary>
        public static async Task<RgbaImage> TileAsync(string cacheRoot, int tileX, int tileZ, int size, (int Scale, int Year) wanted, ICollection<string> used = null)
        {
            const int nodes = TileFootprint.Nodes, cells = TileFootprint.Cells;
            var middle = ImageryOffset.PlaceOf(tileX, tileZ, 0, 0);
            // A margin of the box: the old surveys' latitude / longitude differ by up to some 500 m, and a sheet may be moved.
            const double margin = 0.05;
            var near = (await AroundAsync(cacheRoot, middle).ConfigureAwait(false)).Where(s => s.West < middle.Lon + margin && s.East > middle.Lon - margin && s.South < middle.Lat + margin && s.North > middle.Lat - margin);
            LatLon[] Places((double E, double N) by)
            {
                var all = new LatLon[nodes * nodes];
                for (var j = 0; j < nodes; j++)
                    for (var i = 0; i < nodes; i++)
                        all[j * nodes + i] = ImageryOffset.PlaceOf(tileX, tileZ, -1024.0 + i * 2048.0 / cells - by.E, 1024.0 - j * 2048.0 / cells - by.N);
                return all;
            }
            RgbaImage picture = null;
            var left = size * size;
            foreach (var sheet in InOrder(near, wanted.Scale, wanted.Year))
            {
                var places = Places(OffsetOf(sheet));
                // Is there anything left for this sheet? Asked with the usual survey of the place, before the sheet is fetched.
                var guess = OldDatum.Of(4267, middle.Lon);
                bool Bare(int i, int j) { int x = Math.Min(size - 1, i * size / cells), y = Math.Min(size - 1, j * size / cells); return picture == null || picture.Data[(y * size + x) * 4 + 3] == 0; }
                var wants = false;
                for (var j = 0; j < nodes && !wants; j++)
                    for (var i = 0; i < nodes && !wants; i++)
                        wants = sheet.Covers(guess.FromToday(places[j * nodes + i])) && Bare(i, j);
                if (!wants) continue;
                var file = await SheetAsync(cacheRoot, sheet).ConfigureAwait(false);
                picture ??= new RgbaImage(size, size);
                var added = Lay(file, sheet, places, picture);
                if (added > 0) used?.Add(ScaleText(sheet.Scale) + " " + sheet.Year.ToString(Inv) + " " + sheet.Name);
                if ((left -= added) <= 0) break;
            }
            return picture;
        }

        /// <summary>Puts a sheet into the pixels that are still see-through; gives their number.</summary>
        static int Lay(TopoSheetFile file, TopoSheet sheet, LatLon[] places, RgbaImage picture)
        {
            const int nodes = TileFootprint.Nodes, cells = TileFootprint.Cells;
            var size = picture.Width;
            double[] lat = new double[places.Length], lon = new double[places.Length], px = new double[places.Length], py = new double[places.Length];
            var level = file.LevelFor(2048.0 / size);
            var shrink = file.Shrink(level);
            for (var k = 0; k < places.Length; k++)
            {
                var own = file.Datum.FromToday(places[k]);
                var (x, y) = file.PixelOf(own);
                lat[k] = own.Lat; lon[k] = own.Lon; px[k] = x * shrink; py[k] = y * shrink;
            }
            int x0 = (int)Math.Floor(px.Min()) - 2, y0 = (int)Math.Floor(py.Min()) - 2, x1 = (int)Math.Ceiling(px.Max()) + 3, y1 = (int)Math.Ceiling(py.Max()) + 3;
            if (x1 - x0 > 12000 || y1 - y0 > 12000) throw new InvalidDataException("the map sheet lies elsewhere");
            var part = file.Window(level, x0, y0, x1, y1);
            var added = 0;
            for (var row = 0; row < size; row++)
            {
                var v = (row + 0.5) / size * cells; var j = (int)v; var tv = v - j;
                for (var column = 0; column < size; column++)
                {
                    var o = (row * size + column) * 4;
                    if (picture.Data[o + 3] != 0) continue;
                    var u = (column + 0.5) / size * cells; var i = (int)u; var tu = u - i;
                    var k = j * nodes + i;
                    double a = (1 - tu) * (1 - tv), b = tu * (1 - tv), c = (1 - tu) * tv, d = tu * tv;
                    double At(double[] n) => n[k] * a + n[k + 1] * b + n[k + nodes] * c + n[k + nodes + 1] * d;
                    if (!sheet.Covers(new LatLon(At(lat), At(lon)))) continue;
                    if (!part.Sample(At(px) - x0, At(py) - y0, out var red, out var green, out var blue)) continue;
                    picture.Data[o] = red; picture.Data[o + 1] = green; picture.Data[o + 2] = blue; picture.Data[o + 3] = 255;
                    added++;
                }
            }
            return added;
        }
    }
}
