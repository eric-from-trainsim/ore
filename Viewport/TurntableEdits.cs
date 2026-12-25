// ORE - Other Route Editor
// File: Viewport/TurntableEdits.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-17 05:26 UTC  Created. Editing the route's openrails\turntables.dat from the Edit window (F2) (user):
//                         a turntable / transfer table is found by WFile + UiD of its track object. Changed values are
//                         patched into the lines of that table's block only (other text kept); a new table is added at
//                         the end and the count on the first line goes up by one; "not a moving table" removes the
//                         block and the count goes down by one. Undo / Redo (file text snapshots), File > Save writes
//                         the file with a <file>.YYYYMMDD-HHMM.bak backup in the same folder, keeping its encoding.
//                         The 3D view picks the change up after File > Reopen (Open Rails reads the file at load).
//   2026-12-17 05:27 UTC  FromShape(): values read from the track object and its shape (user): TrackShapeIndex = the
//                         piece's SectionIdx, Animation = the matrix whose animation node rotates (turntable) or moves
//                         (transfer table) in the .s animations block, X/Y/Z offset = that matrix's translation,
//                         Diameter / Length = length of the first track section of the shape in tsection.dat.
//   2026-12-17 05:35 UTC  Checked on the user's SR_Turntable_w_37m.s: BRIDGE has a tcb_rot plus a linear_pos whose keys
//                         circle the pivot, and its matrix has no translation. The offsets are now the matrix translation
//                         plus the centre of that circle (midway between the first key and the key farthest from it):
//                         X 0, Z 18.4884 as in the user's working entry. YOffset is not in the shape (Open Rails'
//                         turntable does not read it either), so it is left as it is. Size falls back to the circle's
//                         diameter when tsection.dat has none.
//   2026-12-17 05:40 UTC  A new turntable block gets no YOffset line unless it is non-zero (Open Rails' turntable doesn't
//                         read it, user agreed); an existing YOffset line is kept and updated.
//   2026-12-17 05:51 UTC  All(), CountInfo() and FixCount() for the turntable consistency check (TurntableCheck.cs).
//   2026-12-17 06:13 UTC  FIX (user: "Cannot parse the constant number Turntable", tables stopped turning): Open Rails'
//                         STFReader always skips the first line of the file as its SIMISA header, so the table count is
//                         the first number AFTER that line. The count is now read and changed there (it was changed in
//                         the header line, or a count line put in front of the header); a new file starts with the
//                         SIMISA@@@@@@@@@@JINX0t1t______ header. HeaderProblem() / FixHeader() repair files written
//                         by the earlier build (count line in front of the header, or no header line).
//   2026-12-17 06:31 UTC  Switch animations are no longer taken for moving tables (user): a part must turn at least
//                         30 degrees (turntable) or travel at least 1 m (transfer table) between animation keys.
//   2026-12-20 16:53 UTC  User rule: names, keys and file names compare case-insensitively (no case-sensitive lookups).
//   2026-12-23 11:31 UTC  T1: asks RouteAccess first (read-only route).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using ORE.TrackDb;

namespace Orts.Viewer3D
{
    public static class TurntableEdits
    {
        public const string TurntableKind = "Turntable";
        public const string TransferKind = "Transfertable";

        /// <summary>One table's values as the Edit window shows them.</summary>
        public sealed class TableValues
        {
            public string Kind = TurntableKind;
            public string Animation = "";
            /// <summary>Diameter (turntable) or Length (transfer table), metres.</summary>
            public float Size;
            public float XOffset, YOffset, ZOffset;
            public int TrackShapeIndex;
            /// <summary>Turntable MaxAngle in degrees, null = not in the file.</summary>
            public float? MaxAngle;
            /// <summary>Transfer table VerticalTransfer.</summary>
            public bool VerticalTransfer;
        }

        static readonly object Lock = new object();
        public static volatile int Version;

