// ORE - Other Route Editor
// File: Imagery/RailwayLines.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-27 03:43 UTC  Created (user: OpenRailwayMap's lines were drawn far too wide on the ground, and wanted in the plan
//                         view). The map's pictures show a track some 6 to 12 m wide. LineTracer finds the middle of every line in
//                         them, so the lines can be drawn at any width. Names and level crossing signs are left out and the line
//                         goes on under them; the short strokes beside bridges are left out too. RailwayTracks gets the pictures of
//                         one MSTS tile or of the plan view and gives the lines in route metres. Fine pictures are asked for
//                         only where the coarser ones show a railway.
//   2026-12-27 15:25 UTC  User: the railway map's address is a setting (Settings > Services); a changed one is used at once.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ORE.Geo;

namespace ORE.Imagery
{
    /// <summary>One railway line: its colour on the map (0xRRGGBB) and its middle.</summary>
    public sealed class RailwayLine
    {
        public int Rgb;
        public (double X, double Y)[] Points;
    }

    /// <summary>Finds the middle of the lines in a picture of OpenRailwayMap (colours not multiplied by their alpha).</summary>
    public static class LineTracer
    {
        /// <summary>Longest name a line is carried on under, in picture points.</summary>
        const double LongestGap = 520;

        sealed class Path
        {
            public List<(double X, double Y)> P;
            public bool FreeA, FreeB;   // an end that meets no other line
            public int Class;
            public bool Dash;            // a short piece of a dashed line, already at its full length
        }

        public static List<RailwayLine> Trace(RgbaImage picture)
        {
            int w = picture.Width, h = picture.Height;
            var data = picture.Data;
            var hidden = new bool[w * h];   // names and signs that lie over the lines
            var colours = Colours(data);
            var names = Names(data, w, h);
            foreach (var i in names) hidden[i] = true;
            var paths = new List<Path>();
            var widths = new double[colours.Count];
            var classOf = Classes(data, hidden, colours);
            // Black numbers (kilometre posts, yard tracks): small, with white or yellow all round.
            for (var c = 0; c < colours.Count; c++)
                if (IsBlack(colours[c]))
                    foreach (var part in Parts(classOf, w, h, c))
                        if (IsLetter(part, data, w, h)) names.AddRange(part);
            // The white round the letters covers a part of the lines' width, which would pull their middle aside: such places
            // are left out altogether, and bridged from the clean line on both sides.
            var painted = (byte[])classOf.Clone();
            foreach (var i in names) Mark(hidden, w, h, i, 4);
            for (var i = 0; i < hidden.Length; i++) if (hidden[i]) classOf[i] = 255;
            foreach (var i in names) Mark(hidden, w, h, i, 7);

            // Level crossings: a small red cross on a white field.
            for (var c = 0; c < colours.Count; c++)
            {
                if (!IsRed(colours[c])) continue;
                foreach (var part in Parts(classOf, w, h, c))
                {
                    int x0 = part.Min(i => i % w), x1 = part.Max(i => i % w), y0 = part.Min(i => i / w), y1 = part.Max(i => i / w);
                    if (x1 - x0 > 34 || y1 - y0 > 24 || !OnWhite(data, w, x0, y0, x1, y1)) continue;
                    foreach (var i in part) classOf[i] = 255;
                    for (var y = Math.Max(0, y0 - 2); y <= Math.Min(h - 1, y1 + 2); y++)
                        for (var x = Math.Max(0, x0 - 2); x <= Math.Min(w - 1, x1 + 2); x++) { hidden[y * w + x] = true; classOf[y * w + x] = 255; }
                }
            }

            for (var c = 0; c < colours.Count; c++)
            {
                var skeleton = new HashSet<int>();
                int area = 0;
                foreach (var part in Parts(classOf, w, h, c))
                {
                    // Specks, and the thin black strokes beside a bridge.
                    if (part.Count < 6 || IsBlack(colours[c]) && !HasBlock(classOf, w, h, part, c) && BesideOther(classOf, w, h, part, c)) continue;
                    if (IsShort(part, w, out var dash))
                    {
                        if (dash != null) { dash.Class = c; paths.Add(dash); }
                        continue;
                    }
                    FillPinholes(part, w, h);
                    area += part.Count;
                    foreach (var i in Thin(part, w, h)) skeleton.Add(i);
                }
                if (skeleton.Count == 0) continue;
                widths[c] = Math.Max(1.5, Math.Min(12, area / (double)skeleton.Count));
                Prune(skeleton, w, (int)Math.Ceiling(widths[c]));
                foreach (var path in Follow(skeleton, w))
                {
                    path.Class = c;
                    path.P = Smooth(path.P);
                    paths.Add(path);
                }
            }

            // Bits seen between the letters of a name say little about the way the line goes.
            paths.RemoveAll(p => p.FreeA && p.FreeB && Length(p.P) < 20 && p.P.All(q => At(hidden, w, h, q.X, q.Y)));
            foreach (var path in paths) if (!path.Dash) Trim(path, hidden, w, h, (int)widths[path.Class] + 2);
            Bridge(paths, hidden, painted, w, h);
            Finish(paths, widths, w, h);

            var lines = new List<RailwayLine>();
            foreach (var path in paths)
            {
                var points = Simplify(path.P, 0.35);
                if (points.Count > 1) lines.Add(new RailwayLine { Rgb = colours[path.Class], Points = points.ToArray() });
            }
            return lines;
        }

