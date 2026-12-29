// ORE - Other Route Editor
// File: Terrain/TerrainPaintMerge.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-22 21:18 UTC  Created (user, 12-22: "This should be done as part of the Terrain save"). Open Rails draws material
//                         paint only on the tiles round the camera; farther away it shows the patch texture. At each terrain
//                         save every painted patch gets its own texture in TERRTEX: the patch's texture with the paint drawn
//                         over it, chosen texel by texel as the terrain shader does. Textures shared by other patches are
//                         never changed and the paint layer (.pmap) stays, so paint can be edited or erased later. In ORE's
//                         memory a tile always has its original patch textures; only the saved .t (and the 3D view's copy)
//                         points to the merged ones. The originals are kept in <route>\ORE-paintmerge.txt.
//   2026-12-23 11:31 UTC  T1: asks RouteAccess first (read-only route).
//   2026-12-26 20:49 UTC  Mark can be read by TerrainCover.
//   2026-12-29 19:46 UTC  Partial, for MaterialCapture.cs.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using ORE.Imagery;

namespace ORE.Terrain
{
    public sealed partial class TerrainPaintMerge
    {
        public const string FileName = "ORE-paintmerge.txt";
        internal const string Mark = "_paint_";
        const string Heading = "ORE paint merge 1";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        /// <summary>Folders Open Rails takes seasonal terrain textures from; "" is the base folder.</summary>
        static readonly string[] Seasons = { "", "Snow", "Spring", "Autumn" };

        /// <summary>What a patch showed before the merge, and what its merged texture was made from.</summary>
        internal sealed class Entry
        {
            /// <summary>Of the texels and texture files used; "-" when the patch is not merged now.</summary>
            public string Hash = "-";
            public string Texture;
            public float U0, V0, DUX, DUZ, DVX, DVZ;
            /// <summary>Detail repeat of the shader (raw bytes).</summary>
            public int Detail;
            public bool Active => Hash != "-";
        }

        readonly string RoutePath, ListPath;
        readonly Dictionary<(int X, int Z, int PX, int PZ), Entry> Entries = new Dictionary<(int, int, int, int), Entry>();
        bool ListDirty;

        /// <summary>Merge at each save. Off: patches already merged go back to their own textures when their tile is saved.</summary>
        public bool Enabled = true;
        /// <summary>Texture side of a merged patch (128 m); finer originals get up to 1024.</summary>
        public int Size = 512;
        public bool Ace;
        public Func<MaterialLibrary> Library;
        /// <summary>Of the last save: file names of the textures written, tiles with merged patches, and what went wrong.</summary>
        public readonly List<string> Written = new List<string>(), Problems = new List<string>();
        public readonly HashSet<(int X, int Z)> Tiles = new HashSet<(int X, int Z)>();

        public TerrainPaintMerge(string routePath)
        {
            RoutePath = routePath;
            ListPath = Path.Combine(routePath, FileName);
            if (!File.Exists(ListPath)) return;
            foreach (var line in File.ReadAllLines(ListPath).Skip(1))
            {
                var f = line.Split('\t');
                if (f.Length < 13) continue;
                try
                {
                    float N(int i) => float.Parse(f[i], Inv);
                    Entries[(int.Parse(f[0], Inv), int.Parse(f[1], Inv), int.Parse(f[2], Inv), int.Parse(f[3], Inv))] = new Entry
                        { Hash = f[4], U0 = N(5), V0 = N(6), DUX = N(7), DUZ = N(8), DVX = N(9), DVZ = N(10), Detail = int.Parse(f[11], Inv), Texture = f[12] };
                }
                catch (FormatException) { Problems.Add(FileName + ": line not read: " + line); }
            }
        }

        /// <summary>The name in the .t file of a patch's merged texture.</summary>
        public static string NameOf(int tileX, int tileZ, int px, int pz) =>
            string.Format(Inv, "{0}{1}{2:00}_{3:00}.ace", TerrainTile.NameOf(tileX, tileZ), Mark, px, pz);

