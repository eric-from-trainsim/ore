// ORE - Other Route Editor
// File: Formats/Core/GantryFile.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-22 18:15 UTC  Created (user, 12-22: gantries as MSTS places them, with a reference for removal).
//                         GantryFile reads <route>\gantry.dat (Tr_GantryFile: sets with Style, Separation and a table
//                         of shapes by track width). GantryTag is the reference ORE writes into each auto-placed Gantry
//                         block of the .w: Comment ( "ORE gantry <batch> <area> <set>" ). Open Rails skips Comment
//                         blocks.
//                         GantryShapes keeps each shape's height and side offset in ORE-route.ini [Gantries].

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using ORE.TrackDb;

namespace ORE.Formats
{
    /// <summary>One line of a gantry table: the shape used up to a track width.</summary>
    public sealed class GantryTableEntry
    {
        public string FileName;
        /// <summary>Widest track formation (metres) this shape is used for (gantry.dat Distance).</summary>
        public float Distance;
    }

    public sealed class GantrySet
    {
        public string Name = "";
        /// <summary>1 = one gantry, 2 = pairs facing each other across the track.</summary>
        public int Style = 1;
        /// <summary>Metres between gantries.</summary>
        public float Separation = 50;
        /// <summary>Narrowest first.</summary>
        public List<GantryTableEntry> Table = new List<GantryTableEntry>();
        public override string ToString() => Name;

        /// <summary>The first shape wide enough, else the widest.</summary>
        public GantryTableEntry For(float width) => Table.FirstOrDefault(e => width <= e.Distance + WidthTolerance) ?? Table.LastOrDefault();

        /// <summary>MSTS tables use round numbers (5, 10, 15 m); track centres are 4.985 m apart.</summary>
        public const float WidthTolerance = 0.3f;

        /// <summary>Half the width a shape of this set stands over, metres.</summary>
        public float HalfWidthOf(string fileName)
        {
            for (var i = 0; i < Table.Count; i++)
                if (Table[i].FileName.Equals(fileName, StringComparison.OrdinalIgnoreCase))
                    return Math.Min(Table[i].Distance, (i > 0 ? Table[i - 1].Distance : 0) + 5) / 2;
            return 2.5f;
        }
    }

    public static class GantryFile
    {
        public const string FileName = "gantry.dat";

        public static string Find(string routePath) => routePath == null || !Directory.Exists(routePath) ? null
            : Directory.EnumerateFiles(routePath).FirstOrDefault(f => Path.GetFileName(f).Equals(FileName, StringComparison.OrdinalIgnoreCase));

        /// <summary>The sets of the route's gantry.dat (empty when it has none). Throws when the file can't be read.</summary>
        public static List<GantrySet> Read(string routePath)
        {
            var path = Find(routePath);
            return path == null ? new List<GantrySet>() : Parse(StfDocument.FromBytes(File.ReadAllBytes(path)));
        }

        public static List<GantrySet> Parse(StfDocument doc)
        {
            var sets = new List<GantrySet>();
            var root = doc.Block("Tr_GantryFile");
            if (root == null) throw new InvalidDataException("no Tr_GantryFile block");
            foreach (var block in root.BlocksNamed("GantrySets").SelectMany(b => b.BlocksNamed("GantrySet")))
            {
                var set = new GantrySet { Name = Text(block, "Name") ?? "Set " + (sets.Count + 1) };
                // Style is a hexadecimal flag word (00000001, 00000002).
                if (int.TryParse(Text(block, "Style"), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var style)) set.Style = style;
                var separation = Number(block, "Separation");
                if (separation > 0) set.Separation = Math.Max(5, separation.Value);
                foreach (var entry in block.BlocksNamed("GantryTable").SelectMany(t => t.BlocksNamed("GantryTableEntry")))
                {
                    var file = Text(entry, "Filename");
                    if (!string.IsNullOrWhiteSpace(file))
                        set.Table.Add(new GantryTableEntry { FileName = Path.GetFileName(file.Replace('\\', '/')), Distance = Number(entry, "Distance") ?? 5 });
                }
                set.Table = set.Table.OrderBy(e => e.Distance).ToList();
                if (set.Table.Count > 0) sets.Add(set);
            }
            return sets;
        }

        static string Text(StfBlock block, string name)
        {
            var values = block.Block(name)?.Values.Select(v => v.Raw.Trim('"')).ToList();
            return values == null || values.Count == 0 ? null : string.Join(" ", values);
        }

