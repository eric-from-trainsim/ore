// ORE - Other Route Editor
// File: Viewport/BoundaryGrid.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-23 11:24 UTC  Created (user 2026-12-23: .w file and tile boundaries, each on / off, with line width and color).
//                         The 2048 m square of each .w file (the terrain tile has the
//                         same edge), and the patch squares inside each terrain tile. The lines follow the ground.
//   2026-12-23 18:49 UTC  WideLineMaterial is also used for the boxes round selected objects.
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-27 02:34 UTC  WideLineMaterial can draw over everything (edges of the spike path ribbon).
//   2026-12-27 14:01 UTC  User: memory grows while editing. The old line buffers are freed when the lines are built again (GraphicsLeftovers).

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ORTS.Common;

namespace Orts.Viewer3D
{
    /// <summary>Boundary lines over the ground in the 3D view.</summary>
    public class BoundaryGrid
    {
        const float TileSize = 2048;
        /// <summary>Along a line the ground height is read at this distance, the spacing of the usual terrain grid.</summary>
        const float Step = 8;

        public static volatile bool ShowWorld;
        public static volatile bool ShowTiles;

        readonly Viewer Viewer;
        readonly Layer World, Patches;

        public BoundaryGrid(Viewer viewer)
        {
            Viewer = viewer;
            World = new Layer(viewer, "worldBoundary", System.Drawing.Color.Red, 3);
            Patches = new Layer(viewer, "tileBoundary", System.Drawing.Color.Silver, 1);
            ShowWorld = ORE.EditorSettings.Current.GetBool("showWorldBoundaries", true);
            ShowTiles = ORE.EditorSettings.Current.GetBool("showTileBoundaries", true);
        }

        [CallOnThread("Updater")]
        public void PrepareFrame(RenderFrame frame)
        {
            // The far edge of a .w square is worth seeing; the patch squares are for near work.
            var reach = Math.Max(1, Math.Min(3, (int)Math.Ceiling(Viewer.Settings.ViewingDistance / TileSize)));
            Patches.Prepare(frame, Viewer, ShowTiles, 1, (heights, tiles, range) => PatchLines(range, (x, z) => tiles.ContainsKey((x, z)) ? 2048f * tiles[(x, z)].Size / tiles[(x, z)].PatchCount : 0, heights));
            World.Prepare(frame, Viewer, ShowWorld, reach, (heights, tiles, range) => WorldLines(range, (x, z) => tiles.ContainsKey((x, z)), heights));
        }

        /// <summary>Ground height at a place: tile offset from the centre tile, x east and z north in that tile.</summary>
        public delegate float HeightAt(int tileX, int tileZ, float x, float z);

        /// <summary>The edges of every square with terrain within range tiles of the centre tile; a shared edge once. Line list,
        /// x east, y up, z north, metres from the middle of the centre tile.</summary>
        public static List<Vector3> WorldLines(int range, Func<int, int, bool> hasTile, HeightAt height) =>
            Lines(range, (x, z) => hasTile(x, z) ? TileSize : 0, height, 0.6f);

        /// <summary>The patch squares of every tile. patchSize = 0 where there is no terrain.</summary>
        public static List<Vector3> PatchLines(int range, Func<int, int, float> patchSize, HeightAt height) => Lines(range, patchSize, height, 0.5f);

        static List<Vector3> Lines(int range, Func<int, int, float> spacing, HeightAt height, float lift)
        {
            var lines = new List<Vector3>();
            const float half = TileSize / 2;
            // Just inside the tile where there is no neighbour to give the height of the edge.
            float Inside(float v, bool neighbour) => v >= half && !neighbour ? half - 0.01f : v;
            for (var tx = -range; tx <= range; tx++)
                for (var tz = -range; tz <= range; tz++)
                {
                    var gap = spacing(tx, tz);
                    if (gap <= 0) continue;
                    var east = tx < range && spacing(tx + 1, tz) > 0;
                    var north = tz < range && spacing(tx, tz + 1) > 0;
                    for (var at = -half; at <= half; at += gap)
                    {
                        if (at < half || !east) Line(at, true);
                        if (at < half || !north) Line(at, false);
                    }

                    void Line(float at, bool northward)
                    {
                        Vector3 Point(float along)
                        {
                            var x = northward ? at : along;
                            var z = northward ? along : at;
                            // The end of a line on the edge of the next tile is read there only when that tile has terrain.
                            var y = height(tx, tz, Inside(x, east && z < half), Inside(z, north && x < half));
                            return new Vector3(tx * TileSize + x, y + lift, tz * TileSize + z);
                        }
                        var last = Point(-half);
                        for (var along = -half + Step; along <= half; along += Step)
                        {
                            var next = Point(along);
                            lines.Add(last);
                            lines.Add(next);
                            last = next;
                        }
                    }
                }
            return lines;
        }

        /// <summary>The offsets in pixels at which a one pixel line is drawn to make it width pixels wide in any direction.</summary>
        public static List<Vector2> Offsets(int width)
        {
            var list = new List<Vector2>();
            for (var i = 0; i < width; i++) list.Add(new Vector2(i - (width - 1) / 2f, 0));
            for (var i = 0; i < width; i++) if (width > 1) list.Add(new Vector2(0, i - (width - 1) / 2f));
            return list;
        }

        /// <summary>One kind of boundary: built in the background when the camera enters another tile or the terrain in range changes.</summary>
        sealed class Layer
        {
            readonly string Setting;
            readonly System.Drawing.Color DefaultColor;
            readonly int DefaultWidth;
            readonly WideLineMaterial Material;
            StaticLines Shown;
            int TileX, TileZ;
            List<Tile> BuiltFrom;
            Color BuiltColor;
            Task<StaticLines> Building;
            int NextX, NextZ;

