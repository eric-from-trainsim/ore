// ORE - Other Route Editor
// File: Viewport/WorldFileFacts.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-30 04:48 UTC  Created. What the clean-up of tsection.dat and of tiles has to know about each .w file: how many objects it has, whether
//                         there is track, and every section and shape number written in it.
//   2026-12-30 05:50 UTC  OfTile: a .w file without a tile's name is no tile.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using ORE.TrackDb;
using Orts.Viewer3D;

namespace ORE
{
    public sealed class WorldFileFacts
    {
        public string Path;
        public int X, Z;
        /// <summary>The name is that of a tile. False for templates and copies (blank.w): they are read, but belong to no tile.</summary>
        public bool OfTile;
        public long Size;
        public int Objects;
        public bool Track, Road;
        /// <summary>SectionIdx numbers: track shapes, and the paths of dynamic track.</summary>
        public readonly HashSet<uint> Shapes = new HashSet<uint>();
        /// <summary>The sections of dynamic track.</summary>
        public readonly HashSet<uint> Sections = new HashSet<uint>();

        static readonly Regex ShapeNumber = new Regex(@"\bSectionIdx\s*\(\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex SectionNumber = new Regex(@"\bSectionCurve\s*\(\s*\d+\s*\)\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex SectionWord = new Regex(@"\bSectionCurve\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly HashSet<string> NoObjects = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Tr_Watermark", "VDbIdCount", "ViewDbSphere" };

        /// <summary>The numbers in the text of a .w file or of one object.</summary>
        public static void Numbers(string text, ISet<uint> shapes, ISet<uint> sections)
        {
            foreach (Match m in ShapeNumber.Matches(text)) if (uint.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id)) shapes.Add(id);
            var found = 0;
            foreach (Match m in SectionNumber.Matches(text)) { found++; if (uint.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id)) sections.Add(id); }
            if (found != SectionWord.Matches(text).Count) throw new InvalidDataException("dynamic track whose section numbers can't be read");
        }

        /// <summary>Throws when the file can't be read or understood.</summary>
        public static WorldFileFacts Read(string path, Func<uint, bool> isRoad)
        {
            var bytes = File.ReadAllBytes(path);
            if (!WorldFileWriter.TryDecode(bytes, out var text, out _, out var why)) throw new InvalidDataException(why);
            var facts = new WorldFileFacts { Path = path, Size = bytes.Length };
            facts.OfTile = TrackPieces.TileOf(path, out facts.X, out facts.Z) && System.IO.Path.GetFileName(path).Equals(TrackPieces.WorldFileName(facts.X, facts.Z), StringComparison.OrdinalIgnoreCase);
            var world = WorldFileWriter.Children(text, 0, text.Length).FirstOrDefault(b => b.Name.Equals("Tr_Worldfile", StringComparison.OrdinalIgnoreCase));
            if (world == null) throw new InvalidDataException("no Tr_Worldfile in it");
            if (world.Close >= text.Length || text[world.Close] != ')') throw new InvalidDataException("the file ends too early");
            Numbers(text, facts.Shapes, facts.Sections);
            foreach (var block in WorldFileWriter.Children(text, world.Open + 1, world.Close))
            {
                if (NoObjects.Contains(block.Name)) continue;
                facts.Objects++;
                if (block.Name.Equals("Dyntrack", StringComparison.OrdinalIgnoreCase)) facts.Track = true;
                else if (block.Name.Equals("TrackObj", StringComparison.OrdinalIgnoreCase))
                {
                    var m = ShapeNumber.Match(text, block.Open, block.Close - block.Open);
                    if (m.Success && uint.TryParse(m.Groups[1].Value, out var id) && isRoad(id)) facts.Road = true; else facts.Track = true;
                }
            }
            return facts;
        }

        /// <summary>A .w file on disk without any object. False when it can't be read.</summary>
        public static bool IsEmpty(string path)
        {
            try { return Read(path, id => false).Objects == 0; }
            catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException) { return false; }
        }

        static readonly Regex SoundWord = new Regex(@"\bSound(source|region)\s*\(", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>Tiles whose files on disk hold an object or a sound. A file that is online only is not fetched for this, and one that can't be read counts as having objects.</summary>
        public static HashSet<(int X, int Z)> TilesWithObjects(string routePath)
        {
            var found = new HashSet<(int X, int Z)>();
            var world = FilesOf(routePath, true);
            var sounds = world.Select(System.IO.Path.GetDirectoryName).Distinct().SelectMany(Directory.EnumerateFiles).Where(f => System.IO.Path.GetExtension(f).Equals(".ws", StringComparison.OrdinalIgnoreCase));
            Parallel.ForEach(world.Concat(sounds).ToList(), new ParallelOptions { MaxDegreeOfParallelism = 4 }, file =>
            {
                var sound = file.EndsWith("s", StringComparison.OrdinalIgnoreCase);
                var name = sound ? file.Substring(0, file.Length - 1) : file;
                if (!TrackPieces.TileOf(name, out var x, out var z) || !System.IO.Path.GetFileName(name).Equals(TrackPieces.WorldFileName(x, z), StringComparison.OrdinalIgnoreCase)) return;
                if (!OnlineFiles.IsOnlineOnly(new FileInfo(file)) && (sound ? NoSounds(file) : IsEmpty(file))) return;
                lock (found) found.Add((x, z));
            });
            return found;
        }

        static bool NoSounds(string path)
        {
            try { return WorldFileWriter.TryDecode(File.ReadAllBytes(path), out var text, out _, out _) && !SoundWord.IsMatch(text); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; }
        }

        /// <summary>The route's .w files, those with additions for Open Rails (WORLD\OpenRails) too.</summary>
        public static List<string> FilesOf(string routePath, bool additions)
        {
            string Folder(string parent, string name) => parent != null && Directory.Exists(parent) ? Directory.GetDirectories(parent).FirstOrDefault(d => string.Equals(System.IO.Path.GetFileName(d), name, StringComparison.OrdinalIgnoreCase)) : null;
            var world = Folder(routePath, "WORLD");
            return new[] { world, additions ? Folder(world, "OpenRails") : null }.Where(f => f != null).SelectMany(Directory.EnumerateFiles)
                .Where(f => System.IO.Path.GetExtension(f).Equals(".w", StringComparison.OrdinalIgnoreCase)).ToList();
        }

        /// <summary>Reads every .w file, several at a time. problems = the files that could not be read.</summary>
        public static List<WorldFileFacts> ReadRoute(string routePath, Func<uint, bool> isRoad, List<string> problems)
        {
            var files = FilesOf(routePath, true);
            WorkProgress.Step("Reading the world files", 0, 1, files.Count);
            var found = new List<WorldFileFacts>();
            var done = 0;
            var work = Task.Run(() => Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = 4 }, file =>
            {
                try { var facts = Read(file, isRoad); lock (found) found.Add(facts); }
                catch (Exception e) { lock (problems) problems.Add(System.IO.Path.GetFileName(file) + ": " + e.Message); }
                Interlocked.Increment(ref done);
            }));
            while (!work.Wait(50)) WorkProgress.At(Volatile.Read(ref done));
            return found;
        }
    }
}
