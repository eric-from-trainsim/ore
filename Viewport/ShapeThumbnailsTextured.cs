// ORE - Other Route Editor
// File: Viewport/ShapeThumbnailsTextured.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-18 02:08 UTC  Created (user: textured thumbnails). The grey picture shows at once; when the same library entry stays
//                         chosen for 2 seconds the panel asks for a textured one. The shape's triangles, UVs and
//                         texture names are read in the background (most detailed level, same view as the grey
//                         picture); the picture is drawn on the render thread (textures need the graphics device):
//                         .dds or .ace from the shape's own TEXTURES folder (route or Global), then Global\TEXTURES,
//                         base season, alpha-tested like Open Rails' cut-outs, drawn at twice the size and scaled down.
//                         Kept in memory and as a JPG in %AppData%\Open Rails\ORE\Thumbnails (name = hash of the shape
//                         path, its date and size), so it is instant next time.
//   2026-12-22 18:48 UTC  RequestTexture: a picture of a texture file for the Terrain tab's previews (.ace, .dds, .png).
//   2026-12-23 22:36 UTC  User: ORE writes to UserData beside ORE.exe, not to AppData\Roaming (ProgramFolders).

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Xna.Framework.Graphics;
using Orts.Formats.Msts;
using Orts.Viewer3D;
using XnaColor = Microsoft.Xna.Framework.Color;
using XnaMatrix = Microsoft.Xna.Framework.Matrix;
using XnaVector2 = Microsoft.Xna.Framework.Vector2;
using XnaVector3 = Microsoft.Xna.Framework.Vector3;

namespace ORE
{
    public static partial class ShapeThumbnails
    {
        sealed class TexturedJob
        {
            public string ShapePath;
            public string CacheFile;
            public XnaMatrix View, Projection;
            public readonly List<(string Texture, VertexPositionColorTexture[] Vertices)> Parts = new List<(string, VertexPositionColorTexture[])>();
            public Action Done;
            /// <summary>A picture of a texture itself: alpha is not cut out.</summary>
            public bool Flat;
        }

        static readonly Dictionary<string, Bitmap> Textured = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
        static readonly LinkedList<string> TexturedOrder = new LinkedList<string>();
        static readonly HashSet<string> TexturedBusy = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> TexturedFailedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static readonly ConcurrentQueue<TexturedJob> Jobs = new ConcurrentQueue<TexturedJob>();
        static Texture2D White;
        const int Supersample = 2;

        public static string CacheFolder => Path.Combine(ProgramFolders.UserData, "Thumbnails");

        static string CacheFileOf(string shapePath)
        {
            var info = new FileInfo(shapePath);
            var key = Path.GetFullPath(shapePath).ToLowerInvariant() + "|" + info.LastWriteTimeUtc.Ticks + "|" + info.Length + "|" + Width + "x" + Height + "|1";
            using (var md5 = MD5.Create())
            {
                var hash = md5.ComputeHash(Encoding.UTF8.GetBytes(key));
                return Path.Combine(CacheFolder, string.Concat(hash.Select(b => b.ToString("x2"))) + ".jpg");
            }
        }

        /// <summary>True when drawing the textured picture of this shape failed (no retry this session).</summary>
        public static bool TexturedFailed(string shapePath)
        {
            lock (Textured) return TexturedFailedSet.Contains(shapePath);
        }

        /// <summary>The textured picture from memory or the disk cache, if there is one.</summary>
        public static bool TryGetTextured(string shapePath, out Bitmap image)
        {
            lock (Textured)
                if (Textured.TryGetValue(shapePath, out image)) return true;
            image = null;
            try
            {
                var file = CacheFileOf(shapePath);
                if (!File.Exists(file)) return false;
                using (var loaded = new Bitmap(file))
                    image = new Bitmap(loaded); // copy, so the file is not kept open
                Remember(shapePath, image);
                return true;
            }
            catch
            {
                image = null;
                return false;
            }
        }

        static void Remember(string shapePath, Bitmap image)
        {
            lock (Textured)
            {
                if (Textured.TryGetValue(shapePath, out var old) && !ReferenceEquals(old, image)) old.Dispose();
                Textured[shapePath] = image;
                TexturedOrder.Remove(shapePath);
                TexturedOrder.AddLast(shapePath);
                while (TexturedOrder.Count > MaxCached)
                {
                    var first = TexturedOrder.First.Value;
                    TexturedOrder.RemoveFirst();
                    if (Textured.TryGetValue(first, out var gone)) gone.Dispose();
                    Textured.Remove(first);
                }
            }
        }

