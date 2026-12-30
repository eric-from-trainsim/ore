// ORE - Other Route Editor
// File: Viewport/WorldFileWriter.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-16 01:24 UTC  Created. Saves unsaved object edits (WorldEdits) into the route's .w files. Only the edited
//                         objects' FileName, StaticFlags, Position and QDirection/Matrix3x3 lines are rewritten, and
//                         only when their value changed; every other byte of the file stays as it was (same encoding,
//                         header and layout). Compressed or binary .w files are refused. Before a file is first
//                         written in a save, the original is copied beside it as "<name>.YYYYMMDD-HHMM.bak" (local
//                         time of the save); the route's .tdb and .rdb are backed up the same way on every save.
//   2026-12-16 01:38 UTC  Deleted objects: their whole block (and its line) is removed from the .w file.
//   2026-12-16 21:18 UTC  Car spawners: CarFrequency, CarAvSpeed and ORTSListName lines are rewritten when changed (ORTSListName
//                         added after CarAvSpeed when new, removed when cleared).
//   2026-12-17 00:07 UTC  Forests: TreeTexture, ScaleRange, Area, Population and TreeSize lines are rewritten when
//                         changed, or added after the previous one (in that order) when missing.
//   2026-12-17 00:29 UTC  Pasted objects (WorldEdits.AddedIn) are inserted before the closing bracket of Tr_Worldfile:
//                         the block they were copied from, with the new UiD and the pasted position / rotation /
//                         values patched in. Pasted objects deleted again before saving are left out.
//                         ObjectBlockText(): the exact text of one object's block (for Edit > Copy); MaxUid().
//   2026-12-17 20:44 UTC  JNodePosn of a moved switch piece rewritten with the new position (tile kept), as MSTS keeps it
//                         equal to the piece's Position (user).
//   2026-12-19 22:45 UTC  P4: signals' SignalSubObj and SignalUnits lines rewritten when their heads were turned on / off.
//   2026-12-22 18:17 UTC  Gantries(): the gantries of a .w file with their auto-placement references.
//   2026-12-22 19:58 UTC  WorldFields: other edited fields are written; FieldValues reads an object's fields as text.
//   2026-12-23 11:16 UTC  User: backups go through BackupStore (Settings > Cleanup > Backup folder).
//   2026-12-23 11:32 UTC  T8 (user): a saved .w is cleaned up (WorldFileCleaner). New objects go before the first Tr_Watermark, so they get
//                         detail level 0 instead of the last level of the file. T1: asks RouteAccess first.
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-26 23:04 UTC  User: Terrain and Shadow set in F2 were lost at the save when the object had no StaticFlags line: it is added now.
//                         Collision of a static object (Static / CollideObject). A block added before a changed one no longer breaks it.
//   2026-12-27 14:16 UTC  The blocks of deleted objects are kept for undo after the save.
//   2026-12-27 18:19 UTC  User: packed and binary .w files are read as text (WorldBinary) and saved as text; they were refused, and their highest UiD was read as 0.
//   2026-12-27 21:01 UTC  TryDecode is used by TileShiftScan too.
//   2026-12-30 21:08 UTC  User: an object whose detail level changed goes under a Tr_Watermark of that level, a copy under the level of its source.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Orts.Viewer3D
{
    public static class WorldFileWriter
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>Result of one save.</summary>
        public class SaveResult
        {
            public int FilesSaved;
            public int ObjectsSaved;
            public readonly List<string> Backups = new List<string>();
            public readonly List<string> Problems = new List<string>();
            /// <summary>What WorldFileCleaner did, by file.</summary>
            public readonly List<string> Cleaned = new List<string>();
            public bool Ok => Problems.Count == 0;
        }

        /// <summary>Write every unsaved edit to its .w file. Tiles saved without problems are cleared from WorldEdits.</summary>
        public static SaveResult SaveAll(string routePath)
        {
            var result = new SaveResult();
            var edits = WorldEdits.Snapshot();
            if (edits.Count == 0)
                return result;
            ORE.Formats.RouteAccess.Demand(Path.Combine(routePath, "WORLD", "w.w"));
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmm", Inv);

            // The route's track and road databases are backed up on every save.
            foreach (var pattern in new[] { "*.tdb", "*.rdb" })
            {
                try
                {
                    foreach (var file in Directory.GetFiles(routePath, pattern))
                        Backup(file, stamp, result);
                }
                catch (Exception error)
                {
                    result.Problems.Add("Backup of " + pattern + " failed: " + error.Message);
                }
            }

            foreach (var tile in edits)
            {
                var (tileX, tileZ) = tile.Key;
                var fileName = string.Format(Inv, "w{0:+000000;-000000}{1:+000000;-000000}.w", tileX, tileZ);
                var path = Path.Combine(routePath, "WORLD", fileName);
                try
                {
                    var saved = SaveTile(path, tile.Value, stamp, result);
                    if (saved >= 0)
                    {
                        WorldEdits.ClearTile(tileX, tileZ, tile.Value);
                        result.FilesSaved++;
                        result.ObjectsSaved += saved;
                    }
                }
                catch (Exception error)
                {
                    result.Problems.Add(fileName + ": " + error.Message);
                }
            }
            return result;
        }

        static void Backup(string path, string stamp, SaveResult result)
        {
            // Several saves in the same minute keep the first (oldest) copy.
            var (backup, made) = ORE.Formats.BackupStore.Copy(path, ORE.Formats.RouteFileRules.BackupName(path, stamp));
            if (made) result.Backups.Add(backup);
        }

        /// <summary>Patch one .w file; returns the number of objects written, or -1 when the file was not written.</summary>
        static int SaveTile(string path, Dictionary<uint, WorldObjectEdit> edits, string stamp, SaveResult result)
        {
            var name = Path.GetFileName(path);
            if (!File.Exists(path))
            {
                result.Problems.Add(name + ": file not found");
                return -1;
            }
            var bytes = File.ReadAllBytes(path);
            if (!TryDecode(bytes, out var text, out var encoding, out var why))
            {
                result.Problems.Add(name + ": " + why);
                return -1;
            }

            var top = Children(text, 0, text.Length);
            var world = top.FirstOrDefault(b => b.Name.Equals("Tr_Worldfile", StringComparison.OrdinalIgnoreCase));
            if (world == null)
            {
                result.Problems.Add(name + ": no Tr_Worldfile block");
                return -1;
            }
            var tileX = 0;
            var tileZ = 0;
            ParseTileName(name, ref tileX, ref tileZ);
            var added = WorldEdits.AddedIn(tileX, tileZ);

            // Find each edited object by its UiD, and collect the replacements.
            var replacements = new List<(int Start, int End, string Text)>();
            var written = 0;
            var found = new HashSet<uint>();
            var gone = new HashSet<uint>();
            var takenOut = new List<(uint Uid, string Block)>();
            var level = 0;
            string Mark(int value) => "Tr_Watermark ( " + Math.Min(value, WorldFileCleaner.TopLevel).ToString(Inv) + " )";
            foreach (var obj in Children(text, world.Open + 1, world.Close))
            {
                if (obj.Name.Equals("Tr_Watermark", StringComparison.OrdinalIgnoreCase)) int.TryParse(Values(text, obj).FirstOrDefault(), NumberStyles.Integer, Inv, out level);
                var fields = Children(text, obj.Open + 1, obj.Close);
                var uidBlock = fields.FirstOrDefault(f => f.Name.Equals("UiD", StringComparison.OrdinalIgnoreCase));
                if (uidBlock == null || !uint.TryParse(Values(text, uidBlock).FirstOrDefault(), NumberStyles.Integer, Inv, out var uid))
                    continue;
                if (!edits.TryGetValue(uid, out var edit))
                    continue;
                // Another object has taken over this number (it is written below as a new block): the old block goes.
                var replaced = added.TryGetValue(uid, out var successor) && successor.Replaces;
                if (!(replaced ? gone : found).Add(uid))
                    continue;
                if (edit.Deleted || replaced)
                {
                    if (!replaced) takenOut.Add((uid, text.Substring(obj.Start, obj.Close + 1 - obj.Start)));
                    // Remove the block with the indentation before it and the line break after it.
                    var start = obj.Start;
                    while (start > 0 && (text[start - 1] == ' ' || text[start - 1] == '\t'))
                        start--;
                    var end = obj.Close + 1;
                    while (end < text.Length && (text[end] == ' ' || text[end] == '\t'))
                        end++;
                    if (end < text.Length && text[end] == '\r')
                        end++;
                    if (end < text.Length && text[end] == '\n')
                        end++;
                    replacements.Add((start, end, ""));
                    written++;
                }
                else
                {
                    var changed = PatchObject(text, obj, fields, edit, replacements);
                    if (edit.DetailLevel != level)
                    {
                        // Its own level, then back to the level of the objects after it (WorldFileCleaner groups them).
                        replacements.Add((obj.Start, obj.Start, Mark(edit.DetailLevel) + NewLineAndIndent(text, obj.Start)));
                        replacements.Add((obj.Close + 1, obj.Close + 1, NewLineAndIndent(text, obj.Start) + Mark(level)));
                        changed = true;
                    }
                    if (changed) written++;
                }
            }
            // Pasted objects: new blocks before the closing bracket of Tr_Worldfile.
            var newBlocks = new StringBuilder();
            var lineBreak = text.Contains("\r\n") ? "\r\n" : "\n";
            foreach (var entry in added.OrderBy(a => a.Key))
            {
                if (found.Contains(entry.Key) || !edits.TryGetValue(entry.Key, out var edit))
                    continue;
                found.Add(entry.Key);
                if (edit.Deleted)
                    continue;
                var block = NewObjectBlock(entry.Value.BlockText, entry.Key, edit);
                if (block == null)
                {
                    result.Problems.Add(string.Format(Inv, "{0}: pasted object UiD {1} could not be written", name, entry.Key));
                    found.Remove(entry.Key);
                    continue;
                }
                if (edit.DetailLevel != 0) newBlocks.Append('\t').Append(Mark(edit.DetailLevel)).Append(lineBreak);
                newBlocks.Append('\t').Append(block).Append(lineBreak);
                if (edit.DetailLevel != 0) newBlocks.Append('\t').Append(Mark(0)).Append(lineBreak);
                written++;
            }
            if (newBlocks.Length > 0)
            {
                // Insert at the start of the line holding Tr_Worldfile's closing bracket.
                // Before the first Tr_Watermark, or the new objects would get the last detail level (Open Rails hides those).
                var mark = Children(text, world.Open + 1, world.Close).FirstOrDefault(b => b.Name.Equals("Tr_Watermark", StringComparison.OrdinalIgnoreCase));
                var insertAt = mark?.Start ?? world.Close;
                while (insertAt > 0 && (text[insertAt - 1] == ' ' || text[insertAt - 1] == '\t'))
                    insertAt--;
                var prefix = insertAt > 0 && text[insertAt - 1] == '\n' ? "" : lineBreak;
                replacements.Add((insertAt, insertAt, prefix + newBlocks));
            }
            foreach (var uid in edits.Keys.Where(u => !found.Contains(u)))
                result.Problems.Add(string.Format(Inv, "{0}: object UiD {1} not found (it may come from an openrails\\ addition file)", name, uid));
            if (found.Count < edits.Count)
                return -1;
            if (replacements.Count == 0)
                return 0;

            // Apply from the end so earlier offsets stay valid.
            var output = new StringBuilder(text);
            foreach (var r in replacements.OrderByDescending(r => r.Start).ThenByDescending(r => r.End))
            {
                output.Remove(r.Start, r.End - r.Start);
                output.Insert(r.Start, r.Text);
            }

            var final = WorldFileCleaner.Clean(output.ToString(), WorldFileCleaner.Current(), out var cleaned);
            if (cleaned != null) result.Cleaned.Add(name + ": " + cleaned);
            Backup(path, stamp, result);
            if (WorldBinary.IsBinary(WorldBinary.Unpack(bytes))) ORE.OreLog.Write("Save: " + name + " was a binary file, now written as text (the original is in the backup)");
            var temp = path + ".ore-saving";
            File.WriteAllBytes(temp, encoding.GetPreamble().Concat(encoding.GetBytes(final)).ToArray());
            File.Copy(temp, path, true);
            File.Delete(temp);
            foreach (var (uid, block) in takenOut) WorldEdits.KeepTakenOut(tileX, tileZ, uid, block);
            return written;
        }

        /// <summary>Tile numbers from a .w file name (w+000123-000456.w).</summary>
        static void ParseTileName(string name, ref int tileX, ref int tileZ)
        {
            if (name.Length >= 15)
            {
                int.TryParse(name.Substring(1, 7), NumberStyles.AllowLeadingSign, Inv, out tileX);
                int.TryParse(name.Substring(8, 7), NumberStyles.AllowLeadingSign, Inv, out tileZ);
            }
        }

        /// <summary>A pasted object's block: the copied block with its UiD and edited values replaced.</summary>
        static string NewObjectBlock(string template, uint uid, WorldObjectEdit edit)
        {
            if (string.IsNullOrEmpty(template))
                return null;
            var blocks = Children(template, 0, template.Length);
            var obj = blocks.FirstOrDefault();
            if (obj == null)
                return null;
            var fields = Children(template, obj.Open + 1, obj.Close);
            var replacements = new List<(int Start, int End, string Text)>();
            var uidBlock = fields.FirstOrDefault(f => f.Name.Equals("UiD", StringComparison.OrdinalIgnoreCase));
            if (uidBlock == null)
                return null;
            replacements.Add((uidBlock.Start, uidBlock.Close + 1, "UiD ( " + uid.ToString(Inv) + " )"));
            PatchObject(template, obj, fields, edit, replacements);
            var output = new StringBuilder(template.Substring(0, obj.Close + 1));
            foreach (var r in replacements.OrderByDescending(r => r.Start).ThenByDescending(r => r.End))
            {
                output.Remove(r.Start, r.End - r.Start);
                output.Insert(r.Start, r.Text);
            }
            return output.ToString().Substring(obj.Start);
        }

        /// <summary>The highest UiD used by any object of a .w file (0 when none or unreadable).</summary>
        public static uint MaxUid(string path)
        {
            if (!File.Exists(path) || !TryDecode(File.ReadAllBytes(path), out var text, out _, out _))
                return 0;
            var world = Children(text, 0, text.Length).FirstOrDefault(b => b.Name.Equals("Tr_Worldfile", StringComparison.OrdinalIgnoreCase));
            if (world == null)
                return 0;
            uint max = 0;
            foreach (var obj in Children(text, world.Open + 1, world.Close))
            {
                var uidBlock = Children(text, obj.Open + 1, obj.Close).FirstOrDefault(f => f.Name.Equals("UiD", StringComparison.OrdinalIgnoreCase));
                if (uidBlock != null && uint.TryParse(Values(text, uidBlock).FirstOrDefault(), NumberStyles.Integer, Inv, out var uid) && uid > max)
                    max = uid;
            }
            return max;
        }

        /// <summary>The gantries of a .w file by UiD: Gantry blocks, blocks with ORE's gantry reference (the value; null =
        /// none), and other objects using one of the given shapes. Empty when the file is missing or unreadable.</summary>
        public static Dictionary<uint, ORE.Formats.GantryTag> Gantries(string path, HashSet<string> shapes)
        {
            var found = new Dictionary<uint, ORE.Formats.GantryTag>();
            if (!File.Exists(path) || !TryDecode(File.ReadAllBytes(path), out var text, out _, out _))
                return found;
            if (text.IndexOf("gantry", StringComparison.OrdinalIgnoreCase) < 0 && !shapes.Any(s => text.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0))
                return found;
            var world = Children(text, 0, text.Length).FirstOrDefault(b => b.Name.Equals("Tr_Worldfile", StringComparison.OrdinalIgnoreCase));
            if (world == null)
                return found;
            foreach (var obj in Children(text, world.Open + 1, world.Close))
            {
                var isGantry = obj.Name.Equals("Gantry", StringComparison.OrdinalIgnoreCase);
                if (!isGantry && !obj.Name.Equals("Static", StringComparison.OrdinalIgnoreCase) && !obj.Name.Equals("CollideObject", StringComparison.OrdinalIgnoreCase))
                    continue;
                var fields = Children(text, obj.Open + 1, obj.Close);
                var tag = fields.Any(f => f.Name.Equals("Comment", StringComparison.OrdinalIgnoreCase)) ? ORE.Formats.GantryTag.Find(text.Substring(obj.Start, obj.Close + 1 - obj.Start)) : null;
                var file = fields.FirstOrDefault(f => f.Name.Equals("FileName", StringComparison.OrdinalIgnoreCase));
                if (!isGantry && tag == null && (file == null || !shapes.Contains(Path.GetFileName(Values(text, file).FirstOrDefault() ?? ""))))
                    continue;
                var uidBlock = fields.FirstOrDefault(f => f.Name.Equals("UiD", StringComparison.OrdinalIgnoreCase));
                if (uidBlock != null && uint.TryParse(Values(text, uidBlock).FirstOrDefault(), NumberStyles.Integer, Inv, out var uid))
                    found[uid] = tag;
            }
            return found;
        }

        /// <summary>The exact text of one object's block in a .w file (from its name to its closing bracket), or null.</summary>
        public static string ObjectBlockText(string path, uint uid)
        {
            if (!File.Exists(path) || !TryDecode(File.ReadAllBytes(path), out var text, out _, out _))
                return null;
            var world = Children(text, 0, text.Length).FirstOrDefault(b => b.Name.Equals("Tr_Worldfile", StringComparison.OrdinalIgnoreCase));
            if (world == null)
                return null;
            foreach (var obj in Children(text, world.Open + 1, world.Close))
            {
                var fields = Children(text, obj.Open + 1, obj.Close);
                var uidBlock = fields.FirstOrDefault(f => f.Name.Equals("UiD", StringComparison.OrdinalIgnoreCase));
                if (uidBlock != null && uint.TryParse(Values(text, uidBlock).FirstOrDefault(), NumberStyles.Integer, Inv, out var found) && found == uid)
                    return text.Substring(obj.Start, obj.Close + 1 - obj.Start);
            }
            return null;
        }

        /// <summary>The value blocks of one object's text: name to values (first of each name; blocks with child blocks left out).</summary>
        public static Dictionary<string, string> FieldValues(string blockText)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var obj = string.IsNullOrEmpty(blockText) ? null : Children(blockText, 0, blockText.Length).FirstOrDefault();
            if (obj == null) return result;
            foreach (var field in Children(blockText, obj.Open + 1, obj.Close))
                if (!result.ContainsKey(field.Name) && Children(blockText, field.Open + 1, field.Close).Count == 0)
                    result[field.Name] = string.Join(" ", Values(blockText, field));
            if (CollisionOf(blockText, obj, Children(blockText, obj.Open + 1, obj.Close)) is string collision) result[CollisionField] = collision;
            return result;
        }

        /// <summary>The text of a .w file: UTF-16 (with BOM, as MSTS writes them) or plain 8-bit text. Packed and binary files are
        /// turned into text (WorldBinary), and a save then writes them as text.</summary>
        internal static bool TryDecode(byte[] bytes, out string text, out Encoding encoding, out string why)
        {
            text = null;
            why = null;
            try
            {
                bytes = WorldBinary.Unpack(bytes);
                if (WorldBinary.IsBinary(bytes))
                {
                    text = WorldBinary.ToText(bytes);
                    encoding = new UnicodeEncoding(false, true);
                    return true;
                }
            }
            catch (InvalidDataException error)
            {
                encoding = null;
                why = "binary .w file that ORE cannot turn into text: " + error.Message;
                return false;
            }
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                encoding = new UnicodeEncoding(false, true);
            else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                encoding = new UnicodeEncoding(true, true);
            else if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                encoding = new UTF8Encoding(true);
            else
                encoding = new UTF8Encoding(false);
            var preamble = encoding.GetPreamble().Length;
            text = encoding.GetString(bytes, preamble, bytes.Length - preamble);
            if (!text.StartsWith("SIMISA@", StringComparison.Ordinal))
            {
                why = "not a SIMISA text file (header missing); not written";
                return false;
            }
            if (text.StartsWith("SIMISA@F", StringComparison.Ordinal) || text.Length > 24 && text[23] == 'b')
            {
                why = "binary .w file with an unknown header; not written";
                return false;
            }
            return true;
        }

        static bool PatchObject(string text, Block obj, List<Block> fields, WorldObjectEdit edit, List<(int, int, string)> replacements)
        {
            var changed = false;
            Block Field(string name) => fields.FirstOrDefault(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

            // FileName
            var fileBlock = Field("FileName");
            var fileName = edit.FileName ?? "";
            if (fileBlock != null)
            {
                var current = string.Join(" ", Values(text, fileBlock));
                if (!string.Equals(current, fileName, StringComparison.Ordinal))
                {
                    replacements.Add((fileBlock.Start, fileBlock.Close + 1, "FileName ( " + Quote(fileName) + " )"));
                    changed = true;
                }
            }
            else if (fileName.Length > 0)
            {
                var anchor = Field("StaticFlags") ?? Field("Position");
                if (anchor != null)
                {
                    replacements.Add((anchor.Start, anchor.Start, "FileName ( " + Quote(fileName) + " )" + NewLineAndIndent(text, anchor.Start)));
                    changed = true;
                }
            }

            // StaticFlags (8 hex digits)
            var flagsBlock = Field("StaticFlags");
            if (flagsBlock != null)
            {
                var value = Values(text, flagsBlock).FirstOrDefault() ?? "";
                if (!uint.TryParse(value, NumberStyles.HexNumber, Inv, out var current) || current != edit.StaticFlags)
                {
                    replacements.Add((flagsBlock.Start, flagsBlock.Close + 1, "StaticFlags ( " + edit.StaticFlags.ToString("x8", Inv) + " )"));
                    changed = true;
                }
            }
            else if (edit.StaticFlags != 0 && Field("Position") is Block place)
            {
                // Most objects have no StaticFlags while they are 0.
                replacements.Add((place.Start, place.Start, "StaticFlags ( " + edit.StaticFlags.ToString("x8", Inv) + " )" + NewLineAndIndent(text, place.Start)));
                changed = true;
            }

            // Position
            var positionBlock = Field("Position");
            if (positionBlock != null)
            {
                var values = Floats(text, positionBlock);
                if (values.Length != 3 || values[0] != edit.X || values[1] != edit.Y || values[2] != edit.Z)
                {
                    replacements.Add((positionBlock.Start, positionBlock.Close + 1, "Position ( " + Num(edit.X) + " " + Num(edit.Y) + " " + Num(edit.Z) + " )"));
                    changed = true;
                }
            }

            // JNodePosn (switch track pieces): tile + the piece's position, kept in step with Position (as MSTS).
            // Open Rails only checks that the block is there; its numbers are kept right for other programs.
            var junctionBlock = Field("JNodePosn");
            if (junctionBlock != null)
            {
                var tokens = Values(text, junctionBlock);
                var values = Floats(text, junctionBlock);
                if (tokens.Count == 5 && values.Length == 5 && (values[2] != edit.X || values[3] != edit.Y || values[4] != edit.Z))
                {
                    replacements.Add((junctionBlock.Start, junctionBlock.Close + 1, "JNodePosn ( " + tokens[0] + " " + tokens[1] + " " + Num(edit.X) + " " + Num(edit.Y) + " " + Num(edit.Z) + " )"));
                    changed = true;
                }
            }

            // Rotation: a QDirection, replacing a Matrix3x3 when the object had one.
            if (edit.RotationChanged)
            {
                var newRotation = "QDirection ( " + Num(edit.QA) + " " + Num(edit.QB) + " " + Num(edit.QC) + " " + Num(edit.QD) + " )";
                var qBlock = Field("QDirection");
                var mBlock = Field("Matrix3x3");
                if (qBlock != null)
                {
                    var values = Floats(text, qBlock);
                    if (values.Length != 4 || values[0] != edit.QA || values[1] != edit.QB || values[2] != edit.QC || values[3] != edit.QD)
                    {
                        replacements.Add((qBlock.Start, qBlock.Close + 1, newRotation));
                        changed = true;
                    }
                }
                else if (mBlock != null)
                {
                    replacements.Add((mBlock.Start, mBlock.Close + 1, newRotation));
                    changed = true;
                }
                else if (positionBlock != null)
                {
                    var insertAt = positionBlock.Close + 1;
                    replacements.Add((insertAt, insertAt, NewLineAndIndent(text, positionBlock.Start) + newRotation));
                    changed = true;
                }
            }
            if (edit.IsCarSpawner)
                changed |= PatchCarSpawner(text, fields, edit, replacements);
            if (edit.Forest != null)
                changed |= PatchForest(text, fields, edit.Forest, replacements);
            if (edit.SignalUnits != null)
                changed |= PatchSignal(text, fields, edit, replacements);
            // Other edited fields: the block's values replaced, or a new block before StaticFlags / Position (never last:
            // Open Rails loses an object whose last field it doesn't know).
            if (edit.Fields != null)
                foreach (var field in edit.Fields)
                {
                    if (field.Key.Equals(CollisionField, StringComparison.OrdinalIgnoreCase)) { changed |= PatchCollision(text, obj, fields, field.Value, replacements); continue; }
                    var block = Field(field.Key);
                    if (block != null)
                    {
                        if (string.Join(" ", Values(text, block)) == field.Value) continue;
                        replacements.Add((block.Start, block.Close + 1, block.Name + " ( " + field.Value + " )"));
                        changed = true;
                    }
                    else
                    {
                        var anchor = Field("StaticFlags") ?? Field("Position");
                        if (anchor == null) continue;
                        replacements.Add((anchor.Start, anchor.Start, field.Key + " ( " + field.Value + " )" + NewLineAndIndent(text, anchor.Start)));
                        changed = true;
                    }
                }
            return changed;
        }

        /// <summary>Not a block of its own: how trains meet a static object, told by the object's kind (Static or CollideObject), CollideFlags and
        /// CollideFunction. Value: code (0 none, 1 switched off, 2 immovable, 3 buffer) and the CollideFlags number.</summary>
        public const string CollisionField = "Collision";

        static string CollisionOf(string text, Block obj, List<Block> fields)
        {
            uint Number(string name)
            {
                var block = fields.FirstOrDefault(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                return block != null && uint.TryParse(Values(text, block).FirstOrDefault(), NumberStyles.Integer, Inv, out var n) ? n : 0;
            }
            if (obj.Name.Equals("Static", StringComparison.OrdinalIgnoreCase)) return "00000000 0";
            if (!obj.Name.Equals("CollideObject", StringComparison.OrdinalIgnoreCase)) return null;
            var flags = Number("CollideFlags");
            return ((flags & 2) != 0 ? "00000001 " : Number("CollideFunction") == 1 ? "00000003 " : "00000002 ") + flags.ToString(Inv);
        }

        static bool PatchCollision(string text, Block obj, List<Block> fields, string value, List<(int, int, string)> replacements)
        {
            var now = CollisionOf(text, obj, fields);
            var parts = (value ?? "").Split(' ');
            var code = parts[0];
            if (now == null || code.Length != 8 || now.StartsWith(code, StringComparison.Ordinal)) return false;
            Block Field(string name) => fields.FirstOrDefault(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            var name_ = code == "00000000" ? "Static" : "CollideObject";
            if (!obj.Name.Equals(name_, StringComparison.OrdinalIgnoreCase)) replacements.Add((obj.Start, obj.Start + obj.Name.Length, name_));
            // 32 is what an object without a number gets; bit 2 switches the collision off.
            if (parts.Length < 2 || !uint.TryParse(parts[1], NumberStyles.Integer, Inv, out var flags) || flags == 0) flags = 32;
            flags = code == "00000001" ? flags | 2 : flags & ~2u;
            void Put(string name, string wanted)
            {
                var block = Field(name);
                if (block != null && wanted == null)
                {
                    var start = block.Start;
                    while (start > 0 && char.IsWhiteSpace(text[start - 1])) start--;
                    replacements.Add((start, block.Close + 1, ""));
                }
                else if (block != null) replacements.Add((block.Start, block.Close + 1, name + " ( " + wanted + " )"));
                else if (wanted != null && Field("UiD") is Block uid) replacements.Add((uid.Close + 1, uid.Close + 1, NewLineAndIndent(text, uid.Start) + name + " ( " + wanted + " )"));
            }
            // Of two blocks put at the same place the later one comes first in the file: CollideFlags goes before CollideFunction.
            Put("CollideFunction", code == "00000003" ? "1" : code == "00000001" && Field("CollideFunction") != null ? string.Join(" ", Values(text, Field("CollideFunction"))) : null);
            Put("CollideFlags", code == "00000000" ? null : flags.ToString(Inv));
            return true;
        }

        /// <summary>P4: SignalSubObj and SignalUnits rewritten when the heads changed.</summary>
        static bool PatchSignal(string text, List<Block> fields, WorldObjectEdit edit, List<(int, int, string)> replacements)
        {
            var changed = false;
            Block Field(string name) => fields.FirstOrDefault(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            var maskBlock = Field("SignalSubObj");
            if (maskBlock != null)
            {
                var value = string.Join(" ", Values(text, maskBlock));
                if (!uint.TryParse(value, NumberStyles.HexNumber, Inv, out var current) || current != edit.SignalSubObj)
                {
                    replacements.Add((maskBlock.Start, maskBlock.Close + 1, "SignalSubObj ( " + edit.SignalSubObj.ToString("x8", Inv) + " )"));
                    changed = true;
                }
            }
            var unitsBlock = Field("SignalUnits");
            if (unitsBlock != null)
            {
                var old = text.Substring(unitsBlock.Start, unitsBlock.Close + 1 - unitsBlock.Start);
                var indent = NewLineAndIndent(text, unitsBlock.Start);
                var sb = new StringBuilder();
                sb.Append("SignalUnits ( ").Append(edit.SignalUnits.Length.ToString(Inv));
                foreach (var (sub, item) in edit.SignalUnits)
                    sb.Append(indent).Append("\tSignalUnit ( ").Append(sub.ToString(Inv)).Append(indent).Append("\t\tTrItemId ( 0 ").Append(item.ToString(Inv)).Append(" )").Append(indent).Append("\t)");
                sb.Append(indent).Append(")");
                // Same heads written the same way as read: leave the text alone.
                var compactOld = string.Join(" ", old.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
                var compactNew = string.Join(" ", sb.ToString().Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
                if (!string.Equals(compactOld, compactNew, StringComparison.OrdinalIgnoreCase))
                {
                    replacements.Add((unitsBlock.Start, unitsBlock.Close + 1, sb.ToString()));
                    changed = true;
                }
            }
            return changed;
        }

        static bool PatchForest(string text, List<Block> fields, ForestValues forest, List<(int, int, string)> replacements)
        {
            var changed = false;
            Block Field(string name) => fields.FirstOrDefault(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            var anchor = Field("UiD");
            var lines = new (string Name, string[] Values, bool Text)[]
            {
                ("TreeTexture", string.IsNullOrEmpty(forest.TreeTexture) ? null : new[] { forest.TreeTexture }, true),
                ("ScaleRange", new[] { Num(forest.ScaleMin), Num(forest.ScaleMax) }, false),
                ("Area", new[] { Num(forest.AreaX), Num(forest.AreaZ) }, false),
                ("Population", new[] { forest.Population.ToString(Inv) }, false),
                ("TreeSize", new[] { Num(forest.TreeWidth), Num(forest.TreeHeight) }, false),
            };
            foreach (var (name, values, isText) in lines)
            {
                var block = Field(name);
                if (values == null)
                {
                    // TreeTexture cleared: leave the file as it is (a forest needs a texture).
                    if (block != null)
                        anchor = block;
                    continue;
                }
                var line = name + " ( " + string.Join(" ", isText ? values.Select(Quote) : values) + " )";
                if (block != null)
                {
                    var current = Values(text, block);
                    var same = isText
                        ? current.Count == 1 && string.Equals(current[0], values[0], StringComparison.Ordinal)
                        : current.Count == values.Length && current.Select((v, i) => float.TryParse(v, NumberStyles.Float, Inv, out var f) && float.TryParse(values[i], NumberStyles.Float, Inv, out var g) && f == g).All(b => b);
                    if (!same)
                    {
                        replacements.Add((block.Start, block.Close + 1, line));
                        changed = true;
                    }
                    anchor = block;
                }
                else if (anchor != null)
                {
                    var insertAt = anchor.Close + 1;
                    replacements.Add((insertAt, insertAt, NewLineAndIndent(text, anchor.Start) + line));
                    changed = true;
                }
            }
            return changed;
        }

        static bool PatchCarSpawner(string text, List<Block> fields, WorldObjectEdit edit, List<(int, int, string)> replacements)
        {
            var changed = false;
            Block Field(string name) => fields.FirstOrDefault(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            Block anchor = Field("UiD");
            foreach (var (name, value) in new[] { ("CarFrequency", edit.CarFrequency), ("CarAvSpeed", edit.CarAvSpeed) })
            {
                var block = Field(name);
                if (block != null)
                {
                    var values = Floats(text, block);
                    if (values.Length != 1 || values[0] != value)
                    {
                        replacements.Add((block.Start, block.Close + 1, name + " ( " + Num(value) + " )"));
                        changed = true;
                    }
                    anchor = block;
                }
                else if (anchor != null)
                {
                    var insertAt = anchor.Close + 1;
                    replacements.Add((insertAt, insertAt, NewLineAndIndent(text, anchor.Start) + name + " ( " + Num(value) + " )"));
                    changed = true;
                }
            }
            var list = (edit.ListName ?? "").Trim();
            var listBlock = Field("ORTSListName");
            if (listBlock != null)
            {
                var current = string.Join(" ", Values(text, listBlock)).Trim('"');
                if (list.Length == 0)
                {
                    // Remove the line.
                    var start = listBlock.Start;
                    while (start > 0 && (text[start - 1] == ' ' || text[start - 1] == '\t'))
                        start--;
                    if (start > 0 && text[start - 1] == '\n') start--;
                    if (start > 0 && text[start - 1] == '\r') start--;
                    replacements.Add((start, listBlock.Close + 1, ""));
                    changed = true;
                }
                else if (!string.Equals(current, list, StringComparison.Ordinal))
                {
                    replacements.Add((listBlock.Start, listBlock.Close + 1, "ORTSListName ( \"" + list + "\" )"));
                    changed = true;
                }
            }
            else if (list.Length > 0)
            {
                var after = Field("CarAvSpeed") ?? Field("CarFrequency") ?? anchor;
                if (after != null)
                {
                    var insertAt = after.Close + 1;
                    replacements.Add((insertAt, insertAt, NewLineAndIndent(text, after.Start) + "ORTSListName ( \"" + list + "\" )"));
                    changed = true;
                }
            }
            return changed;
        }

        static string Num(float value) => value.ToString("R", Inv);

        static string Quote(string value) => value.IndexOfAny(new[] { ' ', '\t', '(', ')' }) >= 0 || value.Length == 0 ? "\"" + value + "\"" : value;

        /// <summary>Line break plus the indentation of the line that holds position <paramref name="at"/>.</summary>
        static string NewLineAndIndent(string text, int at)
        {
            var lineStart = text.LastIndexOf('\n', Math.Max(0, at - 1)) + 1;
            var indent = new StringBuilder();
            for (var i = lineStart; i < at && (text[i] == '\t' || text[i] == ' '); i++)
                indent.Append(text[i]);
            var newLine = text.Contains("\r\n") ? "\r\n" : "\n";
            return newLine + indent;
        }

        // ---- Minimal STF scanner (text form): Name ( values and child blocks ) ----

        public class Block
        {
            public string Name;
            /// <summary>Index of the block name's first character.</summary>
            public int Start;
            public int Open, Close;
        }

        /// <summary>The named blocks directly inside [from, to).</summary>
        internal static List<Block> Children(string text, int from, int to)
        {
            var blocks = new List<Block>();
            var i = from;
            while (i < to)
            {
                var c = text[i];
                if (char.IsWhiteSpace(c))
                {
                    i++;
                    continue;
                }
                if (c == '(')
                {
                    i = MatchClose(text, i, to) + 1; // block without a name
                    continue;
                }
                if (c == ')')
                {
                    i++;
                    continue;
                }
                var tokenStart = i;
                i = TokenEnd(text, i, to);
                var token = text.Substring(tokenStart, i - tokenStart).Trim('"');
                var j = i;
                while (j < to && char.IsWhiteSpace(text[j]))
                    j++;
                if (j < to && text[j] == '(')
                {
                    var close = MatchClose(text, j, to);
                    blocks.Add(new Block { Name = token, Start = tokenStart, Open = j, Close = close });
                    i = close + 1;
                }
            }
            return blocks;
        }

        static int TokenEnd(string text, int i, int to)
        {
            if (text[i] == '"')
            {
                i++;
                while (i < to && text[i] != '"')
                    i++;
                return Math.Min(to, i + 1);
            }
            while (i < to && !char.IsWhiteSpace(text[i]) && text[i] != '(' && text[i] != ')')
                i++;
            return i;
        }

        static int MatchClose(string text, int open, int to)
        {
            var depth = 0;
            for (var i = open; i < to; i++)
            {
                var c = text[i];
                if (c == '"')
                {
                    i++;
                    while (i < to && text[i] != '"')
                        i++;
                }
                else if (c == '(')
                    depth++;
                else if (c == ')' && --depth == 0)
                    return i;
            }
            throw new InvalidDataException("unbalanced brackets at character " + open.ToString(Inv));
        }

        /// <summary>The plain values inside a block (quotes removed).</summary>
        static List<string> Values(string text, Block block)
        {
            var values = new List<string>();
            var i = block.Open + 1;
            while (i < block.Close)
            {
                if (char.IsWhiteSpace(text[i]))
                {
                    i++;
                    continue;
                }
                if (text[i] == '(')
                {
                    i = MatchClose(text, i, block.Close + 1) + 1;
                    continue;
                }
                var start = i;
                i = TokenEnd(text, i, block.Close);
                if (i == start)
                    i++;
                else
                    values.Add(text.Substring(start, i - start).Trim('"'));
            }
            return values;
        }

        static float[] Floats(string text, Block block)
        {
            var values = Values(text, block);
            var result = new float[values.Count];
            for (var i = 0; i < values.Count; i++)
                if (!float.TryParse(values[i], NumberStyles.Float, Inv, out result[i]))
                    return new float[0];
            return result;
        }
    }
}
