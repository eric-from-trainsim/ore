// ORE - Other Route Editor
// File: Formats/Editor/NewRoute.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-23 11:36 UTC  Created (user 2026-12-23: Create new route). Folders, .trk, empty databases,
//                         flat terrain tile(s) and .w files; sigcfg, environments, sounds and so on come from a route on the PC,
//                         as ORE has no template route of its own. Built in a side folder and named at the end.
//   2026-12-23 11:59 UTC  A new route's ORE-route.ini says that it follows Open Rails' grid origin (user).
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using ORE.Imagery;
using ORE.Terrain;
using ORE.TrackDb;

namespace ORE.Formats
{
    public sealed class NewRouteOptions
    {
        public string RoutesFolder, Folder, Name, Description = "";
        /// <summary>The route the support files come from.</summary>
        public string Template;
        /// <summary>All shapes, textures, sounds and the whole .ref of the template; otherwise only what its support files need.</summary>
        public bool CopyEverything;
        public int TileX, TileZ;
        /// <summary>Start of the camera and of the route in the tile, metres.</summary>
        public float X, Z;
        /// <summary>Height of the flat ground, metres.</summary>
        public float Ground;
        /// <summary>Terrain tiles a side: 1, 3 or 5 with the start tile in the middle.</summary>
        public int Tiles = 1;
        /// <summary>A texture of the template's TERRTEX folder.</summary>
        public string GroundTexture;
        public bool Kilometres;
    }

    public static class NewRoute
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly string[] Folders = { "ACTIVITIES", "ENVFILES", @"ENVFILES\TEXTURES", "PATHS", "SERVICES", "SHAPES", "SOUND", "TD", "TERRTEX", "TEXTURES", "TILES", "TRAFFIC", "WORLD" };
        /// <summary>Files in the route folder, gantry.dat and clocks.dat included.</summary>
        static readonly string[] Files = { "sigcfg.dat", "sigscr.dat", "ttype.dat", "carspawn.dat", "deer.haz", "spotter.haz", "forests.dat", "speedpost.dat", "ssource.dat", "telepole.dat", "gantry.dat" };
        /// <summary>Open Rails' own versions in the OpenRails folder.</summary>
        static readonly string[] OpenRailsFiles = { "sigcfg.dat", "sigscr.dat", "carspawn.dat", "clocks.dat" };
        const string DefaultEnvironment = "Environment (\r\n\t\tSpringClear ( sun.env )\r\n\t\tSpringRain ( rain.env )\r\n\t\tSpringSnow ( snow.env )\r\n\t\tSummerClear ( sun.env )\r\n\t\tSummerRain ( rain.env )\r\n\t\tSummerSnow ( snow.env )\r\n\t\tAutumnClear ( sun.env )\r\n\t\tAutumnRain ( rain.env )\r\n\t\tAutumnSnow ( snow.env )\r\n\t\tWinterClear ( sun.env )\r\n\t\tWinterRain ( rain.env )\r\n\t\tWinterSnow ( snow.env )\r\n\t)";

        static string Dir(string folder, string name) => Directory.Exists(folder) ? Directory.GetDirectories(folder).FirstOrDefault(d => string.Equals(Path.GetFileName(d), name, StringComparison.OrdinalIgnoreCase)) : null;

