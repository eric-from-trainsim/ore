// ORE - Other Route Editor
// File: Heights/HeightImport.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-21 17:16 UTC  Created (P7 height import, build steps 4-6). Plan() works out new heights for every sample of the
//                         chosen tiles without changing anything: each sample's latitude / longitude from the MSTS grid,
//                         the best height from the library, then
//                           offset   none (default, true heights), median of (formation - import) under the track, or a
//                                    typed value (user 2026-12-21);
//                           track    samples within the track half width keep their height, the import is blended in over
//                                    the cut and fill reach (smoothstep), unless "Replace and refit" is chosen;
//                           edges    tiles outside the area are not changed; imported tiles fade back to their current
//                                    heights over the edge band (64 m) along edges shared with them, so no cracks open;
//                           report   per tile: sources used, largest rise / fall, filled voids, samples with no data, and
//                                    places where the import and the track differ by more than the mismatch amount (5 m).
//                         The grid can be made finer on import (4 / 2 / 1 m, P5 Resample), and missing tiles inside the area
//                         can be created (P5 NewTile, td_idx.dat updated). Apply() writes a plan as one undo step;
//                         "Replace and refit" writes the import everywhere and then runs P5 cut and fill along the track.
//   2026-12-22 17:51 UTC  Each sample's height is read with the route's lat / lon offset, like the imagery.
//   2026-12-23 23:09 UTC  User: drop-outs in the source heights are filled from the ground round them (ImportOptions.Repair, TerrainRepair),
//                         counted per tile in the report.
//   2026-12-27 04:36 UTC  Plan: joined = tiles that get their heights from the same source at another moment (tile jobs of the plan view);
//                         no fade to the present heights along an edge with them.
//   2026-12-29 16:46 UTC  Heights read for the work are let go afterwards, but for those the next tile may use (HeightMemory).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ORE.Geo;
using ORE.Terrain;

namespace ORE.Heights
{
    public enum OffsetMode { None, Median, Typed }

    public sealed class ImportOptions
    {
        public HeightKinds Kinds = HeightKinds.All;
        public OffsetMode Offset = OffsetMode.None;
        public double TypedOffset;
        /// <summary>True = keep heights under track and blend (Apply); false = Replace and refit.</summary>
        public bool KeepTrack = true;
        /// <summary>Half width of the kept strip under track (P5 track lock: 1.5 m + margin).</summary>
        public double TrackHalfWidth = 3.5;
        public double Reach = 40;
        public double EdgeBand = 64;
        public double Mismatch = 5;
        public double Ballast = 0.5;
        public bool CreateMissing;
        /// <summary>0 = keep each tile's grid; else a finer spacing (4, 2, 1 m).</summary>
        public float Grid;
        public float NewTileGrid = 8;
        /// <summary>Fill drop-outs, spikes and small gaps of the source from the heights round them (TerrainRepair).</summary>
        public bool Repair = true;
    }

    public sealed class TileImport
    {
        public int X, Z;
        public bool Create;
        public float Size;
        public int Count;
        public float[] Current;   // heights now (on the target grid), NaN for a tile still to be created
        public float[] Imported;  // source heights (NaN = no data)
        public float[] Result;    // heights to write (NaN = leave as is)
        public double MaxUp, MaxDown;
        public int NoData, Changed;
        public readonly Dictionary<string, int> Used = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public readonly List<(double WX, double WZ, double Diff)> Mismatches = new List<(double, double, double)>();
        public RepairResult Repaired;
        public string Name => TerrainTile.NameOf(X, Z);
    }

    public sealed class ImportPlan
    {
        public readonly List<TileImport> Tiles = new List<TileImport>();
        public readonly List<string> Skipped = new List<string>();
        public double Offset;
        public int OffsetSamples;
        public ImportOptions Options;
        public int VoidsFilled;
        public bool Cancelled;

