// ORE - Other Route Editor
// File: Formats/Core/ObjectImport.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-22 20:06 UTC  Created (MSTS guide gap G6). Objects from another route: the shape, its .sd, the textures the shape names
//                         with their season and night versions, and the .ref entry. Nothing in this route is overwritten unless
//                         asked, and then with a .bak.
//   2026-12-23 11:31 UTC  T1: asks RouteAccess first (read-only route).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Orts.Formats.Msts;

namespace ORE.Formats
{
    public static class ObjectImport
    {
        /// <summary>Folders below TEXTURES that hold other versions of a texture.</summary>
        public static readonly string[] Versions = { "Snow", "Night", "Autumn", "Spring", "Winter", "AutumnSnow", "SpringSnow", "WinterSnow" };

        public enum FileState { New, Same, Differs }

        public sealed class ImportFile
        {
            public string From, To;
            public FileState State;
            public override string ToString() => Path.GetFileName(From);
        }

        public sealed class Plan
        {
            public readonly List<LibraryEntry> Entries = new List<LibraryEntry>();
            public readonly List<ImportFile> Files = new List<ImportFile>();
            /// <summary>Files the objects need that the other route doesn't have.</summary>
            public readonly List<string> Missing = new List<string>();
            public readonly List<string> Skipped = new List<string>();
            public int Count(FileState s) => Files.Count(f => f.State == s);
        }

        /// <summary>Kinds that can be taken over: those whose files are only a shape or a texture. Signals and speed posts also need sigcfg.dat / speedpost.dat.</summary>
        public static bool CanImport(LibraryEntry e) => e != null && e.Filenames.Count > 0 && !e.IsTrackShape && !e.Extra.ContainsKey("Item")
            && (LibraryEntry.PlaceableKinds.Contains(e.Kind) || new[] { "LevelCr", "Pickup", "Hazard" }.Contains(e.Kind, StringComparer.OrdinalIgnoreCase));

        static bool TextureKind(LibraryEntry e) => e.Kind.Equals("Transfer", StringComparison.OrdinalIgnoreCase) || e.Kind.Equals("Forest", StringComparison.OrdinalIgnoreCase);

        /// <summary>A folder or file inside a folder, any letter case; the given spelling when there is none.</summary>
        static string Find(string folder, string name)
        {
            var path = folder;
            foreach (var part in name.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var straight = Path.Combine(path, part);
                if (!File.Exists(straight) && !Directory.Exists(straight) && Directory.Exists(path))
                    straight = Directory.EnumerateFileSystemEntries(path).FirstOrDefault(f => Path.GetFileName(f).Equals(part, StringComparison.OrdinalIgnoreCase)) ?? straight;
                path = straight;
            }
            return path;
        }