        static float? Number(StfBlock block, string name)
        {
            var text = Regex.Match(Text(block, name) ?? "", @"^[-+0-9.eE]+").Value;
            return float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : (float?)null;
        }
    }

    /// <summary>The reference inside an auto-placed Gantry block: which run placed it.</summary>
    public sealed class GantryTag : IEquatable<GantryTag>
    {
        const string Mark = "ORE gantry";
        /// <summary>Date and time of the run, yyyyMMdd-HHmmss (local).</summary>
        public string Batch = "";
        /// <summary>track, tile or all.</summary>
        public string Area = "";
        public string Set = "";

        public static GantryTag New(string area, string set) => new GantryTag
        {
            Batch = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture),
            Area = area,
            // Quotes and brackets would confuse other readers of the .w file.
            Set = Regex.Replace(set ?? "", "[\"()\\r\\n\\t]", " ").Trim(),
        };

        public string Text => (Mark + " " + Batch + " " + Area + " " + Set).TrimEnd();

        static readonly Regex Block = new Regex(@"[ \t]*\bComment\s*\(\s*""" + Mark + @" (\d{8}-\d{6}) (\w+) ?([^""]*)""\s*\)[ \t]*(\r?\n)?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>The reference in a .w block's text, or null.</summary>
        public static GantryTag Find(string blockText)
        {
            var m = Block.Match(blockText ?? "");
            return m.Success ? new GantryTag { Batch = m.Groups[1].Value, Area = m.Groups[2].Value.ToLowerInvariant(), Set = m.Groups[3].Value.Trim() } : null;
        }

        /// <summary>The block text with the reference in front of its Position. It must never be the last field: Open Rails
        /// skips a comment and at once expects another field, so a comment before the closing bracket loses the object.</summary>
        public string AddTo(string blockText)
        {
            var at = Regex.Match(blockText, @"[ \t]*\bPosition\s*\(", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!at.Success) throw new InvalidDataException("the gantry block has no Position");
            return blockText.Substring(0, at.Index) + "\t\tComment ( \"" + Text + "\" )\r\n" + blockText.Substring(at.Index);
        }

        /// <summary>The block text without the reference (a pasted copy is not part of the run).</summary>
        public static string Remove(string blockText) => blockText == null ? null : Block.Replace(blockText, "");

        /// <summary>For lists: "2026-12-22 18:15".</summary>
        public string When => DateTime.TryParseExact(Batch, "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
            ? t.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) : Batch;

        public bool Equals(GantryTag other) => other != null && Text.Equals(other.Text, StringComparison.OrdinalIgnoreCase);
        public override bool Equals(object obj) => Equals(obj as GantryTag);
        public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(Text);
    }

    /// <summary>Height and side offset of each gantry shape, for this route.</summary>
    public sealed class GantryShapes
    {
        public const string Section = "Gantries";
        /// <summary>Metres above rail level, and metres to the right of the tracks' middle (seen the way the shape faces).</summary>
        public struct Offset { public float Height, Side; }
        readonly Dictionary<string, Offset> Offsets = new Dictionary<string, Offset>(StringComparer.OrdinalIgnoreCase);

        public Offset this[string fileName]
        {
            get => Offsets.TryGetValue(fileName, out var o) ? o : default;
            set => Offsets[fileName] = value;
        }

        public static GantryShapes Read(string routePath)
        {
            var shapes = new GantryShapes();
            foreach (var line in RoutePreferences.Read(routePath).Get(Section))
            {
                var equals = line.LastIndexOf('=');
                if (equals <= 0) continue;
                var v = line.Substring(equals + 1).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(t => float.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : 0).ToList();
                shapes[line.Substring(0, equals).Trim()] = new Offset { Height = v.ElementAtOrDefault(0), Side = v.ElementAtOrDefault(1) };
            }
            return shapes;
        }

        public void Write(string routePath) => RoutePreferences.Update(routePath, prefs => prefs.Set(Section,
            Offsets.Where(o => o.Value.Height != 0 || o.Value.Side != 0).OrderBy(o => o.Key, StringComparer.OrdinalIgnoreCase)
                .Select(o => string.Format(CultureInfo.InvariantCulture, "{0} = {1:0.###} {2:0.###}", o.Key, o.Value.Height, o.Value.Side))));
    }
}
