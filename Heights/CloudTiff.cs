// ORE - Other Route Editor
// File: Heights/CloudTiff.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-27 15:36 UTC  Created (user: the Canadian heights from the files that replace the closing service, automated). Reads a window out of a height grid on
//                         a web server (cloud optimized GeoTIFF, hundreds of GB) with small part-of-file requests, and writes it as a GeoTIFF of its own.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using ORE.Geo;

namespace ORE.Heights
{
    /// <summary>A one-band height grid on a server, read in parts. The large file has smaller copies (overviews) of itself.</summary>
    public sealed class CloudTiff
    {
        /// <summary>One size of the picture. Offsets / Counts = place in the file and length of each block.</summary>
        sealed class Level { public int Width, Height, BlockW, BlockH, Bits, Format, Compression, Predictor; public Entry Offsets, Counts; public double Dx, Dy; }

        /// <summary>A list in the file: place of its first value, bytes per value, number of values.</summary>
        struct Entry { public long At; public int Size; public long Count; }

        public readonly string Url;
        readonly Func<long, int, byte[]> read;
        readonly List<Level> levels = new List<Level>();
        readonly Dictionary<long, byte[]> pages = new Dictionary<long, byte[]>();
        const int Page = 65536, MostPages = 256;
        bool big;
        byte[] geoKeys, geoDoubles, geoText;

        /// <summary>The coordinate system, the outer corner in the north-west, and the size of a cell.</summary>
        public Crs Crs { get; private set; }
        public double West { get; private set; }
        public double North { get; private set; }
        public double CellX => levels[0].Dx;
        public double CellY => levels[0].Dy;
        public float NoData { get; private set; } = -32767;

        /// <summary>read = a part of the file (from, length); it may give less at the end of the file.</summary>
        public CloudTiff(string url, Func<long, int, byte[]> read)
        {
            Url = url;
            this.read = read;
            ReadHeader();
        }

        // ------------------------------------------------------------------ the file's tables

        byte[] Small(long at, int length)
        {
            var result = new byte[length];
            lock (pages)
                for (var done = 0; done < length;)
                {
                    var number = (at + done) / Page; var inside = (int)((at + done) % Page);
                    if (!pages.TryGetValue(number, out var page))
                    {
                        if (pages.Count >= MostPages) pages.Clear();
                        pages[number] = page = read(number * Page, Page);
                    }
                    var part = Math.Min(length - done, page.Length - inside);
                    if (part <= 0) throw new InvalidDataException("the height file ends too early");
                    Buffer.BlockCopy(page, inside, result, done, part);
                    done += part;
                }
            return result;
        }

        static long Number(byte[] b, int at, int size) => size == 2 ? BitConverter.ToUInt16(b, at) : size == 4 ? BitConverter.ToUInt32(b, at) : size == 8 ? BitConverter.ToInt64(b, at) : b[at];

        static int SizeOf(int type) => type == 3 || type == 8 ? 2 : type == 4 || type == 9 || type == 11 || type == 13 ? 4 : type == 5 || type == 10 || type == 12 || type == 16 || type == 17 || type == 18 ? 8 : 1;

