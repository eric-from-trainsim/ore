// ORE - Other Route Editor
// File: Heights/LidarGrid.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-21 17:09 UTC  Created (P7 height import, build step 2; user 2026-12-21: raw LIDAR supported and preferred when
//                         finer). LasReader reads .las and .laz through laszip.net (the .NET LASzip port reads both):
//                         header bounds, point count, coordinate system from the GeoKey or OGC WKT records (LAS 1.4
//                         global encoding bit 4), points as (x, y, z, class). LidarGridder puts ground points (class 2;
//                         all points when the file has no ground class) into a regular grid: mean of the ground points in
//                         each cell (lowest point when the file has no ground class), averaged with its 3 x 3 neighbours
//                         to drop noise, empty cells filled from the surrounding cells. (The design said lowest ground
//                         point; on slopes that sits up to half a cell's rise low, the mean does not.)
//                         LasSource = a point cloud file as a height source: bounds from the header right away, gridded
//                         on first use (spacing from the point density, at least 0.5 m) and cached as .oregrid in the
//                         heights cache folder, so a rerun does not regrid.
//   2026-12-29 16:46 UTC  The grid of a point cloud lets go of its heights when they are not used (HeightMemory).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using laszip.net;
using ORE.Geo;

namespace ORE.Heights
{
    public struct LidarPoint { public double X, Y, Z; public byte Class; }

    public sealed class LasHeader
    {
        public double MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
        public long Points;
        public Crs Crs;
        public string CrsText = "";
        public string CrsError;
    }

    public static class LasReader
    {
        /// <summary>Reads the header and coordinate system without reading points.</summary>
        public static LasHeader ReadHeader(string path)
        {
            var las = new laszip_dll();
            bool compressed = false;
            if (las.laszip_open_reader(path, ref compressed) != 0) throw new InvalidDataException("LAS/LAZ not readable: " + las.laszip_get_error());
            try { return HeaderOf(las); }
            finally { las.laszip_close_reader(); }
        }

        static LasHeader HeaderOf(laszip_dll las)
        {
            var h = las.header;
            var r = new LasHeader
            {
                MinX = h.min_x, MinY = h.min_y, MinZ = h.min_z, MaxX = h.max_x, MaxY = h.max_y, MaxZ = h.max_z,
                Points = h.number_of_point_records != 0 ? h.number_of_point_records : (long)h.extended_number_of_point_records,
            };
            string wkt = null;
            ushort[] dir = null; double[] dbl = null;
            if (h.vlrs != null)
                foreach (var v in h.vlrs)
                {
                    string user = Encoding.ASCII.GetString(v.user_id ?? new byte[0]).TrimEnd('\0', ' ');
                    if (!user.Equals("LASF_Projection", StringComparison.OrdinalIgnoreCase) || v.data == null) continue;
                    if (v.record_id == 2112) wkt = Encoding.ASCII.GetString(v.data).TrimEnd('\0', ' ');
                    else if (v.record_id == 34735) { dir = new ushort[v.data.Length / 2]; Buffer.BlockCopy(v.data, 0, dir, 0, dir.Length * 2); }
                    else if (v.record_id == 34736) { dbl = new double[v.data.Length / 8]; Buffer.BlockCopy(v.data, 0, dbl, 0, dbl.Length * 8); }
                }
            string err = null;
            if (!string.IsNullOrEmpty(wkt))
            {
                r.Crs = Crs.FromWkt(wkt, out err);
                r.CrsText = wkt;
            }
            if (r.Crs == null && dir != null && dir.Length >= 4)
            {
                var keys = new Dictionary<int, double>();
                for (int k = 0; k < dir[3] && 4 + 4 * k + 3 < dir.Length; k++)
                {
                    int id = dir[4 + 4 * k], loc = dir[5 + 4 * k], off = dir[7 + 4 * k];
                    if (loc == 0) keys[id] = off;
                    else if (loc == 34736 && dbl != null && off < dbl.Length) keys[id] = dbl[off];
                }
                r.Crs = Crs.FromGeoKeys(keys, out string e2);
                if (r.Crs != null && r.Crs.Epsg != 0) r.CrsText = "EPSG:" + r.Crs.Epsg;
                err = err ?? e2;
            }
            if (r.Crs == null) r.CrsError = err ?? "the point cloud has no coordinate system record";
            return r;
        }

