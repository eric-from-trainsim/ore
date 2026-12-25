// ORE - Other Route Editor
// File: Terrain/TerrainRepair.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-23 23:08 UTC  Created (user request): drop-outs, spikes and missing points in terrain heights, found by comparing
//                         every sample with the ground on both sides of it, and filled from the surrounding good samples.
//                         Used by the height import (on the source heights) and by Tools > Repair terrain drop-outs.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace ORE.Terrain
{
    public sealed class RepairResult
    {
        /// <summary>Samples filled because they were far below or above the ground around them, or had no height.</summary>
        public int Dropouts, Spikes, Missing;
        /// <summary>Largest correction upwards and downwards in metres.</summary>
        public double Deepest, Highest;
        /// <summary>The samples that were filled.</summary>
        public bool[] Mask;
        public int Total => Dropouts + Spikes + Missing;

        public void Add(RepairResult o)
        {
            Dropouts += o.Dropouts; Spikes += o.Spikes; Missing += o.Missing;
            Deepest = Math.Max(Deepest, o.Deepest); Highest = Math.Max(Highest, o.Highest);
        }

        public override string ToString()
        {
            var parts = new List<string>();
            if (Dropouts > 0) parts.Add(Dropouts + " drop-out samples (up to " + Deepest.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " m too low)");
            if (Spikes > 0) parts.Add(Spikes + " spike samples (up to " + Highest.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " m too high)");
            if (Missing > 0) parts.Add(Missing + " samples without a height");
            return parts.Count == 0 ? "no drop-outs" : string.Join(", ", parts);
        }
    }

    public static class TerrainRepair
    {
        /// <summary>Half widths in metres of the holes and spikes looked for: up to 64 m across.</summary>
        static readonly double[] Radii = { 8, 16, 24, 32 };
        /// <summary>Unrealistic = both sides at least this steep over the half width (spikes: steeper, as a bank made for track
        /// stands out in the same way) ...</summary>
        const double LeastSlope = 1.5, LeastSpike = 2.5;
        /// <summary>... and this many times steeper than the ground within about 300 m. Measured on real heights of Zion, Bryce,
        /// Grand Canyon, Yosemite, Black Canyon, Monument Valley, Matterhorn and Eiger: at 4 real gorges and towers are
        /// taken for errors, at 8 next to nothing.</summary>
        const double TimesSteeper = 8;
        /// <summary>Samples this far from a found one that are still off belong to the same fault.</summary>
        const double Flank = 24;
        /// <summary>Extra samples needed round a tile, in metres.</summary>
        public const double Margin = 72;

        /// <summary>Repairs a grid of heights (rows of width samples, size metres apart, NaN = no height) in place. Areas without
        /// heights wider than 64 m stay NaN. keep: true for a found sample that is right after all (index, too low).</summary>
        public static RepairResult Fill(float[] h, int width, int depth, double size, Func<int, bool, bool> keep = null)
        {
            var count = width * depth;
            var result = new RepairResult { Mask = new bool[count] };
            var slope = UsualSlope(h, width, depth, size);
            if (slope == null) return result;
            var low = new bool[count]; var high = new bool[count];
            float[] closed = null, opened = null;
            var last = 0;
            foreach (var radius in Radii)
            {
                var k = Math.Max(1, (int)Math.Round(radius / size));
                if (k == last) continue;
                last = k;
                var reach = k * size;
                closed = Extreme(Extreme(h, width, depth, k, true), width, depth, k, false);
                opened = Extreme(Extreme(h, width, depth, k, false), width, depth, k, true);
                for (var i = 0; i < count; i++)
                {
                    if (float.IsNaN(h[i])) continue;
                    var limit = TimesSteeper * slope[i] * reach;
                    if (closed[i] - h[i] > Math.Max(limit, LeastSlope * reach) && (keep == null || !keep(i, true))) low[i] = true;
                    else if (h[i] - opened[i] > Math.Max(limit, LeastSpike * reach) && (keep == null || !keep(i, false))) high[i] = true;
                }
            }
            // The flanks: a fault read between two source points is only partly off.
            var flank = Math.Max(1, (int)Math.Round(Flank / size));
            var nearLow = Near(low, width, depth, flank); var nearHigh = Near(high, width, depth, flank);
            var mask = result.Mask;
            for (var i = 0; i < count; i++)
            {
                if (float.IsNaN(h[i])) continue;
                var little = Math.Max(0.5, 6 * slope[i]);
                if (!low[i] && nearLow != null && nearLow[i] && closed[i] - h[i] > little && (keep == null || !keep(i, true))) low[i] = true;
                if (!high[i] && nearHigh != null && nearHigh[i] && h[i] - opened[i] > little && (keep == null || !keep(i, false))) high[i] = true;
                mask[i] = low[i] || high[i];
            }
            result.Missing = NarrowGaps(h, mask, width, depth, Math.Max(1, (int)Math.Round(Radii[Radii.Length - 1] / size)));
            if (!mask.Contains(true)) return result;

            var before = (float[])h.Clone();
            Interpolate(h, mask, width, depth);
            for (var i = 0; i < count; i++)
            {
                if (!mask[i] || float.IsNaN(before[i])) continue;
                var change = h[i] - before[i];
                if (low[i]) { result.Dropouts++; result.Deepest = Math.Max(result.Deepest, change); }
                else { result.Spikes++; result.Highest = Math.Max(result.Highest, -change); }
            }
            return result;
        }

        /// <summary>Repairs one terrain tile, looking across its edges. Cuttings and embankments of the track stay: near track only
        /// ground well below or above the formation counts as a fault. track may be null.</summary>
        public static RepairResult Tile(MstsTerrainStore store, MstsTerrainStore.Snapshot undo, TerrainTile tile, TrackCorridor track, double ballast)
        {
            var n = tile.SampleCount; var size = tile.SampleSize;
            var pad = (int)Math.Ceiling(Margin / size); var w = n + 2 * pad;
            var h = new float[w * w];
            double X(int i) => MstsTerrainStore.WorldX(tile.TileX, -1024f + (i % w - pad) * size);
            double Z(int i) => MstsTerrainStore.WorldZ(tile.TileZ, 1024f - (i / w - pad) * size);
            for (var i = 0; i < h.Length; i++)
            {
                int x = i % w - pad, z = i / w - pad;
                h[i] = x >= 0 && z >= 0 && x < n && z < n ? tile.Height(x, z) : store.Elevation(X(i), Z(i)) ?? float.NaN;
            }
            Func<int, bool, bool> keep = null;
            if (track != null && track.Count > 0)
                keep = (i, tooLow) => track.Nearest(X(i), Z(i), out _, out var rail, out _, out _)
                    && (tooLow ? h[i] > rail - ballast - 3 : h[i] < rail - ballast + 3);
            var all = Fill(h, w, w, size, keep);
            var result = new RepairResult();
            if (all.Total == 0) return result;
            for (var z = 0; z < n; z++)
                for (var x = 0; x < n; x++)
                {
                    var i = (z + pad) * w + x + pad;
                    if (!all.Mask[i]) continue;
                    var height = h[i];
                    // Not up through the track where a cutting is crossed.
                    if (track != null && track.Nearest(X(i), Z(i), out var d, out var rail, out _, out _) && d <= 3.5) height = Math.Min(height, (float)(rail - ballast));
                    var change = height - tile.Height(x, z);
                    if (Math.Abs(change) < 0.01) continue;
                    if (result.Total == 0) MakeRoom(undo, tile, h, all.Mask);
                    TerrainEdits.SetSample(undo, tile, x, z, height);
                    if (change > -0.5) { result.Dropouts++; result.Deepest = Math.Max(result.Deepest, change); }
                    else { result.Spikes++; result.Highest = Math.Max(result.Highest, -change); }
                }
            return result;
        }

        static void MakeRoom(MstsTerrainStore.Snapshot undo, TerrainTile tile, float[] h, bool[] mask)
        {
            undo.Keep(tile);
            float lo = tile.MinHeight(), hi = tile.MaxHeight();
            for (var i = 0; i < h.Length; i++) if (mask[i] && !float.IsNaN(h[i])) { lo = Math.Min(lo, h[i]); hi = Math.Max(hi, h[i]); }
            if (lo < tile.Floor || (hi - tile.Floor) / tile.Scale > ushort.MaxValue) tile.Reencode(lo, hi);
        }

        /// <summary>For every sample the slope that 80 % of the ground within about 300 m stays below; null without any slope.</summary>
        static float[] UsualSlope(float[] h, int width, int depth, double size)
        {
            const int Bins = 256; const double Bin = 0.02;
            var step = Math.Max(1, (int)Math.Round(8 / size));
            var block = Math.Max(1, (int)Math.Round(64 / (step * size))) * step;
            int across = (width + block - 1) / block, down = (depth + block - 1) / block;
            var bins = new int[across * down][];
            var any = false;
            for (var z = 0; z + step < depth; z += step)
                for (var x = 0; x + step < width; x += step)
                {
                    float a = h[z * width + x], b = h[z * width + x + step], c = h[(z + step) * width + x];
                    if (float.IsNaN(a) || float.IsNaN(b) || float.IsNaN(c)) continue;
                    var s = Math.Sqrt((double)(b - a) * (b - a) + (double)(c - a) * (c - a)) / (step * size);
                    var cell = z / block * across + x / block;
                    (bins[cell] ?? (bins[cell] = new int[Bins]))[Math.Min(Bins - 1, (int)(s / Bin))]++;
                    any = true;
                }
            if (!any) return null;
            var typical = new float[bins.Length];
            for (var bz = 0; bz < down; bz++)
                for (var bx = 0; bx < across; bx++)
                {
                    var sum = new int[Bins]; long total = 0;
                    for (var z = Math.Max(0, bz - 4); z <= Math.Min(down - 1, bz + 4); z++)
                        for (var x = Math.Max(0, bx - 4); x <= Math.Min(across - 1, bx + 4); x++)
                            if (bins[z * across + x] is int[] part) for (var i = 0; i < Bins; i++) { sum[i] += part[i]; total += part[i]; }
                    long seen = 0; var at = 0;
                    while (at < Bins - 1 && (seen += sum[at]) < 0.8 * total) at++;
                    typical[bz * across + bx] = (float)((at + 1) * Bin);
                }
            var slope = new float[h.Length];
            for (var i = 0; i < slope.Length; i++) slope[i] = typical[i / width / block * across + i % width / block];
            return slope;
        }

        /// <summary>Highest or lowest height in the square of k samples to each side; samples without a height are passed over.</summary>
        static float[] Extreme(float[] h, int width, int depth, int k, bool highest)
        {
            var rows = new float[h.Length]; var result = new float[h.Length];
            Parallel.For(0, depth, z => Line(h, rows, z * width, 1, width, k, highest));
            Parallel.For(0, width, x => Line(rows, result, x, width, depth, k, highest));
            return result;
        }

        static void Line(float[] from, float[] to, int start, int step, int n, int k, bool highest)
        {
            // Queue of samples that can still become the extreme of a window.
            var queue = new int[n]; int head = 0, tail = 0, next = 0;
            for (var i = 0; i < n; i++)
            {
                for (; next < n && next <= i + k; next++)
                {
                    var v = from[start + next * step];
                    if (float.IsNaN(v)) continue;
                    while (tail > head && (highest ? from[start + queue[tail - 1] * step] <= v : from[start + queue[tail - 1] * step] >= v)) tail--;
                    queue[tail++] = next;
                }
                while (head < tail && queue[head] < i - k) head++;
                to[start + i * step] = head < tail ? from[start + queue[head] * step] : float.NaN;
            }
        }

        static bool[] Near(bool[] mask, int width, int depth, int k)
        {
            if (!mask.Contains(true)) return null;
            var v = new float[mask.Length];
            for (var i = 0; i < v.Length; i++) v[i] = mask[i] ? 1 : 0;
            return Array.ConvertAll(Extreme(v, width, depth, k, true), x => x > 0.5f);
        }

        /// <summary>Marks the samples without a height in gaps no wider than 2 k; returns how many.</summary>
        static int NarrowGaps(float[] h, bool[] mask, int width, int depth, int k)
        {
            if (!h.Any(float.IsNaN)) return 0;
            var near = Extreme(h, width, depth, k, true);
            var seen = new bool[h.Length]; var found = 0;
            var gap = new List<int>();
            for (var first = 0; first < h.Length; first++)
            {
                if (seen[first] || !float.IsNaN(h[first])) continue;
                gap.Clear(); gap.Add(first); seen[first] = true;
                var narrow = true;
                for (var at = 0; at < gap.Count; at++)
                {
                    var i = gap[at];
                    if (float.IsNaN(near[i])) narrow = false;
                    foreach (var j in Neighbours(i, width, depth))
                        if (!seen[j] && float.IsNaN(h[j])) { seen[j] = true; gap.Add(j); }
                }
                if (!narrow) continue;
                foreach (var i in gap) mask[i] = true;
                found += gap.Count;
            }
            return found;
        }

        static IEnumerable<int> Neighbours(int i, int width, int depth)
        {
            var x = i % width;
            if (x > 0) yield return i - 1;
            if (x < width - 1) yield return i + 1;
            if (i >= width) yield return i - width;
            if (i < width * (depth - 1)) yield return i + width;
        }

        /// <summary>Fills the marked samples from the good ones round them: first ring by ring inwards, then evened out until
        /// every filled sample is the mean of its neighbours, so the fill runs smoothly from side to side.</summary>
        static void Interpolate(float[] h, bool[] mask, int width, int depth)
        {
            var open = new List<int>();
            for (var i = 0; i < h.Length; i++) if (mask[i]) { open.Add(i); h[i] = float.NaN; }
            var cells = open.Select(i => (I: i, N: Neighbours(i, width, depth).ToArray())).ToList();
            var rest = cells;
            while (rest.Count > 0)
            {
                var ring = new List<(int I, float V)>(); var later = new List<(int I, int[] N)>();
                foreach (var c in rest)
                {
                    float sum = 0; var n = 0;
                    foreach (var j in c.N) if (!float.IsNaN(h[j])) { sum += h[j]; n++; }
                    if (n > 0) ring.Add((c.I, sum / n)); else later.Add(c);
                }
                if (ring.Count == 0) break;
                foreach (var (i, v) in ring) h[i] = v;
                rest = later;
            }
            for (var pass = 0; pass < 400; pass++)
            {
                var most = 0f;
                foreach (var (i, near) in cells)
                {
                    float sum = 0; var n = 0;
                    foreach (var j in near) if (!float.IsNaN(h[j])) { sum += h[j]; n++; }
                    if (n == 0) continue;
                    var change = 1.7f * (sum / n - h[i]);
                    h[i] += change; most = Math.Max(most, Math.Abs(change));
                }
                if (most < 0.003f) break;
            }
        }
    }
}
