// ORE - Other Route Editor
// File: Formats/Core/LibraryStores.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-17 22:14 UTC  Created (P2 object placement, step 1). The object library and the user's lists:
//                           LibraryEntry       one placeable thing: .ref entry or a shape found in route SHAPES
//                           ReferenceLibrary   all entries of a route, grouped by Class
//                           IReferenceStore    reads the library, adds browsed shapes to it
//                           MstsReferenceStore <route>\<route>.ref (+ addons\*.ref, include files) read losslessly
//                                              with StfDocument (Open Rails has no .ref reader), plus every .s under
//                                              route SHAPES and its subfolders that no entry names ("(not in .ref)")
//                           LibraryUserLists   favorites and recently used library entries of a route
//                           IFavoritesStore    MSTS store: <route>\ORE-favorites.txt (UTF-8 text, .bak when the
//                                              favorites change)
//                         .ref fields follow MSTS RE: Class, Filename (one or more), Align,
//                         Description, SelectionMethod, Shadow, NoDirLight, StaticFlags, RandomRot/TranslationX/Y/Z;
//                         other fields kept in Extra (Forest TreeTexture/ScaleRange/Area/Population/TreeSize, Transfer
//                         Width/Height). Placeable in P2: Static, Gantry, Transfer, Forest, CollideObject.
//   2026-12-18 00:42 UTC  User: Global\SHAPES is listed too (class "(Global shapes)", kind Track: needed for track laying
//                         in P3, not placeable as objects). Search words match anywhere in the text (wildcard at both
//                         ends); * and ? inside a word work as wildcards too.
//   2026-12-18 01:32 UTC  User: track shapes did not show. Global\SHAPES was looked for beside the route folder when the route path
//                         ended in \ (fixed). AddTrackShapes lists tsection.dat's track shapes as "(Track shapes)", as
//                         MSTS RE does; "Placeable now only" does not hide that class or "(Global shapes)" when
//                         chosen. An entry shows as its description (file name when it has none).
//   2026-12-18 04:58 UTC  Favorites and recently used now live in the per-route preferences file ORE-route.ini
//                         (RoutePreferences); ORE-favorites.txt is read once and renamed .migrated after the first save.
//   2026-12-18 13:56 UTC  P3 track laying: track shape entries carry their tsection shape number (Extra SectionIdx), Road and
//                         Junction flags (TrackShapeInfo), and a Track entry with a shape number is placeable.
//   2026-12-18 14:09 UTC  "Dynamic track" and "Dynamic road" entries (Extra Dynamic = 1) in "(Track shapes)": a straight
//                         Dyntrack of the dynTrackDefaultLength setting, laid like a track shape (AddDynamicEntries).
//   2026-12-19 19:39 UTC  P4: track item entries (Extra Item, or .ref Signal/LevelCr/Pickup/Hazard/CarSpawner/Platform/
//                         Siding kinds) are placeable.
//   2026-12-20 16:53 UTC  User rule: names, keys and file names compare case-insensitively (no case-sensitive lookups).
//   2026-12-22 20:06 UTC  EntryText also writes StaticFlags, SelectionMethod and the kind's own values (objects taken from another route).
//   2026-12-24 22:47 UTC  User: "Spike track" and "Spike road" entries beside the dynamic ones (Extra Spike = 1).
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-29 02:37 UTC  Class "(forest)": the entries of forests.dat (ForestTypes.AddTo).
//   2026-12-29 14:09 UTC  A track shape in the route's own SHAPES folder is placed with the way to it; switch shapes are not listed as static objects.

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
    /// <summary>One library entry: what Place mode puts down.</summary>
    public sealed class LibraryEntry
    {
        /// <summary>The .ref block name as written (Static, Gantry, Transfer, Forest, Telepole, Dyntrack, Signal...).</summary>
        public string Kind = "Static";
        /// <summary>Library group (the .ref Class), "(not in .ref)" for browsed shapes.</summary>
        public string Class = "";
        /// <summary>Shape (or texture for transfers) file names, relative to route SHAPES (or TEXTURES).</summary>
        public readonly List<string> Filenames = new List<string>();
        public string Align = "";
        public string Description = "";
        /// <summary>"", SequentialSelection or RandomSelection (when there are several file names).</summary>
        public string SelectionMethod = "";
        /// <summary>Shadow type from the .ref (ROUND, RECT, TREE, DYNAMIC) or "".</summary>
        public string Shadow = "";
        public bool NoDirLight;
        /// <summary>StaticFlags from the .ref as written (hex), or "".</summary>
        public string StaticFlags = "";
        /// <summary>Random rotation (degrees) and translation (metres) ranges, from/to per axis, or null.</summary>
        public float[] RandomRotation;     // xFrom xTo yFrom yTo zFrom zTo
        public float[] RandomTranslation;  // same order
        /// <summary>Other fields of the entry as written (name -> values), e.g. Forest ScaleRange, Transfer Width.</summary>
        public readonly Dictionary<string, string> Extra = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Where it came from: the .ref file path, or the shape path for browsed shapes.</summary>
        public string Source = "";
        /// <summary>True for a shape found in SHAPES that no .ref entry names.</summary>
        public bool Browsed;

        public string Filename => Filenames.Count > 0 ? Filenames[0] : "";

        /// <summary>Kinds P2 can place. Track pieces wait for P3; objects with track database items wait for P4.</summary>
        public static readonly HashSet<string> PlaceableKinds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Static", "Gantry", "Transfer", "Forest", "CollideObject",
        };

        /// <summary>P4: .ref kinds that own track database items (placed on a track line with their items).</summary>
        public static readonly HashSet<string> ItemKinds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Signal", "LevelCr", "Pickup", "Hazard", "CarSpawner", "Platform", "Siding",
        };

        public bool Placeable => IsDynamic || IsSpike || Extra.ContainsKey("Item")
            || Filenames.Count > 0 && (PlaceableKinds.Contains(Kind) || IsTrackShape || ItemKinds.Contains(Kind));

        /// <summary>P3: a track (or road) shape from tsection.dat, placed as a TrackObj with this shape number.</summary>
        public bool IsTrackShape => Kind.Equals("Track", StringComparison.OrdinalIgnoreCase) && (Extra.ContainsKey("SectionIdx") || IsDynamic || IsSpike);
        /// <summary>P3: a dynamic track (or road) entry: a Dyntrack made by ORE, not a shape file.</summary>
        public bool IsDynamic => Extra.TryGetValue("Dynamic", out var v) && v == "1";
        /// <summary>User: "Spike track" / "Spike road": placing it starts a spike path.</summary>
        public bool IsSpike => Extra.TryGetValue("Spike", out var v) && v == "1";
        public uint TrackShapeIndex => Extra.TryGetValue("SectionIdx", out var v) && uint.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : uint.MaxValue;
        public bool IsRoadShape => Extra.TryGetValue("Road", out var v) && v == "1";
        public bool IsJunctionShape => Extra.TryGetValue("Junction", out var v) && v == "1";

        /// <summary>Stable key for favorites and recently used: kind, first file name and description.</summary>
        public string Key => (Kind + "|" + Filename + "|" + Description).ToLowerInvariant();

        /// <summary>Text shown in lists.</summary>
        public string DisplayName => Description.Length > 0 ? Description : Path.GetFileNameWithoutExtension(Filename);

        public override string ToString() => DisplayName;
    }

    /// <summary>A track shape of tsection.dat for the library (P3): file, shape number, road shape, junction (paths share a start).</summary>
    public sealed class TrackShapeInfo
    {
        public string FileName;
        public uint Index = uint.MaxValue;
        public bool Road;
        public bool Junction;

        public void MarkOn(LibraryEntry e)
        {
            if (Index == uint.MaxValue) return;
            e.Extra["SectionIdx"] = Index.ToString(CultureInfo.InvariantCulture);
            if (Road) e.Extra["Road"] = "1";
            if (Junction) e.Extra["Junction"] = "1";
        }
    }

    /// <summary>The library of one route.</summary>
    public sealed class ReferenceLibrary
    {
        public readonly List<LibraryEntry> Entries = new List<LibraryEntry>();
        /// <summary>The route's main .ref file, or null when it has none.</summary>
        public string RefPath;
        /// <summary>Problems met while reading (one line each).</summary>
        public readonly List<string> Problems = new List<string>();

        public const string BrowsedClass = "(not in .ref)";
        public const string GlobalClass = "(Global shapes)";
        public const string TrackClass = "(Track shapes)";
        public const string ForestClass = "(forest)";

        /// <summary>Class names in .ref order, browsed shapes last.</summary>
        public List<string> Classes()
        {
            var list = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in Entries.Where(e => !e.Browsed))
                if (seen.Add(e.Class)) list.Add(e.Class);
            if (Entries.Any(e => e.Browsed && e.Class == BrowsedClass)) list.Add(BrowsedClass);
            if (Entries.Any(e => e.Browsed && e.Class == TrackClass)) list.Add(TrackClass);
            if (Entries.Any(e => e.Browsed && e.Class == GlobalClass)) list.Add(GlobalClass);
            return list;
        }

        public LibraryEntry Find(string key) => Entries.FirstOrDefault(e => e.Key == key);

        /// <summary>Entries whose description, file name or class contains every word of the search text.</summary>
        public IEnumerable<LibraryEntry> Search(string text, string cls = null, bool placeableOnly = false)
        {
            // Every word must appear somewhere (wildcard at both ends); * and ? inside a word are wildcards.
            var words = (text ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(w => new Regex(Regex.Escape(w.ToLowerInvariant()).Replace("\\*", ".*").Replace("\\?", "."), RegexOptions.CultureInvariant))
                .ToArray();
            foreach (var e in Entries)
            {
                // "Placeable now only" does not hide the track / global shape classes when one of them is chosen.
                if (placeableOnly && !e.Placeable && !(cls != null && (cls == TrackClass || cls == GlobalClass))) continue;
                if (cls != null && !e.Class.Equals(cls, StringComparison.OrdinalIgnoreCase)) continue;
                var hay = (e.Description + " " + string.Join(" ", e.Filenames) + " " + e.Class + " " + e.Kind).ToLowerInvariant();
                if (words.All(w => w.IsMatch(hay)))
                    yield return e;
            }
        }
    }

    /// <summary>Where a route's object library is kept.</summary>
    public interface IReferenceStore
    {
        string Name { get; }
        ReferenceLibrary Load(string routePath);
        /// <summary>Add browsed entries to the library file (with a backup); they stop being "not in .ref".</summary>
        StoreResult AddEntries(ReferenceLibrary library, string routePath, IEnumerable<LibraryEntry> entries, string cls);
    }

    /// <summary>The favorites and recently used entries (by LibraryEntry.Key) of one route.</summary>
    public sealed class LibraryUserLists
    {
        public readonly List<string> Favorites = new List<string>();
        public readonly List<string> RecentlyUsed = new List<string>();
        /// <summary>The favorites as last read or saved (to know when a backup is due).</summary>
        public List<string> SavedFavorites = new List<string>();

        public bool IsFavorite(string key) => Favorites.Any(f => string.Equals(f, key, StringComparison.OrdinalIgnoreCase));

        public bool AddFavorite(string key)
        {
            if (string.IsNullOrEmpty(key) || IsFavorite(key)) return false;
            Favorites.Add(key);
            return true;
        }

        public bool RemoveFavorite(string key) => Favorites.RemoveAll(f => string.Equals(f, key, StringComparison.OrdinalIgnoreCase)) > 0;

        /// <summary>Put key first in RecentlyUsed, keeping at most max entries.</summary>
        public void Used(string key, int max)
        {
            if (string.IsNullOrEmpty(key)) return;
            RecentlyUsed.RemoveAll(r => string.Equals(r, key, StringComparison.OrdinalIgnoreCase));
            RecentlyUsed.Insert(0, key);
            while (RecentlyUsed.Count > Math.Max(1, max))
                RecentlyUsed.RemoveAt(RecentlyUsed.Count - 1);
        }
    }

    public interface IFavoritesStore
    {
        string Name { get; }
        LibraryUserLists Load(string routePath);
        StoreResult Save(string routePath, LibraryUserLists lists);
    }

    // ==================================================================== MSTS stores

    public sealed class MstsReferenceStore : IReferenceStore
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public string Name => "MSTS .ref";

        /// <summary>The route's .ref: named like the .trk (MSTS), else like the .tdb, else the only .ref there.</summary>
        public static string FindRefFile(string routePath)
        {
            if (!Directory.Exists(routePath)) return null;
            var refs = Directory.GetFiles(routePath, "*.ref");
            if (refs.Length == 0) return null;
            foreach (var pattern in new[] { "*.trk", "*.tdb" })
                foreach (var f in Directory.GetFiles(routePath, pattern))
                {
                    var want = Path.ChangeExtension(f, ".ref");
                    var hit = refs.FirstOrDefault(r => r.Equals(want, StringComparison.OrdinalIgnoreCase));
                    if (hit != null) return hit;
                }
            return refs.OrderBy(r => r, StringComparer.OrdinalIgnoreCase).First();
        }

        /// <summary>The route's SHAPES folder (any letter case), or null.</summary>
        public static string ShapesFolder(string routePath)
        {
            if (!Directory.Exists(routePath)) return null;
            return Directory.GetDirectories(routePath).FirstOrDefault(d => Path.GetFileName(d).Equals("SHAPES", StringComparison.OrdinalIgnoreCase));
        }

        public ReferenceLibrary Load(string routePath)
        {
            var lib = new ReferenceLibrary { RefPath = FindRefFile(routePath) };
            if (lib.RefPath == null)
                lib.Problems.Add("The route has no .ref file; only shapes from SHAPES are listed.");
            else
                ReadFile(lib, lib.RefPath, routePath, 0);

            var addons = Directory.Exists(routePath)
                ? Directory.GetDirectories(routePath).FirstOrDefault(d => Path.GetFileName(d).Equals("addons", StringComparison.OrdinalIgnoreCase))
                : null;
            if (addons != null)
                foreach (var f in Directory.GetFiles(addons, "*.ref").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                    ReadFile(lib, f, routePath, 0);

            AddBrowsed(lib, routePath);
            AddGlobalShapes(lib, routePath);
            return lib;
        }

        void ReadFile(ReferenceLibrary lib, string path, string routePath, int depth)
        {
            StfDocument doc;
            try
            {
                doc = StfDocument.FromBytes(File.ReadAllBytes(path));
            }
            catch (Exception error)
            {
                lib.Problems.Add(Path.GetFileName(path) + ": not read (" + error.Message + ")");
                return;
            }
            foreach (var block in doc.Blocks)
            {
                var name = block.Name;
                if (name.Equals("include", StringComparison.OrdinalIgnoreCase))
                {
                    var inc = block.Values.FirstOrDefault();
                    if (inc == null || depth > 4) continue;
                    var incPath = Path.Combine(Path.GetDirectoryName(path) ?? routePath, Unquote(inc.Raw));
                    if (File.Exists(incPath)) ReadFile(lib, incPath, routePath, depth + 1);
                    else lib.Problems.Add(Path.GetFileName(path) + ": include file not found: " + Unquote(inc.Raw));
                    continue;
                }
                if (name.Equals("skip", StringComparison.OrdinalIgnoreCase) || name.Equals("comment", StringComparison.OrdinalIgnoreCase) || name.Length == 0)
                    continue;
                var entry = FromBlock(block);
                entry.Source = path;
                if (entry.Class.Length > 0)
                    lib.Entries.Add(entry);
            }
        }

        static LibraryEntry FromBlock(StfBlock block)
        {
            var e = new LibraryEntry { Kind = block.Name };
            foreach (var b in block.Blocks)
            {
                var first = b.Values.FirstOrDefault();
                var text = first != null ? Unquote(first.Raw) : "";
                switch (b.Name.ToLowerInvariant())
                {
                    case "class": e.Class = text.Trim(); break;
                    case "filename": if (text.Length > 0) e.Filenames.Add(text); break;
                    case "align": e.Align = text; break;
                    case "description": e.Description = string.Join(" ", b.Values.Select(v => Unquote(v.Raw))); break;
                    case "selectionmethod": e.SelectionMethod = text; break;
                    case "shadow": e.Shadow = text; break;
                    case "nodirlight": e.NoDirLight = true; break;
                    case "staticflags": e.StaticFlags = text; break;
                    case "randomrotx": SetRange(ref e.RandomRotation, 0, b); break;
                    case "randomroty": SetRange(ref e.RandomRotation, 2, b); break;
                    case "randomrotz": SetRange(ref e.RandomRotation, 4, b); break;
                    case "randomtranslationx": SetRange(ref e.RandomTranslation, 0, b); break;
                    case "randomtranslationy": SetRange(ref e.RandomTranslation, 2, b); break;
                    case "randomtranslationz": SetRange(ref e.RandomTranslation, 4, b); break;
                    case "treetexture":
                        e.Extra[b.Name] = text;
                        if (text.Length > 0) e.Filenames.Add(text);
                        break;
                    default:
                        e.Extra[b.Name] = string.Join(" ", b.Values.Select(v => Unquote(v.Raw)));
                        break;
                }
            }
            return e;
        }

        static void SetRange(ref float[] range, int at, StfBlock b)
        {
            var v = b.Values.Select(x => float.TryParse(Unquote(x.Raw), NumberStyles.Float, Inv, out var f) ? f : 0f).ToArray();
            if (v.Length < 2) return;
            if (range == null) range = new float[6];
            range[at] = v[0];
            range[at + 1] = v[1];
        }

        static string Unquote(string raw)
        {
            if (raw == null) return "";
            raw = raw.Trim();
            if (raw.Length >= 2 && raw[0] == '"' && raw[raw.Length - 1] == '"')
                raw = raw.Substring(1, raw.Length - 2).Replace("\\n", " ");
            return raw;
        }

        static void AddBrowsed(ReferenceLibrary lib, string routePath)
        {
            var shapes = ShapesFolder(routePath);
            if (shapes == null) return;
            var named = new HashSet<string>(lib.Entries.SelectMany(e => e.Filenames).Select(f => f.Replace('/', '\\')), StringComparer.OrdinalIgnoreCase);
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(shapes, "*.s", SearchOption.AllDirectories).ToList(); }
            catch (Exception error) { lib.Problems.Add("SHAPES not listed: " + error.Message); return; }
            foreach (var file in files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                var rel = file.Substring(shapes.Length).TrimStart('\\', '/').Replace('/', '\\');
                if (named.Contains(rel) || ORE.TrackDb.SpikeSwitchShapes.IsSwitchName(rel)) continue;   // switches are listed as track
                var e = new LibraryEntry
                {
                    Kind = "Static",
                    Class = ReferenceLibrary.BrowsedClass,
                    Align = "None",
                    Description = Path.GetFileNameWithoutExtension(rel),
                    Source = file,
                    Browsed = true,
                };
                e.Filenames.Add(rel);
                lib.Entries.Add(e);
            }
        }

        /// <summary>The content folder's Global\SHAPES (route folder's grandparent, any letter case), or null.</summary>
        public static string GlobalShapesFolder(string routePath)
        {
            try
            {
                // Trailing \ removed first: GetParent("M:\ROUTES\X\") is the route folder itself, not ROUTES.
                var route = Path.GetFullPath(routePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                var content = Directory.GetParent(route)?.Parent?.FullName;
                if (content == null) return null;
                var global = Directory.GetDirectories(content).FirstOrDefault(d => Path.GetFileName(d).Equals("GLOBAL", StringComparison.OrdinalIgnoreCase));
                return global == null ? null : Directory.GetDirectories(global).FirstOrDefault(d => Path.GetFileName(d).Equals("SHAPES", StringComparison.OrdinalIgnoreCase));
            }
            catch { return null; }
        }

        /// <summary>Global\SHAPES (track and other shared shapes): listed for track laying (P3), not placeable as objects.</summary>
        static void AddGlobalShapes(ReferenceLibrary lib, string routePath)
        {
            var shapes = GlobalShapesFolder(routePath);
            if (shapes == null) return;
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(shapes, "*.s", SearchOption.TopDirectoryOnly).ToList(); }
            catch (Exception error) { lib.Problems.Add("Global SHAPES not listed: " + error.Message); return; }
            foreach (var file in files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                var e = new LibraryEntry
                {
                    Kind = "Track",
                    Class = ReferenceLibrary.GlobalClass,
                    Align = "None",
                    Description = Path.GetFileNameWithoutExtension(file),
                    Source = file,
                    Browsed = true,
                };
                e.Filenames.Add(Path.GetFileName(file));
                lib.Entries.Add(e);
            }
        }

        /// <summary>The track shapes named in tsection.dat (global and the route's own), as MSTS RE lists them for
        /// track laying: class "(Track shapes)", kind Track (not placeable as objects yet). Global\SHAPES entries of the same
        /// file move to this class; a file that is neither there nor in the route's SHAPES is counted as missing.
        /// Returns (listed, missing).</summary>
        public static (int Listed, int Missing) AddTrackShapes(ReferenceLibrary lib, IEnumerable<string> fileNames, string routePath) =>
            AddTrackShapes(lib, fileNames.Select(f => new TrackShapeInfo { FileName = f, Index = uint.MaxValue }), routePath);

        /// <summary>As above, with each shape's tsection number and flags, so the entries can be placed (P3).</summary>
        public static (int Listed, int Missing) AddTrackShapes(ReferenceLibrary lib, IEnumerable<TrackShapeInfo> shapes, string routePath)
        {
            var global = GlobalShapesFolder(routePath);
            var routeShapes = MstsReferenceStore.ShapesFolder(routePath);
            var byFile = lib.Entries.Where(e => e.Browsed && e.Class == ReferenceLibrary.GlobalClass && e.Filenames.Count == 1)
                .GroupBy(e => e.Filenames[0], StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int listed = 0, missing = 0;
            foreach (var shape in shapes)
            {
                var name = Path.GetFileName((shape.FileName ?? "").Trim().Trim('"'));
                if (name.Length == 0 || !seen.Add(name)) continue;
                if (byFile.TryGetValue(name, out var known))
                {
                    known.Class = ReferenceLibrary.TrackClass;
                    known.Kind = "Track";
                    shape.MarkOn(known);
                    listed++;
                    continue;
                }
                string found = null;
                foreach (var folder in new[] { global, routeShapes })
                    if (folder != null && File.Exists(Path.Combine(folder, name))) { found = Path.Combine(folder, name); break; }
                if (found == null) { missing++; continue; }
                var e = new LibraryEntry
                {
                    Kind = "Track",
                    Class = ReferenceLibrary.TrackClass,
                    Align = "None",
                    Description = Path.GetFileNameWithoutExtension(name),
                    Source = found,
                    Browsed = true,
                };
                // Track shapes are named from Global\SHAPES, also one that lies in the route's own SHAPES.
                e.Filenames.Add(global != null && Path.GetDirectoryName(found) != global ? Path.GetRelativePath(global, found).Replace('\\', '/') : name);
                shape.MarkOn(e);
                lib.Entries.Add(e);
                listed++;
            }
            return (listed, missing);
        }

        /// <summary>P3: "Dynamic track" and "Dynamic road" (straight Dyntrack, laid like a shape) and "Spike track" and "Spike road"
        /// (Place starts a spike path) at the top of the track shapes class.</summary>
        public static void AddDynamicEntries(ReferenceLibrary lib)
        {
            var at = 0;
            foreach (var road in new[] { false, true })
                foreach (var spike in new[] { false, true })
                {
                    var e = new LibraryEntry
                    {
                        Kind = "Track",
                        Class = ReferenceLibrary.TrackClass,
                        Align = "None",
                        Description = (spike ? "Spike " : "Dynamic ") + (road ? "road" : "track") + (spike ? " (along clicked spikes)" : " (straight)"),
                        Source = "ORE",
                        Browsed = true,
                    };
                    e.Extra[spike ? "Spike" : "Dynamic"] = "1";
                    if (road) e.Extra["Road"] = "1";
                    lib.Entries.Insert(at++, e);
                }
        }

        /// <summary>MSTS layout of one entry, as MSTS RE writes it.</summary>
        public static string EntryText(LibraryEntry e)
        {
            var sb = new StringBuilder();
            sb.Append(e.Kind).Append(" (\r\n");
            sb.Append("\tClass\t\t( ").Append(Quote(e.Class)).Append(" )\r\n");
            foreach (var f in e.Filenames)
                sb.Append("\tFilename\t( ").Append(Quote(f)).Append(" )\r\n");
            sb.Append("\tAlign\t\t( ").Append(e.Align.Length > 0 ? e.Align : "None").Append(" )\r\n");
            sb.Append("\tDescription\t( ").Append(Quote(e.Description)).Append(" )\r\n");
            if (e.Shadow.Length > 0) sb.Append("\tShadow\t\t( ").Append(e.Shadow).Append(" )\r\n");
            if (e.NoDirLight) sb.Append("\tNoDirLight\t()\r\n");
            if (e.StaticFlags.Length > 0) sb.Append("\tStaticFlags\t( ").Append(e.StaticFlags).Append(" )\r\n");
            if (e.SelectionMethod.Length > 0) sb.Append("\tSelectionMethod\t( ").Append(e.SelectionMethod).Append(" )\r\n");
            // Values of the kind (PickupType, tree sizes...) as read from another route's .ref.
            foreach (var x in e.Extra.Where(x => !NotWritten.Contains(x.Key)))
                sb.Append("\t").Append(x.Key).Append("\t( ").Append(x.Key.Equals("TreeTexture", StringComparison.OrdinalIgnoreCase) ? Quote(x.Value) : x.Value).Append(" )\r\n");
            sb.Append(")\r\n");
            return sb.ToString();
        }

        /// <summary>Notes ORE keeps on an entry, not fields of a .ref.</summary>
        static readonly HashSet<string> NotWritten = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "SectionIdx", "Road", "Junction", "Dynamic", "Spike", "Item", "PostSet", "Global", "Sections" };

        static string Quote(string s) => "\"" + (s ?? "").Replace("\"", "'") + "\"";

        public StoreResult AddEntries(ReferenceLibrary library, string routePath, IEnumerable<LibraryEntry> entries, string cls)
        {
            var result = new StoreResult();
            var list = entries.Where(e => e.Browsed).ToList();
            if (list.Count == 0) return result;
            var path = library.RefPath ?? Path.Combine(routePath, Path.GetFileName(routePath.TrimEnd('\\', '/')) + ".ref");
            try
            {
                StfDocument doc;
                string text;
                if (File.Exists(path))
                {
                    doc = StfDocument.FromBytes(File.ReadAllBytes(path));
                    text = doc.ToText();
                    var (backup, made) = RouteFileRules.Backup(path, RouteFileRules.Stamp());
                    if (made) result.Backups.Add(backup);
                }
                else
                {
                    doc = new StfDocument { Header = "SIMISA@@@@@@@@@@JINX0r1t______" };
                    text = doc.Header + "\r\n";
                }
                if (!text.EndsWith("\n")) text += "\r\n";
                foreach (var e in list)
                {
                    e.Class = string.IsNullOrWhiteSpace(cls) ? "Added by ORE" : cls.Trim();
                    e.Browsed = false;
                    e.Source = path;
                    text += EntryText(e);
                }
                RouteFileRules.WriteReplacing(path, doc.Encode(text));
                library.RefPath = path;
                result.FilesWritten = 1;
                result.ObjectsSaved = list.Count;
            }
            catch (Exception error)
            {
                result.Problems.Add(Path.GetFileName(path) + ": not written (" + error.Message + ")");
            }
            return result;
        }
    }

    /// <summary>Favorites and recently used entries, kept in the per-route preferences file (ORE-route.ini,
    /// [Favorites] and [RecentlyUsed]). An older ORE-favorites.txt is read when the new file has neither section,
    /// and renamed to ORE-favorites.txt.migrated after the first save.</summary>
    public sealed class MstsFavoritesStore : IFavoritesStore
    {
        /// <summary>The file used before ORE-route.ini (read once, for migration).</summary>
        public const string OldFileName = "ORE-favorites.txt";

        public string Name => RoutePreferences.FileName + " [Favorites] [RecentlyUsed]";

        public static string OldPathFor(string routePath) => Path.Combine(routePath, OldFileName);

        public LibraryUserLists Load(string routePath)
        {
            var lists = new LibraryUserLists();
            var prefs = RoutePreferences.Read(routePath);
            if (prefs.Has(RoutePreferences.FavoritesSection) || prefs.Has(RoutePreferences.RecentlyUsedSection))
            {
                AddKeys(lists.Favorites, prefs.Get(RoutePreferences.FavoritesSection));
                AddKeys(lists.RecentlyUsed, prefs.Get(RoutePreferences.RecentlyUsedSection));
            }
            else
                LoadOld(routePath, lists);
            lists.SavedFavorites = lists.Favorites.ToList();
            return lists;
        }

        static void AddKeys(List<string> into, IEnumerable<string> lines)
        {
            foreach (var line in lines)
            {
                var key = line.Trim().ToLowerInvariant();
                if (key.Length > 0 && !into.Contains(key)) into.Add(key);
            }
        }

        /// <summary>The older ORE-favorites.txt: [Favorites] and [RecentlyUsed] sections, one key per line.</summary>
        static void LoadOld(string routePath, LibraryUserLists lists)
        {
            var path = OldPathFor(routePath);
            if (!File.Exists(path)) return;
            List<string> into = null;
            foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                if (line.Equals("[Favorites]", StringComparison.OrdinalIgnoreCase)) { into = lists.Favorites; continue; }
                if (line.Equals("[RecentlyUsed]", StringComparison.OrdinalIgnoreCase)) { into = lists.RecentlyUsed; continue; }
                if (line.StartsWith("[")) { into = null; continue; }
                if (into != null && !into.Contains(line.ToLowerInvariant())) into.Add(line.ToLowerInvariant());
            }
        }

        public StoreResult Save(string routePath, LibraryUserLists lists)
        {
            StoreResult result;
            try
            {
                result = RoutePreferences.Update(routePath, prefs =>
                {
                    prefs.Set(RoutePreferences.FavoritesSection, lists.Favorites);
                    prefs.Set(RoutePreferences.RecentlyUsedSection, lists.RecentlyUsed);
                });
                lists.SavedFavorites = lists.Favorites.ToList();
                var old = OldPathFor(routePath);
                if (File.Exists(old) && RoutePreferences.Exists(routePath))
                {
                    var migrated = old + ".migrated";
                    if (File.Exists(migrated)) File.Delete(migrated);
                    File.Move(old, migrated);
                }
            }
            catch (Exception error)
            {
                result = new StoreResult();
                result.Problems.Add(RoutePreferences.FileName + ": favorites not written (" + error.Message + ")");
            }
            return result;
        }
    }
}
