// ORE - Other Route Editor
// File: Terrain/SimisBinary.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-21 16:22 UTC  Created (P5 terrain, build step 1). A binary SIMISA file (.t, .td, td_idx.dat) as a tree of blocks
//                         (token, length, label, then either raw data or a prefix plus child blocks). Container tokens are
//                         given by the caller; everything else is kept as raw bytes, so reading and writing an unedited file
//                         gives the same bytes back. Lengths are worked out again on write. Uncompressed files only (as
//                         MSTS writes .t); a compressed file is refused with a message.
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ORE.Terrain
{
    /// <summary>What sits in a container block before its child blocks.</summary>
    public enum SimisPrefix { None, UInt, String }

    public sealed class SimisBlock
    {
        public uint Token;
        public string Label = "";
        /// <summary>Leaf data (null for containers).</summary>
        public byte[] Data;
        /// <summary>Container: bytes before the children (a count or a string), as read.</summary>
        public byte[] Prefix;
        public List<SimisBlock> Children;
        public bool IsContainer => Children != null;

        public SimisBlock(uint token) { Token = token; }

        public static SimisBlock Leaf(uint token, byte[] data) => new SimisBlock(token) { Data = data };
        public static SimisBlock Container(uint token, byte[] prefix = null) => new SimisBlock(token) { Prefix = prefix ?? new byte[0], Children = new List<SimisBlock>() };

        public SimisBlock Child(uint token) => Children?.FirstOrDefault(c => c.Token == token);
        public IEnumerable<SimisBlock> All(uint token) => Children?.Where(c => c.Token == token) ?? Enumerable.Empty<SimisBlock>();

        // ---------------------------------------------------------------- leaf helpers

        public float Float(int offset = 0) => BitConverter.ToSingle(Data, offset);
        public int Int(int offset = 0) => BitConverter.ToInt32(Data, offset);
        public uint UInt(int offset = 0) => BitConverter.ToUInt32(Data, offset);
        public void SetFloat(float value, int offset = 0) { EnsureData(offset + 4); Array.Copy(BitConverter.GetBytes(value), 0, Data, offset, 4); }
        public void SetInt(int value, int offset = 0) { EnsureData(offset + 4); Array.Copy(BitConverter.GetBytes(value), 0, Data, offset, 4); }
        public void SetUInt(uint value, int offset = 0) { EnsureData(offset + 4); Array.Copy(BitConverter.GetBytes(value), 0, Data, offset, 4); }

        void EnsureData(int length)
        {
            if (Data == null) Data = new byte[length];
            else if (Data.Length < length) { var d = new byte[length]; Array.Copy(Data, d, Data.Length); Data = d; }
        }

        /// <summary>A SIMIS string (ushort length, UTF-16 characters) at offset.</summary>
        public static string ReadString(byte[] data, int offset, out int next)
        {
            var count = BitConverter.ToUInt16(data, offset);
            var s = Encoding.Unicode.GetString(data, offset + 2, count * 2);
            next = offset + 2 + count * 2;
            return s;
        }

        public static byte[] StringBytes(string s)
        {
            var b = new byte[2 + s.Length * 2];
            Array.Copy(BitConverter.GetBytes((ushort)s.Length), b, 2);
            Encoding.Unicode.GetBytes(s, 0, s.Length, b, 2);
            return b;
        }

        public string String(int offset = 0) => ReadString(Data, offset, out _);

        public SimisBlock Clone()
        {
            var b = new SimisBlock(Token) { Label = Label, Data = Data?.ToArray(), Prefix = Prefix?.ToArray() };
            if (Children != null) b.Children = Children.Select(c => c.Clone()).ToList();
            return b;
        }
    }

    public sealed class SimisFile
    {
        public static readonly Encoding Ascii = Encoding.ASCII;
        /// <summary>The 32-byte header (SIMISA@@@@@@@@@@JINX0t6b______\r\n).</summary>
        public byte[] Header;
        public readonly List<SimisBlock> Blocks = new List<SimisBlock>();

        public SimisBlock Block(uint token) => Blocks.FirstOrDefault(b => b.Token == token);

        public static SimisFile Read(string path, IDictionary<uint, SimisPrefix> containers) => Parse(File.ReadAllBytes(path), containers, path);

        public static SimisFile Parse(byte[] bytes, IDictionary<uint, SimisPrefix> containers, string name = "file")
        {
            if (bytes.Length < 32 || Ascii.GetString(bytes, 0, 6) != "SIMISA")
                throw new InvalidDataException(name + " is not a SIMISA file");
            if (bytes[7] == (byte)'F' || Ascii.GetString(bytes, 4, 4) == "A@F@")
                throw new InvalidDataException(name + " is compressed; ORE edits uncompressed binary files only");
            var head = Ascii.GetString(bytes, 16, 8);
            if (!head.StartsWith("JINX0", StringComparison.Ordinal) || head[7] != 'b')
                throw new InvalidDataException(name + " is not a binary SIMIS file");
            var f = new SimisFile { Header = bytes.Take(32).ToArray() };
            var pos = 32;
            while (pos + 9 <= bytes.Length)
                f.Blocks.Add(ReadBlock(bytes, ref pos, bytes.Length, containers));
            return f;
        }

        static SimisBlock ReadBlock(byte[] bytes, ref int pos, int end, IDictionary<uint, SimisPrefix> containers)
        {
            var token = BitConverter.ToUInt32(bytes, pos);
            var length = BitConverter.ToInt32(bytes, pos + 4);
            var start = pos + 8;
            var stop = start + length;
            if (length < 1 || stop > end) throw new InvalidDataException("bad block length at byte " + pos);
            var labelCount = bytes[start];
            var label = labelCount > 0 ? Encoding.Unicode.GetString(bytes, start + 1, labelCount * 2) : "";
            var dataStart = start + 1 + labelCount * 2;
            pos = stop;
            if (containers != null && containers.TryGetValue(token, out var prefix))
            {
                var p = dataStart;
                var prefixLength = prefix == SimisPrefix.UInt ? 4 : prefix == SimisPrefix.String ? 2 + 2 * BitConverter.ToUInt16(bytes, p) : 0;
                if (p + prefixLength <= stop)
                {
                    var block = SimisBlock.Container(token, bytes.Skip(p).Take(prefixLength).ToArray());
                    block.Label = label;
                    p += prefixLength;
                    try
                    {
                        while (p + 9 <= stop)
                            block.Children.Add(ReadBlock(bytes, ref p, stop, containers));
                        if (p == stop) return block;
                    }
                    catch (InvalidDataException)
                    {
                    }
                }
            }
            return new SimisBlock(token) { Label = label, Data = bytes.Skip(dataStart).Take(stop - dataStart).ToArray() };
        }

        public byte[] ToBytes()
        {
            using (var ms = new MemoryStream())
            {
                ms.Write(Header, 0, Header.Length);
                foreach (var b in Blocks) Write(ms, b);
                return ms.ToArray();
            }
        }

        public void Save(string path) => File.WriteAllBytes(path, ToBytes());

        static byte[] Body(SimisBlock b)
        {
            using (var ms = new MemoryStream())
            {
                ms.WriteByte((byte)b.Label.Length);
                if (b.Label.Length > 0) { var lb = Encoding.Unicode.GetBytes(b.Label); ms.Write(lb, 0, lb.Length); }
                if (b.IsContainer)
                {
                    ms.Write(b.Prefix, 0, b.Prefix.Length);
                    foreach (var c in b.Children) Write(ms, c);
                }
                else if (b.Data != null)
                    ms.Write(b.Data, 0, b.Data.Length);
                return ms.ToArray();
            }
        }

        static void Write(Stream s, SimisBlock b)
        {
            var body = Body(b);
            s.Write(BitConverter.GetBytes(b.Token), 0, 4);
            s.Write(BitConverter.GetBytes(body.Length), 0, 4);
            s.Write(body, 0, body.Length);
        }
    }
}
