// ORE - Other Route Editor
// File: Viewport/ShapeViewerModel.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-28 04:39 UTC  Created. User: a separate window that shows shapes (.s), engines and wagons (.eng, .wag) and whole trains (.con).
//                         This file reads them: triangles, textures by name, where each piece stands. No graphics device and no
//                         open route is needed, so it runs in the background.
//   2026-12-28 06:10 UTC  Track for the shape viewer (ShapeViewerTrack.cs); shapes of GLOBAL take the textures of the open route first.
//   2026-12-28 06:28 UTC  User: the named parts of a shape and their textures, to switch them off one by one (ViewedShape.Nodes, ShapeSwitches).
//   2026-12-28 06:31 UTC  User: animations (ViewedShape.Clips, ShapeViewerMotion.cs); each named part can stand elsewhere than in the file.
//   2026-12-28 06:36 UTC  User: a log of its own for errors in shapes, engines, wagons and consists (ShapeViewerLog); the readers' warnings are kept.
//   2026-12-28 06:41 UTC  Without an open route GLOBAL is found from the content folder, or above the shown file (ContentAbove).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Orts.Formats.Msts;
using Orts.Formats.OR;
using Orts.Parsers.Msts;
using Orts.Viewer3D;
using BoundingBox = Microsoft.Xna.Framework.BoundingBox;

namespace ORE
{
    /// <summary>Triangles of one shape that are drawn alike.</summary>
    public sealed class ViewedPart
    {
        /// <summary>The texture as the shape names it; empty = none.</summary>
        public string Texture = "";
        public bool Blend, Add, Cut;
        /// <summary>Drawn at night only (second sub object of a shape whose .sd says so).</summary>
        public bool Night;
        /// <summary>1 = repeat, 2 = mirror, 3 and 4 = clamp.</summary>
        public int Address = 1;
        public int First, Count;
        /// <summary>The named part it belongs to: an index in ViewedShape.Nodes, -1 = none.</summary>
        public int Node = -1;
        /// <summary>Parts of the same look that follow each other can be drawn together.</summary>
        public string Look = "";
        public BoundingBox Box;
    }

    /// <summary>What is switched off in one shape of one shown file.</summary>
    public sealed class ShapeSwitches
    {
        readonly HashSet<int> Parts = new HashSet<int>();
        readonly HashSet<(int Node, string Texture)> Textures = new HashSet<(int, string)>();
        public bool Any => Parts.Count > 0 || Textures.Count > 0;
        public bool PartOn(int node) => !Parts.Contains(node);
        public bool TextureOn(int node, string texture) => Textures.Count == 0 || !Textures.Contains((node, texture.ToLowerInvariant()));
        public void Part(int node, bool on) { if (on) Parts.Remove(node); else Parts.Add(node); }
        public void Texture(int node, string texture, bool on) { if (on) Textures.Remove((node, texture.ToLowerInvariant())); else Textures.Add((node, texture.ToLowerInvariant())); }
        public void AllOn() { Parts.Clear(); Textures.Clear(); }

        /// <summary>How far each named part is moved from where it stands in the file; null = nothing moves.</summary>
        Matrix[] Moved;
        public bool Moves => Moved != null;
        public Matrix At(int node) => Moved == null || node < 0 ? Matrix.Identity : Moved[node];

        /// <summary>Takes the frames of the animations.</summary>
        public void Pose(ViewedShape shape, List<ShownMotion> motions)
        {
            if (shape.Clips.Count == 0) return;
            var locals = (Matrix[])shape.Rest.Clone();
            foreach (var m in motions) m.Put(shape, locals);
            if (locals.SequenceEqual(shape.Rest)) { Moved = null; return; }
            var moved = new Matrix[shape.Nodes.Length];
            for (var i = 0; i < moved.Length; i++)
            {
                Matrix was = ViewedClip.World(shape.Nodes, shape.Rest, i), now = ViewedClip.World(shape.Nodes, locals, i);
                // A part of no size can't be turned back.
                moved[i] = was == now || Math.Abs(was.Determinant()) < 1e-12f ? Matrix.Identity : Matrix.Invert(was) * now;
            }
            Moved = moved;
        }
    }

    public sealed class ViewedLevel
    {
        /// <summary>Open Rails shows the level up to this distance (m).</summary>
        public float Distance;
        public VertexPositionColorTexture[] Vertices;
        public readonly List<ViewedPart> Parts = new List<ViewedPart>();
        public BoundingBox Box;
        public int Triangles => Vertices.Length / 3;
    }