        void ReadHeader()
        {
            var head = Small(0, 16);
            if (head[0] != 'I' || head[1] != 'I' || head[2] != 42 && head[2] != 43) throw new InvalidDataException("not a height file ORE can read in parts");
            big = head[2] == 43;
            int place = big ? 8 : 4, step = big ? 20 : 12, lead = big ? 8 : 2;
            var next = big ? Number(head, 8, 8) : Number(head, 4, 4);
            for (var n = 0; next > 0 && n < 40; n++)
            {
                var count = (int)Number(Small(next, lead), 0, lead);
                if (count <= 0 || count > 400) throw new InvalidDataException("the height file is damaged");
                var table = Small(next + lead, count * step + place);
                var tags = new Dictionary<int, Entry>();
                for (var i = 0; i < count; i++)
                {
                    var at = i * step; var size = SizeOf(BitConverter.ToUInt16(table, at + 2)); var values = Number(table, at + 4, place);
                    tags[BitConverter.ToUInt16(table, at)] = new Entry { Size = size, Count = values, At = size * values <= place ? next + lead + at + 4 + place : Number(table, at + 4 + place, place) };
                }
                next = Number(table, count * step, place);
                byte[] Raw(int tag) => tags.TryGetValue(tag, out var e) && e.Count > 0 && e.Count < 65536 ? Small(e.At, (int)(e.Size * e.Count)) : null;
                long One(int tag, long otherwise) => tags.TryGetValue(tag, out var e) && e.Count > 0 ? Number(Small(e.At, e.Size), 0, e.Size) : otherwise;
                if ((One(254, 0) & 4) != 0) continue;   // a mask
                if (!tags.ContainsKey(322) || !tags.ContainsKey(324) || !tags.ContainsKey(325)) throw new InvalidDataException("the height file is not made of blocks");
                var level = new Level
                {
                    Width = (int)One(256, 0), Height = (int)One(257, 0), BlockW = (int)One(322, 0), BlockH = (int)One(323, 0), Bits = (int)One(258, 16), Format = (int)One(339, 1),
                    Compression = (int)One(259, 1), Predictor = (int)One(317, 1), Offsets = tags[324], Counts = tags[325],
                };
                if (One(277, 1) != 1 || level.Bits != 32 || level.Format != 3) throw new InvalidDataException("the height file has another kind of numbers than ORE reads");
                if (level.Compression != 1 && level.Compression != 5 && level.Compression != 8 && level.Compression != 32946 || level.Predictor != 1 && level.Predictor != 3) throw new InvalidDataException("the height file is packed in a way ORE can't read (" + level.Compression + ", " + level.Predictor + ")");
                if (levels.Count == 0)
                {
                    var scale = Doubles(Raw(33550)); var tie = Doubles(Raw(33922));
                    geoKeys = Raw(34735); geoDoubles = Raw(34736); geoText = Raw(34737);
                    if (scale == null || tie == null || tie.Length < 6 || geoKeys == null) throw new InvalidDataException("the height file does not say where it lies");
                    var keys = new Dictionary<int, double>(); var numbers = Doubles(geoDoubles);
                    for (var k = 8; k + 7 < geoKeys.Length; k += 8)
                    {
                        int id = BitConverter.ToUInt16(geoKeys, k), where = BitConverter.ToUInt16(geoKeys, k + 2), value = BitConverter.ToUInt16(geoKeys, k + 6);
                        if (where == 0) keys[id] = value; else if (where == 34736 && numbers != null && value < numbers.Length) keys[id] = numbers[value];
                    }
                    Crs = Crs.FromGeoKeys(keys, out var error) ?? throw new InvalidDataException("height file: " + error);
                    level.Dx = scale[0]; level.Dy = scale[1];
                    var half = keys.TryGetValue(1025, out var kind) && (int)kind == 2 ? 0.5 : 0;    // the place is a cell's middle, not its corner
                    West = tie[3] - (tie[0] + half) * level.Dx; North = tie[4] + (tie[1] + half) * level.Dy;
                    var none = Raw(42113);
                    if (none != null && float.TryParse(Encoding.ASCII.GetString(none).Trim('\0', ' '), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number)) NoData = number;
                }
                else { level.Dx = levels[0].Dx * levels[0].Width / level.Width; level.Dy = levels[0].Dy * levels[0].Height / level.Height; }
                levels.Add(level);
            }
            if (levels.Count == 0) throw new InvalidDataException("the height file is empty");
        }

        static double[] Doubles(byte[] raw)
        {
            if (raw == null) return null;
            var result = new double[raw.Length / 8];
            Buffer.BlockCopy(raw, 0, result, 0, result.Length * 8);
            return result;
        }