        // ---------------------------------------------------------------- colours

        static bool IsBlack(int rgb) => (rgb >> 16) < 40 && (rgb >> 8 & 255) < 40 && (rgb & 255) < 40;
        static bool IsRed(int rgb) => (rgb >> 16) > 230 && (rgb >> 8 & 255) < 40 && (rgb & 255) < 40;

        static double Distance(int a, int b)
        {
            int r = (a >> 16) - (b >> 16), g = (a >> 8 & 255) - (b >> 8 & 255), l = (a & 255) - (b & 255);
            return Math.Sqrt(r * r + g * g + l * l);
        }

        /// <summary>The colours the lines are painted with: the frequent ones, without white and the grey of the names.</summary>
        static List<int> Colours(byte[] data)
        {
            var count = new Dictionary<int, int>();
            for (var o = 0; o < data.Length; o += 4)
            {
                if (data[o + 3] < 250) continue;
                int r = data[o], g = data[o + 1], b = data[o + 2];
                int high = Math.Max(r, Math.Max(g, b)), low = Math.Min(r, Math.Min(g, b));
                if (high - low < 12 && high > 40 || low > 200 || b > 246 && Math.Abs(r - g) < 6 || b < 60 && r > 120 && Math.Abs(r - g) < 6) continue;
                var rgb = r << 16 | g << 8 | b;
                count.TryGetValue(rgb, out var n);
                count[rgb] = n + 1;
            }
            var list = new List<int>();
            foreach (var pair in count.Where(p => p.Value >= 14).OrderByDescending(p => p.Value))
            {
                // Mixtures of a line's colour with the white or the line beside it are not colours of their own.
                if (list.Count == 24) break;
                if (list.Any(c => Distance(c, pair.Key) < 48 || Mixed(pair.Key, c, 0xFFFFFF)) || list.Any(a => list.Any(b => a != b && Mixed(pair.Key, a, b)))) continue;
                list.Add(pair.Key);
            }
            return list;
        }

        static bool Mixed(int rgb, int a, int b) => Share(rgb, a, b, out var off) < 0.98 && off < 14;

        /// <summary>How much of b is in a mixture of a and b (0 to 1), and how far the colour is from such a mixture.</summary>
        static double Share(int rgb, int a, int b, out double off)
        {
            double ar = a >> 16, ag = a >> 8 & 255, ab = a & 255, dr = (b >> 16) - ar, dg = (b >> 8 & 255) - ag, db = (b & 255) - ab;
            double r = (rgb >> 16) - ar, g = (rgb >> 8 & 255) - ag, l = (rgb & 255) - ab;
            var t = Math.Max(0, Math.Min(1, (r * dr + g * dg + l * db) / Math.Max(1, dr * dr + dg * dg + db * db)));
            r -= t * dr; g -= t * dg; l -= t * db;
            off = Math.Sqrt(r * r + g * g + l * l);
            return t;
        }

        /// <summary>Which colour each point has (255 = none): most of it, the rest white, so tracks side by side stay apart.</summary>
        static byte[] Classes(byte[] data, bool[] hidden, List<int> colours)
        {
            var result = new byte[hidden.Length];
            var known = new Dictionary<int, byte>();
            for (var i = 0; i < result.Length; i++)
            {
                result[i] = 255;
                var o = i * 4;
                if (data[o + 3] < 128 || hidden[i]) continue;
                var rgb = data[o] << 16 | data[o + 1] << 8 | data[o + 2];
                if (!known.TryGetValue(rgb, out var best))
                {
                    best = 255;
                    var least = 45.0;
                    for (var c = 0; c < colours.Count; c++)
                    {
                        var share = Share(rgb, colours[c], 0xFFFFFF, out var off);
                        if (share > 0.4) continue;
                        off += share * 20;
                        if (off < least) { least = off; best = (byte)c; }
                    }
                    known[rgb] = best;
                }
                result[i] = best;
            }
            return result;
        }

        // ---------------------------------------------------------------- names and signs

        /// <summary>The points of the names, with their soft edges: greys for lines, places and numbers, pure blue for stations, yellow for yard tracks.</summary>
        static List<int> Names(byte[] data, int w, int h)
        {
            int Grey(int i)
            {
                var o = i * 4;
                if (data[o + 3] < 200) return 255;
                int r = data[o], g = data[o + 1], b = data[o + 2];
                return Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) > 6 ? -1 : g;
            }
            // How much white is in the blue of a station's name (0 to 255), or -1 for another colour.
            int Blue(int i)
            {
                var o = i * 4;
                return data[o + 3] < 200 || data[o + 2] < 246 || Math.Abs(data[o] - data[o + 1]) > 6 ? -1 : data[o];
            }
            // The field behind the number of a yard track.
            bool Yellow(int i) => data[i * 4 + 3] >= 200 && data[i * 4] > 120 && Math.Abs(data[i * 4] - data[i * 4 + 1]) < 6 && data[i * 4 + 2] < 60;
            var found = new HashSet<int>();
            var open = new Stack<int>();
            for (var y = 1; y < h - 1; y++)
                for (var x = 1; x < w - 1; x++)
                {
                    var i = y * w + x;
                    if (data[i * 4 + 3] < 200) continue;
                    var blue = Blue(i);
                    if (blue >= 0 && blue < 60 || Yellow(i)) { if (found.Add(i)) open.Push(i); continue; }
                    var here = Grey(i);
                    if (Math.Abs(here - 88) > 2 && Math.Abs(here - 97) > 2) continue;
                    var same = 0;
                    for (var k = 0; k < 8; k++) if (Math.Abs(Grey(i + DY[k] * w + DX[k]) - here) <= 8) same++;
                    if (same >= 3 && found.Add(i)) open.Push(i);
                }
            while (open.Count > 0)
            {
                var i = open.Pop();
                int x = i % w, y = i / w;
                if (x < 1 || y < 1 || x >= w - 1 || y >= h - 1) continue;
                for (var k = 0; k < 8; k++)
                {
                    var n = i + DY[k] * w + DX[k];
                    var grey = Grey(n);
                    var blue = Blue(n);
                    if ((grey >= 76 && grey < 235 || blue >= 0 && blue < 235 || Yellow(n)) && found.Add(n)) open.Push(n);
                }
            }
            return found.ToList();
        }