        bool FileThere((int X, int Z, int PX, int PZ) key)
        {
            var path = Path.Combine(TerrainTextures.Folder(RoutePath), NameOf(key.X, key.Z, key.PX, key.PZ));
            return File.Exists(path) || File.Exists(Path.ChangeExtension(path, ".dds"));
        }

        /// <summary>Is this one of the merged textures (never one to paint with)?</summary>
        public static bool IsMerged(string texture) => System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(texture ?? ""), @"^.{9}_paint_\d\d_\d\d\.(ace|dds)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        public bool HasMerged(int tileX, int tileZ) => Entries.Any(e => e.Value.Active && e.Key.X == tileX && e.Key.Z == tileZ);

        // ---------------------------------------------------------------- pointing patches at textures

        static TerrainShader ShaderOf(List<TerrainShader> shaders, in TerrainPatch p) => p.ShaderIndex >= 0 && p.ShaderIndex < shaders.Count ? shaders[p.ShaderIndex] : null;

        static void Point(TerrainTile tile, int px, int pz, string texture, float[] uv, int? detail)
        {
            var p = tile.GetPatch(px, pz);
            var shader = ShaderOf(tile.Shaders(), p).Clone();
            shader.TexSlots[0] = (texture, shader.TexSlots[0].A, shader.TexSlots[0].B);
            if (detail != null && shader.UvCalcs.Count > 1) { var c = shader.UvCalcs[1]; shader.UvCalcs[1] = (c.A, c.B, c.C, detail.Value); }
            p.ShaderIndex = tile.UseShader(shader);
            p.U0 = uv[0]; p.V0 = uv[1]; p.DUX = uv[2]; p.DUZ = uv[3]; p.DVX = uv[4]; p.DVZ = uv[5];
            tile.SetPatch(px, pz, p);
        }

        /// <summary>A tile just read from the route: its patches get their original textures again (in memory only).</summary>
        public void Unmerge(TerrainTile tile)
        {
            var dirty = tile.TDirty;
            var n = tile.PatchCount;
            var shaders = tile.Shaders();
            if (!shaders.Any(s => IsMerged(s.MainTexture))) return;
            for (var pz = 0; pz < n; pz++)
                for (var px = 0; px < n; px++)
                    if (string.Equals(ShaderOf(shaders, tile.GetPatch(px, pz))?.MainTexture, NameOf(tile.TileX, tile.TileZ, px, pz), StringComparison.OrdinalIgnoreCase)
                        && Entries.TryGetValue((tile.TileX, tile.TileZ, px, pz), out var e))
                        Point(tile, px, pz, e.Texture, new[] { e.U0, e.V0, e.DUX, e.DUZ, e.DVX, e.DVZ }, e.Detail);
            tile.TDirty = dirty;
        }

        /// <summary>Points the merged patches of a tile (a copy made for writing) at their merged textures.
        /// onlyCurrent: leave out patches painted or changed since the last save (for the 3D view).</summary>
        public void Point(TerrainTile tile, bool onlyCurrent)
        {
            if (onlyCurrent) Found.Clear();
            foreach (var kv in Entries.Where(e => e.Value.Active && e.Key.X == tile.TileX && e.Key.Z == tile.TileZ).ToList())
            {
                int px = kv.Key.PX, pz = kv.Key.PZ;
                if (onlyCurrent && Plan(tile, px, pz, tile.Shaders())?.Hash != kv.Value.Hash) continue;
                if (!FileThere(kv.Key)) continue;
                var side = TextureSide(kv.Value.Hash);
                var pad = Pad(side);
                var step = (float)((side - 2 * pad) / (double)side / (tile.SampleCount / tile.PatchCount));
                Point(tile, px, pz, NameOf(tile.TileX, tile.TileZ, px, pz), new[] { pad / (float)side, pad / (float)side, step, 0, 0, step }, DetailFor(kv.Value, tile.SampleCount));
            }
        }

