// ORE - Other Route Editor
// File: Formats/Core/ForestTypes.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-29 02:37 UTC  Taken out of Osm/OsmForests.cs. User: the entries of forests.dat are in the object list as class "(forest)" and can
//                         be placed as forest objects.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ORE.Formats
{
    /// <summary>An entry of forests.dat.</summary>
    public sealed class ForestType
    {
        public string Name, Texture;
        public float Width, Height, ScaleMin, ScaleMax;
        /// <summary>Told by the names only: forests.dat does not say what a tree is.</summary>
        public bool Conifer => Regex.IsMatch(Name + " " + Texture, "pine|spruce|conifer|cedar|hemlock|larch|tamarack|juniper|needle|evergreen|\\bfir|[a-z]fir\\b|kiefer|fichte|tanne", RegexOptions.IgnoreCase);
        /// <summary>Bushes and weeds, not for a wood.</summary>
        public bool Low => Height * ScaleMax < 7;
    }

    public static class ForestTypes
    {
        /// <summary>The entries of the route's forests.dat; empty without one.</summary>
        public static List<ForestType> Read(string routePath)
        {
            var list = new List<ForestType>();
            var path = Directory.Exists(routePath) ? Directory.GetFiles(routePath).FirstOrDefault(f => Path.GetFileName(f).Equals("forests.dat", StringComparison.OrdinalIgnoreCase)) : null;
            if (path == null) return list;
            string text;
            using (var reader = new StreamReader(path, System.Text.Encoding.Default, true)) text = reader.ReadToEnd();
            foreach (Match m in Regex.Matches(text, "\\bForest\\s*\\(\\s*(\"[^\"]*\"|\\S+)\\s+(\"[^\"]*\"|\\S+)\\s+([-+\\d.eE]+)f?\\s+([-+\\d.eE]+)f?\\s+([-+\\d.eE]+)f?\\s+([-+\\d.eE]+)f?\\s*\\)", RegexOptions.IgnoreCase))
            {
                float F(int i) => float.TryParse(m.Groups[i].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
                var type = new ForestType { Name = m.Groups[1].Value.Trim('"'), Texture = m.Groups[2].Value.Trim('"'), Width = F(3), Height = F(4), ScaleMin = F(5), ScaleMax = F(6) };
                if (type.Texture.Length > 0 && type.Width > 0 && type.Height > 0 && type.ScaleMax > 0) list.Add(type);
            }
            return list;
        }

        /// <summary>The entries as library entries of class "(forest)". Returns how many.</summary>
        public static int AddTo(ReferenceLibrary library, string routePath)
        {
            string N(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
            var types = Read(routePath);
            var textures = Directory.Exists(routePath) ? Directory.GetDirectories(routePath).FirstOrDefault(d => Path.GetFileName(d).Equals("TEXTURES", StringComparison.OrdinalIgnoreCase)) : null;
            var there = new HashSet<string>(textures == null ? new string[0] : Directory.EnumerateFiles(textures).Select(Path.GetFileName).ToArray(), StringComparer.OrdinalIgnoreCase);
            foreach (var type in types)
            {
                var entry = new LibraryEntry { Kind = "Forest", Class = ReferenceLibrary.ForestClass, Description = type.Name, Source = Path.Combine(routePath, "forests.dat") };
                entry.Filenames.Add(type.Texture);
                entry.Extra["TreeSize"] = N(type.Width) + " " + N(type.Height);
                entry.Extra["ScaleRange"] = N(type.ScaleMin) + " " + N(type.ScaleMax);
                library.Entries.Add(entry);
                if (!there.Contains(type.Texture) && !there.Contains(Path.ChangeExtension(type.Texture, ".dds")))
                    library.Problems.Add("forests.dat: " + type.Name + ": " + type.Texture + " is not in the route's TEXTURES folder");
            }
            return types.Count;
        }

        /// <summary>The tree picture of an entry in the route's TEXTURES folder (.dds before .ace, as Open Rails), or null.</summary>
        public static string PictureFile(string routePath, string texture)
        {
            if (string.IsNullOrEmpty(texture) || !Directory.Exists(routePath)) return null;
            var folder = Directory.GetDirectories(routePath).FirstOrDefault(d => Path.GetFileName(d).Equals("TEXTURES", StringComparison.OrdinalIgnoreCase));
            if (folder == null) return null;
            var files = Directory.GetFiles(folder);
            return new[] { Path.ChangeExtension(texture, ".dds"), texture }.Select(n => files.FirstOrDefault(f => Path.GetFileName(f).Equals(n, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(f => f != null);
        }
    }
}
