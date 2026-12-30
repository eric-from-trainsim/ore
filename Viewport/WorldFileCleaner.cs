// ORE - Other Route Editor
// File: Viewport/WorldFileCleaner.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-23 11:33 UTC  Created (user 2026-12-23, T8: clean up .w files on save). Settings > Route Files: Delete Tr
//                         watermarks, Delete ViewDbSpheres, Legacy support, Sort tile objects. No object changes its
//                         detail level: Open Rails reads that from the Tr_Watermark before it (World object density, HideWire).
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-30 21:18 UTC  User: objects are always grouped under one Tr_Watermark a level, by their StaticDetailLevel; above 10 goes under 10.
//                         An object without StaticDetailLevel keeps the level it has.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Orts.Viewer3D
{
    /// <summary>Tidies the text of a .w file that is being saved.</summary>
    public static class WorldFileCleaner
    {
        public sealed class Options
        {
            /// <summary>Drop VDbIdCount, ViewDbSphere and VDbId.</summary>
            public bool Spheres;
            /// <summary>Order the objects of a level by kind.</summary>
            public bool Sort;

            public static Options FromSettings()
            {
                var s = ORE.EditorSettings.Current;
                return new Options
                {
                    Spheres = s.GetBool("deleteViewDbSpheres", true) && !s.GetBool("legacySupport", false),
                    Sort = s.GetBool("sortTileObjects", true),
                };
            }
        }

        /// <summary>The settings in use (replaced in tests).</summary>
        public static Func<Options> Current = Options.FromSettings;

        /// <summary>The order of kinds within a level.</summary>
        static readonly Dictionary<string, int> Rank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            { "Dyntrack", -12 }, { "Forest", -11 }, { "Hazard", -10 }, { "LevelCr", -9 }, { "Pickup", -8 }, { "Platform", -7 }, { "Siding", -7 },
            { "CarSpawner", -7 }, { "Signal", -6 }, { "Speedpost", -3 }, { "TrackObj", -2 }, { "Transfer", -1 },
        };

        sealed class Item
        {
            public string Name, Text;
            public int Level;
            public bool Object;
        }

        static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        /// <summary>The highest Tr_Watermark written: all higher detail levels go under it.</summary>
        public const int TopLevel = 10;

        /// <summary>The Tr_Watermark for an object: its StaticDetailLevel (without one, the level it is under now), at most TopLevel.</summary>
        static int LevelOf(string text, WorldFileWriter.Block b, int under)
        {
            var field = WorldFileWriter.Children(text, b.Open + 1, b.Close).FirstOrDefault(f => Is(f.Name, "StaticDetailLevel"));
            if (field != null && int.TryParse(text.Substring(field.Open + 1, field.Close - field.Open - 1).Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var own)) under = own;
            return Math.Min(under, TopLevel);
        }

        static bool HasUid(string text, WorldFileWriter.Block b) => WorldFileWriter.Children(text, b.Open + 1, b.Close).Any(f => Is(f.Name, "UiD"));

        /// <summary>The cleaned text, or the same text when there is nothing to clean. note = what was done, for the log.</summary>
        public static string Clean(string text, Options options, out string note)
        {
            note = null;
            if (options == null) return text;
            var world = WorldFileWriter.Children(text, 0, text.Length).FirstOrDefault(b => Is(b.Name, "Tr_Worldfile"));
            if (world == null) return text;
            var blocks = WorldFileWriter.Children(text, world.Open + 1, world.Close);
            // Anything between the blocks (stray text) has no place in a new order: such a file is left alone.
            var at = world.Open + 1;
            foreach (var b in blocks)
            {
                if (!string.IsNullOrWhiteSpace(text.Substring(at, b.Start - at))) return text;
                at = b.Close + 1;
            }
            if (!string.IsNullOrWhiteSpace(text.Substring(at, world.Close - at))) return text;

            int spheres = 0, ids = 0, marks = 0, level = 0, regrouped = 0;
            var items = new List<Item>();
            foreach (var b in blocks)
            {
                if (Is(b.Name, "VDbIdCount") || Is(b.Name, "ViewDbSphere"))
                {
                    if (options.Spheres) { spheres++; continue; }
                }
                else if (Is(b.Name, "Tr_Watermark"))
                {
                    marks++;
                    int.TryParse(text.Substring(b.Open + 1, b.Close - b.Open - 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out level);
                    continue;
                }
                var isObject = HasUid(text, b);
                var to = isObject ? LevelOf(text, b, level) : 0;
                if (isObject && to != level) regrouped++;
                items.Add(new Item { Name = b.Name, Text = isObject && options.Spheres ? WithoutIds(text, b, ref ids) : text.Substring(b.Start, b.Close + 1 - b.Start), Level = to, Object = isObject });
            }

            // Stable: objects of one level (and kind) keep their order.
            var ordered = items.OrderBy(i => i.Object ? 1 : 0).ThenBy(i => i.Object ? i.Level : 0).ThenBy(i => options.Sort && i.Object && Rank.TryGetValue(i.Name, out var rank) ? rank : 0).ToList();
            var moved = 0;
            for (var i = 0; i < items.Count; i++) if (!ReferenceEquals(items[i], ordered[i])) moved++;

            var lineBreak = text.Contains("\r\n") ? "\r\n" : "\n";
            var output = new StringBuilder(text.Length);
            output.Append(text, 0, world.Open + 1).Append(lineBreak);
            var written = 0;
            level = 0;
            foreach (var item in ordered)
            {
                if (item.Object && item.Level != level)
                {
                    level = item.Level;
                    written++;
                    output.Append("\tTr_Watermark ( ").Append(level.ToString(CultureInfo.InvariantCulture)).Append(" )").Append(lineBreak);
                }
                output.Append('\t').Append(item.Text).Append(lineBreak);
            }
            output.Append(text, world.Close, text.Length - world.Close);
            if (spheres + ids + moved + regrouped == 0 && written == marks) return text;

            var result = output.ToString();
            if (!SameObjects(text, result)) { note = "not cleaned: the objects would not have stayed the same"; return text; }
            var parts = new List<string>();
            if (spheres > 0) parts.Add(spheres + " ViewDbSphere / VDbIdCount block(s) removed");
            if (ids > 0) parts.Add(ids + " VDbId value(s) removed");
            if (regrouped > 0) parts.Add(regrouped + " object(s) put under another Tr_Watermark");
            if (written < marks) parts.Add((marks - written) + " Tr_Watermark(s) without effect removed");
            if (moved > 0) parts.Add(options.Sort ? "objects ordered by detail level and kind" : "objects ordered by detail level");
            note = string.Join(", ", parts);
            return result;
        }

        /// <summary>An object's block without its VDbId line.</summary>
        static string WithoutIds(string text, WorldFileWriter.Block b, ref int count)
        {
            var block = text.Substring(b.Start, b.Close + 1 - b.Start);
            foreach (var f in WorldFileWriter.Children(text, b.Open + 1, b.Close).Where(f => Is(f.Name, "VDbId")).OrderByDescending(f => f.Start))
            {
                int start = f.Start - b.Start, end = f.Close + 1 - b.Start;
                while (start > 0 && (block[start - 1] == ' ' || block[start - 1] == '\t')) start--;
                while (end < block.Length && (block[end] == ' ' || block[end] == '\t')) end++;
                var ownLine = start > 0 && block[start - 1] == '\n' && end < block.Length && (block[end] == '\r' || block[end] == '\n');
                if (ownLine) { if (block[end] == '\r') end++; if (end < block.Length && block[end] == '\n') end++; }
                block = block.Substring(0, start) + (ownLine ? "" : " ") + block.Substring(end);
                count++;
            }
            return block;
        }

        /// <summary>Each object, VDbId left out: the same before and after, and under the Tr_Watermark it should have?</summary>
        static bool SameObjects(string before, string after)
        {
            List<string> Read(string text, bool wanted)
            {
                var list = new List<string>();
                var world = WorldFileWriter.Children(text, 0, text.Length).First(b => Is(b.Name, "Tr_Worldfile"));
                int level = 0, none = 0;
                foreach (var b in WorldFileWriter.Children(text, world.Open + 1, world.Close))
                {
                    if (Is(b.Name, "Tr_Watermark")) int.TryParse(text.Substring(b.Open + 1, b.Close - b.Open - 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out level);
                    else if (HasUid(text, b)) list.Add((wanted ? LevelOf(text, b, level) : level) + "|" + WithoutIds(text, b, ref none));
                }
                list.Sort(StringComparer.Ordinal);
                return list;
            }
            return Read(before, true).SequenceEqual(Read(after, false), StringComparer.Ordinal);
        }
    }
}
