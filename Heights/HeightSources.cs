// ORE - Other Route Editor
// File: Heights/HeightSources.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-21 17:07 UTC  Created (P7 height import, build step 2). Height grids ORE can read: IHeightSource (bounds in
//                         latitude / longitude, ground spacing, height at a point in metres), GridSource (a regular grid in
//                         any Crs: bilinear lookup, void cells skipped and filled from the nearest valid cells, counted for
//                         the report), HgtSource (SRTM .hgt, big-endian 16-bit, 1 or 3 arc-second, named N36W107.hgt as
//                         in geoPath of TSRE's settings.txt; -32768 = void; cell spacing 1/(N-1)),
//                         GeoTiffSource (BitMiracle LibTiff.Net: strips or tiles, 8/16/32-bit integer or 32/64-bit float,
//                         one band, GDAL_NODATA, ModelPixelScale + ModelTiepoint or ModelTransformation, PixelIsArea /
//                         PixelIsPoint, GeoKeys -> Crs, blocks decoded on demand with a small cache) and MemoryGrid (a grid
//                         held in memory, used for gridded LIDAR and its .oregrid cache file).
//   2026-12-23 22:15 UTC  AnyHeight, for services that answer with an empty grid (Canadian HRDEM).
//   2026-12-23 23:09 UTC  User: terrain with drop-outs along the edges of the height files. A strip of one cell between two files belonged to
//                         neither, so those samples kept their old height. Bounds now go to the edge of the outer cells, and Reach /
//                         TryGetHeight with a weight let the library join files side by side.
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-29 16:46 UTC  User: placed objects show late, ORE at 10 GB. Every saved LIDAR grid (.oregrid) was read whole when the folder was
//                         looked through. Now only its description is; the heights are read at the first point asked for, and HeightMemory
//                         lets go of the files used longest ago (also .hgt and the blocks of GeoTIFFs).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using BitMiracle.LibTiff.Classic;
using ORE.Geo;

namespace ORE.Heights
{
    /// <summary>A latitude / longitude box in degrees.</summary>
    public struct GeoBox
    {
        public double South, West, North, East;
        public GeoBox(double s, double w, double n, double e) { South = s; West = w; North = n; East = e; }
        public bool Contains(LatLon p) => p.Lat >= South && p.Lat <= North && p.Lon >= West && p.Lon <= East;
        public bool Intersects(GeoBox o) => o.South <= North && o.North >= South && o.West <= East && o.East >= West;
        public bool IsEmpty => !(North > South && East > West);
        public static GeoBox Empty => new GeoBox(double.MaxValue, double.MaxValue, double.MinValue, double.MinValue);
        public GeoBox Add(LatLon p) => new GeoBox(Math.Min(South, p.Lat), Math.Min(West, p.Lon), Math.Max(North, p.Lat), Math.Max(East, p.Lon));
        public override string ToString() => string.Format(CultureInfo.InvariantCulture, "{0:0.0000}..{1:0.0000} N, {2:0.0000}..{3:0.0000} E", South, North, West, East);
    }

    public interface IHeightSource : IDisposable
    {
        /// <summary>Short name for reports (file name).</summary>
        string Name { get; }
        string FilePath { get; }
        /// <summary>SRTM, GeoTIFF or LIDAR.</summary>
        string Kind { get; }
        bool IsLidar { get; }
        /// <summary>Approximate ground spacing of the heights in metres.</summary>
        double Spacing { get; }
        GeoBox Bounds { get; }
        /// <summary>Height in metres at the point, false outside the grid or where nothing valid is near.</summary>
        bool TryGetHeight(LatLon p, out double metres);
        /// <summary>Lookups that had to use filled (void) cells.</summary>
        int VoidsFilled { get; }
    }

    /// <summary>A height file that can forget the heights it holds and read them again.</summary>
    public interface IForgetsHeights
    {
        /// <summary>HeightMemory's count when the file was last read from.</summary>
        int LastUsed { get; }
        long HeldBytes { get; }
        void Forget();
    }

