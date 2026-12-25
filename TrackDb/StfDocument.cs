// ORE - Other Route Editor
// File: TrackDb/StfDocument.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-16 18:42 UTC  Created. Lossless reader and writer for MSTS text (STF) files such as .tdb, .rdb, .tit and
//                         .rit. Every token keeps the whitespace in front of it, so ToText() gives back the file
//                         exactly. ToCanonicalText() writes the same tokens in the MSTS layout (tab indent, CRLF),
//                         which is what ORE uses for blocks it creates or changes. Layout reference: the route's own
//                         files.
//   2026-12-16 23:30 UTC  ItemText(): the exact text of one block or value (used to tell edited .ws blocks).
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ORE.TrackDb
{
    /// <summary>One item inside a block: a plain value (number, word or quoted string) or a nested block.</summary>
    public abstract class StfItem
    {
        /// <summary>Whitespace (and line breaks) in front of this item in the original file.</summary>
        public string Lead = " ";
    }

    /// <summary>A plain value, kept exactly as written (quotes included).</summary>
    public sealed class StfValue : StfItem
    {
        public string Raw;
        public StfValue(string raw) { Raw = raw; }
        public override string ToString() => Raw;
    }

    /// <summary>A block: Name ( items ).</summary>
    public sealed class StfBlock : StfItem
    {
        public string Name;
        /// <summary>Whitespace between the name and "(".</summary>
        public string OpenLead = " ";
        /// <summary>Whitespace in front of the closing ")".</summary>
        public string CloseLead = " ";
        public readonly List<StfItem> Items = new List<StfItem>();
        /// <summary>False when the file ended before this block's ")" (kept so the file is written back as it was).</summary>
        public bool Closed = true;

        public StfBlock(string name) { Name = name; }

        public IEnumerable<StfBlock> Blocks => Items.OfType<StfBlock>();
        public IEnumerable<StfValue> Values => Items.OfType<StfValue>();
        public StfBlock Block(string name) => Blocks.FirstOrDefault(b => b.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        public IEnumerable<StfBlock> BlocksNamed(string name) => Blocks.Where(b => b.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        public override string ToString() => Name + " (" + Items.Count + " items)";
    }

    /// <summary>A whole MSTS text file: the SIMISA header line and its top-level items.</summary>
    public sealed class StfDocument
    {
        /// <summary>First line, for example "SIMISA@@@@@@@@@@JINX0T0t______".</summary>
        public string Header = "SIMISA@@@@@@@@@@JINX0T0t______";
        public readonly List<StfItem> Items = new List<StfItem>();
        /// <summary>Whitespace after the last item.</summary>
        public string Tail = "";
        /// <summary>Encoding of the file it was read from (UTF-16 LE with BOM for MSTS files).</summary>
        public Encoding Encoding = new UnicodeEncoding(false, true);

        public IEnumerable<StfBlock> Blocks => Items.OfType<StfBlock>();
        public StfBlock Block(string name) => Blocks.FirstOrDefault(b => b.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

        // ---------------------------------------------------------------- reading

        /// <summary>Read file bytes. Throws InvalidOperationException for binary or compressed files.</summary>
        public static StfDocument FromBytes(byte[] bytes)
        {
            Encoding encoding;
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                encoding = new UnicodeEncoding(false, true);
            else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                encoding = new UnicodeEncoding(true, true);
            else if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                encoding = new UTF8Encoding(true);
            else
                encoding = new UTF8Encoding(false);
            var preamble = encoding.GetPreamble().Length;
            if (bytes.Length < preamble || !bytes.Take(preamble).SequenceEqual(encoding.GetPreamble()))
                preamble = 0;
            var text = encoding.GetString(bytes, preamble, bytes.Length - preamble);
            var doc = Parse(text);
            doc.Encoding = encoding;
            return doc;
        }

        /// <summary>Parse file text (without BOM).</summary>
        public static StfDocument Parse(string text)
        {
            if (!text.StartsWith("SIMISA@", StringComparison.Ordinal))
                throw new InvalidOperationException("not a SIMISA text file (header missing)");
            if (text.StartsWith("SIMISA@F", StringComparison.Ordinal) || text.Length > 24 && text[23] == 'b' && text.StartsWith("SIMISA@@@@@@@@@@JINX0", StringComparison.Ordinal))
                throw new InvalidOperationException("compressed or binary file; ORE only reads text files");

            var doc = new StfDocument();
            var lineEnd = text.IndexOfAny(new[] { '\r', '\n' });
            if (lineEnd < 0) lineEnd = text.Length;
            doc.Header = text.Substring(0, lineEnd);

            var tokens = Tokenize(text, lineEnd);
            var pos = 0;
            ParseItems(tokens, ref pos, doc.Items, null, out var tail);
            doc.Tail = tail;
            return doc;
        }

        struct Token
        {
            public string Lead;
            public string Text;   // "(" or ")" or a value
        }

        static List<Token> Tokenize(string text, int start)
        {
            var tokens = new List<Token>();
            var i = start;
            var n = text.Length;
            while (true)
            {
                var leadStart = i;
                while (i < n && char.IsWhiteSpace(text[i])) i++;
                var lead = text.Substring(leadStart, i - leadStart);
                if (i >= n)
                {
                    tokens.Add(new Token { Lead = lead, Text = null });   // end marker carries the tail
                    return tokens;
                }
                var c = text[i];
                if (c == '(' || c == ')')
                {
                    tokens.Add(new Token { Lead = lead, Text = c.ToString() });
                    i++;
                    continue;
                }
                var tokStart = i;
                if (c == '"')
                {
                    i++;
                    while (i < n && text[i] != '"')
                    {
                        if (text[i] == '\\' && i + 1 < n) i++;
                        i++;
                    }
                    if (i < n) i++;   // closing quote
                }
                else
                {
                    while (i < n && !char.IsWhiteSpace(text[i]) && text[i] != '(' && text[i] != ')') i++;
                }
                tokens.Add(new Token { Lead = lead, Text = text.Substring(tokStart, i - tokStart) });
            }
        }

        /// <summary>Read items until ")" (inside a block) or the end of the file.</summary>
        static void ParseItems(List<Token> tokens, ref int pos, List<StfItem> items, StfBlock owner, out string closeLead)
        {
            while (true)
            {
                var t = tokens[pos];
                if (t.Text == null)
                {
                    closeLead = t.Lead;
                    if (owner != null) owner.Closed = false;
                    return;   // leave the end marker for the caller
                }
                if (t.Text == ")")
                {
                    closeLead = t.Lead;
                    pos++;
                    return;
                }
                if (t.Text == "(")
                {
                    // A block with no name: keep it as a block named "".
                    pos++;
                    var anon = new StfBlock("") { Lead = "", OpenLead = t.Lead };
                    ParseItems(tokens, ref pos, anon.Items, anon, out var cl);
                    anon.CloseLead = cl;
                    items.Add(anon);
                    continue;
                }
                var next = tokens[pos + 1];
                if (next.Text == "(")
                {
                    var block = new StfBlock(t.Text) { Lead = t.Lead, OpenLead = next.Lead };
                    pos += 2;
                    ParseItems(tokens, ref pos, block.Items, block, out var cl);
                    block.CloseLead = cl;
                    items.Add(block);
                }
                else
                {
                    items.Add(new StfValue(t.Text) { Lead = t.Lead });
                    pos++;
                }
            }
        }

        // ---------------------------------------------------------------- writing

        /// <summary>The file text exactly as read (plus any edits made to the tree), without BOM.</summary>
        public string ToText()
        {
            var sb = new StringBuilder();
            sb.Append(Header);
            foreach (var item in Items) WriteExact(sb, item);
            sb.Append(Tail);
            return sb.ToString();
        }

        /// <summary>The exact text of one item (with its leading whitespace).</summary>
        public static string ItemText(StfItem item)
        {
            var sb = new StringBuilder();
            WriteExact(sb, item);
            return sb.ToString();
        }

        static void WriteExact(StringBuilder sb, StfItem item)
        {
            sb.Append(item.Lead);
            if (item is StfValue v)
            {
                sb.Append(v.Raw);
                return;
            }
            var b = (StfBlock)item;
            sb.Append(b.Name).Append(b.OpenLead).Append('(');
            foreach (var child in b.Items) WriteExact(sb, child);
            if (b.Closed) sb.Append(b.CloseLead).Append(')');
            else sb.Append(b.CloseLead);
        }

        /// <summary>The same tokens in MSTS layout: header, blank line, tab indent, CRLF, a block's values on its own
        /// line and each nested block on a new line.</summary>
        public string ToCanonicalText()
        {
            var sb = new StringBuilder();
            sb.Append(Header).Append("\r\n\r\n");
            var first = true;
            foreach (var item in Items)
            {
                if (!first) sb.Append("\r\n");
                WriteCanonical(sb, item, 0);
                first = false;
            }
            return sb.ToString();
        }

        static void WriteCanonical(StringBuilder sb, StfItem item, int depth)
        {
            if (item is StfValue v)
            {
                sb.Append(v.Raw);
                return;
            }
            var b = (StfBlock)item;
            sb.Append('\t', depth);
            if (b.Name.Length > 0) sb.Append(b.Name).Append(' ');
            sb.Append('(');
            var hasBlocks = false;
            foreach (var child in b.Items)
            {
                if (child is StfValue cv)
                {
                    if (hasBlocks)
                    {
                        // A value after a nested block: put it on its own line.
                        sb.Append("\r\n").Append('\t', depth + 1).Append(cv.Raw);
                    }
                    else
                        sb.Append(' ').Append(cv.Raw);
                }
                else
                {
                    sb.Append("\r\n");
                    WriteCanonical(sb, child, depth + 1);
                    hasBlocks = true;
                }
            }
            if (hasBlocks) sb.Append("\r\n").Append('\t', depth).Append(')');
            else sb.Append(" )");
        }

        /// <summary>Encode text for writing, with BOM.</summary>
        public byte[] Encode(string text)
        {
            var preamble = Encoding.GetPreamble();
            var body = Encoding.GetBytes(text);
            var result = new byte[preamble.Length + body.Length];
            preamble.CopyTo(result, 0);
            body.CopyTo(result, preamble.Length);
            return result;
        }

        // ---------------------------------------------------------------- comparing

        /// <summary>Flat token list, ignoring layout: block names lower-cased, "(" and ")" as markers. Used to check
        /// that two files hold the same data.</summary>
        public List<string> TokenList()
        {
            var list = new List<string>();
            foreach (var item in Items) AddTokens(list, item);
            return list;
        }

        static void AddTokens(List<string> list, StfItem item)
        {
            if (item is StfValue v)
            {
                list.Add(v.Raw);
                return;
            }
            var b = (StfBlock)item;
            list.Add(b.Name.ToLowerInvariant());
            list.Add("(");
            foreach (var child in b.Items) AddTokens(list, child);
            list.Add(")");
        }

        /// <summary>Null when both documents hold the same tokens, otherwise a description of the first difference.</summary>
        public static string FirstDifference(StfDocument a, StfDocument b)
        {
            var ta = a.TokenList();
            var tb = b.TokenList();
            var n = Math.Min(ta.Count, tb.Count);
            for (var i = 0; i < n; i++)
            {
                if (!string.Equals(ta[i], tb[i], StringComparison.Ordinal))
                    return "token " + i + ": \"" + ta[i] + "\" vs \"" + tb[i] + "\" near: " + string.Join(" ", ta.Skip(Math.Max(0, i - 6)).Take(12));
            }
            if (ta.Count != tb.Count)
                return "token count " + ta.Count + " vs " + tb.Count;
            return null;
        }
    }
}
