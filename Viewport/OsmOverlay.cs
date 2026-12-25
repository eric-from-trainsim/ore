// ORE - Other Route Editor
// File: Viewport/OsmOverlay.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-21 17:45 UTC  Created (P8 map imagery, build step 6). View > OSM overlay: OpenStreetMap (or the first service
//                         marked for overlay use) draped over the 3 x 3 tiles around the camera, editor only (nothing is
//                         written to the route). Map tiles are fetched in the background into the imagery cache, warped
//                         to a 1024 px texture per MSTS tile (zoom 16, about 2 m per pixel), and drawn on a 16 m mesh that
//                         follows the terrain (rebuilt after terrain edits), blended with osmOverlayOpacity.
//   2026-12-23 11:41 UTC  User: OpenRailwayMap as a map option. Railways lays its lines over the street map, or over the bare
//                         terrain when the street map is off.
//   2026-12-23 22:39 UTC  User: the street map was hard to read. 2048 px per tile instead of 1024, mipmaps, anisotropic filter, 85% opacity
//                         instead of 50% (the ground with its detail texture showed through); tiles left behind are let go.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ORE;
using ORE.Imagery;

namespace Orts.Viewer3D
{
    public static class OsmOverlay
    {
        /// <summary>Street map shown / OpenRailwayMap's railway lines shown; either alone or both.</summary>
        public static bool Visible { get => ShowStreets; set { if (ShowStreets != value) { ShowStreets = value; Tiles.Clear(); } } }
        public static bool Railways { get => ShowRailways; set { if (ShowRailways != value) { ShowRailways = value; Tiles.Clear(); } } }
        static volatile bool ShowStreets, ShowRailways;
        public static float Opacity = 0.85f;
        const int TextureSize = 2048;   // twice the map's own pixels, so street names stay sharp
        const int OverlayZoom = 16;
        const int RailwayZoom = 15;     // 512 px pictures, so as fine as zoom 16
        const int Cells = 128;          // 16 m mesh
        const float Lift = 0.3f;

        sealed class Entry
        {
            public volatile Texture2D Texture;
            public volatile bool Loading, Failed;
            public OverlayMesh Mesh;
            public int MeshVersion = -1;
        }

        static readonly ConcurrentDictionary<(int, int), Entry> Tiles = new ConcurrentDictionary<(int, int), Entry>();
        static readonly SemaphoreSlim Gate = new SemaphoreSlim(2);
        static OverlayMaterial Material;
        static ImageryService Service;
        static string RouteOf;

        static ImageryService FindService()
        {
            var store = new ImageryServiceStore();
            try { store.Load(); } catch (Exception) { }
            return store.Services.FirstOrDefault(s => s.Use == ImageryUse.Overlay)
                ?? ImageryServiceStore.Presets().First(s => s.Use == ImageryUse.Overlay);
        }

        /// <summary>Updater thread: adds the overlay of the tiles around the camera to the frame.</summary>
        public static void Prepare(Viewer viewer, RenderFrame frame)
        {
            if (!ShowStreets && !ShowRailways) return;
            var store = TerrainSession.Store;
            var route = TerrainSession.RoutePath;
            if (store == null || route == null) return;
            if (!string.Equals(RouteOf, route, StringComparison.OrdinalIgnoreCase)) { Tiles.Clear(); RouteOf = route; Service = null; }
            Service ??= FindService();
            Material ??= new OverlayMaterial(viewer);
            var camera = viewer.Camera;
            bool rebuilt = false;
            // Each tile holds about 20 MB: the ones left behind are let go (the downloads stay in the cache).
            foreach (var key in Tiles.Keys)
                if ((Math.Abs(key.Item1 - camera.TileX) > 2 || Math.Abs(key.Item2 - camera.TileZ) > 2) && Tiles.TryGetValue(key, out var far) && !far.Loading) Tiles.TryRemove(key, out _);
            for (int tz = camera.TileZ - 1; tz <= camera.TileZ + 1; tz++)
                for (int tx = camera.TileX - 1; tx <= camera.TileX + 1; tx++)
                {
                    var entry = Tiles.GetOrAdd((tx, tz), _ => new Entry());
                    if (entry.Texture == null)
                    {
                        if (!entry.Loading && !entry.Failed) StartLoad(viewer, route, tx, tz, entry);
                        continue;
                    }
                    if (entry.MeshVersion != TerrainSession.Edits && !rebuilt)
                    {
                        // One mesh per frame, so an edit does not stall the frame.
                        var mesh = BuildMesh(store, tx, tz);
                        if (mesh == null) continue;
                        entry.Mesh = mesh; entry.MeshVersion = TerrainSession.Edits; rebuilt = true;
                    }
                    if (entry.Mesh == null) continue;
                    entry.Mesh.Texture = entry.Texture;
                    var m = Matrix.CreateTranslation((tx - camera.TileX) * 2048, 0, -(tz - camera.TileZ) * 2048);
                    frame.AddPrimitive(Material, entry.Mesh, RenderPrimitiveGroup.World, ref m);
                }
        }

