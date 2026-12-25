// ORE - Other Route Editor
// File: Imagery/TextureWriters.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-21 17:35 UTC  Created (P8 map imagery, build step 3). Terrain texture files from an RgbaImage, with a full mipmap
//                         chain (box filter): .dds DXT1 (BC1, 4 bpp: each 4 x 4 block gets two RGB565 end colours along
//                         the block's main colour axis and 2-bit indices; the Open Rails default, 2048 px = 2.7 MB) and
//                         .ace uncompressed RGB (MSTS layout, with mipmaps).
//                         DecodeDxt1 reads the top level back (tests).
//   2026-12-24 16:12 UTC  User: smaller terrain textures from map imagery. WriteAceCompressed: .ace as DXT1 with mipmaps, the file
//                         packed (zlib), read by Open Rails.
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace ORE.Imagery
{
    public static class TextureWriters
    {
        public static List<RgbaImage> Mipmaps(RgbaImage top)
        {
            var list = new List<RgbaImage> { top };
            var cur = top;
            while (cur.Width > 1 || cur.Height > 1)
            {
                int w = Math.Max(1, cur.Width / 2), h = Math.Max(1, cur.Height / 2);
                var next = new RgbaImage(w, h);
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                        for (int c = 0; c < 4; c++)
                        {
                            int sum = 0, n = 0;
                            for (int dy = 0; dy < 2; dy++)
                                for (int dx = 0; dx < 2; dx++)
                                {
                                    int sx = Math.Min(cur.Width - 1, 2 * x + dx), sy = Math.Min(cur.Height - 1, 2 * y + dy);
                                    sum += cur.Data[(sy * cur.Width + sx) * 4 + c]; n++;
                                }
                            next.Data[(y * w + x) * 4 + c] = (byte)((sum + n / 2) / n);
                        }
                list.Add(next);
                cur = next;
            }
            return list;
        }

        // ------------------------------------------------------------------ DDS / DXT1

        static ushort To565(int r, int g, int b) => (ushort)(((r * 31 + 127) / 255) << 11 | ((g * 63 + 127) / 255) << 5 | ((b * 31 + 127) / 255));
        static void From565(ushort c, out int r, out int g, out int b)
        {
            r = (c >> 11) & 31; g = (c >> 5) & 63; b = c & 31;
            r = (r << 3) | (r >> 2); g = (g << 2) | (g >> 4); b = (b << 3) | (b >> 2);
        }

        static void EncodeBlock(RgbaImage img, int bx, int by, byte[] outp, int o)
        {
            var px = new int[16, 3];
            double mr = 0, mg = 0, mb = 0;
            for (int j = 0; j < 4; j++)
                for (int i = 0; i < 4; i++)
                {
                    int x = Math.Min(img.Width - 1, bx + i), y = Math.Min(img.Height - 1, by + j), s = (y * img.Width + x) * 4;
                    px[j * 4 + i, 0] = img.Data[s]; px[j * 4 + i, 1] = img.Data[s + 1]; px[j * 4 + i, 2] = img.Data[s + 2];
                    mr += img.Data[s]; mg += img.Data[s + 1]; mb += img.Data[s + 2];
                }
            mr /= 16; mg /= 16; mb /= 16;
            // Main axis by power iteration on the colour covariance.
            double crr = 0, crg = 0, crb = 0, cgg = 0, cgb = 0, cbb = 0;
            for (int k = 0; k < 16; k++)
            {
                double r = px[k, 0] - mr, g = px[k, 1] - mg, b = px[k, 2] - mb;
                crr += r * r; crg += r * g; crb += r * b; cgg += g * g; cgb += g * b; cbb += b * b;
            }
            double ax = 1, ay = 1, az = 1;
            for (int it = 0; it < 8; it++)
            {
                double nx = crr * ax + crg * ay + crb * az, ny = crg * ax + cgg * ay + cgb * az, nz = crb * ax + cgb * ay + cbb * az;
                double len = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                if (len < 1e-9) { ax = 1; ay = 1; az = 1; break; }
                ax = nx / len; ay = ny / len; az = nz / len;
            }
            double tmin = double.MaxValue, tmax = double.MinValue;
            for (int k = 0; k < 16; k++)
            {
                double t = (px[k, 0] - mr) * ax + (px[k, 1] - mg) * ay + (px[k, 2] - mb) * az;
                tmin = Math.Min(tmin, t); tmax = Math.Max(tmax, t);
            }
            int Cl(double v) => (int)Math.Max(0, Math.Min(255, Math.Round(v)));
            ushort c0 = To565(Cl(mr + ax * tmax), Cl(mg + ay * tmax), Cl(mb + az * tmax));
            ushort c1 = To565(Cl(mr + ax * tmin), Cl(mg + ay * tmin), Cl(mb + az * tmin));
            if (c0 < c1) { var t = c0; c0 = c1; c1 = t; }
            uint indices = 0;
            if (c0 != c1)
            {
                From565(c0, out int r0, out int g0, out int b0); From565(c1, out int r1, out int g1, out int b1);
                var pal = new int[4, 3] { { r0, g0, b0 }, { r1, g1, b1 }, { (2 * r0 + r1) / 3, (2 * g0 + g1) / 3, (2 * b0 + b1) / 3 }, { (r0 + 2 * r1) / 3, (g0 + 2 * g1) / 3, (b0 + 2 * b1) / 3 } };
                for (int k = 0; k < 16; k++)
                {
                    int best = 0, bestD = int.MaxValue;
                    for (int p = 0; p < 4; p++)
                    {
                        int dr = px[k, 0] - pal[p, 0], dg = px[k, 1] - pal[p, 1], db = px[k, 2] - pal[p, 2];
                        int d = dr * dr + dg * dg + db * db;
                        if (d < bestD) { bestD = d; best = p; }
                    }
                    indices |= (uint)best << (2 * k);
                }
            }
            BitConverter.GetBytes(c0).CopyTo(outp, o); BitConverter.GetBytes(c1).CopyTo(outp, o + 2); BitConverter.GetBytes(indices).CopyTo(outp, o + 4);
        }

        public static byte[] Dxt1(RgbaImage img)
        {
            int bw = Math.Max(1, (img.Width + 3) / 4), bh = Math.Max(1, (img.Height + 3) / 4);
            var outp = new byte[bw * bh * 8];
            System.Threading.Tasks.Parallel.For(0, bh, by =>
            {
                for (int bx = 0; bx < bw; bx++) EncodeBlock(img, bx * 4, by * 4, outp, (by * bw + bx) * 8);
            });
            return outp;
        }

        public static void WriteDds(RgbaImage img, string path)
        {
            var mips = Mipmaps(img);
            using (var w = new BinaryWriter(File.Create(path)))
            {
                w.Write(Encoding.ASCII.GetBytes("DDS "));
                w.Write(124);
                w.Write(0x1 | 0x2 | 0x4 | 0x1000 | 0x20000 | 0x80000);
                w.Write(img.Height); w.Write(img.Width);
                w.Write(Math.Max(1, (img.Width + 3) / 4) * Math.Max(1, (img.Height + 3) / 4) * 8);
                w.Write(0); w.Write(mips.Count);
                for (int i = 0; i < 11; i++) w.Write(0);
                w.Write(32); w.Write(0x4); w.Write(Encoding.ASCII.GetBytes("DXT1")); w.Write(0); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
                w.Write(0x1000 | 0x400000 | 0x8); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
                foreach (var m in mips) w.Write(Dxt1(m));
            }
        }

        /// <summary>Decodes the top level of a DXT1 .dds (for tests).</summary>
        public static RgbaImage ReadDds(string path)
        {
            var b = File.ReadAllBytes(path);
            if (Encoding.ASCII.GetString(b, 0, 4) != "DDS " || Encoding.ASCII.GetString(b, 84, 4) != "DXT1") throw new InvalidDataException("not a DXT1 DDS");
            int h = BitConverter.ToInt32(b, 12), w = BitConverter.ToInt32(b, 16);
            var img = new RgbaImage(w, h);
            int bw = (w + 3) / 4, bh = (h + 3) / 4, o = 128;
            for (int by = 0; by < bh; by++)
                for (int bx = 0; bx < bw; bx++, o += 8)
                {
                    ushort c0 = BitConverter.ToUInt16(b, o), c1 = BitConverter.ToUInt16(b, o + 2);
                    uint idx = BitConverter.ToUInt32(b, o + 4);
                    From565(c0, out int r0, out int g0, out int b0); From565(c1, out int r1, out int g1, out int b1);
                    var pal = c0 > c1
                        ? new int[4, 3] { { r0, g0, b0 }, { r1, g1, b1 }, { (2 * r0 + r1) / 3, (2 * g0 + g1) / 3, (2 * b0 + b1) / 3 }, { (r0 + 2 * r1) / 3, (g0 + 2 * g1) / 3, (b0 + 2 * b1) / 3 } }
                        : new int[4, 3] { { r0, g0, b0 }, { r1, g1, b1 }, { (r0 + r1) / 2, (g0 + g1) / 2, (b0 + b1) / 2 }, { 0, 0, 0 } };
                    for (int k = 0; k < 16; k++)
                    {
                        int x = bx * 4 + (k & 3), y = by * 4 + (k >> 2);
                        if (x >= w || y >= h) continue;
                        int p = (int)((idx >> (2 * k)) & 3), d = (y * w + x) * 4;
                        img.Data[d] = (byte)pal[p, 0]; img.Data[d + 1] = (byte)pal[p, 1]; img.Data[d + 2] = (byte)pal[p, 2]; img.Data[d + 3] = 255;
                    }
                }
            return img;
        }

        // ------------------------------------------------------------------ ACE (DXT1, mipmapped, file packed)

        /// <summary>A small .ace: DXT1 pixels with mipmaps, and the whole file packed with zlib ("SIMISA@F"). Same layout as
        /// the DXT1 files MSTS came with: levels of 4 px and up are a length and their blocks, 2 px and 1 px are plain rows.
        /// Only for square pictures whose side is a power of two (4 px or more); others are written with WriteAce.</summary>
        public static void WriteAceCompressed(RgbaImage img, string path)
        {
            if (img.Width != img.Height || img.Width < 4 || (img.Width & (img.Width - 1)) != 0) { WriteAce(img, path); return; }
            var levels = Mipmaps(img);
            var body = new MemoryStream();
            using (var w = new BinaryWriter(body, Encoding.ASCII, true))
            {
                w.Write(1); w.Write(0x01 | 0x10); w.Write(img.Width); w.Write(img.Height); w.Write(0x12); w.Write(3);
                w.Write(new byte[128]);
                foreach (int ch in new[] { 3, 4, 5 }) { w.Write(8L); w.Write((long)ch); }
                // One offset for every level, counted from the end of the 16-byte SIMISA header.
                int pos = 4 * 6 + 128 + 3 * 16 + 4 * levels.Count;
                foreach (var l in levels)
                {
                    w.Write(pos);
                    pos += l.Width >= 4 ? 4 + l.Width / 4 * (l.Height / 4) * 8 : l.Width * l.Height * 3;
                }
                foreach (var l in levels)
                {
                    if (l.Width >= 4)
                    {
                        var blocks = Dxt1(l);
                        w.Write(blocks.Length); w.Write(blocks);
                        continue;
                    }
                    for (int y = 0; y < l.Height; y++)
                        for (int c = 0; c < 3; c++)
                            for (int x = 0; x < l.Width; x++) w.Write(l.Data[(y * l.Width + x) * 4 + c]);
                }
            }
            using (var file = File.Create(path))
            {
                file.Write(Encoding.ASCII.GetBytes("SIMISA@F"), 0, 8);
                file.Write(BitConverter.GetBytes((int)body.Length), 0, 4);
                file.Write(Encoding.ASCII.GetBytes("@@@@"), 0, 4);
                using (var z = new ZLibStream(file, CompressionLevel.Optimal, true)) body.WriteTo(z);
            }
        }

        // ------------------------------------------------------------------ ACE (uncompressed, mipmapped)

        public static void WriteAce(RgbaImage img, string path)
        {
            bool mip = img.Width == img.Height && (img.Width & (img.Width - 1)) == 0;
            var levels = mip ? Mipmaps(img) : new List<RgbaImage> { img };
            using (var w = new BinaryWriter(File.Create(path)))
            {
                w.Write(Encoding.ASCII.GetBytes("SIMISA@@@@@@@@@@"));
                w.Write(1); w.Write(mip ? 1 : 0); w.Write(img.Width); w.Write(img.Height); w.Write(14); w.Write(3);
                w.Write(new byte[128]);
                foreach (int ch in new[] { 3, 4, 5 }) { w.Write(8L); w.Write((long)ch); }
                // Row offset tables for every level (offsets from the end of the 16-byte SIMISA header), then the rows.
                int headerAfterSimis = 4 + 4 * 5 + 128 + 3 * 16;
                long pos = headerAfterSimis;
                foreach (var l in levels) pos += 4L * l.Height;
                foreach (var l in levels)
                    for (int y = 0; y < l.Height; y++) { w.Write((int)pos); pos += 3L * l.Width; }
                foreach (var l in levels)
                {
                    var row = new byte[l.Width * 3];
                    for (int y = 0; y < l.Height; y++)
                    {
                        for (int c = 0; c < 3; c++)
                            for (int x = 0; x < l.Width; x++) row[c * l.Width + x] = l.Data[(y * l.Width + x) * 4 + c];
                        w.Write(row);
                    }
                }
            }
        }
    }
}