        /// <summary>Start a textured picture (done is called on the render thread when it is ready or has failed).</summary>
        public static void RequestTextured(string shapePath, string routePath, Action done)
        {
            lock (Textured)
            {
                if (Textured.ContainsKey(shapePath) || TexturedFailedSet.Contains(shapePath) || !TexturedBusy.Add(shapePath)) return;
            }
            Task.Run(() =>
            {
                try
                {
                    var job = BuildJob(shapePath, routePath);
                    job.Done = done;
                    Jobs.Enqueue(job);
                }
                catch (Exception error)
                {
                    Trace.TraceWarning("ORE thumbnail: no textured picture of {0}: {1}", shapePath, error.Message);
                    lock (Textured)
                    {
                        TexturedBusy.Remove(shapePath);
                        TexturedFailedSet.Add(shapePath);
                    }
                    done?.Invoke();
                }
            });
        }

        /// <summary>Start a picture of a texture file (.ace, .dds, .png): the whole texture as a square in the middle.
        /// TryGetTextured returns it when ready; done is called on the render thread.</summary>
        public static void RequestTexture(string textureFile, Action done)
        {
            lock (Textured)
            {
                if (Textured.ContainsKey(textureFile) || TexturedFailedSet.Contains(textureFile) || !TexturedBusy.Add(textureFile)) return;
            }
            var job = new TexturedJob { ShapePath = textureFile, CacheFile = CacheFileOf(textureFile), View = XnaMatrix.Identity, Projection = XnaMatrix.Identity, Done = done, Flat = true };
            var x = Height / (float)Width;
            VertexPositionColorTexture V(float px, float py, float u, float v) => new VertexPositionColorTexture(new XnaVector3(px, py, 0), XnaColor.White, new XnaVector2(u, v));
            job.Parts.Add((textureFile, new[] { V(-x, 1, 0, 0), V(x, 1, 1, 0), V(x, -1, 1, 1), V(-x, 1, 0, 0), V(x, -1, 1, 1), V(-x, -1, 0, 1) }));
            Jobs.Enqueue(job);
        }