        // ------------------------------------------------------------------ windows

        /// <summary>Cells of a level, right and bottom not included.</summary>
        public struct Window { public int Level, X0, Y0, X1, Y1; public int W => X1 - X0; public int H => Y1 - Y0; public bool IsEmpty => X1 <= X0 || Y1 <= Y0; }

        /// <summary>The window round a box, not cut off at the edge of the file. coarse = the smallest cell wanted, 0 for the finest there is.</summary>
        public Window Around(GeoBox box, double coarse = 0)
        {
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            for (var i = 0; i <= 8; i++)
                foreach (var p in new[] { new LatLon(box.South, box.West + (box.East - box.West) * i / 8), new LatLon(box.North, box.West + (box.East - box.West) * i / 8), new LatLon(box.South + (box.North - box.South) * i / 8, box.West), new LatLon(box.South + (box.North - box.South) * i / 8, box.East) })
                {
                    Crs.Forward(p, out var x, out var y);
                    x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                }
            var n = 0;
            while (n + 1 < levels.Count && levels[n].Dx * Crs.Unit < coarse) n++;
            var l = levels[n];
            return new Window { Level = n, X0 = (int)Math.Floor((x0 - West) / l.Dx), X1 = (int)Math.Ceiling((x1 - West) / l.Dx), Y0 = (int)Math.Floor((North - y1) / l.Dy), Y1 = (int)Math.Ceiling((North - y0) / l.Dy) };
        }

        Window Inside(Window w)
        {
            var l = levels[w.Level];
            return new Window { Level = w.Level, X0 = Math.Max(0, w.X0), Y0 = Math.Max(0, w.Y0), X1 = Math.Min(l.Width, w.X1), Y1 = Math.Min(l.Height, w.Y1) };
        }

        /// <summary>The blocks of a window that hold something: column, row, place in the file, length.</summary>
        List<(int X, int Y, long At, int Length)> Blocks(Window w)
        {
            var list = new List<(int, int, long, int)>();
            w = Inside(w);
            if (w.IsEmpty) return list;
            var l = levels[w.Level]; var across = (l.Width + l.BlockW - 1) / l.BlockW;
            int bx0 = w.X0 / l.BlockW, bx1 = (w.X1 - 1) / l.BlockW, count = bx1 - bx0 + 1;
            for (var by = w.Y0 / l.BlockH; by <= (w.Y1 - 1) / l.BlockH; by++)
            {
                var first = (long)by * across + bx0;
                if (first + count > l.Offsets.Count || first + count > l.Counts.Count) throw new InvalidDataException("the height file is damaged");
                var places = Small(l.Offsets.At + first * l.Offsets.Size, count * l.Offsets.Size); var lengths = Small(l.Counts.At + first * l.Counts.Size, count * l.Counts.Size);
                for (var i = 0; i < count; i++)
                {
                    var length = Number(lengths, i * l.Counts.Size, l.Counts.Size);
                    if (length < 0 || length > 64 * 1024 * 1024) throw new InvalidDataException("the height file is damaged");
                    if (length > 0) list.Add((bx0 + i, by, Number(places, i * l.Offsets.Size, l.Offsets.Size), (int)length));
                }
            }
            return list;
        }

        /// <summary>What a window costs to download.</summary>
        public long Bytes(Window w) => Blocks(w).Sum(b => (long)b.Length);