        static bool Loaded;
        static string LoadedPath;
        static string SavedText;   // null = file did not exist
        static string CurrentText; // null = no file
        static Encoding FileEncoding = new UnicodeEncoding(false, true);
        static bool FileBom = true;

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static string PathFor(string routePath) => Path.Combine(routePath, "openrails", "turntables.dat");

        static string RoutePath => Program.Simulator?.RoutePath;

        static void EnsureLoaded()
        {
            var path = RoutePath == null ? null : PathFor(RoutePath);
            if (Loaded && string.Equals(path, LoadedPath, StringComparison.OrdinalIgnoreCase))
                return;
            Loaded = true;
            LoadedPath = path;
            SavedText = CurrentText = null;
            if (path == null || !File.Exists(path))
                return;
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            {
                FileEncoding = new UnicodeEncoding(false, true); FileBom = true;
                SavedText = Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            }
            else if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                FileEncoding = new UTF8Encoding(true); FileBom = true;
                SavedText = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            }
            else if (bytes.Length >= 2 && bytes[1] == 0)
            {
                FileEncoding = new UnicodeEncoding(false, false); FileBom = false;
                SavedText = Encoding.Unicode.GetString(bytes);
            }
            else
            {
                FileEncoding = new UTF8Encoding(false); FileBom = false;
                SavedText = Encoding.UTF8.GetString(bytes);
            }
            CurrentText = SavedText;
        }

        /// <summary>1 when turntables.dat has unsaved changes.</summary>
        public static int EditedCount
        {
            get { lock (Lock) return Loaded && CurrentText != SavedText ? 1 : 0; }
        }

        #region Reading

