// ORE - Other Route Editor
// File: TrackDb/SpikeSwitch.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-20 18:24 UTC  Created (EXPERIMENTAL, user: "Dynamic switch" / spike switch; restore point
//                         ORE/Archive/*-before-dynswitch-20261220-1806.zip).
//                         SpikeSwitchShapes  the route's spike switch TrackShapes. Open Rails reads TrackShapes only from
//                                            the base tsection.dat (route OpenRails\TSECTION.DAT replaces the global one,
//                                            route TSECTION.DAT gives sections and paths only), so ORE keeps them in
//                                            <route>\OpenRails\TSECTION.DAT: a new file is a header, include ( global
//                                            tsection.dat ) and ORE's TrackShapes block (Open Rails merges a second
//                                            TrackShapes block); an existing file keeps everything above ORE's marker.
//                                            Numbers from 200000 (user), one per switch; path 0 = continuing, path 1 =
//                                            diverging, both ordinary route TSECTION.DAT dynamic sections.
//                         Overlays           <route>\ORE-spikeswitches.txt: per switch the junction TrackObj and the two
//                                            dynamic tracks drawn over its paths (visual only: kept out of the TDB).
//                         SwitchGeometry     cut a dynamic track's sections at distances; merge one-curvature parts.
//   2026-12-20 18:56 UTC  User rework (direction agnostic): switch paths may hold several sections (path 0 = original track over the
//                         switch length either way, path 1 = the new path's first metres); SwitchGeometry.Reverse; left/right gone.
//   2026-12-20 22:52 UTC  Unreadable public, so a failed load in TdbSession also blocks saving.
//   2026-12-23 11:16 UTC  User: backups go through BackupStore (Settings > Cleanup > Backup folder).
//   2026-12-23 11:31 UTC  T1: asks RouteAccess first (read-only route).
//   2026-12-24 19:04 UTC  ORE-spikeswitches.txt: undone switches are not written, and entries whose overlays are gone or whose numbers
//                         other track has now are forgotten (Check at load, Forget when track is placed). Such an entry kept a
//                         new junction or track piece out of the track database.
//   2026-12-24 22:42 UTC  User: a dynamic switch is one object. Shape.FileName, MakeFile: each switch has its own shape file, in the temp
//                         folder until Save puts it in Global\SHAPES (Locate finds it there meanwhile). Switches from before
//                         (OverlaidFileName) keep their two overlay tracks until they are changed over.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Orts.Formats.Msts;
using Orts.Parsers.Msts;

namespace ORE.TrackDb
{
    /// <summary>The spike switch TrackShapes of a route (route OpenRails\TSECTION.DAT).</summary>
    public sealed class SpikeSwitchShapes
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        /// <summary>User: spike switch shapes are numbered from 200000; ordinary dynamic track never uses this range.</summary>
        public const uint FirstId = 200000;
        public const string Marker = "_Skip ( ORE spike switch TrackShapes - written by ORE, keep below everything else )";
        /// <summary>The name switches had while two overlay dynamic tracks drew them (no such file exists).</summary>
        public const string OverlaidFileName = "ORE_SpikeSwitch.s";

        public sealed class Shape
        {
            public uint Id;
            public uint[] Main, Diverging;
            /// <summary>The switch's own shape in Global\SHAPES, or OverlaidFileName.</summary>
            public string FileName = OverlaidFileName;
            static string Path(uint[] ids) => ids.Length.ToString(Inv) + " 0 0 0 0 " + string.Join(" ", ids.Select(i => i.ToString(Inv)));
            public string Text() =>
                "\tTrackShape ( " + Id.ToString(Inv) + "\r\n" +
                "\t\tFileName ( " + FileName + " )\r\n" +
                "\t\tNumPaths ( 2 )\r\n" +
                "\t\tMainRoute ( 0 )\r\n" +
                "\t\tClearanceDist ( 15.0 )\r\n" +
                "\t\tSectionIdx ( " + Path(Main) + " )\r\n" +
                "\t\tSectionIdx ( " + Path(Diverging) + " )\r\n" +
                "\t\tManualJunctionShape ( )\r\n" +
                "\t)\r\n";
        }