        /// <summary>Background: triangles with UVs and shading, grouped by texture file, in the grey picture's view.</summary>
        static TexturedJob BuildJob(string shapePath, string routePath)
        {
            var job = new TexturedJob { ShapePath = shapePath, CacheFile = CacheFileOf(shapePath) };
            var shape = new ShapeFile(shapePath, true).shape;
            var level = shape?.lod_controls?.FirstOrDefault()?.distance_levels?.FirstOrDefault();
            if (shape?.points == null || level?.sub_objects == null)
                throw new InvalidDataException("no geometry");

            // Texture folders: the shape's own TEXTURES (route or Global), then Global\TEXTURES.
            var folders = new List<string>();
            var shapeDir = Path.GetDirectoryName(Path.GetFullPath(shapePath));
            var owner = shapeDir != null ? Directory.GetParent(shapeDir)?.FullName : null;
            void AddTextures(string parent)
            {
                if (parent == null || !Directory.Exists(parent)) return;
                var t = Directory.GetDirectories(parent).FirstOrDefault(d => Path.GetFileName(d).Equals("TEXTURES", StringComparison.OrdinalIgnoreCase));
                if (t != null && !folders.Contains(t, StringComparer.OrdinalIgnoreCase)) folders.Add(t);
            }
            AddTextures(owner);
            var globalShapes = ORE.Formats.MstsReferenceStore.GlobalShapesFolder(routePath);
            AddTextures(globalShapes != null ? Directory.GetParent(globalShapes)?.FullName : null);

            string TextureFile(string imageName)
            {
                foreach (var folder in folders)
                    foreach (var ext in new[] { ".dds", ".ace" })
                    {
                        var file = Path.Combine(folder, Path.ChangeExtension(imageName, ext));
                        if (File.Exists(file)) return file;
                    }
                return null;
            }

            var hierarchy = level.distance_level_header?.hierarchy ?? new int[0];
            var matrices = shape.matrices?.Select(ObjectSelection.XnaMatrixFromMsts).ToArray() ?? new XnaMatrix[0];
            var byTexture = new Dictionary<string, List<(XnaVector3 P, XnaVector2 UV)>>(StringComparer.OrdinalIgnoreCase);
            var min = new XnaVector3(float.MaxValue);
            var max = new XnaVector3(float.MinValue);
            foreach (var subObject in level.sub_objects)
            {
                if (subObject.vertices == null || subObject.primitives == null) continue;
                foreach (var primitive in subObject.primitives)
                {
                    var indices = primitive.indexed_trilist?.vertex_idxs;
                    if (indices == null) continue;
                    var primState = primitive.prim_state_idx >= 0 && primitive.prim_state_idx < shape.prim_states.Count ? shape.prim_states[primitive.prim_state_idx] : null;
                    var partMatrix = XnaMatrix.Identity;
                    if (primState != null && primState.ivtx_state >= 0 && primState.ivtx_state < shape.vtx_states.Count)
                    {
                        var hi = shape.vtx_states[primState.ivtx_state].imatrix;
                        while (hi >= 0 && hi < hierarchy.Length && hi < matrices.Length && hierarchy[hi] != -1)
                        {
                            partMatrix *= matrices[hi];
                            hi = hierarchy[hi];
                        }
                    }
                    string texture = "";
                    if (primState?.tex_idxs != null && primState.tex_idxs.Length > 0 && shape.textures != null)
                    {
                        var ti = primState.tex_idxs[0];
                        if (ti >= 0 && ti < shape.textures.Count)
                        {
                            var ii = shape.textures[ti].iImage;
                            if (ii >= 0 && shape.images != null && ii < shape.images.Count)
                                texture = TextureFile(shape.images[ii]) ?? "";
                        }
                    }
                    if (!byTexture.TryGetValue(texture, out var list))
                        byTexture[texture] = list = new List<(XnaVector3, XnaVector2)>();
                    foreach (var index in indices)
                        foreach (var vertexIndex in new[] { index.a, index.b, index.c })
                        {
                            var vertex = vertexIndex >= 0 && vertexIndex < subObject.vertices.Count ? subObject.vertices[vertexIndex] : null;
                            var point = vertex != null && vertex.ipoint >= 0 && vertex.ipoint < shape.points.Count ? shape.points[vertex.ipoint] : default;
                            var uv = XnaVector2.Zero;
                            if (vertex?.vertex_uvs != null && vertex.vertex_uvs.Length > 0 && shape.uv_points != null)
                            {
                                var ui = vertex.vertex_uvs[0];
                                if (ui >= 0 && ui < shape.uv_points.Count) uv = new XnaVector2(shape.uv_points[ui].U, shape.uv_points[ui].V);
                            }
                            var p = XnaVector3.Transform(new XnaVector3(point.X, point.Y, -point.Z), partMatrix);
                            min = XnaVector3.Min(min, p);
                            max = XnaVector3.Max(max, p);
                            list.Add((p, uv));
                        }
                }
            }
            if (byTexture.Values.Sum(l => l.Count) < 3) throw new InvalidDataException("no triangles");

            // Same view and light as the grey picture.
            var size = max - min;
            var centre = (min + max) / 2;
            var radius = Math.Max(0.5f, size.Length() / 2);
            var dir = XnaVector3.Normalize(new XnaVector3(-0.6f, 0.45f, -0.75f));
            var eye = centre + dir * radius * 2.6f;
            job.View = XnaMatrix.CreateLookAt(eye, centre, XnaVector3.Up);
            job.Projection = XnaMatrix.CreatePerspectiveFieldOfView(MathF.PI / 4, Width / (float)Height, Math.Max(0.05f, radius * 0.05f), radius * 10);
            var light = XnaVector3.Normalize(new XnaVector3(-0.4f, 0.8f, -0.5f));

            foreach (var pair in byTexture)
            {
                var list = pair.Value;
                var vertices = new VertexPositionColorTexture[list.Count - list.Count % 3];
                for (var t = 0; t + 2 < list.Count; t += 3)
                {
                    var a = list[t].P; var b = list[t + 1].P; var c = list[t + 2].P;
                    var normal = XnaVector3.Cross(b - a, c - a);
                    var shade = 1f;
                    if (normal.LengthSquared() > 1e-12f)
                    {
                        normal.Normalize();
                        if (XnaVector3.Dot(normal, eye - (a + b + c) / 3) < 0) normal = -normal;
                        shade = 0.55f + 0.45f * Math.Max(0f, XnaVector3.Dot(normal, light));
                    }
                    var colour = new XnaColor(shade, shade, shade, 1f);
                    for (var k = 0; k < 3; k++)
                        vertices[t + k] = new VertexPositionColorTexture(list[t + k].P, colour, list[t + k].UV);
                }
                job.Parts.Add((pair.Key, vertices));
            }
            return job;
        }

