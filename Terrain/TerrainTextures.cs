// ORE - Other Route Editor
// File: Terrain/TerrainTextures.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-22 18:48 UTC  Created (user: browse other folders for a terrain texture and keep a copy in the route). Terrain
//                         textures live in route\TERRTEX (Open Rails: Helpers.GetTerrainTextureFile); a copy also
//                         brings the same texture from the source's Snow, Spring and Autumn folders. Nothing in the route
//                         is ever overwritten. Open Rails takes a .dds before an .ace of the same name, so the two count
//                         as one name here.
//   2026-12-22 21:19 UTC  Merged paint textures are not offered to paint with.
//   2026-12-23 11:31 UTC  T1: asks RouteAccess first (read-only route).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ORE.Terrain
{
    public enum TextureState { InRoute, New, Same, Clash, Bad }

    public static class TerrainTextures
    {
        public static readonly string[] Extensions = { ".ace", ".dds", ".png" };
        /// <summary>Folders under TERRTEX that Open Rails takes the seasonal version from.</summary>
        static readonly string[] Seasons = { "Snow", "Spring", "Autumn" };

        /// <summary>The route's TERRTEX folder whatever its case (made by Copy when there is none).</summary>
        public static string Folder(string routePath) => SubFolder(routePath, "TERRTEX") ?? Path.Combine(routePath, "TERRTEX");

        /// <summary>File names in TERRTEX that can be a terrain texture.</summary>
        public static List<string> Names(string routePath)
        {
            var folder = Folder(routePath);
            return !Directory.Exists(folder) ? new List<string>() : Directory.GetFiles(folder).Where(f => IsTexture(f) && !TerrainPaintMerge.IsMerged(f)).Select(Path.GetFileName)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>The file Open Rails draws for a texture name in TERRTEX (base season; .dds before .ace), or null when missing.</summary>
        public static string FileOf(string routePath, string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var folder = Folder(routePath);
            foreach (var part in (Path.GetDirectoryName(name) ?? "").Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries))
                folder = SubFolder(folder, part) ?? Path.Combine(folder, part);
            return Find(folder, Path.GetFileName(name));
        }

        /// <summary>What choosing this file means: already in TERRTEX, new, the same file is there, or another file has its name.
        /// name = the name to use in the route (Clash: a free name for a copy).</summary>
        public static TextureState Check(string routePath, string source, out string name, out string problem)
        {
            problem = null;
            name = Path.GetFileName(source);
            if (!File.Exists(source)) { problem = "file not found: " + source; return TextureState.Bad; }
            problem = ProblemOf(source);
            if (problem != null) return TextureState.Bad;
            var folder = Path.GetFullPath(Folder(routePath)).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var full = Path.GetFullPath(source);
            if (full.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
            {
                name = full.Substring(folder.Length).Replace('\\', '/');
                return TextureState.InRoute;
            }
            var there = Find(folder, name);
            if (there == null) return TextureState.New;
            if (string.Equals(Path.GetFileName(there), name, StringComparison.OrdinalIgnoreCase) && SameBytes(there, source)) return TextureState.Same;
            var stem = Path.GetFileNameWithoutExtension(name);
            var ext = Path.GetExtension(name);
            var n = 2;
            while (Find(folder, stem + "-" + n + ext) != null) n++;
            name = stem + "-" + n + ext;
            return TextureState.Clash;
        }

        /// <summary>Copies a texture into TERRTEX under this name, with its Snow / Spring / Autumn versions. Returns the
        /// files made, relative to TERRTEX. Existing files are kept.</summary>
        public static List<string> Copy(string routePath, string source, string name)
        {
            var made = new List<string>();
            var folder = Folder(routePath);
            ORE.Formats.RouteAccess.Demand(Path.Combine(folder, name));
            Directory.CreateDirectory(folder);
            if (Find(folder, name) != null) throw new IOException(name + " is already in TERRTEX");
            File.Copy(source, Path.Combine(folder, name), false);
            made.Add(name);
            var from = Path.GetDirectoryName(Path.GetFullPath(source));
            foreach (var season in Seasons)
            {
                var sourceFolder = SubFolder(from, season);
                var file = sourceFolder == null ? null : Find(sourceFolder, Path.GetFileName(source));
                if (file == null || ProblemOf(file) != null) continue;
                var target = SubFolder(folder, season) ?? Path.Combine(folder, season);
                var targetName = Path.GetFileNameWithoutExtension(name) + Path.GetExtension(file);
                if (Find(target, targetName) != null) continue;
                Directory.CreateDirectory(target);
                File.Copy(file, Path.Combine(target, targetName), false);
                made.Add(Path.GetFileName(target) + "/" + targetName);
            }
            return made;
        }

        static bool IsTexture(string file) => Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase);

        /// <summary>Why a file can't be a terrain texture (its type, or contents of another type), or null.</summary>
        static string ProblemOf(string file)
        {
            var name = Path.GetFileName(file);
            if (!IsTexture(file)) return name + ": terrain textures are .ace, .dds or .png files";
            var head = new byte[8];
            int n;
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) n = stream.Read(head, 0, 8);
            var text = System.Text.Encoding.ASCII.GetString(head, 0, n);
            var ok = Path.GetExtension(file).ToLowerInvariant() switch
            {
                ".ace" => text.StartsWith("SIMISA@", StringComparison.Ordinal),
                ".dds" => text.StartsWith("DDS ", StringComparison.Ordinal),
                _ => n == 8 && head[0] == 0x89 && text.Substring(1, 3) == "PNG",
            };
            return ok ? null : name + " is not a valid " + Path.GetExtension(file).ToLowerInvariant() + " file";
        }

        /// <summary>The file with this name; .dds and .ace stand in for each other, .dds first.</summary>
        static string Find(string folder, string name)
        {
            var ext = Path.GetExtension(name);
            if (!ext.Equals(".ace", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".dds", StringComparison.OrdinalIgnoreCase))
                return TerrainTile.FindFile(folder, name);
            return TerrainTile.FindFile(folder, Path.ChangeExtension(name, ".dds")) ?? TerrainTile.FindFile(folder, Path.ChangeExtension(name, ".ace"));
        }

        static string SubFolder(string parent, string name) => !Directory.Exists(parent) ? null
            : Directory.GetDirectories(parent).FirstOrDefault(d => string.Equals(Path.GetFileName(d), name, StringComparison.OrdinalIgnoreCase));

        static bool SameBytes(string a, string b) => new FileInfo(a).Length == new FileInfo(b).Length && File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));
    }
}