        public readonly List<Shape> Shapes = new List<Shape>();
        public string FilePath { get; private set; }
        public bool Dirty { get; private set; }
        public readonly List<string> Problems = new List<string>();
        string Prefix;
        public bool Unreadable;
        Encoding FileEncoding = new UnicodeEncoding(false, true);

        public uint NextId => Math.Max(FirstId, Shapes.Select(s => s.Id + 1).DefaultIfEmpty(FirstId).Max());

        static string FindFolder(string parent, string name)
        {
            if (!Directory.Exists(parent)) return null;
            return Directory.GetDirectories(parent).FirstOrDefault(d => string.Equals(Path.GetFileName(d), name, StringComparison.OrdinalIgnoreCase));
        }

        static string FindFile(string folder, string name)
        {
            if (folder == null || !Directory.Exists(folder)) return null;
            return Directory.GetFiles(folder).FirstOrDefault(f => string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Read the route's OpenRails\TSECTION.DAT (or prepare a new one including the global tsection.dat).</summary>
        public static SpikeSwitchShapes Load(string routePath, string basePath)
        {
            var r = new SpikeSwitchShapes
            {
                RoutePath = routePath, ShapesFolder = FindFolder(FindFolder(basePath ?? "", "GLOBAL") ?? "", "SHAPES") ?? Path.Combine(basePath ?? "", "GLOBAL", "SHAPES"),
            };
            lock (Waiting) Waiting.Clear();
            var orFolder = FindFolder(routePath, "OpenRails") ?? Path.Combine(routePath, "OpenRails");
            r.FilePath = FindFile(orFolder, "TSECTION.DAT") ?? Path.Combine(orFolder, "TSECTION.DAT");
            if (File.Exists(r.FilePath))
            {
                try
                {
                    var bytes = File.ReadAllBytes(r.FilePath);
                    var doc = StfDocument.FromBytes(bytes);
                    r.FileEncoding = doc.Encoding ?? r.FileEncoding;
                    var text = Decode(bytes, r.FileEncoding);
                    var at = text.IndexOf(Marker, StringComparison.OrdinalIgnoreCase);
                    r.Prefix = at < 0 ? text.TrimEnd() + "\r\n" : text.Substring(0, at);
                    if (at >= 0)
                    {
                        var ours = StfDocument.Parse("SIMISA@@@@@@@@@@JINX0T0t______\r\n" + text.Substring(at + Marker.Length));
                        foreach (var shapes in ours.Blocks.Where(b => b.Name.Equals("TrackShapes", StringComparison.OrdinalIgnoreCase)))
                            foreach (var shape in shapes.BlocksNamed("TrackShape"))
                            {
                                var id = shape.Values.FirstOrDefault()?.Raw;
                                var paths = shape.BlocksNamed("SectionIdx").Select(p => p.Values.Select(v => v.Raw).ToList()).ToList();
                                uint[] Ids(List<string> v) => v.Count >= 6 && int.TryParse(v[0], NumberStyles.Integer, Inv, out var c) && v.Count >= 5 + c
                                    ? v.Skip(5).Take(c).Select(x => uint.Parse(x, Inv)).ToArray() : null;
                                var main = paths.Count >= 2 ? Ids(paths[0]) : null;
                                var div = paths.Count >= 2 ? Ids(paths[1]) : null;
                                if (id == null || !uint.TryParse(id, NumberStyles.Integer, Inv, out var n) || main == null || div == null)
                                {
                                    r.Problems.Add("unreadable spike switch TrackShape skipped");
                                    continue;
                                }
                                var file = shape.BlocksNamed("FileName").FirstOrDefault()?.Values.FirstOrDefault()?.Raw?.Trim('"');
                                r.Shapes.Add(new Shape { Id = n, Main = main, Diverging = div, FileName = string.IsNullOrEmpty(file) ? OverlaidFileName : file });
                            }
                    }
                }
                catch (Exception error)
                {
                    // Never rewrite a file ORE could not read (it would lose what is in it).
                    r.Problems.Add("could not read " + r.FilePath + ": " + error.Message + " (spike switches can't be saved until it is fixed)");
                    r.Unreadable = true;
                    r.Prefix = "";
                }
            }
            if (r.Prefix == null)
            {
                // New file: the global tsection.dat (the route's own GLOBAL one when it has one) is included, so every
                // standard shape stays; only the spike switches are added.
                var global = FindFile(FindFolder(routePath, "GLOBAL"), "TSECTION.DAT") ?? FindFile(FindFolder(basePath ?? "", "GLOBAL"), "TSECTION.DAT")
                    ?? Path.Combine(basePath ?? "", "GLOBAL", "TSECTION.DAT");
                var relative = Path.GetRelativePath(Path.GetDirectoryName(r.FilePath), global).Replace('\\', '/');
                r.Prefix = "SIMISA@@@@@@@@@@JINX0T0t______\r\n\r\ninclude ( \"" + relative + "\" )\r\n\r\n";
            }
            return r;
        }

        static string Decode(byte[] bytes, Encoding encoding)
        {
            var preamble = encoding.GetPreamble();
            var skip = bytes.Length >= preamble.Length && bytes.Take(preamble.Length).SequenceEqual(preamble) ? preamble.Length : 0;
            return encoding.GetString(bytes, skip, bytes.Length - skip);
        }

        // ---- the switches' own shape files (Global\SHAPES, where Open Rails looks for track shapes) ----

        string RoutePath, ShapesFolder;

        sealed class WaitingFile
        {
            public string TempPath;
            public Func<bool> Gone;
        }

        /// <summary>Shape files made but not saved yet, by name: they lie in the temp folder until File > Save.</summary>
        static readonly Dictionary<string, WaitingFile> Waiting = new Dictionary<string, WaitingFile>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Where a shape file can be read now: a switch shape that is not saved yet lies in the temp folder.</summary>
        public static string Locate(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            lock (Waiting)
                return Waiting.Count > 0 && Waiting.TryGetValue(Path.GetFileName(path), out var file) ? file.TempPath : path;
        }

        /// <summary>The file name for a switch of this route (Global\SHAPES is shared by all routes).</summary>
        string NameFor(uint id)
        {
            var route = Path.GetFileName((RoutePath ?? "").TrimEnd('\\', '/'));
            return "ORE_" + new string(route.Select(c => c < 128 && char.IsLetterOrDigit(c) || c == '-' ? c : '_').ToArray()) + "_Switch" + id.ToString(Inv) + ".s";
        }

        /// <summary>Give a switch its own shape: written to the temp folder now, to Global\SHAPES by Save. gone tells whether
        /// the switch is undone at that moment (then its file is not written).</summary>
        public void MakeFile(Shape shape, IList<DynSection> main, IList<DynSection> diverging, SwitchProfile profile, Func<bool> gone, TsectionCatalog catalog)
        {
            var name = NameFor(shape.Id);
            var folder = Path.Combine(Path.GetTempPath(), "ORE-switches", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            var temp = Path.Combine(folder, name);
            File.WriteAllText(temp, SwitchShapeFile.Text(main, diverging, profile), Encoding.Unicode);
            File.WriteAllText(temp + "d", SwitchShapeFile.DescriptorText(name, profile), Encoding.Unicode);
            lock (Waiting) Waiting[name] = new WaitingFile { TempPath = temp, Gone = gone };
            shape.FileName = name;
            Dirty = true;
            Register(shape, catalog);
        }

        static List<KeyValuePair<string, WaitingFile>> FilesToSave()
        {
            lock (Waiting) return Waiting.Where(w => w.Value.Gone?.Invoke() != true).ToList();
        }

        /// <summary>Is a shape file waiting for File > Save (undone switches don't count)?</summary>
        public bool FilesWaiting => FilesToSave().Count > 0;

        void SaveFiles()
        {
            foreach (var file in FilesToSave())
            {
                Directory.CreateDirectory(ShapesFolder);
                foreach (var extra in new[] { "", "d" })
                {
                    var target = Path.Combine(ShapesFolder, file.Key + extra);
                    if (File.Exists(target))
                        ORE.Formats.BackupStore.Copy(target, target + DateTime.Now.ToString("yyyyMMdd-HHmm", Inv) + ".bak");
                    File.Copy(file.Value.TempPath + extra, target, true);
                }
                lock (Waiting) Waiting.Remove(file.Key);
            }
        }

        /// <summary>A new switch shape; the catalog (and so the Open Rails tsection in memory) learns it at once.</summary>
        public Shape Add(uint[] main, uint[] diverging, TsectionCatalog catalog)
        {
            var shape = new Shape { Id = NextId, Main = main, Diverging = diverging };
            Shapes.Add(shape);
            Dirty = true;
            Register(shape, catalog);
            return shape;
        }

        /// <summary>Tell the catalog about every switch shape (after loading).</summary>
        public void RegisterAll(TsectionCatalog catalog)
        {
            foreach (var shape in Shapes) Register(shape, catalog);
        }

        static void Register(Shape shape, TsectionCatalog catalog)
        {
            if (catalog?.Tsection?.TrackShapes == null) return;
            var text = shape.Text().Trim();
            using (var stream = new MemoryStream(Encoding.Unicode.GetBytes(text)))
            using (var stf = new STFReader(stream, "ORE spike switch " + shape.Id.ToString(Inv), Encoding.Unicode, false))
            {
                stf.MustMatch("TrackShape");
                var parsed = new TrackShape(stf);
                lock (catalog.Tsection.TrackShapes)
                    catalog.Tsection.TrackShapes[shape.Id] = parsed;
            }
        }

        public string Text()
        {
            var sb = new StringBuilder(Prefix);
            if (!Prefix.EndsWith("\n", StringComparison.Ordinal)) sb.Append("\r\n");
            sb.Append(Marker).Append("\r\n");
            sb.Append("TrackShapes ( ").Append(Shapes.Count.ToString(Inv)).Append("\r\n");
            foreach (var s in Shapes) sb.Append(s.Text());
            sb.Append(")\r\n");
            return sb.ToString();
        }

        /// <summary>Write the file (backing up the old one as &lt;file&gt;YYYYMMDD-HHMM.bak first).</summary>
        public bool Save(out string backup, out string error)
        {
            backup = null;
            error = null;
            if (!Dirty && !FilesWaiting) return true;
            if (Unreadable)
            {
                error = FilePath + " could not be read when the route opened, so ORE won't overwrite it";
                return false;
            }
            try
            {
                ORE.Formats.RouteAccess.Demand(FilePath);
                SaveFiles();   // first: a switch must not name a shape that could not be written
                if (!Dirty) return true;
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                if (File.Exists(FilePath))
                {
                    backup = ORE.Formats.BackupStore.Copy(FilePath, FilePath + DateTime.Now.ToString("yyyyMMdd-HHmm", Inv) + ".bak").Backup;
                }
                File.WriteAllText(FilePath, Text(), FileEncoding);
                Dirty = false;
                return true;
            }
            catch (Exception e)
            {
                error = e.Message;
                return false;
            }
        }
    }

    /// <summary>&lt;route&gt;\ORE-spikeswitches.txt: per switch the junction and its two visual-only overlay dynamic tracks.</summary>
    public sealed class SpikeSwitchOverlays
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public const string FileName = "ORE-spikeswitches.txt";

        public sealed class Entry
        {
            public uint Shape;
            public int TileX, TileZ;
            public uint Junction, MainOverlay, DivergingOverlay;
            /// <summary>True while the switch made in this session is undone (null = read from the file).</summary>
            public Func<bool> Gone;
        }

        public readonly List<Entry> Entries = new List<Entry>();
        public string FilePath { get; private set; }
        string Saved = "";
        public bool Dirty => Lines() != Saved;

        /// <summary>The file's lines: switches that are there (an undone one is left out, and comes back with redo).</summary>
        string Lines()
        {
            var sb = new StringBuilder();
            lock (Entries)
                foreach (var e in Entries.Where(e => e.Gone?.Invoke() != true && (e.MainOverlay != 0 || e.DivergingOverlay != 0)))
                    sb.Append(string.Join(" ", e.Shape.ToString(Inv), e.TileX.ToString(Inv), e.TileZ.ToString(Inv),
                        e.Junction.ToString(Inv), e.MainOverlay.ToString(Inv), e.DivergingOverlay.ToString(Inv))).Append("\r\n");
            return sb.ToString();
        }

        /// <summary>A new track piece has this number: an entry naming it is left over from a switch that is gone. Without this
        /// the new piece would stay out of the track database.</summary>
        public void Forget(PieceKey key)
        {
            lock (Entries)
                foreach (var e in Entries.Where(e => e.TileX == key.TileX && e.TileZ == key.TileZ))
                {
                    if (e.MainOverlay == (uint)key.UiD) e.MainOverlay = 0;
                    if (e.DivergingOverlay == (uint)key.UiD) e.DivergingOverlay = 0;
                }
        }

        /// <summary>After loading: forget overlays that are not in the .w files (undone or deleted switches), or whose number now
        /// belongs to other track. tile gives a tile's pieces, null when it can't be read now (its entries stay).</summary>
        public int Check(Func<int, int, List<TrackPiece>> tile, SpikeSwitchShapes shapes)
        {
            var forgotten = 0;
            lock (Entries)
                foreach (var group in Entries.GroupBy(e => (e.TileX, e.TileZ)))
                {
                    var pieces = tile(group.Key.TileX, group.Key.TileZ);
                    if (pieces == null) continue;
                    foreach (var e in group)
                    {
                        var shape = shapes?.Shapes.FirstOrDefault(s => s.Id == e.Shape);
                        bool Stale(uint uid, uint[] sections)
                        {
                            if (uid == 0) return false;
                            var piece = pieces.FirstOrDefault(p => p.Key.UiD == (int)uid);
                            return piece == null || !piece.IsDynamic || (sections != null && !piece.DynamicSections.Select(s => s.Index).SequenceEqual(sections));
                        }
                        if (Stale(e.MainOverlay, shape?.Main)) { e.MainOverlay = 0; forgotten++; }
                        if (Stale(e.DivergingOverlay, shape?.Diverging)) { e.DivergingOverlay = 0; forgotten++; }
                    }
                }
            return forgotten;
        }

        /// <summary>Overlay dynamic tracks (drawn over a switch's paths): not track database pieces.</summary>
        public bool IsOverlay(PieceKey key)
        {
            lock (Entries)
                return Entries.Any(e => e.TileX == key.TileX && e.TileZ == key.TileZ && (e.MainOverlay == (uint)key.UiD || e.DivergingOverlay == (uint)key.UiD));
        }

        /// <summary>Is the piece a junction or overlay of a switch that is there?</summary>
        public bool Names(PieceKey key)
        {
            lock (Entries)
                return Entries.Any(e => e.Gone?.Invoke() != true && e.TileX == key.TileX && e.TileZ == key.TileZ && (e.MainOverlay != 0 || e.DivergingOverlay != 0)
                    && (e.Junction == (uint)key.UiD || e.MainOverlay == (uint)key.UiD || e.DivergingOverlay == (uint)key.UiD));
        }

        public static SpikeSwitchOverlays Load(string routePath)
        {
            var r = new SpikeSwitchOverlays { FilePath = Path.Combine(routePath, FileName) };
            var existing = Directory.Exists(routePath)
                ? Directory.GetFiles(routePath).FirstOrDefault(f => string.Equals(Path.GetFileName(f), FileName, StringComparison.OrdinalIgnoreCase))
                : null;
            if (existing == null) return r;
            r.FilePath = existing;
            foreach (var raw in File.ReadAllLines(existing))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                var v = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (v.Length < 6) continue;
                try
                {
                    r.Entries.Add(new Entry
                    {
                        Shape = uint.Parse(v[0], Inv), TileX = int.Parse(v[1], Inv), TileZ = int.Parse(v[2], Inv),
                        Junction = uint.Parse(v[3], Inv), MainOverlay = uint.Parse(v[4], Inv), DivergingOverlay = uint.Parse(v[5], Inv),
                    });
                }
                catch (FormatException)
                {
                }
            }
            r.Saved = r.Lines();
            return r;
        }

        public void Add(Entry entry)
        {
            lock (Entries) Entries.Add(entry);
        }

        public bool Save(out string backup, out string error)
        {
            backup = null;
            error = null;
            if (!Dirty) return true;
            try
            {
                ORE.Formats.RouteAccess.Demand(FilePath);
                if (File.Exists(FilePath))
                {
                    backup = ORE.Formats.BackupStore.Copy(FilePath, FilePath + DateTime.Now.ToString("yyyyMMdd-HHmm", Inv) + ".bak").Backup;
                }
                var sb = new StringBuilder();
                sb.Append("# ORE spike switches: shape tileX tileZ junctionUiD mainOverlayUiD divergingOverlayUiD\r\n");
                sb.Append("# The two overlay dynamic tracks only draw the switch's rails; ORE keeps them out of the track database.\r\n");
                var lines = Lines();
                sb.Append(lines);
                File.WriteAllText(FilePath, sb.ToString());
                Saved = lines;
                return true;
            }
            catch (Exception e)
            {
                error = e.Message;
                return false;
            }
        }
    }