    /// <summary>Keeps the heights read from files within a limit: the files used longest ago are forgotten first.</summary>
    public static class HeightMemory
    {
        static readonly object Lock = new object();
        static readonly HashSet<IForgetsHeights> Holding = new HashSet<IForgetsHeights>();
        /// <summary>While heights are worked out. Room for the tile and its neighbours on every processor, so that no file is read over and over.</summary>
        public static long Limit = 64L * 1024 * 1024 * Math.Max(8, Math.Min(32, Environment.ProcessorCount));
        /// <summary>What stays for the next tile.</summary>
        public static long Rest = 256L * 1024 * 1024;
        static int now;
        public static int Now => now;

        public static long Held { get { lock (Lock) return Holding.Sum(h => h.HeldBytes); } }

        /// <summary>A file has just read heights. Never call this inside a lock that Forget takes.</summary>
        public static void Read(IForgetsHeights file)
        {
            lock (Lock) { now++; Holding.Add(file); }
            Trim(Limit, file);
        }

        public static void Gone(IForgetsHeights file) { lock (Lock) Holding.Remove(file); }

        public static void Trim(long limit, IForgetsHeights except = null)
        {
            var leave = new List<IForgetsHeights>();
            lock (Lock)
            {
                var held = Holding.Sum(h => h.HeldBytes);
                if (held <= limit) return;
                foreach (var file in Holding.OrderBy(h => h.LastUsed).ToList())
                {
                    if (held <= limit) break;
                    if (ReferenceEquals(file, except)) continue;
                    held -= file.HeldBytes;
                    Holding.Remove(file);
                    leave.Add(file);
                }
            }
            foreach (var file in leave) file.Forget();
        }
    }

    /// <summary>A regular grid of heights in a Crs. Cell (c, r) has its centre at (X0 + c * Dx, Y0 + r * Dy); Dy is negative for
    /// north-up grids.</summary>
    public abstract class GridSource : IHeightSource
    {
        public string Name { get; protected set; } = "";
        public string FilePath { get; protected set; } = "";
        public virtual string Kind => "GeoTIFF";
        public virtual bool IsLidar => false;
        public Crs Crs { get; protected set; }
        public int Width { get; protected set; }
        public int Height { get; protected set; }
        public double X0, Y0, Dx, Dy;
        /// <summary>Metres per stored height unit.</summary>
        public double HeightScale = 1;
        public GeoBox Bounds { get; protected set; }
        public double Spacing { get; protected set; }
        public int VoidsFilled { get; private set; }
        /// <summary>Largest search radius in cells used to fill a void.</summary>
        public int VoidSearch = 16;

        /// <summary>Raw height (stored units) or NaN for a void cell.</summary>
        protected abstract float Cell(int c, int r);

        protected void FinishSetup()
        {
            GeoBox box;
            Bounds = box = BoxOf(0.5);
            Reach = BoxOf(1);
            var mid = new LatLon((box.North + box.South) / 2, (box.East + box.West) / 2);
            if (Crs.IsGeographic) Spacing = Math.Abs(Dy) * 111320.0;
            else Spacing = Math.Abs(Dx) * Crs.Unit;
            if (Name.Length == 0) Name = Path.GetFileName(FilePath);
        }

        /// <summary>Latitude / longitude box of the grid and so many cells round its outer cell centres.</summary>
        GeoBox BoxOf(double cells)
        {
            var box = GeoBox.Empty;
            double x0 = X0 - cells * Dx, y0 = Y0 - cells * Dy, x1 = X0 + (Width - 1 + cells) * Dx, y1 = Y0 + (Height - 1 + cells) * Dy;
            for (int i = 0; i <= 8; i++)
            {
                double t = i / 8.0;
                foreach (var (x, y) in new[] { (x0 + (x1 - x0) * t, y0), (x0 + (x1 - x0) * t, y1), (x0, y0 + (y1 - y0) * t), (x1, y0 + (y1 - y0) * t) })
                    box = box.Add(Crs.Inverse(x, y));
            }
            return box;
        }