    /// <summary>One .s file, read once however often it is shown.</summary>
    public sealed class ViewedShape
    {
        public string File;
        public readonly List<ViewedLevel> Levels = new List<ViewedLevel>();
        public List<string> Textures = new List<string>();
        /// <summary>The named parts (matrices) in the order of the file, each with the one it hangs on (-1 = none).</summary>
        public (string Name, int Parent)[] Nodes = new (string, int)[0];
        /// <summary>The place of each named part from the one it hangs on.</summary>
        public Matrix[] Rest = new Matrix[0];
        public List<ViewedClip> Clips = new List<ViewedClip>();
        /// <summary>A named part and everything that hangs on it.</summary>
        public HashSet<int> Below(int node)
        {
            var result = new HashSet<int> { node };
            if (node < 0) return result;
            for (var found = true; found;)
            {
                found = false;
                for (var i = 0; i < Nodes.Length; i++) if (result.Contains(Nodes[i].Parent) && result.Add(i)) found = true;
            }
            return result;
        }
        public ViewedLevel Level(int index) => Levels[Math.Max(0, Math.Min(Levels.Count - 1, index))];
    }

    /// <summary>A shape at its place.</summary>
    public sealed class ViewedPiece
    {
        public ViewedShape Shape;
        public Matrix World = Matrix.Identity;
        /// <summary>Folders searched for its textures, in this order.</summary>
        public string[] TextureFolders;
    }

    /// <summary>What one chosen file shows.</summary>
    public sealed class ViewedFile
    {
        public string File, Name;
        /// <summary>Length over the couplers, for vehicles.</summary>
        public float Length;
        public int Cars;
        public readonly List<ViewedPiece> Pieces = new List<ViewedPiece>();
        public readonly List<string> Problems = new List<string>();
        /// <summary>What the Open Rails readers complained about; the file is shown all the same.</summary>
        public readonly List<string> Warnings = new List<string>();

        public BoundingBox Box(int level)
        {
            var points = new List<Vector3>();
            foreach (var p in Pieces) points.AddRange(p.Shape.Level(level).Box.GetCorners().Select(c => Vector3.Transform(c, p.World)));
            return points.Count == 0 ? new BoundingBox(Vector3.Zero, Vector3.Zero) : BoundingBox.CreateFromPoints(points);
        }
    }

    /// <summary>Reads files for the shape viewer. One per load; not for several threads at once.</summary>
    public sealed class ShapeViewerLoader
    {
        public static readonly string[] Types = { ".s", ".eng", ".wag", ".con" };
        public static bool CanShow(string file) => Types.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase);

        const float Length20 = 6.095f;
        readonly Dictionary<string, ViewedShape> Shapes = new Dictionary<string, ViewedShape>(StringComparer.OrdinalIgnoreCase);
        readonly CancellationToken Stop;

        /// <summary>known = shapes read before; they are not read again.</summary>
        public ShapeViewerLoader(IEnumerable<ViewedShape> known, CancellationToken stop)
        {
            foreach (var s in known) Shapes[s.File] = s;
            Stop = stop;
        }

        /// <summary>The open route: shapes of GLOBAL take its textures.</summary>
        public string RoutePath;

        /// <summary>The folder that holds GLOBAL, when no route is open.</summary>
        public string ContentPath;

        string GlobalShapes() => RoutePath != null ? ORE.Formats.MstsReferenceStore.GlobalShapesFolder(RoutePath) : Child(Child(ContentPath, "GLOBAL"), "SHAPES");

        /// <summary>The folder above a file that holds GLOBAL with SHAPES in it, or null.</summary>
        public static string ContentAbove(string file)
        {
            for (var folder = Path.GetDirectoryName(Path.GetFullPath(file)); folder != null; folder = Path.GetDirectoryName(folder))
                if (Child(Child(folder, "GLOBAL"), "SHAPES") != null) return folder;
            return null;
        }

        /// <summary>Textures of dynamic track: of the route, then of GLOBAL.</summary>
        string[] TrackTextures()
        {
            var global = GlobalShapes();
            var list = new[] { Child(RoutePath, "TEXTURES"), global == null ? null : Child(Path.GetDirectoryName(global), "TEXTURES") }.Where(f => f != null).ToArray();
            return list.Length > 0 ? list : new[] { "" };
        }

        public ViewedTrack DynamicTrack(TrProfile profile) => ViewedTrack.FromProfile(profile, TrackTextures());

