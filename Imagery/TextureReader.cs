// ORE - Other Route Editor
// File: Imagery/TextureReader.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-22 21:18 UTC  Created (user, 12-22: paint merged into the terrain textures at each terrain save). Reads .ace and
//                         .dds files without a graphics card: ACE as Open Rails' AceFile does (plain or deflated, scan lines
//                         or raw 565 / 5551 / 4444 / DXT1 / DXT3 / DXT5), DDS as DXT1, DXT3, DXT5 or 24 / 32 bit. Only the
//                         largest level is read; colours only, alpha becomes 255.
//   2026-12-29 00:34 UTC  User: Convert to PNG in the shape viewer. Read(path, true) keeps the transparency (mask, 16-bit, DXT1 / 3 / 5 and
//                         //                         32-bit alpha); uncompressed DDS with 16 bits and with any colour masks are read too.

using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace ORE.Imagery
{
    public static class TextureReader
    {
        /// <summary>The largest level of a texture file. Throws InvalidDataException when the format is not known.</summary>
        public static RgbaImage Read(string path) => Read(path, false);

        /// <summary>alpha = with the transparency of the file; otherwise every pixel is solid.</summary>
        public static RgbaImage Read(string path, bool alpha)
        {
            var bytes = File.ReadAllBytes(path);
            RgbaImage image;
            if (bytes.Length > 128 && Encoding.ASCII.GetString(bytes, 0, 4) == "DDS ") image = ReadDds(bytes);
            else if (bytes.Length > 16 && Encoding.ASCII.GetString(bytes, 0, 7) == "SIMISA@") image = ReadAce(bytes);
            else image = ImageCodec.Decode(bytes);
            // An alpha channel that was never filled would give a picture in which nothing can be seen.
            return alpha && !Clear(image) ? image : Opaque(image);
        }

        static bool Clear(RgbaImage image)
        {
            for (var i = 3; i < image.Data.Length; i += 4) if (image.Data[i] != 0) return false;
            return true;
        }

        static RgbaImage ReadAce(byte[] bytes)
        {
            Stream stream = new MemoryStream(bytes, 16, bytes.Length - 16, false);
            // "SIMISA@F", size, "@@@@", then zlib (its two header bytes are skipped).
            if (bytes[7] == (byte)'F') stream = new DeflateStream(new MemoryStream(bytes, 18, bytes.Length - 18, false), CompressionMode.Decompress);
            using (var reader = new BinaryReader(stream))
            {
                if (reader.ReadInt32() != 1) throw new InvalidDataException("not an ACE texture");
                int options = reader.ReadInt32(), width = reader.ReadInt32(), height = reader.ReadInt32(), format = reader.ReadInt32(), count = reader.ReadInt32();
                if (width < 1 || height < 1 || width > 16384 || height > 16384 || count < 1 || count > 8) throw new InvalidDataException("ACE size not valid");
                Skip(reader, 128);
                var sizes = new int[count]; var types = new int[count];
                for (var i = 0; i < count; i++) { sizes[i] = (byte)reader.ReadUInt64(); types[i] = (int)reader.ReadUInt64(); }
                // Type 2 is a mask of one bit, type 6 an alpha channel. Without either the texture is solid, whatever its blocks say.
                var mask = Array.IndexOf(types, 6) >= 0 ? 6 : Array.IndexOf(types, 2) >= 0 ? 2 : 0;
                RgbaImage Seen(RgbaImage i) => mask == 0 ? Opaque(i) : i;
                var levels = (options & 1) != 0 ? 1 + (int)Math.Round(Math.Log(width, 2)) : 1;
                if ((options & 0x10) != 0)
                {
                    Skip(reader, levels * 4);
                    var data = Take(reader, reader.ReadInt32());
                    switch (format)
                    {
                        case 0x0E: case 0x10: case 0x11: return Seen(Packed(data, 0, width, height, format));
                        case 0x12: return Seen(Blocks(data, 0, width, height, 8, 0, 0));
                        case 0x14: case 0x16: return Seen(Blocks(data, 0, width, height, 16, 8, format == 0x14 ? 3 : 5));
                        default: throw new InvalidDataException("ACE format " + format + " not known");
                    }
                }
                for (var l = 0; l < levels; l++) Skip(reader, 4 * (height >> l));
                var image = new RgbaImage(width, height);
                for (var y = 0; y < height; y++)
                    for (var c = 0; c < count; c++)
                    {
                        var row = Take(reader, sizes[c] == 1 ? (width + 7) / 8 : width);
                        var to = types[c] == mask ? 3 : types[c] - 3;
                        if (types[c] != mask && (to < 0 || to > 2)) continue;
                        for (var x = 0; x < width; x++)
                            image.Data[(y * width + x) * 4 + to] = sizes[c] == 1 ? (byte)(((row[x / 8] >> (7 - x % 8)) & 1) * 255) : row[x];
                    }
                return Seen(image);
            }
        }

        static RgbaImage ReadDds(byte[] b)
        {
            int height = BitConverter.ToInt32(b, 12), width = BitConverter.ToInt32(b, 16), flags = BitConverter.ToInt32(b, 80);
            if (width < 1 || height < 1 || width > 16384 || height > 16384) throw new InvalidDataException("DDS size not valid");
            if ((flags & 4) != 0)
                switch (Encoding.ASCII.GetString(b, 84, 4))
                {
                    case "DXT1": return Blocks(b, 128, width, height, 8, 0, 0);
                    case "DXT2": case "DXT3": return Blocks(b, 128, width, height, 16, 8, 3);
                    case "DXT4": case "DXT5": return Blocks(b, 128, width, height, 16, 8, 5);
                    default: throw new InvalidDataException("DDS format " + Encoding.ASCII.GetString(b, 84, 4) + " not known");
                }
            var bits = BitConverter.ToInt32(b, 88);
            if ((flags & 0x40) == 0 || bits != 16 && bits != 24 && bits != 32) throw new InvalidDataException("DDS with " + bits + " bits not known");
            // Red, green, blue and alpha: where each one starts in a pixel, and its highest value.
            var shift = new int[4]; var most = new uint[4];
            for (var c = 0; c < 4; c++)
            {
                var mask = c == 3 && (flags & 1) == 0 ? 0 : BitConverter.ToUInt32(b, 92 + c * 4);
                if (mask == 0 && c < 3) throw new InvalidDataException("DDS colour masks not known");
                while (mask != 0 && (mask & 1) == 0) { mask >>= 1; shift[c]++; }
                most[c] = mask;
            }
            var image = new RgbaImage(width, height); var step = bits / 8;
            if (b.Length < 128 + (long)width * height * step) throw new InvalidDataException("DDS too short");
            for (var i = 0; i < width * height; i++)
            {
                uint v = 0;
                for (var k = 0; k < step; k++) v |= (uint)b[128 + i * step + k] << (8 * k);
                for (var c = 0; c < 4; c++) image.Data[i * 4 + c] = most[c] == 0 ? (byte)255 : (byte)((ulong)((v >> shift[c]) & most[c]) * 255 / most[c]);
            }
            return image;
        }

        static RgbaImage Packed(byte[] data, int at, int width, int height, int format)
        {
            var image = new RgbaImage(width, height);
            if (data.Length < width * height * 2) throw new InvalidDataException("texture too short");
            for (var i = 0; i < width * height; i++)
            {
                int v = BitConverter.ToUInt16(data, at + i * 2), r, g, b, a = 255;
                if (format == 0x0E) { r = (v >> 11) * 255 / 31; g = ((v >> 5) & 63) * 255 / 63; b = (v & 31) * 255 / 31; }
                else if (format == 0x10) { r = ((v >> 10) & 31) * 255 / 31; g = ((v >> 5) & 31) * 255 / 31; b = (v & 31) * 255 / 31; a = v >> 15 == 0 ? 0 : 255; }
                else { r = ((v >> 8) & 15) * 17; g = ((v >> 4) & 15) * 17; b = (v & 15) * 17; a = (v >> 12) * 17; }
                image.Data[i * 4] = (byte)r; image.Data[i * 4 + 1] = (byte)g; image.Data[i * 4 + 2] = (byte)b; image.Data[i * 4 + 3] = (byte)a;
            }
            return image;
        }

        /// <summary>DXT blocks; colour = where the 8 colour bytes sit in a block; dxt = 3 or 5 for the kind of alpha before them,
        /// 0 = DXT1, which can only have pixels that are not there at all.</summary>
        static RgbaImage Blocks(byte[] data, int at, int width, int height, int size, int colour, int dxt)
        {
            var image = new RgbaImage(width, height);
            int across = (width + 3) / 4, down = (height + 3) / 4;
            if (data.Length < at + (long)across * down * size) throw new InvalidDataException("texture too short");
            var p = new int[4, 3]; var alpha = new int[8];
            for (var by = 0; by < down; by++)
                for (var bx = 0; bx < across; bx++)
                {
                    var o = at + (by * across + bx) * size + colour;
                    int c0 = BitConverter.ToUInt16(data, o), c1 = BitConverter.ToUInt16(data, o + 2); var index = BitConverter.ToUInt32(data, o + 4);
                    for (var i = 0; i < 2; i++) { var c = i == 0 ? c0 : c1; p[i, 0] = (c >> 11) * 255 / 31; p[i, 1] = ((c >> 5) & 63) * 255 / 63; p[i, 2] = (c & 31) * 255 / 31; }
                    var four = size == 16 || c0 > c1;
                    for (var k = 0; k < 3; k++)
                    {
                        p[2, k] = four ? (2 * p[0, k] + p[1, k]) / 3 : (p[0, k] + p[1, k]) / 2;
                        p[3, k] = four ? (p[0, k] + 2 * p[1, k]) / 3 : 0;
                    }
                    ulong clear = dxt == 0 ? 0 : BitConverter.ToUInt64(data, o - 8);
                    if (dxt == 5)
                    {
                        alpha[0] = (int)(clear & 255); alpha[1] = (int)(clear >> 8 & 255);
                        var seven = alpha[0] > alpha[1];
                        for (var i = 2; i < 8; i++) alpha[i] = seven ? ((8 - i) * alpha[0] + (i - 1) * alpha[1]) / 7 : i < 6 ? ((6 - i) * alpha[0] + (i - 1) * alpha[1]) / 5 : i == 6 ? 0 : 255;
                    }
                    for (var i = 0; i < 16; i++)
                    {
                        int x = bx * 4 + (i & 3), y = by * 4 + (i >> 2);
                        if (x >= width || y >= height) continue;
                        var n = (int)((index >> (2 * i)) & 3); var d = (y * width + x) * 4;
                        for (var k = 0; k < 3; k++) image.Data[d + k] = (byte)p[n, k];
                        image.Data[d + 3] = (byte)(dxt == 3 ? (int)(clear >> (4 * i) & 15) * 17 : dxt == 5 ? alpha[(int)(clear >> (16 + 3 * i) & 7)] : four || n < 3 ? 255 : 0);
                    }
                }
            return image;
        }

        static RgbaImage Opaque(RgbaImage image)
        {
            for (var i = 3; i < image.Data.Length; i += 4) image.Data[i] = 255;
            return image;
        }

        static void Skip(BinaryReader reader, int count) => Take(reader, count);

        static byte[] Take(BinaryReader reader, int count)
        {
            if (count < 0 || count > 1 << 30) throw new InvalidDataException("texture not valid");
            var bytes = reader.ReadBytes(count);
            return bytes.Length == count ? bytes : throw new InvalidDataException("texture too short");
        }
    }
}
