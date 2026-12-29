// ORE - Other Route Editor
// File: Viewport/GltfTriangles.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-29 12:36 UTC  Created: the triangles of a .gltf / .glb shape, so the mouse can select such objects (a tester's report).
//                         Same place and turn as the 3D view draws them (GltfShape: node chain, then half a turn).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using glTFLoader.Schema;
using Microsoft.Xna.Framework;

namespace Orts.Viewer3D
{
    /// <summary>Reads the triangles of a glTF shape at rest, in the object's XNA coordinates (three points for each).</summary>
    static class GltfTriangles
    {
        public static bool Is(string path) => path != null
            && (path.EndsWith(".gltf", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".glb", StringComparison.OrdinalIgnoreCase));

        public static Vector3[] Read(string path)
        {
            path = MostDetailed(path);
            var gltf = glTFLoader.Interface.LoadModel(path);
            var result = new List<Vector3>();
            var scene = gltf.Scenes?.ElementAtOrDefault(gltf.Scene ?? 0);
            if (scene?.Nodes == null || gltf.Nodes == null) return result.ToArray();
            var buffers = new Dictionary<int, byte[]>();

            // Where each node of the scene lies
            var places = new Matrix?[gltf.Nodes.Length];
            var open = new Stack<(int Node, Matrix Parent)>(scene.Nodes.Select(n => (n, Matrix.Identity)));
            while (open.Count > 0)
            {
                var (index, parent) = open.Pop();
                if (index < 0 || index >= places.Length || places[index] != null) continue;
                var place = Local(gltf.Nodes[index]) * parent;
                places[index] = place;
                foreach (var child in gltf.Nodes[index].Children ?? new int[0]) open.Push((child, place));
            }

            for (var n = 0; n < places.Length; n++)
            {
                var node = gltf.Nodes[n];
                if (places[n] == null || !(node.Mesh is int meshIndex)) continue;
                var bones = node.Skin is int skin ? Bones(gltf, gltf.Skins[skin], places, path, buffers) : null;
                foreach (var part in gltf.Meshes[meshIndex].Primitives)
                {
                    if (!part.Attributes.TryGetValue("POSITION", out var positions)) continue;
                    var values = Values(gltf, positions, path, buffers);
                    var points = new Vector3[values.Length / 3];
                    for (var i = 0; i < points.Length; i++) points[i] = new Vector3(values[i * 3], values[i * 3 + 1], values[i * 3 + 2]);
                    if (bones != null && part.Attributes.TryGetValue("JOINTS_0", out var j) && part.Attributes.TryGetValue("WEIGHTS_0", out var w))
                    {
                        var joints = Values(gltf, j, path, buffers); var weights = Values(gltf, w, path, buffers);
                        for (var i = 0; i < points.Length; i++)
                        {
                            var sum = Vector3.Zero;
                            for (var k = i * 4; k < i * 4 + 4; k++)
                                if (weights[k] > 0) sum += weights[k] * Vector3.Transform(points[i], bones[(int)joints[k]]);
                            points[i] = Vector3.Transform(sum, GltfShape.PlusZToForward);
                        }
                    }
                    else
                    {
                        var place = places[n].Value * GltfShape.PlusZToForward;
                        for (var i = 0; i < points.Length; i++) points[i] = Vector3.Transform(points[i], place);
                    }
                    var order = part.Indices is int indices ? Values(gltf, indices, path, buffers).Select(v => (int)v).ToArray() : Enumerable.Range(0, points.Length).ToArray();
                    void Add(int a, int b, int c) { result.Add(points[order[a]]); result.Add(points[order[b]]); result.Add(points[order[c]]); }
                    if (part.Mode == MeshPrimitive.ModeEnum.TRIANGLES) for (var i = 0; i + 2 < order.Length; i += 3) Add(i, i + 1, i + 2);
                    else if (part.Mode == MeshPrimitive.ModeEnum.TRIANGLE_STRIP) for (var i = 0; i + 2 < order.Length; i++) Add(i, i + 1, i + 2);
                    else if (part.Mode == MeshPrimitive.ModeEnum.TRIANGLE_FAN) for (var i = 1; i + 1 < order.Length; i++) Add(0, i, i + 1);
                }
            }
            return result.ToArray();
        }

