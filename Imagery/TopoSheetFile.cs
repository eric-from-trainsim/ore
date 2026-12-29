// ORE - Other Route Editor
// File: Imagery/TopoSheetFile.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-29 14:26 UTC  Created (user: USGS historical topo maps). One scanned sheet: a GeoTIFF of 512-pixel JPEG blocks with smaller
//                         copies of itself. Only the blocks a tile needs are read. Says which pixel shows a place.

using System;
using System.Collections.Generic;
using System.IO;
using ORE.Geo;

namespace ORE.Imagery
{
    public sealed class TopoSheetFile
    {
        sealed class Level { public int Width, Height, BlockW, BlockH; public long[] Offsets, Counts; public byte[] Tables; }

        readonly string path;
        readonly List<Level> levels = new List<Level>();
        double west, north, cellX, cellY;
        Projection projection;
        public OldDatum Datum { get; private set; }
        public int Levels => levels.Count;
        public int Width => levels[0].Width;
        public int Height => levels[0].Height;
        /// <summary>Metres per pixel of the full picture.</summary>
        public double Cell => cellX;

        public TopoSheetFile(string path)
        {
            this.path = path;
            using (var file = File.OpenRead(path)) ReadTables(file);
        }

        static byte[] Part(Stream file, long at, long length)
        {
            if (at < 0 || length < 0 || length > 64 << 20 || at + length > file.Length) throw new InvalidDataException("the map sheet is damaged");
            var bytes = new byte[length];
            file.Position = at;
            for (int done = 0, got; done < length; done += got)
                if ((got = file.Read(bytes, done, (int)length - done)) <= 0) throw new InvalidDataException("the map sheet ends too early");
            return bytes;
        }

        void ReadTables(Stream file)
        {
            var head = Part(file, 0, 8);
            if (head[0] != 'I' || head[1] != 'I' || head[2] != 42) throw new InvalidDataException("not a map sheet ORE can read");
            long next = BitConverter.ToUInt32(head, 4);
            for (var turn = 0; next > 0 && turn < 20; turn++)
            {
                int count = BitConverter.ToUInt16(Part(file, next, 2), 0);
                var table = Part(file, next + 2, count * 12 + 4);
                var tags = new Dictionary<int, (int Type, long Count, byte[] Data)>();
                for (var i = 0; i < count; i++)
                {
                    int at = i * 12, tag = BitConverter.ToUInt16(table, at), type = BitConverter.ToUInt16(table, at + 2);
                    long values = BitConverter.ToUInt32(table, at + 4), bytes = values * (type == 3 ? 2 : type == 4 ? 4 : type == 12 ? 8 : 1);
                    if (type != 1 && type != 2 && type != 3 && type != 4 && type != 7 && type != 12) continue;
                    if (tag != 254 && tag != 256 && tag != 257 && tag != 259 && tag != 277 && tag != 322 && tag != 323 && tag != 324 && tag != 325 && tag != 347 && tag != 33550 && tag != 33922 && tag != 34735 && tag != 34736) continue;
                    tags[tag] = (type, values, bytes <= 4 ? table.AsSpan(at + 8, (int)bytes).ToArray() : Part(file, BitConverter.ToUInt32(table, at + 8), bytes));
                }
                next = BitConverter.ToUInt32(table, count * 12);
                long[] All(int tag)
                {
                    if (!tags.TryGetValue(tag, out var t)) return new long[0];
                    var list = new long[t.Count];
                    for (var i = 0; i < list.Length; i++) list[i] = t.Type == 3 ? BitConverter.ToUInt16(t.Data, i * 2) : t.Type == 4 ? BitConverter.ToUInt32(t.Data, i * 4) : t.Data[i];
                    return list;
                }
                double[] Doubles(int tag)
                {
                    if (!tags.TryGetValue(tag, out var t) || t.Type != 12) return new double[0];
                    var list = new double[t.Count]; Buffer.BlockCopy(t.Data, 0, list, 0, t.Data.Length); return list;
                }
                int One(int tag, int otherwise) { var all = All(tag); return all.Length > 0 ? (int)all[0] : otherwise; }
                if ((One(254, 0) & 4) != 0) continue;   // a mask
                var level = new Level { Width = One(256, 0), Height = One(257, 0), BlockW = One(322, 0), BlockH = One(323, 0), Offsets = All(324), Counts = All(325), Tables = tags.TryGetValue(347, out var j) ? j.Data : null };
                if (One(259, 1) != 7 || One(277, 1) != 3 || level.Width <= 0 || level.Height <= 0 || level.BlockW < 16 || level.BlockH < 16 || level.BlockW > 4096 || level.BlockH > 4096
                    || level.Offsets.Length < Across(level) * (long)((level.Height + level.BlockH - 1) / level.BlockH) || level.Counts.Length != level.Offsets.Length)
                {
                    if (levels.Count > 0) break;
                    throw new InvalidDataException("the map sheet is packed in a way ORE can't read");
                }
                if (levels.Count == 0) Place(Doubles(33550), Doubles(33922), All(34735), Doubles(34736));
                levels.Add(level);
            }
            if (levels.Count == 0) throw new InvalidDataException("the map sheet is empty");
        }

