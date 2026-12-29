// ORE - Other Route Editor
// File: Viewport/PaintLineTool.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-29 18:18 UTC  Created. User: a line tool for painting. The first click anchors one end, the line follows the pointer until the second click, then
//                         both ends (and the middle) have a handle to adjust it. Unselecting it (a click elsewhere, Enter, another tool, brush off, save)
//                         puts it on the paint layer as one undo step; Esc or Undo drops it. Solid and Airbrush, the eraser, the size, the intensity and
//                         the material can still be changed while the handles show. Round brush = round ends, Square = ends cut off at the two places.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ORE;
using ORE.Terrain;
using ORTS.Common;

namespace Orts.Viewer3D
{
    public partial class ObjectSelection
    {
        readonly object PaintLineLock = new object();
        /// <summary>The two ends (world metres, z north). Only the first is set while the line follows the pointer.</summary>
        (double X, double Z)? PaintLineA, PaintLineB;
        /// <summary>Shift was held at the first click: this line takes paint off.</summary>
        bool PaintLineErases;
        /// <summary>What is dragged: 0 and 1 = an end, 2 = the whole line, -1 = nothing.</summary>
        int PaintLineDrag = -1;
        /// <summary>From the mouse to the foot of the dragged handle on the screen, or on the ground when the line itself was grabbed.</summary>
        (int X, int Y) PaintLineFoot;
        (double X, double Z)? PaintLineGrab;
        int PaintLineDownX, PaintLineDownY;
        bool PaintLineFirstHeld;
        BandMaterial PaintBandMaterial;

        const double ShortestPaintLine = 0.5;
        const int HandlePixels = 14, DragToDrawPixels = 12;

        static bool PaintLineMode => TerrainSession.Active && TerrainSession.Tool == TerrainToolKind.Materials && TerrainSession.PaintLine;
        bool PaintLineOff => PaintLineErases || TerrainSession.PaintUid == 0;

        /// <summary>Updater thread, every frame: the line is painted when the tool, the stroke or the brush is changed in any way.</summary>
        void FollowPaintLine()
        {
            if (PaintLineA != null && !PaintLineMode) CommitPaintLine();
        }

        /// <summary>Updater thread: mouse and keys while the line tool is on. The left button never does anything else then.</summary>
        void HandlePaintLine()
        {
            if (ORE.EditorKeys.Pressed("TerrainApply")) CommitPaintLine();
            if (ORE.EditorKeys.Pressed("TerrainCancel") && DropPaintLine()) TerrainMessage("Line dropped, nothing painted");
            int x = UserInput.MouseX, y = UserInput.MouseY;
            if (PaintLineDrag >= 0)
            {
                if (UserInput.IsMouseLeftButtonDown) DragPaintLine(x, y);
                else PaintLineDrag = -1;
                return;
            }
            if (UserInput.IsMouseLeftButtonPressed && InsideView(x, y))
            {
                if (TAlt) { if (TerrainPointerValid) BeginTerrainStroke(); return; }     // picks the material
                if (PaintLineB != null) GrabOrLeavePaintLine(x, y);
                else if (TerrainPointerValid && PaintLineA != null) EndPaintLineAt(PaintLinePoint(PaintLineA.Value));
                else if (TerrainPointerValid)
                {
                    lock (PaintLineLock) { PaintLineA = (TerrainPointerX, TerrainPointerZ); PaintLineErases = TShift; }
                    TerrainSession.CommitLine = CommitPaintLine;
                    PaintLineDownX = x; PaintLineDownY = y; PaintLineFirstHeld = true;
                    TerrainMessage((PaintLineOff ? "Line that takes paint off" : "Line of " + PaintName(TerrainSession.PaintUid)) + ": click where it ends");
                }
                return;
            }
            if (PaintLineFirstHeld && !UserInput.IsMouseLeftButtonDown)
            {
                // Drawn in one drag: the end is where the button was let go.
                PaintLineFirstHeld = false;
                if (PaintLineA != null && PaintLineB == null && TerrainPointerValid && Math.Abs(x - PaintLineDownX) + Math.Abs(y - PaintLineDownY) > DragToDrawPixels)
                    EndPaintLineAt(PaintLinePoint(PaintLineA.Value));
            }
        }

        /// <summary>The place under the pointer; with Ctrl on a straight line from the other end, along or across the view.</summary>
        (double X, double Z) PaintLinePoint((double X, double Z) other) => Straight(other, (TerrainPointerX, TerrainPointerZ));