        /// <summary>Texels of ground past the patch on each side, so smaller mipmaps don't pick up the opposite edge.</summary>
        static int Pad(int side) => Math.Max(1, side / 128);
        /// <summary>The hash starts with the texture side.</summary>
        static int TextureSide(string hash) => int.Parse(hash.Substring(0, hash.IndexOf(':')), Inv);

        static double Span(Entry e, int samples) => samples * Math.Sqrt(Math.Abs((double)e.DUX * e.DVZ - (double)e.DUZ * e.DVX));

        /// <summary>The detail texture repeats per texture width; keep its size on the ground.</summary>
        static int? DetailFor(Entry e, int sampleCount)
        {
            var was = (int)BitConverter.Int32BitsToSingle(e.Detail);
            var now = Math.Max(1, (int)Math.Round((was == 0 ? 32 : was) * Span(e, 16 * sampleCount / 256)));
            return now == (was == 0 ? 32 : was) ? e.Detail : BitConverter.SingleToInt32Bits(now);
        }

        // ---------------------------------------------------------------- saving

        sealed class Job
        {
            public int PX, PZ;
            public Entry Entry;
            public string Hash;
            public Dictionary<byte, TerrainMaterial> Materials;
        }

        /// <summary>Before a dirty tile is written: makes the merged textures that are new or out of date.</summary>
        public void Prepare(TerrainTile tile)
        {
            if (!tile.LoadMaterials(out var problem)) { Problems.Add(tile.BaseName + ": paint not merged: " + problem); return; }
            int n = tile.PatchCount;
            var shaders = tile.Shaders();
            var jobs = new List<Job>();
            for (var pz = 0; pz < n; pz++)
                for (var px = 0; px < n; px++)
                {
                    var key = (tile.TileX, tile.TileZ, px, pz);
                    Entries.TryGetValue(key, out var old);
                    var job = Enabled ? Plan(tile, px, pz, shaders) : null;
                    if (job == null)
                    {
                        // Nothing painted (any more). The original stays listed for older backups of the .t.
                        if (old != null && old.Active) { old.Hash = "-"; ListDirty = tile.TDirty = true; }
                        continue;
                    }
                    if (IsMerged(job.Entry.Texture)) { Problems.Add(tile.BaseName + ": patch " + px + ", " + pz + " not merged: its original texture is not known (" + FileName + ")"); continue; }
                    if (old != null && old.Hash == job.Hash && FileThere(key)) continue;
                    jobs.Add(job);
                }
            if (jobs.Count > 0)
            {
                var images = new ConcurrentDictionary<string, Lazy<Picture>>(StringComparer.OrdinalIgnoreCase);
                var made = new ConcurrentBag<Job>();
                Parallel.ForEach(jobs, job =>
                {
                    try { Bake(tile, job, images); made.Add(job); }
                    catch (Exception e) { lock (Problems) Problems.Add(tile.BaseName + ": patch " + job.PX + ", " + job.PZ + " not merged: " + e.Message); }
                });
                foreach (var job in made)
                {
                    job.Entry.Hash = job.Hash;
                    Entries[(tile.TileX, tile.TileZ, job.PX, job.PZ)] = job.Entry;
                    ListDirty = tile.TDirty = true;
                }
                // Not made: that patch shows its original, never an old state of the paint.
                foreach (var job in jobs.Except(made))
                    if (Entries.TryGetValue((tile.TileX, tile.TileZ, job.PX, job.PZ), out var old) && old.Active) { old.Hash = "-"; ListDirty = tile.TDirty = true; }
            }
            if (HasMerged(tile.TileX, tile.TileZ) || jobs.Count > 0) Tiles.Add((tile.TileX, tile.TileZ));
        }

