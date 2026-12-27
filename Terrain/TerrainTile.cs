// ORE - Other Route Editor
// File: Terrain/TerrainTile.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-21 16:29 UTC  Created (P5 terrain, build step 1). One 2048 m terrain tile: the .t (kept as a SIMIS block tree, so
//                         fields ORE does not edit stay byte for byte), the _y.raw heights (raw ushort values, metres =
//                         floor + value x scale, row by row from the north-west corner, x east, z south, as ORTS
//                         TerrainAltitudeFile) and the optional _f.raw flags (0x04 = hidden vertex). A height that leaves
//                         the tile's range re-encodes the whole tile with a new floor / scale. Patches (16 x 16,
//                         flags / shader / UV / error bias), shaders and water levels can be read and changed. Save writes
//                         only what changed, after a "<file>.YYYYMMDD-HHMM.bak" backup; never _n.raw / _e.raw (user).
//   2026-12-21 16:44 UTC  WriteCopy: the tile as edited into ORE's live folder, so the 3D view redraws it before saving.
//   2026-12-21 16:44 UTC  Material map (.pmap) per tile: load, id <-> uid map (id 0 reserved = imagery), create, save with the
//                         terrain materials block; kept in Clone / Restore for undo.
//   2026-12-21 16:44 UTC  Heights / flags files are always <tile>_y.raw / <tile>_f.raw, as Open Rails Tiles.cs opens them.
//   2026-12-21 16:44 UTC  ChangeGrid (grid resample) and CreateLike (new tile laid out like a neighbour, plain patch mapping).
//   2026-12-22 21:19 UTC  Save and WriteCopy can write a .t that differs from the tile in memory (TerrainPaintMerge).
//   2026-12-23 11:31 UTC  T1: asks RouteAccess first (read-only route).
//   2026-12-23 11:36 UTC  OnlyShader: one shader on the whole tile (Create new route).
//   2026-12-23 18:42 UTC  TryParseName also reads the names of 4 km tiles (quad tree).
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-27 04:39 UTC  WriteWhole: every file of the tile is written by the next save (undo of a removed tile whose files are gone).
//   2026-12-27 14:03 UTC  User: undo data on disk instead of in memory. Kept: the content of a tile for undo, through UndoStore.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Orts.Formats.Msts;
using Orts.Parsers.Msts;

namespace ORE.Terrain
{
    /// <summary>One patch of a tile (68-byte terrain_patchset_patch).</summary>
    public struct TerrainPatch
    {
        public uint Flags;
        public float CenterX, AverageY, CenterZ, FactorY, RangeY, RadiusM;
        public int ShaderIndex;
        public float U0, V0, DUX, DUZ, DVX, DVZ, ErrorBias;
        public bool Water { get => (Flags & 0xC0) != 0; set => Flags = value ? Flags | 0xC0 : Flags & ~0xC0u; }
        public bool Hidden { get => (Flags & 1) != 0; set => Flags = value ? Flags | 1 : Flags & ~1u; }

        public static TerrainPatch From(byte[] d) => new TerrainPatch
        {
            Flags = BitConverter.ToUInt32(d, 0), CenterX = F(d, 4), AverageY = F(d, 8), CenterZ = F(d, 12), FactorY = F(d, 16), RangeY = F(d, 20),
            RadiusM = F(d, 24), ShaderIndex = BitConverter.ToInt32(d, 28), U0 = F(d, 32), V0 = F(d, 36), DUX = F(d, 40), DUZ = F(d, 44),
            DVX = F(d, 48), DVZ = F(d, 52), ErrorBias = F(d, 56),
        };

        static float F(byte[] d, int o) => BitConverter.ToSingle(d, o);

        /// <summary>Writes the fields into the patch's data (bytes after the known fields are kept).</summary>
        public void To(byte[] d)
        {
            void P(float v, int o) => Array.Copy(BitConverter.GetBytes(v), 0, d, o, 4);
            Array.Copy(BitConverter.GetBytes(Flags), 0, d, 0, 4);
            P(CenterX, 4); P(AverageY, 8); P(CenterZ, 12); P(FactorY, 16); P(RangeY, 20); P(RadiusM, 24);
            Array.Copy(BitConverter.GetBytes(ShaderIndex), 0, d, 28, 4);
            P(U0, 32); P(V0, 36); P(DUX, 40); P(DUZ, 44); P(DVX, 48); P(DVZ, 52); P(ErrorBias, 56);
        }
    }

