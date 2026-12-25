// ORE - Other Route Editor
// File: Viewport/MoveGizmo.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-18 19:58 UTC  Created (user: when selecting a spike or any other object to move, show a 3-axis arrow like
//                         Blender's; dragging one arrow locks the move to that axis). Three arrows at the selection (or the
//                         selected spike): X east red, Y up green, Z north blue, and a white centre square (free move along
//                         the ground). Drawn on top of everything and the same size on screen at any distance; the arrow
//                         under the pointer turns yellow. AxisParam gives the place along an axis nearest the pointer ray,
//                         so an axis drag follows the mouse exactly. MoveCursor: a 3-axis mouse pointer (drawn at run time),
//                         shown over a selected movable object, a spike or the gizmo.
//   2026-12-19 19:45 UTC  P4: GizmoItemAxis: for track items the gizmo shows only the along-track arrow (no other
//                         arrows, no centre square), as agreed in the P4 design.
//   2026-12-23 17:05 UTC  BrushCursor: the pointer while the terrain brush is on (user).

using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Orts.Viewer3D
{
    public partial class ObjectSelection
    {
        /// <summary>Handles: 0 = X (east), 1 = Y (up), 2 = Z (north), 3 = centre (free move on the ground), -1 = none.</summary>
        public const int GizmoNone = -1, GizmoX = 0, GizmoY = 1, GizmoZ = 2, GizmoCentre = 3;

        static readonly Color[] GizmoColors = { new Color(235, 40, 40), new Color(40, 210, 40), new Color(50, 110, 255), Color.White };
        static readonly Color GizmoHotColor = new Color(255, 230, 0);

        /// <summary>Set by the updater thread: the pointer is over something it can move (the UI thread sets the cursor).</summary>
        public volatile bool WantMoveCursor;

        /// <summary>Axis direction in MSTS coordinates (X east, Y up, Z north).</summary>
        Vector3 GizmoAxisMsts(int axis) => axis == GizmoX ? (GizmoItemAxis ?? Vector3.UnitX) : axis == GizmoY ? Vector3.UnitY : Vector3.UnitZ;

        /// <summary>P4: when the selection is track items, the one direction they can move in (along the track, MSTS
        /// coordinates): the gizmo then shows only that arrow (as X) and no centre square. Null = all three arrows.</summary>
        Vector3? GizmoItemAxis;

        /// <summary>Axis direction in the 3D view's (XNA) coordinates: MSTS Z is XNA -Z.</summary>
        Vector3 GizmoAxisXna(int axis)
        {
            if (axis == GizmoX && GizmoItemAxis.HasValue) { var a = GizmoItemAxis.Value; return new Vector3(a.X, 0, -a.Z); }
            return axis == GizmoX ? Vector3.UnitX : axis == GizmoY ? Vector3.UnitY : -Vector3.UnitZ;
        }

        /// <summary>Gizmo arrow length (XNA units) at a camera-relative place: about a tenth of the distance, so it looks the same size.</summary>
        float GizmoSize(Vector3 origin)
        {
            var camera = Viewer.Camera;
            var eye = camera.XnaLocation(camera.CameraWorldLocation);
            return Math.Max(0.5f, Vector3.Distance(eye, origin) * 0.12f);
        }

        /// <summary>The handle under screen point (x, y) for a gizmo at origin (camera-relative XNA coordinates).</summary>
        int GizmoHit(Vector3 origin, int x, int y)
        {
            var camera = Viewer.Camera;
            var viewport = Viewer.DefaultViewport;
            var size = GizmoSize(origin);
            var o = viewport.Project(origin, camera.XnaProjection, camera.XnaView, Matrix.Identity);
            if (o.Z <= 0 || o.Z >= 1) return GizmoNone;
            var mouse = new Vector2(x, y);
            var restricted = GizmoItemAxis.HasValue;
            if (!restricted && Vector2.Distance(new Vector2(o.X, o.Y), mouse) <= 9) return GizmoCentre;
            var best = GizmoNone;
            var bestD = 9f;
            for (var axis = 0; axis < (restricted ? 1 : 3); axis++)
            {
                var a = viewport.Project(origin + GizmoAxisXna(axis) * size * 0.2f, camera.XnaProjection, camera.XnaView, Matrix.Identity);
                var b = viewport.Project(origin + GizmoAxisXna(axis) * size * 1.15f, camera.XnaProjection, camera.XnaView, Matrix.Identity);
                if (a.Z <= 0 || a.Z >= 1 || b.Z <= 0 || b.Z >= 1) continue;
                var d = DistanceToSegment(mouse, new Vector2(a.X, a.Y), new Vector2(b.X, b.Y));
                if (d < bestD) { bestD = d; best = axis; }
            }
            return best;
        }

        static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var t = ab.LengthSquared() > 1e-6f ? MathHelper.Clamp(Vector2.Dot(p - a, ab) / ab.LengthSquared(), 0, 1) : 0;
            return Vector2.Distance(p, a + ab * t);
        }

        /// <summary>Where along the axis through origin (XNA, unit axis) the pointer ray at (x, y) passes closest, or null
        /// when the ray runs along the axis.</summary>
        float? AxisParam(Vector3 origin, int axis, int x, int y)
        {
            var camera = Viewer.Camera;
            var near = Viewer.DefaultViewport.Unproject(new Vector3(x, y, 0f), camera.XnaProjection, camera.XnaView, Matrix.Identity);
            var far = Viewer.DefaultViewport.Unproject(new Vector3(x, y, 1f), camera.XnaProjection, camera.XnaView, Matrix.Identity);
            var r = far - near;
            if (r.LengthSquared() < 1e-9f) return null;
            r.Normalize();
            var d = GizmoAxisXna(axis);
            var w0 = origin - near;
            var b = Vector3.Dot(d, r);
            var denominator = 1 - b * b;
            if (denominator < 1e-4f) return null;   // looking along the axis
            var dd = Vector3.Dot(d, w0);
            var e = Vector3.Dot(r, w0);
            return (b * e - dd) / denominator;
        }

        /// <summary>Arrows and the centre square, added to tris (shafts, heads, square) for a gizmo at origin.</summary>
        void AddGizmo(List<VertexPositionColor> tris, Vector3 origin, int hot)
        {
            var size = GizmoSize(origin);
            var camera = Viewer.Camera;
            var eye = camera.XnaLocation(camera.CameraWorldLocation);
            var toEye = eye - origin;
            if (toEye.LengthSquared() < 1e-6f) toEye = Vector3.UnitY;
            toEye.Normalize();
            var restricted = GizmoItemAxis.HasValue;
            for (var axis = 0; axis < (restricted ? 1 : 3); axis++)
            {
                var color = axis == hot ? GizmoHotColor : GizmoColors[axis];
                var dir = GizmoAxisXna(axis);
                // Shaft: a flat strip facing the camera.
                var side = Vector3.Cross(dir, toEye);
                if (side.LengthSquared() < 1e-6f) side = Vector3.Cross(dir, Vector3.UnitX);
                side.Normalize();
                var w = size * 0.025f;
                var s0 = origin + dir * size * 0.12f;
                var s1 = origin + dir * size * 0.8f;
                Quad(tris, s0 - side * w, s1 - side * w, s1 + side * w, s0 + side * w, color);
                // Head: a cone of 10 triangles.
                var tip = origin + dir * size * 1.1f;
                var up = Vector3.Cross(dir, side);
                const int n = 10;
                var radius = size * 0.08f;
                for (var i = 0; i < n; i++)
                {
                    var a0 = MathHelper.TwoPi * i / n;
                    var a1 = MathHelper.TwoPi * (i + 1) / n;
                    var p0 = s1 + (side * (float)Math.Cos(a0) + up * (float)Math.Sin(a0)) * radius;
                    var p1 = s1 + (side * (float)Math.Cos(a1) + up * (float)Math.Sin(a1)) * radius;
                    tris.Add(new VertexPositionColor(p0, color));
                    tris.Add(new VertexPositionColor(p1, color));
                    tris.Add(new VertexPositionColor(tip, color));
                    tris.Add(new VertexPositionColor(p0, color));
                    tris.Add(new VertexPositionColor(s1, color));
                    tris.Add(new VertexPositionColor(p1, color));
                }
            }
            if (restricted) return;   // P4 track items: along-track arrow only
            // Centre square facing the camera.
            var right = Vector3.Cross(Vector3.UnitY, toEye);
            if (right.LengthSquared() < 1e-6f) right = Vector3.UnitX;
            right.Normalize();
            var upward = Vector3.Cross(toEye, right);
            var c = size * 0.06f;
            var centreColor = hot == GizmoCentre ? GizmoHotColor : GizmoColors[GizmoCentre];
            Quad(tris, origin - right * c - upward * c, origin + right * c - upward * c, origin + right * c + upward * c, origin - right * c + upward * c, centreColor);
        }

        /// <summary>Draw gizmo triangles on top of everything (overlay, no depth test).</summary>
        void DrawGizmo(RenderFrame frame, List<VertexPositionColor> tris)
        {
            if (tris.Count < 3) return;
            var identity = Matrix.Identity;
            frame.AddPrimitive(RectangleMaterial, new TrianglePrimitive(tris.ToArray()), RenderPrimitiveGroup.Overlay, ref identity);
        }

        // ---------------------------------------------------------------- the mouse pointer

        static System.Windows.Forms.Cursor moveCursor, brushCursor;

        /// <summary>A paint brush, its tip on the hot spot in the middle of a 48 x 48 pointer. Falls back to the cross.</summary>
        public static System.Windows.Forms.Cursor BrushCursor
        {
            get
            {
                if (brushCursor != null) return brushCursor;
                try
                {
                    using (var bitmap = new System.Drawing.Bitmap(48, 48))
                    {
                        using (var g = System.Drawing.Graphics.FromImage(bitmap))
                        {
                            DrawBrush(g);
                        }
                        brushCursor = new System.Windows.Forms.Cursor(bitmap.GetHicon());
                    }
                }
                catch
                {
                    brushCursor = System.Windows.Forms.Cursors.Cross;
                }
                return brushCursor;
            }
        }

        static void DrawBrush(System.Drawing.Graphics g)
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(System.Drawing.Color.Transparent);
            using (var round = new System.Drawing.Pen(System.Drawing.Color.Black, 7f) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round })
                g.DrawLine(round, 35.5f, 12.5f, 43, 5);
            using (var wood = new System.Drawing.Pen(System.Drawing.Color.FromArgb(240, 190, 90), 4f) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round })
                g.DrawLine(wood, 35.5f, 12.5f, 43, 5);
            // The band that holds the bristles, then the bristles, narrowing to the tip.
            var band = new[] { new System.Drawing.PointF(29f, 13.4f), new System.Drawing.PointF(32.4f, 11.2f), new System.Drawing.PointF(36.8f, 15.6f), new System.Drawing.PointF(34.6f, 19f) };
            var bristles = new[] { new System.Drawing.PointF(24f, 24f), new System.Drawing.PointF(25.5f, 17f), new System.Drawing.PointF(29f, 13.4f), new System.Drawing.PointF(34.6f, 19f), new System.Drawing.PointF(31f, 22.5f) };
            using (var paint = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(225, 60, 50))) g.FillPolygon(paint, bristles);
            using (var metal = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(215, 220, 225))) g.FillPolygon(metal, band);
            using (var edge = new System.Drawing.Pen(System.Drawing.Color.Black, 1.4f) { LineJoin = System.Drawing.Drawing2D.LineJoin.Round }) { g.DrawPolygon(edge, bristles); g.DrawPolygon(edge, band); }
        }

        /// <summary>A 32 x 32 pointer with three arrows (X red right, Y green up, Z blue towards the viewer), hot spot in
        /// the middle. Falls back to the four-way arrow.</summary>
        public static System.Windows.Forms.Cursor MoveCursor
        {
            get
            {
                if (moveCursor != null) return moveCursor;
                try
                {
                    using (var bitmap = new System.Drawing.Bitmap(32, 32))
                    {
                        using (var g = System.Drawing.Graphics.FromImage(bitmap))
                        {
                            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                            g.Clear(System.Drawing.Color.Transparent);
                            void Arrow(System.Drawing.Color color, float x2, float y2)
                            {
                                using (var outline = new System.Drawing.Pen(System.Drawing.Color.Black, 4.5f) { CustomEndCap = new System.Drawing.Drawing2D.AdjustableArrowCap(2.6f, 2.6f) })
                                    g.DrawLine(outline, 16, 16, x2, y2);
                                using (var pen = new System.Drawing.Pen(color, 2.5f) { CustomEndCap = new System.Drawing.Drawing2D.AdjustableArrowCap(3f, 3f) })
                                    g.DrawLine(pen, 16, 16, x2, y2);
                            }
                            Arrow(System.Drawing.Color.FromArgb(235, 40, 40), 29, 16);
                            Arrow(System.Drawing.Color.FromArgb(40, 210, 40), 16, 2);
                            Arrow(System.Drawing.Color.FromArgb(70, 130, 255), 6, 26);
                            g.FillRectangle(System.Drawing.Brushes.White, 14, 14, 4, 4);
                            g.DrawRectangle(System.Drawing.Pens.Black, 13, 13, 5, 5);
                        }
                        moveCursor = new System.Windows.Forms.Cursor(bitmap.GetHicon());
                    }
                }
                catch
                {
                    moveCursor = System.Windows.Forms.Cursors.SizeAll;
                }
                return moveCursor;
            }
        }
    }
}