        /// <summary>Where this file has a say: up to one cell outside, where the next file goes on (HeightLibrary).</summary>
        public GeoBox Reach { get; private set; }

        /// <summary>False when every cell is void.</summary>
        public bool AnyHeight()
        {
            for (int r = 0; r < Height; r++) for (int c = 0; c < Width; c++) if (!float.IsNaN(Cell(c, r))) return true;
            return false;
        }

        public bool TryGetHeight(LatLon p, out double metres) => TryGetHeight(p, out metres, out double weight) && weight >= 0.25;

        /// <summary>Height at the point, also up to one cell outside the outer cell centres. weight: 1 inside, falling to 0 one
        /// cell outside; the weighted mean of two files side by side is the straight line between their edge cells.</summary>
        public bool TryGetHeight(LatLon p, out double metres, out double weight)
        {
            metres = weight = 0;
            if (!Reach.Contains(p)) return false;
            Crs.Forward(p, out double x, out double y);
            double fc = (x - X0) / Dx, fr = (y - Y0) / Dy;
            double outC = Math.Max(0, Math.Max(-fc, fc - (Width - 1))), outR = Math.Max(0, Math.Max(-fr, fr - (Height - 1)));
            if (outC >= 1 || outR >= 1) return false;
            weight = (1 - outC) * (1 - outR);
            fc = Math.Max(0, Math.Min(Width - 1, fc)); fr = Math.Max(0, Math.Min(Height - 1, fr));
            int c0 = Math.Min((int)fc, Math.Max(0, Width - 2)), r0 = Math.Min((int)fr, Math.Max(0, Height - 2));
            double tx = fc - c0, ty = fr - r0;
            double sum = 0, wsum = 0;
            for (int j = 0; j < 2; j++)
                for (int i = 0; i < 2; i++)
                {
                    int c = Math.Min(Width - 1, c0 + i), r = Math.Min(Height - 1, r0 + j);
                    double w = (i == 0 ? 1 - tx : tx) * (j == 0 ? 1 - ty : ty);
                    float v = Cell(c, r);
                    if (float.IsNaN(v)) continue;
                    sum += w * v; wsum += w;
                }
            if (wsum > 1e-6) { metres = sum / wsum * HeightScale; return true; }
            // All four corners void: nearest valid cells (inverse distance) within VoidSearch cells.
            int cc = (int)Math.Round(fc), rr = (int)Math.Round(fr);
            for (int rad = 1; rad <= VoidSearch; rad++)
            {
                sum = 0; wsum = 0;
                for (int dr = -rad; dr <= rad; dr++)
                    for (int dc = -rad; dc <= rad; dc++)
                    {
                        if (Math.Max(Math.Abs(dr), Math.Abs(dc)) != rad) continue;
                        int c = cc + dc, r = rr + dr;
                        if (c < 0 || r < 0 || c >= Width || r >= Height) continue;
                        float v = Cell(c, r);
                        if (float.IsNaN(v)) continue;
                        double w = 1.0 / (dc * dc + dr * dr);
                        sum += w * v; wsum += w;
                    }
                if (wsum > 0) { metres = sum / wsum * HeightScale; VoidsFilled++; return true; }
            }
            return false;
        }

        public virtual void Dispose() { }
        public override string ToString() => $"{Kind} {Name} ({Width} x {Height}, {Spacing:0.##} m, {Crs?.Describe()})";
    }

    /// <summary>SRTM .hgt: square big-endian signed 16-bit grid covering 1 x 1 degree, row 0 at the north edge.</summary>
    public sealed class HgtSource : GridSource, IForgetsHeights
    {
        volatile short[] data;
        public int LastUsed { get; private set; }
        public long HeldBytes => data?.Length * 2L ?? 0;
        public void Forget() => data = null;
        public override void Dispose() { HeightMemory.Gone(this); data = null; }
        public override string Kind => "SRTM";

