// ORE - Other Route Editor
// File: TrackDb/SwitchShapeFile.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-24 22:41 UTC  Created (EXPERIMENTAL, user: a dynamic switch is one object). SwitchMesh lays a track profile's cross-section
//                         along both paths of a spike switch; SwitchShapeFile writes it as an MSTS shape (.s, text) and its .sd, so
//                         the junction draws its own rails and no overlay dynamic tracks are needed.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.Xna.Framework;

namespace ORE.TrackDb
{
    /// <summary>The cross-section swept along a switch's paths, taken from a track profile (no 3D viewer needed here).</summary>
    public sealed class SwitchProfile
    {
        public struct Point
        {
            /// <summary>X right, Y up (metres); the normal in the same axes, Z forward.</summary>
            public Vector2 Position;
            public Vector3 Normal;
            public Vector2 Uv;
        }

        public sealed class Line
        {
            public readonly List<Point> Points = new List<Point>();
            /// <summary>Change of the texture coordinates per metre along the track.</summary>
            public Vector2 UvPerMetre;
        }

        public sealed class Item
        {
            public string Texture, Shader = "TexDiff", LightModel = "OptSpecular0", Address = "Wrap";
            public int AlphaTest;
            public float LodBias;
            public readonly List<Line> Lines = new List<Line>();
        }

        public sealed class Level
        {
            public float Distance;
            public readonly List<Item> Items = new List<Item>();
        }

        public readonly List<Level> Levels = new List<Level>();
        /// <summary>True: every nearer level is added to the farther ones; false: a level replaces the others.</summary>
        public bool Additive = true;
        /// <summary>A curve's cross-sections are at most this far apart.</summary>
        public float MaxAngleDegrees = 1f, MaxChordM = 10f;
        /// <summary>The .sd file's ESD_Alternative_Texture (256 = snow textures as MSTS track).</summary>
        public int AlternativeTexture;
    }

    public static class SwitchShapeFile
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        const float FarthestM = 20000f;
        /// <summary>The diverging path starts this much lower (none at its end), so the two paths do not flicker where they overlap.</summary>
        const float Under = 0.01f;

        struct Ring
        {
            public Vector3 P;
            public float Heading, Along;
        }

        /// <summary>The places of the cross-sections along a path that starts at 0, 0, 0 going along Z (MSTS axes).</summary>
        static List<Ring> Rings(IList<DynSection> sections, SwitchProfile profile)
        {
            var rings = new List<Ring> { new Ring() };
            foreach (var s in sections)
            {
                var from = rings[rings.Count - 1];
                var k = SwitchGeometry.Curvature(s);
                var steps = 1;
                if (k != 0)
                {
                    var degrees = MathHelper.ToDegrees(Math.Abs(k) * s.Length);
                    steps = (int)Math.Ceiling(Math.Max(degrees / Math.Max(0.05f, profile.MaxAngleDegrees), s.Length / Math.Max(0.25f, profile.MaxChordM)) - 1e-3);
                    steps = Math.Max(2, Math.Min(250, steps));
                }
                for (var i = 1; i <= steps; i++)
                {
                    var d = s.Length * i / steps;
                    var turn = k * d;
                    var right = k == 0 ? 0f : (1f - (float)Math.Cos(turn)) / k;
                    var ahead = k == 0 ? d : (float)Math.Sin(turn) / k;
                    float sin = (float)Math.Sin(from.Heading), cos = (float)Math.Cos(from.Heading);
                    rings.Add(new Ring
                    {
                        P = from.P + new Vector3(cos * right + sin * ahead, 0, -sin * right + cos * ahead),
                        Heading = from.Heading + turn, Along = from.Along + d,
                    });
                }
            }
            return rings;
        }

        /// <summary>A list of values written once each.</summary>
        sealed class Pool
        {
            readonly Dictionary<string, int> Known = new Dictionary<string, int>(StringComparer.Ordinal);
            public readonly List<string> Items = new List<string>();
            public int Add(string text)
            {
                if (Known.TryGetValue(text, out var at)) return at;
                Known[text] = Items.Count;
                Items.Add(text);
                return Items.Count - 1;
            }
        }

        static string N(float v)
        {
            var text = v.ToString("0.#####", Inv);
            return text == "-0" ? "0" : text;
        }