        public string Report()
        {
            var sb = new StringBuilder();
            var inv = CultureInfo.InvariantCulture;
            sb.AppendLine(string.Format(inv, "Height import: {0} tile(s), offset {1:+0.00;-0.00;0} m ({2}), {3}.", Tiles.Count, Offset,
                Options.Offset == OffsetMode.None ? "none, true heights" : Options.Offset == OffsetMode.Median ? $"median at the track, {OffsetSamples} track samples" : "typed",
                Options.KeepTrack ? "track heights kept, blended over " + Options.Reach.ToString("0", inv) + " m" : "replace and refit"));
            if (VoidsFilled > 0) sb.AppendLine($"{VoidsFilled} lookups used filled voids.");
            foreach (var t in Tiles)
            {
                sb.Append(string.Format(inv, "{0} ({1} {2}){3}: {4:0.##} m grid, changed {5}, up {6:0.0} m, down {7:0.0} m", t.Name, t.X, t.Z, t.Create ? " NEW" : "", t.Size, t.Changed, t.MaxUp, -t.MaxDown));
                if (t.NoData > 0) sb.Append($", {t.NoData} samples without data");
                sb.Append(". Source: " + (t.Used.Count == 0 ? "none" : string.Join(", ", t.Used.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {100.0 * kv.Value / Math.Max(1, t.Count * t.Count):0}%"))));
                if (t.Repaired != null && t.Repaired.Total > 0) sb.Append(". Repaired: " + t.Repaired);
                sb.AppendLine();
                foreach (var m in t.Mismatches.Take(20))
                {
                    int mtx = MstsTerrainStore.TileOf(m.WX), mtz = MstsTerrainStore.TileOf(m.WZ);
                    sb.AppendLine(string.Format(inv, "    track {0:+0.0;-0.0} m from the import at tile {1} {2}, x {3:0} z {4:0}: {5}", m.Diff, mtx, mtz,
                        MstsTerrainStore.LocalOf(m.WX, mtx), MstsTerrainStore.LocalOf(m.WZ, mtz), m.Diff > 0 ? "embankment or bridge" : "cutting or tunnel"));
                }
                if (t.Mismatches.Count > 20) sb.AppendLine($"    ... {t.Mismatches.Count - 20} more places");
            }
            foreach (var s in Skipped) sb.AppendLine("Skipped: " + s);
            return sb.ToString();
        }
    }

    public static class HeightImport
    {
        static double Smooth(double t) { t = Math.Max(0, Math.Min(1, t)); return t * t * (3 - 2 * t); }

        /// <summary>Works out the import for the tiles (nothing is changed). track: the TDB corridor with a reach of at least
        /// TrackHalfWidth + Reach (null = no track).</summary>
        public static ImportPlan Plan(MstsTerrainStore store, HeightLibrary lib, IList<(int X, int Z)> tiles, ImportOptions o, TrackCorridor track,
                                      object storeLock = null, CancellationToken ct = default, Action<double> progress = null, IEnumerable<(int X, int Z)> joined = null)
        {
            try { return WorkOut(store, lib, tiles, o, track, storeLock, ct, progress, joined); }
            finally { HeightMemory.Trim(HeightMemory.Rest); }
        }

        static ImportPlan WorkOut(MstsTerrainStore store, HeightLibrary lib, IList<(int X, int Z)> tiles, ImportOptions o, TrackCorridor track,
                                  object storeLock, CancellationToken ct, Action<double> progress, IEnumerable<(int X, int Z)> joined)
        {
            var plan = new ImportPlan { Options = o };
            storeLock = storeLock ?? new object();
            var area = new HashSet<(int, int)>(tiles);
            if (joined != null) area.UnionWith(joined);
            var list = new List<TileImport>();
            foreach (var (x, z) in tiles.Distinct())
            {
                TerrainTile tile;
                lock (storeLock) tile = store.Tile(x, z);
                if (tile == null && !o.CreateMissing) { plan.Skipped.Add($"{TerrainTile.NameOf(x, z)} ({x} {z}): no terrain tile (Create missing tiles is off)"); continue; }
                float size = tile?.SampleSize ?? (o.Grid > 0 ? o.Grid : o.NewTileGrid);
                if (tile != null && o.Grid > 0 && o.Grid < size)
                {
                    int cnt = (int)Math.Round(TerrainTile.TileSize / o.Grid);
                    if (cnt % tile.PatchCount == 0 && cnt / tile.PatchCount <= 180) size = o.Grid;
                    else plan.Skipped.Add($"{tile.BaseName}: a {o.Grid} m grid does not fit its patches; kept {size} m");
                }
                list.Add(new TileImport { X = x, Z = z, Create = tile == null, Size = size, Count = (int)Math.Round(TerrainTile.TileSize / size) });
            }

            int done = 0;
            var po = new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) };
            try
            {
                Parallel.ForEach(list, po, t =>
                {
                    int n = t.Count;
                    t.Current = new float[n * n]; t.Imported = new float[n * n];
                    TerrainTile tile;
                    lock (storeLock) tile = store.Tile(t.X, t.Z);
                    lock (storeLock)
                        for (int sz = 0; sz < n; sz++)
                            for (int sx = 0; sx < n; sx++)
                            {
                                if (tile == null) { t.Current[sz * n + sx] = float.NaN; continue; }
                                if (Math.Abs(tile.SampleSize - t.Size) < 1e-4) t.Current[sz * n + sx] = tile.Height(sx, sz);
                                else t.Current[sz * n + sx] = store.Elevation(MstsTerrainStore.WorldX(t.X, -1024f + sx * t.Size), MstsTerrainStore.WorldZ(t.Z, 1024f - sz * t.Size)) ?? float.NaN;
                            }
                    // With a margin, so a fault on the edge is judged by the ground on both sides, the same way in both tiles.
                    int pad = o.Repair ? (int)Math.Ceiling(TerrainRepair.Margin / t.Size) : 0, w = n + 2 * pad;
                    var read = new float[w * w];
                    var cand = lib.Covering(HeightDownloader.TileBox(t.X, t.Z, 20 + pad * t.Size), o.Kinds);
                    for (int sz = -pad; sz < n + pad; sz++)
                    {
                        if (ct.IsCancellationRequested) return;
                        for (int sx = -pad; sx < n + pad; sx++)
                        {
                            bool inside = sx >= 0 && sz >= 0 && sx < n && sz < n;
                            var p = ORE.Imagery.ImageryOffset.PlaceOf(t.X, t.Z, -1024.0 + sx * t.Size, 1024.0 - sz * t.Size);
                            if (cand.Count > 0 && lib.TryGetHeight(p, out double h, out var used, cand, o.Kinds))
                            {
                                read[(sz + pad) * w + sx + pad] = (float)h;
                                if (inside) lock (t.Used) t.Used[used.Name] = t.Used.TryGetValue(used.Name, out int c) ? c + 1 : 1;
                            }
                            else read[(sz + pad) * w + sx + pad] = float.NaN;
                        }
                    }
                    if (o.Repair) t.Repaired = RepairedInside(read, w, n, pad, t.Size);
                    for (int i = 0; i < n * n; i++)
                    {
                        t.Imported[i] = read[(i / n + pad) * w + i % n + pad];
                        if (float.IsNaN(t.Imported[i])) t.NoData++;
                    }
                    progress?.Invoke(0.8 * Interlocked.Increment(ref done) / list.Count);
                });
            }
            catch (OperationCanceledException) { plan.Cancelled = true; return plan; }
            if (ct.IsCancellationRequested) { plan.Cancelled = true; return plan; }

            // Offset
            double hw = o.TrackHalfWidth;
            if (o.Offset == OffsetMode.Typed) plan.Offset = o.TypedOffset;
            else if (o.Offset == OffsetMode.Median && track != null)
            {
                var diffs = new List<double>();
                foreach (var t in list)
                {
                    int n = t.Count;
                    for (int i = 0; i < n * n; i++)
                    {
                        if (float.IsNaN(t.Imported[i])) continue;
                        double wx = MstsTerrainStore.WorldX(t.X, -1024f + (i % n) * t.Size), wz = MstsTerrainStore.WorldZ(t.Z, 1024f - (i / n) * t.Size);
                        if (track.Nearest(wx, wz, out double d, out float railY, out _, out _) && d <= hw) diffs.Add(railY - o.Ballast - t.Imported[i]);
                    }
                }
                if (diffs.Count > 0) { diffs.Sort(); plan.Offset = diffs[diffs.Count / 2]; plan.OffsetSamples = diffs.Count; }
            }

            // Results
            foreach (var t in list)
            {
                if (ct.IsCancellationRequested) { plan.Cancelled = true; return plan; }
                int n = t.Count;
                t.Result = new float[n * n];
                var outside = new List<(double X0, double Z0, double X1, double Z1)>(); // neighbour tiles not in the area (world rectangles)
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dz == 0) continue;
                        int nx = t.X + dx, nz = t.Z + dz;
                        if (area.Contains((nx, nz))) continue;
                        bool exists;
                        lock (storeLock) exists = store.Tile(nx, nz) != null;
                        if (!exists) continue;
                        outside.Add((nx * 2048.0 - 1024, nz * 2048.0 - 1024, nx * 2048.0 + 1024, nz * 2048.0 + 1024));
                    }
                double lastMx = double.MaxValue, lastMz = double.MaxValue;
                for (int i = 0; i < n * n; i++)
                {
                    float imp = t.Imported[i], cur = t.Current[i];
                    double wx = MstsTerrainStore.WorldX(t.X, -1024f + (i % n) * t.Size), wz = MstsTerrainStore.WorldZ(t.Z, 1024f - (i / n) * t.Size);
                    if (float.IsNaN(imp)) { t.Result[i] = float.NaN; continue; }
                    double target = imp + plan.Offset, res = target;
                    double d = double.MaxValue; float railY = 0;
                    bool near = track != null && track.Nearest(wx, wz, out d, out railY, out _, out _);
                    if (near && d <= hw)
                    {
                        double diff = railY - o.Ballast - target;
                        if (Math.Abs(diff) > o.Mismatch && (Math.Abs(wx - lastMx) > 50 || Math.Abs(wz - lastMz) > 50))
                        {
                            t.Mismatches.Add((wx, wz, diff));
                            lastMx = wx; lastMz = wz;
                        }
                    }
                    double baseH = float.IsNaN(cur) ? double.NaN : cur;
                    if (o.KeepTrack && near && !double.IsNaN(baseH))
                    {
                        if (d <= hw) res = baseH;
                        else if (d < hw + o.Reach) res = baseH + (target - baseH) * Smooth((d - hw) / o.Reach);
                    }
                    if (outside.Count > 0 && o.EdgeBand > 0)
                    {
                        double e = double.MaxValue;
                        foreach (var r in outside)
                        {
                            double ex = Math.Max(0, Math.Max(r.X0 - wx, wx - r.X1)), ez = Math.Max(0, Math.Max(r.Z0 - wz, wz - r.Z1));
                            e = Math.Min(e, Math.Sqrt(ex * ex + ez * ez));
                        }
                        if (e < o.EdgeBand)
                        {
                            double refH = baseH;
                            if (double.IsNaN(refH))
                            {
                                var (qx, qz) = NearestInside(wx, wz, outside);
                                lock (storeLock) refH = store.Elevation(qx, qz) ?? res;
                            }
                            res = refH + (res - refH) * Smooth(e / o.EdgeBand);
                        }
                    }
                    t.Result[i] = (float)res;
                    if (!double.IsNaN(baseH))
                    {
                        double ch = res - baseH;
                        if (Math.Abs(ch) > 0.005) t.Changed++;
                        t.MaxUp = Math.Max(t.MaxUp, ch); t.MaxDown = Math.Min(t.MaxDown, ch);
                    }
                    else t.Changed++;
                }
            }
            plan.Tiles.AddRange(list);
            plan.VoidsFilled = lib.Sources.Sum(s => s.VoidsFilled);
            progress?.Invoke(1);
            return plan;
        }