        /// <summary>The texture names a shape file uses.</summary>
        public static List<string> TexturesOf(string shapePath) =>
            ((IEnumerable<string>)new ShapeFile(shapePath, true).shape?.images ?? new string[0]).Where(i => !string.IsNullOrWhiteSpace(i)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>The file of a texture in a folder: the .dds or .ace Open Rails would load, or both when both are there.</summary>
        public static List<string> TextureFiles(string folder, string name) =>
            new[] { ".ace", ".dds" }.Select(x => Find(folder, Path.ChangeExtension(name, x))).Where(File.Exists).ToList();

        public static Plan Prepare(string fromRoute, string toRoute, IEnumerable<LibraryEntry> entries)
        {
            var plan = new Plan();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var fromShapes = Find(fromRoute, "SHAPES"); var toShapes = Find(toRoute, "SHAPES");
            var fromTextures = Find(fromRoute, "TEXTURES"); var toTextures = Find(toRoute, "TEXTURES");
            void Add(string from, string toFolder, string relative)
            {
                if (!seen.Add(from)) return;
                var to = Find(toFolder, relative);
                plan.Files.Add(new ImportFile { From = from, To = to, State = !File.Exists(to) ? FileState.New : SameBytes(from, to) ? FileState.Same : FileState.Differs });
            }
            void Texture(string name, string user)
            {
                name = name.Replace('/', '\\');
                var files = TextureFiles(fromTextures, name);
                if (files.Count == 0) { var text = "texture " + name + " (" + user + ")"; if (!plan.Missing.Contains(text)) plan.Missing.Add(text); }
                foreach (var f in files) Add(f, toTextures, Path.ChangeExtension(name, Path.GetExtension(f)));
                foreach (var version in Versions)
                    foreach (var f in TextureFiles(Find(fromTextures, version), name)) Add(f, toTextures, version + "\\" + Path.ChangeExtension(name, Path.GetExtension(f)));
            }
            foreach (var e in entries)
            {
                if (!CanImport(e)) { plan.Skipped.Add(e.DisplayName + ": " + e.Kind + " needs more than a shape (sigcfg.dat, speedpost.dat or track), so it is not imported"); continue; }
                if (TextureKind(e)) { foreach (var f in e.Filenames) Texture(f, e.DisplayName); plan.Entries.Add(e); continue; }
                var any = false;
                foreach (var name in e.Filenames)
                {
                    var shape = Find(fromShapes, name);
                    if (!File.Exists(shape)) { plan.Missing.Add("shape " + name); continue; }
                    any = true;
                    Add(shape, toShapes, name);
                    var sd = Find(fromShapes, Path.ChangeExtension(name, ".sd"));
                    if (File.Exists(sd)) Add(sd, toShapes, Path.ChangeExtension(name, ".sd"));
                    else plan.Missing.Add(Path.ChangeExtension(name, ".sd") + " (the shape works without it, but has no season textures or bounding box)");
                    try { foreach (var t in TexturesOf(shape)) Texture(t, Path.GetFileName(shape)); }
                    catch (Exception error) { plan.Missing.Add("textures of " + name + ": the shape could not be read (" + error.Message + ")"); }
                }
                if (any) plan.Entries.Add(e);
                else plan.Skipped.Add(e.DisplayName + ": its shape is missing in the other route");
            }
            return plan;
        }

        static bool SameBytes(string a, string b) => new FileInfo(a).Length == new FileInfo(b).Length && File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));

        /// <summary>Copies the files and adds the .ref entries this route doesn't have. replace = also files that differ (a .bak of the route's own first).</summary>
        public static (int Copied, int Kept, int Entries, List<string> Problems) Run(Plan plan, string toRoute, ReferenceLibrary library, IReferenceStore references, bool replace)
        {
            var problems = new List<string>();
            int copied = 0, kept = 0;
            foreach (var f in plan.Files)
            {
                try
                {
                    if (f.State == FileState.Same) continue;
                    if (f.State == FileState.Differs)
                    {
                        if (!replace) { kept++; continue; }
                        RouteFileRules.Backup(f.To, RouteFileRules.Stamp());
                    }
                    RouteAccess.Demand(f.To);
                    Directory.CreateDirectory(Path.GetDirectoryName(f.To));
                    File.Copy(f.From, f.To, f.State == FileState.Differs);
                    File.SetAttributes(f.To, File.GetAttributes(f.To) & ~FileAttributes.ReadOnly);
                    copied++;
                }
                catch (Exception error) { problems.Add(Path.GetFileName(f.To) + ": " + error.Message); }
            }
            var known = new HashSet<string>(library.Entries.Where(e => !e.Browsed).Select(e => e.Kind + "|" + e.Filename), StringComparer.OrdinalIgnoreCase);
            var added = 0;
            foreach (var group in plan.Entries.Where(e => !known.Contains(e.Kind + "|" + e.Filename)).GroupBy(e => e.Browsed || e.Class.Length == 0 ? "Imported" : e.Class, StringComparer.OrdinalIgnoreCase))
            {
                var copies = group.Select(e => Copy(e)).ToList();
                var result = references.AddEntries(library, toRoute, copies, group.Key);
                problems.AddRange(result.Problems);
                added += result.ObjectsSaved;
            }
            return (copied, kept, added, problems);
        }

        static LibraryEntry Copy(LibraryEntry e)
        {
            var c = new LibraryEntry { Kind = e.Kind, Class = e.Class, Align = e.Align, Description = e.Description, SelectionMethod = e.SelectionMethod, Shadow = e.Shadow, NoDirLight = e.NoDirLight,
                StaticFlags = e.StaticFlags, RandomRotation = e.RandomRotation, RandomTranslation = e.RandomTranslation, Browsed = true };
            c.Filenames.AddRange(e.Filenames);
            foreach (var x in e.Extra) c.Extra[x.Key] = x.Value;
            return c;
        }
    }
}