        (double X, double Z) Straight((double X, double Z) from, (double X, double Z) at)
        {
            var heading = TCtrl ? Viewer.EditorCamera?.HeadingDegrees : null;
            return heading == null ? at : OnAxis(from, at, heading.Value);
        }

        /// <summary>The place nearest "at" on the line through "from" at this heading or square to it, whichever it follows most.</summary>
        static (double X, double Z) OnAxis((double X, double Z) from, (double X, double Z) at, double heading)
        {
            var turn = heading * Math.PI / 180;
            double sin = Math.Sin(turn), cos = Math.Cos(turn), dx = at.X - from.X, dz = at.Z - from.Z;
            double u = dx * cos - dz * sin, v = dx * sin + dz * cos;
            if (Math.Abs(u) >= Math.Abs(v)) v = 0; else u = 0;
            return (from.X + u * cos + v * sin, from.Z - u * sin + v * cos);
        }

        static double Apart((double X, double Z) a, (double X, double Z) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));
        static (double X, double Z) Between((double X, double Z) a, (double X, double Z) b) => ((a.X + b.X) / 2, (a.Z + b.Z) / 2);

        void EndPaintLineAt((double X, double Z) end)
        {
            if (Apart(PaintLineA.Value, end) < ShortestPaintLine) return;      // a double click does not end it
            lock (PaintLineLock) PaintLineB = end;
            PaintLineFirstHeld = false;
            TerrainSession.LinePending = true;
            TerrainMessage("Drag its handles. " + ORE.EditorKeys.BindingText("TerrainApply") + " or a click elsewhere paints it, " + ORE.EditorKeys.BindingText("TerrainCancel") + " drops it");
        }

        /// <summary>A click with a finished line: on a handle or the line it starts a drag, anywhere else it is unselected and painted.</summary>
        void GrabOrLeavePaintLine(int x, int y)
        {
            var a = PaintLineA.Value; var b = PaintLineB.Value;
            var best = -1; var near = (double)HandlePixels;
            var places = new[] { a, b, Between(a, b) };
            for (var i = 0; i < 3; i++)
            {
                var foot = PaintLineScreen(places[i], 0); var head = PaintLineScreen(places[i], HandlePole);
                if (foot == null || head == null) continue;
                var d = Math.Min(Math.Sqrt(Math.Pow(foot.Value.X - x, 2) + Math.Pow(foot.Value.Y - y, 2)), Math.Sqrt(Math.Pow(head.Value.X - x, 2) + Math.Pow(head.Value.Y - y, 2)));
                if (d >= near) continue;
                near = d; best = i;
                PaintLineFoot = ((int)Math.Round(foot.Value.X) - x, (int)Math.Round(foot.Value.Y) - y);
            }
            PaintLineGrab = null;
            if (best >= 0) { PaintLineDrag = best; return; }
            if (TerrainPointerValid && TerrainPaintPath.OnLine(TerrainPointerX - a.X, TerrainPointerZ - a.Z, b.X - a.X, b.Z - a.Z, TerrainSession.Brush.Radius, false, out _))
            {
                PaintLineDrag = 2;
                PaintLineGrab = (Between(a, b).X - TerrainPointerX, Between(a, b).Z - TerrainPointerZ);
                return;
            }
            CommitPaintLine();
        }

        void DragPaintLine(int x, int y)
        {
            (double X, double Z) at;
            if (PaintLineGrab != null)
            {
                if (!TerrainPointerValid) return;
                at = (TerrainPointerX + PaintLineGrab.Value.X, TerrainPointerZ + PaintLineGrab.Value.Z);
            }
            else
            {
                // The foot of the handle keeps its distance from the pointer, so nothing jumps when its head is grabbed.
                var ground = GroundAtScreen(x + PaintLineFoot.X, y + PaintLineFoot.Y);
                if (ground == null) return;
                at = (ground.Value.TileX * 2048.0 + ground.Value.Location.X, ground.Value.TileZ * 2048.0 + ground.Value.Location.Z);
            }
            lock (PaintLineLock)
            {
                if (PaintLineA == null || PaintLineB == null) { PaintLineDrag = -1; return; }
                var a = PaintLineA.Value; var b = PaintLineB.Value;
                if (PaintLineDrag == 2)
                {
                    var middle = Between(a, b);
                    PaintLineA = (a.X + at.X - middle.X, a.Z + at.Z - middle.Z);
                    PaintLineB = (b.X + at.X - middle.X, b.Z + at.Z - middle.Z);
                    return;
                }
                var other = PaintLineDrag == 0 ? b : a;
                at = Straight(other, at);
                if (Apart(other, at) < ShortestPaintLine) return;
                if (PaintLineDrag == 0) PaintLineA = at; else PaintLineB = at;
            }
        }

