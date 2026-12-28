// ORE - Other Route Editor
// File: Viewport/WorldBinary.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-27 18:18 UTC  Created. User: replace compressed / binary .w files with text. MSTS packed the .w files it wrote (also the
//                         empty ones), and ORE refused to save into them. They are now read as text here; the save writes text.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using Orts.Parsers.Msts;

namespace Orts.Viewer3D
{
    /// <summary>
    /// Turns the binary form of a .w file into the text form. A block is its token (4 bytes), its length (4 bytes), a label and
    /// then values or more blocks. The file does not say what the values are, so each block's values are listed here. Anything
    /// that is not listed, or does not fit its length, stops the conversion: nothing is ever left out or guessed.
    /// </summary>
    public static class WorldBinary
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public const string TextHeader = "SIMISA@@@@@@@@@@JINX0w0t______";

        // u = whole number, i = whole number with sign, x = 8 hex digits, f = number, s = text, b = blocks.
        // n = number stored either way: small bit patterns can only be whole numbers. "*" after the last one = any number of them.
        static readonly Dictionary<string, string> Values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Tr_Worldfile"] = "b", ["Tr_Watermark"] = "i", ["VDbIdCount"] = "u", ["ViewDbSphere"] = "b", ["Radius"] = "f",
            ["Static"] = "b", ["CollideObject"] = "b", ["TrackObj"] = "b", ["Dyntrack"] = "b", ["Gantry"] = "b", ["Forest"] = "b",
            ["Signal"] = "b", ["Speedpost"] = "b", ["LevelCr"] = "b", ["CarSpawner"] = "b", ["Siding"] = "b", ["Platform"] = "b",
            ["Hazard"] = "b", ["Pickup"] = "b", ["Transfer"] = "b", ["Telepole"] = "b", ["Ruler"] = "b",
            ["UiD"] = "u", ["FileName"] = "s", ["StaticFlags"] = "x", ["Position"] = "fff", ["QDirection"] = "ffff", ["Matrix3x3"] = "fffffffff",
            ["VDbId"] = "u", ["StaticDetailLevel"] = "i", ["CollideFlags"] = "u", ["CollideFunction"] = "u", ["MaxVisDistance"] = "f",
            ["SectionIdx"] = "u", ["Elevation"] = "f", ["JNodePosn"] = "iifff", ["ShapeTemplate"] = "s",
            ["TrackSections"] = "b", ["TrackSection"] = "[SectionCurve]uff", ["SectionCurve"] = "u",
            ["TreeTexture"] = "s", ["ScaleRange"] = "ff", ["Area"] = "ff", ["TreeSize"] = "ff", ["Population"] = "u",
            ["SignalSubObj"] = "x", ["SignalUnits"] = "ub", ["SignalUnit"] = "ub", ["TrItemId"] = "ii",
            ["Speed_Digit_Tex"] = "s", ["Speed_Sign_Shape"] = "uf*", ["Speed_Text_Size"] = "fff",
            ["LevelCrParameters"] = "ff", ["LevelCrData"] = "xu", ["LevelCrTiming"] = "fff", ["CrashProbability"] = "u",
            ["CarFrequency"] = "f", ["CarAvSpeed"] = "f", ["SidingData"] = "x", ["PlatformData"] = "x",
            ["Width"] = "f", ["Height"] = "f", ["SpeedRange"] = "ff", ["PickupType"] = "uu", ["PickupAnimData"] = "nn", ["PickupCapacity"] = "ff",
            ["StartPosition"] = "fff", ["EndPosition"] = "fff", ["Direction"] = "fff", ["StartType"] = "u", ["EndType"] = "u",
            ["StartDirection"] = "f", ["EndDirection"] = "f", ["Config"] = "u", ["Quality"] = "u",
        };

        /// <summary>The bytes of a .w file with the packing taken off (SIMISA@F: 16 bytes, then zlib). Other files stay as they are.</summary>
        public static byte[] Unpack(byte[] bytes)
        {
            var unicode = bytes.Length >= 34 && bytes[0] == 0xFF && bytes[1] == 0xFE;
            var head = unicode ? Encoding.Unicode.GetString(bytes, 2, 32) : bytes.Length >= 16 ? Encoding.ASCII.GetString(bytes, 0, 16) : "";
            if (!head.StartsWith("SIMISA@F", StringComparison.Ordinal)) return bytes;
            var from = unicode ? 34 : 16;
            var to = new MemoryStream();
            var plain = unicode ? new UnicodeEncoding(false, true) : (Encoding)new UTF8Encoding(false);
            to.Write(plain.GetPreamble(), 0, plain.GetPreamble().Length);
            to.Write(plain.GetBytes("SIMISA@@@@@@@@@@"), 0, plain.GetByteCount("SIMISA@@@@@@@@@@"));
            using (var zip = new DeflateStream(new MemoryStream(bytes, from + 2, bytes.Length - from - 2), CompressionMode.Decompress))
                zip.CopyTo(to);
            return to.ToArray();
        }

        /// <summary>Is this (unpacked) file in the binary form? Its header has a "b" where text files have a "t".</summary>
        public static bool IsBinary(byte[] bytes) =>
            bytes.Length >= 32 && Encoding.ASCII.GetString(bytes, 0, 21) == "SIMISA@@@@@@@@@@JINX0" && bytes[23] == (byte)'b';

        /// <summary>The text form of an unpacked binary .w file. Throws InvalidDataException when something in it is not known.</summary>
        public static string ToText(byte[] bytes)
        {
            var text = new StringBuilder(TextHeader + "\r\n\r\n");
            var at = 32;
            while (at < bytes.Length) Block(bytes, ref at, bytes.Length, 0, text);
            return text.ToString();
        }

        static void Block(byte[] bytes, ref int at, int end, int depth, StringBuilder text)
        {
            if (end - at < 9) throw new InvalidDataException("the file ends inside a block");
            var token = (TokenID)BitConverter.ToUInt32(bytes, at);
            var length = BitConverter.ToUInt32(bytes, at + 4);
            at += 8;
            if (length < 1 || length > end - at) throw new InvalidDataException("block " + token + " is longer than the file");
            var close = at + (int)length;
            var label = bytes[at++];
            if (label * 2 > close - at) throw new InvalidDataException("block " + token + " has a damaged label");
            var name = token.ToString();
            if (!Values.TryGetValue(name, out var kinds)) throw new InvalidDataException("block " + name + " is not known in binary files");
            text.Append('\t', depth).Append(name);
            if (label > 0) text.Append(' ').Append(Quote(Encoding.Unicode.GetString(bytes, at, label * 2)));
            text.Append(" (");
            at += label * 2;

            var blocks = false;
            if (kinds.StartsWith("[", StringComparison.Ordinal))
            {
                // One block, then values on the lines after it.
                text.Append("\r\n");
                Block(bytes, ref at, close, depth + 1, text);
                kinds = kinds.Substring(kinds.IndexOf(']') + 1);
                text.Append('\t', depth + 1);
            }
            for (var k = 0; k < kinds.Length; k++)
            {
                var kind = kinds[k];
                if (kind == 'b')
                {
                    blocks = true;
                    text.Append("\r\n");
                    while (at < close) Block(bytes, ref at, close, depth + 1, text);
                }
                else if (kind == '*')
                    while (at < close) Value(bytes, ref at, close, kinds[k - 1], name, text);
                else
                    Value(bytes, ref at, close, kind, name, text);
            }
            if (at != close) throw new InvalidDataException("block " + name + " has more values than expected");
            if (blocks) text.Append('\t', depth).Append(")\r\n");
            else text.Append(" )\r\n");
        }

        static void Value(byte[] bytes, ref int at, int close, char kind, string name, StringBuilder text)
        {
            if (close - at < (kind == 's' ? 2 : 4)) throw new InvalidDataException("block " + name + " has fewer values than expected");
            text.Append(' ');
            if (kind == 's')
            {
                var size = BitConverter.ToUInt16(bytes, at) * 2;
                at += 2;
                if (size > close - at) throw new InvalidDataException("block " + name + " has a damaged text");
                text.Append(Quote(Encoding.Unicode.GetString(bytes, at, size)));
                at += size;
                return;
            }
            var whole = BitConverter.ToUInt32(bytes, at);
            var number = BitConverter.ToSingle(bytes, at);
            at += 4;
            if (kind == 'n') kind = whole < 0x00800000 ? 'u' : 'f';
            if (kind == 'f' && (float.IsNaN(number) || float.IsInfinity(number))) throw new InvalidDataException("block " + name + " holds a value that is not a number");
            text.Append(kind == 'f' ? number.ToString("R", Inv) : kind == 'x' ? whole.ToString("x8", Inv) : kind == 'i' ? ((int)whole).ToString(Inv) : whole.ToString(Inv));
        }

        static string Quote(string value)
        {
            if (value.IndexOf('"') >= 0) throw new InvalidDataException("a name holds a quotation mark");
            return value.Length == 0 || value.IndexOfAny(new[] { ' ', '\t', '(', ')' }) >= 0 ? "\"" + value + "\"" : value;
        }
    }
}