        /// <summary>Start and end (inclusive) of each top-level Turntable ( ... ) / Transfertable ( ... ) block.</summary>
        public static List<(int Start, int End)> BlockRanges(string text)
        {
            var blocks = new List<(int, int)>();
            if (string.IsNullOrEmpty(text))
                return blocks;
            var start = new Regex(@"\G\s*(turntable|transfertable)\s*\(", RegexOptions.IgnoreCase);
            var depth = 0;
            var inQuote = false;
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (inQuote) { if (c == '"') inQuote = false; continue; }
                if (c == '"') { inQuote = true; continue; }
                if (c == '(') { depth++; continue; }
                if (c == ')') { if (depth > 0) depth--; continue; }
                if (depth != 0 || !char.IsLetter(c) || (i > 0 && char.IsLetterOrDigit(text[i - 1])))
                    continue;
                var match = start.Match(text, i);
                if (!match.Success)
                    continue;
                var level = 0;
                var quote = false;
                var end = -1;
                for (var j = match.Index + match.Length - 1; j < text.Length; j++)
                {
                    var d = text[j];
                    if (quote) { if (d == '"') quote = false; continue; }
                    if (d == '"') quote = true;
                    else if (d == '(') level++;
                    else if (d == ')' && --level == 0) { end = j; break; }
                }
                if (end < 0)
                    break;
                blocks.Add((i, end));
                i = end;
            }
            return blocks;
        }

        /// <summary>The table blocks of a turntables.dat text, for loading one at a time.</summary>
        public static List<string> Blocks(string text) => BlockRanges(text).Select(r => text.Substring(r.Start, r.End - r.Start + 1)).ToList();

        static Regex TokenRegex(string name) =>
            new Regex(@"(?<![A-Za-z0-9_])(?<name>" + name + @")\s*\(\s*(?:""(?<value>[^""]*)""|(?<value>[^)""]*?))\s*\)", RegexOptions.IgnoreCase);

        public static string Token(string block, string name)
        {
            var m = TokenRegex(name).Match(block);
            return m.Success ? m.Groups["value"].Value.Trim() : null;
        }

        static string KindOf(string block) => block.TrimStart().StartsWith("transfertable", StringComparison.OrdinalIgnoreCase) ? TransferKind : TurntableKind;

        static float ParseFloat(string text) => float.TryParse(text, NumberStyles.Float, Inv, out var v) ? v : 0f;

        static int? FindBlock(string text, string worldFileName, int uid, out (int Start, int End) range)
        {
            range = (0, 0);
            var ranges = BlockRanges(text);
            for (var i = 0; i < ranges.Count; i++)
            {
                var block = text.Substring(ranges[i].Start, ranges[i].End - ranges[i].Start + 1);
                if (string.Equals(Token(block, "WFile"), worldFileName, StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(Token(block, "UiD"), NumberStyles.Integer, Inv, out var id) && id == uid)
                {
                    range = ranges[i];
                    return i;
                }
            }
            return null;
        }

        /// <summary>Every table in turntables.dat (as edited): its WFile, UiD and values.</summary>
        public static List<(string WFile, int UiD, TableValues Values)> All()
        {
            var list = new List<(string, int, TableValues)>();
            List<(string, int)> keys;
            lock (Lock)
            {
                EnsureLoaded();
                if (CurrentText == null)
                    return list;
                keys = Blocks(CurrentText).Select(b => (Token(b, "WFile") ?? "", int.TryParse(Token(b, "UiD"), NumberStyles.Integer, Inv, out var id) ? id : -1)).ToList();
            }
            foreach (var (file, uid) in keys)
            {
                var values = Find(file, uid);
                if (values != null)
                    list.Add((file, uid, values));
            }
            return list;
        }

        public const string DefaultHeader = "SIMISA@@@@@@@@@@JINX0t1t______";

        /// <summary>Where the text after the header line starts (Open Rails skips the whole first line).</summary>
        static int AfterHeader(string text)
        {
            var end = text.IndexOf('\n');
            return end < 0 ? text.Length : end + 1;
        }

        /// <summary>The table count: the first number after the header line.</summary>
        static Match CountMatch(string text)
        {
            var start = AfterHeader(text);
            var m = new Regex(@"\G(\s*)(\d+)").Match(text, start);
            return m;
        }

        /// <summary>The count after the header line (null when there is none) and the number of table blocks.</summary>
        public static (int? Count, int Blocks, bool FileExists) CountInfo()
        {
            lock (Lock)
            {
                EnsureLoaded();
                if (CurrentText == null)
                    return (null, 0, false);
                var m = CountMatch(CurrentText);
                return (m.Success ? int.Parse(m.Groups[2].Value, Inv) : (int?)null, BlockRanges(CurrentText).Count, true);
            }
        }

        /// <summary>Null when the first line is a SIMISA header, else what is wrong with it.</summary>
        public static string HeaderProblem()
        {
            lock (Lock)
            {
                EnsureLoaded();
                if (CurrentText == null)
                    return null;
                var first = CurrentText.Substring(0, AfterHeader(CurrentText)).Trim();
                if (first.StartsWith("SIMISA", StringComparison.OrdinalIgnoreCase))
                    return null;
                return first.Length == 0 ? null : "the first line is \"" + (first.Length > 30 ? first.Substring(0, 30) + "..." : first) + "\", but Open Rails skips the first line as the SIMISA header";
            }
        }

        /// <summary>Repair the header: drop a count line put in front of the SIMISA line, or add a SIMISA line (undoable).</summary>
        public static bool FixHeader()
        {
            string before, after;
            lock (Lock)
            {
                EnsureLoaded();
                if (CurrentText == null)
                    return false;
                var nl = NewLineOf(CurrentText);
                var headerEnd = AfterHeader(CurrentText);
                var first = CurrentText.Substring(0, headerEnd).Trim();
                if (first.StartsWith("SIMISA", StringComparison.OrdinalIgnoreCase) || first.Length == 0)
                    return false;
                var rest = CurrentText.Substring(headerEnd);
                string text;
                if (Regex.IsMatch(first, @"^\d+$") && rest.TrimStart().StartsWith("SIMISA", StringComparison.OrdinalIgnoreCase))
                    text = rest.TrimStart();                       // "1" line in front of the header: drop it
                else
                    text = DefaultHeader + nl + nl + CurrentText;  // no header: add one
                var count = BlockRanges(text).Count;
                var m = CountMatch(text);
                text = m.Success
                    ? text.Substring(0, m.Groups[2].Index) + count.ToString(Inv) + text.Substring(m.Groups[2].Index + m.Groups[2].Length)
                    : text.Substring(0, AfterHeader(text)) + nl + count.ToString(Inv) + nl + text.Substring(AfterHeader(text));
                before = CurrentText;
                CurrentText = after = text;
            }
            Version++;
            EditHistory.Done(new TableFileAction(before, after, "fix turntables.dat header"));
            return true;
        }

        /// <summary>Set the first-line count to the number of table blocks (an undoable step).</summary>
        public static bool FixCount()
        {
            string before, after;
            lock (Lock)
            {
                EnsureLoaded();
                if (CurrentText == null)
                    return false;
                var blocks = BlockRanges(CurrentText).Count;
                var m = CountMatch(CurrentText);
                var headerEnd = AfterHeader(CurrentText);
                var text = m.Success
                    ? CurrentText.Substring(0, m.Groups[2].Index) + blocks.ToString(Inv) + CurrentText.Substring(m.Groups[2].Index + m.Groups[2].Length)
                    : CurrentText.Substring(0, headerEnd) + NewLineOf(CurrentText) + blocks.ToString(Inv) + NewLineOf(CurrentText) + CurrentText.Substring(headerEnd);
                if (text == CurrentText)
                    return false;
                before = CurrentText;
                CurrentText = after = text;
            }
            Version++;
            EditHistory.Done(new TableFileAction(before, after, "fix turntables.dat count"));
            return true;
        }

        /// <summary>The table for a track object, or null when turntables.dat has none for it.</summary>
        public static TableValues Find(string worldFileName, int uid)
        {
            lock (Lock)
            {
                EnsureLoaded();
                if (CurrentText == null || FindBlock(CurrentText, worldFileName, uid, out var range) == null)
                    return null;
                var block = CurrentText.Substring(range.Start, range.End - range.Start + 1);
                var values = new TableValues
                {
                    Kind = KindOf(block),
                    Animation = Token(block, "Animation") ?? "",
                    XOffset = ParseFloat(Token(block, "XOffset")),
                    YOffset = ParseFloat(Token(block, "YOffset")),
                    ZOffset = ParseFloat(Token(block, "ZOffset")),
                    TrackShapeIndex = int.TryParse(Token(block, "TrackShapeIndex"), NumberStyles.Integer, Inv, out var shape) ? shape : 0,
                };
                if (values.Kind == TurntableKind)
                {
                    values.Size = ParseFloat(Token(block, "Diameter"));
                    var max = Token(block, "MaxAngle");
                    values.MaxAngle = max != null ? ParseFloat(max) : (float?)null;
                }
                else
                {
                    values.Size = ParseFloat(Token(block, "Length"));
                    var vertical = Token(block, "VerticalTransfer");
                    values.VerticalTransfer = vertical != null && (vertical.Equals("true", StringComparison.OrdinalIgnoreCase) || vertical == "1");
                }
                return values;
            }
        }

        #endregion

        /// <summary>
        /// Table values taken from a track piece's shape (.s) and tsection.dat: the animated matrix (rotating = turntable,
        /// moving = transfer table), its translation as the offsets, and the shape's first section length as the size.
        /// Returns null (with a note) when the shape has no rotating or moving part.
        /// </summary>
        public static TableValues FromShape(string shapePath, uint trackShapeIndex, out string note)
        {
            note = null;
            var values = new TableValues { TrackShapeIndex = (int)trackShapeIndex };
            try
            {
                var tsection = Program.Simulator?.TSectionDat;
                var trackShape = tsection?.TrackShapes?.Get(trackShapeIndex);
                var firstSection = trackShape?.SectionIdxs?.FirstOrDefault()?.TrackSections?.FirstOrDefault();
                if (firstSection != null)
                {
                    var section = tsection.TrackSections.Get(firstSection.Value);
                    if (section?.SectionSize != null)
                        values.Size = section.SectionSize.Length;
                }
            }
            catch (Exception)
            {
                // No size then; the user types it.
            }

            if (string.IsNullOrEmpty(shapePath) || !File.Exists(shapePath))
            {
                note = "shape file not found";
                return null;
            }
            Orts.Formats.Msts.shape shape;
            try
            {
                shape = new Orts.Formats.Msts.ShapeFile(shapePath, true).shape;
            }
            catch (Exception error)
            {
                note = "shape could not be read: " + error.Message;
                return null;
            }
            var animation = shape?.animations?.FirstOrDefault();
            if (animation?.anim_nodes == null || shape.matrices == null)
            {
                note = "the shape has no animation";
                return null;
            }
            string rotating = null, moving = null;
            Orts.Formats.Msts.linear_pos rotatingPath = null;
            foreach (var node in animation.anim_nodes)
            {
                if (node?.controllers == null)
                    continue;
                foreach (var controller in node.controllers)
                {
                    if (controller is Orts.Formats.Msts.tcb_rot rot && rot.Count > 1 && rotating == null && Rotates(rot))
                    {
                        rotating = node.Name;
                        // A pivot away from the matrix origin shows as a linear_pos circling it on the same node.
                        rotatingPath = node.controllers.OfType<Orts.Formats.Msts.linear_pos>().FirstOrDefault(p => p.Count > 1);
                    }
                    else if (controller is Orts.Formats.Msts.linear_pos pos && pos.Count > 1 && moving == null && Moves(pos))
                        moving = node.Name;
                }
            }
            var name = rotating ?? moving;
            if (name == null)
            {
                note = "no rotating or moving part in the shape's animation";
                return null;
            }
            values.Kind = rotating != null ? TurntableKind : TransferKind;
            values.Animation = name;
            var matrix = shape.matrices.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));
            float ox = matrix?.DX ?? 0, oy = matrix?.DY ?? 0, oz = matrix?.DZ ?? 0;
            if (rotating != null && rotatingPath != null)
            {
                // Centre of the circle the part's origin travels: midway between the first key and the farthest one.
                var keys = rotatingPath.OfType<Orts.Formats.Msts.linear_key>().ToList();
                if (keys.Count > 1)
                {
                    var first = keys[0];
                    var far = keys.OrderByDescending(k => (k.X - first.X) * (k.X - first.X) + (k.Y - first.Y) * (k.Y - first.Y) + (k.Z - first.Z) * (k.Z - first.Z)).First();
                    var cx = (first.X + far.X) / 2;
                    var cy = (first.Y + far.Y) / 2;
                    var cz = (first.Z + far.Z) / 2;
                    ox += cx; oy += cy; oz += cz;
                    if (values.Size <= 0)
                    {
                        var d = (float)Math.Sqrt((far.X - first.X) * (far.X - first.X) + (far.Z - first.Z) * (far.Z - first.Z));
                        values.Size = (float)Math.Round(d, 2);
                    }
                }
            }
            values.XOffset = (float)Math.Round(ox, 4);
            values.YOffset = (float)Math.Round(oy, 4);
            values.ZOffset = (float)Math.Round(oz, 4);
            return values;
        }

        const double MinTableTurnDeg = 30;
        const double MinTableTravelM = 1;

        static bool Rotates(Orts.Formats.Msts.tcb_rot rot)
        {
            float? x = null, y = null, z = null, w = null;
            foreach (var key in rot)
            {
                float kx, ky, kz, kw;
                if (key is Orts.Formats.Msts.slerp_rot s) { kx = s.X; ky = s.Y; kz = s.Z; kw = s.W; }
                else if (key is Orts.Formats.Msts.tcb_key t) { kx = t.X; ky = t.Y; kz = t.Z; kw = t.W; }
                else continue;
                if (x == null) { x = kx; y = ky; z = kz; w = kw; continue; }
                // Angle between the two orientations: a turntable turns far (180 deg between keys in MSTS shapes),
                // switch blades only a degree or two.
                var dot = Math.Abs(kx * x.Value + ky * y.Value + kz * z.Value + kw * w.Value);
                var angle = 2 * Math.Acos(Math.Min(1.0, dot)) * 180 / Math.PI;
                if (angle >= MinTableTurnDeg)
                    return true;
            }
            return false;
        }

        static bool Moves(Orts.Formats.Msts.linear_pos pos)
        {
            Orts.Formats.Msts.linear_key first = null;
            foreach (var key in pos.OfType<Orts.Formats.Msts.linear_key>())
            {
                if (first == null) { first = key; continue; }
                // A transfer table travels metres, switch blades centimetres.
                var dx = key.X - first.X; var dy = key.Y - first.Y; var dz = key.Z - first.Z;
                if (Math.Sqrt(dx * dx + dy * dy + dz * dz) >= MinTableTravelM)
                    return true;
            }
            return false;
        }

        #region Changing

        static string Number(float value) => value.ToString("0.#####", Inv);

        static string NewLineOf(string text) => text != null && text.Contains("\r\n") ? "\r\n" : text != null && text.Contains("\n") ? "\n" : "\r\n";

        /// <summary>A whole new block, in the layout of the Open Rails manual's example.</summary>
        static string NewBlock(string worldFileName, int uid, TableValues v, string nl)
        {
            var b = new StringBuilder();
            b.Append(v.Kind).Append('(').Append(nl);
            b.Append("\tWFile ( \"").Append(worldFileName).Append("\" )").Append(nl);
            b.Append("\tUiD ( ").Append(uid.ToString(Inv)).Append(" )").Append(nl);
            b.Append("\tXOffset ( ").Append(Number(v.XOffset)).Append(" )").Append(nl);
            if (v.Kind == TransferKind || v.YOffset != 0) // Open Rails' turntable does not read YOffset
                b.Append("\tYOffset ( ").Append(Number(v.YOffset)).Append(" )").Append(nl);
            b.Append("\tZOffset ( ").Append(Number(v.ZOffset)).Append(" )").Append(nl);
            b.Append("\tTrackShapeIndex ( ").Append(v.TrackShapeIndex.ToString(Inv)).Append(" )").Append(nl);
            if (v.Kind == TransferKind && v.VerticalTransfer)
                b.Append("\tVerticalTransfer ( true )").Append(nl);
            b.Append("\tAnimation ( \"").Append(v.Animation).Append("\" )").Append(nl);
            b.Append(v.Kind == TurntableKind ? "\tDiameter ( " : "\tLength ( ").Append(Number(v.Size)).Append(" )").Append(nl);
            if (v.Kind == TurntableKind && v.MaxAngle.HasValue)
                b.Append("\tMaxAngle ( ").Append(Number(v.MaxAngle.Value)).Append(" )").Append(nl);
            b.Append(')');
            return b.ToString();
        }

        /// <summary>Change one token's value in a block, or add it as a new line before the block's closing bracket.</summary>
        static string SetToken(string block, string name, string value, bool quoted, string nl)
        {
            var text = quoted ? "\"" + value + "\"" : value;
            var m = TokenRegex(name).Match(block);
            if (m.Success)
            {
                var old = Token(block, name);
                if (old == value)
                    return block; // unchanged: keep the original spelling and spacing
                return block.Substring(0, m.Index) + m.Groups["name"].Value + " ( " + text + " )" + block.Substring(m.Index + m.Length);
            }
            // Indent of the WFile line, else a tab.
            var indent = "\t";
            var w = TokenRegex("WFile").Match(block);
            if (w.Success)
            {
                var lineStart = block.LastIndexOf('\n', w.Index) + 1;
                indent = block.Substring(lineStart, w.Index - lineStart);
                if (indent.Trim().Length > 0)
                    indent = "\t";
            }
            var close = block.LastIndexOf(')');
            var before = block.Substring(0, close).TrimEnd(' ', '\t');
            if (!before.EndsWith("\n"))
                before += nl;
            return before + indent + name + " ( " + text + " )" + nl + block.Substring(close);
        }

        static string RemoveToken(string block, string name)
        {
            var m = TokenRegex(name).Match(block);
            if (!m.Success)
                return block;
            // Remove the whole line when the token is alone on it.
            var lineStart = block.LastIndexOf('\n', Math.Max(0, m.Index - 1)) + 1;
            var lineEnd = block.IndexOf('\n', m.Index + m.Length);
            var head = block.Substring(lineStart, m.Index - lineStart);
            var tail = lineEnd < 0 ? block.Substring(m.Index + m.Length) : block.Substring(m.Index + m.Length, lineEnd - m.Index - m.Length);
            if (head.Trim().Length == 0 && tail.Trim().Length == 0 && lineEnd >= 0)
                return block.Substring(0, lineStart) + block.Substring(lineEnd + 1);
            return block.Substring(0, m.Index) + block.Substring(m.Index + m.Length);
        }

        static string PatchBlock(string block, TableValues v, string nl)
        {
            block = SetToken(block, "XOffset", Number(v.XOffset), false, nl);
            if (v.Kind == TransferKind || v.YOffset != 0 || Token(block, "YOffset") != null)
                block = SetToken(block, "YOffset", Number(v.YOffset), false, nl);
            block = SetToken(block, "ZOffset", Number(v.ZOffset), false, nl);
            block = SetToken(block, "TrackShapeIndex", v.TrackShapeIndex.ToString(Inv), false, nl);
            block = SetToken(block, "Animation", v.Animation, true, nl);
            if (v.Kind == TurntableKind)
            {
                block = SetToken(block, "Diameter", Number(v.Size), false, nl);
                block = v.MaxAngle.HasValue ? SetToken(block, "MaxAngle", Number(v.MaxAngle.Value), false, nl) : RemoveToken(block, "MaxAngle");
            }
            else
            {
                block = SetToken(block, "Length", Number(v.Size), false, nl);
                block = v.VerticalTransfer ? SetToken(block, "VerticalTransfer", "true", false, nl) : RemoveToken(block, "VerticalTransfer");
            }
            return block;
        }

        /// <summary>Add (or subtract) from the count after the header line.</summary>
        static string ChangeCount(string text, int delta)
        {
            var m = CountMatch(text);
            if (!m.Success)
            {
                var headerEnd = AfterHeader(text);
                return delta > 0 ? text.Substring(0, headerEnd) + NewLineOf(text) + delta.ToString(Inv) + NewLineOf(text) + text.Substring(headerEnd) : text;
            }
            var count = Math.Max(0, int.Parse(m.Groups[2].Value, Inv) + delta);
            return text.Substring(0, m.Groups[2].Index) + count.ToString(Inv) + text.Substring(m.Groups[2].Index + m.Groups[2].Length);
        }

        /// <summary>
        /// Set the table of a track object: values = null removes it. Returns an error text, or null when done
        /// (an undoable step is added to the Edit history; nothing is written until File > Save).
        /// </summary>
        public static string Set(string worldFileName, int uid, TableValues values, string description)
        {
            string before, after;
            lock (Lock)
            {
                EnsureLoaded();
                if (LoadedPath == null)
                    return "no route loaded";
                before = CurrentText;
                var text = CurrentText ?? "";
                var nl = NewLineOf(CurrentText);
                (int Start, int End) range = (0, 0);
                var index = text.Length == 0 ? null : FindBlock(text, worldFileName, uid, out range);
                if (index == null)
                {
                    if (values == null)
                        return null; // nothing to remove
                    var block = NewBlock(worldFileName, uid, values, nl);
                    if (text.Trim().Length == 0)
                        text = DefaultHeader + nl + nl + "1" + nl + nl + block + nl;
                    else
                    {
                        text = ChangeCount(text, +1).TrimEnd() + nl + nl + block + nl;
                    }
                }
                else
                {
                    var block = text.Substring(range.Start, range.End - range.Start + 1);
                    if (values == null)
                    {
                        // Remove the block and the blank line(s) before it.
                        var start = range.Start;
                        while (start > 0 && char.IsWhiteSpace(text[start - 1]))
                            start--;
                        text = ChangeCount(text.Substring(0, start) + text.Substring(range.End + 1), -1);
                        if (!text.EndsWith("\n"))
                            text += nl;
                    }
                    else if (KindOf(block) != values.Kind)
                        text = text.Substring(0, range.Start) + NewBlock(worldFileName, uid, values, nl) + text.Substring(range.End + 1);
                    else
                        text = text.Substring(0, range.Start) + PatchBlock(block, values, nl) + text.Substring(range.End + 1);
                }
                if (text == CurrentText)
                    return null;
                CurrentText = text;
                after = text;
            }
            Version++;
            EditHistory.Done(new TableFileAction(before, after, description));
            return null;
        }

        /// <summary>Back to the file as saved (an undoable step). False when there was nothing to revert.</summary>
        public static bool RevertAll()
        {
            string before, after;
            lock (Lock)
            {
                EnsureLoaded();
                if (CurrentText == SavedText)
                    return false;
                before = CurrentText;
                after = SavedText;
                CurrentText = SavedText;
            }
            Version++;
            EditHistory.Done(new TableFileAction(before, after, "revert turntables.dat"));
            return true;
        }

        sealed class TableFileAction : IEditAction
        {
            readonly string Before, After;
            public string Description { get; }
            public TableFileAction(string before, string after, string description) { Before = before; After = after; Description = description; }
            public void Undo() => Restore(Before);
            public void Redo() => Restore(After);
            static void Restore(string text)
            {
                lock (Lock)
                    CurrentText = text;
                Version++;
            }
        }

        #endregion

        #region Saving

        /// <summary>Write turntables.dat when changed. Returns the backup path (or null), and problem text (or null).</summary>
        public static (bool Saved, string Backup, string Problem) Save()
        {
            lock (Lock)
            {
                if (!Loaded || CurrentText == SavedText || LoadedPath == null)
                    return (false, null, null);
                try
                {
                    ORE.Formats.RouteAccess.Demand(LoadedPath);
                    string backup = null;
                    if (File.Exists(LoadedPath))
                        backup = TrackDatabaseFiles.Backup(LoadedPath, DateTime.Now.ToString("yyyyMMdd-HHmm", Inv));
                    else
                        Directory.CreateDirectory(Path.GetDirectoryName(LoadedPath));
                    var body = FileEncoding.GetBytes(CurrentText ?? "");
                    var preamble = FileBom ? FileEncoding.GetPreamble() : new byte[0];
                    var temp = LoadedPath + ".ore-tmp";
                    File.WriteAllBytes(temp, preamble.Concat(body).ToArray());
                    if (File.Exists(LoadedPath))
                        File.Replace(temp, LoadedPath, null);
                    else
                        File.Move(temp, LoadedPath);
                    SavedText = CurrentText;
                    Version++;
                    return (true, backup, null);
                }
                catch (Exception error)
                {
                    return (false, null, "turntables.dat: " + error.Message);
                }
            }
        }

        #endregion
    }
}
