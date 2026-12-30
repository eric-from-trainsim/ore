// ORE - Other Route Editor
// File: Viewport/OverlapShade.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// View > Overlapping track (not in the TDB): a see-through salmon band over the track pieces that lie on track of the track
// database without being in it. They join nothing: decoration, or left over.
// Change history:
//   2026-12-26 15:45 UTC  Created (user 2026-12-26: shade in salmon only overlapping track that is not in the TDB and forms no working node).
//   2026-12-27 14:01 UTC  User: memory grows while editing. The old line buffers are freed when the lines are built again (GraphicsLeftovers).
//   2026-12-29 19:07 UTC  Hidden track is not shaded.
//   2026-12-30 20:50 UTC  Bands takes the height over the track (FoundHighlight.cs uses it).

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ORE;
using ORE.TrackDb;

namespace Orts.Viewer3D
{
    public partial class ObjectSelection
    {
        public static volatile bool ShowOverlaps;

        /// <summary>Half the width of the band, metres (a little wider than the sleepers), and its height over the track line.</summary>
        const float OverlapHalfWidth = 1.7f, OverlapLift = 0.35f;

        (int, int, int, int, int, uint)? OverlapKey;
        Task<Dictionary<(int, int), VertexPositionColor[]>> OverlapTask;
        Dictionary<(int, int), OverlapBand> OverlapBands = new Dictionary<(int, int), OverlapBand>();
        OverlapMaterial OverlapMaterialOf;

        /// <summary>Updater thread. The pieces are compared in the background when the track, the databases or the camera's tile change.</summary>
        void PrepareOverlaps(RenderFrame frame)
        {
            if (!ShowOverlaps)
            {
                OverlapKey = null;
                OverlapBands.Clear();
                return;
            }
            if (OverlapTask != null && OverlapTask.IsCompleted)
            {
                if (OverlapTask.IsFaulted) OreLog.Step("Overlapping track: " + OverlapTask.Exception.GetBaseException().Message);
                else OverlapBands = OverlapTask.Result.ToDictionary(p => p.Key, p => new OverlapBand(p.Value));
                OverlapTask = null;
            }
            var camera = Viewer.Camera;
            if (OverlapTask == null && TdbSession.Ready && !TdbSession.Busy && TdbSession.Catalog != null)
            {
                var c = EditorSettings.Current.GetColor("overlapTrackColor", System.Drawing.Color.Salmon);
                var color = new Color(c.R, c.G, c.B);
                var key = (Version, TdbSession.Version, WorldEdits.Version, camera.TileX, camera.TileZ, color.PackedValue);
                if (OverlapKey != key)
                {
                    OverlapKey = key;
                    var pieces = new List<TrackPiece>();
                    lock (Lock)
                        foreach (var obj in ObjectsAround(camera.TileX, camera.TileZ))
                            if (!IsHidden(obj) && TdbSession.IsTrackPiece(obj.Source) && TdbSession.PieceOf(obj) is TrackPiece piece && !piece.IsRoad) pieces.Add(piece);
                    var catalog = TdbSession.Catalog;
                    OverlapTask = Task.Run(() => Bands(Overlapping(pieces, TdbSession.InDatabase, k => TdbSession.SwitchOverlays?.IsOverlay(k) == true || TdbSession.WaitsToBeAdded(k), catalog), catalog, color));
                }
            }
            if (OverlapBands.Count == 0) return;
            OverlapMaterialOf ??= new OverlapMaterial(Viewer);
            foreach (var pair in OverlapBands)
            {
                var place = Matrix.CreateTranslation((pair.Key.Item1 - camera.TileX) * 2048f, 0, -(pair.Key.Item2 - camera.TileZ) * 2048f);
                frame.AddPrimitive(OverlapMaterialOf, pair.Value, RenderPrimitiveGroup.World, ref place);
            }
        }