        /// <summary>Writes the list of originals (before any .t that needs it). Returns the backup made.</summary>
        public string SaveList(string stamp)
        {
            if (!ListDirty) return null;
            ORE.Formats.RouteAccess.Demand(ListPath);
            var backup = File.Exists(ListPath) ? ORE.TrackDb.TrackDatabaseFiles.Backup(ListPath, stamp) : null;
            var text = new StringBuilder(Heading + ": original texture of each terrain patch whose paint is merged; needed to edit the paint. Do not delete.\r\n");
            foreach (var kv in Entries.OrderBy(e => e.Key))
            {
                var e = kv.Value;
                string N(float v) => v.ToString("R", Inv);
                text.Append(string.Join("\t", new[] { kv.Key.X.ToString(Inv), kv.Key.Z.ToString(Inv), kv.Key.PX.ToString(Inv), kv.Key.PZ.ToString(Inv), e.Hash,
                    N(e.U0), N(e.V0), N(e.DUX), N(e.DUZ), N(e.DVX), N(e.DVZ), e.Detail.ToString(Inv), e.Texture })).Append("\r\n");
            }
            var temp = ListPath + ".oretmp";
            File.WriteAllText(temp, text.ToString(), new UTF8Encoding(true));
            File.Move(temp, ListPath, true);
            ListDirty = false;
            return backup;
        }

        /// <summary>What a patch's merged texture would be made from, or null when nothing is painted on it.</summary>
        Job Plan(TerrainTile tile, int px, int pz, List<TerrainShader> shaders)
        {
            if (tile.PmapIds == null) return null;
            int n = tile.PatchCount, map = tile.PmapSide, texels = map / n;
            int margin = texels / 64 + 2;
            int x0 = Math.Max(0, px * texels - margin), x1 = Math.Min(map, (px + 1) * texels + margin), z0 = Math.Max(0, pz * texels - margin), z1 = Math.Min(map, (pz + 1) * texels + margin);
            var used = new bool[256];
            for (var z = pz * texels; z < (pz + 1) * texels; z++)
                for (var x = px * texels; x < (px + 1) * texels; x++) used[tile.PmapIds[z * map + x]] = true;
            var library = Library?.Invoke();
            TerrainMaterial Of(int id) { var uid = id == 0 ? 0 : tile.MaterialUidOf((byte)id); return uid == 0 ? null : library?.Find(uid); }
            if (!Enumerable.Range(1, 255).Any(id => used[id] && Of(id) != null)) return null;
            var p = tile.GetPatch(px, pz);
            var shader = ShaderOf(shaders, p);
            if (shader?.MainTexture == null) return null;
            var entry = new Entry { Texture = shader.MainTexture, U0 = p.U0, V0 = p.V0, DUX = p.DUX, DUZ = p.DUZ, DVX = p.DVX, DVZ = p.DVZ, Detail = shader.UvCalcs.Count > 1 ? shader.UvCalcs[1].DRaw : 0 };
            var materials = new Dictionary<byte, TerrainMaterial>();
            var from = new StringBuilder(string.Join("|", Size, map, Ace, entry.Texture, entry.U0.ToString("R", Inv), entry.V0.ToString("R", Inv), entry.DUX.ToString("R", Inv), entry.DUZ.ToString("R", Inv),
                entry.DVX.ToString("R", Inv), entry.DVZ.ToString("R", Inv), entry.Detail));
            Stamp(from, entry.Texture);
            using (var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA1))
            {
                for (var z = z0; z < z1; z++)
                {
                    sha.AppendData(tile.PmapIds, z * map + x0, x1 - x0);
                    for (var x = x0; x < x1; x++) used[tile.PmapIds[z * map + x]] = true;
                }
                for (var id = 1; id < 256; id++)
                    if (used[id] && Of(id) is TerrainMaterial m) { materials[(byte)id] = m; from.Append('|').Append(id).Append(m.Texture); Stamp(from, m.Texture); }
                sha.AppendData(Encoding.UTF8.GetBytes(from.ToString().ToLowerInvariant()));
                return new Job { PX = px, PZ = pz, Entry = entry, Materials = materials, Hash = SideFor(entry, tile.SampleCount / n).ToString(Inv) + ":" + Convert.ToHexString(sha.GetHashAndReset()) };
            }
        }

