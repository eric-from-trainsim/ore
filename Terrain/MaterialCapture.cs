// ORE - Other Route Editor
// File: Terrain/MaterialCapture.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-29 19:46 UTC  Created. User: capture what is inside the brush radius as a material for painting. The ground there (patch texture or map
//                         picture with the paint on it) is read as the merge does. Open Rails lays a material once over every 128 m patch, so the
//                         capture is laid over such a square in its true size: many overlapping cut-outs of it, each from another place in the
//                         brush, that also fit across the edges. That way no seams and no rows of equal copies show.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ORE.Imagery;

namespace ORE.Terrain
{
    /// <summary>What a capture gave: a new texture in TERRTEX, or the material that already covers the place.</summary>
    public sealed class CaptureResult
    {
        public string Texture, DetailTexture, Problem;
        public float DetailScale = 32;
        /// <summary>The whole area is painted with this material; no texture was made.</summary>
        public uint Existing;
        /// <summary>Pixels of the ground's own picture across the brush: few = a blurred material.</summary>
        public int SourcePixels;
        public float Radius;
    }

    public sealed partial class TerrainPaintMerge
    {
        /// <summary>A material covers one patch of 128 m.</summary>
        const double CaptureSpan = 128;
        /// <summary>More ground than this is not needed for one patch.</summary>
        public const float CaptureMaxRadius = 128;
        const int CaptureMinSide = 512, CaptureMaxSide = 2048;

        internal sealed class CapturePatch
        {
            public Entry Entry;
            public byte[] Ids;
            public int Side, Count, Samples, PX, PZ;
            public Dictionary<byte, TerrainMaterial> Materials;
            public string Detail;
        }

        /// <summary>The ground round a place as it is now; made while nothing else changes the terrain, read later.</summary>
        public sealed class CapturePlan
        {
            internal readonly Dictionary<(int, int, int, int), CapturePatch> Patches = new Dictionary<(int, int, int, int), CapturePatch>();
            internal double X, Z, Sin, Cos;
            internal bool Square;
            public float Radius;
            internal double Reach => Square ? Radius * (Math.Abs(Sin) + Math.Abs(Cos)) : Radius;
            /// <summary>Is a place (metres from the middle) inside the brush?</summary>
            internal bool Inside(double x, double z) => Square ? Math.Abs(x * Cos - z * Sin) <= Radius && Math.Abs(x * Sin + z * Cos) <= Radius : x * x + z * z <= (double)Radius * Radius;
        }

        static double PatchSpan(TerrainTile tile) => TerrainTile.TileSize / tile.PatchCount;

        /// <summary>Collects the patches under a brush (squareHeading in degrees for the square one). Null when there is no terrain.</summary>
        public static CapturePlan PlanCapture(MstsTerrainStore store, MaterialLibrary library, double x, double z, float radius, double? squareHeading)
        {
            var turn = (squareHeading ?? 0) * Math.PI / 180;
            var plan = new CapturePlan { X = x, Z = z, Radius = Math.Min(radius, CaptureMaxRadius), Square = squareHeading != null, Sin = Math.Sin(turn), Cos = Math.Cos(turn) };
            var reach = plan.Reach;
            for (var tz = MstsTerrainStore.TileOf(z - reach); tz <= MstsTerrainStore.TileOf(z + reach); tz++)
                for (var tx = MstsTerrainStore.TileOf(x - reach); tx <= MstsTerrainStore.TileOf(x + reach); tx++)
                {
                    var tile = store.Tile(tx, tz);
                    if (tile == null) continue;
                    var painted = tile.LoadMaterials(out _) && tile.PmapIds != null;
                    var materials = new Dictionary<byte, TerrainMaterial>();
                    if (painted) foreach (var kv in tile.MaterialIds) if (kv.Key != 0 && library?.Find(kv.Value) is TerrainMaterial m) materials[kv.Key] = m;
                    var shaders = tile.Shaders();
                    var span = PatchSpan(tile);
                    double west = MstsTerrainStore.WorldX(tx, -1024f), north = MstsTerrainStore.WorldZ(tz, 1024f);
                    var n = tile.PatchCount;
                    int At(double metres) => Math.Max(0, Math.Min(n - 1, (int)Math.Floor(metres / span)));
                    for (var pz = At(north - z - reach); pz <= At(north - z + reach); pz++)
                        for (var px = At(x - reach - west); px <= At(x + reach - west); px++)
                        {
                            var p = tile.GetPatch(px, pz);
                            var shader = ShaderOf(shaders, p);
                            plan.Patches[(tx, tz, px, pz)] = new CapturePatch
                            {
                                PX = px, PZ = pz, Count = n, Samples = tile.SampleCount / n, Ids = painted ? tile.PmapIds : null, Side = tile.PmapSide, Materials = materials,
                                Detail = shader != null && shader.TexSlots.Count > 1 ? shader.TexSlots[1].File : "microtex.ace",
                                Entry = new Entry { Texture = shader?.MainTexture, U0 = p.U0, V0 = p.V0, DUX = p.DUX, DUZ = p.DUZ, DVX = p.DVX, DVZ = p.DVZ, Detail = shader != null && shader.UvCalcs.Count > 1 ? shader.UvCalcs[1].DRaw : 0 },
                            };
                        }
                }
            return plan.Patches.Count == 0 ? null : plan;
        }

