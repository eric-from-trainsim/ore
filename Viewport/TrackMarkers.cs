// ORE - Other Route Editor
// File: Viewport/TrackMarkers.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-20 14:17 UTC  Created (user: name the track symbols so other objects can reuse them). Flat symbols drawn on the fly
//                         as coloured triangles (no textures): Path dash (Wide 1 m / Narrow 0.5 m, 1 m dashes, 1 m gaps)
//                         and End marker (stem + arrow head whose tip meets a 1 m bar across the rails; end of
//                         protection). Start marker, Chevron and Line head are drawn by SignalPaths. Mockup:
//                         ORE/Design/signal-path-end-marker.png.

using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ORE
{
    /// <summary>Named flat track symbols (camera-relative XNA points in, triangle list out).</summary>
    public static class TrackMarkers
    {
        public const float WideDashWidthM = 1f;
        public const float NarrowDashWidthM = 0.5f;
        public const float DashLengthM = 1f;
        public const float DashGapM = 1f;

        /// <summary>Path dash: flat strips along the polyline, width wide, 1 m long with 1 m gaps.</summary>
        public static void AddPathDashes(List<Vector3> points, Color color, float width, List<VertexPositionColor> tris)
        {
            var half = width / 2;
            var on = true;
            var left = DashLengthM;
            for (var i = 1; i < points.Count; i++)
            {
                var a = points[i - 1];
                var b = points[i];
                var length = Vector3.Distance(a, b);
                if (length < 1e-3f) continue;
                var dir = (b - a) / length;
                var side = Vector3.Normalize(Vector3.Cross(dir, Vector3.Up)) * half;
                var at = 0f;
                while (at < length - 1e-3f)
                {
                    var step = Math.Min(left, length - at);
                    if (on)
                        Quad(a + dir * at - side, a + dir * (at + step) - side, a + dir * (at + step) + side, a + dir * at + side, color, tris);
                    at += step;
                    left -= step;
                    if (left <= 1e-3f) { on = !on; left = on ? DashLengthM : DashGapM; }
                }
                if (tris.Count > 120000) break;
            }
        }

        /// <summary>End marker at the last point of the polyline, pointing along its last direction: stem, arrow head and a
        /// 1 m bar across the rails touching the arrow tip, the bar's far edge on the end point.</summary>
        public static void AddEndMarker(List<Vector3> points, Color color, List<VertexPositionColor> tris)
        {
            if (points.Count < 2) return;
            var end = points[points.Count - 1];
            var k = points.Count - 2;
            while (k > 0 && Vector3.Distance(points[k], end) < 0.5f) k--;
            var d = end - points[k];
            d.Y = 0;
            if (d.LengthSquared() < 1e-6f) return;
            d.Normalize();
            var s = Vector3.Normalize(Vector3.Cross(d, Vector3.Up));
            var y = new Vector3(0, 0.01f, 0); // just over the dashes
            Vector3 P(float u, float v) => end + d * u + s * v + y;
            // Along u (0 = end point): bar -0.2..0 (1 m wide), head -0.75..-0.2 (0.8 m wide), stem -1.5..-0.75 (0.24 m wide).
            Quad(P(-0.2f, -0.5f), P(0f, -0.5f), P(0f, 0.5f), P(-0.2f, 0.5f), color, tris);
            Tri(P(-0.75f, -0.4f), P(-0.2f, 0f), P(-0.75f, 0.4f), color, tris);
            Quad(P(-1.5f, -0.12f), P(-0.75f, -0.12f), P(-0.75f, 0.12f), P(-1.5f, 0.12f), color, tris);
        }

        static void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color, List<VertexPositionColor> tris)
        {
            Tri(a, b, c, color, tris);
            Tri(a, c, d, color, tris);
        }

        static void Tri(Vector3 a, Vector3 b, Vector3 c, Color color, List<VertexPositionColor> tris)
        {
            tris.Add(new VertexPositionColor(a, color));
            tris.Add(new VertexPositionColor(b, color));
            tris.Add(new VertexPositionColor(c, color));
        }
    }
}