        static void StartLoad(Viewer viewer, string route, int tx, int tz, Entry entry)
        {
            entry.Loading = true;
            var service = Service;
            bool streets = ShowStreets, railways = ShowRailways;
            Task.Run(async () =>
            {
                await Gate.WaitAsync().ConfigureAwait(false);
                try
                {
                    RgbaImage picture = null, lines = null;
                    if (streets)
                    {
                        using var fetcher = new ImageryFetcher(ImageryFetcher.CacheFor(CacheRoot(), route, service));
                        picture = (await ImageryBuilder.BuildAsync(service, tx, tz, TextureSize, fetcher, CancellationToken.None, OverlayZoom - service.ZoomOffset).ConfigureAwait(false)).Texture;
                    }
                    if (railways)
                    {
                        using var fetcher = new ImageryFetcher(ImageryFetcher.CacheFor(CacheRoot(), route, RailwayMap.Service));
                        try { lines = await RailwayMap.LinesAsync(tx, tz, TextureSize, fetcher, RailwayZoom, CancellationToken.None).ConfigureAwait(false); }
                        catch (Exception e) when (picture != null) { Trace.TraceWarning("ORE OSM overlay: no railway lines: {0}", e.Message); }
                    }
                    if (picture == null) picture = lines; else if (lines != null) RailwayMap.Over(picture, lines);
                    // Smaller levels for the distance: without them the lines and letters flicker and break up.
                    var tex = new Texture2D(viewer.RenderProcess.GraphicsDevice, TextureSize, TextureSize, true, SurfaceFormat.Color);
                    var levels = TextureWriters.Mipmaps(picture);
                    for (int level = 0; level < levels.Count; level++) tex.SetData(level, null, levels[level].Data, 0, levels[level].Data.Length);
                    entry.Texture = tex;
                }
                catch (Exception e)
                {
                    entry.Failed = true;
                    Trace.TraceWarning("ORE OSM overlay {0} {1}: {2}", tx, tz, e.Message);
                }
                finally { entry.Loading = false; Gate.Release(); }
            });
        }

        static string CacheRoot()
        {
            var c = EditorSettings.Current.GetString("imageryCacheFolder", "");
            return string.IsNullOrWhiteSpace(c) ? ImageryJob.DefaultCacheRoot : c;
        }

        static OverlayMesh BuildMesh(ORE.Terrain.MstsTerrainStore store, int tx, int tz)
        {
            const int n = Cells + 1;
            var v = new VertexPositionTexture[n * n];
            bool any = false;
            lock (TerrainSession.Lock)
            {
                for (int j = 0; j < n; j++)
                    for (int i = 0; i < n; i++)
                    {
                        float lx = -1024f + i * 2048f / Cells, lz = 1024f - j * 2048f / Cells;
                        var h = store.Elevation(tx * 2048.0 + lx, tz * 2048.0 + lz);
                        if (h.HasValue) any = true;
                        v[j * n + i] = new VertexPositionTexture(new Vector3(lx, (h ?? 0f) + Lift, -lz), new Vector2(i / (float)Cells, j / (float)Cells));
                    }
            }
            return any ? new OverlayMesh(v) : null;
        }