        static void Mark(bool[] mask, int w, int h, int i, int reach)
        {
            int x = i % w, y = i / w;
            for (var j = Math.Max(0, y - reach); j <= Math.Min(h - 1, y + reach); j++)
                for (var k = Math.Max(0, x - reach); k <= Math.Min(w - 1, x + reach); k++) mask[j * w + k] = true;
        }

        static bool IsLetter(List<int> part, byte[] data, int w, int h)
        {
            if (part.Count > 220 || part.Max(i => i % w) - part.Min(i => i % w) > 20 || part.Max(i => i / w) - part.Min(i => i / w) > 20) return false;
            var on = new HashSet<int>(part);
            bool Light(int i) => data[i * 4 + 3] > 200 && data[i * 4] > 190 && data[i * 4 + 1] > 190;   // white, or the yellow of a track number
            int light = 0, all = 0;
            foreach (var i in part)
                for (var k = 0; k < 8; k++)
                {
                    int x = i % w + DX[k], y = i / w + DY[k];
                    if (x < 0 || y < 0 || x >= w || y >= h || on.Contains(y * w + x)) continue;
                    all++;
                    for (var far = 1; far <= 3; far++)
                    {
                        x = i % w + far * DX[k]; y = i / w + far * DY[k];
                        if (x < 0 || y < 0 || x >= w || y >= h || on.Contains(y * w + x) || !Light(y * w + x)) continue;
                        light++;
                        break;
                    }
                }
            return light > 0.85 * all;
        }

        static bool OnWhite(byte[] data, int w, int x0, int y0, int x1, int y1)
        {
            int white = 0, all = 0;
            for (var y = y0; y <= y1; y++)
                for (var x = x0; x <= x1; x++, all++)
                {
                    var o = (y * w + x) * 4;
                    if (data[o + 3] > 200 && data[o] > 230 && data[o + 1] > 230 && data[o + 2] > 230) white++;
                }
            return white > all * 0.3;
        }

        // ---------------------------------------------------------------- from an area to its middle line

        static readonly int[] DX = { 0, 1, 1, 1, 0, -1, -1, -1 }, DY = { -1, -1, 0, 1, 1, 1, 0, -1 };   // clockwise from the top

        static IEnumerable<List<int>> Parts(byte[] classOf, int w, int h, int c)
        {
            var seen = new HashSet<int>();
            var open = new Stack<int>();
            var parts = new List<List<int>>();
            for (var i = 0; i < classOf.Length; i++)
            {
                if (classOf[i] != c || !seen.Add(i)) continue;
                var part = new List<int>();
                open.Push(i);
                while (open.Count > 0)
                {
                    var p = open.Pop();
                    part.Add(p);
                    int x = p % w, y = p / w;
                    for (var k = 0; k < 8; k++)
                    {
                        int nx = x + DX[k], ny = y + DY[k];
                        if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                        var n = ny * w + nx;
                        if (classOf[n] == c && seen.Add(n)) open.Push(n);
                    }
                }
                parts.Add(part);
            }
            return parts;
        }

        /// <summary>A place where the line is three points wide.</summary>
        static bool HasBlock(byte[] classOf, int w, int h, List<int> part, int c) => part.Any(i =>
        {
            int x = i % w, y = i / w;
            if (x < 1 || y < 1 || x >= w - 1 || y >= h - 1) return true;   // cut off by the edge: not known
            for (var k = 0; k < 8; k++) if (classOf[i + DY[k] * w + DX[k]] != c) return false;
            return true;
        });

        /// <summary>Closes holes of a few points, where tracks run into each other: each would become a small ring.</summary>
        static void FillPinholes(List<int> part, int w, int h)
        {
            const int largest = 6;
            var on = new HashSet<int>(part);
            var seen = new HashSet<int>();
            var hole = new List<int>();
            foreach (var start in part.ToArray())
                for (var k = 0; k < 8; k += 2)
                {
                    int x = start % w + DX[k], y = start / w + DY[k];
                    if (x < 1 || y < 1 || x >= w - 1 || y >= h - 1 || on.Contains(y * w + x) || seen.Contains(y * w + x)) continue;
                    hole.Clear();
                    hole.Add(y * w + x);
                    var open = false;
                    for (var i = 0; i < hole.Count && !open; i++)
                    {
                        int hx = hole[i] % w, hy = hole[i] / w;
                        if (hx < 1 || hy < 1 || hx >= w - 1 || hy >= h - 1 || hole.Count > largest) { open = true; break; }
                        for (var n = 0; n < 8; n += 2)
                        {
                            var next = hole[i] + DY[n] * w + DX[n];
                            if (!on.Contains(next) && !hole.Contains(next)) hole.Add(next);
                        }
                    }
                    foreach (var i in hole) if (open) seen.Add(i); else if (on.Add(i)) part.Add(i);
                }
        }