        /// <summary>Reads every point (x, y, z in file units, classification).</summary>
        public static IEnumerable<LidarPoint> ReadPoints(string path, Func<bool> cancelled = null)
        {
            var las = new laszip_dll();
            bool compressed = false;
            if (las.laszip_open_reader(path, ref compressed) != 0) throw new InvalidDataException("LAS/LAZ not readable: " + las.laszip_get_error());
            try
            {
                var h = las.header;
                long count = h.number_of_point_records != 0 ? h.number_of_point_records : (long)h.extended_number_of_point_records;
                bool extended = h.point_data_format >= 6;
                var xyz = new double[3];
                for (long i = 0; i < count; i++)
                {
                    if ((i & 0xFFFF) == 0 && cancelled != null && cancelled()) yield break;
                    if (las.laszip_read_point() != 0) yield break;
                    las.laszip_get_coordinates(xyz);
                    var p = las.point;
                    byte cls = extended ? p.extended_classification : (byte)(p.classification & 31);
                    yield return new LidarPoint { X = xyz[0], Y = xyz[1], Z = xyz[2], Class = cls };
                }
            }
            finally { las.laszip_close_reader(); }
        }
    }

    /// <summary>Grids ground points: lowest per cell, 3 x 3 average, empty cells filled from neighbours.</summary>
    public sealed class LidarGridder
    {
        public readonly double X0, Y0, Step;   // centre of cell (0, 0) at (X0, Y0); rows run south (y decreasing)
        public readonly int W, H;
        readonly float[] any;
        readonly double[] sum;
        readonly int[] cnt;
        public long GroundPoints, OtherPoints;

        public LidarGridder(double minX, double minY, double maxX, double maxY, double step)
        {
            Step = step;
            W = Math.Max(1, (int)Math.Ceiling((maxX - minX) / step));
            H = Math.Max(1, (int)Math.Ceiling((maxY - minY) / step));
            if ((long)W * H > 64_000_000) throw new InvalidDataException($"grid of {W} x {H} cells is too large; choose a coarser spacing");
            X0 = minX + step / 2; Y0 = maxY - step / 2;
            any = new float[W * H]; sum = new double[W * H]; cnt = new int[W * H];
            for (int i = 0; i < any.Length; i++) any[i] = float.NaN;
        }

        public void Add(in LidarPoint p)
        {
            int c = (int)Math.Floor((p.X - (X0 - Step / 2)) / Step), r = (int)Math.Floor(((Y0 + Step / 2) - p.Y) / Step);
            if (c < 0 || r < 0 || c >= W || r >= H) return;
            int i = r * W + c;
            float z = (float)p.Z;
            if (p.Class == 2) { GroundPoints++; sum[i] += p.Z; cnt[i]++; }
            else if (p.Class != 7 && p.Class != 18) { OtherPoints++; if (float.IsNaN(any[i]) || z < any[i]) any[i] = z; } // 7/18 = noise
        }

        /// <summary>Builds the grid. Uses all points (lowest per cell) when no ground class was seen.</summary>
        public float[] Finish(int fillPasses = 64)
        {
            var src = any;
            if (GroundPoints > 0)
            {
                src = new float[W * H];
                for (int i = 0; i < src.Length; i++) src[i] = cnt[i] > 0 ? (float)(sum[i] / cnt[i]) : float.NaN;
            }
            var avg = new float[src.Length];
            for (int r = 0; r < H; r++)
                for (int c = 0; c < W; c++)
                {
                    int i = r * W + c;
                    if (float.IsNaN(src[i])) { avg[i] = float.NaN; continue; }
                    double s = 0; int n = 0;
                    for (int dr = -1; dr <= 1; dr++)
                        for (int dc = -1; dc <= 1; dc++)
                        {
                            int rr = r + dr, cc = c + dc;
                            if (rr < 0 || cc < 0 || rr >= H || cc >= W) continue;
                            float v = src[rr * W + cc];
                            if (float.IsNaN(v)) continue;
                            double w = dr == 0 && dc == 0 ? 4 : 1;
                            s += w * v; n += (int)w;
                        }
                    avg[i] = (float)(s / n);
                }
            // Fill empty cells from their filled neighbours, pass by pass (grows inwards over gaps up to fillPasses cells).
            var empty = new List<int>();
            for (int i = 0; i < avg.Length; i++) if (float.IsNaN(avg[i])) empty.Add(i);
            for (int pass = 0; pass < fillPasses && empty.Count > 0; pass++)
            {
                var add = new List<(int, float)>();
                var still = new List<int>();
                foreach (int i in empty)
                {
                    int r = i / W, c = i % W;
                    double s = 0; int n = 0;
                    for (int dr = -1; dr <= 1; dr++)
                        for (int dc = -1; dc <= 1; dc++)
                        {
                            int rr = r + dr, cc = c + dc;
                            if (rr < 0 || cc < 0 || rr >= H || cc >= W) continue;
                            float v = avg[rr * W + cc];
                            if (float.IsNaN(v)) continue;
                            s += v; n++;
                        }
                    if (n > 0) add.Add((i, (float)(s / n))); else still.Add(i);
                }
                if (add.Count == 0) break;
                foreach (var (i, v) in add) avg[i] = v;
                empty = still;
            }
            return avg;
        }
    }

