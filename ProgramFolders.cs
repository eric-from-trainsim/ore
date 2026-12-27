// ORE - Other Route Editor
// File: ProgramFolders.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-23 22:36 UTC  Created (user 2026-12-23: nothing in AppData\Roaming, but in a subfolder of the program; libraries in a
//                         subfolder too). ORE.exe is alone in the program folder, Libraries\ holds the program's own files and
//                         Reference\ KEYS.md and the test script,
//                         UserData\ everything ORE writes for the user: ORE.ini, map services and keys, logs, downloaded
//                         heights and images, thumbnails. Prepare() moves what earlier versions kept elsewhere.
//   2026-12-27 16:01 UTC  UseData: the download program gets the user data folder from ORE.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ORE
{
    /// <summary>Where ORE's own files and the user's files are.</summary>
    public static class ProgramFolders
    {
        public const string LibrariesName = "Libraries";
        public const string UserDataName = "UserData";
        /// <summary>Folders on another drive up to this size are copied at start; larger ones stay where they are.</summary>
        public static long LargestCopy = 200L << 20;

        public static Func<string, string> DriveOf = path => Path.GetPathRoot(Path.GetFullPath(path));

        /// <summary>The folder with ORE.dll, the libraries, Content, Native, Resources and ORE.defaults.ini.</summary>
        public static string Libraries => AppContext.BaseDirectory;

        /// <summary>The folder with ORE.exe.</summary>
        public static string Root { get; } = RootOf(AppContext.BaseDirectory);

        /// <summary>KEYS.md, the beta test script and the notes on experimental functions.</summary>
        public static string Reference => Path.Combine(Root, "Reference");

        /// <summary>Where versions before 2026-12-23 kept their files.</summary>
        public static string Roaming => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Open Rails", "ORE");

        /// <summary>What Prepare did, for the log (the log itself is in UserData, so it can't be written there yet).</summary>
        public static readonly List<string> Notes = new List<string>();

        static Lazy<string> userData = new Lazy<string>(() => Prepare(Root, Roaming, Notes));

        /// <summary>The download program runs from a folder of its own but works with ORE's user data. Before anything else is used.</summary>
        public static void UseData(string folder) => userData = new Lazy<string>(() => folder);

        /// <summary>&lt;program&gt;\UserData, or the old place when the program folder can't be written to (Program Files).</summary>
        public static string UserData => userData.Value;

        public static string RootOf(string libraries)
        {
            var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(libraries));
            return Path.GetFileName(folder).Equals(LibrariesName, StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(folder) : folder;
        }

        /// <summary>Makes UserData and moves the files of earlier versions into it. A file already there is never replaced.</summary>
        public static string Prepare(string root, string roaming, List<string> notes)
        {
            var target = Path.Combine(root, UserDataName);
            try
            {
                Directory.CreateDirectory(target);
                var probe = Path.Combine(target, "write-" + Guid.NewGuid().ToString("N") + ".tmp");
                File.WriteAllText(probe, "");
                File.Delete(probe);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                notes.Add("User data: " + target + " can't be written (" + error.Message + "), using " + roaming);
                target = roaming;
                Directory.CreateDirectory(target);
            }
            MoveFile(Path.Combine(root, "ORE.ini"), Path.Combine(target, "ORE.ini"), notes);
            if (string.Equals(target, roaming, StringComparison.OrdinalIgnoreCase))
                return target;
            foreach (var name in new[] { "ImageryServices.ini", "ImageryKeys.ini" })
                MoveFile(Path.Combine(roaming, name), Path.Combine(target, name), notes);
            foreach (var name in new[] { "Heights", "Imagery", "Thumbnails" })
                MoveFolder(Path.Combine(roaming, name), Path.Combine(target, name), notes);
            RemoveIfEmpty(roaming);
            return target;
        }

        static void MoveFile(string from, string to, List<string> notes)
        {
            if (!File.Exists(from) || File.Exists(to))
                return;
            try
            {
                File.Move(from, to);
                notes.Add("User data: moved " + from + " to " + to);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                notes.Add("User data: " + from + " not moved: " + error.Message);
            }
        }

        static void MoveFolder(string from, string to, List<string> notes)
        {
            if (!Directory.Exists(from) || Directory.Exists(to))
                return;
            try
            {
                if (string.Equals(DriveOf(from), DriveOf(to), StringComparison.OrdinalIgnoreCase))
                {
                    Directory.Move(from, to);
                }
                else
                {
                    // Another drive: copied complete under another name first, so a broken copy is never taken for the real one.
                    var files = new DirectoryInfo(from).GetFiles("*", SearchOption.AllDirectories);
                    if (files.Sum(f => f.Length) > LargestCopy)
                    {
                        notes.Add("User data: " + from + " is large and stays there; it can be moved to " + to + " by hand");
                        return;
                    }
                    var part = to + ".part";
                    if (Directory.Exists(part)) Directory.Delete(part, true);
                    Directory.CreateDirectory(part);
                    foreach (var file in files)
                    {
                        var copy = Path.Combine(part, Path.GetRelativePath(from, file.FullName));
                        Directory.CreateDirectory(Path.GetDirectoryName(copy));
                        file.CopyTo(copy, true);
                    }
                    Directory.Move(part, to);
                    Directory.Delete(from, true);
                }
                notes.Add("User data: moved " + from + " to " + to);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                notes.Add("User data: " + from + " not moved: " + error.Message);
            }
        }

        /// <summary>The Open Rails libraries make an empty Roaming folder named after ORE at every start.</summary>
        public static void RemoveIfEmpty(string folder)
        {
            try
            {
                if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
                    Directory.Delete(folder);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { }
        }
    }
}