        /// <summary>name = a file in GLOBAL\SHAPES or in the route's SHAPES, or a whole path.</summary>
        public ViewedTrack TrackShape(string name, TrackSectionsFile sections)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new FileNotFoundException("no track shape is chosen: Settings > Track > Shape viewer track shape");
            string file;
            if (Path.IsPathRooted(name)) file = File.Exists(name) ? name : null;
            else file = Find(GlobalShapes(), name) ?? Find(Child(RoutePath, "SHAPES"), name);
            if (file == null) throw new FileNotFoundException("track shape " + name + " is not in GLOBAL\\SHAPES: choose another one in Settings > Track > Shape viewer track shape");
            return ViewedTrack.FromShape(Shape(file), TexturesFor(file), sections);
        }

        public ViewedFile Load(string file)
        {
            var warnings = new List<string>();
            var result = ShapeViewerLog.Listener.Collect(warnings, () => Read(Path.GetFullPath(file)));
            result.Warnings.AddRange(warnings.Distinct());
            ShapeViewerLog.Problems(result.File, result.Problems.Distinct().Select(p => "Error: " + p).Concat(result.Warnings.Select(w => "Warning: " + w)));
            return result;
        }

        ViewedFile Read(string file)
        {
            var result = new ViewedFile { File = file, Name = Path.GetFileName(file) };
            try
            {
                switch (Path.GetExtension(file).ToLowerInvariant())
                {
                    case ".s": result.Pieces.Add(new ViewedPiece { Shape = Shape(file), TextureFolders = TexturesFor(file) }); break;
                    case ".con": Train(result, file); break;
                    default:
                        var car = Vehicle(file, result.Problems);
                        result.Length = car.Length; result.Cars = 1;
                        result.Pieces.AddRange(car.Pieces);
                        break;
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception error) { result.Problems.Add(result.Name + ": " + Say(error)); }
            return result;
        }

        /// <summary>A file that is not there gives only its path as the message: mostly an Include of a .wag or .eng.</summary>
        static string Say(Exception error) => error is FileNotFoundException f && f.FileName != null ? "it includes a file that is missing: " + f.FileName
            : error is DirectoryNotFoundException && !error.Message.StartsWith("no ") ? "it includes a file from a folder that is missing: " + error.Message : error.Message;

        #region Files and folders
        /// <summary>A file below a folder, any letter case, with \ or / and .. in the name; null when it is not there.</summary>
        public static string Find(string folder, string name)
        {
            if (folder == null || string.IsNullOrWhiteSpace(name)) return null;
            string path;
            try { path = Path.GetFullPath(Path.Combine(folder, name.Trim().Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar))); }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException) { return null; }
            if (File.Exists(path)) return path;
            if (Path.DirectorySeparatorChar == '\\') return null; // Windows does not look at the case
            var at = Path.GetPathRoot(path);
            foreach (var part in path.Substring(at.Length).Split(Path.DirectorySeparatorChar))
            {
                var next = Path.Combine(at, part);
                if (!File.Exists(next) && !Directory.Exists(next))
                    next = Directory.Exists(at) ? Directory.EnumerateFileSystemEntries(at).FirstOrDefault(f => Path.GetFileName(f).Equals(part, StringComparison.OrdinalIgnoreCase)) : null;
                if (next == null) return null;
                at = next;
            }
            return File.Exists(at) ? at : null;
        }

        static string Child(string folder, string name)
        {
            try { return folder == null || !Directory.Exists(folder) ? null : Directory.EnumerateDirectories(folder).FirstOrDefault(d => Path.GetFileName(d).Equals(name, StringComparison.OrdinalIgnoreCase)); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return null; }
        }

        /// <summary>A shape opened by itself: TEXTURES beside its folder and those of GLOBAL, else its own folder (trains).</summary>
        string[] TexturesFor(string shapeFile)
        {
            var folder = Path.GetDirectoryName(shapeFile);
            var parent = Path.GetDirectoryName(folder);
            var list = new List<string>();
            var beside = Child(parent, "TEXTURES");
            // A shape of GLOBAL takes the textures of the route first, as Open Rails does.
            var own = RoutePath != null && "GLOBAL".Equals(Path.GetFileName(parent), StringComparison.OrdinalIgnoreCase) ? Child(RoutePath, "TEXTURES") : null;
            if (Path.GetFileName(folder).Equals("SHAPES", StringComparison.OrdinalIgnoreCase) && (beside ?? own) != null)
            {
                if (own != null) list.Add(own);
                if (beside != null) list.Add(beside);
                var global = ORE.Formats.MstsReferenceStore.GlobalShapesFolder(parent);
                if (global != null && Child(Path.GetDirectoryName(global), "TEXTURES") is string t) list.Add(t);
                list.Add(folder);
            }
            else
            {
                list.Add(folder);
                if (beside != null) list.Add(beside);
            }
            return list.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        /// <summary>The file Open Rails would load: .dds before .ace, the version's folder first ("" = summer).</summary>
        public static string TextureFile(string[] folders, string name, string version)
        {
            foreach (var folder in folders)
                foreach (var sub in version.Length > 0 ? new[] { version, "" } : new[] { "" })
                    foreach (var ext in new[] { ".dds", ".ace" })
                    {
                        string changed;
                        try { changed = Path.ChangeExtension(name, ext); } catch (ArgumentException) { return null; }
                        var file = Find(sub.Length > 0 ? Path.Combine(folder, sub) : folder, changed);
                        if (file != null) return file;
                    }
            return null;
        }
        #endregion

        #region Shapes
        ViewedShape Shape(string file)
        {
            Stop.ThrowIfCancellationRequested();
            if (Shapes.TryGetValue(file, out var known)) return known;
            var result = new ViewedShape { File = file };
            var shape = new ShapeFile(file, false).shape;
            if (shape?.points == null || shape.lod_controls == null) throw new InvalidDataException("no geometry in " + Path.GetFileName(file));
            var night = false;
            var sd = Find(Path.GetDirectoryName(file), Path.ChangeExtension(Path.GetFileName(file), ".sd"));
            if (sd != null)
                try
                {
                    using (var stf = new STFReader(sd, false))
                        stf.ParseFile(new[] { new STFReader.TokenProcessor("shape", () => night = new ShapeDescriptorFile.SDShape(stf).ESD_SubObj) });
                }
                catch (Exception e) when (!(e is OutOfMemoryException)) { } // the shape shows without it
            var matrices = shape.matrices?.Select(ObjectSelection.XnaMatrixFromMsts).ToArray() ?? new Matrix[0];
            result.Nodes = Nodes(shape);
            result.Rest = matrices;
            try { result.Clips = ViewedClip.Read(shape, result.Nodes, matrices); }
            catch (Exception e) when (!(e is OutOfMemoryException)) { System.Diagnostics.Trace.TraceWarning("ORE shape viewer: animations of {0} not read: {1}", file, e.Message); }
            var count = shape.lod_controls.Max(c => c.distance_levels?.Count ?? 0);
            for (var i = 0; i < count; i++)
            {
                Stop.ThrowIfCancellationRequested();
                var level = Level(shape, shape.lod_controls.Where(c => c.distance_levels?.Count > 0).Select(c => c.distance_levels[Math.Min(i, c.distance_levels.Count - 1)]).ToList(), matrices, night);
                if (level.Vertices.Length > 0) result.Levels.Add(level);
            }
            if (result.Levels.Count == 0) throw new InvalidDataException("no triangles in " + Path.GetFileName(file));
            result.Textures = result.Levels.SelectMany(l => l.Parts).Select(p => p.Texture).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return Shapes[file] = result;
        }

        static (string, int)[] Nodes(shape shape)
        {
            var names = shape.matrices?.Select(m => m.Name ?? "").ToArray() ?? new string[0];
            var parents = Enumerable.Repeat(-1, names.Length).ToArray();
            // Each level has the whole tree; the simple ones may name fewer links.
            foreach (var level in shape.lod_controls.Where(c => c.distance_levels != null).SelectMany(c => c.distance_levels))
            {
                var hierarchy = level.distance_level_header?.hierarchy ?? new int[0];
                for (var i = 0; i < Math.Min(names.Length, hierarchy.Length); i++)
                {
                    if (parents[i] >= 0 || hierarchy[i] < 0 || hierarchy[i] >= names.Length) continue;
                    // A part never hangs on itself, not even by way of others.
                    var at = hierarchy[i];
                    while (at >= 0 && at != i) at = parents[at];
                    if (at < 0) parents[i] = hierarchy[i];
                }
            }
            return names.Select((n, i) => (n, parents[i])).ToArray();
        }

        static readonly Vector3 Sun = Vector3.Normalize(new Vector3(-0.45f, 0.75f, -0.55f));

        /// <summary>Light by the way a face looks: sun from the front left, a weaker light from behind, sky from above.</summary>
        internal static Color Light(Vector3 normal, bool full)
        {
            if (full) return Color.White;
            var sun = Vector3.Dot(normal, Sun);
            var light = 0.42f + 0.10f * normal.Y + 0.48f * Math.Max(0, sun) + 0.16f * Math.Max(0, -sun);
            return new Color(light, light, light, 1f);
        }

        static ViewedLevel Level(shape shape, List<distance_level> controls, Matrix[] matrices, bool nightSubObject)
        {
            var parts = new Dictionary<string, (ViewedPart Part, List<VertexPositionColorTexture> Vertices)>(StringComparer.OrdinalIgnoreCase);
            foreach (var control in controls)
            {
                var hierarchy = control.distance_level_header?.hierarchy ?? new int[0];
                for (var s = 0; s < (control.sub_objects?.Count ?? 0); s++)
                {
                    var sub = control.sub_objects[s];
                    if (sub.vertices == null || sub.primitives == null) continue;
                    foreach (var primitive in sub.primitives)
                    {
                        var indices = primitive.indexed_trilist?.vertex_idxs;
                        if (indices == null || indices.Count == 0) continue;
                        var state = primitive.prim_state_idx >= 0 && primitive.prim_state_idx < shape.prim_states.Count ? shape.prim_states[primitive.prim_state_idx] : null;
                        var vertexState = state != null && state.ivtx_state >= 0 && state.ivtx_state < shape.vtx_states.Count ? shape.vtx_states[state.ivtx_state] : null;
                        var world = Matrix.Identity;
                        var steps = 0;
                        for (var h = vertexState?.imatrix ?? -1; h >= 0 && h < hierarchy.Length && h < matrices.Length && hierarchy[h] != -1 && steps < 256; h = hierarchy[h], steps++) world *= matrices[h];

                        var part = new ViewedPart { Night = nightSubObject && s == 1, Node = vertexState != null && vertexState.imatrix >= 0 && vertexState.imatrix < matrices.Length ? vertexState.imatrix : -1 };
                        var shader = state != null && shape.shader_names != null && state.ishader < shape.shader_names.Count ? shape.shader_names[(int)state.ishader] : "";
                        part.Add = shader.StartsWith("AddATex", StringComparison.OrdinalIgnoreCase);
                        part.Blend = part.Add || shader.StartsWith("BlendATex", StringComparison.OrdinalIgnoreCase);
                        part.Cut = state != null && state.alphatestmode == 1;
                        if (state?.tex_idxs != null && state.tex_idxs.Length > 0 && shape.textures != null && state.tex_idxs[0] >= 0 && state.tex_idxs[0] < shape.textures.Count)
                        {
                            var image = shape.textures[state.tex_idxs[0]].iImage;
                            if (shape.images != null && image >= 0 && image < shape.images.Count) part.Texture = shape.images[image] ?? "";
                        }
                        if (vertexState != null && shape.light_model_cfgs != null && vertexState.LightCfgIdx >= 0 && vertexState.LightCfgIdx < shape.light_model_cfgs.Count
                            && shape.light_model_cfgs[vertexState.LightCfgIdx].uv_ops?.Count > 0) part.Address = Math.Max(1, shape.light_model_cfgs[vertexState.LightCfgIdx].uv_ops[0].TexAddrMode);
                        // -8 and the shaders without Diff are not lit; -9, -10 and -4 (plants) take no sun.
                        var full = vertexState != null && vertexState.LightMatIdx == -8 || shader.Length > 0 && shader.EndsWith("Tex", StringComparison.OrdinalIgnoreCase);
                        var plant = vertexState != null && (vertexState.LightMatIdx == -9 || vertexState.LightMatIdx == -10 || vertexState.LightMatIdx == -4);

                        part.Look = (part.Texture + "|" + part.Blend + part.Add + part.Cut + part.Night + part.Address).ToLowerInvariant();
                        var key = part.Node + "|" + part.Look;
                        if (!parts.TryGetValue(key, out var group)) parts[key] = group = (part, new List<VertexPositionColorTexture>());
                        foreach (var index in indices)
                        {
                            var corner = new[] { index.a, index.b, index.c };
                            if (corner.Any(c => c < 0 || c >= sub.vertices.Count)) continue;
                            foreach (var c in corner)
                            {
                                var v = sub.vertices[c];
                                var p = v.ipoint >= 0 && v.ipoint < shape.points.Count ? shape.points[v.ipoint] : default;
                                var normal = Vector3.Up;
                                if (shape.normals != null && v.inormal >= 0 && v.inormal < shape.normals.Count)
                                {
                                    var n = shape.normals[v.inormal];
                                    normal = Vector3.TransformNormal(new Vector3(n.X, n.Y, -n.Z), world);
                                    if (normal.LengthSquared() > 1e-10f) normal.Normalize(); else normal = Vector3.Up;
                                }
                                var uv = Vector2.Zero;
                                if (v.vertex_uvs != null && v.vertex_uvs.Length > 0 && shape.uv_points != null && v.vertex_uvs[0] >= 0 && v.vertex_uvs[0] < shape.uv_points.Count)
                                    uv = new Vector2(shape.uv_points[v.vertex_uvs[0]].U, shape.uv_points[v.vertex_uvs[0]].V);
                                group.Vertices.Add(new VertexPositionColorTexture(Vector3.Transform(new Vector3(p.X, p.Y, -p.Z), world), plant ? new Color(0.85f, 0.85f, 0.85f, 1f) : Light(normal, full), uv));
                            }
                        }
                    }
                }
            }
            var level = new ViewedLevel { Distance = controls.Count == 0 ? 0 : controls.Max(c => c.distance_level_header?.dlevel_selection ?? 0) };
            var all = new List<VertexPositionColorTexture>();
            foreach (var g in parts.Values.Where(g => g.Vertices.Count > 0).GroupBy(g => g.Part.Look).SelectMany(g => g).OrderBy(g => g.Part.Blend))
            {
                g.Part.First = all.Count; g.Part.Count = g.Vertices.Count;
                g.Part.Box = BoundingBox.CreateFromPoints(g.Vertices.Select(v => v.Position));
                all.AddRange(g.Vertices);
                level.Parts.Add(g.Part);
            }
            level.Vertices = all.ToArray();
            if (all.Count > 0) level.Box = BoundingBox.CreateFromPoints(all.Select(v => v.Position));
            return level;
        }
        #endregion

        #region Engines, wagons and trains
        sealed class Car
        {
            public float Length, Gap;
            public readonly List<ViewedPiece> Pieces = new List<ViewedPiece>();
        }

        readonly Dictionary<string, Car> Cars = new Dictionary<string, Car>(StringComparer.OrdinalIgnoreCase);

        /// <summary>A shape named in a .wag or .eng: from the vehicle's folder, with the textures of that folder, as Open Rails does.</summary>
        void Add(Car car, string folder, string name, Matrix place, List<string> problems, string vehicle, string textures = null)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            var file = Find(folder, name);
            if (file == null) { problems.Add(vehicle + ": shape " + name + " is missing"); return; }
            if (!Path.GetExtension(file).Equals(".s", StringComparison.OrdinalIgnoreCase)) { problems.Add(vehicle + ": " + name + " is not a .s shape, so it is not shown"); return; }
            try { car.Pieces.Add(new ViewedPiece { Shape = Shape(file), World = place, TextureFolders = new[] { textures ?? folder } }); }
            catch (OperationCanceledException) { throw; }
            catch (Exception error) { problems.Add(vehicle + ": " + name + ": " + error.Message); }
        }

        Car Vehicle(string file, List<string> problems)
        {
            Stop.ThrowIfCancellationRequested();
            if (Cars.TryGetValue(file, out var known)) return known;
            var folder = Path.GetDirectoryName(file);
            var name = Path.GetFileName(file);
            var car = new Car();
            string body = null, freight = null, type = "", engineType = "";
            float freightTop = 0, freightLow = 0, tender = 1;
            (string Shape, Vector3 At) front = default, rear = default;
            var gapRead = false;
            Vector3 loadOffset = Vector3.Zero;
            float loadLength = 12.19f;
            var stacker = false;
            var loads = new List<(string Name, string Folder, string Position)>();
            var statics = new List<(string Shape, Matrix Place)>();

            using (var stf = new STFReader(file, true))
                while (!stf.Eof)
                {
                    stf.ReadItem();
                    switch (stf.Tree.ToLowerInvariant())
                    {
                        case "wagon(wagonshape": body = stf.ReadStringBlock(null); break;
                        case "wagon(type": type = stf.ReadStringBlock(""); break;
                        case "engine(type": engineType = stf.ReadStringBlock(""); break;
                        case "engine(istenderrequired": tender = stf.ReadFloatBlock(STFReader.UNITS.None, 1); break;
                        case "wagon(size":
                            stf.MustMatch("(");
                            stf.ReadFloat(STFReader.UNITS.Distance, 0); stf.ReadFloat(STFReader.UNITS.Distance, 0);
                            car.Length = stf.ReadFloat(STFReader.UNITS.Distance, 0);
                            stf.SkipRestOfBlock();
                            break;
                        case "wagon(freightanim":
                            stf.MustMatch("(");
                            freight = stf.ReadString();
                            freightTop = stf.ReadFloat(STFReader.UNITS.Distance, 0);
                            freightLow = stf.ReadFloat(STFReader.UNITS.Distance, 0);
                            stf.SkipRestOfBlock();
                            break;
                        case "wagon(coupling(spring(r0":
                            stf.MustMatch("(");
                            var r0 = stf.ReadFloat(STFReader.UNITS.Distance, 0);
                            stf.SkipRestOfBlock();
                            if (!gapRead) { car.Gap = Math.Max(0, Math.Min(2, r0)); gapRead = true; }
                            break;
                        case "wagon(coupling(frontcoupleranim": front = Coupler(stf); break;
                        case "wagon(coupling(rearcoupleranim": rear = Coupler(stf); break;
                        case "wagon(ortsfreightanims":
                            stf.MustMatch("(");
                            stf.ParseBlock(new[]
                            {
                                new STFReader.TokenProcessor("offset", () => { loadOffset = stf.ReadVector3Block(STFReader.UNITS.Distance, Vector3.Zero); loadOffset.Z *= -1; }),
                                new STFReader.TokenProcessor("loadingarealength", () => loadLength = stf.ReadFloatBlock(STFReader.UNITS.Distance, 12.19f)),
                                new STFReader.TokenProcessor("doublestacker", () => stacker = stf.ReadBoolBlock(true)),
                                new STFReader.TokenProcessor("freightanimcontinuous", () =>
                                {
                                    string shape = null; float top = 0; var full = false;
                                    stf.MustMatch("(");
                                    stf.ParseBlock(new[]
                                    {
                                        new STFReader.TokenProcessor("shape", () => shape = stf.ReadStringBlock(null)),
                                        new STFReader.TokenProcessor("maxheight", () => top = stf.ReadFloatBlock(STFReader.UNITS.Distance, 0)),
                                        new STFReader.TokenProcessor("fullatstart", () => full = stf.ReadBoolBlock(true)),
                                    });
                                    if (full) statics.Add((shape, Matrix.CreateTranslation(0, top, 0)));
                                }),
                                new STFReader.TokenProcessor("freightanimstatic", () =>
                                {
                                    string shape = null; var at = Vector3.Zero; var flip = false; var outside = true;
                                    stf.MustMatch("(");
                                    stf.ParseBlock(new[]
                                    {
                                        new STFReader.TokenProcessor("shape", () => shape = stf.ReadStringBlock(null)),
                                        new STFReader.TokenProcessor("offset", () => at = stf.ReadVector3Block(STFReader.UNITS.Distance, Vector3.Zero)),
                                        new STFReader.TokenProcessor("flip", () => flip = stf.ReadBoolBlock(true)),
                                        new STFReader.TokenProcessor("visibility", () => outside = stf.ReadStringBlock("").IndexOf("outside", StringComparison.OrdinalIgnoreCase) >= 0),
                                    });
                                    if (outside) statics.Add((shape, (flip ? Matrix.CreateRotationY(MathHelper.Pi) : Matrix.Identity) * Matrix.CreateTranslation(at)));
                                }),
                                new STFReader.TokenProcessor("loaddata", () =>
                                {
                                    stf.MustMatch("(");
                                    loads.Add((stf.ReadString(), stf.ReadString(), stf.ReadString()));
                                    if (!stf.EndOfBlock()) stf.SkipRestOfBlock();
                                }),
                            });
                            break;
                    }
                }
            if (body == null) problems.Add(name + ": no WagonShape in it");
            Add(car, folder, body, Matrix.Identity, problems, name);
            // Coal on a tender (or an engine without one) stands at its full height, as at the start.
            var coal = type.Equals("Tender", StringComparison.OrdinalIgnoreCase) || engineType.Equals("Steam", StringComparison.OrdinalIgnoreCase) && tender == 0 && freightTop > freightLow;
            Add(car, folder, freight, coal ? Matrix.CreateTranslation(0, freightTop, 0) : Matrix.Identity, problems, name);
            foreach (var s in statics) Add(car, folder, s.Shape, s.Place, problems, name);
            Containers(car, folder, name, loads, loadOffset, loadLength, stacker, problems);
            // Couplers at the ends; a rear coupler shape looks backwards by itself.
            if (front.Shape != null) Add(car, folder, front.Shape, Matrix.CreateTranslation(front.At.X, front.At.Y, -(front.At.Z + car.Length / 2)), problems, name);
            if (rear.Shape != null) Add(car, folder, rear.Shape, Matrix.CreateTranslation(rear.At.X, rear.At.Y, rear.At.Z + car.Length / 2), problems, name);
            if (car.Length <= 0 && car.Pieces.Count > 0) { var b = car.Pieces[0].Shape.Levels[0].Box; car.Length = b.Max.Z - b.Min.Z; }
            return Cars[file] = car;
        }

        static (string, Vector3) Coupler(STFReader stf)
        {
            stf.MustMatch("(");
            var shape = stf.ReadString();
            var at = new Vector3(stf.ReadFloat(STFReader.UNITS.Distance, 0), stf.ReadFloat(STFReader.UNITS.Distance, 0), stf.ReadFloat(STFReader.UNITS.Distance, 0));
            stf.SkipRestOfBlock();
            return (shape, at);
        }

        /// <summary>Containers that stand on the wagon at the start (.load-or files), placed as Open Rails places them.</summary>
        void Containers(Car car, string folder, string vehicle, List<(string Name, string Folder, string Position)> loads, Vector3 offset, float area, bool stacker, List<string> problems)
        {
            var trainset = Path.GetDirectoryName(folder);
            var below = 0f;
            foreach (var load in loads)
            {
                var file = Find(trainset, load.Folder + "/" + load.Name + ".load-or");
                if (file == null) { problems.Add(vehicle + ": load " + load.Folder + "\\" + load.Name + ".load-or is missing"); continue; }
                try
                {
                    var c = new ContainerFile(file).ContainerParameters;
                    var (length, height) = SizeOf(c.ContainerType);
                    var at = offset;
                    switch ((load.Position ?? "").ToLowerInvariant())
                    {
                        case "centerrear": at.Z += length / 2; break;
                        case "centerfront": at.Z -= length / 2; break;
                        case "rear": at.Z += (area - length) / 2; break;
                        case "front": at.Z -= (area - length) / 2; break;
                        case "above":
                            if (!stacker || below == 0) { problems.Add(vehicle + ": " + load.Name + " can't stand on top"); continue; }
                            at.Y += below;
                            break;
                    }
                    if ((load.Position ?? "").Equals("above", StringComparison.OrdinalIgnoreCase) == false) below = height;
                    var own = c.IntrinsicShapeOffset;
                    own.Z *= -1;
                    var shape = c.ShapeFileName.Replace('\\', '/');
                    Add(car, trainset, shape, Matrix.CreateTranslation(at - own), problems, vehicle, Path.Combine(trainset, shape.Split('/')[0]));
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception error) { problems.Add(vehicle + ": load " + load.Name + ": " + error.Message); }
            }
        }

        static (float Length, float Height) SizeOf(string type)
        {
            switch ((type ?? "").ToLowerInvariant().TrimStart('c'))
            {
                case "20ft": return (Length20, 2.59f);
                case "40fthc": return (12.19f, 2.9f);
                case "45ft": return (13.7f, 2.59f);
                case "45fthc": return (13.7f, 2.9f);
                case "48ft": return (14.6f, 2.9f);
                case "53ft": return (16.15f, 2.9f);
                default: return (12.19f, 2.59f);
            }
        }

        /// <summary>A .con: the cars end to end, the first one in front.</summary>
        void Train(ViewedFile result, string file)
        {
            var cars = new ConsistFile(file, false).Train?.TrainCfg?.WagonList ?? throw new InvalidDataException("no Train ( TrainCfg ... ) in the file");
            // TRAINS\CONSISTS\x.con: the vehicles are in TRAINS\TRAINSET.
            var trains = Path.GetDirectoryName(Path.GetDirectoryName(file));
            while (trains != null && Child(trains, "TRAINSET") == null) trains = Path.GetDirectoryName(trains);
            if (trains == null) throw new DirectoryNotFoundException("no TRAINSET folder beside the folder of this consist, so its cars can't be found");
            var at = 0f;
            foreach (var wagon in cars)
            {
                var folder = Child(trains, wagon.IsEOT ? "ORTS_EOT" : "TRAINSET");
                var path = Find(folder, wagon.Folder + "/" + wagon.Name + (wagon.IsEngine ? ".eng" : wagon.IsEOT ? ".eot" : ".wag"));
                if (path == null) { result.Problems.Add(wagon.Folder + "\\" + wagon.Name + (wagon.IsEngine ? ".eng" : ".wag") + " is missing"); continue; }
                Car car;
                try { car = Vehicle(path, result.Problems); }
                catch (OperationCanceledException) { throw; }
                catch (Exception error) { result.Problems.Add(wagon.Name + ": " + Say(error)); continue; }
                var place = (wagon.Flip ? Matrix.CreateRotationY(MathHelper.Pi) : Matrix.Identity) * Matrix.CreateTranslation(0, 0, at + car.Length / 2);
                foreach (var p in car.Pieces) result.Pieces.Add(new ViewedPiece { Shape = p.Shape, World = p.World * place, TextureFolders = p.TextureFolders });
                at += car.Length + car.Gap;
                result.Length = at - car.Gap;
                result.Cars++;
            }
            // The middle of the train at the middle of the view.
            foreach (var p in result.Pieces) p.World *= Matrix.CreateTranslation(0, 0, -result.Length / 2);
        }
        #endregion
    }
}