        /// <summary>Drops the line that is not painted yet. False when there is none.</summary>
        public bool DropPaintLine()
        {
            lock (PaintLineLock)
            {
                var had = PaintLineA != null;
                PaintLineA = PaintLineB = null;
                PaintLineDrag = -1;
                PaintLineFirstHeld = false;
                TerrainSession.LinePending = false;
                return had;
            }
        }

        /// <summary>Puts the line on the paint layer, one undo step. A line without a second end is dropped. Updater thread, or the UI thread at a save.</summary>
        public void CommitPaintLine()
        {
            (double X, double Z)? from, to;
            bool off;
            lock (PaintLineLock)
            {
                from = PaintLineA; to = PaintLineB; off = PaintLineOff;
                DropPaintLine();
            }
            var store = TerrainSession.Store;
            if (from == null || to == null || store == null) return;
            var a = from.Value; var b = to.Value;
            var brush = TerrainSession.Brush;
            var uid = off ? 0u : TerrainSession.PaintUid;
            try
            {
                var clock = Stopwatch.StartNew();
                var undo = new MstsTerrainStore.Snapshot(store);
                PaintResult result;
                lock (TerrainSession.Lock)
                {
                    result = TerrainPaintPath.Line(store, undo, a, b, brush.Radius, uid, TerrainSession.PmapSide, TerrainSession.PaintBrush, brush.Intensity,
                        TerrainSession.PaintShape == PaintBrushShape.Square, TerrainSession.LockCorridor(), PaintRandom);
                    if (result.Texels == 0) undo.Restore();
                }
                if (DebugLog.On) DebugLog.Write("edit", string.Format("paint line {0:0.0} m, {1} texels on {2} tile(s) in {3} ms", Apart(a, b), result.Texels, result.Tiles.Count, clock.ElapsedMilliseconds));
                if (result.Problems.Count > 0) TerrainMessage(result.Problems[0], true);
                if (result.Texels == 0)
                {
                    if (result.Problems.Count == 0)
                        TerrainMessage(off ? "Line: no paint to take off here" : "Line: nothing to change, the ground already has this material or lies under locked track", true);
                    return;
                }
                TerrainSession.Done(undo, off ? "material line erased" : "material line", true);
                TerrainMessage(string.Format("{0}: line of {1:0.#} m, {2:0.#} m each side, {3}. " + ORE.EditorKeys.BindingText("EditUndo") + " undoes it",
                    off ? "Paint taken off" : "Painted " + PaintName(uid), Apart(a, b), brush.Radius, TerrainSession.PaintBrush.ToString().ToLowerInvariant()));
            }
            catch (Exception error)
            {
                Trace.TraceWarning("ORE paint line: {0}", error);
                TerrainMessage("The line was not painted: " + error.Message + " (details in F10)", true);
            }
        }

        // ------------------------------------------------------------------ drawing

        const float HandlePole = 34, HandleHead = 9;      // pixels

        /// <summary>A place on the ground in the camera's tile, this many pixels up, and the size of a pixel there in metres.</summary>
        Vector3 PaintLinePlace((double X, double Z) at, float up, out float pixel)
        {
            var camera = Viewer.Camera;
            var ground = TerrainSession.Store?.Elevation(at.X, at.Z) ?? TerrainPointerY;
            var p = new Vector3((float)(at.X - camera.TileX * 2048.0), ground + 0.15f, -(float)(at.Z - camera.TileZ * 2048.0));
            var depth = Math.Max(1f, -Vector3.Transform(p, camera.XnaView).Z);
            pixel = 2 * depth / (camera.XnaProjection.M22 * Viewer.DefaultViewport.Height);
            p.Y += up * pixel;
            return p;
        }

        /// <summary>The same place on the screen, or null when it is behind the camera.</summary>
        Vector2? PaintLineScreen((double X, double Z) at, float up)
        {
            var camera = Viewer.Camera;
            var p = PaintLinePlace(at, up, out _);
            if (Vector3.Transform(p, camera.XnaView).Z > -0.5f) return null;
            var s = Viewer.DefaultViewport.Project(p, camera.XnaProjection, camera.XnaView, Matrix.Identity);
            return new Vector2(s.X, s.Y);
        }