        public static bool TryParseName(string fileName, out int lat, out int lon)
        {
            lat = lon = 0;
            string n = Path.GetFileNameWithoutExtension(fileName);
            if (n.EndsWith(".hgt", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 4);
            if (n.Length < 7) return false;
            char ns = char.ToUpperInvariant(n[0]), ew = char.ToUpperInvariant(n[3]);
            if ((ns != 'N' && ns != 'S') || (ew != 'E' && ew != 'W')) return false;
            if (!int.TryParse(n.Substring(1, 2), out lat) || !int.TryParse(n.Substring(4, 3), out lon)) return false;
            if (ns == 'S') lat = -lat;
            if (ew == 'W') lon = -lon;
            return true;
        }

        public static string NameFor(int lat, int lon) =>
            string.Format(CultureInfo.InvariantCulture, "{0}{1:00}{2}{3:000}.hgt", lat < 0 ? 'S' : 'N', Math.Abs(lat), lon < 0 ? 'W' : 'E', Math.Abs(lon));

        public HgtSource(string path)
        {
            if (!TryParseName(path, out int lat, out int lon)) throw new InvalidDataException("not an SRTM file name (like N36W107.hgt): " + Path.GetFileName(path));
            long len = new FileInfo(path).Length;
            int n = (int)Math.Round(Math.Sqrt(len / 2.0));
            if ((long)n * n * 2 != len) throw new InvalidDataException("HGT file size " + len + " is not a square 16-bit grid");
            FilePath = path; Width = Height = n;
            Crs = new Crs { Projection = new Geographic(), Name = "WGS 84", Epsg = 4326 };
            Dx = 1.0 / (n - 1); Dy = -Dx; X0 = lon; Y0 = lat + 1;
            FinishSetup();
        }

        protected override float Cell(int c, int r)
        {
            var d = data;
            if (d == null)
            {
                lock (this)
                {
                    d = data;
                    if (d == null)
                    {
                        var b = File.ReadAllBytes(FilePath);
                        d = new short[Width * Height];
                        for (int i = 0; i < d.Length; i++) d[i] = (short)((b[2 * i] << 8) | b[2 * i + 1]);
                        data = d;
                    }
                }
                HeightMemory.Read(this);
            }
            LastUsed = HeightMemory.Now;
            short v = d[r * Width + c];
            return v == -32768 ? float.NaN : v;
        }
    }

    /// <summary>A grid of heights (gridded LIDAR), saved as an .oregrid file. A grid opened from its file reads the heights when they are needed.</summary>
    public sealed class MemoryGrid : GridSource, IForgetsHeights
    {
        volatile float[] data;
        /// <summary>Where the heights begin in the file; 0 = not in a file, they must stay in memory.</summary>
        long start;
        public int LastUsed { get; private set; }
        public long HeldBytes => start > 0 ? data?.Length * 4L ?? 0 : 0;
        public void Forget() { if (start > 0) data = null; }
        public override void Dispose() { HeightMemory.Gone(this); Forget(); }
        /// <summary>True while the heights are in memory.</summary>
        public bool Loaded => data != null;
        public bool Lidar;
        public string SourceKind = "LIDAR";
        public override string Kind => SourceKind;
        public override bool IsLidar => Lidar;
        public string CrsText = "";

        public MemoryGrid(string name, Crs crs, string crsText, int w, int h, double x0, double y0, double dx, double dy, float[] data, double heightScale)
        {
            Name = name; FilePath = name; Crs = crs; CrsText = crsText ?? ""; Width = w; Height = h; X0 = x0; Y0 = y0; Dx = dx; Dy = dy; this.data = data; HeightScale = heightScale;
            FinishSetup();
        }
        protected override float Cell(int c, int r)
        {
            var d = data ?? Heights();
            LastUsed = HeightMemory.Now;
            return d[r * Width + c];
        }

        /// <summary>The heights, read from the file when they are not in memory.</summary>
        float[] Heights()
        {
            float[] d;
            lock (this)
            {
                d = data;
                if (d != null) return d;
                var buf = new byte[Width * Height * 4];
                using (var file = File.OpenRead(FilePath))
                {
                    file.Position = start;
                    for (int at = 0, n; at < buf.Length; at += n)
                        if ((n = file.Read(buf, at, buf.Length - at)) == 0) throw new EndOfStreamException("height grid cut short: " + FilePath);
                }
                d = new float[Width * Height];
                Buffer.BlockCopy(buf, 0, d, 0, buf.Length);
                data = d;
            }
            HeightMemory.Read(this);
            return d;
        }

