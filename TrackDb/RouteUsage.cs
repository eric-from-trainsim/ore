// ORE - Other Route Editor
// File: TrackDb/RouteUsage.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-28 04:50 UTC  Created. User: a cleanup utility that finds every file of a route that is not used to show and play it, activities
//                         included, with ORE's backups and what a manual cleanup left behind (TERRTEX, .t, .raw), and also the
//                         files that are missing although the route asks for them. This file only reads; nothing is deleted
//                         here (RouteCleanupWindow.cs does that, for the ticked files).
//                         It begins at the .trk and goes on from file to file: world and sound files, shapes, textures, tiles,
//                         environments, sounds, activities, services, paths and consists. A file it does not know the purpose
//                         of is listed apart, never as unused.
//   2026-12-29 14:09 UTC  Track shapes in the route's own SHAPES folder (dynamic switches) count as used.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using ORE.Terrain;
using Orts.Formats.Msts;
using Orts.Viewer3D;
using TerrainTile = ORE.Terrain.TerrainTile;
using TokenID = Orts.Parsers.Msts.TokenID;

namespace ORE.Formats
{
    /// <summary>Why a file is listed. The order is the order of the list.</summary>
    public enum CleanupGroup
    {
        Backups, OtherBackups, TileLeftovers, TilesWithoutWorld, MapPictures, GroundTextures, Shapes, Textures, Sounds, Environments,
        Services, Paths, SecondFormat, Library, Other,
    }

    public sealed class CleanupFile
    {
        public string Path, Relative, Why;
        public long Size;
        public DateTime Time;
        public CleanupGroup Group;
        public bool OnlineOnly;
    }

    public sealed class MissingFile
    {
        /// <summary>Where the route looks for it, from the route folder or the content folder.</summary>
        public string Name;
        public string Kind;
        /// <summary>The first files that ask for it.</summary>
        public readonly List<string> AskedBy = new List<string>();
        public int Times;
    }

    public sealed class RouteUsageResult
    {
        public readonly List<CleanupFile> Files = new List<CleanupFile>();
        public readonly List<MissingFile> Missing = new List<MissingFile>();
        /// <summary>Files that could not be read: what only they use is in the list too.</summary>
        public readonly List<string> Unread = new List<string>();
        public int FilesLooked, FilesUsed;
        public long BytesLooked;
    }

    public sealed class RouteUsage
    {
        public static string Title(CleanupGroup g)
        {
            switch (g)
            {
                case CleanupGroup.Backups: return "Backups made by ORE";
                case CleanupGroup.OtherBackups: return "Other backup files";
                case CleanupGroup.TileLeftovers: return "Left over in TILES: heights and maps whose .t file is gone";
                case CleanupGroup.TilesWithoutWorld: return "Terrain tiles without a .w file (still shown, as ground in the distance)";
                case CleanupGroup.MapPictures: return "Map pictures no terrain tile shows (TERRTEX)";
                case CleanupGroup.GroundTextures: return "Ground textures no terrain tile uses (TERRTEX)";
                case CleanupGroup.Shapes: return "Shapes that are not placed anywhere";
                case CleanupGroup.Textures: return "Textures nothing uses";
                case CleanupGroup.Sounds: return "Sounds nothing plays";
                case CleanupGroup.Environments: return "Environments the .trk doesn't name";
                case CleanupGroup.Services: return "Services and traffic no activity uses";
                case CleanupGroup.Paths: return "Paths no service or timetable uses (Open Rails still offers them to explore the route)";
                case CleanupGroup.SecondFormat: return "Textures there twice: Open Rails takes the .dds, MSTS needs the .ace";
                case CleanupGroup.Library: return "Not placed, but in the editor's library (.ref, signals, forests, gantries, sound list)";
                default: return "Other files (notes, archives, unknown types): the route does not load them as far as ORE knows";
            }
        }

        enum Mark { None, Library, Second, Used }

        readonly string Route, Base;
        readonly CancellationToken Stop;
        readonly Action<string> Progress;
        readonly RouteUsageResult Result = new RouteUsageResult();
        /// <summary>Every file of the route by its path from the route folder, in lower case with \.</summary>
        readonly Dictionary<string, FileInfo> Files = new Dictionary<string, FileInfo>();
        readonly Dictionary<string, Mark> Marks = new Dictionary<string, Mark>();
        readonly Dictionary<string, MissingFile> Missing = new Dictionary<string, MissingFile>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> Done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Folder of the content -> its files, for the look-ups in GLOBAL, SOUND and TRAINS.</summary>
        readonly Dictionary<string, HashSet<string>> Folders = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Second round: what only the editor's library names.</summary>
        bool LibraryRound;

        RouteUsage(string route, string basePath, CancellationToken stop, Action<string> progress)
        {
            Route = Path.GetFullPath(route).TrimEnd('\\', '/'); Base = basePath == null ? Path.GetDirectoryName(Path.GetDirectoryName(Route)) : Path.GetFullPath(basePath);
            Stop = stop; Progress = progress;
        }

        /// <summary>Background thread. basePath = the content folder (with GLOBAL, SOUND, TRAINS).</summary>
        public static RouteUsageResult Look(string route, string basePath, CancellationToken stop, Action<string> progress = null) => new RouteUsage(route, basePath, stop, progress).Run();

        #region Files
        static string Key(string relative)
        {
            var parts = new List<string>();
            foreach (var p in relative.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (p == ".") continue;
                if (p == "..") { if (parts.Count == 0) return null; parts.RemoveAt(parts.Count - 1); }
                else parts.Add(p.Trim());
            }
            return string.Join("\\", parts).ToLowerInvariant();
        }

        bool Has(string relative) => Key(relative) is string k && Files.ContainsKey(k);