        /// <summary>The track pieces outside the database that lie on pieces in it over their whole length. skip = pieces that belong to
        /// something that works: the rails of a dynamic switch, or track waiting to be added.</summary>
        public static List<TrackPiece> Overlapping(IList<TrackPiece> pieces, Func<PieceKey, bool> inDatabase, Func<PieceKey, bool> skip, TsectionCatalog catalog)
        {
            var parts = pieces.Where(p => !p.IsRoad).ToLookup(p => inDatabase(p.Key));
            return TrackOverlays.FindDuplicates(parts[false].Where(p => !skip(p.Key)), parts[true], catalog, true).Select(d => d.Piece).ToList();
        }

        /// <summary>A flat band along every path of the pieces: triangles by tile, XNA coordinates in that tile.</summary>
        public static Dictionary<(int, int), VertexPositionColor[]> Bands(IEnumerable<TrackPiece> pieces, TsectionCatalog catalog, Color color, float lift = OverlapLift)
        {
            var tiles = new Dictionary<(int, int), List<VertexPositionColor>>();
            foreach (var segment in pieces.Select(p => TrackPieces.Layout(p, catalog)).Where(l => l.Problem == null).SelectMany(l => l.Segments).Where(s => s.Geom != null))
            {
                var start = segment.Start;
                if (!tiles.TryGetValue((start.TileX, start.TileZ), out var list)) tiles.Add((start.TileX, start.TileZ), list = new List<VertexPositionColor>());
                var length = TrackGeometry.Length(segment.Geom);
                var steps = segment.Geom.IsCurve ? Math.Max(1, (int)Math.Ceiling(length / 4)) : 1;
                (Vector3 Left, Vector3 Right) Edge(int i)
                {
                    var at = TrackGeometry.Advance(start, segment.Geom, length * i / steps);
                    var p = at.P + new Vector3((at.TileX - start.TileX) * 2048f, lift, (at.TileZ - start.TileZ) * 2048f);
                    var side = new Vector3((float)Math.Cos(at.AY), 0, -(float)Math.Sin(at.AY)) * OverlapHalfWidth;
                    Vector3 Xna(Vector3 v) => new Vector3(v.X, v.Y, -v.Z);
                    return (Xna(p - side), Xna(p + side));
                }
                var last = Edge(0);
                for (var i = 1; i <= steps; i++)
                {
                    var next = Edge(i);
                    foreach (var corner in new[] { last.Left, next.Left, next.Right, last.Left, next.Right, last.Right }) list.Add(new VertexPositionColor(corner, color));
                    last = next;
                }
            }
            return tiles.ToDictionary(t => t.Key, t => t.Value.ToArray());
        }

        /// <summary>The bands of one tile; the vertex buffer is made on the render thread when first drawn.</summary>
        sealed class OverlapBand : RenderPrimitive
        {
            readonly VertexPositionColor[] Vertices;
            VertexBuffer Buffer;

            public OverlapBand(VertexPositionColor[] vertices) { Vertices = vertices; }

            public override void Draw(GraphicsDevice graphicsDevice)
            {
                if (Vertices.Length < 3) return;
                if (Buffer == null)
                {
                    Buffer = new VertexBuffer(graphicsDevice, typeof(VertexPositionColor), Vertices.Length, BufferUsage.WriteOnly);
                    Buffer.SetData(Vertices);
                    GraphicsLeftovers.Own(this, Buffer);
                }
                graphicsDevice.SetVertexBuffer(Buffer);
                graphicsDevice.DrawPrimitives(PrimitiveType.TriangleList, 0, Vertices.Length / 3);
            }
        }

        /// <summary>See-through color without light; the rails still show through it.</summary>
        sealed class OverlapMaterial : Material
        {
            readonly BasicEffect Effect;

            public OverlapMaterial(Viewer viewer) : base(viewer, "ORE overlapping track")
            {
                Effect = new BasicEffect(viewer.RenderProcess.GraphicsDevice) { VertexColorEnabled = true, LightingEnabled = false, TextureEnabled = false, Alpha = 0.6f };
                SetSortingEffectId(Effect.CurrentTechnique);
            }

            public override bool GetBlending() => true;

            public override void SetState(GraphicsDevice graphicsDevice, Material previousMaterial)
            {
                graphicsDevice.BlendState = BlendState.AlphaBlend;
                graphicsDevice.DepthStencilState = DepthStencilState.DepthRead;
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
