// ORE - Other Route Editor
// File: TrackDb/RouteScan.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-22 20:06 UTC  Created (MSTS guide gaps). Reads every .w object of the route (with unsaved edits) for Find object (G10) and
//                         the object checks: doubles (C3), missing season and night textures (C4), objects per tile (C5).
//   2026-12-23 11:32 UTC  T4 (user): Deep(), objects far below the ground.
//   2026-12-28 17:23 UTC  Read tells how far it is (WorkProgress).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Orts.Formats.Msts;
using Orts.Viewer3D;

namespace ORE.TrackDb
{
    public sealed class ScannedObject
    {
        public PieceKey Key;
        public string Kind, FileName;
        public Vector3 Position;
        /// <summary>Rotation as numbers, to tell doubles apart.</summary>
        public float A, B, C, D;
        public bool HasItems, Global;
        public WorldItemRef ItemRef;
        public bool IsTrack => Kind == "TrackObj" || Kind == "DyntrackObj";
    }

    public static class RouteScan
    {
        /// <summary>MSTS guide: more objects than this on a tile is asking for trouble.</summary>
        public const int TileLimit = 1500;

        /// <summary>Background thread: all objects of the route.</summary>
        public static List<ScannedObject> Read(string routePath, List<string> problems, Action<string> progress = null)
        {
            var list = new List<ScannedObject>();
            var folder = Path.Combine(routePath, "WORLD");
            if (!Directory.Exists(folder)) return list;
            var files = Directory.GetFiles(folder, "w*.w");
            WorkProgress.Step("Reading the world files", 0, 1, files.Length);
            for (var i = 0; i < files.Length; i++)
            {
                WorkProgress.At(i);
                if (i % 100 == 0) progress?.Invoke("Reading .w files " + i + " of " + files.Length + "...");
                if (!TrackPieces.TileOf(Path.GetFileName(files[i]), out var x, out var z)) continue;
                try
                {
                    var world = new Orts.Formats.Msts.WorldFile(TrackPieces.OrtsWorldPath(files[i]));
                    if (world.Tr_Worldfile == null) continue;
                    WorldEdits.Apply(x, z, world);
                    foreach (var w in world.Tr_Worldfile)
                        if (w?.Position != null) list.Add(Of(w, x, z, Path.GetFileName(files[i])));
                }
                catch (Exception error) { problems?.Add(Path.GetFileName(files[i]) + ": " + error.Message); }
            }
            return list;
        }

        public static ScannedObject Of(WorldObject w, int x, int z, string wFile)
        {
            var s = new ScannedObject
            {
                Key = new PieceKey(x, z, (int)w.UID), Kind = w.GetType().Name, FileName = w.FileName ?? "", Position = new Vector3(w.Position.X, w.Position.Y, w.Position.Z),
                ItemRef = TrackPieces.ItemRefOf(w, x, z, wFile), Global = w is TrackObj || (w.StaticFlags & 0x200000) != 0,
            };
            s.HasItems = s.ItemRef != null && s.ItemRef.Ids.Count > 0;
            if (w.QDirection != null) { s.A = w.QDirection.A; s.B = w.QDirection.B; s.C = w.QDirection.C; s.D = w.QDirection.D; }
            else if (w.Matrix3x3 != null) { s.A = w.Matrix3x3.AX; s.B = w.Matrix3x3.AY; s.C = w.Matrix3x3.AZ; s.D = w.Matrix3x3.CX; }
            return s;
        }

        static TrackPose PoseOf(ScannedObject o) => new TrackPose(o.Key.TileX, o.Key.TileZ, o.Position, 0, 0, 0);