        /// <summary>Most of it runs close along something else.</summary>
        static bool BesideOther(byte[] classOf, int w, int h, List<int> part, int c)
        {
            var own = new HashSet<int>(part);
            var near = part.Count(i =>
            {
                int x = i % w, y = i / w;
                for (var ny = Math.Max(0, y - 9); ny <= Math.Min(h - 1, y + 9); ny++)
                    for (var nx = Math.Max(0, x - 9); nx <= Math.Min(w - 1, x + 9); nx++)
                        if (classOf[ny * w + nx] != 255 && !own.Contains(ny * w + nx)) return true;
                return false;
            });
            return near > 0.7 * part.Count;
        }

        /// <summary>A dash of a dashed line is too short to be thinned: its long axis is the line. No line for a round spot.</summary>
        static bool IsShort(List<int> part, int w, out Path dash)
        {
            dash = null;
            if (part.Count > 260) return false;
            int x0 = part.Min(i => i % w), x1 = part.Max(i => i % w), y0 = part.Min(i => i / w), y1 = part.Max(i => i / w);
            if (x1 - x0 > 26 || y1 - y0 > 26) return false;
            double mx = part.Average(i => i % w + 0.5), my = part.Average(i => i / w + 0.5), xx = 0, xy = 0, yy = 0;
            foreach (var i in part) { double dx = i % w + 0.5 - mx, dy = i / w + 0.5 - my; xx += dx * dx; xy += dx * dy; yy += dy * dy; }
            xx /= part.Count; xy /= part.Count; yy /= part.Count;
            double middle = (xx + yy) / 2, spread = Math.Sqrt((xx - yy) * (xx - yy) / 4 + xy * xy), large = middle + spread, small = middle - spread;
            if (large < 2.2 * small) return true;
            double turn = 0.5 * Math.Atan2(2 * xy, xx - yy), half = Math.Sqrt(12 * large) / 2, ux = Math.Cos(turn) * half, uy = Math.Sin(turn) * half;
            dash = new Path { P = new List<(double X, double Y)> { (mx - ux, my - uy), (mx + ux, my + uy) }, FreeA = true, FreeB = true, Dash = true };
            return true;
        }

        /// <summary>Zhang and Suen's thinning: takes points off the edges until one row is left.</summary>
        static HashSet<int> Thin(List<int> part, int w, int h)
        {
            // Lines that run off the picture go on outside it, or their ends would bend at the edge.
            const int pad = 8;
            var wide = w + 2 * pad;
            var on = new HashSet<int>();
            foreach (var i in part)
            {
                int x = i % w, y = i / w;
                on.Add((y + pad) * wide + x + pad);
                if (x == 0) for (var k = 1; k < pad; k++) on.Add((y + pad) * wide + pad - k);
                if (x == w - 1) for (var k = 1; k < pad; k++) on.Add((y + pad) * wide + x + pad + k);
                if (y == 0) for (var k = 1; k < pad; k++) on.Add((pad - k) * wide + x + pad);
                if (y == h - 1) for (var k = 1; k < pad; k++) on.Add((y + pad + k) * wide + x + pad);
            }
            var off = new List<int>();
            var edge = new List<int>(on);
            var n = new bool[8];
            for (var changed = true; changed;)
            {
                changed = false;
                for (var step = 0; step < 2; step++)
                {
                    off.Clear();
                    foreach (var i in edge)
                    {
                        if (!on.Contains(i)) continue;
                        int count = 0, turns = 0;
                        for (var k = 0; k < 8; k++) if (n[k] = on.Contains(i + DY[k] * wide + DX[k])) count++;
                        if (count < 2 || count > 6) continue;
                        for (var k = 0; k < 8; k++) if (!n[k] && n[(k + 1) & 7]) turns++;
                        if (turns != 1) continue;
                        if (step == 0 ? n[0] && n[2] && n[4] || n[2] && n[4] && n[6] : n[0] && n[2] && n[6] || n[0] && n[4] && n[6]) continue;
                        off.Add(i);
                    }
                    foreach (var i in off) on.Remove(i);
                    if (off.Count > 0) changed = true;
                }
                edge.RemoveAll(i => !on.Contains(i));
            }
            var result = new HashSet<int>();
            foreach (var i in on)
            {
                int x = i % wide - pad, y = i / wide - pad;
                if (x >= 0 && y >= 0 && x < w && y < h) result.Add(y * w + x);
            }
            return result;
        }

        /// <summary>Neighbours on the line: a corner step counts only when no straight step leads there.</summary>
        static List<int> Next(HashSet<int> on, int w, int i)
        {
            var list = new List<int>(4);
            int x = i % w;
            bool At(int k) => !(DX[k] < 0 && x == 0 || DX[k] > 0 && x == w - 1) && on.Contains(i + DY[k] * w + DX[k]);
            for (var k = 0; k < 8; k++)
                if (At(k) && (k % 2 == 0 || !At((k + 1) & 7) && !At(k - 1))) list.Add(i + DY[k] * w + DX[k]);
            return list;
        }