        static string N(Vector3 v) => N(v.X) + " " + N(v.Y) + " " + N(v.Z);

        static int LightMaterial(string model)
        {
            switch ((model ?? "").ToUpperInvariant())
            {
                case "DARKSHADE": return -12;
                case "OPTHALFBRIGHT": return -11;
                case "CRUCIFORM": return -9;
                case "OPTFULLBRIGHT": return -8;
                case "OPTSPECULAR750": return -7;
                case "OPTSPECULAR25": return -6;
                default: return -5;
            }
        }

        static int AddressMode(string name)
        {
            switch ((name ?? "").ToUpperInvariant())
            {
                case "MIRROR": return 2;
                case "CLAMP": return 3;
                case "BORDER": return 4;
                default: return 1;
            }
        }

        /// <summary>The shape file's text: both paths start at the shape's origin, going along Z.</summary>
        public static string Text(IList<DynSection> main, IList<DynSection> diverging, SwitchProfile profile)
        {
            var paths = new[] { Rings(main, profile), Rings(diverging, profile) };
            var shaders = new Pool();
            var images = new Pool();
            var textures = new Pool();
            var lights = new Pool();
            var vertexStates = new Pool();
            var primStates = new Pool();
            var points = new Pool();
            var uvs = new Pool();
            var normals = new Pool();
            var levels = new StringBuilder();
            float reach = 0;

            var ordered = profile.Levels.OrderBy(l => l.Distance).ToList();
            var distances = ordered.Select(l => Math.Min(FarthestM, l.Distance)).Distinct().ToList();
            for (var n = 0; n < distances.Count; n++)
            {
                var items = ordered.Where(l => profile.Additive ? Math.Min(FarthestM, l.Distance) >= distances[n] : Math.Min(FarthestM, l.Distance) == distances[n])
                    .SelectMany(l => l.Items).Where(i => i.Lines.Any(x => x.Points.Count > 1)).ToList();
                var entries = items.Select(item =>
                {
                    var texture = textures.Add(images.Add(item.Texture).ToString(Inv) + " 0 " + N(item.LodBias) + " ff000000");
                    var light = lights.Add(AddressMode(item.Address).ToString(Inv));
                    var state = vertexStates.Add("00000000 0 " + LightMaterial(item.LightModel).ToString(Inv) + " " + light.ToString(Inv) + " 00000002");
                    var prim = primStates.Add("00000000 " + shaders.Add(item.Shader).ToString(Inv) + " tex_idxs ( 1 " + texture.ToString(Inv) + " ) 0 "
                        + state.ToString(Inv) + " " + item.AlphaTest.ToString(Inv) + " " + light.ToString(Inv) + " 1");
                    return (Item: item, State: state, Prim: prim);
                }).OrderBy(e => e.State).ToList();   // a vertex set is a run of vertices of one state

                var vertices = new List<string>();
                var sets = new List<(int State, int First, int Count)>();
                var prims = new List<(int Prim, List<int> Indices)>();
                foreach (var e in entries)
                {
                    var first = vertices.Count;
                    var indices = new List<int>();
                    for (var p = 0; p < paths.Length; p++)
                        foreach (var line in e.Item.Lines.Where(x => x.Points.Count > 1))
                        {
                            var width = line.Points.Count;
                            var start = vertices.Count;
                            for (var r = 0; r < paths[p].Count; r++)
                            {
                                var ring = paths[p][r];
                                float sin = (float)Math.Sin(ring.Heading), cos = (float)Math.Cos(ring.Heading);
                                var lower = p == 0 ? 0f : Under * (1f - ring.Along / paths[p][paths[p].Count - 1].Along);
                                for (var j = 0; j < width; j++)
                                {
                                    var q = line.Points[j];
                                    var at = ring.P + new Vector3(cos * q.Position.X, q.Position.Y - lower, -sin * q.Position.X);
                                    var normal = new Vector3(cos * q.Normal.X + sin * q.Normal.Z, q.Normal.Y, -sin * q.Normal.X + cos * q.Normal.Z);
                                    var uv = q.Uv + line.UvPerMetre * ring.Along;
                                    reach = Math.Max(reach, at.Length());
                                    vertices.Add("00000000 " + points.Add(N(at)).ToString(Inv) + " " + normals.Add(N(normal)).ToString(Inv)
                                        + " ffffffff ff000000 vertex_uvs ( 1 " + uvs.Add(N(uv.X) + " " + N(uv.Y)).ToString(Inv) + " )");
                                    if (r == 0 || j == 0) continue;
                                    int here = start + r * width + j, before = here - width;
                                    indices.AddRange(new[] { here, before - 1, here - 1, here, before, before - 1 });
                                }
                            }
                        }
                    if (sets.Count > 0 && sets[sets.Count - 1].State == e.State)
                        sets[sets.Count - 1] = (e.State, sets[sets.Count - 1].First, sets[sets.Count - 1].Count + vertices.Count - first);
                    else
                        sets.Add((e.State, first, vertices.Count - first));
                    prims.Add((e.Prim, indices));
                }
                if (vertices.Count > ushort.MaxValue)
                    throw new InvalidOperationException("the track profile has too many points for one switch shape");

                var faces = prims.Sum(p => p.Indices.Count / 3);
                levels.Append("\t\t\t\tdistance_level (\r\n\t\t\t\t\tdistance_level_header (\r\n\t\t\t\t\t\tdlevel_selection ( ").Append(N(distances[n]))
                    .Append(" )\r\n\t\t\t\t\t\thierarchy ( 1 -1 )\r\n\t\t\t\t\t)\r\n\t\t\t\t\tsub_objects ( 1\r\n\t\t\t\t\t\tsub_object (\r\n");
                levels.Append("\t\t\t\t\t\t\tsub_object_header ( 00000400 -1 -1 000001d2 000001c4\r\n");
                levels.Append("\t\t\t\t\t\t\t\tgeometry_info ( ").Append(faces).Append(" 0 0 ").Append(faces * 3).Append(" 0 0 ").Append(prims.Count).Append(" 0 0 0\r\n");
                levels.Append("\t\t\t\t\t\t\t\t\tgeometry_nodes ( 1\r\n\t\t\t\t\t\t\t\t\t\tgeometry_node ( ").Append(sets.Count).Append(" 0 0 0 0\r\n\t\t\t\t\t\t\t\t\t\t\tcullable_prims ( ")
                    .Append(prims.Count).Append(" ").Append(faces).Append(" ").Append(faces * 3).Append(" )\r\n\t\t\t\t\t\t\t\t\t\t)\r\n\t\t\t\t\t\t\t\t\t)\r\n\t\t\t\t\t\t\t\t\tgeometry_node_map ( 1 0 )\r\n\t\t\t\t\t\t\t\t)\r\n");
                var usedShaders = prims.Select(p => int.Parse(primStates.Items[p.Prim].Split(' ')[1], Inv)).Distinct().ToList();
                var usedLights = sets.Select(s => int.Parse(vertexStates.Items[s.State].Split(' ')[3], Inv)).Distinct().ToList();
                levels.Append("\t\t\t\t\t\t\t\tsubobject_shaders ( ").Append(usedShaders.Count).Append(" ").Append(string.Join(" ", usedShaders)).Append(" )\r\n");
                levels.Append("\t\t\t\t\t\t\t\tsubobject_light_cfgs ( ").Append(usedLights.Count).Append(" ").Append(string.Join(" ", usedLights)).Append(" ) 0\r\n\t\t\t\t\t\t\t)\r\n");
                levels.Append("\t\t\t\t\t\t\tvertices ( ").Append(vertices.Count).Append("\r\n");
                foreach (var v in vertices) levels.Append("\t\t\t\t\t\t\t\tvertex ( ").Append(v).Append(" )\r\n");
                levels.Append("\t\t\t\t\t\t\t)\r\n\t\t\t\t\t\t\tvertex_sets ( ").Append(sets.Count).Append("\r\n");
                foreach (var s in sets) levels.Append("\t\t\t\t\t\t\t\tvertex_set ( ").Append(s.State).Append(" ").Append(s.First).Append(" ").Append(s.Count).Append(" )\r\n");
                levels.Append("\t\t\t\t\t\t\t)\r\n\t\t\t\t\t\t\tprimitives ( ").Append(prims.Count * 2).Append("\r\n");
                foreach (var p in prims)
                {
                    var count = p.Indices.Count / 3;
                    levels.Append("\t\t\t\t\t\t\t\tprim_state_idx ( ").Append(p.Prim).Append(" )\r\n\t\t\t\t\t\t\t\tindexed_trilist (\r\n");
                    levels.Append("\t\t\t\t\t\t\t\t\tvertex_idxs ( ").Append(p.Indices.Count).Append(" ").Append(string.Join(" ", p.Indices)).Append(" )\r\n");
                    // Face normals are not used for drawing; the first vertex's normal stands in.
                    levels.Append("\t\t\t\t\t\t\t\t\tnormal_idxs ( ").Append(count).Append(" ")
                        .Append(string.Join(" ", Enumerable.Range(0, count).Select(i => vertices[p.Indices[i * 3]].Split(' ')[2] + " 3"))).Append(" )\r\n");
                    levels.Append("\t\t\t\t\t\t\t\t\tflags ( ").Append(count).Append(" ").Append(string.Join(" ", Enumerable.Repeat("00000000", count))).Append(" )\r\n\t\t\t\t\t\t\t\t)\r\n");
                }
                levels.Append("\t\t\t\t\t\t\t)\r\n\t\t\t\t\t\t)\r\n\t\t\t\t\t)\r\n\t\t\t\t)\r\n");
            }

            var sb = new StringBuilder("SIMISA@@@@@@@@@@JINX0s1t______\r\n\r\nshape (\r\n\tshape_header ( 00000000 00000000 )\r\n");
            void List(string name, List<string> items, Func<string, string> line)
            {
                sb.Append('\t').Append(name).Append(" ( ").Append(items.Count).Append("\r\n");
                foreach (var i in items) sb.Append("\t\t").Append(line(i)).Append("\r\n");
                sb.Append("\t)\r\n");
            }
            List("volumes", new List<string> { N(reach) }, r => "vol_sphere (\r\n\t\t\tvector ( 0 0 0 ) " + r + "\r\n\t\t)");
            List("shader_names", shaders.Items, i => "named_shader ( " + i + " )");
            List("texture_filter_names", new List<string> { "MipLinear" }, i => "named_filter_mode ( " + i + " )");
            List("points", points.Items, i => "point ( " + i + " )");
            List("uv_points", uvs.Items, i => "uv_point ( " + i + " )");
            List("normals", normals.Items, i => "vector ( " + i + " )");
            List("sort_vectors", new List<string>(), i => i);
            List("colours", new List<string>(), i => i);
            List("matrices", new List<string> { "MAIN" }, i => "matrix " + i + " ( 1 0 0 0 1 0 0 0 1 0 0 0 )");
            List("images", images.Items, i => "image ( \"" + i + "\" )");
            List("textures", textures.Items, i => "texture ( " + i + " )");
            List("light_materials", new List<string>(), i => i);
            List("light_model_cfgs", lights.Items, i => "light_model_cfg ( 00000000\r\n\t\t\tuv_ops ( 1\r\n\t\t\t\tuv_op_copy ( " + i + " 0 )\r\n\t\t\t)\r\n\t\t)");
            List("vtx_states", vertexStates.Items, i => "vtx_state ( " + i + " )");
            List("prim_states", primStates.Items, i => "prim_state ( " + i + " )");
            sb.Append("\tlod_controls ( 1\r\n\t\tlod_control (\r\n\t\t\tdistance_levels_header ( 0 )\r\n\t\t\tdistance_levels ( ").Append(distances.Count).Append("\r\n");
            sb.Append(levels).Append("\t\t\t)\r\n\t\t)\r\n\t)\r\n)\r\n");
            return sb.ToString();
        }

        /// <summary>The shape descriptor (.sd) that goes with it.</summary>
        public static string DescriptorText(string shapeFileName, SwitchProfile profile) =>
            "SIMISA@@@@@@@@@@JINX0t1t______\r\n\r\nshape ( " + shapeFileName + "\r\n\tESD_Detail_Level ( 0 )\r\n\tESD_Alternative_Texture ( "
            + profile.AlternativeTexture.ToString(Inv) + " )\r\n)\r\n";
    }
}