        /// <summary>Texture side: the setting, or more (to 1024) when the original shows finer pixels than that.</summary>
        int SideFor(Entry entry, int samples)
        {
            var side = Size;
            var file = SeasonFile("", entry.Texture);
            var width = file == null ? 0 : WidthOf(file);
            while (side < 1024 && side < width * Span(entry, samples) * 0.75) side *= 2;
            return side;
        }

        static int WidthOf(string file)
        {
            var head = new byte[40];
            using (var stream = File.OpenRead(file)) if (stream.Read(head, 0, head.Length) < head.Length) return 0;
            if (Encoding.ASCII.GetString(head, 0, 4) == "DDS ") return BitConverter.ToInt32(head, 16);
            return Encoding.ASCII.GetString(head, 0, 8) == "SIMISA@@" ? BitConverter.ToInt32(head, 24) : 0;
        }

        /// <summary>Adds the size and date of a texture's files, so a changed file is merged again.</summary>
        void Stamp(StringBuilder text, string texture)
        {
            foreach (var season in Seasons)
            {
                var file = SeasonFile(season, texture);
                if (file == null) continue;
                var info = new FileInfo(file);
                text.Append('|').Append(season).Append(info.Length).Append('@').Append(info.LastWriteTimeUtc.Ticks);
            }
        }

        /// <summary>Files found since BeginSave; looking one up in a large TERRTEX folder is slow.</summary>
        readonly ConcurrentDictionary<(string, string), string> Found = new ConcurrentDictionary<(string, string), string>();

        public void BeginSave() { Found.Clear(); Written.Clear(); Problems.Clear(); Tiles.Clear(); }

        string SeasonFile(string season, string texture) => Found.GetOrAdd((season, texture.ToLowerInvariant()), _ => TerrainTextures.FileOf(RoutePath, season.Length == 0 ? texture : Path.Combine(season, texture)));

        // ---------------------------------------------------------------- drawing

        /// <summary>A texture and its smaller levels, sampled with wrapping as Open Rails does.</summary>
        sealed class Picture
        {
            readonly RgbaImage Top;
            readonly Lazy<List<RgbaImage>> Levels;
            public readonly float[] Mean = new float[3];
            public int Width => Top.Width;
            public Picture(RgbaImage top)
            {
                Top = top;
                Levels = new Lazy<List<RgbaImage>>(() => TextureWriters.Mipmaps(top));
                var step = Math.Max(1, top.Width * top.Height / 65536); var count = 0;
                for (var i = 0; i < top.Width * top.Height; i += step, count++) for (var c = 0; c < 3; c++) Mean[c] += top.Data[i * 4 + c];
                for (var c = 0; c < 3; c++) Mean[c] = Math.Max(1, Mean[c] / count);
            }

            /// <summary>The level whose pixels are about as large as one step of the result.</summary>
            public RgbaImage LevelFor(double pixelsPerStep)
            {
                var level = (int)Math.Floor(Math.Log(Math.Max(1, pixelsPerStep), 2) + 0.5);
                return level <= 0 ? Top : Levels.Value[Math.Min(level, Levels.Value.Count - 1)];
            }