        /// <summary>Takes off the short side branches that thinning leaves at bumps.</summary>
        static void Prune(HashSet<int> on, int w, int shortest)
        {
            foreach (var end in on.Where(i => Next(on, w, i).Count == 1).ToList())
            {
                var walk = new List<int> { end };
                int last = -1, here = end;
                while (walk.Count <= shortest)
                {
                    var next = Next(on, w, here).Where(n => n != last).ToList();
                    if (next.Count != 1) { if (next.Count > 1) { walk.RemoveAt(walk.Count - 1); foreach (var i in walk) on.Remove(i); } break; }
                    last = here; here = next[0]; walk.Add(here);
                }
            }
        }

        /// <summary>The lines between ends and branchings.</summary>
        static IEnumerable<Path> Follow(HashSet<int> on, int w)
        {
            (double, double) Point(int i) => (i % w + 0.5, i / w + 0.5);
            var next = on.ToDictionary(i => i, i => Next(on, w, i));
            var used = new HashSet<(int, int)>();
            var paths = new List<Path>();
            void Walk(int from, int to)
            {
                if (!used.Add((from, to))) return;
                var p = new List<(double X, double Y)> { Point(from), Point(to) };
                int last = from, here = to;
                while (next[here].Count == 2 && here != from)
                {
                    var n = next[here][0] == last ? next[here][1] : next[here][0];
                    last = here; here = n;
                    p.Add(Point(here));
                }
                used.Add((here, last));
                if (here == to && next[here].Count == 2) return;
                paths.Add(new Path { P = p, FreeA = next[from].Count == 1, FreeB = next[here].Count == 1 });
            }
            foreach (var i in on) if (next[i].Count != 2) foreach (var n in next[i]) Walk(i, n);
            var seen = new HashSet<int>(used.SelectMany(u => new[] { u.Item1, u.Item2 }));
            foreach (var path in paths) foreach (var q in path.P) seen.Add((int)q.Y * w + (int)q.X);
            // Rings have no end to start from.
            foreach (var i in on)
            {
                if (seen.Contains(i) || next[i].Count != 2) continue;
                Walk(i, next[i][0]);
                foreach (var q in paths[paths.Count - 1].P) seen.Add((int)q.Y * w + (int)q.X);
            }
            return paths;
        }

        static List<(double X, double Y)> Smooth(List<(double X, double Y)> p)
        {
            const int reach = 5;
            var s = new List<(double X, double Y)>(p.Count);
            for (var i = 0; i < p.Count; i++)
            {
                // The same number on both sides, so ends stay where they are.
                var r = Math.Min(reach, Math.Min(i, p.Count - 1 - i));
                double x = 0, y = 0;
                for (var k = i - r; k <= i + r; k++) { x += p[k].X; y += p[k].Y; }
                s.Add((x / (2 * r + 1), y / (2 * r + 1)));
            }
            return s;
        }

        static double Length(List<(double X, double Y)> p)
        {
            var sum = 0.0;
            for (var i = 1; i < p.Count; i++) sum += Away(p[i - 1], p[i]);
            return sum;
        }