            public Layer(Viewer viewer, string setting, System.Drawing.Color color, int width)
            {
                Setting = setting;
                DefaultColor = color;
                DefaultWidth = width;
                Material = new WideLineMaterial(viewer, setting);
            }

            public void Prepare(RenderFrame frame, Viewer viewer, bool show, int range, Func<HeightAt, Dictionary<(int, int), Tile>, int, List<Vector3>> build)
            {
                if (Building != null && Building.IsCompleted)
                {
                    if (Building.IsFaulted) System.Diagnostics.Trace.TraceWarning("ORE boundaries: {0}", Building.Exception.GetBaseException().Message);
                    else { Shown = Building.Result; TileX = NextX; TileZ = NextZ; }
                    Building = null;
                }
                if (!show)
                {
                    Shown = null;
                    BuiltFrom = null;
                    return;
                }
                var camera = viewer.Camera;
                int cx = camera.TileX, cz = camera.TileZ;
                var c = ORE.EditorSettings.Current.GetColor(Setting + "Color", DefaultColor);
                var color = new Color(c.R, c.G, c.B);
                Material.Width = Math.Max(1, Math.Min(10, ORE.EditorSettings.Current.GetInt(Setting + "Width", DefaultWidth)));
                if (Building == null)
                {
                    // An edited tile is loaded again as a new Tile, so the tiles themselves tell when the ground changed.
                    var tiles = new Dictionary<(int, int), Tile>();
                    var list = new List<Tile>();
                    for (var x = -range; x <= range; x++)
                        for (var z = -range; z <= range; z++)
                        {
                            var tile = viewer.Tiles.GetTile(cx + x, cz + z);
                            list.Add(tile);
                            if (tile != null) tiles[(x, z)] = tile;
                        }
                    if (BuiltFrom == null || color != BuiltColor || cx != NextX || cz != NextZ || !list.SequenceEqual(BuiltFrom))
                    {
                        BuiltFrom = list;
                        BuiltColor = color;
                        NextX = cx;
                        NextZ = cz;
                        var manager = viewer.Tiles;
                        Building = Task.Run(() => new StaticLines(build((x, z, px, pz) => manager.GetElevation(cx + x, cz + z, px, pz), tiles, range), color));
                    }
                }
                if (Shown == null || Shown.Empty) return;
                var place = Matrix.CreateTranslation((TileX - cx) * TileSize, 0, -(TileZ - cz) * TileSize);
                frame.AddPrimitive(Material, Shown, RenderPrimitiveGroup.World, ref place);
            }
        }

        /// <summary>Lines that stay; the vertex buffer is made on the render thread when first drawn.</summary>
        sealed class StaticLines : RenderPrimitive
        {
            VertexPositionColor[] Vertices;
            readonly int Count;
            VertexBuffer Buffer;

            public bool Empty => Count == 0;

            public StaticLines(List<Vector3> points, Color color)
            {
                Vertices = points.Select(p => new VertexPositionColor(new Vector3(p.X, p.Y, -p.Z), color)).ToArray();
                Count = Vertices.Length;
            }

            public override void Draw(GraphicsDevice graphicsDevice)
            {
                if (Buffer == null)
                {
                    Buffer = new VertexBuffer(graphicsDevice, typeof(VertexPositionColor), Count, BufferUsage.WriteOnly);
                    Buffer.SetData(Vertices);
                    GraphicsLeftovers.Own(this, Buffer);
                    Vertices = null;
                }
                graphicsDevice.SetVertexBuffer(Buffer);
                graphicsDevice.DrawPrimitives(PrimitiveType.LineList, 0, Count / 2);
            }
        }

        /// <summary>Direct3D draws lines one pixel wide, so a wide line is drawn several times, each a pixel further.</summary>
        internal sealed class WideLineMaterial : Material
        {
            readonly BasicEffect Effect;
            public volatile int Width = 1;

            readonly bool OnTop;

            public WideLineMaterial(Viewer viewer, string name, bool onTop = false)
                : base(viewer, "ORE " + name)
            {
                OnTop = onTop;
                Effect = new BasicEffect(viewer.RenderProcess.GraphicsDevice) { VertexColorEnabled = true, LightingEnabled = false, TextureEnabled = false };
                SetSortingEffectId(Effect.CurrentTechnique);
            }

            public override void SetState(GraphicsDevice graphicsDevice, Material previousMaterial)
            {
                graphicsDevice.BlendState = BlendState.Opaque;
                graphicsDevice.DepthStencilState = OnTop ? DepthStencilState.None : DepthStencilState.Default;
                graphicsDevice.RasterizerState = RasterizerState.CullNone;
            }

            public override void Render(GraphicsDevice graphicsDevice, IEnumerable<RenderItem> renderItems, ref Matrix XNAViewMatrix, ref Matrix XNAProjectionMatrix)
            {
                Effect.View = XNAViewMatrix;
                var view = graphicsDevice.Viewport;
                foreach (var offset in Offsets(Width))
                {
                    // Moved after the projection: the same number of pixels at any distance.
                    Effect.Projection = XNAProjectionMatrix * Matrix.CreateTranslation(offset.X * 2 / view.Width, offset.Y * 2 / view.Height, 0);
                    foreach (var pass in Effect.CurrentTechnique.Passes)
                        foreach (var item in renderItems)
                        {
                            Effect.World = item.XNAMatrix;
                            pass.Apply();
                            item.RenderPrimitive.Draw(graphicsDevice);
                        }
                }
            }

            public override void ResetState(GraphicsDevice graphicsDevice)
            {
                graphicsDevice.RasterizerState = RasterizerState.CullCounterClockwise;
                graphicsDevice.DepthStencilState = DepthStencilState.Default;
            }
        }
    }
}