        /// <summary>C3: the same object twice in the same place (1 cm) turned the same way. The later one can be deleted, unless it is
        /// track or has track items (the two may share them).</summary>
        public static List<TdbFinding> Doubles(IEnumerable<ScannedObject> objects)
        {
            var list = new List<TdbFinding>();
            var last = new Dictionary<(string, string, long, long, long), ScannedObject>();
            foreach (var o in objects.Where(o => o.FileName.Length > 0 || o.IsTrack).OrderBy(o => o.Key.UiD))
            {
                var key = (o.Kind, o.FileName.ToLowerInvariant(), (long)Math.Round((o.Key.TileX * 2048.0 + o.Position.X) * 50), (long)Math.Round(o.Position.Y * 50.0), (long)Math.Round((o.Key.TileZ * 2048.0 + o.Position.Z) * 50));
                if (!last.TryGetValue(key, out var first)) { last[key] = o; continue; }
                // q and -q are the same turn.
                float Off(float s) => Math.Abs(first.A - s * o.A) + Math.Abs(first.B - s * o.B) + Math.Abs(first.C - s * o.C) + Math.Abs(first.D - s * o.D);
                if (Math.Min(Off(1), Off(-1)) > 0.002f) continue;
                if (o.Kind == "DyntrackObj" && first.Key.TileX == o.Key.TileX && first.Key.TileZ == o.Key.TileZ && first.Key.UiD == o.Key.UiD) continue;
                var fix = !o.IsTrack && !o.HasItems;
                var f = new TdbFinding { Database = ".w", Group = "Same object twice", HasPlace = true, Place = PoseOf(o), Fix = fix ? TdbFix.DeleteObjects : TdbFix.None,
                    Text = o.Kind + " " + o.FileName + " " + o.Key + " lies on UiD " + first.Key.UiD + (o.IsTrack ? "; take one out of the TDB (Z) and delete it" : o.HasItems ? "; look at their track items before deleting one" : "") };
                f.Objects.Add(o.Key);
                list.Add(f);
            }
            return list;
        }

        /// <summary>C5: tiles with more objects than the guide's limit.</summary>
        public static List<TdbFinding> Crowded(IEnumerable<ScannedObject> objects, int limit = TileLimit) =>
            objects.GroupBy(o => (o.Key.TileX, o.Key.TileZ)).Where(g => g.Count() > limit).OrderByDescending(g => g.Count()).Select(g => new TdbFinding
            {
                Database = ".w", Group = "Objects per tile", HasPlace = true, Place = new TrackPose(g.Key.TileX, g.Key.TileZ, new Vector3(0, g.Average(o => o.Position.Y), 0), 0, 0, 0), Fix = TdbFix.None,
                Text = string.Format(CultureInfo.InvariantCulture, "Tile {0} {1} has {2} objects (MSTS guide: about {3}); most used: {4}", g.Key.TileX, g.Key.TileZ, g.Count(), limit,
                    string.Join(", ", g.GroupBy(o => o.FileName, StringComparer.OrdinalIgnoreCase).OrderByDescending(n => n.Count()).Take(3).Select(n => n.Count() + " x " + (n.Key.Length > 0 ? n.Key : n.First().Kind)))),
            }).ToList();

        /// <summary>The lowest land on earth is at -430 m: anything under this is lost, track beside it or not.</summary>
        const float LostHeight = -500;

        /// <summary>T4: objects more than depth metres below the ground (below sea level where the tile has no terrain). Track and what
        /// stands near other track at its own height is left out: a tunnel can be that deep. ground = height at a world x, z.</summary>
        public static List<TdbFinding> Deep(IReadOnlyCollection<ScannedObject> objects, Func<double, double, float?> ground, float depth)
        {
            const double Cell = 500, Near = 500, SameHeight = 50;
            var list = new List<TdbFinding>();
            if (depth <= 0) return list;
            double WX(ScannedObject o) => o.Key.TileX * 2048.0 + o.Position.X;
            double WZ(ScannedObject o) => o.Key.TileZ * 2048.0 + o.Position.Z;
            var track = objects.Where(o => o.IsTrack).ToLookup(o => ((long)Math.Floor(WX(o) / Cell), (long)Math.Floor(WZ(o) / Cell)));
            bool InTunnel(ScannedObject o)
            {
                double x = WX(o), z = WZ(o);
                long cx = (long)Math.Floor(x / Cell), cz = (long)Math.Floor(z / Cell);
                for (var i = cx - 1; i <= cx + 1; i++)
                    for (var j = cz - 1; j <= cz + 1; j++)
                        foreach (var t in track[(i, j)])
                            if (!t.Key.Equals(o.Key) && Math.Abs(t.Position.Y - o.Position.Y) <= SameHeight && (WX(t) - x) * (WX(t) - x) + (WZ(t) - z) * (WZ(t) - z) <= Near * Near) return true;
                return false;
            }
            foreach (var o in objects)
            {
                var height = ground(WX(o), WZ(o));
                var below = (height ?? 0) - o.Position.Y;
                if (below <= depth || (o.Position.Y > LostHeight && InTunnel(o))) continue;
                var fix = !o.IsTrack && !o.HasItems;
                var f = new TdbFinding { Database = ".w", Group = "Far below the ground", HasPlace = true, Place = PoseOf(o), Fix = fix ? TdbFix.DeleteObjects : TdbFix.None,
                    Text = string.Format(CultureInfo.InvariantCulture, "{0} {1} {2} is {3:0} m below {4}{5}", o.Kind, o.FileName, o.Key, below, height.HasValue ? "the ground" : "sea level (no terrain there)",
                        o.IsTrack ? "; take it out of the TDB (Z) before deleting it" : o.HasItems ? "; it has track items, look at them before deleting it" : "") };
                f.Objects.Add(o.Key);
                list.Add(f);
            }
            return list.OrderByDescending(f => (ground(f.Place.TileX * 2048.0 + f.Place.P.X, f.Place.TileZ * 2048.0 + f.Place.P.Z) ?? 0) - f.Place.P.Y).ToList();
        }