        /// <summary>The route needs this file. False when it is not there.</summary>
        bool Use(string relative, bool second = false)
        {
            var key = Key(relative);
            if (key == null || !Files.ContainsKey(key)) return false;
            var mark = second ? Mark.Second : LibraryRound ? Mark.Library : Mark.Used;
            if (!Marks.TryGetValue(key, out var old) || old < mark) Marks[key] = mark;
            return true;
        }

        void UseFolder(string folder)
        {
            var start = folder.ToLowerInvariant() + "\\";
            foreach (var k in Files.Keys.Where(k => k.StartsWith(start) && !IsBackup(k)).ToList()) Use(k);
        }

        /// <summary>A file of the content folder, outside the route.</summary>
        bool InBase(string folder, string name) => !string.IsNullOrWhiteSpace(name) && Exists(Full(Base, folder + "\\" + name));

        /// <summary>A name with ..\ in it that leads out of the route, for example to GLOBAL.</summary>
        string Outside(string relative) => relative.Contains("..") && Full(Route, relative) is string full && Exists(full) ? OnDisk(full) : null;

        static string Full(string start, string relative)
        {
            try { return Path.GetFullPath(Path.Combine(new[] { start }.Concat(relative.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries)).ToArray())); }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException) { return null; }
        }

        bool Exists(string full)
        {
            if (full == null) return false;
            var dir = Path.GetDirectoryName(full);
            if (dir == null) return false;
            if (!Folders.TryGetValue(dir, out var names))
            {
                names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    var real = Real(dir);
                    if (real != null) foreach (var f in Directory.EnumerateFiles(real)) names.Add(Path.GetFileName(f));
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
                Folders[dir] = names;
            }
            return names.Contains(Path.GetFileName(full));
        }

        /// <summary>A folder in any letter case.</summary>
        static string Real(string folder)
        {
            if (Directory.Exists(folder)) return folder;
            var parent = Path.GetDirectoryName(folder);
            if (parent == null || Real(parent) is not string p) return null;
            return Directory.EnumerateDirectories(p).FirstOrDefault(d => Path.GetFileName(d).Equals(Path.GetFileName(folder), StringComparison.OrdinalIgnoreCase));
        }

        string RealInBase(string folder, string name) => InBase(folder, name) ? OnDisk(Full(Base, folder + "\\" + name)) : null;

        static string OnDisk(string full) => File.Exists(full) ? full : Real(Path.GetDirectoryName(full)) is string d ? Directory.EnumerateFiles(d).FirstOrDefault(f => Path.GetFileName(f).Equals(Path.GetFileName(full), StringComparison.OrdinalIgnoreCase)) : null;

        void Miss(string kind, string name, string by)
        {
            if (LibraryRound) return;
            name = name.Replace('/', '\\');
            if (!Missing.TryGetValue(kind + "|" + name, out var m)) Missing[kind + "|" + name] = m = new MissingFile { Kind = kind, Name = name };
            m.Times++;
            if (m.AskedBy.Count < 5 && !m.AskedBy.Contains(by, StringComparer.OrdinalIgnoreCase)) m.AskedBy.Add(by);
        }

        static readonly Regex OreBackup = new Regex(@"\.?\d{8}-\d{4}\.bak$", RegexOptions.IgnoreCase);
        static readonly Regex Backup = new Regex(@"(\.(bak|bk|bk\d|bkp|backup|old|orig|oretmp)|~)$|\.bak\d*$", RegexOptions.IgnoreCase);
        static bool IsBackup(string name) => Backup.IsMatch(name);
        #endregion

        #region Text files
        /// <summary>The text of an MSTS or Open Rails file, packed or not. A binary file gives its texts only.</summary>
        string ReadText(string path)
        {
            var bytes = File.ReadAllBytes(path);
            // Packed: "SIMISA@F", 4 bytes size, "@@@@", zlib; the first two in one or two bytes a letter.
            for (var wide = 0; wide < 2; wide++)
            {
                var head = wide == 0 ? "SIMISA@F" : "S\0I\0M\0I\0S\0A\0@\0F\0";
                var from = wide == 0 ? 0 : 2;
                if (bytes.Length < 40 || Encoding.Latin1.GetString(bytes, from, head.Length) != head) continue;
                var at = wide == 0 ? 16 : 34;
                using (var zip = new DeflateStream(new MemoryStream(bytes, at + 2, bytes.Length - at - 2), CompressionMode.Decompress))
                using (var all = new MemoryStream()) { zip.CopyTo(all); bytes = all.ToArray(); }
                break;
            }
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            if (bytes.Take(400).Count(b => b == 0) > Math.Min(bytes.Length, 400) / 4) return Encoding.Unicode.GetString(bytes, 0, bytes.Length & ~1);
            return Encoding.Latin1.GetString(bytes);
        }

        /// <summary>Goes through a text file of blocks: value(blocks round it, outermost first and in lower case; the value; its place in the block).
        /// Comments (Comment, Skip, names with # or _ in front) are left out, as in Open Rails.</summary>
        internal static void Walk(string text, Action<List<string>, string, int> value, Action<List<string>> closed = null)
        {
            var at = text.StartsWith("SIMISA", StringComparison.OrdinalIgnoreCase) ? Math.Max(0, text.IndexOf('\n')) : 0;
            var blocks = new List<string>();
            var counts = new Stack<int>();
            var count = 0;
            var skip = -1;
            string held = null;
            void Give() { if (held != null && skip < 0) value(blocks, held, count++); held = null; }
            while (at < text.Length)
            {
                var c = text[at];
                if (char.IsWhiteSpace(c) || c == ',') { at++; continue; }
                if (c == '(')
                {
                    var name = (held ?? "").ToLowerInvariant();
                    held = null;
                    if (skip < 0 && (name == "comment" || name == "skip" || name.StartsWith("#") || name.StartsWith("_"))) skip = blocks.Count;
                    blocks.Add(name); counts.Push(count); count = 0;
                    at++; continue;
                }
                if (c == ')')
                {
                    Give();
                    if (blocks.Count > 0)
                    {
                        if (skip < 0) closed?.Invoke(blocks);
                        blocks.RemoveAt(blocks.Count - 1); count = counts.Pop();
                        if (skip >= blocks.Count) skip = -1;
                    }
                    at++; continue;
                }
                Give();
                if (c == '"')
                {
                    var word = new StringBuilder();
                    while (true)
                    {
                        at++;
                        while (at < text.Length && text[at] != '"') { if (text[at] == '\\' && at + 1 < text.Length && text[at + 1] == '"') at++; word.Append(text[at++]); }
                        at++;
                        var next = at;
                        while (next < text.Length && char.IsWhiteSpace(text[next])) next++;
                        if (next >= text.Length || text[next] != '+') break;
                        next++;
                        while (next < text.Length && char.IsWhiteSpace(text[next])) next++;
                        if (next >= text.Length || text[next] != '"') break;
                        at = next;
                    }
                    held = word.ToString();
                }
                else
                {
                    var from = at;
                    while (at < text.Length && !char.IsWhiteSpace(text[at]) && text[at] != '(' && text[at] != ')' && text[at] != '"') at++;
                    held = text.Substring(from, at - from).TrimEnd(',');
                }
            }
            Give();
        }

        /// <summary>Reads a text file of the route once. False when it is not there or could not be read.</summary>
        bool Open(string relative, out string text)
        {
            Stop.ThrowIfCancellationRequested();
            text = null;
            var key = Key(relative);
            if (key == null || !Files.TryGetValue(key, out var file)) return false;
            if (!Done.Add((LibraryRound ? "library|" : "") + key)) return false;
            try { text = ReadText(file.FullName); return true; }
            catch (Exception e) when (!(e is OutOfMemoryException)) { Result.Unread.Add(Relative(file.FullName) + ": " + e.Message); return false; }
        }

        string Relative(string full) => full.Substring(Route.Length + 1);

        static readonly string[] ImageTypes = { ".ace", ".dds", ".png", ".jpg", ".bmp" };
        static string Type(string name) { var dot = name.LastIndexOf('.'); return dot < 0 || name.Length - dot > 12 ? "" : name.Substring(dot).ToLowerInvariant(); }

        /// <summary>Any file name in a text file, by its type.</summary>
        void Name(string value, string by)
        {
            switch (Type(value))
            {
                case ".s": Shape(value, false, by); break;
                case ".ace": case ".dds": case ".png": Texture(value, by); break;
                case ".sms": Sound(value, by); break;
                case ".wav": Wave(value, by); break;
            }
        }

        void Names(string relative, Func<List<string>, string, int, bool> taken = null)
        {
            if (!Open(relative, out var text)) return;
            Walk(text, (blocks, value, n) => { if (taken == null || !taken(blocks, value, n)) Name(value, relative); });
        }
        #endregion

        #region Kinds of files
        readonly ConcurrentDictionary<string, (List<string> Images, string Problem)> ShapeImages = new ConcurrentDictionary<string, (List<string>, string)>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Shapes to read: path, name for messages, library.</summary>
        List<(string Path, string By, bool Library)> Waiting = new List<(string, string, bool)>();

        /// <summary>A track shape named from Global\SHAPES that lies in this route's own SHAPES folder (..\..\ROUTES\route\SHAPES\name.s):
        /// its name there, else null.</summary>
        string InThisRoute(string name)
        {
            if (!name.StartsWith("..", StringComparison.Ordinal)) return null;
            var full = Full(Base, "GLOBAL\\SHAPES\\" + name); var shapes = Full(Route, "SHAPES");
            return full != null && shapes != null && full.StartsWith(shapes + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                ? full.Substring(shapes.Length + 1).Replace('/', '\\') : null;
        }

        void Shape(string name, bool global, string by)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            name = name.Replace('/', '\\').Trim();
            if (global && InThisRoute(name) is string own) { Shape(own, false, by); return; }
            if (global)
            {
                if (!Done.Add("global|" + name))
                {
                    if (Missing.ContainsKey("Shape|GLOBAL\\SHAPES\\" + name)) Miss("Shape", "GLOBAL\\SHAPES\\" + name, by);
                    return;
                }
                var path = RealInBase("GLOBAL\\SHAPES", name);
                if (path == null) { Miss("Shape", "GLOBAL\\SHAPES\\" + name, by); return; }
                Waiting.Add((path, name, LibraryRound));
                return;
            }
            var relative = "SHAPES\\" + name;
            if (!Use(relative))
            {
                var path = Outside(relative);
                if (path == null) Miss("Shape", relative, by);
                else if (Done.Add("global|" + name)) Waiting.Add((path, name, LibraryRound));
                return;
            }
            if (!Done.Add((LibraryRound ? "library|" : "") + "shape|" + Key(relative))) return;
            Use(Path.ChangeExtension(relative, ".sd"));
            Waiting.Add((Files[Key(relative)].FullName, name, LibraryRound));
        }

        /// <summary>Reads the shapes that wait, several at a time, and goes on to their textures and sounds.</summary>
        void ReadShapes()
        {
            while (Waiting.Count > 0)
            {
                var now = Waiting; Waiting = new List<(string, string, bool)>();
                var read = 0;
                Parallel.ForEach(now, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = Stop }, s =>
                {
                    ShapeImages.GetOrAdd(s.Path, path =>
                    {
                        try
                        {
                            if (Type(path) != ".s") // glTF: the files it names
                                return (Regex.Matches(File.ReadAllText(path), "\"uri\"\\s*:\\s*\"([^\"]+)\"").Cast<Match>().Select(m => "gltf|" + Uri.UnescapeDataString(m.Groups[1].Value)).ToList(), null);
                            return (((IEnumerable<string>)new ShapeFile(path, true).shape?.images ?? new string[0]).Where(i => !string.IsNullOrWhiteSpace(i)).Distinct(StringComparer.OrdinalIgnoreCase).ToList(), null);
                        }
                        catch (Exception e) when (!(e is OutOfMemoryException)) { return (new List<string>(), e.Message); }
                    });
                    var n = Interlocked.Increment(ref read);
                    if (n % 50 == 0) Progress?.Invoke("Reading shapes " + n + " of " + now.Count + "...");
                });
                foreach (var (path, by, _) in now)
                {
                    var (images, problem) = ShapeImages[path];
                    if (problem != null) { var text = by + ": " + problem; if (!Result.Unread.Contains(text)) Result.Unread.Add(text); }
                    foreach (var image in images)
                        if (image.StartsWith("gltf|")) Use("SHAPES\\" + Path.GetDirectoryName(by) + "\\" + image.Substring(5));
                        else Texture(image, by);
                    // The .sd can name a sound.
                    try
                    {
                        var sd = Path.ChangeExtension(path, ".sd");
                        if (File.Exists(sd)) Walk(ReadText(sd), (b, v, n) => { if (Type(v) == ".sms") Sound(v, Path.GetFileName(sd)); });
                    }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException) { }
                }
            }
        }

        /// <summary>The files of a texture in a folder of the route: the .dds and .ace, and their season and night versions.</summary>
        bool TextureIn(string folder, string name)
        {
            var found = false;
            foreach (var sub in new[] { "" }.Concat(ObjectImport.Versions))
            {
                var at = folder + "\\" + (sub.Length > 0 ? sub + "\\" : "") + name;
                string dds, ace;
                try { dds = Path.ChangeExtension(at, ".dds"); ace = Path.ChangeExtension(at, ".ace"); } catch (ArgumentException) { return false; }
                var has = Use(dds);
                has |= Use(ace, has); // Open Rails takes the .dds when both are there
                if (Type(name) != ".dds" && Type(name) != ".ace") has |= Use(at);
                if (sub.Length == 0) found = has;
            }
            return found;
        }

        void Texture(string name, string by)
        {
            if (string.IsNullOrWhiteSpace(name) || Type(name).Length == 0) return;
            name = name.Trim();
            if (TextureIn("TEXTURES", name)) return;
            if (InBase("GLOBAL\\TEXTURES", Path.ChangeExtension(name, ".dds")) || InBase("GLOBAL\\TEXTURES", Path.ChangeExtension(name, ".ace"))) return;
            if (Outside("TEXTURES\\" + name) != null) return;
            Miss("Texture", "TEXTURES\\" + name, by);
        }

        void GroundTexture(string name, string by)
        {
            if (!string.IsNullOrWhiteSpace(name) && !TextureIn("TERRTEX", name) && !name.Equals(TerrainShader.FlatDetail, StringComparison.OrdinalIgnoreCase)) Miss("Ground texture", "TERRTEX\\" + name, by);
        }

        void Sound(string name, string by, bool needed = true)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            var relative = "SOUND\\" + name;
            string text;
            if (Use(relative)) { if (!Open(relative, out text)) return; }
            else
            {
                var path = RealInBase("SOUND", name) ?? Outside(relative);
                if (path == null) { if (needed) Miss("Sound", relative, by); return; }
                if (!Done.Add("sms|" + name)) return;
                try { text = ReadText(path); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException) { return; }
            }
            Walk(text, (blocks, value, n) => { if (Type(value) == ".wav") Wave(value, name); });
        }

        void Wave(string name, string by)
        {
            if (!Use("SOUND\\" + name) && !InBase("SOUND", name) && Outside("SOUND\\" + name) == null) Miss("Sound", "SOUND\\" + name, by);
        }

        void PathFile(string name, string by) { if (name.Length > 0 && !Use("PATHS\\" + name + ".pat")) Miss("Path", "PATHS\\" + name + ".pat", by); }

        void Service(string name, string by)
        {
            var relative = "SERVICES\\" + name + ".srv";
            if (!Use(relative)) { Miss("Service", relative, by); return; }
            if (!Open(relative, out var text)) return;
            Walk(text, (blocks, value, n) =>
            {
                if (n != 0 || blocks.Count == 0) return;
                if (blocks[^1] == "pathid") PathFile(value, relative);
                else if (blocks[^1] == "train_config") Consist(value, relative);
            });
        }

        void Consist(string name, string by)
        {
            var path = RealInBase("TRAINS\\CONSISTS", name + ".con");
            if (path == null) { Miss("Consist", "TRAINS\\CONSISTS\\" + name + ".con", by); return; }
            if (!Done.Add("con|" + name)) return;
            try { var cars = new Cars(this, name + ".con"); Walk(ReadText(path), cars.Value); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException) { Result.Unread.Add(name + ".con: " + e.Message); }
        }

        /// <summary>EngineData and WagonData ( name folder ) of a consist or an activity.</summary>
        sealed class Cars
        {
            readonly RouteUsage Usage; readonly string By;
            string Car;
            public Cars(RouteUsage usage, string by) { Usage = usage; By = by; }
            public void Value(List<string> blocks, string value, int n)
            {
                if (blocks.Count == 0 || blocks[^1] != "enginedata" && blocks[^1] != "wagondata") return;
                if (n == 0) { Car = value; return; }
                if (n != 1) return;
                var file = Car + (blocks[^1] == "enginedata" ? ".eng" : ".wag");
                if (!Usage.InBase("TRAINS\\TRAINSET\\" + value, file)) Usage.Miss("Rolling stock", "TRAINS\\TRAINSET\\" + value + "\\" + file, By);
            }
        }

        void Activity(string relative)
        {
            Use(relative);
            if (!Open(relative, out var text)) return;
            var cars = new Cars(this, relative);
            Walk(text, (blocks, value, n) =>
            {
                if (blocks.Count == 0) return;
                cars.Value(blocks, value, n);
                var block = blocks[^1];
                if (n == 0)
                {
                    if (block == "player_service_definition" || block == "service_definition") { Service(value, relative); return; }
                    if (block == "traffic_definition") { Traffic(value, relative); return; }
                    if (block == "pathid") { PathFile(value, relative); return; }
                }
                if (Type(value) == ".sms") Sound(value, relative); else if (Type(value) == ".wav") Wave(value, relative);
            });
        }

        void Traffic(string name, string by)
        {
            var relative = "TRAFFIC\\" + name + ".trf";
            if (!Use(relative)) { Miss("Traffic", relative, by); return; }
            if (!Open(relative, out var text)) return;
            Walk(text, (blocks, value, n) => { if (n == 0 && blocks.Count > 0 && blocks[^1] == "service_definition") Service(value, relative); });
        }
        #endregion

        #region Tiles and world files
        static readonly Regex TextureText = new Regex(@"[^\x00-\x1f""<>|:*?]+\.(ace|dds|png)", RegexOptions.IgnoreCase);

        /// <summary>Every texture a .t file names, also those ORE only keeps for its painting.</summary>
        static HashSet<string> TexturesOf(SimisFile file)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void In(byte[] data)
            {
                if (data == null || data.Length < 10) return;
                for (var shift = 0; shift < 2; shift++)
                    foreach (Match m in TextureText.Matches(Encoding.Unicode.GetString(data, shift, (data.Length - shift) & ~1)))
                    {
                        // The two bytes in front of a text are its length, which can look like a letter.
                        var at = m.Index;
                        var start = shift + at * 2;
                        var name = m.Value;
                        var whole = start >= 2 && BitConverter.ToUInt16(data, start - 2) == name.Length;
                        if (!whole) for (var i = 1; i < name.Length; i++) if (BitConverter.ToUInt16(data, start + i * 2 - 2) == name.Length - i) { name = name.Substring(i); break; }
                        if (name.All(ch => ch >= 32 && ch < 0x2000)) names.Add(name);
                    }
            }
            void Down(SimisBlock b) { In(b.Data); In(b.Prefix); if (b.Children != null) foreach (var c in b.Children) Down(c); }
            Down(file.Block((uint)TokenID.terrain));
            return names;
        }

        /// <summary>"-0123abcd_y.raw" belongs to "-0123abcd", "_0123abc.t" to "_0123abc".</summary>
        static string TileOf(string file)
        {
            var end = file.IndexOfAny(new[] { '_', '.' }, 1);
            return end < 0 ? file : file.Substring(0, end);
        }

        void Tiles(string folder, bool near)
        {
            var tiles = Files.Where(f => f.Key.StartsWith(folder.ToLowerInvariant() + "\\") && Type(f.Key) == ".t").Select(f => f.Value).ToList();
            var bases = new HashSet<string>(tiles.Select(t => Path.GetFileNameWithoutExtension(t.Name)), StringComparer.OrdinalIgnoreCase);
            var read = 0;
            var found = new ConcurrentBag<(string Tile, HashSet<string> Shown, HashSet<string> All, string Problem)>();
            Parallel.ForEach(tiles, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = Stop }, file =>
            {
                try
                {
                    var tile = new TerrainTile(0, 0) { TFile = SimisFile.Read(file.FullName, TerrainTile.Containers) };
                    found.Add((Relative(file.FullName), new HashSet<string>(tile.Shaders().SelectMany(s => s.TexSlots).Select(s => s.File), StringComparer.OrdinalIgnoreCase), TexturesOf(tile.TFile), null));
                }
                catch (Exception e) when (!(e is OutOfMemoryException)) { found.Add((Relative(file.FullName), null, null, e.Message)); }
                var n = Interlocked.Increment(ref read);
                if (n % 100 == 0) Progress?.Invoke("Reading terrain tiles " + n + " of " + tiles.Count + "...");
            });
            foreach (var (tile, shown, all, problem) in found.OrderBy(f => f.Tile))
            {
                if (problem != null) { Result.Unread.Add(tile + ": " + problem); continue; }
                foreach (var t in shown) GroundTexture(t, tile);
                foreach (var t in all) TextureIn("TERRTEX", t);
            }
            foreach (var t in tiles)
            {
                Use(folder + "\\" + t.Name);
                var name = Path.GetFileNameWithoutExtension(t.Name);
                if (!Has(folder + "\\" + name + "_y.raw")) Miss("Terrain heights", folder + "\\" + name + "_y.raw", folder + "\\" + t.Name);
            }
            foreach (var key in Files.Keys.Where(k => k.StartsWith(folder.ToLowerInvariant() + "\\") && !IsBackup(k)).ToList())
            {
                var name = key.Substring(folder.Length + 1);
                var type = Type(name);
                if (type != ".raw" && type != ".pmap") continue;
                if (bases.Contains(TileOf(name))) Use(key);
                else Leftover.Add(key);
            }
            if (!near) return;
            var worlds = new HashSet<(int, int)>();
            foreach (var key in Files.Keys.Where(k => k.StartsWith("world\\") && k.EndsWith(".w"))) if (TrackDb.TrackPieces.TileOf(key.Substring(6), out var x, out var z)) worlds.Add((x, z));
            foreach (var b in bases)
                if (TerrainTile.TryParseName(b, out var tx, out var tz, out var level) && !Enumerable.Range(0, level * level).Any(i => worlds.Contains((tx + i % level, tz + i / level)))) Lonely.Add(b.ToLowerInvariant());
        }

        /// <summary>Files in TILES without their .t; names of tiles without a .w file.</summary>
        readonly HashSet<string> Leftover = new HashSet<string>(), Lonely = new HashSet<string>();

        void World()
        {
            var files = Files.Where(f => f.Key.StartsWith("world\\") && (f.Key.EndsWith(".w") || f.Key.EndsWith(".ws"))).Select(f => f.Value).Where(f => TrackDb.TrackPieces.TileOf(Path.ChangeExtension(f.Name, ".w"), out _, out _)).ToList();
            var refs = new ConcurrentBag<List<(char Kind, string Name, string By)>>();
            var read = 0;
            Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = Stop }, file =>
            {
                var list = new HashSet<(char, string, string)>();
                try
                {
                    var bytes = File.ReadAllBytes(file.FullName);
                    if (!WorldFileWriter.TryDecode(bytes, out var text, out _, out var why))
                    {
                        if (file.Name.EndsWith(".w", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(why);
                        text = ReadText(file.FullName);
                    }
                    string shape = null; uint flags = 0;
                    Walk(text, (blocks, value, n) =>
                    {
                        if (Type(value) == ".sms") { list.Add(('w', value, file.Name)); return; }
                        if (n != 0 || blocks.Count < 3) return;
                        switch (blocks[^1])
                        {
                            case "filename": if (blocks.Count == 3) shape = value; break;
                            case "treetexture": list.Add(('t', value, file.Name)); break;
                            case "staticflags": uint.TryParse(value, System.Globalization.NumberStyles.HexNumber, null, out flags); break;
                        }
                    }, blocks =>
                    {
                        if (blocks.Count != 2) return;
                        if (shape != null)
                        {
                            var kind = blocks[1];
                            if (kind == "transfer") list.Add(('t', shape, file.Name));
                            else if (kind == "hazard") list.Add(('h', shape, file.Name));
                            else if (kind == "carspawner" || kind == "forest" || kind == "platform" || kind == "siding") { }
                            else list.Add((kind == "trackobj" || (flags & 0x200000) != 0 ? 'g' : 's', shape, file.Name));
                        }
                        shape = null; flags = 0;
                    });
                }
                catch (Exception e) when (!(e is OutOfMemoryException)) { lock (Result) Result.Unread.Add("WORLD\\" + file.Name + ": " + e.Message); }
                refs.Add(list.Select(l => (l.Item1, l.Item2, l.Item3)).ToList());
                var i = Interlocked.Increment(ref read);
                if (i % 100 == 0) Progress?.Invoke("Reading .w files " + i + " of " + files.Count + "...");
            });
            foreach (var f in files) Use(Relative(f.FullName));
            foreach (var (kind, name, by) in refs.SelectMany(r => r).OrderBy(r => r.By).ThenBy(r => r.Name))
                switch (kind)
                {
                    case 's': Shape(name, false, by); break;
                    case 'g': Shape(name, true, by); break;
                    case 't': Texture(name, by); break;
                    case 'w': Sound(name, by); break;
                    case 'h':
                        if (!Use(name)) { Miss("Hazard", name, by); break; }
                        if (Open(name, out var text)) Walk(text, (blocks, value, n) => { if (Type(value) == ".s") Shape(value, true, name); });
                        break;
                }
        }
        #endregion

        RouteUsageResult Run()
        {
            Progress?.Invoke("Listing the files...");
            foreach (var f in new DirectoryInfo(Route).EnumerateFiles("*", SearchOption.AllDirectories))
            {
                Stop.ThrowIfCancellationRequested();
                Files[Relative(f.FullName).Replace('/', '\\').ToLowerInvariant()] = f;
                Result.BytesLooked += f.Length;
            }
            Result.FilesLooked = Files.Count;

            // The .trk and what it names.
            var trks = Files.Keys.Where(k => !k.Contains('\\') && k.EndsWith(".trk")).OrderBy(k => k).ToList();
            var trk = trks.FirstOrDefault() ?? throw new FileNotFoundException("no .trk file in " + Route);
            var main = Path.GetFileNameWithoutExtension(trk);
            Use(trk);
            foreach (var file in new[] { trk }.Concat(Files.Keys.Where(k => k.StartsWith("openrails\\") && k.EndsWith(".trk"))))
                if (Open(file, out var text))
                    Walk(text, (blocks, value, n) =>
                    {
                        if (blocks.Count < 2) return;
                        var block = blocks[^1];
                        if (block == "filename") main = value;
                        else if (blocks[^2] == "environment")
                        {
                            if (Use("ENVFILES\\" + value)) { if (Open("ENVFILES\\" + value, out var env)) Walk(env, (b, v, i) => { if (ImageTypes.Contains(Type(v)) && !TextureIn("ENVFILES\\TEXTURES", v)) Miss("Environment texture", "ENVFILES\\TEXTURES\\" + v, value); }); }
                            else Miss("Environment", "ENVFILES\\" + value, trk);
                        }
                        else if (block == "graphic" || block == "loadingscreen" || block == "ortsloadingscreenwide")
                        {
                            if (!TextureIn(".", value) && !Use(value)) Miss("Picture", value, trk);
                        }
                        else if (Type(value) == ".sms") Sound(value, trk);
                    });
            TextureIn(".", "load.ace");
            foreach (var type in new[] { ".tdb", ".rdb", ".tit", ".rit" })
                if (!Use(main + type) && (type == ".tdb" || type == ".rdb")) Miss("Track database", main + type, trk);
            Use(main); Use(main + ".json");

            // Files with fixed names.
            foreach (var name in new[] { "tsection.dat", "ttype.dat", "carspawn.dat", "telepole.dat", "speedpost.dat", "sigcfg.dat", "animated.clocks-or", "terrainmaterials.dat" }) Use(name);
            foreach (var name in new[] { "ttype.dat", "sigcfg.dat" }) if (!Has(name) && !Has("OPENRAILS\\" + name)) Miss("Route file", name, "Open Rails");
            foreach (var key in Files.Keys.Where(k => !k.Contains('\\') && (k.EndsWith(".mkr") || k.StartsWith("ore-"))).ToList()) if (!IsBackup(key)) Use(key);
            foreach (var folder in new[] { "OPENRAILS", "SCRIPT", "TRACKPROFILES", "TD", "GLOBAL", "ACTIVITIES\\OPENRAILS", "PATHS\\OPENRAILS", "WEATHERFILES" }) UseFolder(folder);
            Progress?.Invoke("Reading the route's own files...");
            foreach (var name in new[] { "ttype.dat", "carspawn.dat", "telepole.dat", "speedpost.dat", "animated.clocks-or" }) Names(name);
            foreach (var key in Files.Keys.Where(k => k.StartsWith("openrails\\") || k.StartsWith("trackprofiles\\")).ToList())
                if (!IsBackup(key) && (Type(key) == ".dat" && key != "openrails\\sigcfg.dat" || Type(key) == ".stf" || Type(key) == ".xml" || Type(key).EndsWith("-or")))
                {
                    if (Type(key) == ".xml") { if (Open(key, out var xml)) foreach (Match m in TextureText.Matches(xml.Replace('=', '"'))) TextureIn("TEXTURES", m.Value.Trim()); }
                    else Names(key);
                }
            foreach (var name in new[] { "sigcfg.dat", "openrails\\sigcfg.dat" })
                Names(name, (blocks, value, n) =>
                {
                    if (blocks.Count > 0 && blocks[^1] == "scriptfile")
                    {
                        if (!Use(value) & !Use("OPENRAILS\\" + value)) Miss("Signal script", value, name);
                        return true;
                    }
                    return blocks.Count > 0 && blocks[^1] == "signalshape"; // only shapes that can be placed: second round
                });
            if (Open("terrainmaterials.dat", out var materials)) Walk(materials, (blocks, value, n) => { if (ImageTypes.Contains(Type(value))) GroundTexture(value, "terrainmaterials.dat"); });
            foreach (var name in new[] { "microtex.ace", "ORTSDefaultSnow.ace", "ORTSDefaultDMSnow.ace", TerrainShader.FlatDetail }) TextureIn("TERRTEX", name);
            foreach (var name in new[] { "overheadwire.ace", "acleantrack1.ace", "acleantrack2.ace" }) TextureIn("TEXTURES", name);
            foreach (var name in new[] { "ingame.sms", "clear_ex.sms", "clear_in.sms", "rain_ex.sms", "rain_in.sms", "snow_ex.sms", "snow_in.sms", "wind_ex.sms", "wind_in.sms", "containercrane.sms" }) Sound(name, "Open Rails", false);

            World();
            ReadShapes();
            Tiles("TILES", true);
            Tiles("LO_TILES", false);

            Progress?.Invoke("Reading activities...");
            foreach (var key in Files.Keys.Where(k => k.StartsWith("activities\\") && k.EndsWith(".act")).ToList()) Activity(key);
            var tables = Files.Where(f => f.Key.StartsWith("activities\\") && Type(f.Key).StartsWith(".timetable")).ToList();
            foreach (var table in tables)
                if (Open(table.Key, out var rows))
                    foreach (var key in Files.Keys.Where(k => k.StartsWith("paths\\") && k.EndsWith(".pat")).ToList())
                        if (rows.IndexOf(Path.GetFileNameWithoutExtension(key), StringComparison.OrdinalIgnoreCase) >= 0) Use(key);
            ReadShapes();

            // Second round: what the editor offers to place.
            LibraryRound = true;
            Progress?.Invoke("Reading the library...");
            foreach (var key in Files.Keys.Where(k => !k.Contains('\\') && k.EndsWith(".ref")).ToList()) { Use(key); Names(key); }
            foreach (var name in new[] { "ssource.dat", "forests.dat", "gantry.dat", "sigcfg.dat", "openrails\\sigcfg.dat", "deer.haz", "spotter.haz" }) { Use(name); Names(name); }
            ReadShapes();

            Sort();
            Result.Missing.AddRange(Missing.Values.OrderBy(m => m.Kind).ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase));
            return Result;
        }

        void Sort()
        {
            var kept = new HashSet<string>(new[] { "ssource.dat", "forests.dat", "gantry.dat", "deer.haz", "spotter.haz" }.Concat(Files.Keys.Where(k => !k.Contains('\\') && k.EndsWith(".ref"))));
            foreach (var f in Files)
            {
                var key = f.Key;
                Marks.TryGetValue(key, out var mark);
                var folder = key.Contains('\\') ? key.Substring(0, key.IndexOf('\\')) : "";
                var type = Type(key);
                CleanupGroup group; string why;
                if (mark < Mark.Used && OreBackup.IsMatch(key)) { group = CleanupGroup.Backups; why = "copy made before a save"; }
                else if (mark < Mark.Used && IsBackup(key)) { group = CleanupGroup.OtherBackups; why = "backup by its name"; }
                else if (mark == Mark.Used)
                {
                    // A lonely tile is in use, but may be left over.
                    if (folder == "tiles" && Lonely.Contains(TileOf(key.Substring(6)))) { group = CleanupGroup.TilesWithoutWorld; why = "no .w file for this tile"; }
                    else { Result.FilesUsed++; continue; }
                }
                else if (mark == Mark.Second) { group = CleanupGroup.SecondFormat; why = "the .dds beside it is used"; }
                else if (kept.Contains(key)) { Result.FilesUsed++; continue; }
                else if (mark == Mark.Library) { group = CleanupGroup.Library; why = "the library names it"; }
                else if (Leftover.Contains(key)) { group = CleanupGroup.TileLeftovers; why = "its .t file is not there"; }
                else if (folder == "terrtex" && ImageTypes.Contains(type))
                {
                    var picture = TileFiles.IsAnyPicture(key);
                    group = picture ? CleanupGroup.MapPictures : CleanupGroup.GroundTextures; why = "no .t file names it";
                }
                else if (folder == "shapes" && (type == ".s" || type == ".sd")) { group = CleanupGroup.Shapes; why = type == ".sd" && !Has(Path.ChangeExtension(key, ".s")) ? "its .s file is not there" : "not in any .w file"; }
                else if (folder == "textures" && ImageTypes.Contains(type)) { group = CleanupGroup.Textures; why = "no used shape names it"; }
                else if (folder == "sound" && (type == ".sms" || type == ".wav")) { group = CleanupGroup.Sounds; why = type == ".sms" ? "nothing plays it" : "no used .sms file names it"; }
                else if (folder == "envfiles" && (type == ".env" || ImageTypes.Contains(type))) { group = CleanupGroup.Environments; why = type == ".env" ? "not in the .trk" : "no used .env file names it"; }
                else if (folder == "services" && type == ".srv" || folder == "traffic" && type == ".trf") { group = CleanupGroup.Services; why = "no activity uses it"; }
                else if (folder == "paths" && type == ".pat") { group = CleanupGroup.Paths; why = "no service or timetable uses it"; }
                else { group = CleanupGroup.Other; why = type.Length > 0 ? type + " file" : "no file type"; }
                Result.Files.Add(new CleanupFile { Path = f.Value.FullName, Relative = Relative(f.Value.FullName), Size = f.Value.Length, Time = f.Value.LastWriteTime, Group = group, Why = why, OnlineOnly = OnlineFiles.IsOnlineOnly(f.Value) });
            }
            // Backups in a folder of their own (Settings > Cleanup).
            foreach (var b in RouteBackups.List(Route).Where(b => b.InBackupFolder))
                Result.Files.Add(new CleanupFile { Path = b.BackupPath, Relative = b.BackupPath, Size = b.Size, Time = b.Time, Group = CleanupGroup.Backups, Why = "in the backup folder" });
            Result.Files.Sort((a, b) => a.Group != b.Group ? a.Group.CompareTo(b.Group) : string.Compare(a.Relative, b.Relative, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>What is done with files of the list. The files are never changed since the look, or they stay.</summary>
    public static class RouteCleanup
    {
        /// <summary>A file of the route, not a backup, that was written after the look: the list may be out of date.</summary>
        public static string ChangedSince(string route, DateTime utc) =>
            new DirectoryInfo(route).EnumerateFiles("*", SearchOption.AllDirectories)
                .FirstOrDefault(f => f.LastWriteTimeUtc > utc && !f.Name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase) && !f.Name.StartsWith("ORE-", StringComparison.OrdinalIgnoreCase))?.Name;

        /// <summary>Deletes the files, or moves them to a folder (null = delete) with the subfolders they have in the route.</summary>
        public static (List<CleanupFile> Gone, List<string> Problems) Take(List<CleanupFile> files, string target, Action<int> progress = null)
        {
            var gone = new List<CleanupFile>();
            var problems = new List<string>();
            var looked = 0;
            Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = 4 }, f =>
            {
                try
                {
                    var file = new FileInfo(f.Path);
                    if (file.Exists)
                    {
                        if (file.Length != f.Size || file.LastWriteTime != f.Time) throw new IOException("changed since the look, left where it is");
                        RouteAccess.Demand(f.Path);
                        if (target == null) file.Delete();
                        else
                        {
                            var to = Path.IsPathRooted(f.Relative) ? Path.Combine(target, "Backup folder", Path.GetFileName(f.Path)) : Path.Combine(target, f.Relative);
                            Directory.CreateDirectory(Path.GetDirectoryName(to));
                            File.Move(f.Path, to); // never over a file that is there
                        }
                    }
                    lock (gone) gone.Add(f);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { lock (problems) problems.Add(f.Relative + ": " + e.Message); }
                progress?.Invoke(Interlocked.Increment(ref looked));
            });
            return (gone, problems);
        }

        public static string Size(long bytes)
        {
            var c = System.Globalization.CultureInfo.InvariantCulture;
            return bytes >= 1L << 30 ? (bytes / (double)(1L << 30)).ToString("0.0", c) + " GB" : bytes >= 1 << 20 ? (bytes / (double)(1 << 20)).ToString("0.0", c) + " MB" : Math.Max(bytes > 0 ? 1 : 0, bytes / 1024).ToString("N0", c) + " KB";
        }

        /// <summary>Both lists as text.</summary>
        public static string Report(string route, RouteUsageResult r)
        {
            var text = new StringBuilder();
            text.AppendLine("ORE - unused and missing files").AppendLine(route).AppendLine();
            text.AppendLine(r.FilesLooked + " files in the route, " + r.FilesUsed + " in use, " + r.Files.Count + " listed (" + Size(r.Files.Sum(f => f.Size)) + "), " + r.Missing.Count + " missing.");
            if (r.Unread.Count > 0)
            {
                text.AppendLine().AppendLine("FILES THAT COULD NOT BE READ (what only they use is in the list of unused files too)");
                foreach (var u in r.Unread) text.AppendLine("  " + u);
            }
            text.AppendLine().AppendLine("MISSING FILES");
            foreach (var m in r.Missing) text.AppendLine("  " + m.Kind + ": " + m.Name + "   asked for by " + string.Join(", ", m.AskedBy) + (m.AskedBy.Count >= 5 ? " and others" : "") + (m.Times > 1 ? ", " + m.Times + " times" : ""));
            text.AppendLine().AppendLine("FILES THE ROUTE DOES NOT USE");
            foreach (var g in r.Files.GroupBy(f => f.Group))
            {
                text.AppendLine().AppendLine(RouteUsage.Title(g.Key) + ": " + g.Count() + ", " + Size(g.Sum(f => f.Size)));
                foreach (var f in g) text.AppendLine("  " + f.Relative + "   " + Size(f.Size) + "   " + f.Why);
            }
            return text.ToString();
        }
    }
}
