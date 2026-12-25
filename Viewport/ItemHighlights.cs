// ORE - Other Route Editor
// File: Viewport/ItemHighlights.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-20 00:49 UTC  Created (P4, user). Highlights from the Track items / signal links window in the 3D view: a dashed
//                         green line along the path chosen in the schematic, from the signal to where its protection
//                         ends (junction, next facing signal, end of track or the search limit), and a box around the
//                         sub-object (head) of the row chosen in the list (its shape matrix, through the hierarchy).
//   2026-12-20 01:11 UTC  User: the signal path dashes are solid strips 1 m wide and 1 m long with 1 m gaps.

//   2026-12-20 14:17 UTC  User (mockup confirmed): the other heads' linked paths as yellow dashes 0.5 m wide (1 m dashes, 1 m gaps);
//                         every path ends with the End marker (stem + arrow head whose tip meets a 1 m bar across the rails),
//                         green for the chosen path, yellow for the others. Shapes from TrackMarkers.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ORE.TrackDb;
using Orts.Formats.Msts;
using XnaBox = Microsoft.Xna.Framework.BoundingBox;

namespace Orts.Viewer3D
{
    public partial class ObjectSelection
    {
        static readonly object HighlightLock = new object();
        static List<TrackPose> HighlightPath;
        static List<List<TrackPose>> HighlightOtherPaths;
        static readonly Color OtherPathColor = new Color(255, 225, 40);
        static EditorObject HighlightObject;
        static string HighlightMatrix;
        static readonly Dictionary<string, (string[] Names, Matrix[] Local, int[] Parent)> ShapeMatrices = new Dictionary<string, (string[], Matrix[], int[])>(StringComparer.OrdinalIgnoreCase);
        static readonly Color PathColor = new Color(40, 255, 60);
        static readonly Color SubObjectColor = new Color(255, 230, 0);

        /// <summary>UI thread (Track items window): the path to draw dashed, or null.</summary>
        public static void SetHighlightPath(List<TrackPose> points, List<List<TrackPose>> otherHeads = null)
        {
            lock (HighlightLock) { HighlightPath = points; HighlightOtherPaths = otherHeads; }
        }

        /// <summary>UI thread (Track items window): the sub-object (shape matrix name) of an object to box, or null.</summary>
        public static void SetHighlightSubObject(EditorObject obj, string matrixName)
        {
            lock (HighlightLock) { HighlightObject = obj; HighlightMatrix = matrixName; }
        }

        void PrepareItemHighlights(RenderFrame frame)
        {
            List<TrackPose> path;
            List<List<TrackPose>> others;
            EditorObject obj;
            string matrixName;
            lock (HighlightLock) { path = HighlightPath; others = HighlightOtherPaths; obj = HighlightObject; matrixName = HighlightMatrix; }
            var camera = Viewer.Camera;
            var identity = Matrix.Identity;
            Vector3 Xna(TrackPose t) => new Vector3((t.TileX - camera.TileX) * 2048f + t.P.X, t.P.Y + 0.6f, -((t.TileZ - camera.TileZ) * 2048f + t.P.Z));
            var tris = new List<VertexPositionColor>();
            if (others != null)
                foreach (var other in others)
                    if (other != null && other.Count > 1)
                    {
                        var points = other.ConvertAll(Xna);
                        ORE.TrackMarkers.AddPathDashes(points, OtherPathColor, ORE.TrackMarkers.NarrowDashWidthM, tris);
                        ORE.TrackMarkers.AddEndMarker(points, OtherPathColor, tris);
                    }
            if (path != null && path.Count > 1)
            {
                // User: dashes 1 m wide and 1 m long with 1 m gaps, lying flat over the track, End marker at the end.
                var points = path.ConvertAll(Xna);
                ORE.TrackMarkers.AddPathDashes(points, PathColor, ORE.TrackMarkers.WideDashWidthM, tris);
                ORE.TrackMarkers.AddEndMarker(points, PathColor, tris);
            }
            if (tris.Count >= 3)
                frame.AddPrimitive(BoxMaterial, new TrianglePrimitive(tris.ToArray()), RenderPrimitiveGroup.World, ref identity);
            if (obj != null && !obj.Deleted && !string.IsNullOrEmpty(matrixName) && !string.IsNullOrEmpty(obj.ShapePath))
            {
                var local = SubObjectPosition(obj.ShapePath, matrixName);
                if (local.HasValue)
                {
                    var m = obj.MatrixRelativeTo(camera.TileX, camera.TileZ);
                    var centre = local.Value;
                    var box = new XnaBox(centre - new Vector3(0.45f), centre + new Vector3(0.45f));
                    frame.AddPrimitive(BoxMaterial, new LinePrimitive(BoxLines(box, SubObjectColor)), RenderPrimitiveGroup.World, ref m);
                }
            }
        }

        /// <summary>A shape matrix's origin in the shape's own (XNA) coordinates, through its parents; null if unknown.</summary>
        static Vector3? SubObjectPosition(string shapePath, string matrixName)
        {
            (string[] Names, Matrix[] Local, int[] Parent) data;
            lock (ShapeMatrices)
            {
                if (!ShapeMatrices.TryGetValue(shapePath, out data))
                {
                    try
                    {
                        var file = new ShapeFile(shapePath, false);
                        var list = file.shape.matrices;
                        var names = new string[list.Count];
                        var local = new Matrix[list.Count];
                        for (var i = 0; i < list.Count; i++)
                        {
                            var x = list[i];
                            names[i] = x.Name;
                            local[i] = new Matrix(x.AX, x.AY, -x.AZ, 0, x.BX, x.BY, -x.BZ, 0, -x.CX, -x.CY, x.CZ, 0, x.DX, x.DY, -x.DZ, 1);
                        }
                        var parent = file.shape.lod_controls[0].distance_levels[0].distance_level_header.hierarchy;
                        data = (names, local, parent);
                    }
                    catch (Exception error)
                    {
                        Trace.TraceWarning("ORE: can't read {0} for the head outline: {1}", Path.GetFileName(shapePath), error.Message);
                        data = (new string[0], new Matrix[0], new int[0]);
                    }
                    ShapeMatrices[shapePath] = data;
                }
            }
            var index = Array.FindIndex(data.Names, n => string.Equals(n, matrixName, StringComparison.OrdinalIgnoreCase));
            if (index < 0) return null;
            var m = Matrix.Identity;
            for (var i = index; i >= 0 && i < data.Local.Length; i = i < data.Parent.Length ? data.Parent[i] : -1)
            {
                m *= data.Local[i];
                if (i < data.Parent.Length && data.Parent[i] == i) break;
            }
            return Vector3.Transform(Vector3.Zero, m);
        }
    }
}