        static double Away((double X, double Y) a, (double X, double Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

        static bool At(bool[] mask, int w, int h, double x, double y) => x >= 0 && y >= 0 && x < w && y < h && mask[(int)y * w + (int)x];

        /// <summary>Which way a line runs out at its end, from its last stretch.</summary>
        static (double X, double Y) Out(List<(double X, double Y)> p, bool atEnd)
        {
            (double X, double Y) Get(int i) => atEnd ? p[p.Count - 1 - i] : p[i];
            // The very last points of a thinned line bend a little.
            int near = Math.Min(3, (p.Count - 1) / 4), far = Math.Min(p.Count - 1, near + 24);
            var a = Get(far); var b = Get(near);
            var d = Math.Max(1e-6, Away(a, b));
            return ((b.X - a.X) / d, (b.Y - a.Y) / d);
        }

        // ---------------------------------------------------------------- under names, and at the ends

        /// <summary>Takes the last points off an end at a name: part of the width is covered there, so the middle runs askew.</summary>
        static void Trim(Path path, bool[] hidden, int w, int h, int points)
        {
            foreach (var atEnd in new[] { false, true })
            {
                if (!(atEnd ? path.FreeB : path.FreeA) || path.P.Count < 4 * points) continue;
                var p = atEnd ? path.P[path.P.Count - 1] : path.P[0];
                var d = Out(path.P, atEnd);
                if (!At(hidden, w, h, p.X, p.Y) && !At(hidden, w, h, p.X + 4 * d.X, p.Y + 4 * d.Y)) continue;
                path.P.RemoveRange(atEnd ? path.P.Count - points : 0, points);
            }
        }

        /// <summary>Carries lines on under the names and crossing signs that cover them.</summary>
        static void Bridge(List<Path> paths, bool[] hidden, byte[] painted, int w, int h)
        {
            var ends = new List<(Path Path, bool AtEnd, (double X, double Y) P, (double X, double Y) D)>();
            foreach (var path in paths)
                foreach (var atEnd in new[] { false, true })
                {
                    if (!(atEnd ? path.FreeB : path.FreeA)) continue;
                    var p = atEnd ? path.P[path.P.Count - 1] : path.P[0];
                    var d = Out(path.P, atEnd);
                    if (Enumerable.Range(0, 10).Any(k => At(hidden, w, h, p.X + d.X * k * 2, p.Y + d.Y * k * 2))) ends.Add((path, atEnd, p, d));
                }
            var pairs = new List<(double Cost, int A, int B, List<(double X, double Y)> Curve)>();
            for (var i = 0; i < ends.Count; i++)
                for (var j = i + 1; j < ends.Count; j++)
                {
                    var a = ends[i]; var b = ends[j];
                    if (a.Path.Class != b.Path.Class || a.Path == b.Path) continue;
                    var gap = Away(a.P, b.P);
                    if (gap > LongestGap || gap < 1) continue;
                    double ux = (b.P.X - a.P.X) / gap, uy = (b.P.Y - a.P.Y) / gap;
                    double ca = a.D.X * ux + a.D.Y * uy, cb = -b.D.X * ux - b.D.Y * uy;
                    if (ca < 0.45 || cb < 0.45) continue;
                    // Track bends evenly from one end to the other. An S bend means the two ends are of different tracks.
                    double turnA = Math.Atan2(a.D.X * uy - a.D.Y * ux, ca), turnB = Math.Atan2(ux * -b.D.Y - uy * -b.D.X, cb), uneven = Math.Abs(turnA - turnB);
                    if (uneven > (a.Path.Dash && b.Path.Dash ? 0.45 : 0.25) + 8 / gap) continue;   // the way of one dash is less sure
                    // A smooth curve that leaves and arrives the way the two lines run.
                    var steps = Math.Max(4, (int)(gap / 5));
                    var curve = new List<(double X, double Y)>();
                    var covered = 0;
                    for (var k = 1; k < steps; k++)
                    {
                        double t = k / (double)steps, t2 = t * t, t3 = t2 * t;
                        double h0 = 2 * t3 - 3 * t2 + 1, h1 = t3 - 2 * t2 + t, h2 = 3 * t2 - 2 * t3, h3 = t3 - t2;
                        double x = h0 * a.P.X + h1 * gap * a.D.X + h2 * b.P.X - h3 * gap * b.D.X, y = h0 * a.P.Y + h1 * gap * a.D.Y + h2 * b.P.Y - h3 * gap * b.D.Y;
                        curve.Add((x, y));
                        if (At(hidden, w, h, x, y) || x >= 0 && y >= 0 && x < w && y < h && painted[(int)y * w + (int)x] == a.Path.Class) covered++;
                    }
                    if (covered < 0.8 * curve.Count) continue;
                    pairs.Add((gap * (1 + Math.Abs(turnA + turnB) + 8 * uneven), i, j, curve));
                }
            var taken = new HashSet<int>();
            foreach (var pair in pairs.OrderBy(p => p.Cost))
            {
                if (taken.Contains(pair.A) || taken.Contains(pair.B)) continue;
                taken.Add(pair.A); taken.Add(pair.B);
                var a = ends[pair.A]; var b = ends[pair.B];
                var points = new List<(double X, double Y)> { a.P };
                points.AddRange(pair.Curve);
                points.Add(b.P);
                paths.Add(new Path { P = points, Class = a.Path.Class });
                if (a.AtEnd) a.Path.FreeB = false; else a.Path.FreeA = false;
                if (b.AtEnd) b.Path.FreeB = false; else b.Path.FreeA = false;
            }
        }

        /// <summary>Free ends: thinning took half a width off, and a line that meets a wider one stops at its edge.</summary>
        static void Finish(List<Path> paths, double[] widths, int w, int h)
        {
            const int cell = 32;
            var grid = new Dictionary<(int, int), List<(Path Path, (double X, double Y) P)>>();
            foreach (var path in paths)
                foreach (var p in path.P)
                {
                    var key = ((int)p.X / cell, (int)p.Y / cell);
                    if (!grid.TryGetValue(key, out var list)) grid[key] = list = new List<(Path, (double, double))>();
                    list.Add((path, p));
                }
            foreach (var path in paths)
                foreach (var atEnd in new[] { false, true })
                {
                    if (path.Dash || !(atEnd ? path.FreeB : path.FreeA)) continue;
                    var end = atEnd ? path.P[path.P.Count - 1] : path.P[0];
                    if (end.X < 2 || end.Y < 2 || end.X > w - 2 || end.Y > h - 2) continue;
                    var d = Out(path.P, atEnd);
                    var half = widths[path.Class] / 2;
                    (double X, double Y) to = (end.X + d.X * half, end.Y + d.Y * half);
                    var near = new HashSet<Path>();
                    var ahead = new Dictionary<Path, (double Cost, (double X, double Y) P)>();
                    for (var cy = (int)end.Y / cell - 1; cy <= (int)end.Y / cell + 1; cy++)
                        for (var cx = (int)end.X / cell - 1; cx <= (int)end.X / cell + 1; cx++)
                        {
                            if (!grid.TryGetValue((cx, cy), out var list)) continue;
                            foreach (var (other, q) in list)
                            {
                                if (other == path) continue;
                                var away = Away(end, q);
                                if (away > 28 || away < 0.1) continue;
                                if (away - widths[other.Class] / 2 <= half + 5) near.Add(other);
                                // Straight ahead is better than near: a turnout runs into its line at a small angle.
                                var straight = ((q.X - end.X) * d.X + (q.Y - end.Y) * d.Y) / away;
                                var cost = away + 40 * (1 - straight);
                                if (straight >= 0.5 && (!ahead.TryGetValue(other, out var best) || cost < best.Cost)) ahead[other] = (cost, q);
                            }
                        }
                    // Only a line whose edge is close by: others further on are tracks of their own.
                    var joins = ahead.Where(j => near.Contains(j.Key)).OrderBy(j => j.Value.Cost).ToList();
                    if (joins.Count > 0) to = joins[0].Value.P;
                    if (atEnd) path.P.Add(to); else path.P.Insert(0, to);
                }
        }

        /// <summary>Leaves out the points that lie on the way between others (Douglas and Peucker).</summary>
        static List<(double X, double Y)> Simplify(List<(double X, double Y)> p, double off)
        {
            var keep = new bool[p.Count];
            keep[0] = keep[p.Count - 1] = true;
            var open = new Stack<(int, int)>();
            open.Push((0, p.Count - 1));
            while (open.Count > 0)
            {
                var (a, b) = open.Pop();
                double dx = p[b].X - p[a].X, dy = p[b].Y - p[a].Y, length = Math.Sqrt(dx * dx + dy * dy), most = off;
                var at = -1;
                for (var i = a + 1; i < b; i++)
                {
                    var away = length < 1e-6 ? Away(p[i], p[a]) : Math.Abs((p[i].X - p[a].X) * dy - (p[i].Y - p[a].Y) * dx) / length;
                    if (away > most) { most = away; at = i; }
                }
                if (at < 0) continue;
                keep[at] = true;
                open.Push((a, at)); open.Push((at, b));
            }
            return p.Where((_, i) => keep[i]).ToList();
        }
    }

    /// <summary>A line on the ground as a band of a given width.</summary>
    public static class RailwayBands
    {
        /// <summary>The band's pieces, each at most step long; neighbours share their corners, so bends have no gaps.</summary>
        public static IEnumerable<((double X, double Y) Left0, (double X, double Y) Right0, (double X, double Y) Left1, (double X, double Y) Right1)> Along((double X, double Y)[] line, double width, double step)
        {
            var p = new List<(double X, double Y)>();
            for (var i = 0; i < line.Length; i++)
            {
                if (i > 0)
                {
                    double dx = line[i].X - line[i - 1].X, dy = line[i].Y - line[i - 1].Y, length = Math.Sqrt(dx * dx + dy * dy);
                    if (length < 0.01) continue;
                    var parts = (int)Math.Ceiling(length / step);
                    for (var k = 1; k < parts; k++) p.Add((line[i - 1].X + dx * k / parts, line[i - 1].Y + dy * k / parts));
                }
                p.Add(line[i]);
            }
            (double X, double Y) left = default, right = default;
            for (var i = 0; i < p.Count && p.Count > 1; i++)
            {
                var a = p[Math.Max(0, i - 1)]; var b = p[Math.Min(p.Count - 1, i + 1)];
                double dx = b.X - a.X, dy = b.Y - a.Y, length = Math.Max(1e-9, Math.Sqrt(dx * dx + dy * dy)), sx = -dy / length * width / 2, sy = dx / length * width / 2;
                (double X, double Y) l = (p[i].X + sx, p[i].Y + sy), r = (p[i].X - sx, p[i].Y - sy);
                if (i > 0) yield return (left, right, l, r);
                left = l; right = r;
            }
        }
    }

    /// <summary>OpenRailwayMap's lines in route metres (east, north).</summary>
    public static class RailwayTracks
    {
        /// <summary>The finest pictures asked for: finer ones would mean hundreds of downloads for one MSTS tile.</summary>
        public const int FinestZoom = 16;
        const int Side = 512;   // the pictures are one zoom level finer than their tile numbers say

        public sealed class Result
        {
            public List<RailwayLine> Lines = new List<RailwayLine>();
            /// <summary>False when some pictures could not be had; Problem says why.</summary>
            public bool Complete = true;
            public string Problem;
        }

        // One source for all views: two requests at once in all, and one pause when the server asks for it.
        static readonly ConcurrentDictionary<string, MapTileSource> Sources = new ConcurrentDictionary<string, MapTileSource>(StringComparer.OrdinalIgnoreCase);
        static MapTileSource Source(string cacheRoot) { var service = RailwayMap.Service; return Sources.GetOrAdd(cacheRoot + "|" + service.Url, _ => new MapTileSource(service, cacheRoot)); }

        /// <summary>The place in the pictures (at the zoom of their points) of a route point, with the route's imagery offset.</summary>
        static (double X, double Y) ToPicture(double east, double north, int zoom)
        {
            var place = MstsGeo.WorldToLatLon(east - ImageryOffset.EastM, north - ImageryOffset.NorthM);
            return (MercatorPixels.X(place.Lon, zoom + 1), MercatorPixels.Y(place.Lat, zoom + 1));
        }

        static (double East, double North) ToRoute(double x, double y, int zoom)
        {
            MstsGeo.LatLonToWorld(new LatLon(MercatorPixels.Lat(y, zoom + 1), MercatorPixels.Lon(x, zoom + 1)), out var east, out var north);
            return (east + ImageryOffset.EastM, north + ImageryOffset.NorthM);
        }

        /// <summary>The pictures (first and last column and row) that cover a part of the route.</summary>
        public static (int X0, int Y0, int X1, int Y1) Cover(double west, double south, double east, double north, int zoom)
        {
            // The edges are bent on the map, so more than the corners is looked at.
            var points = new List<(double X, double Y)>();
            for (var i = 0; i <= 4; i++)
                for (var j = 0; j <= 4; j++)
                    if (i % 4 == 0 || j % 4 == 0) points.Add(ToPicture(west + (east - west) * i / 4, south + (north - south) * j / 4, zoom));
            int last = (1 << zoom) - 1;
            int Tile(double v) => Math.Max(0, Math.Min(last, (int)Math.Floor(v / Side)));
            return (Tile(points.Min(p => p.X)), Tile(points.Min(p => p.Y)), Tile(points.Max(p => p.X)), Tile(points.Max(p => p.Y)));
        }

        /// <summary>The zoom whose pictures have about one point for each point on the screen (metres per screen point).</summary>
        public static int ZoomFor(double east, double north, double metresPerPoint)
        {
            var place = MstsGeo.WorldToLatLon(east, north);
            var exact = Math.Log(MercatorPixels.MetresPerPixel(0) * Math.Cos(place.Lat * Math.PI / 180) / Math.Max(1e-6, metresPerPoint), 2);
            return Math.Max(RailwayMap.MinZoom, Math.Min(FinestZoom, (int)Math.Round(exact) - 1));
        }

        /// <summary>The lines in a part of the route; a little more than asked for, up to the edge of the pictures.</summary>
        public static async Task<Result> LoadAsync(string cacheRoot, (int X0, int Y0, int X1, int Y1) cover, int zoom, CancellationToken ct)
        {
            var source = Source(cacheRoot);
            var result = new Result();
            int columns = cover.X1 - cover.X0 + 1, rows = cover.Y1 - cover.Y0 + 1;
            var wanted = new List<(int X, int Y)>();
            for (var y = cover.Y0; y <= cover.Y1; y++) for (var x = cover.X0; x <= cover.X1; x++) wanted.Add((x, y));

            async Task<RgbaImage> Get(int z, int x, int y)
            {
                var bytes = await source.GetAsync(z, x, y, ct).ConfigureAwait(false);
                if (bytes != null) return ImageCodec.Decode(bytes);
                if (source.Problem != null) lock (result) { result.Complete = false; result.Problem = source.Problem; }
                return null;
            }

            // Most of a route has no railway: one coarser picture tells that for four fine ones.
            if (zoom == FinestZoom)
            {
                var bare = new ConcurrentDictionary<(int, int), bool>();
                await Task.WhenAll(wanted.Select(t => (X: t.X / 2, Y: t.Y / 2)).Distinct().Select(async t =>
                {
                    var coarse = await Get(zoom - 1, t.X, t.Y).ConfigureAwait(false);
                    if (coarse == null) return;
                    for (var k = 0; k < 4; k++) if (!Painted(coarse, k % 2, k / 2)) bare[(t.X * 2 + k % 2, t.Y * 2 + k / 2)] = true;
                })).ConfigureAwait(false);
                wanted.RemoveAll(t => bare.ContainsKey(t));
            }
            if (wanted.Count == 0) return result;

            var mosaic = new RgbaImage(columns * Side, rows * Side);
            await Task.WhenAll(wanted.Select(async t =>
            {
                var picture = await Get(zoom, t.X, t.Y).ConfigureAwait(false);
                if (picture != null) Lay(mosaic, picture, (t.X - cover.X0) * Side, (t.Y - cover.Y0) * Side);
            })).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            foreach (var line in LineTracer.Trace(mosaic))
                result.Lines.Add(new RailwayLine { Rgb = line.Rgb, Points = line.Points.Select(p => { var q = ToRoute(cover.X0 * (double)Side + p.X, cover.Y0 * (double)Side + p.Y, zoom); return (q.East, q.North); }).ToArray() });
            return result;
        }

        /// <summary>The lines over one MSTS tile, with a margin for names that lie across its edge.</summary>
        public static Task<Result> ForTileAsync(string cacheRoot, int tileX, int tileZ, CancellationToken ct)
        {
            double east = tileX * 2048.0, north = tileZ * 2048.0;
            const double half = 1024 + 40;
            return LoadAsync(cacheRoot, Cover(east - half, north - half, east + half, north + half, FinestZoom), FinestZoom, ct);
        }

        static bool Painted(RgbaImage picture, int right, int down)
        {
            int w = picture.Width / 2, h = picture.Height / 2;
            for (var y = Math.Max(0, down * h - 2); y < Math.Min(picture.Height, (down + 1) * h + 2); y++)
                for (var x = Math.Max(0, right * w - 2); x < Math.Min(picture.Width, (right + 1) * w + 2); x++)
                    if (picture.Data[(y * picture.Width + x) * 4 + 3] > 60) return true;
            return false;
        }

        static void Lay(RgbaImage mosaic, RgbaImage picture, int left, int top)
        {
            for (var y = 0; y < Side; y++)
            {
                var from = y * picture.Height / Side * picture.Width * 4;
                var to = ((top + y) * mosaic.Width + left) * 4;
                if (picture.Width == Side) { Buffer.BlockCopy(picture.Data, from, mosaic.Data, to, Side * 4); continue; }
                for (var x = 0; x < Side; x++) Buffer.BlockCopy(picture.Data, from + x * picture.Width / Side * 4, mosaic.Data, to + x * 4, 4);
            }
        }
    }
}