    /// <summary>A terrain shader: name, texture slots (file, a, b) and UV calcs.</summary>
    public sealed class TerrainShader
    {
        public string Name;
        public List<(string File, int A, int B)> TexSlots = new List<(string, int, int)>();
        /// <summary>UV calcs; D is kept as its raw 4 bytes (files differ on int or float there).</summary>
        public List<(int A, int B, int C, int DRaw)> UvCalcs = new List<(int, int, int, int)>();
        public string MainTexture => TexSlots.Count > 0 ? TexSlots[0].File : null;
        /// <summary>Stands in for the detail texture where none is wanted: Open Rails always draws one, and an even mid grey changes nothing.</summary>
        public const string FlatDetail = "ORE_flat.ace";
        public bool HasFlatDetail => TexSlots.Count > 1 && string.Equals(TexSlots[1].File, FlatDetail, StringComparison.OrdinalIgnoreCase);

        public string Key => Name + "|" + string.Join("|", TexSlots.Select(t => t.File + "," + t.A + "," + t.B)) + "|" + string.Join("|", UvCalcs.Select(u => u.A + "," + u.B + "," + u.C + "," + u.DRaw));
        public TerrainShader Clone() => new TerrainShader { Name = Name, TexSlots = TexSlots.ToList(), UvCalcs = UvCalcs.ToList() };
    }

    public sealed class TerrainTile
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public const float TileSize = 2048f;
        /// <summary>The default value step (metres per raw unit).</summary>
        public const float DefaultScale = 0.001953125f;

        public static readonly Dictionary<uint, SimisPrefix> Containers = new Dictionary<uint, SimisPrefix>
        {
            { (uint)TokenID.terrain, SimisPrefix.None },
            { (uint)TokenID.terrain_samples, SimisPrefix.None },
            { (uint)TokenID.terrain_shaders, SimisPrefix.UInt },
            { (uint)TokenID.terrain_shader, SimisPrefix.String },
            { (uint)TokenID.terrain_texslots, SimisPrefix.UInt },
            { (uint)TokenID.terrain_uvcalcs, SimisPrefix.UInt },
            { (uint)TokenID.terrain_patches, SimisPrefix.None },
            { (uint)TokenID.terrain_patchsets, SimisPrefix.UInt },
            { (uint)TokenID.terrain_patchset, SimisPrefix.None },
            { (uint)TokenID.terrain_patchset_patches, SimisPrefix.None },
            { (uint)TokenID.TSRETerrainMaterials, SimisPrefix.None },
        };

        public readonly int TileX, TileZ;
        public string TilesFolder { get; private set; }
        public string BaseName { get; private set; }
        public SimisFile TFile;
        public ushort[] Raw;
        public byte[] Flags;
        public bool TDirty, YDirty, FDirty;
        public bool IsNew;
        public bool Dirty => TDirty || YDirty || FDirty || PDirty;
        /// <summary>Material map (.pmap) texels, row 0 north; null when the tile has none (or it is not loaded yet).</summary>
        public byte[] PmapIds;
        public int PmapSide;
        public bool PDirty;
        Dictionary<byte, uint> pmapUids;
        bool materialsLoaded;

        public TerrainTile(int tileX, int tileZ) { TileX = tileX; TileZ = tileZ; }

        public static string NameOf(int tileX, int tileZ) => TileName.FromTileXZ(tileX, tileZ, TileName.Zoom.Small);

        /// <summary>Tile x / z from a 2048 m tile file name ("-11dbfba0"), the reverse of ORTS TileName.FromTileXZ; false when it is not one.</summary>
        public static bool TryParseName(string name, out int tileX, out int tileZ) => TryParseName(name, out tileX, out tileZ, out var level) && level == 1;

        /// <summary>Also a 4096 m tile ("_11dbfba"): level 2, a 2048 m tile is level 1.</summary>
        public static bool TryParseName(string name, out int tileX, out int tileZ, out int level)
        {
            tileX = tileZ = level = 0;
            name = Path.GetFileNameWithoutExtension(name ?? "");
            var zoom = name.Length == 9 && name[0] == '-' ? 15 : name.Length == 8 && name[0] == '_' ? 14 : 0;
            if (zoom == 0 || !name.Skip(1).All(Uri.IsHexDigit)) return false;
            int rectX = -16384, rectZ = -16384, rectW = 16384, rectH = 16384;
            for (var z = 0; z < zoom; z++)
            {
                var digit = Convert.ToInt32(name[1 + z / 2].ToString(), 16);
                var v = z % 2 == 0 ? (digit >> 2) & 3 : digit & 3;
                var north = (v & 2) == 0;
                var east = north ^ ((v & 1) == 0);
                if (east) rectX += rectW;
                if (north) rectZ += rectH;
                rectW /= 2;
                rectH /= 2;
            }
            tileX = rectX;
            tileZ = rectZ;
            level = 16 - zoom;
            return string.Equals(TileName.FromTileXZ(tileX, tileZ, (TileName.Zoom)zoom), name, StringComparison.OrdinalIgnoreCase);
        }
        public string TPath => Path.Combine(TilesFolder, BaseName + ".t");
        // Open Rails (Tiles.cs) always opens <tile>_y.raw and <tile>_f.raw, whatever the .t names; so does ORE.
        public string YPath => FindFile(TilesFolder, BaseName + "_y.raw") ?? Path.Combine(TilesFolder, BaseName + "_y.raw");
        public string FPath => FindFile(TilesFolder, BaseName + "_f.raw") ?? Path.Combine(TilesFolder, BaseName + "_f.raw");