        /// <summary>Updater thread: the strip that will be painted, its outline and the handles. Inside TerrainSession.Lock.</summary>
        void PreparePaintLine(RenderFrame frame, Func<double, double, float> ground, Action<double, float, double, double, float, double, Color> line)
        {
            (double X, double Z)? from, to;
            lock (PaintLineLock) { from = PaintLineA; to = PaintLineB; }
            if (from == null) return;
            var a = from.Value;
            var b = to ?? (TerrainPointerValid ? PaintLinePoint(a) : a);
            var length = Apart(a, b);
            var off = PaintLineOff;
            var edge = off ? Color.OrangeRed : Color.Yellow;
            var fill = new List<VertexPositionColor>();
            var camera = Viewer.Camera;
            double ox = camera.TileX * 2048.0, oz = camera.TileZ * 2048.0;
            if (length >= ShortestPaintLine)
            {
                var r = (double)TerrainSession.Brush.Radius;
                var round = TerrainSession.PaintShape == PaintBrushShape.Round;
                double ux = (b.X - a.X) / length, uz = (b.Z - a.Z) / length;
                (double X, double Z) At(double along, double across) => (a.X + ux * along + uz * across, a.Z + uz * along - ux * across);
                // The strip follows the ground: pieces along the line and, for the soft edge of the airbrush, bands beside each other.
                const int bands = 8;
                var pieces = Math.Max(1, Math.Min(240, (int)Math.Ceiling(length / 4)));
                Color Shade(double across)
                {
                    var strength = MaterialPaint.Coverage(TerrainSession.PaintBrush, Math.Abs(across), r, 1);
                    return new Color(edge.R, edge.G, edge.B, (byte)(105 * strength));
                }
                void Quad((double X, double Z) p1, (double X, double Z) p2, (double X, double Z) p3, (double X, double Z) p4, Color c1, Color c2, Color c3, Color c4)
                {
                    VertexPositionColor V((double X, double Z) p, Color c) => new VertexPositionColor(new Vector3((float)(p.X - ox), ground(p.X, p.Z), -(float)(p.Z - oz)), c);
                    var v1 = V(p1, c1); var v2 = V(p2, c2); var v3 = V(p3, c3); var v4 = V(p4, c4);
                    fill.Add(v1); fill.Add(v2); fill.Add(v3); fill.Add(v1); fill.Add(v3); fill.Add(v4);
                }
                void Edge((double X, double Z) p1, (double X, double Z) p2) => line(p1.X, ground(p1.X, p1.Z), p1.Z, p2.X, ground(p2.X, p2.Z), p2.Z, edge);
                for (var i = 0; i < pieces; i++)
                {
                    double s1 = length * i / pieces, s2 = length * (i + 1) / pieces;
                    for (var k = 0; k < bands; k++)
                    {
                        double v1 = -r + 2 * r * k / bands, v2 = -r + 2 * r * (k + 1) / bands;
                        Quad(At(s1, v1), At(s2, v1), At(s2, v2), At(s1, v2), Shade(v1), Shade(v1), Shade(v2), Shade(v2));
                    }
                    Edge(At(s1, -r), At(s2, -r)); Edge(At(s1, r), At(s2, r));
                    line(At(s1, 0).X, ground(At(s1, 0).X, At(s1, 0).Z), At(s1, 0).Z, At(s2, 0).X, ground(At(s2, 0).X, At(s2, 0).Z), At(s2, 0).Z, Color.White);
                }
                foreach (var end in new[] { 0, 1 })
                {
                    if (!round) { for (var k = 0; k < bands; k++) Edge(At(end * length, -r + 2 * r * k / bands), At(end * length, -r + 2 * r * (k + 1) / bands)); continue; }
                    const int turns = 16;
                    for (var k = 0; k < turns; k++)
                    {
                        (double X, double Z) Rim(int step, double part)
                        {
                            var angle = Math.PI * step / turns;
                            return At(end * length + (end == 0 ? -1 : 1) * r * part * Math.Sin(angle), r * part * Math.Cos(angle));
                        }
                        for (var ring = 0; ring < 4; ring++)
                            Quad(Rim(k, ring / 4.0), Rim(k, (ring + 1) / 4.0), Rim(k + 1, (ring + 1) / 4.0), Rim(k + 1, ring / 4.0), Shade(r * ring / 4), Shade(r * (ring + 1) / 4), Shade(r * (ring + 1) / 4), Shade(r * ring / 4));
                        Edge(Rim(k, 1), Rim(k + 1, 1));
                    }
                }
            }
            AddPaintHandle(fill, a, to != null && PaintLineDrag == 0, false);
            if (to != null) { AddPaintHandle(fill, b, PaintLineDrag == 1, false); AddPaintHandle(fill, Between(a, b), PaintLineDrag == 2, true); }
            if (PaintBandMaterial == null) PaintBandMaterial = new BandMaterial(Viewer);
            var identity = Matrix.Identity;
            frame.AddPrimitive(PaintBandMaterial, new SignalPaths.Triangles(fill.ToArray()), RenderPrimitiveGroup.Overlay, ref identity);
        }