        /// <summary>Render thread (once per frame): draw at most one waiting textured picture.</summary>
        public static void RenderPending(GraphicsDevice device)
        {
            if (device == null || !Jobs.TryDequeue(out var job)) return;
            Bitmap result = null;
            var textures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
            RenderTarget2D target = null;
            AlphaTestEffect effect = null;
            try
            {
                if (White == null || White.IsDisposed)
                {
                    White = new Texture2D(device, 1, 1);
                    White.SetData(new[] { XnaColor.White });
                }
                foreach (var part in job.Parts)
                {
                    if (part.Texture.Length == 0 || textures.ContainsKey(part.Texture)) continue;
                    Texture2D texture = null;
                    try
                    {
                        if (part.Texture.EndsWith(".dds", StringComparison.OrdinalIgnoreCase))
                            DDSLib.DDSFromFile(part.Texture, device, true, out texture, false);
                        else if (part.Texture.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                            using (var stream = File.OpenRead(part.Texture)) texture = Texture2D.FromStream(device, stream);
                        else
                            texture = AceFile.Texture2DFromFile(device, part.Texture);
                    }
                    catch (Exception error)
                    {
                        Trace.TraceWarning("ORE thumbnail: texture {0} not read: {1}", part.Texture, error.Message);
                    }
                    textures[part.Texture] = texture;
                }
                if (job.Flat && textures.Values.All(t => t == null)) throw new InvalidDataException("the texture could not be read");

                int w = Width * Supersample, h = Height * Supersample;
                target = new RenderTarget2D(device, w, h, false, SurfaceFormat.Color, DepthFormat.Depth24);
                device.SetRenderTarget(target);
                device.Clear(new XnaColor(205, 220, 235));
                device.DepthStencilState = DepthStencilState.Default;
                device.RasterizerState = RasterizerState.CullNone;
                device.BlendState = BlendState.Opaque;
                device.SamplerStates[0] = SamplerState.LinearWrap;
                effect = new AlphaTestEffect(device)
                {
                    World = XnaMatrix.Identity,
                    View = job.View,
                    Projection = job.Projection,
                    VertexColorEnabled = true,
                    AlphaFunction = job.Flat ? CompareFunction.Always : CompareFunction.Greater,
                    ReferenceAlpha = 128,
                };
                foreach (var part in job.Parts)
                {
                    if (part.Vertices.Length < 3) continue;
                    textures.TryGetValue(part.Texture, out var texture);
                    effect.Texture = texture ?? White;
                    foreach (var pass in effect.CurrentTechnique.Passes)
                    {
                        pass.Apply();
                        const int chunk = 30000 * 3;
                        for (var start = 0; start < part.Vertices.Length; start += chunk)
                        {
                            var n = Math.Min(chunk, part.Vertices.Length - start) / 3;
                            if (n > 0) device.DrawUserPrimitives(PrimitiveType.TriangleList, part.Vertices, start, n);
                        }
                    }
                }
                device.SetRenderTarget(null);

                var pixels = new XnaColor[w * h];
                target.GetData(pixels);
                using (var big = new Bitmap(w, h, PixelFormat.Format32bppArgb))
                {
                    var data = big.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                    var bytes = new byte[w * h * 4];
                    for (var i = 0; i < pixels.Length; i++)
                    {
                        bytes[i * 4] = pixels[i].B;
                        bytes[i * 4 + 1] = pixels[i].G;
                        bytes[i * 4 + 2] = pixels[i].R;
                        bytes[i * 4 + 3] = 255;
                    }
                    for (var y = 0; y < h; y++)
                        System.Runtime.InteropServices.Marshal.Copy(bytes, y * w * 4, data.Scan0 + y * data.Stride, w * 4);
                    big.UnlockBits(data);
                    result = new Bitmap(Width, Height, PixelFormat.Format24bppRgb);
                    using (var g = Graphics.FromImage(result))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.DrawImage(big, new Rectangle(0, 0, Width, Height));
                    }
                }
                Remember(job.ShapePath, result);
                SaveJpeg(result, job.CacheFile);
            }
            catch (Exception error)
            {
                try { device.SetRenderTarget(null); } catch { }
                Trace.TraceWarning("ORE thumbnail: textured picture of {0} failed: {1}", job.ShapePath, error.Message);
                lock (Textured) TexturedFailedSet.Add(job.ShapePath);
            }
            finally
            {
                effect?.Dispose();
                target?.Dispose();
                foreach (var texture in textures.Values) texture?.Dispose();
                lock (Textured) TexturedBusy.Remove(job.ShapePath);
            }
            job.Done?.Invoke();
        }

        static void SaveJpeg(Bitmap image, string file)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                var codec = ImageCodecInfo.GetImageEncoders().FirstOrDefault(c => c.FormatID == ImageFormat.Jpeg.Guid);
                if (codec == null) { image.Save(file, ImageFormat.Jpeg); return; }
                using (var parameters = new EncoderParameters(1))
                {
                    parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 85L);
                    image.Save(file, codec, parameters);
                }
            }
            catch (Exception error)
            {
                Trace.TraceWarning("ORE thumbnail: not saved to {0}: {1}", file, error.Message);
            }
        }
    }
}