        /// <summary>Copy the heights of a window into cells (row by row, w.W wide); cells without heights stay as they are. Blocks beside each other come in one request.</summary>
        public void Fill(Window w, float[] cells, Action<long> got = null)
        {
            var inside = Inside(w); var l = levels[w.Level]; var wait = Blocks(w).OrderBy(b => b.At).ToList();
            for (var i = 0; i < wait.Count;)
            {
                var from = wait[i].At; var end = from + wait[i].Length; var j = i + 1;
                while (j < wait.Count && wait[j].At - end < 4096 && wait[j].At + wait[j].Length - from < 8 * 1024 * 1024) { end = Math.Max(end, wait[j].At + wait[j].Length); j++; }
                var data = read(from, (int)(end - from));
                if (data.Length < end - from) throw new InvalidDataException("the server sent less than asked for");
                for (; i < j; i++)
                {
                    var b = wait[i]; var block = Unpack(l, data, (int)(b.At - from), b.Length);
                    int left = b.X * l.BlockW, top = b.Y * l.BlockH;
                    for (var y = Math.Max(inside.Y0, top); y < Math.Min(inside.Y1, top + l.BlockH); y++)
                        for (var x = Math.Max(inside.X0, left); x < Math.Min(inside.X1, left + l.BlockW); x++)
                        {
                            var h = block[(y - top) * l.BlockW + x - left];
                            if (h != NoData && !float.IsNaN(h) && Math.Abs(h) < 20000) cells[(y - w.Y0) * w.W + x - w.X0] = h;
                        }
                }
                got?.Invoke(end - from);
            }
        }

        static float[] Unpack(Level l, byte[] data, int at, int length)
        {
            int row = l.BlockW * 4, size = row * l.BlockH;
            var raw = new byte[size];
            if (l.Compression == 1) Buffer.BlockCopy(data, at, raw, 0, Math.Min(size, length));
            else if (l.Compression == 5) Lzw(data, at, length, raw);
            else
                using (var z = new ZLibStream(new MemoryStream(data, at, length), CompressionMode.Decompress))
                    for (int n, done = 0; done < size && (n = z.Read(raw, done, size - done)) > 0;) done += n;
            if (l.Predictor == 3)
            {
                // Floating point predictor: differences of bytes, the highest bytes of the row first.
                var line = new byte[row];
                for (var y = 0; y < l.BlockH; y++)
                {
                    for (var i = 1; i < row; i++) raw[y * row + i] += raw[y * row + i - 1];
                    for (var x = 0; x < l.BlockW; x++) for (var b = 0; b < 4; b++) line[x * 4 + 3 - b] = raw[y * row + b * l.BlockW + x];
                    Buffer.BlockCopy(line, 0, raw, y * row, row);
                }
            }
            var cells = new float[l.BlockW * l.BlockH];
            Buffer.BlockCopy(raw, 0, cells, 0, size);
            return cells;
        }

        /// <summary>TIFF's LZW: codes of 9 to 12 bits, highest bit first, 256 = start again, 257 = end.</summary>
        public static int Lzw(byte[] data, int at, int length, byte[] to)
        {
            var before = new int[4097]; var last = new byte[4097]; var size = new int[4097];
            for (var i = 0; i < 256; i++) { last[i] = (byte)i; size[i] = 1; before[i] = -1; }
            int next = 258, width = 9, old = -1, bits = 0, held = 0, done = 0, end = at + length;
            while (done < to.Length)
            {
                while (bits < width) { if (at >= end) return done; held = held << 8 | data[at++]; bits += 8; }
                var code = held >> (bits - width) & ((1 << width) - 1); bits -= width; held &= (1 << bits) - 1;
                if (code == 257) break;
                if (code == 256) { next = 258; width = 9; old = -1; continue; }
                if (code > next || code == next && old < 0 || code >= 4096) throw new InvalidDataException("a block of the height file is damaged");
                var known = code < next || old < 0;
                var length1 = known ? size[code] : size[old] + 1;
                var c = known ? code : old; var p = done + length1 - 1;
                if (!known) p--;
                for (; c >= 0; c = before[c], p--) if (p < to.Length) to[p] = last[c];
                var first = to[done];
                if (!known && done + length1 - 1 < to.Length) to[done + length1 - 1] = first;
                done += length1;
                if (old >= 0 && next < 4096) { before[next] = old; last[next] = first; size[next] = size[old] + 1; next++; }
                old = code;
                width = next >= 2047 ? 12 : next >= 1023 ? 11 : next >= 511 ? 10 : 9;
            }
            return Math.Min(done, to.Length);
        }