        /// <summary>One place of the plan: its patch, the place in it (0..1 east and south) and the material there (null = the patch texture).</summary>
        static CapturePatch PatchAt(CapturePlan plan, double x, double z, out double lx, out double lz, out TerrainMaterial material)
        {
            lx = lz = 0; material = null;
            int tx = MstsTerrainStore.TileOf(x), tz = MstsTerrainStore.TileOf(z);
            double east = (x - MstsTerrainStore.WorldX(tx, -1024f)) / TerrainTile.TileSize, south = (MstsTerrainStore.WorldZ(tz, 1024f) - z) / TerrainTile.TileSize;
            // Every patch of a tile has the same count, so the first one found tells it.
            foreach (var n in new[] { 16, 8, 32, 4, 64, 2, 1 })
            {
                int px = Math.Max(0, Math.Min(n - 1, (int)(east * n))), pz = Math.Max(0, Math.Min(n - 1, (int)(south * n)));
                if (!plan.Patches.TryGetValue((tx, tz, px, pz), out var patch) || patch.Count != n) continue;
                lx = Math.Max(0, Math.Min(1, east * n - px)); lz = Math.Max(0, Math.Min(1, south * n - pz));
                if (patch.Ids != null) patch.Materials.TryGetValue(Select(patch.Ids, patch.Side, (px + lx) / n, (pz + lz) / n, lx, lz), out material);
                return patch;
            }
            return null;
        }

