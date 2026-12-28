// ORE - Other Route Editor
// File: ContentFolder.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-15 17:20 UTC  Created. Required subfolder list and check.
//   2026-12-15 17:22 UTC  Added required file Global\tsection.dat.
//   2026-12-15 17:40 UTC  Added CreateMissingFolders.
//   2026-12-15 23:17 UTC  Renamed: ORE = Other Route Editor.
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-27 22:18 UTC  Testers: ORE asked for a Sounds folder in complete content folders. MSTS and Open Rails read the folder Sound; that is what is asked for now.

using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ORE
{
    /// <summary>
    /// Checks that a parent content folder has the MSTS / Open Rails layout ORE expects.
    /// Starts from the basic check (Routes, Global, Global\tsection.dat) and is
    /// extended with the full list of subfolders ORE needs.
    /// </summary>
    public static class ContentFolder
    {
        /// <summary>Subfolders, relative to the parent content folder, that must exist.</summary>
        public static readonly string[] RequiredSubfolders =
        {
            "Global",
            @"Global\Shapes",
            @"Global\Textures",
            "Sound",
            "Trains",
            @"Trains\Trainset",
            @"Trains\Consists",
            "Routes",
        };

        /// <summary>Files, relative to the parent content folder, that must exist.</summary>
        public static readonly string[] RequiredFiles =
        {
            @"Global\tsection.dat",
        };

        public sealed class ContentCheck
        {
            public string RelativePath { get; }
            public bool IsFile { get; }
            public bool Exists { get; }

            public ContentCheck(string relativePath, bool isFile, bool exists)
            {
                RelativePath = relativePath;
                IsFile = isFile;
                Exists = exists;
            }
        }

        /// <summary>
        /// Returns one entry per required subfolder and file saying whether it exists under
        /// <paramref name="parentFolder"/>. Names are matched case-insensitively (the Windows default).
        /// </summary>
        public static List<ContentCheck> Check(string parentFolder)
        {
            var results = new List<ContentCheck>();
            var parentExists = !string.IsNullOrWhiteSpace(parentFolder) && Directory.Exists(parentFolder);
            foreach (var relative in RequiredSubfolders)
                results.Add(new ContentCheck(relative, false, parentExists && Directory.Exists(Path.Combine(parentFolder, relative))));
            foreach (var relative in RequiredFiles)
                results.Add(new ContentCheck(relative, true, parentExists && File.Exists(Path.Combine(parentFolder, relative))));
            return results;
        }

        /// <summary>
        /// Create every missing required subfolder under <paramref name="parentFolder"/>.
        /// Returns one message per folder that could not be created (empty when all succeeded).
        /// </summary>
        public static List<string> CreateMissingFolders(string parentFolder)
        {
            var failures = new List<string>();
            foreach (var relative in RequiredSubfolders)
            {
                var full = Path.Combine(parentFolder, relative);
                if (Directory.Exists(full))
                    continue;
                try
                {
                    Directory.CreateDirectory(full);
                }
                catch (System.Exception error)
                {
                    failures.Add(relative + ": " + error.Message);
                }
            }
            return failures;
        }

        /// <summary>True when the parent folder exists and every required subfolder and file is present.</summary>
        public static bool IsValid(string parentFolder)
        {
            return Check(parentFolder).All(c => c.Exists);
        }
    }
}