        // ------------------------------------------------------------------ writing

        /// <summary>The cells of a window as a GeoTIFF of their own, in the same coordinate system.</summary>
        public void Save(string path, Window w, float[] cells)
        {
            const int Rows = 64;
            var l = levels[w.Level]; var strips = (w.H + Rows - 1) / Rows;
            using (var file = File.Create(path))
            using (var o = new BinaryWriter(file))
            {
                o.Write((byte)'I'); o.Write((byte)'I'); o.Write((ushort)42); o.Write(0);
                var places = new int[strips]; var lengths = new int[strips]; var row = new byte[w.W * 4];
                for (var s = 0; s < strips; s++)
                {
                    places[s] = (int)file.Position;
                    using (var z = new ZLibStream(file, CompressionLevel.Fastest, true))
                        for (var y = s * Rows; y < Math.Min(w.H, (s + 1) * Rows); y++) { Buffer.BlockCopy(cells, y * row.Length, row, 0, row.Length); z.Write(row, 0, row.Length); }
                    lengths[s] = (int)file.Position - places[s];
                }
                byte[] Of(params Array[] parts) { using (var m = new MemoryStream()) { foreach (var a in parts) { var b = new byte[Buffer.ByteLength(a)]; Buffer.BlockCopy(a, 0, b, 0, b.Length); m.Write(b, 0, b.Length); } return m.ToArray(); } }
                var tags = new List<(ushort Tag, ushort Type, byte[] Data)>
                {
                    (256, 4, Of(new[] { w.W })), (257, 4, Of(new[] { w.H })), (258, 3, Of(new ushort[] { 32 })), (259, 3, Of(new ushort[] { 8 })), (262, 3, Of(new ushort[] { 1 })),
                    (273, 4, Of(places)), (277, 3, Of(new ushort[] { 1 })), (278, 4, Of(new[] { Rows })), (279, 4, Of(lengths)), (339, 3, Of(new ushort[] { 3 })),
                    (33550, 12, Of(new[] { l.Dx, l.Dy, 0.0 })), (33922, 12, Of(new[] { 0.0, 0.0, 0.0, West + w.X0 * l.Dx + Half * l.Dx, North - w.Y0 * l.Dy - Half * l.Dy, 0.0 })), (34735, 3, geoKeys),
                };
                if (geoDoubles != null) tags.Add((34736, 12, geoDoubles));
                if (geoText != null) tags.Add((34737, 2, geoText));
                tags.Add((42113, 2, Encoding.ASCII.GetBytes(NoData.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "\0")));
                var at = new int[tags.Count];
                for (var i = 0; i < tags.Count; i++)
                    if (tags[i].Data.Length > 4) { if (file.Position % 2 == 1) o.Write((byte)0); at[i] = (int)file.Position; o.Write(tags[i].Data); }
                if (file.Position % 2 == 1) o.Write((byte)0);
                var table = (int)file.Position;
                o.Write((ushort)tags.Count);
                for (var i = 0; i < tags.Count; i++)
                {
                    o.Write(tags[i].Tag); o.Write(tags[i].Type); o.Write(tags[i].Data.Length / SizeOf(tags[i].Type));
                    if (at[i] > 0) o.Write(at[i]); else { var b = new byte[4]; tags[i].Data.CopyTo(b, 0); o.Write(b); }
                }
                o.Write(0);
                file.Position = 4; o.Write(table);
            }
        }

        /// <summary>0.5 when the file's coordinate keys say that places are cell middles.</summary>
        double Half
        {
            get
            {
                for (var k = 8; k + 7 < geoKeys.Length; k += 8) if (BitConverter.ToUInt16(geoKeys, k) == 1025) return BitConverter.ToUInt16(geoKeys, k + 6) == 2 ? 0.5 : 0;
                return 0;
            }
        }
    }
}