        /// <summary>Reads the planned ground and writes it as a new texture into TERRTEX (and its Snow, Spring and Autumn folders when the ground has
        /// textures of its own there). free = false for a name that is taken.</summary>
        public CaptureResult Capture(CapturePlan plan, Func<string, bool> free)
        {
            var result = new CaptureResult { Radius = plan.Radius };
            Found.Clear();
            var images = new ConcurrentDictionary<string, Lazy<Picture>>(StringComparer.OrdinalIgnoreCase);

            // What lies there: one material all over is chosen as it is.
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var uids = new HashSet<uint>();
            var finest = double.MaxValue;
            const int look = 64;
            for (var j = 0; j < look; j++)
                for (var i = 0; i < look; i++)
                {
                    double dx = ((i + 0.5) / look * 2 - 1) * plan.Reach, dz = ((j + 0.5) / look * 2 - 1) * plan.Reach;
                    if (!plan.Inside(dx, dz)) continue;
                    var patch = PatchAt(plan, plan.X + dx, plan.Z + dz, out _, out _, out var m);
                    if (patch == null) continue;
                    uids.Add(m?.Uid ?? 0);
                    var texture = m?.Texture ?? patch.Entry.Texture;
                    if (string.IsNullOrEmpty(texture)) continue;
                    used.Add(texture);
                    var picture = TryLoad("", texture, images);
                    if (picture == null) continue;
                    var perPatch = m != null ? 1 : Span(patch.Entry, patch.Samples);
                    finest = Math.Min(finest, TerrainTile.TileSize / patch.Count / Math.Max(1, picture.Width * perPatch));
                }
            if (uids.Count == 1 && uids.First() != 0) { result.Existing = uids.First(); return result; }
            if (finest == double.MaxValue) { result.Problem = "the texture of the ground here can't be read"; return result; }
            result.SourcePixels = (int)Math.Round(2 * plan.Radius / finest);

            var side = CaptureMinSide;
            while (side < CaptureMaxSide && (CaptureSpan / side > finest * 1.01 || plan.Radius * side / CaptureSpan < 16)) side *= 2;
            while (side > CaptureMinSide && 2 * plan.Reach * side / CaptureSpan > 2048) side /= 2;

            // The fine structure close up: as at the middle of the brush.
            var centre = PatchAt(plan, plan.X, plan.Z, out _, out _, out var middle);
            if (middle != null) { result.DetailTexture = middle.DetailTexture; result.DetailScale = middle.DetailScale; }
            else if (centre != null)
            {
                result.DetailTexture = centre.Detail;
                var repeat = BitConverter.Int32BitsToSingle(centre.Entry.Detail);
                if (!(repeat > 0.01f && repeat < 10000)) repeat = 32;
                result.DetailScale = (float)Math.Max(1, Math.Round(repeat * Span(centre.Entry, centre.Samples)));
            }
            if (string.IsNullOrEmpty(result.DetailTexture) || SeasonFile("", result.DetailTexture) == null) { result.DetailTexture = "microtex.ace"; result.DetailScale = 32; }
            var detail = TryLoad("", result.DetailTexture, images);

            var folder = TerrainTextures.Folder(RoutePath);
            var number = 1;
            string name;
            do name = "captured_" + number++.ToString("000", Inv) + (Ace ? ".ace" : ".dds");
            while (!free(name) || TerrainTextures.FileOf(RoutePath, name) != null);
            ORE.Formats.RouteAccess.Demand(Path.Combine(folder, name));
            Directory.CreateDirectory(folder);
            foreach (var season in Seasons)
            {
                var place = season.Length == 0 ? folder : Directory.GetDirectories(folder).FirstOrDefault(d => string.Equals(Path.GetFileName(d), season, StringComparison.OrdinalIgnoreCase));
                if (place == null || season.Length > 0 && used.All(t => SeasonFile(season, t) == null)) continue;
                var ground = ReadGround(plan, season, CaptureSpan / side, images, detail, out var size);
                var image = Scatter(ground, size, side, plan);
                if (image == null) { result.Problem = "the texture of the ground here can't be read"; return result; }
                var path = Path.Combine(place, name);
                var temp = path + ".oretmp";
                if (Ace) TextureWriters.WriteAce(image, temp); else TextureWriters.WriteDds(image, temp);
                File.Move(temp, path, false);
            }
            result.Texture = name;
            return result;
        }

        /// <summary>The ground inside the brush, step metres per pixel, north up; red, green, blue and 1 (0 = outside or not known) per pixel.</summary>
        float[] ReadGround(CapturePlan plan, string season, double step, ConcurrentDictionary<string, Lazy<Picture>> images, Picture detail, out int size)
        {
            var n = size = Math.Max(2, (int)Math.Ceiling(2 * plan.Reach / step));
            var pixels = new float[n * n * 4];
            var gains = new ConcurrentDictionary<string, float[]>(StringComparer.OrdinalIgnoreCase);
            float[] Gain(string own) => gains.GetOrAdd(own ?? "", o =>
            {
                var picture = TryLoad(season, o, images);
                var gain = new[] { 1f, 1f, 1f };
                if (picture != null && detail != null && picture != detail) for (var c = 0; c < 3; c++) gain[c] = Math.Max(0.25f, Math.Min(4, picture.Mean[c] / detail.Mean[c]));
                return gain;
            });
            Parallel.For(0, n, j =>
            {
                var rgb = new float[3];
                var dz = (n / 2.0 - j - 0.5) * step;
                for (var i = 0; i < n; i++)
                {
                    var dx = (i + 0.5 - n / 2.0) * step;
                    if (!plan.Inside(dx, dz)) continue;
                    var patch = PatchAt(plan, plan.X + dx, plan.Z + dz, out var lx, out var lz, out var material);
                    if (patch == null) continue;
                    var picture = material != null ? TryLoad(season, material.Texture, images) : null;
                    if (picture != null) Picture.Sample(picture.LevelFor(picture.Width * step * patch.Count / TerrainTile.TileSize), lx, lz, rgb);
                    else
                    {
                        material = null;
                        var e = patch.Entry;
                        picture = TryLoad(season, e.Texture, images);
                        if (picture == null) continue;
                        double sx = lx * patch.Samples, sz = lz * patch.Samples;
                        Picture.Sample(picture.LevelFor(picture.Width * Span(e, patch.Samples) * step * patch.Count / TerrainTile.TileSize), e.U0 + sx * e.DUX + sz * e.DUZ, e.V0 + sx * e.DVX + sz * e.DVZ, rgb);
                    }
                    var gain = Gain(material != null ? material.DetailTexture : patch.Detail);
                    var o = (j * n + i) * 4;
                    for (var c = 0; c < 3; c++) pixels[o + c] = rgb[c] * gain[c];
                    pixels[o + 3] = 1;
                }
            });
            return pixels;
        }

