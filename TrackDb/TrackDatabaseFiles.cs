// ORE - Other Route Editor
// File: TrackDb/TrackDatabaseFiles.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-16 18:42 UTC  Created. Loads and saves a route's track database (.tdb), road database (.rdb) and their
//                         item tables (.tit, .rit) through StfDocument, so nothing ORE does not understand is lost.
//                         Save() backs each original up beside it as "<name>.YYYYMMDD-HHMM.bak" first (same rule as
//                         WorldFileWriter). RoundTripTest() checks a route's files without touching them: it writes
//                         exact and MSTS-layout copies to a test folder and compares them with the originals.
//   2026-12-23 11:16 UTC  User: backups go through BackupStore (Settings > Cleanup > Backup folder).
//   2026-12-23 11:17 UTC  Debug output hooks (DebugLog).
//   2026-12-23 11:31 UTC  T1: asks RouteAccess first (read-only route).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace ORE.TrackDb
{
    public sealed class TrackDatabaseFiles
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>The database files ORE handles, by extension.</summary>
        public static readonly string[] Extensions = { ".tdb", ".rdb", ".tit", ".rit" };

        public string RoutePath { get; private set; }
        /// <summary>Loaded files by full path.</summary>
        public readonly Dictionary<string, StfDocument> Files = new Dictionary<string, StfDocument>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Files that could not be read, with the reason.</summary>
        public readonly List<string> Problems = new List<string>();

        /// <summary>The route's database file paths: files named after the .trk file first, then any other match.</summary>
        public static List<string> FindFiles(string routePath)
        {
            var result = new List<string>();
            foreach (var ext in Extensions)
            {
                try
                {
                    result.AddRange(Directory.GetFiles(routePath, "*" + ext).Where(f => string.Equals(Path.GetExtension(f), ext, StringComparison.OrdinalIgnoreCase)));
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return result;
        }

        public static TrackDatabaseFiles Load(string routePath)
        {
            var db = new TrackDatabaseFiles { RoutePath = routePath };
            foreach (var path in FindFiles(routePath))
            {
                try
                {
                    db.Files[path] = StfDocument.FromBytes(File.ReadAllBytes(path));
                }
                catch (Exception error)
                {
                    db.Problems.Add(Path.GetFileName(path) + ": " + error.Message);
                }
            }
            return db;
        }

        /// <summary>The loaded document for an extension (".tdb", ".rdb", ...), or null.</summary>
        public StfDocument Get(string extension) =>
            Files.Where(f => string.Equals(Path.GetExtension(f.Key), extension, StringComparison.OrdinalIgnoreCase)).Select(f => f.Value).FirstOrDefault();

        /// <summary>Write the given files (all loaded files when null). Each original is backed up first; a file is only
        /// written when its text changed. canonical = true writes the MSTS layout instead of the original layout.</summary>
        public List<string> Save(IEnumerable<string> paths = null, bool canonical = false)
        {
            var problems = new List<string>();
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmm", Inv);
            foreach (var path in (paths ?? Files.Keys).ToList())
            {
                if (!Files.TryGetValue(path, out var doc)) continue;
                try
                {
                    var text = canonical ? doc.ToCanonicalText() : doc.ToText();
                    var bytes = doc.Encode(text);
                    if (File.Exists(path) && File.ReadAllBytes(path).SequenceEqual(bytes))
                        continue;
                    if (File.Exists(path))
                        Backup(path, stamp);
                    WriteReplacing(path, bytes);
                }
                catch (Exception error)
                {
                    problems.Add(Path.GetFileName(path) + ": " + error.Message);
                }
            }
            return problems;
        }

        /// <summary>Copy path to "path.YYYYMMDD-HHMM.bak"; several saves in the same minute keep the first copy.</summary>
        public static string Backup(string path, string stamp)
        {
            return ORE.Formats.BackupStore.Copy(path, ORE.Formats.RouteFileRules.BackupName(path, stamp)).Backup;
        }

        /// <summary>Write through a temporary file so a failed write never leaves half a file.</summary>
        static void WriteReplacing(string path, byte[] bytes)
        {
            if (DebugLog.On) DebugLog.Write("file", "write " + path + ", " + bytes.Length + " bytes");
            ORE.Formats.RouteAccess.Demand(path);
            var temp = path + ".oretmp";
            File.WriteAllBytes(temp, bytes);
            if (File.Exists(path))
                File.Replace(temp, path, null);
            else
                File.Move(temp, path);
        }

        // ---------------------------------------------------------------- round-trip test

        public sealed class FileCheck
        {
            public string Name;
            public long Bytes;
            public int Tokens;
            public int TrackNodes = -1;
            public int TrItems = -1;
            /// <summary>Written back exactly as read, byte for byte.</summary>
            public bool ExactSame;
            /// <summary>Written in MSTS layout and read again, the data is the same.</summary>
            public bool CanonicalSame;
            public string Problem;
            public bool Ok => Problem == null && ExactSame && CanonicalSame;
        }

        /// <summary>Check every database file of a route. The route is not changed: copies go to outputFolder (a
        /// "ORE round-trip" folder under the user's temp folder when null).</summary>
        public static List<FileCheck> RoundTripTest(string routePath, string outputFolder = null)
        {
            outputFolder = outputFolder ?? Path.Combine(Path.GetTempPath(), "ORE round-trip", new DirectoryInfo(routePath).Name);
            Directory.CreateDirectory(outputFolder);
            var results = new List<FileCheck>();
            foreach (var path in FindFiles(routePath))
            {
                var check = new FileCheck { Name = Path.GetFileName(path) };
                results.Add(check);
                try
                {
                    var original = File.ReadAllBytes(path);
                    check.Bytes = original.Length;
                    var doc = StfDocument.FromBytes(original);
                    check.Tokens = doc.TokenList().Count;
                    Count(doc, check);

                    var exact = doc.Encode(doc.ToText());
                    File.WriteAllBytes(Path.Combine(outputFolder, check.Name), exact);
                    check.ExactSame = exact.SequenceEqual(original);

                    var canonicalText = doc.ToCanonicalText();
                    var canonicalBytes = doc.Encode(canonicalText);
                    File.WriteAllBytes(Path.Combine(outputFolder, Path.GetFileNameWithoutExtension(check.Name) + ".msts" + Path.GetExtension(check.Name)), canonicalBytes);
                    var reread = StfDocument.FromBytes(canonicalBytes);
                    var diff = StfDocument.FirstDifference(doc, reread);
                    check.CanonicalSame = diff == null;
                    if (!check.ExactSame)
                        check.Problem = "exact copy differs from the original";
                    else if (diff != null)
                        check.Problem = "MSTS-layout copy differs: " + diff;
                }
                catch (Exception error)
                {
                    check.Problem = error.Message;
                }
            }
            return results;
        }

        static void Count(StfDocument doc, FileCheck check)
        {
            var trackDb = doc.Block("TrackDB");
            var nodes = trackDb?.Block("TrackNodes");
            if (nodes != null) check.TrackNodes = nodes.BlocksNamed("TrackNode").Count();
            var items = trackDb?.Block("TrItemTable") ?? doc.Block("TrItemTable");
            if (items != null) check.TrItems = items.Blocks.Count();
        }

        /// <summary>Plain-text report of a round-trip test.</summary>
        public static string Report(string routePath, List<FileCheck> results, string outputFolder = null)
        {
            outputFolder = outputFolder ?? Path.Combine(Path.GetTempPath(), "ORE round-trip", new DirectoryInfo(routePath).Name);
            var sb = new StringBuilder();
            if (results.Count == 0)
            {
                sb.AppendLine("No .tdb, .rdb, .tit or .rit files found in " + routePath);
                return sb.ToString();
            }
            sb.AppendLine(results.All(r => r.Ok) ? "All track database files passed the round-trip test." : "Some files did not pass the round-trip test.");
            sb.AppendLine();
            foreach (var r in results)
            {
                sb.Append(r.Ok ? "OK      " : "FAILED  ").Append(r.Name).Append("  ").Append(r.Bytes.ToString("N0", Inv)).Append(" bytes, ").Append(r.Tokens.ToString("N0", Inv)).Append(" tokens");
                if (r.TrackNodes >= 0) sb.Append(", ").Append(r.TrackNodes).Append(" track nodes");
                if (r.TrItems >= 0) sb.Append(", ").Append(r.TrItems).Append(" items");
                sb.AppendLine();
                if (r.Problem != null) sb.Append("        ").AppendLine(r.Problem);
            }
            sb.AppendLine();
            sb.AppendLine("The route was not changed. Copies were written to:");
            sb.AppendLine(outputFolder);
            return sb.ToString();
        }
    }
}