        static string FileIn(string folder, string name)
        {
            foreach (var part in name.Split('\\', '/').SkipLast(1)) folder = folder == null ? null : Dir(folder, part);
            name = name.Split('\\', '/').Last();
            return folder != null && Directory.Exists(folder) ? Directory.GetFiles(folder).FirstOrDefault(f => string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase)) : null;
        }

        static string ReadText(string path) { using (var reader = new StreamReader(path, Encoding.Latin1, true)) return reader.ReadToEnd(); }

        /// <summary>A folder name from a route name: what Windows and the MSTS files can hold.</summary>
        public static string FolderName(string name) => Regex.Replace(Regex.Replace(name ?? "", @"[^A-Za-z0-9 _\-]", ""), @"\s+", "_").Trim('_');

        /// <summary>Why a route can't be a template, or null.</summary>
        public static string TemplateProblem(string route)
        {
            if (string.IsNullOrEmpty(route) || !Directory.Exists(route)) return "Choose a route to take the signal, environment and sound files from.";
            var missing = new List<string>();
            if (FileIn(route, "sigcfg.dat") == null && FileIn(route, @"OpenRails\sigcfg.dat") == null) missing.Add("sigcfg.dat");
            if (FileIn(route, "ttype.dat") == null) missing.Add("ttype.dat");
            foreach (var name in Regex.Matches(EnvironmentOf(route), @"[^\s()""]+\.env", RegexOptions.IgnoreCase).Select(m => m.Value).Distinct(StringComparer.OrdinalIgnoreCase))
                if (FileIn(route, @"ENVFILES\" + name) == null) missing.Add(@"ENVFILES\" + name);
            if (missing.Count > 0) return Path.GetFileName(route.TrimEnd('\\', '/')) + " can't be used: " + string.Join(", ", missing.Take(4)) + " missing. Open Rails needs these files to open a route.";
            var tiles = Dir(route, "TILES");
            if (tiles == null || !Directory.EnumerateFiles(tiles).Any(f => f.EndsWith(".t", StringComparison.OrdinalIgnoreCase))) return Path.GetFileName(route.TrimEnd('\\', '/')) + " can't be used: it has no terrain tile.";
            return GroundTextures(route).Count == 0 ? Path.GetFileName(route.TrimEnd('\\', '/')) + " can't be used: no texture in its TERRTEX folder." : null;
        }

        static string EnvironmentOf(string route)
        {
            var trk = RouteTrkFile.Find(route);
            return (trk == null ? null : RouteTrkFile.Read(trk).BlockText("Environment")) ?? DefaultEnvironment;
        }

        /// <summary>The textures a flat ground can have, terrain.ace first.</summary>
        public static List<string> GroundTextures(string route)
        {
            var folder = Dir(route ?? "", "TERRTEX");
            return folder == null ? new List<string>() : Directory.GetFiles(folder).Where(f => new[] { ".ace", ".dds" }.Contains(Path.GetExtension(f).ToLowerInvariant())).Select(Path.GetFileName)
                .Where(n => !n.StartsWith("microtex", StringComparison.OrdinalIgnoreCase) && n.IndexOf("_paint_", StringComparison.OrdinalIgnoreCase) < 0)
                .OrderBy(n => Path.GetFileNameWithoutExtension(n).Equals("terrain", StringComparison.OrdinalIgnoreCase) ? 0 : 1).ThenBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>What stops the route from being made, or null.</summary>
        public static string Problem(NewRouteOptions o)
        {
            if (string.IsNullOrWhiteSpace(o.Name)) return "Give the route a name.";
            if (string.IsNullOrWhiteSpace(o.Folder) || o.Folder != FolderName(o.Folder)) return "The folder name can have letters, digits, - and _.";
            if (string.IsNullOrEmpty(o.RoutesFolder) || !Directory.Exists(o.RoutesFolder)) return "The content folder has no Routes folder.";
            if (Directory.Exists(Path.Combine(o.RoutesFolder, o.Folder)) || File.Exists(Path.Combine(o.RoutesFolder, o.Folder))) return "Routes\\" + o.Folder + " exists already; choose another folder name.";
            if (Math.Abs(o.TileX) > 16384 || Math.Abs(o.TileZ) > 16384 || o.TileX == 0 && o.TileZ == 0) return "Give the place where the route starts.";
            if (Math.Abs(o.X) > 1024 || Math.Abs(o.Z) > 1024) return "Metres in the tile run from -1024 to 1024.";
            if (o.Tiles != 1 && o.Tiles != 3 && o.Tiles != 5) return "1, 3 or 5 tiles a side.";
            return TemplateProblem(o.Template);
        }

        /// <summary>Makes the route and returns its folder. notes = what came from where, and what the template did not have.</summary>
        public static string Create(NewRouteOptions o, List<string> notes, Action<string> progress = null)
        {
            var problem = Problem(o);
            if (problem != null) throw new InvalidOperationException(problem);
            var target = Path.Combine(o.RoutesFolder, o.Folder);
            // A side folder, so a route that could not be finished never shows up as one.
            var work = Path.Combine(o.RoutesFolder, "~ORE-new-" + o.Folder);
            if (Directory.Exists(work)) throw new IOException(work + " is left from an earlier attempt. Delete it, then try again.");
            Directory.CreateDirectory(work);
            try
            {
                foreach (var f in Folders) Directory.CreateDirectory(Path.Combine(work, f.Replace('\\', Path.DirectorySeparatorChar)));
                progress?.Invoke("Copying the support files...");
                CopySupport(o, work, notes);
                WriteReference(o, work, notes);
                progress?.Invoke("Making the terrain...");
                MakeTerrain(o, work, notes);
                WriteStf(Path.Combine(work, o.Folder + ".tdb"), 'T', "TrackDB (\r\n\tSerial ( 0 )\r\n\tTrackNodes ( 0 )\r\n\tTrItemTable ( 0 )\r\n)");
                WriteStf(Path.Combine(work, o.Folder + ".rdb"), 'T', "TrackDB (\r\n\tSerial ( 0 )\r\n\tTrackNodes ( 0 )\r\n\tTrItemTable ( 0 )\r\n)");
                WriteStf(Path.Combine(work, o.Folder + ".tit"), 'T', "TrItemTable ( 0 )");
                WriteStf(Path.Combine(work, o.Folder + ".rit"), 'T', "TrItemTable ( 0 )");
                RoutePreferences.Update(work, prefs => prefs.Set(RoutePreferences.SettingsSection, new[] { ORE.Geo.GridOrigin.Key + " = " + ORE.Geo.GridOrigin.OpenRails }));
                WritePicture(Path.Combine(work, "graphic.ace"), 256, 192);
                WritePicture(Path.Combine(work, "load.ace"), 640, 480);
                WriteStf(Path.Combine(work, o.Folder + ".trk"), 'r', TrkText(o)); // last: Open Rails lists a folder with a .trk
                Directory.Move(work, target);
                return target;
            }
            catch
            {
                try { Directory.Delete(work, true); } catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { notes?.Add(work + " could not be deleted"); }
                throw;
            }
        }

        static void WriteStf(string path, char kind, string body) => File.WriteAllText(path, "SIMISA@@@@@@@@@@JINX0" + kind + (kind == 'r' ? "1" : "0") + "t______\r\n\r\n" + body + "\r\n", new UnicodeEncoding(false, true));

        static string Quoted(string text) => "\"" + (text ?? "").Replace("\\", "\\\\").Replace("\"", "'").Replace("\r\n", "\n").Replace("\n", "\\n") + "\"";

        static string TrkText(NewRouteOptions o) => string.Join("\r\n", new[]
        {
            "Tr_RouteFile (", "\tRouteID ( " + o.Folder + " )", "\tName ( " + Quoted(o.Name.Trim()) + " )", "\tDescription ( " + Quoted(o.Description) + " )", "\tGraphic ( graphic.ace )", "\tLoadingScreen ( load.ace )",
            "\tFileName ( " + o.Folder + " )", "\tElectrified ( 00000000 )", "\tMountains ( 00000000 )", "\tOverheadWireHeight ( 6 )", "\tPassengerRuleSet ( 0 )", "\tFreightRuleSet ( 0 )", "\tSignalSet ( 0 )", "\tGantrySet ( 0 )",
            "\tTrackGauge ( 0 )", "\tEra ( 0 )", "\tSpeedLimit ( 44.4444 )", "\t" + EnvironmentOf(o.Template), "\tTerrainErrorScale ( 1 )",
            string.Format(Inv, "\tRouteStart ( {0} {1} {2:0.###} {3:0.###} )", o.TileX, o.TileZ, o.X, o.Z),
        }.Concat(o.Kilometres ? new[] { "\tMilepostUnitsKilometers ( )" } : new string[0]).Concat(new[]
        {
            "\tDefaultCrossingSMS ( crossing.sms )", "\tDefaultSignalSMS ( signal.sms )", "\tDefaultWaterTowerSMS ( wtower.sms )", "\tDefaultCoalTowerSMS ( ctower.sms )", "\tDefaultDieselTowerSMS ( dtower.sms )", "\tTempRestrictedSpeed ( 11.176 )", ")",
        }));

        static void CopyTo(string file, string folder, string name = null)
        {
            Directory.CreateDirectory(folder);
            var to = Path.Combine(folder, name ?? Path.GetFileName(file));
            if (File.Exists(to)) return;
            File.Copy(file, to);
            File.SetAttributes(to, File.GetAttributes(to) & ~FileAttributes.ReadOnly);
        }

        static void CopyTree(string from, string to)
        {
            if (from == null) return;
            foreach (var f in Directory.GetFiles(from).Where(f => !f.EndsWith(".bak", StringComparison.OrdinalIgnoreCase))) CopyTo(f, to);
            foreach (var d in Directory.GetDirectories(from)) CopyTree(d, Path.Combine(to, Path.GetFileName(d)));
        }

        static void CopySupport(NewRouteOptions o, string work, List<string> notes)
        {
            var from = o.Template;
            var copied = new List<string>();
            var texts = new List<string>();
            foreach (var name in Files)
                if (FileIn(from, name) is string file) { CopyTo(file, work); copied.Add(name); texts.Add(ReadText(file)); }
            foreach (var name in OpenRailsFiles)
                if (FileIn(from, @"OpenRails\" + name) is string file) { CopyTo(file, Path.Combine(work, "OpenRails")); copied.Add(@"OpenRails\" + name); texts.Add(ReadText(file)); }
            // Signal scripts named in sigcfg.dat lie beside it; Open Rails' C# ones in Script\Signal.
            foreach (var (folder, to) in new[] { (from, work), (Dir(from, "OpenRails"), Path.Combine(work, "OpenRails")) })
                if (folder != null && FileIn(folder, "sigcfg.dat") is string sigcfg)
                    foreach (Match m in Regex.Matches(ReadText(sigcfg), @"ScriptFile\s*\(\s*""?([^"")]+?)""?\s*\)", RegexOptions.IgnoreCase))
                        if (FileIn(folder, m.Groups[1].Value.Trim()) is string script) CopyTo(script, to);
            if (Dir(from, "Script") is string scripts && Dir(scripts, "Signal") is string signals) CopyTree(signals, Path.Combine(work, "Script", "Signal"));
            CopyTree(Dir(from, "ENVFILES"), Path.Combine(work, "ENVFILES"));

            var terrtex = Dir(from, "TERRTEX");
            foreach (var f in Directory.GetFiles(terrtex).Where(f => Path.GetFileName(f).StartsWith("microtex", StringComparison.OrdinalIgnoreCase))) CopyTo(f, Path.Combine(work, "TERRTEX"));

            if (o.CopyEverything)
            {
                foreach (var name in new[] { "SHAPES", "TEXTURES", "SOUND", "TERRTEX" }) CopyTree(Dir(from, name), Path.Combine(work, name));
                copied.Add("all shapes, textures and sounds");
            }
            else
            {
                var n = CopyShapes(from, work, texts, notes);
                CopySounds(from, work);
                copied.Add(n + " shape(s) the files above use, and the .sms sounds");
            }
            notes?.Add("From " + Path.GetFileName(from.TrimEnd('\\', '/')) + ": " + string.Join(", ", copied));
        }

        /// <summary>The shapes named in the copied .dat and .haz files, with their .sd and textures of every season.</summary>
        static int CopyShapes(string from, string work, List<string> texts, List<string> notes)
        {
            var shapes = Dir(from, "SHAPES");
            var textures = Dir(from, "TEXTURES");
            if (shapes == null) return 0;
            var names = texts.SelectMany(t => Regex.Matches(t, @"""([^""\r\n]+\.s)""|(?<![^\s(""])([^\s()""]+\.s)(?![^\s)""])", RegexOptions.IgnoreCase).Select(m => (m.Groups[1].Success ? m.Groups[1] : m.Groups[2]).Value.Trim()))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var images = new HashSet<string>(texts.SelectMany(t => Regex.Matches(t, @"[^\s()""]+\.ace", RegexOptions.IgnoreCase).Select(m => m.Value)), StringComparer.OrdinalIgnoreCase);
            var count = 0;
            foreach (var name in names)
            {
                var file = FileIn(shapes, name);
                if (file == null) continue;
                CopyTo(file, Path.Combine(work, "SHAPES"));
                count++;
                if (FileIn(shapes, Path.ChangeExtension(name, ".sd")) is string sd) CopyTo(sd, Path.Combine(work, "SHAPES"));
                try { images.UnionWith(ObjectImport.TexturesOf(file)); }
                catch (Exception error) { notes?.Add(name + ": its textures could not be read (" + error.Message + ")"); }
            }
            if (textures != null)
                foreach (var image in images)
                    foreach (var season in new[] { "" }.Concat(ObjectImport.Versions))
                        foreach (var extension in new[] { ".ace", ".dds" })
                            if (FileIn(textures, (season.Length > 0 ? season + "\\" : "") + Path.ChangeExtension(image, extension)) is string texture)
                                CopyTo(texture, season.Length > 0 ? Path.Combine(work, "TEXTURES", season) : Path.Combine(work, "TEXTURES"));
            return count;
        }

        static void CopySounds(string from, string work)
        {
            var sound = Dir(from, "SOUND");
            if (sound == null) return;
            foreach (var sms in Directory.GetFiles(sound).Where(f => f.EndsWith(".sms", StringComparison.OrdinalIgnoreCase)))
            {
                CopyTo(sms, Path.Combine(work, "SOUND"));
                foreach (Match m in Regex.Matches(ReadText(sms), @"""([^""\r\n]+\.wav)""|([^\s()""]+\.wav)", RegexOptions.IgnoreCase))
                {
                    var name = (m.Groups[1].Success ? m.Groups[1] : m.Groups[2]).Value;
                    if (name.Contains("..") || name.Contains(':')) continue; // the content folder's own sounds
                    if (FileIn(sound, name) is string wav) CopyTo(wav, Path.GetDirectoryName(Path.Combine(work, "SOUND", name.Replace('\\', Path.DirectorySeparatorChar))));
                }
            }
        }

        /// <summary>&lt;route&gt;.ref: the template's entries whose shape or texture came along, so nothing in the list is missing.</summary>
        static void WriteReference(NewRouteOptions o, string work, List<string> notes)
        {
            var refs = Directory.GetFiles(o.Template).Where(f => f.EndsWith(".ref", StringComparison.OrdinalIgnoreCase)).ToList();
            var source = refs.FirstOrDefault(f => string.Equals(Path.GetFileNameWithoutExtension(f), Path.GetFileName(o.Template.TrimEnd('\\', '/')), StringComparison.OrdinalIgnoreCase)) ?? refs.FirstOrDefault();
            var to = Path.Combine(work, o.Folder + ".ref");
            if (source == null)
            {
                string Entry(string kind, string description) => kind + " (\r\n\tClass ( \"<Interactive Objects>\" )\r\n\tDescription ( \"" + description + "\" )\r\n\tStoreMatrix ()\r\n)";
                WriteStf(to, 'r', string.Join("\r\n", Entry("Platform", "Platform"), Entry("Siding", "Siding"), Entry("CarSpawner", "Car Spawner")));
                return;
            }
            if (o.CopyEverything) { CopyTo(source, work, o.Folder + ".ref"); return; }
            var doc = StfDocument.FromBytes(File.ReadAllBytes(source));
            var dropped = doc.Items.RemoveAll(i => i is StfBlock b && b.Block("Filename") is StfBlock f && f.Values.FirstOrDefault()?.Raw.Trim('"') is string name
                && !name.Equals("DYNTRACK", StringComparison.OrdinalIgnoreCase) && FileIn(work, @"SHAPES\" + name) == null && FileIn(work, @"TEXTURES\" + name) == null);
            File.WriteAllBytes(to, doc.Encode(doc.ToText()));
            if (dropped > 0) notes?.Add(dropped + " .ref entries left out, their files were not copied (File > Import objects from another route brings objects over later)");
        }

        static void MakeTerrain(NewRouteOptions o, string work, List<string> notes)
        {
            var pattern = new MstsTerrainStore(o.Template).AnyTile() ?? throw new InvalidOperationException("No terrain tile of the template route could be read.");
            var texture = o.GroundTexture ?? GroundTextures(o.Template).First();
            var from = Dir(o.Template, "TERRTEX");
            foreach (var season in new[] { "", "Snow", "Spring", "Autumn", "Winter" })
                foreach (var extension in new[] { ".ace", ".dds" })
                    if (FileIn(from, (season.Length > 0 ? season + "\\" : "") + Path.ChangeExtension(texture, extension)) is string file)
                        CopyTo(file, season.Length > 0 ? Path.Combine(work, "TERRTEX", season) : Path.Combine(work, "TERRTEX"));
            // The template tile's usual ground shader (texture and microtex over it) with the chosen texture.
            var shader = pattern.Shaders().FirstOrDefault(s => s.Name.Equals("DetailTerrain", StringComparison.OrdinalIgnoreCase) && s.TexSlots.Count == 2 && s.UvCalcs.Count == 2)?.Clone()
                ?? new TerrainShader { Name = "DetailTerrain", TexSlots = { ("", 1, 0), ("microtex.ace", 1, 1) }, UvCalcs = { (1, 0, 0, 0), (1, 0, 0, 0) } };
            shader.TexSlots[0] = (Path.ChangeExtension(texture, ".ace"), shader.TexSlots[0].A, shader.TexSlots[0].B);
            shader.TexSlots[1] = ("microtex.ace", shader.TexSlots[1].A, shader.TexSlots[1].B);
            var store = new MstsTerrainStore(work);
            const int Samples = 256;
            var world = Path.Combine(work, "WORLD");
            var reach = o.Tiles / 2;
            for (var tx = o.TileX - reach; tx <= o.TileX + reach; tx++)
                for (var tz = o.TileZ - reach; tz <= o.TileZ + reach; tz++)
                {
                    var tile = TerrainTile.CreateLike(pattern, tx, tz, Samples, TerrainTile.TileSize / Samples, store.TilesFolder);
                    tile.OnlyShader(shader);
                    tile.Reencode(o.Ground, o.Ground);
                    for (var i = 0; i < tile.Raw.Length; i++)
                        tile.Raw[i] = (ushort)Math.Max(0, Math.Min(ushort.MaxValue, Math.Round((o.Ground - (double)tile.Floor) / tile.Scale)));
                    store.AddNew(tile);
                    File.WriteAllText(Path.Combine(world, string.Format(Inv, "w{0:+000000;-000000}{1:+000000;-000000}.w", tx, tz)), WorldBlocks.EmptyWorldFile(), new UnicodeEncoding(false, true));
                }
            store.Save();
            notes?.Add(string.Format(Inv, "{0} flat terrain tile(s) around tile {1} {2}, ground {3}", o.Tiles * o.Tiles, o.TileX, o.TileZ, texture));
        }

        /// <summary>A plain picture (sky over ground) for the route list and the loading screen; replace it with your own.</summary>
        static void WritePicture(string path, int width, int height)
        {
            var image = new RgbaImage(width, height);
            for (var y = 0; y < height; y++)
            {
                var sky = y < height * 0.62;
                var t = sky ? y / (height * 0.62) : (y - height * 0.62) / (height * 0.38);
                var (r, g, b) = sky ? (90 + 110 * t, 140 + 80 * t, 200 + 35 * t) : (110 - 45 * t, 130 - 45 * t, 70 - 30 * t);
                for (var x = 0; x < width; x++)
                {
                    var i = (y * width + x) * 4;
                    image.Data[i] = (byte)r; image.Data[i + 1] = (byte)g; image.Data[i + 2] = (byte)b; image.Data[i + 3] = 255;
                }
            }
            TextureWriters.WriteAce(image, path);
        }
    }
}