        const string Magic = "OREGRID1";

        /// <summary>Saves the grid: magic, CRS text (EPSG:n or WKT), size, origin, steps, height scale, lidar flag, floats.</summary>
        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + ".tmp";
            var heights = data ?? Heights();
            long at;
            using (var w = new BinaryWriter(File.Create(tmp)))
            {
                w.Write(Encoding.ASCII.GetBytes(Magic));
                w.Write(CrsText); w.Write(Name);
                w.Write(Width); w.Write(Height); w.Write(X0); w.Write(Y0); w.Write(Dx); w.Write(Dy); w.Write(HeightScale); w.Write(Lidar);
                w.Flush();
                at = w.BaseStream.Position;
                var buf = new byte[heights.Length * 4];
                Buffer.BlockCopy(heights, 0, buf, 0, buf.Length);
                w.Write(buf);
            }
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
            FilePath = path;
            start = at;
            HeightMemory.Read(this);
        }

        /// <summary>Opens an .oregrid file. Its heights are read later, when a point of it is asked for.</summary>
        public static MemoryGrid Load(string path)
        {
            using (var r = new BinaryReader(File.OpenRead(path)))
            {
                if (Encoding.ASCII.GetString(r.ReadBytes(8)) != Magic) throw new InvalidDataException("not an ORE grid cache: " + path);
                string crsText = r.ReadString(), name = r.ReadString();
                int w = r.ReadInt32(), h = r.ReadInt32();
                double x0 = r.ReadDouble(), y0 = r.ReadDouble(), dx = r.ReadDouble(), dy = r.ReadDouble(), hs = r.ReadDouble();
                bool lidar = r.ReadBoolean();
                var at = r.BaseStream.Position;
                if (w <= 0 || h <= 0 || r.BaseStream.Length < at + 4L * w * h) throw new InvalidDataException("height grid cut short: " + path);
                var crs = CrsFromText(crsText, out string err) ?? throw new InvalidDataException(err);
                return new MemoryGrid(name, crs, crsText, w, h, x0, y0, dx, dy, null, hs) { Lidar = lidar, FilePath = path, start = at };
            }
        }

        public static Crs CrsFromText(string text, out string error)
        {
            error = null;
            if (text.StartsWith("EPSG:", StringComparison.OrdinalIgnoreCase) && int.TryParse(text.Substring(5), out int code)) return Crs.FromEpsg(code, out error);
            return Crs.FromWkt(text, out error);
        }
    }

    /// <summary>One-band GeoTIFF height grid read with LibTiff.Net.</summary>
    public sealed class GeoTiffSource : GridSource, IForgetsHeights
    {
        long held;
        public int LastUsed { get; private set; }
        public long HeldBytes => System.Threading.Interlocked.Read(ref held);
        public void Forget() { lock (gate) { cache.Clear(); lru.Clear(); held = 0; } }
        Tiff tif;
        readonly object gate = new object();
        bool tiled;
        int blockW, blockH, bits, format;
        double nodata = double.NaN;
        readonly Dictionary<int, float[]> cache = new Dictionary<int, float[]>();
        readonly LinkedList<int> lru = new LinkedList<int>();
        const int CacheBlocks = 96;
        public string CrsDescription => Crs.Describe();

        public GeoTiffSource(string path, double heightUnitOverride = double.NaN)
        {
            FilePath = path;
            Tiff.SetErrorHandler(new QuietHandler());
            tif = Tiff.Open(path, "r") ?? throw new InvalidDataException("not a TIFF file: " + Path.GetFileName(path));
            try { Setup(heightUnitOverride); }
            catch { tif.Dispose(); tif = null; throw; }
        }

        sealed class QuietHandler : TiffErrorHandler
        {
            public override void WarningHandler(Tiff tif, string method, string format, params object[] args) { }
            public override void WarningHandlerExt(Tiff tif, object clientData, string method, string format, params object[] args) { }
        }

