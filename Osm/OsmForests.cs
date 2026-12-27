// ORE - Other Route Editor
// File: Osm/OsmForests.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// EXPERIMENTAL-OSM: OpenStreetMap track and forests.
//
// Change history:
//   2026-12-27 05:06 UTC  Created (user: could forest objects be sized and placed from map data, using forests.dat for randomness). Pure geometry, no
//                         route is changed here:
//                         ForestTypes   the route's forests.dat: tree picture, tree size and scale range of each entry
//                         OsmForests    the woods of one tile as rectangles of different sizes, away from track, roads, water, buildings and
//                                       forests that are there, each with a random entry; the bigger ones with a second one mixed in

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ORE.Osm
{
    /// <summary>An entry of forests.dat.</summary>
    public sealed class ForestType
    {
        public string Name, Texture;
        public float Width, Height, ScaleMin, ScaleMax;
        /// <summary>Told by the names only: forests.dat does not say what a tree is.</summary>
        public bool Conifer => Regex.IsMatch(Name + " " + Texture, "pine|spruce|conifer|cedar|hemlock|larch|tamarack|juniper|needle|evergreen|\\bfir|[a-z]fir\\b|kiefer|fichte|tanne", RegexOptions.IgnoreCase);
        /// <summary>Bushes and weeds, not for a wood.</summary>
        public bool Low => Height * ScaleMax < 7;
    }

    public static class ForestTypes
    {
        /// <summary>The entries of the route's forests.dat; empty without one.</summary>
        public static List<ForestType> Read(string routePath)
        {
            var list = new List<ForestType>();
            var path = Directory.Exists(routePath) ? Directory.GetFiles(routePath).FirstOrDefault(f => Path.GetFileName(f).Equals("forests.dat", StringComparison.OrdinalIgnoreCase)) : null;
            if (path == null) return list;
            string text;
            using (var reader = new StreamReader(path, System.Text.Encoding.Default, true)) text = reader.ReadToEnd();
            foreach (Match m in Regex.Matches(text, "\\bForest\\s*\\(\\s*(\"[^\"]*\"|\\S+)\\s+(\"[^\"]*\"|\\S+)\\s+([-+\\d.eE]+)f?\\s+([-+\\d.eE]+)f?\\s+([-+\\d.eE]+)f?\\s+([-+\\d.eE]+)f?\\s*\\)", RegexOptions.IgnoreCase))
            {
                float F(int i) => float.TryParse(m.Groups[i].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
                var type = new ForestType { Name = m.Groups[1].Value.Trim('"'), Texture = m.Groups[2].Value.Trim('"'), Width = F(3), Height = F(4), ScaleMin = F(5), ScaleMax = F(6) };
                if (type.Texture.Length > 0 && type.Width > 0 && type.Height > 0 && type.ScaleMax > 0) list.Add(type);
            }
            return list;
        }
    }

    /// <summary>A forest object the map proposes; its sides run north and east.</summary>
    public sealed class ForestPlan
    {
        /// <summary>Metres in the tile.</summary>
        public double X, Z, SizeX, SizeZ;
        public ForestType Type;
        public int Trees;
    }

    public sealed class OsmForestOptions
    {
        /// <summary>Metres between the edge of a forest and the middle of a track.</summary>
        public double TrackClear = 12;
        /// <summary>Metres between the edge of a forest and the edge of a road, water or a building.</summary>
        public double OtherClear = 6;
        public double TreesPerHectare = 120;
        public int MostTrees = 20000, MostObjects = 250;
        /// <summary>Woods are thinner from here on, away from the track: only a third of the trees.</summary>
        public double NearTrack = 400;
    }

    public static class OsmForests
    {
        const int Cells = 256;
        const double Cell = 2048.0 / Cells;

        /// <summary>
        /// The woods of a tile as forest objects. blocks: lines (in world metres) that stay clear, each with the distance to keep from its middle;
        /// tracks are the lines that decide where the trees stand close. there: rectangles of forests the tile has (four corners).
        /// The same tile always gets the same forests.
        /// </summary>
        public static List<ForestPlan> Plan(OsmFile map, int tileX, int tileZ, IList<ForestType> types, OsmForestOptions options, IEnumerable<(IList<MapPoint> Line, double Clear, bool Track)> blocks, IEnumerable<MapPoint[]> there = null)
        {
            var result = new List<ForestPlan>();
            if (types.Count == 0) return result;
            double west = tileX * 2048.0 - 1024, south = tileZ * 2048.0 - 1024;
            var lines = blocks.ToList();
            foreach (var line in map.Lines) if (!line.Tunnel) lines.Add((line.Points, line.Kind == OsmKind.Rail ? options.TrackClear : line.Width / 2 + options.OtherClear, line.Kind == OsmKind.Rail));

            // 0 = nothing, 1 = wood, 2 = conifers, 3 = broadleaved, 4 = bushes.
            var land = new byte[Cells * Cells];
            foreach (var kind in new[] { OsmKind.Scrub, OsmKind.Wood })
                foreach (var area in map.Areas.Where(a => a.Kind == kind)) Fill(area.Rings, west, south, land, (byte)(kind == OsmKind.Scrub ? 4 : area.Conifers == true ? 2 : area.Conifers == false ? 3 : 1));
            if (land.All(c => c == 0)) return result;
            // The clear distance is counted from the edge of a forest, which lies half a cell further than the cell's middle.
            var half = Cell * Math.Sqrt(0.5);
            var free = new bool[Cells * Cells]; for (var i = 0; i < free.Length; i++) free[i] = land[i] != 0;
            var taken = new byte[Cells * Cells];
            foreach (var area in map.Areas.Where(a => a.Kind == OsmKind.Water || a.Kind == OsmKind.Building))
            {
                if (area.East < west - 50 || area.West > west + 2098 || area.North < south - 50 || area.South > south + 2098) continue;
                Fill(area.Rings, west, south, taken, 1);
                foreach (var ring in area.Rings) Clear(ring, west, south, options.OtherClear + half, free);
            }
            foreach (var corners in there ?? Enumerable.Empty<MapPoint[]>()) Fill(new List<MapPoint[]> { corners }, west, south, taken, 1);
            foreach (var (line, clear, _) in lines) Clear(line, west, south, clear + half, free);
            for (var i = 0; i < free.Length; i++) if (taken[i] != 0) free[i] = false;
            var near = new bool[Cells * Cells]; for (var i = 0; i < near.Length; i++) near[i] = true;
            foreach (var (line, _, track) in lines) if (track) Clear(line, west, south, options.NearTrack, near);   // false = near a track

            var random = new Random(tileX * 7919 + tileZ);
            var tall = types.Where(t => !t.Low).ToList(); if (tall.Count == 0) tall = types.ToList();
            var low = types.Where(t => t.Low).ToList();
            List<ForestType> Fitting(byte what)
            {
                var fit = what == 4 ? low : what == 2 ? tall.Where(t => t.Conifer).ToList() : what == 3 ? tall.Where(t => !t.Conifer).ToList() : tall;
                return fit.Count > 0 || what == 4 ? fit : tall;
            }
            if (low.Count == 0) for (var i = 0; i < free.Length; i++) if (land[i] == 4) free[i] = false;

            // The biggest rectangle that fits, no longer than a random length, until only slivers are left.
            var places = new List<(int X, int Z, int W, int H, byte What, double Density)>();
            var left = options.MostObjects;
            while (left > 0)
            {
                var most = new[] { 8, 12, 16, 24, 32 }[random.Next(5)];
                var (x, z, w, h) = Biggest(free, land, most);
                if (w * h < 4) break;
                var what = land[z * Cells + x]; var close = 0;
                for (var j = z; j < z + h; j++) for (var i = x; i < x + w; i++) { free[j * Cells + i] = false; if (!near[j * Cells + i]) close++; }
                var density = options.TreesPerHectare * (1.0 / 3 + 2.0 / 3 * close / (w * h));
                places.Add((x, z, w, h, what, density));
                left -= w * h >= 64 && what != 4 ? 2 : 1;
            }
            double Count((int X, int Z, int W, int H, byte What, double Density) p) => p.W * p.H * Cell * Cell / 10000 * p.Density * (p.What == 4 ? 2 : 1);
            var all = places.Sum(Count); var share = all > options.MostTrees ? options.MostTrees / all : 1;
            foreach (var p in places)
            {
                var fit = Fitting(p.What); var trees = Math.Max(2, (int)Math.Round(Count(p) * share));
                var first = fit[random.Next(fit.Count)];
                var others = fit.Where(t => !t.Texture.Equals(first.Texture, StringComparison.OrdinalIgnoreCase)).ToList();
                void Add(ForestType type, int number) => result.Add(new ForestPlan { X = (p.X + p.W / 2.0) * Cell - 1024, Z = (p.Z + p.H / 2.0) * Cell - 1024, SizeX = p.W * Cell, SizeZ = p.H * Cell, Type = type, Trees = number });
                if (p.W * p.H < 64 || p.What == 4 || others.Count == 0) { Add(first, trees); continue; }
                var second = (int)(trees * (0.25 + 0.25 * random.NextDouble()));
                Add(first, trees - second); Add(others[random.Next(others.Count)], second);
            }
            return result;
        }

        /// <summary>Cells whose middle is inside the rings (an odd number of them).</summary>
        static void Fill(List<MapPoint[]> rings, double west, double south, byte[] cells, byte value)
        {
            double n0 = double.MaxValue, n1 = double.MinValue, e0 = double.MaxValue, e1 = double.MinValue;
            foreach (var ring in rings) foreach (var p in ring) { n0 = Math.Min(n0, p.N); n1 = Math.Max(n1, p.N); e0 = Math.Min(e0, p.E); e1 = Math.Max(e1, p.E); }
            if (e1 < west || e0 > west + 2048) return;
            var from = Math.Max(0, (int)Math.Floor((n0 - south) / Cell - 0.5)); var to = Math.Min(Cells - 1, (int)Math.Ceiling((n1 - south) / Cell));
            var cuts = new List<double>();
            for (var z = from; z <= to; z++)
            {
                var n = south + (z + 0.5) * Cell; cuts.Clear();
                foreach (var ring in rings)
                    for (var i = 0; i < ring.Length; i++)
                    {
                        var a = ring[i]; var b = ring[(i + 1) % ring.Length];
                        if (a.N <= n != b.N <= n) cuts.Add(a.E + (b.E - a.E) * (n - a.N) / (b.N - a.N));
                    }
                cuts.Sort();
                for (var k = 0; k + 1 < cuts.Count; k += 2)
                {
                    var x0 = Math.Max(0, (int)Math.Ceiling((cuts[k] - west) / Cell - 0.5)); var x1 = Math.Min(Cells - 1, (int)Math.Floor((cuts[k + 1] - west) / Cell - 0.5));
                    for (var x = x0; x <= x1; x++) cells[z * Cells + x] = value;
                }
            }
        }

        /// <summary>Cells nearer to a line than this are not free.</summary>
        static void Clear(IList<MapPoint> line, double west, double south, double metres, bool[] free)
        {
            for (var i = 0; i + 1 < line.Count; i++)
            {
                var a = line[i]; var b = line[i + 1];
                var x0 = Math.Max(0, (int)((Math.Min(a.E, b.E) - metres - west) / Cell)); var x1 = Math.Min(Cells - 1, (int)((Math.Max(a.E, b.E) + metres - west) / Cell));
                var z0 = Math.Max(0, (int)((Math.Min(a.N, b.N) - metres - south) / Cell)); var z1 = Math.Min(Cells - 1, (int)((Math.Max(a.N, b.N) + metres - south) / Cell));
                for (var z = z0; z <= z1; z++) for (var x = x0; x <= x1; x++)
                    if (free[z * Cells + x] && OsmTracks.Off(new MapPoint(west + (x + 0.5) * Cell, south + (z + 0.5) * Cell), a, b, out _) < metres) free[z * Cells + x] = false;
            }
        }

        /// <summary>The biggest free rectangle of one kind of land, no side longer than most, not thinner than a fourth of its length.</summary>
        static (int X, int Z, int W, int H) Biggest(bool[] free, byte[] land, int most)
        {
            var best = (X: 0, Z: 0, W: 0, H: 0); var size = 3; var up = new int[Cells];
            for (var z = 0; z < Cells; z++)
                for (var x = 0; x < Cells; x++)
                {
                    var i = z * Cells + x;
                    up[x] = !free[i] ? 0 : z > 0 && up[x] > 0 && land[i - Cells] == land[i] ? Math.Min(most, up[x] + 1) : 1;
                    if (up[x] == 0) continue;
                    // Leftwards from here, as long as it can still win.
                    var h = up[x];
                    for (var w = 1; w <= most && x - w + 1 >= 0; w++)
                    {
                        var k = i - w + 1; if (up[x - w + 1] == 0 || land[k] != land[i]) break;
                        h = Math.Min(h, up[x - w + 1]); if (h * most <= size) break;
                        var use = Math.Min(h, w * 4); if (w > use * 4) break;
                        if (w * use > size && w > 1 && use > 1) { size = w * use; best = (x - w + 1, z - use + 1, w, use); }
                    }
                    if (size == most * most) return best;
                }
            return best;
        }
    }
}