            public static void Sample(RgbaImage image, double u, double v, float[] rgb)
            {
                double fx = (u - Math.Floor(u)) * image.Width - 0.5, fy = (v - Math.Floor(v)) * image.Height - 0.5;
                int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy);
                float tx = (float)(fx - x0), ty = (float)(fy - y0);
                int x1 = (x0 + 1) % image.Width, y1 = (y0 + 1) % image.Height;
                if (x0 < 0) x0 += image.Width;
                if (y0 < 0) y0 += image.Height;
                int a = (y0 * image.Width + x0) * 4, b = (y0 * image.Width + x1) * 4, c = (y1 * image.Width + x0) * 4, d = (y1 * image.Width + x1) * 4;
                var data = image.Data;
                for (var i = 0; i < 3; i++)
                    rgb[i] = (data[a + i] * (1 - tx) + data[b + i] * tx) * (1 - ty) + (data[c + i] * (1 - tx) + data[d + i] * tx) * ty;
            }
        }

        Picture Load(string season, string texture, ConcurrentDictionary<string, Lazy<Picture>> images)
        {
            var file = SeasonFile(season, texture) ?? SeasonFile("", texture);
            return file == null ? null : images.GetOrAdd(file, f => new Lazy<Picture>(() => new Picture(TextureReader.Read(f)))).Value;
        }

        void Bake(TerrainTile tile, Job job, ConcurrentDictionary<string, Lazy<Picture>> images)
        {
            var name = NameOf(tile.TileX, tile.TileZ, job.PX, job.PZ);
            var folder = TerrainTextures.Folder(RoutePath);
            ORE.Formats.RouteAccess.Demand(Path.Combine(folder, name));
            var textures = job.Materials.Values.Select(m => m.Texture).Append(job.Entry.Texture).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var season in Seasons)
            {
                var place = season.Length == 0 ? folder : Directory.GetDirectories(folder).FirstOrDefault(d => string.Equals(Path.GetFileName(d), season, StringComparison.OrdinalIgnoreCase));
                if (place == null) continue;
                if (season.Length > 0 && textures.All(t => SeasonFile(season, t) == null))
                {
                    // Open Rails then uses the base folder's; an earlier seasonal one of ours must not stay.
                    foreach (var extension in new[] { ".ace", ".dds" }) File.Delete(Path.Combine(place, Path.ChangeExtension(name, extension)));
                    continue;
                }
                var image = Draw(tile, job, season, images);
                var path = Path.Combine(place, Path.ChangeExtension(name, Ace ? ".ace" : ".dds"));
                var temp = path + ".oretmp";
                if (Ace) TextureWriters.WriteAce(image, temp); else TextureWriters.WriteDds(image, temp);
                File.Move(temp, path, true);
                if (Ace) File.Delete(Path.ChangeExtension(path, ".dds")); // Open Rails takes the .dds first
                lock (Written) Written.Add(name);
            }
        }

        RgbaImage Draw(TerrainTile tile, Job job, string season, ConcurrentDictionary<string, Lazy<Picture>> images)
        {
            var e = job.Entry;
            int side = TextureSide(job.Hash), pad = Pad(side), n = tile.PatchCount, samples = tile.SampleCount / n;
            var basePicture = Load(season, e.Texture, images) ?? throw new FileNotFoundException(e.Texture + " not found");
            var perStep = Span(e, samples) / (side - 2 * pad);
            var baseLevel = basePicture.LevelFor(basePicture.Width * perStep);
            // Up close each material has its own detail texture; from afar only its mean brightness counts.
            var baseDetail = TryLoad(season, DetailOf(tile, job), images);
            var layers = new (RgbaImage Level, float[] Gain)[256];
            foreach (var kv in job.Materials)
            {
                var picture = TryLoad(season, kv.Value.Texture, images);
                if (picture == null) continue; // Open Rails skips a material without its texture too
                var detail = TryLoad(season, kv.Value.DetailTexture, images);
                var gain = new[] { 1f, 1f, 1f };
                if (detail != null && baseDetail != null && detail != baseDetail) for (var c = 0; c < 3; c++) gain[c] = Math.Max(0.25f, Math.Min(4, detail.Mean[c] / baseDetail.Mean[c]));
                layers[kv.Key] = (picture.LevelFor(picture.Width / (double)(side - 2 * pad)), gain);
            }
            var image = new RgbaImage(side, side);
            var rgb = new float[3];
            for (var y = 0; y < side; y++)
                for (var x = 0; x < side; x++)
                {
                    double lx = (x + 0.5 - pad) / (side - 2 * pad), lz = (y + 0.5 - pad) / (side - 2 * pad);
                    var layer = layers[Select(tile.PmapIds, tile.PmapSide, (job.PX + lx) / n, (job.PZ + lz) / n, lx, lz)];
                    var o = (y * side + x) * 4;
                    if (layer.Level != null)
                    {
                        Picture.Sample(layer.Level, lx, lz, rgb);
                        for (var c = 0; c < 3; c++) rgb[c] *= layer.Gain[c];
                    }
                    else
                    {
                        double sx = lx * samples, sz = lz * samples;
                        Picture.Sample(baseLevel, e.U0 + sx * e.DUX + sz * e.DUZ, e.V0 + sx * e.DVX + sz * e.DVZ, rgb);
                    }
                    for (var c = 0; c < 3; c++) image.Data[o + c] = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(rgb[c])));
                    image.Data[o + 3] = 255;
                }
            return image;
        }

        static string DetailOf(TerrainTile tile, Job job)
        {
            var shader = ShaderOf(tile.Shaders(), tile.GetPatch(job.PX, job.PZ));
            return shader != null && shader.TexSlots.Count > 1 ? shader.TexSlots[1].File : "microtex.ace";
        }

        Picture TryLoad(string season, string texture, ConcurrentDictionary<string, Lazy<Picture>> images)
        {
            if (string.IsNullOrEmpty(texture)) return null;
            try { return Load(season, texture, images); }
            catch (Exception e) when (e is InvalidDataException || e is IOException) { lock (Problems) Problems.Add(texture + ": " + e.Message); return null; }
        }

        /// <summary>The material drawn at a place: _PSSelectTerrainMaterial of Open Rails' SceneryShader.fx. The four texels
        /// round it are weighted and a fixed noise (one texture per patch, 2048 a side) picks one, for soft edges.</summary>
        public static byte Select(byte[] ids, int side, double mapX, double mapZ, double patchX, double patchZ)
        {
            double x = Math.Max(0, Math.Min(side, mapX * side)) - 0.5, z = Math.Max(0, Math.Min(side, mapZ * side)) - 0.5;
            int cx = (int)Math.Floor(x), cz = (int)Math.Floor(z);
            double fx = x - cx, fz = z - cz;
            byte At(int i, int j) => ids[Math.Max(0, Math.Min(side - 1, j)) * side + Math.Max(0, Math.Min(side - 1, i))];
            byte a = At(cx, cz), b = At(cx + 1, cz), c = At(cx, cz + 1), d = At(cx + 1, cz + 1);
            if (a == b && a == c && a == d) return a;
            double wa = (1 - fx) * (1 - fz), wb = fx * (1 - fz), wc = (1 - fx) * fz, wd = fx * fz;
            var probability = (Noise(patchX, patchZ) + 0.5) / 256;
            var support = wa + (b == a ? wb : 0) + (c == a ? wc : 0) + (d == a ? wd : 0);
            if (probability < support) return a;
            probability -= support;
            if (b != a)
            {
                support = wb + (c == b ? wc : 0) + (d == b ? wd : 0);
                if (probability < support) return b;
                probability -= support;
            }
            if (c != a && c != b)
            {
                support = wc + (d == c ? wd : 0);
                if (probability < support) return c;
            }
            return d;
        }

        static byte Noise(double u, double v)
        {
            uint column = (uint)((u - Math.Floor(u)) * 2048) & 2047, row = (uint)((v - Math.Floor(v)) * 2048) & 2047;
            unchecked
            {
                var h = column * 0x9e3779b9u ^ row * 0x85ebca6bu ^ 0x73518u;
                h ^= h >> 16; h *= 0x7feb352du; h ^= h >> 15; h *= 0x846ca68bu;
                return (byte)((h ^ (h >> 16)) >> 24);
            }
        }
    }
}
