// ORE - Other Route Editor
// File: Imagery/TextureReader.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-22 21:18 UTC  Created (user, 12-22: paint merged into the terrain textures at each terrain save). Reads .ace and
//                         .dds files without a graphics card: ACE as Open Rails' AceFile does (plain or deflated, scan lines
//                         or raw 565 / 5551 / 4444 / DXT1 / DXT3 / DXT5), DDS as DXT1, DXT3, DXT5 or 24 / 32 bit. Only the
//                         largest level is read; colours only, alpha becomes 255.

using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace ORE.Imagery
{
    public static class TextureReader
    {
        /// <summary>The largest level of a texture file. Throws InvalidDataException when the format is not known.</summary>
        public static RgbaImage Read(string path)
        {
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length > 128 && Encoding.ASCII.GetString(bytes, 0, 4) == "DDS ") return ReadDds(bytes);
            if (bytes.Length > 16 && Encoding.ASCII.GetString(bytes, 0, 7) == "SIMISA@") return ReadAce(bytes);
            return ImageCodec.Decode(bytes);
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
                var levels = (options & 1) != 0 ? 1 + (int)Math.Round(Math.Log(width, 2)) : 1;
                if ((options & 0x10) != 0)
                {
                    Skip(reader, levels * 4);
                    var data = Take(reader, reader.ReadInt32());
                    switch (format)
                    {
                        case 0x0E: case 0x10: case 0x11: return Packed(data, 0, width, height, format);
                        case 0x12: return Blocks(data, 0, width, height, 8, 0);
                        case 0x14: case 0x16: return Blocks(data, 0, width, height, 16, 8);
                        default: throw new InvalidDataException("ACE format " + format + " not known");
                    }
                }
                for (var l = 0; l < levels; l++) Skip(reader, 4 * (height >> l));
                var image = new RgbaImage(width, height);
                for (var y = 0; y < height; y++)
                    for (var c = 0; c < count; c++)
                    {
                        var row = Take(reader, sizes[c] == 1 ? (width + 7) / 8 : width);
                        if (types[c] < 3 || types[c] > 5) continue;
                        for (var x = 0; x < width; x++)
                            image.Data[(y * width + x) * 4 + types[c] - 3] = sizes[c] == 1 ? (byte)(((row[x / 8] >> (7 - x % 8)) & 1) * 255) : row[x];
                    }
                return Opaque(image);
            }
        }

        static RgbaImage ReadDds(byte[] b)
        {
            int height = BitConverter.ToInt32(b, 12), width = BitConverter.ToInt32(b, 16), flags = BitConverter.ToInt32(b, 80);
            if (width < 1 || height < 1 || width > 16384 || height > 16384) throw new InvalidDataException("DDS size not valid");
            if ((flags & 4) != 0)
                switch (Encoding.ASCII.GetString(b, 84, 4))
                {
                    case "DXT1": return Blocks(b, 128, width, height, 8, 0);
                    case "DXT2": case "DXT3": case "DXT4": case "DXT5": return Blocks(b, 128, width, height, 16, 8);
                    default: throw new InvalidDataException("DDS format " + Encoding.ASCII.GetString(b, 84, 4) + " not known");
                }
            var bits = BitConverter.ToInt32(b, 88);
            if ((flags & 0x40) == 0 || bits != 24 && bits != 32) throw new InvalidDataException("DDS with " + bits + " bits not known");
            var shift = new int[3];
            for (var c = 0; c < 3; c++)
            {
                var mask = BitConverter.ToUInt32(b, 92 + c * 4);
                shift[c] = mask == 0xFF ? 0 : mask == 0xFF00 ? 1 : mask == 0xFF0000 ? 2 : mask == 0xFF000000 ? 3 : throw new InvalidDataException("DDS colour masks not known");
            }
            var image = new RgbaImage(width, height); var step = bits / 8;
            if (b.Length < 128 + (long)width * height * step) throw new InvalidDataException("DDS too short");
            for (var i = 0; i < width * height; i++)
                for (var c = 0; c < 3; c++) image.Data[i * 4 + c] = b[128 + i * step + shift[c]];
            return Opaque(image);
        }

        static RgbaImage Packed(byte[] data, int at, int width, int height, int format)
        {
            var image = new RgbaImage(width, height);
            if (data.Length < width * height * 2) throw new InvalidDataException("texture too short");
            for (var i = 0; i < width * height; i++)
            {
                int v = BitConverter.ToUInt16(data, at + i * 2), r, g, b;
                if (format == 0x0E) { r = (v >> 11) * 255 / 31; g = ((v >> 5) & 63) * 255 / 63; b = (v & 31) * 255 / 31; }
                else if (format == 0x10) { r = ((v >> 10) & 31) * 255 / 31; g = ((v >> 5) & 31) * 255 / 31; b = (v & 31) * 255 / 31; }
                else { r = ((v >> 8) & 15) * 17; g = ((v >> 4) & 15) * 17; b = (v & 15) * 17; }
                image.Data[i * 4] = (byte)r; image.Data[i * 4 + 1] = (byte)g; image.Data[i * 4 + 2] = (byte)b;
            }
            return Opaque(image);
        }

        /// <summary>DXT colour blocks; colour = where the 8 colour bytes sit in a block.</summary>
        static RgbaImage Blocks(byte[] data, int at, int width, int height, int size, int colour)
        {
            var image = new RgbaImage(width, height);
            int across = (width + 3) / 4, down = (height + 3) / 4;
            if (data.Length < at + (long)across * down * size) throw new InvalidDataException("texture too short");
            var p = new int[4, 3];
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
                    for (var i = 0; i < 16; i++)
                    {
                        int x = bx * 4 + (i & 3), y = by * 4 + (i >> 2);
                        if (x >= width || y >= height) continue;
                        var n = (int)((index >> (2 * i)) & 3); var d = (y * width + x) * 4;
                        for (var k = 0; k < 3; k++) image.Data[d + k] = (byte)p[n, k];
                    }
                }
            return Opaque(image);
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
