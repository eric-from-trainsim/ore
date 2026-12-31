// ORE - Other Route Editor
// File: Viewport/TrackShapeName.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-31 04:47 UTC  Created. User: the file name of track can be a shape in the route's SHAPES folder. Open Rails and MSTS look for the
//                         FileName of track in GLOBAL\SHAPES, so one in the route is written with the way there: ../../ROUTES/route/SHAPES/name.s

using System;
using System.IO;
using System.Linq;
using ORE.Formats;

namespace ORE
{
    /// <summary>The FileName a track piece gets for a shape file.</summary>
    public static class TrackShapeName
    {
        /// <summary>typed = a file name, a name with the way from GLOBAL\SHAPES, or a whole path. A bare name is looked up in the route's
        /// SHAPES first, then in GLOBAL\SHAPES. Returns null with the reason when there is no such file.</summary>
        public static string Resolve(string typed, string routePath, out string problem)
        {
            problem = null;
            typed = (typed ?? "").Trim().Trim('"').Trim();
            if (typed.Length == 0) { problem = "a shape name is needed"; return null; }
            if (typed.IndexOfAny(new[] { '"', '<', '>', '|', '*', '?', '(', ')' }) >= 0) { problem = "that can't be a file name"; return null; }
            if (!typed.EndsWith(".s", StringComparison.OrdinalIgnoreCase)) typed += ".s";
            var global = MstsReferenceStore.GlobalShapesFolder(routePath);
            var own = MstsReferenceStore.ShapesFolder(routePath);
            if (global == null) { problem = "GLOBAL\\SHAPES not found"; return null; }
            string file;
            if (typed.IndexOfAny(new[] { '/', '\\', ':' }) < 0)
            {
                file = FileIn(own, typed) ?? FileIn(global, typed);
                if (file == null) problem = typed + " is not in the route's SHAPES or in GLOBAL\\SHAPES";
            }
            else
            {
                try { file = Path.GetFullPath(Path.Combine(global, typed)); }
                catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException) { file = null; }
                file = file == null ? null : FileIn(Path.GetDirectoryName(file), Path.GetFileName(file));
                if (file == null) problem = typed + " not found";
            }
            if (file == null) return null;
            var name = Path.GetRelativePath(global, file).Replace('\\', '/');
            if (Path.IsPathRooted(name)) { problem = "the shape is on another drive than GLOBAL\\SHAPES"; return null; }
            return name;
        }

        /// <summary>The file as it is spelled in the folder, or null.</summary>
        static string FileIn(string folder, string name) =>
            folder != null && Directory.Exists(folder) ? Directory.EnumerateFiles(folder, name).FirstOrDefault(f => Path.GetFileName(f).Equals(name, StringComparison.OrdinalIgnoreCase)) : null;
    }
}