        /// <summary>The texture folders Open Rails looks in for the bits of ESD_Alternative_Texture.</summary>
        static readonly (int Bit, string Folder)[] Versions = { (1, "Snow"), (2, "Snow"), (4, "Spring"), (8, "Autumn"), (16, "Winter"), (32, "SpringSnow"), (64, "AutumnSnow"), (128, "WinterSnow"), (256, "Night") };

        /// <summary>C4: textures a shape's .sd promises for a season or the night that are not there. basePath = the folder with GLOBAL.</summary>
        public static List<TdbFinding> MissingVersions(IEnumerable<ScannedObject> objects, string routePath, string basePath, List<string> problems, Action<string> progress = null)
        {
            var missing = new Dictionary<string, (string Text, SortedSet<string> Shapes, ScannedObject First)>(StringComparer.OrdinalIgnoreCase);
            var shapes = objects.Where(o => o.FileName.EndsWith(".s", StringComparison.OrdinalIgnoreCase)).GroupBy(o => (o.Global, o.FileName.ToLowerInvariant())).Select(g => g.First()).ToList();
            var n = 0;
            foreach (var o in shapes)
            {
                if (n++ % 100 == 0) progress?.Invoke("Checking textures of shapes " + n + " of " + shapes.Count + "...");
                var root = o.Global ? Path.Combine(basePath ?? "", "GLOBAL") : routePath;
                var shape = Path.Combine(root, "SHAPES", o.FileName.Replace('\\', Path.DirectorySeparatorChar));
                var sd = Path.ChangeExtension(shape, ".sd");
                if (!File.Exists(shape) || !File.Exists(sd)) continue;
                try
                {
                    var bits = new ShapeDescriptorFile(sd).shape?.ESD_Alternative_Texture ?? 0;
                    if (bits == 0) continue;
                    var folders = Versions.Where(v => (bits & v.Bit) != 0).Select(v => v.Folder).Distinct().ToList();
                    var textures = Path.Combine(root, "TEXTURES");
                    foreach (var image in ORE.Formats.ObjectImport.TexturesOf(shape))
                    {
                        if (ORE.Formats.ObjectImport.TextureFiles(textures, image).Count == 0) continue;   // reported by Open Rails itself
                        foreach (var folder in folders)
                        {
                            if (ORE.Formats.ObjectImport.TextureFiles(Path.Combine(textures, folder), image).Count > 0) continue;
                            var key = root + "|" + folder + "|" + image;
                            if (!missing.TryGetValue(key, out var m)) missing[key] = m = (folder + "\\" + image + (o.Global ? " (GLOBAL)" : ""), new SortedSet<string>(StringComparer.OrdinalIgnoreCase), o);
                            m.Shapes.Add(o.FileName);
                        }
                    }
                }
                catch (Exception error) { problems?.Add(o.FileName + ": " + error.Message); }
            }
            return missing.Values.OrderBy(m => m.Text, StringComparer.OrdinalIgnoreCase).Select(m => new TdbFinding
            {
                Database = "Textures", Group = "Season and night textures", HasPlace = true, Place = PoseOf(m.First), Fix = TdbFix.None,
                Text = m.Text + " is missing; the .sd of " + string.Join(", ", m.Shapes.Take(4)) + (m.Shapes.Count > 4 ? " and " + (m.Shapes.Count - 4) + " more" : "") + " asks for it",
            }).ToList();
        }
    }
}