        /// <summary>Repairs the heights read for a tile and its margin; the result counts the tile's own samples only.</summary>
        static RepairResult RepairedInside(float[] read, int w, int n, int pad, double size)
        {
            var before = (float[])read.Clone();
            var all = TerrainRepair.Fill(read, w, w, size);
            var own = new RepairResult();
            for (int i = 0; i < n * n && all.Total > 0; i++)
            {
                int at = (i / n + pad) * w + i % n + pad;
                if (!all.Mask[at]) continue;
                double change = read[at] - before[at];
                if (double.IsNaN(change)) own.Missing++;
                else if (change > -0.5) { own.Dropouts++; own.Deepest = Math.Max(own.Deepest, change); }
                else { own.Spikes++; own.Highest = Math.Max(own.Highest, -change); }
            }
            return own;
        }

        // Nearest point inside the nearest outside tile (a new tile's edge reference height).
        static (double, double) NearestInside(double wx, double wz, List<(double X0, double Z0, double X1, double Z1)> rects)
        {
            var r = rects.OrderBy(q => Math.Max(0, Math.Max(q.X0 - wx, wx - q.X1)) + Math.Max(0, Math.Max(q.Z0 - wz, wz - q.Z1))).First();
            return (Math.Max(r.X0 + 0.01, Math.Min(r.X1 - 0.01, wx)), Math.Max(r.Z0 + 0.01, Math.Min(r.Z1 - 0.01, wz)));
        }