        /// <summary>A square texture of side pixels that fits to itself, laid out of round cut-outs of the ground (size x size pixels, same scale).</summary>
        static RgbaImage Scatter(float[] ground, int size, int side, CapturePlan plan)
        {
            var mean = new double[3];
            var known = 0;
            for (var i = 0; i < size * size; i++)
                if (ground[i * 4 + 3] > 0) { known++; for (var c = 0; c < 3; c++) mean[c] += ground[i * 4 + c]; }
            if (known == 0) return null;
            for (var c = 0; c < 3; c++) mean[c] /= known;

            var radius = plan.Radius * side / CaptureSpan;
            var cut = Math.Max(1.5, 0.6 * radius);
            var cells = Math.Max(2, (int)Math.Ceiling(side / (0.9 * cut)));
            var cell = side / (double)cells;
            var near = (int)Math.Ceiling(cut / cell + 0.7);
            // Each cut-out: where its middle lies on the texture and in the ground, in whole pixels so nothing is blurred.
            var spots = new (int X, int Y, int FromX, int FromY)[cells * cells];
            var random = new Random(20261229);
            for (var i = 0; i < spots.Length; i++)
            {
                double Jitter() => (random.NextDouble() - 0.5) * 0.4;
                double x = (i % cells + 0.5 + Jitter()) * cell, y = (i / cells + 0.5 + Jitter()) * cell, u, v;
                do { u = random.NextDouble() * 2 - 1; v = random.NextDouble() * 2 - 1; } while (!plan.Square && u * u + v * v > 1);
                u *= 0.4 * radius; v *= 0.4 * radius;
                // Along the sides of a square brush; east = u cos + v sin, north = v cos - u sin.
                double east = plan.Square ? u * plan.Cos + v * plan.Sin : u, north = plan.Square ? v * plan.Cos - u * plan.Sin : v;
                spots[i] = ((int)Math.Round(x), (int)Math.Round(y), (int)Math.Round(size / 2.0 + east), (int)Math.Round(size / 2.0 - north));
            }
            var image = new RgbaImage(side, side);
            Parallel.For(0, side, y =>
            {
                var sum = new double[3];
                for (var x = 0; x < side; x++)
                {
                    double weights = 0;
                    sum[0] = sum[1] = sum[2] = 0;
                    int cx = (int)(x / cell), cy = (int)(y / cell);
                    for (var j = cy - near; j <= cy + near; j++)
                        for (var i = cx - near; i <= cx + near; i++)
                        {
                            int wi = ((i % cells) + cells) % cells, wj = ((j % cells) + cells) % cells;
                            var spot = spots[wj * cells + wi];
                            int dx = x - spot.X - (i - wi) / cells * side, dy = y - spot.Y - (j - wj) / cells * side;
                            var distance = Math.Sqrt((double)dx * dx + (double)dy * dy) / cut;
                            if (distance >= 1) continue;
                            int fx = spot.FromX + dx, fy = spot.FromY + dy;
                            if (fx < 0 || fy < 0 || fx >= size || fy >= size) continue;
                            var o = (fy * size + fx) * 4;
                            if (ground[o + 3] == 0) continue;
                            // Steep: nearly everywhere one cut-out shows alone, so the ground keeps its contrast, and the joins are narrow.
                            var weight = Math.Pow(1 - distance, 14);
                            weights += weight;
                            for (var c = 0; c < 3; c++) sum[c] += weight * (ground[o + c] - mean[c]);
                        }
                    var at = (y * side + x) * 4;
                    for (var c = 0; c < 3; c++) image.Data[at + c] = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(mean[c] + (weights > 0 ? sum[c] / weights : 0))));
                    image.Data[at + 3] = 255;
                }
            });
            return image;
        }
    }
}
