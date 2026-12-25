// ORE - Other Route Editor
// File: Viewport/ForestHandles.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-17 00:21 UTC  Created. Drag handles for a selected forest (user): forestmarker.s (route SHAPES, else
//                         Global\SHAPES) drawn at the forest's centre, at the middle of each edge and at each corner,
//                         standing on the ground, with the forest area outlined. Left-drag
//                           the centre marker  = move the forest,
//                           an edge marker     = stretch that side (the opposite side stays put),
//                           a corner marker    = rotate the forest round its centre.
//                         The new outline shows while dragging; on release the change is applied as one Edit window
//                         edit (undoable, saved with Ctrl+S). Without forestmarker.s, plain boxes are drawn instead.
//   2026-12-17 00:23 UTC  Handles are drawn by ORE instead of forestmarker.s (user: either is fine, but they must stand
//                         above the trees): a pole from the ground to 3 m above the tallest tree (TreeSize height x
//                         largest ScaleRange) with a diamond head on top. The whole pole and head can be grabbed.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Orts.Formats.Msts;
using ORTS.Common;
using XnaBox = Microsoft.Xna.Framework.BoundingBox;

namespace Orts.Viewer3D
{
    public partial class ObjectSelection
    {
        enum HandleKind { Centre, Edge, Corner }

        /// <summary>Handle spots as fractions of the half area along the forest's own X and Z.</summary>
        static readonly (int X, int Z, HandleKind Kind)[] HandleSpots =
        {
            (0, 0, HandleKind.Centre),
            (1, 0, HandleKind.Edge), (-1, 0, HandleKind.Edge), (0, 1, HandleKind.Edge), (0, -1, HandleKind.Edge),
            (1, 1, HandleKind.Corner), (1, -1, HandleKind.Corner), (-1, 1, HandleKind.Corner), (-1, -1, HandleKind.Corner),
        };

        static readonly Color CentreHandleColor = new Color(255, 220, 0);
        static readonly Color EdgeHandleColor = new Color(0, 220, 80);
        static readonly Color CornerHandleColor = new Color(255, 120, 0);
        static readonly Color DraggedHandleColor = new Color(255, 255, 255);
        static readonly Color OutlineColor = new Color(0, 220, 80);
        static readonly Color PreviewOutlineColor = new Color(255, 255, 255);
        const float MinimumAreaM = 1f;
        const float OutlineHeightM = 0.5f;

        /// <summary>True while a forest handle is being dragged (the left button then neither selects nor draws a rectangle).</summary>
        public volatile bool HandleDragging;
        EditorObject HandleTarget;
        int HandleIndex = -1;
        bool HandleMoved;
        int HandleDownX, HandleDownY;
        Vector3 StartCentre, PreviewCentre, GrabPoint;
        float StartYaw, PreviewYaw, StartAreaX, StartAreaZ, PreviewAreaX, PreviewAreaZ;
        /// <summary>Finished drag waiting for the UI thread (ApplyPendingHandle).</summary>
        (EditorObject Target, Vector3 Position, float? HeadingDeg, ForestValues Forest)? PendingHandleEdit;
        readonly object HandleLock = new object();

        const float PoleHalfWidthM = 0.25f;
        const float HeadHalfWidthM = 1.2f;
        const float HeadHeightM = 2.4f;
        const float GrabHalfWidthM = 1.5f;

        /// <summary>Handle pole height: 3 m above the tallest tree of the forest (at least 8 m).</summary>
        static float PoleHeight(ForestObj forest)
        {
            var tree = (forest.treeSize?.Height ?? 10f) * Math.Max(1f, forest.scaleRange?.Maximum ?? 1f);
            return Math.Max(8f, tree + 3f);
        }

        /// <summary>Pick box of a handle standing at the origin (pole and head).</summary>
        static XnaBox HandleBox(float poleHeight) =>
            new XnaBox(new Vector3(-GrabHalfWidthM, 0, -GrabHalfWidthM), new Vector3(GrabHalfWidthM, poleHeight + HeadHeightM, GrabHalfWidthM));