        /// <summary>Writes the plan (one undo snapshot). With refit, cut and fill runs along the track in the area afterwards.
        /// Returns the number of samples written.</summary>
        public static int Apply(MstsTerrainStore store, MstsTerrainStore.Snapshot undo, ImportPlan plan, TrackCorridor refitTrack = null, CutFillSettings refit = null)
        {
            int written = 0;
            foreach (var t in plan.Tiles)
            {
                var tile = store.Tile(t.X, t.Z);
                if (tile == null)
                {
                    if (!t.Create) continue;
                    tile = TerrainEdits.NewTile(store, undo, t.X, t.Z, t.Size);
                    if (tile == null) continue;
                }
                else if (Math.Abs(tile.SampleSize - t.Size) > 1e-4) TerrainEdits.Resample(store, undo, tile, t.Size);
                if (tile.SampleCount != t.Count) continue;
                undo.Keep(tile);
                float lo = float.MaxValue, hi = float.MinValue;
                foreach (float v in t.Result) if (!float.IsNaN(v)) { lo = Math.Min(lo, v); hi = Math.Max(hi, v); }
                if (lo > hi) continue;
                lo = Math.Min(lo, tile.MinHeight()); hi = Math.Max(hi, tile.MaxHeight());
                if (lo < tile.Floor || (hi - tile.Floor) / tile.Scale > ushort.MaxValue) tile.Reencode(lo, hi);
                int n = t.Count;
                for (int i = 0; i < n * n; i++)
                {
                    float v = t.Result[i];
                    if (float.IsNaN(v)) continue;
                    tile.SetHeight(i % n, i / n, v);
                    written++;
                }
            }
            if (!plan.Options.KeepTrack && refitTrack != null && refit != null && refitTrack.Count > 0)
            {
                var area = new HashSet<(int, int)>(plan.Tiles.Select(t => (t.X, t.Z)));
                var local = new TrackCorridor(refitTrack.MaxReach);
                foreach (var (a, b) in refitTrack.All)
                    if (area.Contains((MstsTerrainStore.TileOf(a.X), MstsTerrainStore.TileOf(a.Z))) || area.Contains((MstsTerrainStore.TileOf(b.X), MstsTerrainStore.TileOf(b.Z))))
                        local.AddLine(new[] { a, b });
                if (local.Count > 0) TerrainEdits.CutFill(store, undo, local, refit);
            }
            return written;
        }
    }
}