        static T[] ArrayOf<T>(FieldValue[] f, Func<FieldValue, T[]> conv) where T : struct
        {
            if (f == null) return null;
            for (int i = f.Length - 1; i >= 0; i--)
                if (f[i].Value is Array) { try { return conv(f[i]); } catch { } }
            return null;
        }

        void Setup(double heightUnitOverride)
        {
            Width = tif.GetField(TiffTag.IMAGEWIDTH)[0].ToInt();
            Height = tif.GetField(TiffTag.IMAGELENGTH)[0].ToInt();
            bits = tif.GetField(TiffTag.BITSPERSAMPLE)?[0].ToInt() ?? 16;
            format = tif.GetField(TiffTag.SAMPLEFORMAT)?[0].ToInt() ?? 1;
            int spp = tif.GetField(TiffTag.SAMPLESPERPIXEL)?[0].ToInt() ?? 1;
            if (spp != 1) throw new InvalidDataException($"GeoTIFF has {spp} bands; a one-band height grid is needed");
            int planar = tif.GetField(TiffTag.PLANARCONFIG)?[0].ToInt() ?? 1;
            if (!(bits == 8 || bits == 16 || bits == 32 || bits == 64)) throw new InvalidDataException($"GeoTIFF sample size {bits} bits is not supported");
            tiled = tif.IsTiled();
            if (tiled) { blockW = tif.GetField(TiffTag.TILEWIDTH)[0].ToInt(); blockH = tif.GetField(TiffTag.TILELENGTH)[0].ToInt(); }
            else { blockW = Width; blockH = tif.GetField(TiffTag.ROWSPERSTRIP)?[0].ToInt() ?? Height; if (blockH <= 0 || blockH > Height) blockH = Height; }

            var nd = tif.GetField(TiffTag.GDAL_NODATA);
            if (nd != null)
            {
                string s = nd.Select(v => v.Value as string ?? (v.Value is byte[] b ? Encoding.ASCII.GetString(b) : null)).FirstOrDefault(v => v != null);
                if (s != null && double.TryParse(s.Trim('\0', ' '), NumberStyles.Float, CultureInfo.InvariantCulture, out double ndv)) nodata = ndv;
            }

            // GeoKeys
            var keys = new Dictionary<int, double>();
            var dir = ArrayOf(tif.GetField(TiffTag.GEOTIFF_GEOKEYDIRECTORYTAG), v => v.ToShortArray());
            var dbl = ArrayOf(tif.GetField(TiffTag.GEOTIFF_GEODOUBLEPARAMSTAG), v => v.ToDoubleArray());
            if (dir == null) throw new InvalidDataException("the TIFF has no GeoKeys (not a GeoTIFF)");
            int nkeys = (ushort)dir[3];
            for (int k = 0; k < nkeys && 4 + 4 * k + 3 < dir.Length; k++)
            {
                int id = (ushort)dir[4 + 4 * k], loc = (ushort)dir[5 + 4 * k], cnt = (ushort)dir[6 + 4 * k], off = (ushort)dir[7 + 4 * k];
                if (loc == 0) keys[id] = off;
                else if (loc == 34736 && dbl != null && off < dbl.Length) keys[id] = dbl[off];
                else if (loc == 34735 && off < dir.Length) keys[id] = (ushort)dir[off];
            }
            Crs = Crs.FromGeoKeys(keys, out string err) ?? throw new InvalidDataException("GeoTIFF coordinate system: " + err);
            bool pixelIsPoint = keys.TryGetValue(1025, out double rt) && (int)rt == 2;

            var scale = ArrayOf(tif.GetField(TiffTag.GEOTIFF_MODELPIXELSCALETAG), v => v.ToDoubleArray());
            var tie = ArrayOf(tif.GetField(TiffTag.GEOTIFF_MODELTIEPOINTTAG), v => v.ToDoubleArray());
            var trans = ArrayOf(tif.GetField(TiffTag.GEOTIFF_MODELTRANSFORMATIONTAG), v => v.ToDoubleArray());
            double half = pixelIsPoint ? 0 : 0.5;
            if (scale != null && tie != null && scale.Length >= 2 && tie.Length >= 6)
            {
                Dx = scale[0]; Dy = -scale[1];
                X0 = tie[3] + (half - tie[0]) * Dx;
                Y0 = tie[4] + (half - tie[1]) * Dy;
            }
            else if (trans != null && trans.Length >= 16)
            {
                if (Math.Abs(trans[1]) > 1e-12 || Math.Abs(trans[4]) > 1e-12) throw new InvalidDataException("rotated GeoTIFFs are not supported");
                Dx = trans[0]; Dy = trans[5];
                X0 = trans[3] + half * Dx; Y0 = trans[7] + half * Dy;
            }
            else throw new InvalidDataException("GeoTIFF has no pixel scale / tie point");
            HeightScale = !double.IsNaN(heightUnitOverride) ? heightUnitOverride : Crs.HeightUnit;
            if (Crs.IsGeographic && double.IsNaN(Crs.VerticalUnit) && double.IsNaN(heightUnitOverride)) HeightScale = 1;
            FinishSetup();
        }