        /// <summary>A pole with a diamond on top, as large on the screen near by as far away.</summary>
        void AddPaintHandle(List<VertexPositionColor> output, (double X, double Z) at, bool dragged, bool middle)
        {
            var foot = PaintLinePlace(at, 0, out var pixel);
            if (Vector3.Transform(foot, Viewer.Camera.XnaView).Z > -0.5f) return;
            var color = dragged ? DraggedHandleColor : middle ? CentreHandleColor : CornerHandleColor;
            void Triangle(Vector3 a, Vector3 b, Vector3 c, float light)
            {
                var shade = new Color((byte)(color.R * light), (byte)(color.G * light), (byte)(color.B * light), (byte)255);
                output.Add(new VertexPositionColor(a, shade)); output.Add(new VertexPositionColor(b, shade)); output.Add(new VertexPositionColor(c, shade));
            }
            var up = new Vector3(0, HandlePole * pixel, 0);
            foreach (var side in new[] { new Vector3(1.2f * pixel, 0, 0), new Vector3(0, 0, 1.2f * pixel) })
            {
                Triangle(foot - side, foot + side, foot + side + up, 0.8f);
                Triangle(foot - side, foot + side + up, foot - side + up, 0.8f);
            }
            var head = foot + up;
            var size = (middle ? 0.75f : 1f) * HandleHead * pixel;
            var ring = new[] { new Vector3(size, 0, 0), new Vector3(0, 0, size), new Vector3(-size, 0, 0), new Vector3(0, 0, -size) };
            // Nothing hides anything here: the lower faces go first, the upper ones over them.
            for (var i = 0; i < 4; i++) Triangle(head - new Vector3(0, size, 0), head + ring[i], head + ring[(i + 1) % 4], 0.65f);
            for (var i = 0; i < 4; i++) Triangle(head + new Vector3(0, size, 0), head + ring[i], head + ring[(i + 1) % 4], i % 2 == 0 ? 1f : 0.88f);
        }

        /// <summary>See-through triangles over the ground, not hidden by it.</summary>
        sealed class BandMaterial : Material
        {
            readonly BasicEffect Effect;

            public BandMaterial(Viewer viewer) : base(viewer, "ORE paint line")
            {
                Effect = new BasicEffect(viewer.RenderProcess.GraphicsDevice) { VertexColorEnabled = true, LightingEnabled = false, TextureEnabled = false };
                SetSortingEffectId(Effect.CurrentTechnique);
            }

            public override bool GetBlending() => true;

            public override void SetState(GraphicsDevice graphicsDevice, Material previousMaterial)
            {
                graphicsDevice.BlendState = BlendState.NonPremultiplied;
                graphicsDevice.DepthStencilState = DepthStencilState.None;
                graphicsDevice.RasterizerState = RasterizerState.CullNone;
            }

            public override void Render(GraphicsDevice graphicsDevice, IEnumerable<RenderItem> renderItems, ref Matrix XNAViewMatrix, ref Matrix XNAProjectionMatrix)
            {
                Effect.View = XNAViewMatrix;
                Effect.Projection = XNAProjectionMatrix;
                foreach (var pass in Effect.CurrentTechnique.Passes)
                    foreach (var item in renderItems)
                    {
                        Effect.World = item.XNAMatrix;
                        pass.Apply();
                        item.RenderPrimitive.Draw(graphicsDevice);
                    }
            }

            public override void ResetState(GraphicsDevice graphicsDevice)
            {
                graphicsDevice.BlendState = BlendState.Opaque;
                graphicsDevice.RasterizerState = RasterizerState.CullCounterClockwise;
                graphicsDevice.DepthStencilState = DepthStencilState.Default;
            }
        }
    }
}