        /// <summary>A handle: thin pole (two crossed faces) and a diamond head on top, as triangles.</summary>
        static void AddHandle(List<VertexPositionColor> output, Vector3 at, float poleHeight, Color color)
        {
            void Triangle(Vector3 a, Vector3 b, Vector3 c)
            {
                output.Add(new VertexPositionColor(a, color)); output.Add(new VertexPositionColor(b, color)); output.Add(new VertexPositionColor(c, color));
                output.Add(new VertexPositionColor(a, color)); output.Add(new VertexPositionColor(c, color)); output.Add(new VertexPositionColor(b, color));
            }
            void Face(Vector3 side)
            {
                var a = at - side;
                var b = at + side;
                var up = new Vector3(0, poleHeight, 0);
                Triangle(a, b, b + up);
                Triangle(a, b + up, a + up);
            }
            Face(new Vector3(PoleHalfWidthM, 0, 0));
            Face(new Vector3(0, 0, PoleHalfWidthM));
            // Diamond (octahedron) head.
            var centre = at + new Vector3(0, poleHeight + HeadHeightM / 2, 0);
            var top = centre + new Vector3(0, HeadHeightM / 2, 0);
            var bottom = centre - new Vector3(0, HeadHeightM / 2, 0);
            var ring = new[] { new Vector3(HeadHalfWidthM, 0, 0), new Vector3(0, 0, HeadHalfWidthM), new Vector3(-HeadHalfWidthM, 0, 0), new Vector3(0, 0, -HeadHalfWidthM) };
            for (var i = 0; i < 4; i++)
            {
                var a = centre + ring[i];
                var b = centre + ring[(i + 1) % 4];
                Triangle(top, a, b);
                Triangle(bottom, b, a);
            }
        }

        /// <summary>The one selected forest, or null.</summary>
        EditorObject SingleForest()
        {
            lock (Lock)
            {
                if (Selected.Count != 1)
                    return null;
                var obj = Selected[0];
                return !obj.Deleted && obj.Source is ForestObj forest && forest.forestArea != null && obj.Source.Position != null ? obj : null;
            }
        }

        static float YawOf(EditorObject obj) => (float)Math.Atan2(obj.XnaMatrix.M31, obj.XnaMatrix.M33);

        static Matrix Pose(Vector3 centre, float yaw) => Matrix.CreateRotationY(yaw) * Matrix.CreateTranslation(centre);

        /// <summary>Handle positions (XNA, relative to the forest's tile, ground height not yet applied).</summary>
        static Vector3 HandlePoint(int index, Vector3 centre, float yaw, float areaX, float areaZ)
        {
            var spot = HandleSpots[index];
            return Vector3.Transform(new Vector3(spot.X * areaX / 2, 0, spot.Z * areaZ / 2), Pose(centre, yaw));
        }

        /// <summary>Ground height under a point given in XNA coordinates relative to a tile.</summary>
        float GroundAt(int tileX, int tileZ, Vector3 xna)
        {
            var location = new WorldLocation(tileX, tileZ, xna.X, 0, -xna.Z);
            location.Normalize();
            return Viewer.Tiles.GetElevation(location);
        }

        /// <summary>Ground point under the pointer, in XNA coordinates relative to the given tile, or null.</summary>
        Vector3? GroundUnderPointer(int x, int y, int tileX, int tileZ)
        {
            var camera = Viewer.Camera;
            var near = Viewer.DefaultViewport.Unproject(new Vector3(x, y, 0f), camera.XnaProjection, camera.XnaView, Matrix.Identity);
            var far = Viewer.DefaultViewport.Unproject(new Vector3(x, y, 1f), camera.XnaProjection, camera.XnaView, Matrix.Identity);
            var ground = GroundUnder(near, far);
            if (ground == null)
                return null;
            var g = ground.Value;
            return new Vector3(g.Location.X + (g.TileX - tileX) * 2048, g.Location.Y, -(g.Location.Z + (g.TileZ - tileZ) * 2048));
        }

