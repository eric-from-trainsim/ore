// ORE - Other Route Editor
// File: Viewport/TerrainGrid.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-17 22:47 UTC  Created (user). View > Hide terrain: the terrain (and water) is not drawn, so objects under
//                         the ground can be seen and clicked; a wire grid follows the ground shape instead, around the
//                         camera (Settings > Viewport: terrainGridRadius, terrainGridStep, terrainGridColor), with tile
//                         edges in terrainGridTileColor. Hiding the terrain also turns "stick to terrain" off so the
//                         camera can go through the ground; showing it again puts the camera setting back.
//   2026-12-23 22:56 UTC  Changed colors show at once.
//   2026-12-27 14:01 UTC  User: memory grows while editing. The old line buffers are freed when the lines are built again (GraphicsLeftovers).

using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ORTS.Common;

namespace Orts.Viewer3D
{
    /// <summary>Hide-terrain switch and the wire grid drawn in place of the terrain.</summary>
    public class TerrainGrid
    {
        /// <summary>True = terrain and water are not drawn (read by TerrainDrawer on the updater thread).</summary>
        public static volatile bool HideTerrain;

        readonly Viewer Viewer;
        readonly TrackLines.LineMaterial Material;
        GridLines Lines;
        int CentreTileX, CentreTileZ;
        Vector2 Centre;           // MSTS metres in the centre tile, snapped to the grid step
        float BuiltRadius, BuiltStep;
        /// <summary>The colors were changed (Settings): build the grid again.</summary>
        public static volatile bool Redraw;
        bool StickBefore;
        bool WasHidden;

        public TerrainGrid(Viewer viewer)
        {
            Viewer = viewer;
            Material = new TrackLines.LineMaterial(viewer);
        }

        static float Radius => Math.Max(50f, Math.Min(3000f, ORE.EditorSettings.Current.GetFloat("terrainGridRadius", 600f)));

        static float Step
        {
            get
            {
                // Grid steps that divide 2048 keep the lines on the tile edges.
                var wanted = Math.Max(2f, ORE.EditorSettings.Current.GetFloat("terrainGridStep", 8f));
                var step = 2f;
                while (step * 2 <= wanted && step < 256) step *= 2;
                return step;
            }
        }

        /// <summary>Hide or show the terrain (any thread).</summary>
        public static void SetHidden(bool hidden) => HideTerrain = hidden;

        [CallOnThread("Updater")]
        public void PrepareFrame(RenderFrame frame)
        {
            var hidden = HideTerrain;
            if (hidden != WasHidden)
            {
                // Camera through the ground while the terrain is hidden; back as it was afterwards.
                if (hidden)
                {
                    StickBefore = OreEditorCamera.StickToTerrain;
                    OreEditorCamera.StickToTerrain = false;
                }
                else
                {
                    OreEditorCamera.StickToTerrain = StickBefore;
                    Lines = null;
                }
                WasHidden = hidden;
            }
            if (!hidden)
                return;

            var camera = Viewer.Camera;
            var radius = Radius;
            var step = Step;
            var here = new Vector2(camera.CameraWorldLocation.Location.X, camera.CameraWorldLocation.Location.Z);
            var offset = new Vector2((camera.TileX - CentreTileX) * 2048f, (camera.TileZ - CentreTileZ) * 2048f) + here - Centre;
            if (Redraw || Lines == null || radius != BuiltRadius || step != BuiltStep || offset.Length() > radius / 4)
            {
                Redraw = false;
                Build(camera.TileX, camera.TileZ, here, radius, step);
            }
            if (Lines == null)
                return;
            var xnaMatrix = Matrix.CreateTranslation((CentreTileX - camera.TileX) * 2048, 0, -(CentreTileZ - camera.TileZ) * 2048);
            frame.AddPrimitive(Material, Lines, RenderPrimitiveGroup.World, ref xnaMatrix);
        }

        void Build(int tileX, int tileZ, Vector2 here, float radius, float step)
        {
            var gridColor = ToXna(ORE.EditorSettings.Current.GetColor("terrainGridColor", System.Drawing.Color.FromArgb(90, 150, 90)));
            var tileColor = ToXna(ORE.EditorSettings.Current.GetColor("terrainGridTileColor", System.Drawing.Color.FromArgb(230, 200, 60)));
            var centre = new Vector2((float)Math.Round(here.X / step) * step, (float)Math.Round(here.Y / step) * step);
            var n = (int)Math.Ceiling(radius / step);
            var tiles = Viewer.Tiles;
            // Heights of the grid points once; MSTS x east, z north, relative to the centre tile.
            var size = 2 * n + 1;
            var heights = new float[size, size];
            for (var i = 0; i < size; i++)
                for (var j = 0; j < size; j++)
                    heights[i, j] = tiles.GetElevation(tileX, tileZ, centre.X + (i - n) * step, centre.Y + (j - n) * step);
            bool IsTileEdge(float v) => Math.Abs(Math.IEEERemainder(v - 1024f, 2048f)) < 0.01f;
            var vertices = new List<VertexPositionColor>(size * size * 4);
            void Add(int i1, int j1, int i2, int j2, Color color)
            {
                float X(int i) => centre.X + (i - n) * step;
                float Z(int j) => centre.Y + (j - n) * step;
                vertices.Add(new VertexPositionColor(new Vector3(X(i1), heights[i1, j1] + 0.05f, -Z(j1)), color));
                vertices.Add(new VertexPositionColor(new Vector3(X(i2), heights[i2, j2] + 0.05f, -Z(j2)), color));
            }
            for (var i = 0; i < size; i++)
            {
                for (var j = 0; j < size; j++)
                {
                    var x = centre.X + (i - n) * step;
                    var z = centre.Y + (j - n) * step;
                    // Round grid: leave out points beyond the radius.
                    if ((i - n) * (i - n) + (j - n) * (j - n) > n * n) continue;
                    if (i + 1 < size && (i + 1 - n) * (i + 1 - n) + (j - n) * (j - n) <= n * n)
                        Add(i, j, i + 1, j, IsTileEdge(z) ? tileColor : gridColor);
                    if (j + 1 < size && (i - n) * (i - n) + (j + 1 - n) * (j + 1 - n) <= n * n)
                        Add(i, j, i, j + 1, IsTileEdge(x) ? tileColor : gridColor);
                }
            }
            Lines = new GridLines(vertices.ToArray());
            CentreTileX = tileX;
            CentreTileZ = tileZ;
            Centre = centre;
            BuiltRadius = radius;
            BuiltStep = step;
        }

        static Color ToXna(System.Drawing.Color c) => new Color(c.R, c.G, c.B);

        /// <summary>The grid's lines; the vertex buffer is made on the render thread when first drawn.</summary>
        class GridLines : RenderPrimitive
        {
            readonly VertexPositionColor[] Vertices;
            VertexBuffer Buffer;

            public GridLines(VertexPositionColor[] vertices)
            {
                Vertices = vertices;
            }

            public override void Draw(GraphicsDevice graphicsDevice)
            {
                if (Vertices.Length < 2)
                    return;
                if (Buffer == null)
                {
                    Buffer = new VertexBuffer(graphicsDevice, typeof(VertexPositionColor), Vertices.Length, BufferUsage.WriteOnly);
                    Buffer.SetData(Vertices);
                    GraphicsLeftovers.Own(this, Buffer);
                }
                graphicsDevice.SetVertexBuffer(Buffer);
                graphicsDevice.DrawPrimitives(PrimitiveType.LineList, 0, Vertices.Length / 2);
            }
        }
    }
}
