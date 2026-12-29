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
//   2026-12-27 04:00 UTC  User: OpenRailwayMap's lines were 2 to 3 times too wide. They are now drawn as bands 1 m wide along the middle
//                         of the lines (RailwayTracks), on the ground, instead of the map's pictures. The camera's own tile comes first,
//                         and a tile whose lines could not be had is asked for again after a minute.
//   2026-12-27 14:01 UTC  User: memory grows while editing. The old line buffers are freed when the lines are built again (GraphicsLeftovers).
//   2026-12-29 14:28 UTC  User: USGS historical topo maps on the ground (Topo), in place of the street map. The part of a tile without a sheet stays bare; a
//                         tile that could not be had is asked for again after a minute.
//   2026-12-29 14:45 UTC  User: the topo maps are a layer of their own above the street map, with their own opacity; both can be on. After a change of sheet or
//                         //                         offset the old picture stays until the new one is made.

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
        /// <summary>Three layers, each on or off by itself: the street map, the USGS topo maps over it, OpenRailwayMap's lines on top.</summary>
        public static bool Visible { get => ShowStreets; set { if (ShowStreets != value) { ShowStreets = value; Tiles.Clear(); } } }
        public static bool Topo { get => ShowTopo; set { if (ShowTopo != value) { ShowTopo = value; Told = null; TopoTiles.Clear(); } } }
        public static bool Railways { get => ShowRailways; set { if (ShowRailways != value) { ShowRailways = value; Tracks.Clear(); } } }
        static volatile bool ShowStreets, ShowRailways, ShowTopo;
        /// <summary>What was said last about the topo maps, and what is to be said.</summary>
        static volatile string Told, Say;
        public static float Opacity = 0.85f;
        /// <summary>Of the topo maps: over the ground, or over the street map when that is on.</summary>
        public static float TopoOpacity = TopoMenu.OpacitySet;
        const int TextureSize = 2048;   // twice the map's own pixels, so street names stay sharp
        const int OverlayZoom = 16;
        const float RailwayWidth = 1f;  // metres (user: no more than that)
        const float RailwayLift = 0.45f;   // above the street map
        const double RailwayStep = 4;   // metres between points on the ground
        const int Cells = 128;          // 16 m mesh
        const float Lift = 0.3f;

        sealed class Entry
        {
            /// <summary>A holder of its own, so that a picture that is replaced is freed (GraphicsLeftovers).</summary>
            public sealed class Shot { public Texture2D Texture; }
            public volatile Shot Picture;
            public Texture2D Texture => Picture?.Texture;
            public volatile bool Loading, Failed;
            public long AskAgain;   // Environment.TickCount64, 0 = never
            public OverlayMesh Mesh;
            public int MeshVersion = -1;
            /// <summary>The sheets and offsets (TopoMaps.Version) the picture was made for, and the ones last asked for.</summary>
            public volatile int Made, Asked;
        }

        static readonly ConcurrentDictionary<(int, int), Entry> Tiles = new ConcurrentDictionary<(int, int), Entry>(), TopoTiles = new ConcurrentDictionary<(int, int), Entry>();
        static readonly SemaphoreSlim StreetGate = new SemaphoreSlim(2), TopoGate = new SemaphoreSlim(2);   // one server that is slow does not hold up the other map

        /// <summary>The railway lines over one tile.</summary>
        sealed class TrackEntry
        {
            public volatile RailwayTracks.Result Result;
            public volatile bool Loading;
            public long AskAgain;   // Environment.TickCount64
            public BandMesh Mesh;
            public int MeshVersion = -1;
            public RailwayTracks.Result MeshOf;
        }

        static readonly ConcurrentDictionary<(int, int), TrackEntry> Tracks = new ConcurrentDictionary<(int, int), TrackEntry>();
        static BandMaterial Bands;
        static OverlayMaterial Streets, OldMaps;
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
            if (!ShowStreets && !ShowRailways && !ShowTopo) return;
            var store = TerrainSession.Store;
            var route = TerrainSession.RoutePath;
            if (store == null || route == null) return;
            if (!string.Equals(RouteOf, route, StringComparison.OrdinalIgnoreCase)) { Tiles.Clear(); TopoTiles.Clear(); Tracks.Clear(); RouteOf = route; Service = null; }
            if (ShowRailways) PrepareRailways(viewer, frame, store);
            if (ShowStreets)
            {
                Service ??= FindService();
                Streets ??= new OverlayMaterial(viewer, "ORE OSM overlay", () => Opacity);
                PrepareLayer(viewer, frame, store, route, Tiles, Streets, false);
            }
            if (ShowTopo)
            {
                var say = Say; Say = null;
                if (say != null && say != Told) { Told = say; viewer.Simulator.Confirmer?.Message(Orts.Simulation.ConfirmLevel.Information, say); }
                OldMaps ??= new OverlayMaterial(viewer, "ORE topo maps", () => TopoOpacity);
                PrepareLayer(viewer, frame, store, route, TopoTiles, OldMaps, true);
            }
        }

        static void PrepareLayer(Viewer viewer, RenderFrame frame, ORE.Terrain.MstsTerrainStore store, string route, ConcurrentDictionary<(int, int), Entry> tiles, OverlayMaterial material, bool topo)
        {
            var version = topo ? TopoMaps.Version : 0;
            var camera = viewer.Camera;
            bool rebuilt = false;
            // Each tile holds about 20 MB: the ones left behind are let go (the downloads stay in the cache).
            foreach (var key in tiles.Keys)
                if ((Math.Abs(key.Item1 - camera.TileX) > 2 || Math.Abs(key.Item2 - camera.TileZ) > 2) && tiles.TryGetValue(key, out var far) && !far.Loading) tiles.TryRemove(key, out _);
            for (int tz = camera.TileZ - 1; tz <= camera.TileZ + 1; tz++)
                for (int tx = camera.TileX - 1; tx <= camera.TileX + 1; tx++)
                {
                    var entry = tiles.GetOrAdd((tx, tz), _ => new Entry());
                    // After a change of sheet or offset the picture there is stays until the new one is made.
                    if ((entry.Texture == null || entry.Made != version) && !entry.Loading
                        && (!entry.Failed || entry.Asked != version || entry.AskAgain != 0 && Environment.TickCount64 > entry.AskAgain)) StartLoad(viewer, route, tx, tz, entry, topo, version);
                    if (entry.Texture == null) continue;
                    if (entry.MeshVersion != TerrainSession.Edits && !rebuilt)
                    {
                        // One mesh per frame, so an edit does not stall the frame.
                        var mesh = BuildMesh(store, tx, tz);
                        if (mesh == null) continue;
                        if (topo) mesh.SortIndex = 1;   // drawn after the street map
                        entry.Mesh = mesh; entry.MeshVersion = TerrainSession.Edits; rebuilt = true;
                    }
                    if (entry.Mesh == null) continue;
                    entry.Mesh.Texture = entry.Texture;
                    var m = Matrix.CreateTranslation((tx - camera.TileX) * 2048, 0, -(tz - camera.TileZ) * 2048);
                    frame.AddPrimitive(material, entry.Mesh, RenderPrimitiveGroup.World, ref m);
                }
        }

        static void StartLoad(Viewer viewer, string route, int tx, int tz, Entry entry, bool topo, int version)
        {
            entry.Loading = true; entry.Failed = false; entry.Asked = version;
            var service = Service;
            var sheet = TopoMaps.Choice;
            Task.Run(async () =>
            {
                var gate = topo ? TopoGate : StreetGate;
                await gate.WaitAsync().ConfigureAwait(false);
                try
                {
                    RgbaImage picture;
                    if (topo)
                    {
                        if (!ShowTopo || !TopoTiles.TryGetValue((tx, tz), out var wanted) || wanted != entry) return;   // switched off or left behind while waiting
                        picture = await TopoMaps.TileAsync(CacheRoot(), tx, tz, TextureSize, sheet).ConfigureAwait(false);
                        if (picture == null)
                        {
                            entry.Failed = true; entry.AskAgain = 0; entry.Picture = null;
                            Say = "Topo maps: no " + TopoMaps.ScaleText(sheet.Scale) + " sheet here. View > Topo map options lists what there is";
                            return;
                        }
                    }
                    else
                    {
                        using var fetcher = new ImageryFetcher(ImageryFetcher.CacheFor(CacheRoot(), route, service));
                        picture = (await ImageryBuilder.BuildAsync(service, tx, tz, TextureSize, fetcher, CancellationToken.None, OverlayZoom - service.ZoomOffset).ConfigureAwait(false)).Texture;
                    }
                    // Smaller levels for the distance: without them the lines and letters flicker and break up.
                    var tex = new Texture2D(viewer.RenderProcess.GraphicsDevice, TextureSize, TextureSize, true, SurfaceFormat.Color);
                    var levels = TextureWriters.Mipmaps(picture);
                    for (int level = 0; level < levels.Count; level++) tex.SetData(level, null, levels[level].Data, 0, levels[level].Data.Length);
                    var shot = new Entry.Shot { Texture = tex };
                    GraphicsLeftovers.Own(shot, tex);
                    entry.Picture = shot; entry.Made = version;
                }
                catch (Exception e)
                {
                    entry.AskAgain = Environment.TickCount64 + 60000;
                    if (topo) Say = "Topo maps: " + e.Message;
                    entry.Failed = true;
                    Trace.TraceWarning("ORE {0} {1} {2}: {3}", topo ? "topo maps" : "OSM overlay", tx, tz, e.Message);
                }
                finally { entry.Loading = false; gate.Release(); }
            });
        }

        // ---------------------------------------------------------------- railway lines

        static void PrepareRailways(Viewer viewer, RenderFrame frame, ORE.Terrain.MstsTerrainStore store)
        {
            Bands ??= new BandMaterial(viewer);
            var camera = viewer.Camera;
            foreach (var key in Tracks.Keys)
                if ((Math.Abs(key.Item1 - camera.TileX) > 2 || Math.Abs(key.Item2 - camera.TileZ) > 2) && Tracks.TryGetValue(key, out var far) && !far.Loading) Tracks.TryRemove(key, out _);
            var rebuilt = false;
            // The camera's own tile first, then the ones around it, one at a time: the server is run by volunteers.
            var loading = Tracks.Values.Any(t => t.Loading);
            foreach (var (dx, dz) in Around)
            {
                int tx = camera.TileX + dx, tz = camera.TileZ + dz;
                var entry = Tracks.GetOrAdd((tx, tz), _ => new TrackEntry());
                var result = entry.Result;
                if (!loading && (result == null || !result.Complete && Environment.TickCount64 > entry.AskAgain)) { loading = true; StartRailways(tx, tz, entry); }
                if (result == null || result.Lines.Count == 0) continue;
                if ((entry.MeshVersion != TerrainSession.Edits || entry.MeshOf != result) && !rebuilt)
                {
                    entry.Mesh = BuildBands(store, tx, tz, result);
                    entry.MeshVersion = TerrainSession.Edits; entry.MeshOf = result; rebuilt = true;
                }
                if (entry.Mesh == null) continue;
                var m = Matrix.CreateTranslation(dx * 2048, 0, -dz * 2048);
                frame.AddPrimitive(Bands, entry.Mesh, RenderPrimitiveGroup.World, ref m);
            }
        }

        static readonly (int, int)[] Around = { (0, 0), (0, 1), (1, 0), (0, -1), (-1, 0), (1, 1), (1, -1), (-1, -1), (-1, 1) };

        static void StartRailways(int tx, int tz, TrackEntry entry)
        {
            entry.Loading = true;
            Task.Run(async () =>
            {
                try
                {
                    var result = await RailwayTracks.ForTileAsync(CacheRoot(), tx, tz, CancellationToken.None).ConfigureAwait(false);
                    if (!result.Complete) Trace.TraceWarning("ORE railway lines {0} {1}: {2}", tx, tz, result.Problem);
                    entry.AskAgain = Environment.TickCount64 + 60000;
                    // Lines that are there already are better than none.
                    if (result.Complete || entry.Result == null || result.Lines.Count > entry.Result.Lines.Count) entry.Result = result;
                }
                catch (Exception e)
                {
                    entry.AskAgain = Environment.TickCount64 + 60000;
                    entry.Result ??= new RailwayTracks.Result { Complete = false, Problem = e.Message };
                    Trace.TraceWarning("ORE railway lines {0} {1}: {2}", tx, tz, e.Message);
                }
                finally { entry.Loading = false; }
            });
        }

        /// <summary>Bands along the lines of one tile, following the ground on both edges; null when no ground is loaded.</summary>
        static BandMesh BuildBands(ORE.Terrain.MstsTerrainStore store, int tx, int tz, RailwayTracks.Result result)
        {
            var v = new List<VertexPositionColor>();
            double middleE = tx * 2048.0, middleN = tz * 2048.0;
            lock (TerrainSession.Lock)
            {
                foreach (var line in result.Lines)
                {
                    var color = new Color(line.Rgb >> 16, line.Rgb >> 8 & 255, line.Rgb & 255);
                    foreach (var band in RailwayBands.Along(line.Points, RailwayWidth, RailwayStep))
                    {
                        double e = (band.Left0.X + band.Right1.X) / 2 - middleE, n = (band.Left0.Y + band.Right1.Y) / 2 - middleN;
                        if (e < -1024 || e >= 1024 || n < -1024 || n >= 1024) continue;   // the neighbour draws it
                        if (!On(band.Left0, out var a) || !On(band.Right0, out var b) || !On(band.Left1, out var c) || !On(band.Right1, out var d)) continue;
                        v.Add(new VertexPositionColor(a, color)); v.Add(new VertexPositionColor(b, color)); v.Add(new VertexPositionColor(c, color));
                        v.Add(new VertexPositionColor(c, color)); v.Add(new VertexPositionColor(b, color)); v.Add(new VertexPositionColor(d, color));
                    }
                }
            }
            return v.Count == 0 ? null : new BandMesh(v.ToArray());

            bool On((double X, double Y) p, out Vector3 place)
            {
                var h = store.Elevation(p.X, p.Y);
                place = new Vector3((float)(p.X - middleE), (h ?? 0f) + RailwayLift, (float)-(p.Y - middleN));
                return h.HasValue;
            }
        }

        sealed class BandMesh : RenderPrimitive
        {
            readonly VertexPositionColor[] Vertices;
            VertexBuffer Buffer;
            public BandMesh(VertexPositionColor[] vertices) { Vertices = vertices; }

            public override void Draw(GraphicsDevice graphicsDevice)
            {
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

        sealed class BandMaterial : Material
        {
            readonly BasicEffect Effect;

            public BandMaterial(Viewer viewer) : base(viewer, "ORE railway lines")
            {
                Effect = new BasicEffect(viewer.RenderProcess.GraphicsDevice) { TextureEnabled = false, VertexColorEnabled = true, LightingEnabled = false };
                SetSortingEffectId(Effect.CurrentTechnique);
            }

            public override bool GetBlending() => true;

            public override void SetState(GraphicsDevice graphicsDevice, Material previousMaterial)
            {
                graphicsDevice.BlendState = BlendState.AlphaBlend;
                // Kept in the depth buffer, so the street map below never covers a line, whichever is drawn first.
                graphicsDevice.DepthStencilState = DepthStencilState.Default;
                graphicsDevice.RasterizerState = RasterizerState.CullNone;
            }

            public override void Render(GraphicsDevice graphicsDevice, IEnumerable<RenderItem> renderItems, ref Matrix XNAViewMatrix, ref Matrix XNAProjectionMatrix)
            {
                Effect.View = XNAViewMatrix;
                Effect.Projection = XNAProjectionMatrix;
                foreach (var item in renderItems)
                {
                    if (!(item.RenderPrimitive is BandMesh mesh)) continue;
                    Effect.World = item.XNAMatrix;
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

        // ---------------------------------------------------------------- street map

        internal static string CacheRoot()
        {
            var c = EditorSettings.Current.GetString("imageryCacheFolder", "");
            return string.IsNullOrWhiteSpace(c) ? ImageryJob.DefaultCacheRoot : c;
        }

        /// <summary>The street map of a tile for the plan view, from the same service and downloads.</summary>
        internal static async Task<RgbaImage> StreetsAsync(string route, int tx, int tz, int size)
        {
            var service = FindService();
            using var fetcher = new ImageryFetcher(ImageryFetcher.CacheFor(CacheRoot(), route, service));
            var zoom = size > 512 ? OverlayZoom : size > 256 ? OverlayZoom - 1 : OverlayZoom - 2;
            return (await ImageryBuilder.BuildAsync(service, tx, tz, size, fetcher, CancellationToken.None, zoom - service.ZoomOffset).ConfigureAwait(false)).Texture;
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
        public static void Clear() { Tiles.Clear(); TopoTiles.Clear(); Tracks.Clear(); Service = null; }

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
                    GraphicsLeftovers.Own(this, Buffer);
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

            readonly Func<float> Strength;

            public OverlayMaterial(Viewer viewer, string name, Func<float> strength) : base(viewer, name)
            {
                Strength = strength;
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
                Effect.Alpha = Math.Max(0f, Math.Min(1f, Strength()));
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