        /// <summary>The first file of a set name_LOD00.gltf, name_LOD01.gltf..., as the 3D view takes it; else the file itself.</summary>
        static string MostDetailed(string path)
        {
            var folder = Path.GetDirectoryName(path); var name = Path.GetFileNameWithoutExtension(path);
            var lod = name.IndexOf("_LOD", StringComparison.OrdinalIgnoreCase);
            if (lod >= 0 && name.Length > 6) name = name.Substring(0, name.Length - 6);
            if (!Directory.Exists(folder)) return path;
            return Directory.EnumerateFiles(folder).Where(f => Regex.IsMatch(Path.GetFileName(f), "^" + Regex.Escape(name) + @"_LOD\d\d\.GLTF$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault() ?? path;
        }

        static Matrix Local(Node node)
        {
            var m = node.Matrix; var s = node.Scale; var r = node.Rotation; var t = node.Translation;
            return (m == null ? Matrix.Identity : From(m, 0))
                * Matrix.CreateScale(s[0], s[1], s[2]) * Matrix.CreateFromQuaternion(new Quaternion(r[0], r[1], r[2], r[3])) * Matrix.CreateTranslation(t[0], t[1], t[2]);
        }

        static Matrix From(float[] m, int i) => new Matrix(m[i], m[i + 1], m[i + 2], m[i + 3], m[i + 4], m[i + 5], m[i + 6], m[i + 7],
            m[i + 8], m[i + 9], m[i + 10], m[i + 11], m[i + 12], m[i + 13], m[i + 14], m[i + 15]);

        static Matrix[] Bones(Gltf gltf, Skin skin, Matrix?[] places, string path, Dictionary<int, byte[]> buffers)
        {
            var inverse = skin.InverseBindMatrices is int a ? Values(gltf, a, path, buffers) : null;
            return skin.Joints.Select((node, i) => (inverse != null ? From(inverse, i * 16) : Matrix.Identity) * (places[node] ?? Matrix.Identity)).ToArray();
        }

        /// <summary>All numbers of an accessor, one after the other.</summary>
        static float[] Values(Gltf gltf, int index, string path, Dictionary<int, byte[]> buffers)
        {
            var accessor = gltf.Accessors[index];
            var width = accessor.Type switch
            {
                Accessor.TypeEnum.SCALAR => 1, Accessor.TypeEnum.VEC2 => 2, Accessor.TypeEnum.VEC3 => 3, Accessor.TypeEnum.MAT3 => 9, Accessor.TypeEnum.MAT4 => 16, _ => 4,
            };
            var result = new float[accessor.Count * width];
            if (accessor.BufferView is int view)
                Copy(gltf, view, accessor.ByteOffset, accessor.ComponentType, accessor.Normalized, accessor.Count, width, path, buffers, (i, k, v) => result[i * width + k] = v);
            if (accessor.Sparse != null)
            {
                var sparse = accessor.Sparse; var rows = new int[sparse.Count];
                Copy(gltf, sparse.Indices.BufferView, sparse.Indices.ByteOffset, (Accessor.ComponentTypeEnum)(int)sparse.Indices.ComponentType, false, sparse.Count, 1, path, buffers, (i, k, v) => rows[i] = (int)v);
                Copy(gltf, sparse.Values.BufferView, sparse.Values.ByteOffset, accessor.ComponentType, accessor.Normalized, sparse.Count, width, path, buffers, (i, k, v) => result[rows[i] * width + k] = v);
            }
            return result;
        }

        static void Copy(Gltf gltf, int viewIndex, int offset, Accessor.ComponentTypeEnum type, bool normalized, int count, int width, string path, Dictionary<int, byte[]> buffers, Action<int, int, float> set)
        {
            var view = gltf.BufferViews[viewIndex];
            if (!buffers.TryGetValue(view.Buffer, out var bytes)) buffers[view.Buffer] = bytes = glTFLoader.Interface.LoadBinaryBuffer(gltf, view.Buffer, path);
            var size = type switch
            {
                Accessor.ComponentTypeEnum.BYTE => 1, Accessor.ComponentTypeEnum.UNSIGNED_BYTE => 1,
                Accessor.ComponentTypeEnum.SHORT => 2, Accessor.ComponentTypeEnum.UNSIGNED_SHORT => 2, _ => 4,
            };
            var step = view.ByteStride ?? size * width;
            for (var i = 0; i < count; i++)
                for (var k = 0; k < width; k++)
                {
                    var at = view.ByteOffset + offset + i * step + k * size;
                    set(i, k, type switch
                    {
                        Accessor.ComponentTypeEnum.BYTE => normalized ? Math.Max((sbyte)bytes[at] / 127f, -1) : (sbyte)bytes[at],
                        Accessor.ComponentTypeEnum.UNSIGNED_BYTE => normalized ? bytes[at] / 255f : bytes[at],
                        Accessor.ComponentTypeEnum.SHORT => normalized ? Math.Max(BitConverter.ToInt16(bytes, at) / 32767f, -1) : BitConverter.ToInt16(bytes, at),
                        Accessor.ComponentTypeEnum.UNSIGNED_SHORT => normalized ? BitConverter.ToUInt16(bytes, at) / 65535f : BitConverter.ToUInt16(bytes, at),
                        Accessor.ComponentTypeEnum.UNSIGNED_INT => BitConverter.ToUInt32(bytes, at),
                        _ => BitConverter.ToSingle(bytes, at),
                    });
                }
        }
    }
}