        /// <summary>Left button pressed: start dragging a handle of the selected forest if one is under the pointer.</summary>
        bool TryBeginHandleDrag(int x, int y)
        {
            var forest = SingleForest();
            if (forest == null)
                return false;
            var poleHeight = PoleHeight((ForestObj)forest.Source);
            var handleBox = HandleBox(poleHeight);
            var camera = Viewer.Camera;
            var near = Viewer.DefaultViewport.Unproject(new Vector3(x, y, 0f), camera.XnaProjection, camera.XnaView, Matrix.Identity);
            var far = Viewer.DefaultViewport.Unproject(new Vector3(x, y, 1f), camera.XnaProjection, camera.XnaView, Matrix.Identity);
            var ray = new Ray(near, Vector3.Normalize(far - near));
            var area = ((ForestObj)forest.Source).forestArea;
            var centre = forest.XnaMatrix.Translation;
            var yaw = YawOf(forest);
            var tileOffset = new Vector3((forest.TileX - camera.TileX) * 2048, 0, -(forest.TileZ - camera.TileZ) * 2048);
            var best = -1;
            var bestDistance = float.MaxValue;
            for (var i = 0; i < HandleSpots.Length; i++)
            {
                var p = HandlePoint(i, centre, yaw, area.X, area.Z);
                p.Y = GroundAt(forest.TileX, forest.TileZ, p);
                var hit = ray.Intersects(new XnaBox(handleBox.Min + p + tileOffset, handleBox.Max + p + tileOffset));
                if (hit.HasValue && hit.Value < bestDistance)
                {
                    best = i;
                    bestDistance = hit.Value;
                }
            }
            if (best < 0)
                return false;
            lock (HandleLock)
            {
                HandleTarget = forest;
                HandleIndex = best;
                HandleMoved = false;
                HandleDownX = x;
                HandleDownY = y;
                StartCentre = PreviewCentre = centre;
                StartYaw = PreviewYaw = yaw;
                StartAreaX = PreviewAreaX = area.X;
                StartAreaZ = PreviewAreaZ = area.Z;
                var grab = GroundUnderPointer(x, y, forest.TileX, forest.TileZ);
                GrabPoint = grab ?? HandlePoint(best, centre, yaw, area.X, area.Z);
            }
            HandleDragging = true;
            return true;
        }

        /// <summary>While the left button is held: work out the new centre, rotation or area from the pointer.</summary>
        void UpdateHandleDrag(int x, int y)
        {
            var forest = HandleTarget;
            if (forest == null)
                return;
            if (Math.Abs(x - HandleDownX) > DragThresholdPixels || Math.Abs(y - HandleDownY) > DragThresholdPixels)
                HandleMoved = true;
            if (!HandleMoved)
                return;
            var pointer = GroundUnderPointer(x, y, forest.TileX, forest.TileZ);
            if (pointer == null)
                return;
            var p = pointer.Value;
            lock (HandleLock)
            {
                var spot = HandleSpots[HandleIndex];
                switch (spot.Kind)
                {
                    case HandleKind.Centre:
                        PreviewCentre = new Vector3(StartCentre.X + p.X - GrabPoint.X, StartCentre.Y, StartCentre.Z + p.Z - GrabPoint.Z);
                        break;
                    case HandleKind.Edge:
                        {
                            var start = Pose(StartCentre, StartYaw);
                            var local = Vector3.Transform(p, Matrix.Invert(start));
                            var shift = Vector3.Zero;
                            PreviewAreaX = StartAreaX;
                            PreviewAreaZ = StartAreaZ;
                            if (spot.X != 0)
                            {
                                PreviewAreaX = Math.Max(MinimumAreaM, local.X * spot.X + StartAreaX / 2);
                                shift.X = spot.X * (PreviewAreaX - StartAreaX) / 2;
                            }
                            else
                            {
                                PreviewAreaZ = Math.Max(MinimumAreaM, local.Z * spot.Z + StartAreaZ / 2);
                                shift.Z = spot.Z * (PreviewAreaZ - StartAreaZ) / 2;
                            }
                            PreviewCentre = Vector3.Transform(shift, start);
                            PreviewCentre.Y = StartCentre.Y;
                            break;
                        }
                    case HandleKind.Corner:
                        {
                            var a0 = Math.Atan2(GrabPoint.X - StartCentre.X, GrabPoint.Z - StartCentre.Z);
                            var a1 = Math.Atan2(p.X - StartCentre.X, p.Z - StartCentre.Z);
                            PreviewYaw = StartYaw + (float)(a1 - a0);
                            break;
                        }
                }
            }
        }

        /// <summary>Left button released: hand the change to the UI thread.</summary>
        void EndHandleDrag()
        {
            HandleDragging = false;
            var forest = HandleTarget;
            HandleTarget = null;
            if (forest == null || !HandleMoved)
                return;
            lock (HandleLock)
            {
                var source = (ForestObj)forest.Source;
                var values = ForestValues.Read(source);
                values.AreaX = (float)Math.Round(PreviewAreaX, 2);
                values.AreaZ = (float)Math.Round(PreviewAreaZ, 2);
                var position = new Vector3((float)Math.Round(PreviewCentre.X, 3), source.Position.Y, (float)Math.Round(-PreviewCentre.Z, 3));
                float? heading = null;
                if (PreviewYaw != StartYaw)
                {
                    var degrees = -PreviewYaw * 180 / Math.PI % 360;
                    heading = (float)Math.Round(degrees < 0 ? degrees + 360 : degrees, 3);
                }
                PendingHandleEdit = (forest, position, heading, values);
            }
        }

