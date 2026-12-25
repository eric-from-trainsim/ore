// ORE - Other Route Editor
// File: Heights/HeightLibrary.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-21 17:14 UTC  Created (P7 height import, build step 3). The heights folders (setting terrainHeightsFolder,
//                         default %AppData%\Open Rails\ORE\Heights, plus geoPath from TSRE's settings.txt when set) scanned for .hgt, .tif /
//                         .tiff, .las / .laz and .oregrid (gridded LIDAR); files that can't be read are listed in Problems.
//                         Best available per point: the finest spacing among the files covering it, LIDAR first when it
//                         is at least as fine (user 2026-12-21: LIDAR preferred when finer); a void falls through to the
//                         next file. A filter limits the kinds (LIDAR / GeoTIFF / SRTM). Files are indexed by 0.25 degree
//                         cells so a lookup only tries the few files there.
//   2026-12-23 22:36 UTC  User: ORE writes to UserData beside ORE.exe, not to AppData\Roaming (ProgramFolders).
//   2026-12-23 23:09 UTC  Heights between two files side by side come from both (drop-outs along file edges).
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ORE.Geo;

namespace ORE.Heights
{
    [Flags]
    public enum HeightKinds { None = 0, Lidar = 1, GeoTiff = 2, Srtm = 4, All = 7 }

    public sealed class HeightLibrary : IDisposable
    {
        public readonly List<string> Folders = new List<string>();
        public readonly string CacheFolder;
        public readonly List<IHeightSource> Sources = new List<IHeightSource>();
        public readonly List<string> Problems = new List<string>();
        readonly Dictionary<(int, int), List<IHeightSource>> cells = new Dictionary<(int, int), List<IHeightSource>>();
        const double Cell = 0.25;

        public static string DefaultFolder => Path.Combine(ProgramFolders.UserData, "Heights");

        public HeightLibrary(IEnumerable<string> folders, string cacheFolder = null)
        {
            foreach (var f in folders.Where(f => !string.IsNullOrWhiteSpace(f)))
                if (!Folders.Any(x => string.Equals(Path.GetFullPath(x), Path.GetFullPath(f), StringComparison.OrdinalIgnoreCase))) Folders.Add(f);
            CacheFolder = cacheFolder ?? Path.Combine(Folders.FirstOrDefault() ?? DefaultFolder, "cache");
        }

        /// <summary>Reads the headers of every height file in the folders (no heights are loaded yet).</summary>
        public void Scan(Action<string> progress = null)
        {
            foreach (var s in Sources) s.Dispose();
            Sources.Clear(); cells.Clear(); Problems.Clear();
            foreach (var folder in Folders.Where(Directory.Exists))
            {
                IEnumerable<string> files;
                try { files = Directory.EnumerateFiles(folder, "*.*", SearchOption.AllDirectories).ToList(); }
                catch (Exception ex) { Problems.Add(folder + ": " + ex.Message); continue; }
                foreach (var file in files)
                {
                    if (IsInside(file, CacheFolder)) continue;
                    var ext = Path.GetExtension(file).ToLowerInvariant();
                    try
                    {
                        IHeightSource src = null;
                        switch (ext)
                        {
                            case ".hgt": src = new HgtSource(file); break;
                            case ".tif": case ".tiff": src = new GeoTiffSource(file); break;
                            case ".las": case ".laz": src = new LasSource(file, CacheFolder); break;
                            case ".oregrid": src = MemoryGrid.Load(file); break;
                        }
                        if (src != null) { Add(src); progress?.Invoke(Path.GetFileName(file)); }
                    }
                    catch (Exception ex) { Problems.Add(Path.GetFileName(file) + ": " + ex.Message); }
                }
            }
        }

        static bool IsInside(string file, string folder)
        {
            if (string.IsNullOrEmpty(folder)) return false;
            var f = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return Path.GetFullPath(file).StartsWith(f, StringComparison.OrdinalIgnoreCase);
        }

        public void Add(IHeightSource src)
        {
            Sources.Add(src);
            var b = src is GridSource g ? g.Reach : src.Bounds;
            for (int la = (int)Math.Floor(b.South / Cell); la <= (int)Math.Floor(b.North / Cell); la++)
                for (int lo = (int)Math.Floor(b.West / Cell); lo <= (int)Math.Floor(b.East / Cell); lo++)
                {
                    if (!cells.TryGetValue((la, lo), out var list)) cells[(la, lo)] = list = new List<IHeightSource>();
                    list.Add(src);
                    list.Sort(Compare);
                }
        }

        /// <summary>Finest first; LIDAR ahead of a grid of the same spacing.</summary>
        static int Compare(IHeightSource a, IHeightSource b) => Rank(a).CompareTo(Rank(b));
        static double Rank(IHeightSource s) => s.Spacing * (s.IsLidar ? 0.98 : 1);

        public bool HasFile(string fileName) => Sources.Any(s => string.Equals(Path.GetFileName(s.FilePath), fileName, StringComparison.OrdinalIgnoreCase));

        public static HeightKinds KindOf(IHeightSource s) => s.IsLidar ? HeightKinds.Lidar : s.Kind == "SRTM" ? HeightKinds.Srtm : HeightKinds.GeoTiff;

        /// <summary>Files covering a box, best first.</summary>
        public List<IHeightSource> Covering(GeoBox box, HeightKinds kinds = HeightKinds.All)
        {
            var set = new HashSet<IHeightSource>();
            for (int la = (int)Math.Floor(box.South / Cell); la <= (int)Math.Floor(box.North / Cell); la++)
                for (int lo = (int)Math.Floor(box.West / Cell); lo <= (int)Math.Floor(box.East / Cell); lo++)
                    if (cells.TryGetValue((la, lo), out var list))
                        foreach (var s in list) if (s.Bounds.Intersects(box) && (KindOf(s) & kinds) != 0) set.Add(s);
            var res = set.ToList();
            res.Sort(Compare);
            return res;
        }

        /// <summary>Best height at a point among the given candidates (from Covering), or all files.</summary>
        public bool TryGetHeight(LatLon p, out double metres, out IHeightSource used, IList<IHeightSource> candidates = null, HeightKinds kinds = HeightKinds.All)
        {
            used = null; metres = 0;
            IList<IHeightSource> list = candidates;
            if (list == null && !cells.TryGetValue(((int)Math.Floor(p.Lat / Cell), (int)Math.Floor(p.Lon / Cell)), out var l)) return false;
            list = list ?? cells[((int)Math.Floor(p.Lat / Cell), (int)Math.Floor(p.Lon / Cell))];
            // Between two files of the same spacing both count, so the ground goes on across their edge.
            double sum = 0, weights = 0;
            foreach (var s in list)
            {
                if ((KindOf(s) & kinds) == 0) continue;
                if (weights > 0 && Math.Abs(s.Spacing - used.Spacing) > 0.02 * used.Spacing)
                {
                    if (weights >= 0.25) break;
                    sum = weights = 0; used = null;
                }
                double height, weight = 1;
                if (!(s is GridSource grid ? grid.TryGetHeight(p, out height, out weight) : s.Bounds.Contains(p) & s.TryGetHeight(p, out height)) || weight <= 0) continue;
                if (weight >= 0.9999) { metres = height; used = s; return true; }
                sum += weight * height; weights += weight; used ??= s;
                if (weights >= 0.9999) break;
            }
            if (weights >= 0.25) { metres = sum / weights; return true; }
            used = null; metres = 0;
            return false;
        }

        public void Dispose() { foreach (var s in Sources) s.Dispose(); Sources.Clear(); cells.Clear(); }
    }
}