        void Place(double[] scale, double[] tie, long[] keyList, double[] numbers)
        {
            if (scale.Length < 2 || tie.Length < 6 || keyList.Length < 8) throw new InvalidDataException("the map sheet does not say where it lies");
            var keys = new Dictionary<int, double>();
            for (var k = 4; k + 3 < keyList.Length; k += 4)
                if (keyList[k + 1] == 0) keys[(int)keyList[k]] = keyList[k + 3];
                else if (keyList[k + 1] == 34736 && keyList[k + 3] < numbers.Length) keys[(int)keyList[k]] = numbers[keyList[k + 3]];
            double K(params int[] ids) { foreach (var id in ids) if (keys.TryGetValue(id, out var v)) return v; return 0; }
            cellX = scale[0]; cellY = scale[1];
            var half = K(1025) == 2 ? 0.5 : 0;
            west = tie[3] - (tie[0] + half) * cellX; north = tie[4] + (tie[1] + half) * cellY;
            double lon0 = K(3080, 3084, 3088), lat0 = K(3081, 3085, 3089), fe = K(3082, 3086), fn = K(3083, 3087), k0 = K(3092, 3093);
            Datum = OldDatum.Of((int)K(2048), lon0) ?? throw new InvalidDataException("the map sheet follows a survey ORE does not know (" + K(2048) + ")");
            var ell = Datum.Ellipsoid;
            if (K(3076) != 9001 && K(3076) != 0) throw new InvalidDataException("the map sheet is not in metres");
            switch ((int)K(3075))
            {
                case 1: projection = new TransverseMercator(ell, lat0, lon0, k0 == 0 ? 1 : k0, fe, fn); break;
                case 8: projection = new LambertConic(ell, K(3078), K(3079), lat0, lon0, fe, fn); break;
                case 22: projection = new Polyconic(ell, lat0, lon0, fe, fn); break;
                default: throw new InvalidDataException("the map sheet is drawn in a projection ORE does not know (" + K(3075) + ")");
            }
        }

        static int Across(Level level) => (level.Width + level.BlockW - 1) / level.BlockW;

        /// <summary>Pixel of the full picture that shows a place given in the sheet's own latitude / longitude.</summary>
        public (double X, double Y) PixelOf(LatLon own)
        {
            projection.Forward(own.Lat, own.Lon, out var e, out var n);
            return ((e - west) / cellX, (north - n) / cellY);
        }

        /// <summary>The coarsest copy that still has a pixel at least every so many metres.</summary>
        public int LevelFor(double metres)
        {
            var best = 0;
            for (var i = 1; i < levels.Count; i++) if (cellX * levels[0].Width / levels[i].Width <= metres * 1.05) best = i;
            return best;
        }

        public double Shrink(int level) => (double)levels[level].Width / levels[0].Width;

        /// <summary>A part of one copy, x1 and y1 not included; outside the sheet it stays see-through.</summary>
        public RgbaImage Window(int number, int x0, int y0, int x1, int y1)
        {
            var level = levels[number];
            var part = new RgbaImage(x1 - x0, y1 - y0);
            int left = Math.Max(0, x0), top = Math.Max(0, y0), right = Math.Min(level.Width, x1), bottom = Math.Min(level.Height, y1);
            if (left >= right || top >= bottom) return part;
            using (var file = File.OpenRead(path))
                for (var by = top / level.BlockH; by <= (bottom - 1) / level.BlockH; by++)
                    for (var bx = left / level.BlockW; bx <= (right - 1) / level.BlockW; bx++)
                    {
                        var index = by * Across(level) + bx;
                        if (level.Counts[index] == 0) continue;
                        var block = ImageCodec.Decode(Jpeg(level.Tables, Part(file, level.Offsets[index], level.Counts[index])));
                        int fromX = Math.Max(left, bx * level.BlockW), toX = Math.Min(right, bx * level.BlockW + Math.Min(level.BlockW, block.Width));
                        for (var y = Math.Max(top, by * level.BlockH); y < Math.Min(bottom, by * level.BlockH + Math.Min(level.BlockH, block.Height)); y++)
                            if (toX > fromX) Buffer.BlockCopy(block.Data, ((y - by * level.BlockH) * block.Width + fromX - bx * level.BlockW) * 4, part.Data, ((y - y0) * part.Width + fromX - x0) * 4, (toX - fromX) * 4);
                    }
            return part;
        }

        static readonly byte[] Jfif = { 0xFF, 0xD8, 0xFF, 0xE0, 0, 16, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 0, 0, 1, 0, 1, 0, 0 };

        /// <summary>A whole JPEG from a block and the tables all blocks share.</summary>
        static byte[] Jpeg(byte[] tables, byte[] block)
        {
            if (block.Length < 4 || block[0] != 0xFF || block[1] != 0xD8) throw new InvalidDataException("the map sheet is damaged");
            var shared = tables != null && tables.Length > 4 ? tables.AsSpan(2, tables.Length - 4) : Span<byte>.Empty;
            var whole = new byte[Jfif.Length + shared.Length + block.Length - 2];
            Jfif.CopyTo(whole, 0); shared.CopyTo(whole.AsSpan(Jfif.Length)); block.AsSpan(2).CopyTo(whole.AsSpan(Jfif.Length + shared.Length));
            return whole;
        }
    }
}