        /// <summary>Drops every overlay texture (route closed, or the service changed).</summary>
        public static void Clear() { Tiles.Clear(); Service = null; }

        sealed class OverlayMesh : RenderPrimitive
        {
            static ushort[] Indices;
            readonly VertexPositionTexture[] Vertices;
            VertexBuffer Buffer;
            static IndexBuffer IndexBuffer;
            public Texture2D Texture;

            public OverlayMesh(VertexPositionTexture[] vertices) { Vertices = vertices; }

            static ushort[] MakeIndices()
            {
                const int n = Cells + 1;
                var list = new List<ushort>(Cells * Cells * 6);
                for (int j = 0; j < Cells; j++)
                    for (int i = 0; i < Cells; i++)
                    {
                        ushort a = (ushort)(j * n + i), b = (ushort)(a + 1), c = (ushort)(a + n), d = (ushort)(a + n + 1);
                        list.AddRange(new[] { a, b, d, a, d, c });
                    }
                return list.ToArray();
            }

            public override void Draw(GraphicsDevice graphicsDevice)
            {
                if (Buffer == null)
                {
                    Buffer = new VertexBuffer(graphicsDevice, typeof(VertexPositionTexture), Vertices.Length, BufferUsage.WriteOnly);
                    Buffer.SetData(Vertices);
                }
                if (IndexBuffer == null)
                {
                    Indices ??= MakeIndices();
                    IndexBuffer = new IndexBuffer(graphicsDevice, IndexElementSize.SixteenBits, Indices.Length, BufferUsage.WriteOnly);
                    IndexBuffer.SetData(Indices);
                }
                graphicsDevice.SetVertexBuffer(Buffer);
                graphicsDevice.Indices = IndexBuffer;
                graphicsDevice.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, Cells * Cells * 2);
            }
        }

        sealed class OverlayMaterial : Material
        {
            readonly BasicEffect Effect;
            // The ground is mostly seen at a flat angle; this keeps the map readable there.
            static readonly SamplerState Sharp = new SamplerState { Filter = TextureFilter.Anisotropic, MaxAnisotropy = 16, AddressU = TextureAddressMode.Clamp, AddressV = TextureAddressMode.Clamp, MipMapLevelOfDetailBias = -0.5f };

            public OverlayMaterial(Viewer viewer) : base(viewer, "ORE OSM overlay")
            {
                Effect = new BasicEffect(viewer.RenderProcess.GraphicsDevice) { TextureEnabled = true, VertexColorEnabled = false, LightingEnabled = false };
                SetSortingEffectId(Effect.CurrentTechnique);
            }

            public override bool GetBlending() => true;

            public override void SetState(GraphicsDevice graphicsDevice, Material previousMaterial)
            {
                graphicsDevice.BlendState = BlendState.AlphaBlend;
                graphicsDevice.DepthStencilState = DepthStencilState.DepthRead;
                graphicsDevice.RasterizerState = RasterizerState.CullNone;
                graphicsDevice.SamplerStates[0] = Sharp;
            }

            public override void Render(GraphicsDevice graphicsDevice, IEnumerable<RenderItem> renderItems, ref Matrix XNAViewMatrix, ref Matrix XNAProjectionMatrix)
            {
                Effect.View = XNAViewMatrix;
                Effect.Projection = XNAProjectionMatrix;
                // Lines alone hide little of the ground, so they are drawn strongly.
                Effect.Alpha = ShowStreets ? Math.Max(0f, Math.Min(1f, Opacity)) : Math.Max(0.9f, Math.Min(1f, Opacity));
                foreach (var item in renderItems)
                {
                    if (!(item.RenderPrimitive is OverlayMesh mesh) || mesh.Texture == null) continue;
                    Effect.World = item.XNAMatrix;
                    Effect.Texture = mesh.Texture;
                    foreach (var pass in Effect.CurrentTechnique.Passes)
                    {
                        pass.Apply();
                        mesh.Draw(graphicsDevice);
                    }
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