        /// <summary>UI thread: apply a finished handle drag as one undoable edit.</summary>
        public void ApplyPendingHandle()
        {
            (EditorObject Target, Vector3 Position, float? HeadingDeg, ForestValues Forest)? pending;
            lock (HandleLock)
            {
                pending = PendingHandleEdit;
                PendingHandleEdit = null;
            }
            if (pending == null)
                return;
            var (target, position, heading, forest) = pending.Value;
            var w = target.Source;
            Vector3? rotation = null;
            if (heading.HasValue)
            {
                var hpr = HeadingPitchRoll(target);
                rotation = new Vector3(heading.Value, hpr.Y, hpr.Z);
            }
            ApplyEdit(target, w.FileName, position, rotation, w.StaticFlags, null, forest);
        }

        /// <summary>Draw the handles and outline of the selected forest (the dragged outline while dragging).</summary>
        void PrepareForestHandles(RenderFrame frame)
        {
            var forest = HandleDragging ? HandleTarget : SingleForest();
            if (forest == null)
                return;
            var poleHeight = PoleHeight((ForestObj)forest.Source);
            Vector3 centre;
            float yaw, areaX, areaZ;
            var dragged = -1;
            if (HandleDragging && HandleTarget != null)
            {
                lock (HandleLock)
                {
                    centre = PreviewCentre;
                    yaw = PreviewYaw;
                    areaX = PreviewAreaX;
                    areaZ = PreviewAreaZ;
                    dragged = HandleIndex;
                }
            }
            else
            {
                var area = ((ForestObj)forest.Source).forestArea;
                centre = forest.XnaMatrix.Translation;
                yaw = YawOf(forest);
                areaX = area.X;
                areaZ = area.Z;
            }
            var camera = Viewer.Camera;
            var tileOffset = new Vector3((forest.TileX - camera.TileX) * 2048, 0, -(forest.TileZ - camera.TileZ) * 2048);
            var triangles = new List<VertexPositionColor>();
            var lines = new List<VertexPositionColor>();
            for (var i = 0; i < HandleSpots.Length; i++)
            {
                var p = HandlePoint(i, centre, yaw, areaX, areaZ);
                p.Y = GroundAt(forest.TileX, forest.TileZ, p);
                var color = i == dragged ? DraggedHandleColor : HandleSpots[i].Kind == HandleKind.Centre ? CentreHandleColor : HandleSpots[i].Kind == HandleKind.Edge ? EdgeHandleColor : CornerHandleColor;
                AddHandle(triangles, p + tileOffset, poleHeight, color);
            }
            // Area outline on the ground, a little above it, with points every 10 m so it follows the terrain.
            var outline = dragged >= 0 ? PreviewOutlineColor : OutlineColor;
            var corners = new[] { (1, 1), (1, -1), (-1, -1), (-1, 1), (1, 1) };
            var pose = Pose(centre, yaw);
            for (var c = 0; c + 1 < corners.Length; c++)
            {
                var from = new Vector3(corners[c].Item1 * areaX / 2, 0, corners[c].Item2 * areaZ / 2);
                var to = new Vector3(corners[c + 1].Item1 * areaX / 2, 0, corners[c + 1].Item2 * areaZ / 2);
                var steps = Math.Max(1, (int)((to - from).Length() / 10));
                Vector3? previous = null;
                for (var s = 0; s <= steps; s++)
                {
                    var p = Vector3.Transform(Vector3.Lerp(from, to, s / (float)steps), pose);
                    p.Y = GroundAt(forest.TileX, forest.TileZ, p) + OutlineHeightM;
                    if (previous.HasValue)
                    {
                        lines.Add(new VertexPositionColor(previous.Value + tileOffset, outline));
                        lines.Add(new VertexPositionColor(p + tileOffset, outline));
                    }
                    previous = p;
                }
            }
            var identity = Matrix.Identity;
            if (triangles.Count > 0)
                frame.AddPrimitive(BoxMaterial, new SignalPaths.Triangles(triangles.ToArray()), RenderPrimitiveGroup.World, ref identity);
            if (lines.Count > 0)
                frame.AddPrimitive(BoxMaterial, new LinePrimitive(lines.ToArray()), RenderPrimitiveGroup.World, ref identity);
        }
    }
}