    public static class SwitchGeometry
    {
        /// <summary>Curvature of a section (1/m, positive = right).</summary>
        public static float Curvature(DynSection s) => s.Curve ? Math.Sign(s.A) / s.R : 0f;

        /// <summary>The part of a run of sections between two distances from its start.</summary>
        public static List<DynSection> Cut(IList<DynSection> sections, float from, float to)
        {
            var result = new List<DynSection>();
            var at = 0f;
            foreach (var s in sections)
            {
                var len = s.Length;
                var a = Math.Max(from, at);
                var b = Math.Min(to, at + len);
                if (b - a > 0.001f)
                {
                    var part = b - a;
                    result.Add(s.Curve ? DynSection.Arc(Math.Sign(s.A) * part / s.R, s.R) : DynSection.Straight(part));
                }
                at += len;
            }
            return result;
        }

        /// <summary>One section for parts of the same curvature, or null when they differ.</summary>
        public static DynSection? Merge(IList<DynSection> parts)
        {
            if (parts.Count == 0) return null;
            var k = Curvature(parts[0]);
            if (parts.Any(p => Math.Abs(Curvature(p) - k) > 1e-5f)) return null;
            var length = parts.Sum(p => p.Length);
            return parts[0].Curve ? DynSection.Arc(Math.Sign(parts[0].A) * length / parts[0].R, parts[0].R) : DynSection.Straight(length);
        }

        /// <summary>The same sections run the other way (order reversed, curves turn the other way).</summary>
        public static List<DynSection> Reverse(IList<DynSection> sections) =>
            sections.Reverse().Select(s => s.Curve ? DynSection.Arc(-s.A, s.R) : s).ToList();
    }
}