        protected override float Cell(int c, int r)
        {
            int bx = c / blockW, by = r / blockH;
            int across = (Width + blockW - 1) / blockW;
            int id = by * across + bx;
            float[] block;
            var read = false;
            lock (gate)
            {
                if (!cache.TryGetValue(id, out block))
                {
                    block = ReadBlock(bx, by, id);
                    cache[id] = block;
                    lru.AddFirst(id);
                    if (lru.Count > CacheBlocks) { cache.Remove(lru.Last.Value); lru.RemoveLast(); }
                    held = cache.Count * 4L * blockW * blockH;
                    read = true;
                }
            }
            LastUsed = HeightMemory.Now;
            if (read) HeightMemory.Read(this);
            return block[(r - by * blockH) * blockW + (c - bx * blockW)];
        }

        float[] ReadBlock(int bx, int by, int id)
        {
            int bytesPer = bits / 8;
            int size = tiled ? tif.TileSize() : tif.StripSize();
            var buf = new byte[Math.Max(size, blockW * blockH * bytesPer)];
            int got = tiled ? tif.ReadEncodedTile(tif.ComputeTile(bx * blockW, by * blockH, 0, 0), buf, 0, -1)
                            : tif.ReadEncodedStrip(tif.ComputeStrip(by * blockH, 0), buf, 0, -1);
            var outp = new float[blockW * blockH];
            int n = Math.Min(outp.Length, Math.Max(0, got) / bytesPer);
            bool le = BitConverter.IsLittleEndian; // LibTiff returns samples in machine order
            for (int i = 0; i < n; i++)
            {
                double v;
                int o = i * bytesPer;
                switch (bits)
                {
                    case 8: v = format == 2 ? (sbyte)buf[o] : buf[o]; break;
                    case 16: v = format == 2 ? BitConverter.ToInt16(buf, o) : BitConverter.ToUInt16(buf, o); break;
                    case 32: v = format == 3 ? BitConverter.ToSingle(buf, o) : format == 2 ? BitConverter.ToInt32(buf, o) : BitConverter.ToUInt32(buf, o); break;
                    default: v = format == 3 ? BitConverter.ToDouble(buf, o) : BitConverter.ToInt64(buf, o); break;
                }
                bool bad = double.IsNaN(v) || (!double.IsNaN(nodata) && (v == nodata || Math.Abs(v - nodata) <= Math.Abs(nodata) * 1e-6)) || v < -1e30 || v > 1e30 || (bits == 16 && format == 2 && v == -32768);
                outp[i] = bad ? float.NaN : (float)v;
            }
            for (int i = n; i < outp.Length; i++) outp[i] = float.NaN;
            return outp;
        }

        public override void Dispose() { HeightMemory.Gone(this); lock (gate) { tif?.Dispose(); tif = null; cache.Clear(); lru.Clear(); held = 0; } }
    }
}