    /// <summary>A .las / .laz file as a height source (ground grid made on first use and cached).</summary>
    public sealed class LasSource : IHeightSource
    {
        public string Name { get; }
        public string FilePath { get; }
        public string Kind => "LIDAR";
        public bool IsLidar => true;
        public double Spacing { get; }
        public GeoBox Bounds { get; }
        public int VoidsFilled => grid?.VoidsFilled ?? 0;
        public readonly LasHeader Header;
        public double HeightUnitOverride = double.NaN;
        readonly string cacheFolder;
        MemoryGrid grid;
        readonly object gate = new object();
        public string GridError;

        public LasSource(string path, string cacheFolder)
        {
            FilePath = path; Name = Path.GetFileName(path); this.cacheFolder = cacheFolder;
            Header = LasReader.ReadHeader(path);
            if (Header.Crs == null) throw new InvalidDataException(Name + ": " + Header.CrsError);
            var box = GeoBox.Empty;
            foreach (var (x, y) in new[] { (Header.MinX, Header.MinY), (Header.MinX, Header.MaxY), (Header.MaxX, Header.MinY), (Header.MaxX, Header.MaxY),
                                           ((Header.MinX + Header.MaxX) / 2, Header.MinY), ((Header.MinX + Header.MaxX) / 2, Header.MaxY) })
                box = box.Add(Header.Crs.Inverse(x, y));
            Bounds = box;
            Spacing = GridStepMetres(Header);
        }

        /// <summary>Grid spacing in metres from the point density (about 45 % ground), rounded up to 0.5 m, 0.5..5 m.</summary>
        public static double GridStepMetres(LasHeader h)
        {
            double unit = h.Crs.IsGeographic ? 111320 : h.Crs.Unit;
            double area = Math.Max(1, (h.MaxX - h.MinX) * unit * (h.MaxY - h.MinY) * unit);
            double s = Math.Sqrt(area / Math.Max(1, h.Points * 0.45));
            return Math.Max(0.5, Math.Min(5, Math.Ceiling(s * 2) / 2));
        }

        string CachePath()
        {
            var fi = new FileInfo(FilePath);
            return Path.Combine(cacheFolder, $"{Path.GetFileNameWithoutExtension(FilePath)}_{fi.Length}_{fi.LastWriteTimeUtc.Ticks}.oregrid");
        }

        /// <summary>Grids the file now (or loads the cache). Safe to call from a background thread.</summary>
        public MemoryGrid EnsureGrid(Func<bool> cancelled = null)
        {
            lock (gate)
            {
                if (grid != null) return grid;
                string cp = CachePath();
                if (File.Exists(cp))
                {
                    try { grid = MemoryGrid.Load(cp); grid.Lidar = true; return grid; } catch { }
                }
                var h = Header;
                double unit = h.Crs.IsGeographic ? 111320 : h.Crs.Unit;
                double step = Spacing / unit;
                var g = new LidarGridder(h.MinX, h.MinY, h.MaxX, h.MaxY, step);
                foreach (var p in LasReader.ReadPoints(FilePath, cancelled)) g.Add(p);
                if (cancelled != null && cancelled()) return null;
                var data = g.Finish();
                double hs = !double.IsNaN(HeightUnitOverride) ? HeightUnitOverride : h.Crs.HeightUnit;
                grid = new MemoryGrid(Name, h.Crs, h.CrsText, g.W, g.H, g.X0, g.Y0, step, -step, data, hs) { Lidar = true };
                try { grid.Save(cp); } catch { }
                return grid;
            }
        }

        public bool TryGetHeight(LatLon p, out double metres)
        {
            metres = 0;
            if (!Bounds.Contains(p)) return false;
            try { var g = EnsureGrid(); return g != null && g.TryGetHeight(p, out metres); }
            catch (Exception ex) { GridError = ex.Message; return false; }
        }

        public void Dispose() { grid?.Dispose(); grid = null; }
    }
}