        /// <summary>The route's TILES folder whatever its case.</summary>
        public static string FindTilesFolder(string routePath)
        {
            if (Directory.Exists(routePath))
                foreach (var d in Directory.GetDirectories(routePath))
                    if (string.Equals(Path.GetFileName(d), "TILES", StringComparison.OrdinalIgnoreCase)) return d;
            return Path.Combine(routePath, "TILES");
        }

        /// <summary>A file in a folder, matched without regard to case; null when missing.</summary>
        public static string FindFile(string folder, string name)
        {
            var exact = Path.Combine(folder, name);
            if (File.Exists(exact)) return exact;
            if (!Directory.Exists(folder)) return null;
            return Directory.GetFiles(folder).FirstOrDefault(f => string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase));
        }

        public static bool Exists(string tilesFolder, int tileX, int tileZ) => FindFile(tilesFolder, NameOf(tileX, tileZ) + ".t") != null;

        public static TerrainTile Load(string tilesFolder, int tileX, int tileZ)
        {
            var tile = new TerrainTile(tileX, tileZ) { TilesFolder = tilesFolder, BaseName = NameOf(tileX, tileZ) };
            var tpath = FindFile(tilesFolder, tile.BaseName + ".t") ?? throw new FileNotFoundException("no terrain tile " + tile.BaseName + ".t");
            tile.BaseName = Path.GetFileNameWithoutExtension(tpath);
            tile.TFile = SimisFile.Read(tpath, Containers);
            var n = tile.SampleCount;
            if (n <= 0) throw new InvalidDataException(tpath + ": no terrain_nsamples");
            var ypath = FindFile(tilesFolder, tile.BaseName + "_y.raw") ?? throw new FileNotFoundException("no heights file for " + tile.BaseName);
            var bytes = File.ReadAllBytes(ypath);
            if (bytes.Length < n * n * 2) throw new InvalidDataException(Path.GetFileName(ypath) + " is " + bytes.Length + " bytes, " + (n * n * 2) + " expected");
            tile.Raw = new ushort[n * n];
            Buffer.BlockCopy(bytes, 0, tile.Raw, 0, n * n * 2);
            var fpath = FindFile(tilesFolder, tile.BaseName + "_f.raw");
            if (fpath != null)
            {
                var fb = File.ReadAllBytes(fpath);
                if (fb.Length >= n * n) tile.Flags = fb.Take(n * n).ToArray();
            }
            return tile;
        }

        // ---------------------------------------------------------------- .t fields

        public SimisBlock Root => TFile.Block((uint)TokenID.terrain);
        SimisBlock Samples => Root?.Child((uint)TokenID.terrain_samples);
        SimisBlock SampleLeaf(TokenID id) => Samples?.Child((uint)id);

        public int SampleCount => SampleLeaf(TokenID.terrain_nsamples)?.Int() ?? 256;
        public float SampleSize => SampleLeaf(TokenID.terrain_sample_size)?.Float() ?? 8f;
        public float Floor
        {
            get => SampleLeaf(TokenID.terrain_sample_floor)?.Float() ?? 0f;
            private set { SampleLeaf(TokenID.terrain_sample_floor).SetFloat(value); TDirty = true; }
        }
        public float Scale
        {
            get => SampleLeaf(TokenID.terrain_sample_scale)?.Float() ?? DefaultScale;
            private set { SampleLeaf(TokenID.terrain_sample_scale).SetFloat(value); TDirty = true; }
        }
        public string YBufferName { get { var b = SampleLeaf(TokenID.terrain_sample_ybuffer); return b == null ? null : b.String(); } }
        public string FBufferName { get { var b = SampleLeaf(TokenID.terrain_sample_fbuffer); return b == null ? null : b.String(); } }

        // ---------------------------------------------------------------- heights

        public float RawToHeight(ushort v) => (float)(Floor + (double)v * Scale);

        /// <summary>Height of sample (x east, z south from the north-west corner), metres.</summary>
        public float Height(int x, int z) => RawToHeight(Raw[z * SampleCount + x]);

        /// <summary>Local tile coordinates (centre origin, MSTS x east / z north) of a sample.</summary>
        public void SampleLocal(int x, int z, out float lx, out float lz)
        {
            lx = -1024f + x * SampleSize;
            lz = 1024f - z * SampleSize;
        }

        /// <summary>Sets a sample's height; re-encodes the tile when it leaves the range. Returns the height stored.</summary>
        public float SetHeight(int x, int z, float metres)
        {
            var n = SampleCount;
            var v = Math.Round((metres - (double)Floor) / Scale);
            if (v < 0 || v > ushort.MaxValue)
            {
                Reencode(Math.Min(metres, MinHeight()), Math.Max(metres, MaxHeight()));
                v = Math.Round((metres - (double)Floor) / Scale);
            }
            Raw[z * n + x] = (ushort)Math.Max(0, Math.Min(ushort.MaxValue, v));
            YDirty = true;
            return Height(x, z);
        }

        public float MinHeight() => RawToHeight(Raw.Min());
        public float MaxHeight() => RawToHeight(Raw.Max());

        /// <summary>New floor / scale covering lo..hi (with a margin); every sample keeps its height.</summary>
        public void Reencode(float lo, float hi)
        {
            var heights = Raw.Select(RawToHeight).ToArray();
            var margin = 10f;
            var floor = (float)Math.Floor(lo - margin);
            var scale = Scale;
            if ((hi + margin - floor) / scale > ushort.MaxValue)
                scale = (hi + margin - floor) / 65000f;
            Floor = floor;
            Scale = scale;
            for (var i = 0; i < Raw.Length; i++)
                Raw[i] = (ushort)Math.Max(0, Math.Min(ushort.MaxValue, Math.Round((heights[i] - (double)floor) / scale)));
            YDirty = true;
        }

        // ---------------------------------------------------------------- flags (holes)

        public bool IsHidden(int x, int z) => Flags != null && (Flags[z * SampleCount + x] & 0x04) != 0;

        public void SetHidden(int x, int z, bool hidden)
        {
            if (Flags == null)
            {
                if (!hidden) return;
                Flags = new byte[SampleCount * SampleCount];
                if (FBufferName == null)
                {
                    // Name the flags file in the .t.
                    Samples.Children.Add(SimisBlock.Leaf((uint)TokenID.terrain_sample_fbuffer, SimisBlock.StringBytes(BaseName + "_f.raw")));
                    TDirty = true;
                }
            }
            var i = z * SampleCount + x;
            Flags[i] = (byte)(hidden ? Flags[i] | 0x04 : Flags[i] & ~0x04);
            FDirty = true;
        }

        public int HiddenCount => Flags?.Count(f => (f & 0x04) != 0) ?? 0;

        // ---------------------------------------------------------------- patches

        SimisBlock Patchset => Root?.Child((uint)TokenID.terrain_patches)?.Child((uint)TokenID.terrain_patchsets)?.Child((uint)TokenID.terrain_patchset);
        List<SimisBlock> PatchBlocks => Patchset?.Child((uint)TokenID.terrain_patchset_patches)?.Children;
        public int PatchCount => Patchset?.Child((uint)TokenID.terrain_patchset_npatches)?.Int() ?? 16;

        /// <summary>Patch px (east), pz (south) from the north-west corner.</summary>
        public TerrainPatch GetPatch(int px, int pz) => TerrainPatch.From(PatchBlocks[pz * PatchCount + px].Data);

        public void SetPatch(int px, int pz, TerrainPatch patch)
        {
            var block = PatchBlocks[pz * PatchCount + px];
            var before = block.Data.ToArray();
            patch.To(block.Data);
            if (!before.SequenceEqual(block.Data)) TDirty = true;
        }

        // ---------------------------------------------------------------- shaders

        SimisBlock ShadersBlock => Root?.Child((uint)TokenID.terrain_shaders);

        public List<TerrainShader> Shaders()
        {
            var list = new List<TerrainShader>();
            foreach (var sb in ShadersBlock?.All((uint)TokenID.terrain_shader) ?? Enumerable.Empty<SimisBlock>())
            {
                var s = new TerrainShader { Name = SimisBlock.ReadString(sb.Prefix, 0, out _) };
                foreach (var slot in sb.Child((uint)TokenID.terrain_texslots)?.Children ?? new List<SimisBlock>())
                {
                    var file = SimisBlock.ReadString(slot.Data, 0, out var o);
                    s.TexSlots.Add((file, BitConverter.ToInt32(slot.Data, o), BitConverter.ToInt32(slot.Data, o + 4)));
                }
                foreach (var uv in sb.Child((uint)TokenID.terrain_uvcalcs)?.Children ?? new List<SimisBlock>())
                    s.UvCalcs.Add((uv.Int(0), uv.Int(4), uv.Int(8), uv.Int(12)));
                list.Add(s);
            }
            return list;
        }

        /// <summary>The detail texture the tile's ground uses (microtex.ace when it names none).</summary>
        public string DetailTexture() => Shaders().Where(s => s.TexSlots.Count > 1 && !s.HasFlatDetail).Select(s => s.TexSlots[1].File).FirstOrDefault(f => !string.IsNullOrEmpty(f)) ?? "microtex.ace";

        /// <summary>Index of a shader equal to this one, adding it when the tile has none.</summary>
        public int UseShader(TerrainShader shader)
        {
            var list = Shaders();
            var i = list.FindIndex(s => s.Key == shader.Key);
            if (i >= 0) return i;
            var block = SimisBlock.Container((uint)TokenID.terrain_shader, SimisBlock.StringBytes(shader.Name));
            var slots = SimisBlock.Container((uint)TokenID.terrain_texslots, BitConverter.GetBytes((uint)shader.TexSlots.Count));
            foreach (var t in shader.TexSlots)
                slots.Children.Add(SimisBlock.Leaf((uint)TokenID.terrain_texslot, SimisBlock.StringBytes(t.File).Concat(BitConverter.GetBytes(t.A)).Concat(BitConverter.GetBytes(t.B)).ToArray()));
            var uvs = SimisBlock.Container((uint)TokenID.terrain_uvcalcs, BitConverter.GetBytes((uint)shader.UvCalcs.Count));
            foreach (var u in shader.UvCalcs)
                uvs.Children.Add(SimisBlock.Leaf((uint)TokenID.terrain_uvcalc, BitConverter.GetBytes(u.A).Concat(BitConverter.GetBytes(u.B)).Concat(BitConverter.GetBytes(u.C)).Concat(BitConverter.GetBytes(u.DRaw)).ToArray()));
            block.Children.Add(slots);
            block.Children.Add(uvs);
            var sbk = ShadersBlock;
            sbk.Children.Add(block);
            sbk.Prefix = BitConverter.GetBytes((uint)sbk.All((uint)TokenID.terrain_shader).Count());
            TDirty = true;
            return list.Count;
        }

        /// <summary>This shader on every patch, and no other in the file (a new route's ground).</summary>
        public void OnlyShader(TerrainShader shader)
        {
            ShadersBlock.Children.RemoveAll(c => c.Token == (uint)TokenID.terrain_shader);
            var index = UseShader(shader);
            for (var pz = 0; pz < PatchCount; pz++)
                for (var px = 0; px < PatchCount; px++)
                {
                    var p = GetPatch(px, pz);
                    p.ShaderIndex = index;
                    SetPatch(px, pz, p);
                }
        }

        // ---------------------------------------------------------------- water

        SimisBlock WaterBlock => Root?.Child((uint)TokenID.terrain_water_height_offset);

        /// <summary>SW, SE, NE, NW water levels (ORTS: a zero corner takes SW); null when the tile has none.</summary>
        public float[] WaterLevels()
        {
            var w = WaterBlock;
            if (w?.Data == null || w.Data.Length < 4) return null;
            var v = new float[4];
            for (var i = 0; i < 4; i++) v[i] = w.Data.Length >= 4 * (i + 1) ? w.Float(4 * i) : 0;
            return v;
        }

        public void SetWaterLevels(float sw, float se, float ne, float nw)
        {
            var w = WaterBlock;
            if (w == null)
            {
                w = SimisBlock.Leaf((uint)TokenID.terrain_water_height_offset, new byte[16]);
                // Goes after terrain_errthreshold_scale.
                var i = Root.Children.FindIndex(c => c.Token == (uint)TokenID.terrain_errthreshold_scale);
                Root.Children.Insert(i + 1, w);
            }
            if (w.Data.Length < 16) { var d = new byte[16]; Array.Copy(w.Data, d, w.Data.Length); w.Data = d; }
            w.SetFloat(sw, 0); w.SetFloat(se, 4); w.SetFloat(ne, 8); w.SetFloat(nw, 12);
            TDirty = true;
        }

        // ---------------------------------------------------------------- save

        // ---------------------------------------------------------------- material map (.pmap)

        SimisBlock MaterialsBlock => Root?.Child((uint)TokenID.TSRETerrainMaterials);
        public string PmapName => MaterialsBlock?.Child((uint)TokenID.TSRETerrainMaterialBuffer)?.String() ?? BaseName + ".pmap";
        public string PmapPath => Path.Combine(TilesFolder, PmapName.Replace('/', Path.DirectorySeparatorChar));

        /// <summary>Reads the tile's material map once (none is fine). False with a reason when the map can't be read.</summary>
        public bool LoadMaterials(out string problem)
        {
            problem = null;
            if (materialsLoaded) return true;
            pmapUids = new Dictionary<byte, uint>();
            var mb = MaterialsBlock;
            if (mb != null)
            {
                var map = mb.Child((uint)TokenID.TSRETerrainMaterialMap);
                if (map?.Data != null && map.Data.Length >= 4)
                {
                    var count = map.UInt(0);
                    for (var i = 0; i < count && 12 + i * 8 <= map.Data.Length; i++)
                        pmapUids[(byte)map.UInt(4 + i * 8)] = map.UInt(8 + i * 8);
                }
                var path = FindFile(TilesFolder, PmapName) ?? PmapPath;
                if (File.Exists(path))
                {
                    try { PmapIds = Orts.Formats.Msts.TerrainMaterialMapFile.Decode(File.ReadAllBytes(path), out PmapSide); }
                    catch (Exception e) { problem = Path.GetFileName(path) + ": " + e.Message; return false; }
                }
            }
            materialsLoaded = true;
            return true;
        }

        public int MaterialIdOf(uint uid) { foreach (var kv in pmapUids) if (kv.Value == uid) return kv.Key; return -1; }
        public uint MaterialUidOf(byte id) => pmapUids != null && pmapUids.TryGetValue(id, out var u) ? u : 0;
        public bool HasMaterialRoom() => pmapUids.Count < 255;
        public IReadOnlyDictionary<byte, uint> MaterialIds => pmapUids;

        /// <summary>Maps a material uid to the next free id 1..255 (id 0 stays the reserved imagery id).</summary>
        public int AddMaterialId(uint uid)
        {
            for (var id = 1; id <= 255; id++)
                if (!pmapUids.ContainsKey((byte)id)) { pmapUids[(byte)id] = uid; PDirty = TDirty = true; return id; }
            return -1;
        }

        public void CreateMaterialMap(int side)
        {
            if (side != 2048 && side != 4096 && side != 8192) side = 4096;
            PmapSide = side;
            PmapIds = new byte[side * side];
            PDirty = true;
        }

        static byte[] EncodePmap(byte[] ids, int side, bool fast = false)
        {
            var ms = new MemoryStream();
            ms.Write(Encoding.ASCII.GetBytes("TSREPMAP"), 0, 8);
            foreach (var v in new uint[] { 1, (uint)side, (uint)side }) ms.Write(BitConverter.GetBytes(v), 0, 4);
            using (var z = new System.IO.Compression.ZLibStream(ms, fast ? System.IO.Compression.CompressionLevel.Fastest : System.IO.Compression.CompressionLevel.Optimal, true)) z.Write(ids, 0, ids.Length);
            return ms.ToArray();
        }

        void WriteMaterialsBlock()
        {
            var root = Root;
            var mb = MaterialsBlock;
            if (mb == null) { mb = SimisBlock.Container((uint)TokenID.TSRETerrainMaterials); root.Children.Add(mb); }
            var name = PmapName;
            mb.Children.RemoveAll(c => c.Token == (uint)TokenID.TSRETerrainMaterialBuffer || c.Token == (uint)TokenID.TSRETerrainMaterialMap);
            mb.Children.Insert(0, SimisBlock.Leaf((uint)TokenID.TSRETerrainMaterialBuffer, SimisBlock.StringBytes(name)));
            var data = new List<byte>(BitConverter.GetBytes((uint)pmapUids.Count));
            foreach (var kv in pmapUids.OrderBy(k => k.Key)) { data.AddRange(BitConverter.GetBytes((uint)kv.Key)); data.AddRange(BitConverter.GetBytes(kv.Value)); }
            mb.Children.Insert(1, SimisBlock.Leaf((uint)TokenID.TSRETerrainMaterialMap, data.ToArray()));
            TDirty = true;
        }

        /// <summary>Writes the tile as it is now into another folder (ORE's live copy for the 3D view), under Open Rails'
        /// own file names. The material map is written when asked (it is large), else copied once from the route.</summary>
        public void WriteCopy(string folder, bool withMaterialMap, Action<TerrainTile> asSaved = null)
        {
            Directory.CreateDirectory(folder);
            var name = NameOf(TileX, TileZ);
            var bytes = new byte[Raw.Length * 2];
            Buffer.BlockCopy(Raw, 0, bytes, 0, bytes.Length);
            File.WriteAllBytes(Path.Combine(folder, name + "_y.raw"), bytes);
            var f = Path.Combine(folder, name + "_f.raw");
            if (Flags != null) File.WriteAllBytes(f, Flags);
            else if (File.Exists(f)) File.Delete(f);
            var hasMap = PmapIds != null && pmapUids != null && pmapUids.Count > 0;
            if (hasMap)
            {
                WriteMaterialsBlock();
                var target = Path.Combine(folder, PmapName.Replace('/', Path.DirectorySeparatorChar));
                if (withMaterialMap || !File.Exists(target))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    File.WriteAllBytes(target, EncodePmap(PmapIds, PmapSide, fast: true));
                }
            }
            else if (MaterialsBlock != null)
            {
                var source = FindFile(TilesFolder, PmapName);
                var target = Path.Combine(folder, PmapName.Replace('/', Path.DirectorySeparatorChar));
                if (source != null && !File.Exists(target)) { Directory.CreateDirectory(Path.GetDirectoryName(target)); File.Copy(source, target); }
            }
            File.WriteAllBytes(Path.Combine(folder, name + ".t"), TBytes(asSaved));
        }

        /// <summary>The .t file, with changes that stay out of this tile.</summary>
        byte[] TBytes(Action<TerrainTile> asSaved)
        {
            if (asSaved == null) return TFile.ToBytes();
            var own = TFile;
            var dirty = TDirty;
            try
            {
                TFile = new SimisFile { Header = own.Header.ToArray() };
                TFile.Blocks.AddRange(own.Blocks.Select(b => b.Clone()));
                asSaved(this);
                return TFile.ToBytes();
            }
            finally { TFile = own; TDirty = dirty; }
        }

        /// <summary>The next save writes every file of the tile again.</summary>
        public void WriteWhole()
        {
            TDirty = YDirty = FDirty = true;
            PDirty = PmapIds != null;
        }

        /// <summary>Writes the changed files (backups first). Returns the backups made.</summary>
        /// <param name="asSaved">Changes only the written .t, not this tile (merged paint).</param>
        public List<string> Save(string stamp = null, Action<TerrainTile> asSaved = null)
        {
            stamp = stamp ?? DateTime.Now.ToString("yyyyMMdd-HHmm", Inv);
            var backups = new List<string>();
            ORE.Formats.RouteAccess.Demand(Path.Combine(TilesFolder, BaseName + ".t"));
            Directory.CreateDirectory(TilesFolder);
            void Write(string path, byte[] bytes)
            {
                if (File.Exists(path)) backups.Add(ORE.TrackDb.TrackDatabaseFiles.Backup(path, stamp));
                var temp = path + ".oretmp";
                File.WriteAllBytes(temp, bytes);
                if (File.Exists(path)) File.Delete(path);
                File.Move(temp, path);
            }
            if (YDirty || IsNew)
            {
                var bytes = new byte[Raw.Length * 2];
                Buffer.BlockCopy(Raw, 0, bytes, 0, bytes.Length);
                Write(YPath, bytes);
            }
            if ((FDirty || IsNew) && Flags != null) Write(FPath, Flags);
            if (PDirty && PmapIds != null)
            {
                // Open Rails needs at least one mapped id; a map of only imagery (id 0) is written with an empty
                // material list left out, so the tile simply shows its patch textures.
                if (pmapUids.Count > 0)
                {
                    WriteMaterialsBlock();
                    Write(PmapPath, EncodePmap(PmapIds, PmapSide));
                }
            }
            if (TDirty || IsNew) Write(TPath, TBytes(asSaved));
            TDirty = YDirty = FDirty = PDirty = IsNew = false;
            return backups;
        }

        /// <summary>A deep copy (undo snapshots, tests).</summary>
        public TerrainTile Clone()
        {
            var t = new TerrainTile(TileX, TileZ) { TilesFolder = TilesFolder, BaseName = BaseName, Raw = Raw.ToArray(), Flags = Flags?.ToArray(), TDirty = TDirty, YDirty = YDirty, FDirty = FDirty, IsNew = IsNew,
                PmapIds = PmapIds?.ToArray(), PmapSide = PmapSide, PDirty = PDirty, pmapUids = pmapUids == null ? null : new Dictionary<byte, uint>(pmapUids), materialsLoaded = materialsLoaded };
            t.TFile = new SimisFile { Header = TFile.Header.ToArray() };
            t.TFile.Blocks.AddRange(TFile.Blocks.Select(b => b.Clone()));
            return t;
        }

        /// <summary>Takes the content of another copy of this tile (undo).</summary>
        public void Restore(TerrainTile from)
        {
            Raw = from.Raw.ToArray();
            Flags = from.Flags?.ToArray();
            PmapIds = from.PmapIds?.ToArray(); PmapSide = from.PmapSide; pmapUids = from.pmapUids == null ? null : new Dictionary<byte, uint>(from.pmapUids); materialsLoaded = from.materialsLoaded;
            PDirty = PmapIds != null;
            TFile = new SimisFile { Header = from.TFile.Header.ToArray() };
            TFile.Blocks.AddRange(from.TFile.Blocks.Select(b => b.Clone()));
            TDirty = YDirty = FDirty = true;
        }

        /// <summary>The content of a tile at one moment, for undo: on disk, not in memory (UndoStore).</summary>
        public sealed class Kept
        {
            readonly UndoStore.Content raw, flags, map, t;
            readonly int mapSide;
            readonly Dictionary<byte, uint> uids;
            readonly bool loaded;

            public Kept(TerrainTile tile)
            {
                raw = UndoStore.Keep(tile.Raw);
                flags = UndoStore.Keep(tile.Flags);
                map = UndoStore.Keep(tile.PmapIds);
                t = UndoStore.Keep(tile.TFile.ToBytes());
                mapSide = tile.PmapSide;
                uids = tile.pmapUids == null ? null : new Dictionary<byte, uint>(tile.pmapUids);
                loaded = tile.materialsLoaded;
            }

            /// <summary>Puts the content back into the tile; the next save writes all of it.</summary>
            public void Restore(TerrainTile tile)
            {
                // Read everything first: a file that can't be read must not leave half a tile.
                var heights = raw.Bytes(); var holes = flags?.Bytes(); var ids = map?.Bytes();
                var file = SimisFile.Parse(t.Bytes(), Containers);
                tile.Raw = new ushort[heights.Length / 2];
                Buffer.BlockCopy(heights, 0, tile.Raw, 0, heights.Length);
                tile.Flags = holes?.ToArray();
                tile.PmapIds = ids?.ToArray();
                tile.PmapSide = mapSide;
                tile.pmapUids = uids == null ? null : new Dictionary<byte, uint>(uids);
                tile.materialsLoaded = loaded;
                tile.PDirty = ids != null;
                tile.TFile = file;
                tile.TDirty = tile.YDirty = tile.FDirty = true;
            }
        }

        /// <summary>Changes the sample grid (resample): count and spacing in the .t, new height and flag buffers.</summary>
        public void ChangeGrid(int count, float size, ushort[] raw, byte[] flags)
        {
            SampleLeaf(TokenID.terrain_nsamples).SetInt(count);
            SampleLeaf(TokenID.terrain_sample_size).SetFloat(size);
            Raw = raw;
            Flags = null;
            if (flags != null)
            {
                Flags = new byte[count * count];
                if (FBufferName == null) Samples.Children.Add(SimisBlock.Leaf((uint)TokenID.terrain_sample_fbuffer, SimisBlock.StringBytes(BaseName + "_f.raw")));
                Array.Copy(flags, Flags, Flags.Length);
            }
            else if (FBufferName != null)
            {
                // Every flag cleared: a zeroed flags file keeps the name in the .t valid.
                Flags = new byte[count * count];
            }
            TDirty = YDirty = FDirty = true;
        }

        /// <summary>A new tile laid out like another (shaders, patch set, distances) with a plain patch mapping:
        /// every patch on the pattern's most used shader, uv 0.0001 / 0.0001 with a 1/16 step, error bias 1, no water,
        /// no holes, no materials. Heights are all at the floor until set.</summary>
        public static TerrainTile CreateLike(TerrainTile pattern, int tileX, int tileZ, int count, float size, string tilesFolder)
        {
            var t = new TerrainTile(tileX, tileZ);
            var file = new SimisFile { Header = pattern.TFile.Header.ToArray() };
            file.Blocks.AddRange(pattern.TFile.Blocks.Select(b => b.Clone()));
            t.InitNew(tilesFolder, file, new ushort[count * count]);
            var root = t.Root;
            root.Children.RemoveAll(c => c.Token == (uint)TokenID.terrain_water_height_offset || c.Token == (uint)TokenID.TSRETerrainMaterials);
            var samples = t.Samples;
            samples.Children.RemoveAll(c => c.Token == (uint)TokenID.terrain_sample_fbuffer || c.Token == (uint)TokenID.terrain_sample_ebuffer || c.Token == (uint)TokenID.terrain_sample_nbuffer || c.Token == (uint)TokenID.terrain_sample_asbuffer);
            t.SampleLeaf(TokenID.terrain_nsamples).SetInt(count);
            t.SampleLeaf(TokenID.terrain_sample_size).SetFloat(size);
            t.SampleLeaf(TokenID.terrain_sample_floor).SetFloat(-63f);
            t.SampleLeaf(TokenID.terrain_sample_scale).SetFloat(DefaultScale);
            var y = t.SampleLeaf(TokenID.terrain_sample_ybuffer);
            if (y != null) y.Data = SimisBlock.StringBytes(t.BaseName + "_y.raw");
            var shaderUse = new Dictionary<int, int>();
            for (var pz = 0; pz < pattern.PatchCount; pz++)
                for (var px = 0; px < pattern.PatchCount; px++)
                {
                    var si = pattern.GetPatch(px, pz).ShaderIndex;
                    shaderUse[si] = shaderUse.TryGetValue(si, out var c) ? c + 1 : 1;
                }
            var shader = shaderUse.OrderByDescending(kv => kv.Value).First().Key;
            var m = count / t.PatchCount;
            for (var pz = 0; pz < t.PatchCount; pz++)
                for (var px = 0; px < t.PatchCount; px++)
                {
                    var p = t.GetPatch(px, pz);
                    p.Flags = 0;
                    p.ShaderIndex = shader;
                    p.U0 = 0.0001f; p.V0 = 0.0001f;
                    p.DUX = 1f / m; p.DUZ = 0; p.DVX = 0; p.DVZ = 1f / m;
                    p.ErrorBias = 1f;
                    t.SetPatch(px, pz, p);
                }
            t.TDirty = t.YDirty = true;
            return t;
        }

        internal void InitNew(string tilesFolder, SimisFile tfile, ushort[] raw)
        {
            TilesFolder = tilesFolder;
            BaseName = NameOf(TileX, TileZ);
            TFile = tfile;
            Raw = raw;
            IsNew = true;
        }
    }
}
