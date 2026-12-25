// ORE - Other Route Editor
// File: Viewport/ShapeThumbnails.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-17 22:30 UTC  Created (P2 object placement). Fixed perspective thumbnails of library shapes (user, P2 Q2:
//                         a picture, not a live 3D view). Drawn in the background from the shape's most detailed
//                         level (ObjectSelection.ReadShapeTriangles): seen from the front-left and above, flat
//                         shaded grey (no textures), farthest triangles first. Kept in memory per shape file.
//   2026-12-18 01:33 UTC  Smaller thumbnail, 160 x 120 (user).
//   2026-12-18 02:08 UTC  partial class: the textured picture is in ShapeThumbnailsTextured.cs.
//   2026-12-23 11:34 UTC  T6 (user): lengths follow Settings > General > Use imperial units (Units, UnitBox).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Orts.Viewer3D;
using XnaVector3 = Microsoft.Xna.Framework.Vector3;
using XnaMatrix = Microsoft.Xna.Framework.Matrix;

namespace ORE
{
    public static partial class ShapeThumbnails
    {
        public const int Width = 160, Height = 120;
        const int MaxTriangles = 60000;
        const int MaxCached = 300;

        static readonly Dictionary<string, (Bitmap Image, string Size)> Cache = new Dictionary<string, (Bitmap, string)>(StringComparer.OrdinalIgnoreCase);
        static readonly LinkedList<string> Order = new LinkedList<string>();
        static readonly HashSet<string> Working = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The thumbnail and size text of a shape now (from the cache), or start drawing it and call done
        /// (on a worker thread) when ready. Returns false while it is being drawn.</summary>
        public static bool TryGet(string shapePath, out Bitmap image, out string size, Action done)
        {
            lock (Cache)
            {
                if (Cache.TryGetValue(shapePath, out var hit))
                {
                    image = hit.Image;
                    size = hit.Size;
                    return true;
                }
                image = null;
                size = null;
                if (!Working.Add(shapePath)) return false;
            }
            Task.Run(() =>
            {
                (Bitmap, string) result;
                try
                {
                    result = Draw(shapePath);
                }
                catch (Exception error)
                {
                    result = (null, "no picture: " + error.Message);
                }
                lock (Cache)
                {
                    Working.Remove(shapePath);
                    Cache[shapePath] = result;
                    Order.AddLast(shapePath);
                    while (Order.Count > MaxCached)
                    {
                        var old = Order.First.Value;
                        Order.RemoveFirst();
                        if (Cache.TryGetValue(old, out var gone)) gone.Item1?.Dispose();
                        Cache.Remove(old);
                    }
                }
                done?.Invoke();
            });
            return false;
        }

        static (Bitmap, string) Draw(string shapePath)
        {
            if (!File.Exists(shapePath)) return (null, "shape file not found");
            var triangles = ObjectSelection.ReadShapeTriangles(shapePath);
            if (triangles == null || triangles.Length < 3) return (null, "no triangles in the shape");
            var count = triangles.Length / 3;
            var stride = count > MaxTriangles ? (int)Math.Ceiling(count / (double)MaxTriangles) : 1;

            var min = new XnaVector3(float.MaxValue);
            var max = new XnaVector3(float.MinValue);
            foreach (var v in triangles)
            {
                min = XnaVector3.Min(min, v);
                max = XnaVector3.Max(max, v);
            }
            var size = max - min;
            var sizeText = Units.Say(string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.0} x {1:0.0} x {2:0.0} m (w x l x h)", size.X, size.Z, size.Y));
            var centre = (min + max) / 2;
            var radius = Math.Max(0.5f, size.Length() / 2);

            // Camera: front-left and above (the shape's front faces +Z in MSTS, -Z in XNA).
            var dir = XnaVector3.Normalize(new XnaVector3(-0.6f, 0.45f, -0.75f));
            var eye = centre + dir * radius * 2.6f;
            var view = XnaMatrix.CreateLookAt(eye, centre, XnaVector3.Up);
            var projection = XnaMatrix.CreatePerspectiveFieldOfView(MathF.PI / 4, Width / (float)Height, 0.1f, radius * 10);
            var viewProjection = view * projection;
            var light = XnaVector3.Normalize(new XnaVector3(-0.4f, 0.8f, -0.5f));

            var polys = new List<(float Depth, PointF[] Points, int Shade)>(Math.Min(count, MaxTriangles));
            for (var t = 0; t < count; t += stride)
            {
                var a = triangles[t * 3];
                var b = triangles[t * 3 + 1];
                var c = triangles[t * 3 + 2];
                var normal = XnaVector3.Cross(b - a, c - a);
                if (normal.LengthSquared() < 1e-12f) continue;
                normal.Normalize();
                // Two-sided: light the side facing the camera.
                var toEye = XnaVector3.Normalize(eye - (a + b + c) / 3);
                if (XnaVector3.Dot(normal, toEye) < 0) normal = -normal;
                var lambert = Math.Max(0f, XnaVector3.Dot(normal, light));
                var shade = (int)(70 + 170 * lambert);
                var pts = new PointF[3];
                var depth = 0f;
                var ok = true;
                var i = 0;
                foreach (var v in new[] { a, b, c })
                {
                    var p = XnaVector3.Transform(v, viewProjection);
                    var w = v.X * viewProjection.M14 + v.Y * viewProjection.M24 + v.Z * viewProjection.M34 + viewProjection.M44;
                    if (w <= 0.01f) { ok = false; break; }
                    pts[i++] = new PointF((p.X / w * 0.5f + 0.5f) * Width, (0.5f - p.Y / w * 0.5f) * Height);
                    depth += w;
                }
                if (ok) polys.Add((depth, pts, shade));
            }
            polys.Sort((x, y) => y.Depth.CompareTo(x.Depth));

            var bitmap = new Bitmap(Width, Height);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var sky = new LinearGradientBrush(new Rectangle(0, 0, Width, Height), Color.FromArgb(205, 220, 235), Color.FromArgb(170, 175, 165), 90f))
                    g.FillRectangle(sky, 0, 0, Width, Height);
                var brushes = new Dictionary<int, SolidBrush>();
                foreach (var poly in polys)
                {
                    if (!brushes.TryGetValue(poly.Shade, out var brush))
                        brushes[poly.Shade] = brush = new SolidBrush(Color.FromArgb(poly.Shade, poly.Shade, Math.Min(255, poly.Shade + 8)));
                    g.FillPolygon(brush, poly.Points);
                }
                foreach (var brush in brushes.Values) brush.Dispose();
            }
            return (bitmap, sizeText);
        }
    }
}
