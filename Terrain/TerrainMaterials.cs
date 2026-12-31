// ORE - Other Route Editor
// File: Terrain/TerrainMaterials.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-21 16:39 UTC  Created (P5 terrain, build step 10: material painting, built last as decided). The procedural
//                         terrain materials Open Rails unstable reads (Viewer3D/ProceduralTerrain.cs):
//                         route\terrainmaterials.dat (one block: Version 1, NextUiD, Material ( UiD Name
//                         Texture DetailTexture DetailScale ), textures from route\TERRTEX) and per tile a .pmap
//                         (8-byte signature, version 1, side x side, zlib bytes, one material id per texel, row 0 north, x
//                         east, side 2048 / 4096 / 8192, default 4096) named in the .t by its materials block (buffer
//                         name + id -> UiD map). Id 0 is never mapped: it is ORE's reserved "imagery" id (P8 decision), so
//                         those texels show the patch texture (map imagery or classic TERRTEX) under the painting.
//                         MaterialLibrary loads / adds / saves the materials file (backup first); MaterialPaint paints a
//                         round brush of one material (or id 0 = restore imagery) into a tile's map, across tile edges.
//   2026-12-22 17:49 UTC  Brush types (user): Solid paints every texel; Airbrush paints a texel with a chance that is the
//                         intensity times a soft falloff to the edge, so passes build up. A material map holds one
//                         material per texel (no blending), so the soft edge is a fine spray of texels.
//   2026-12-22 20:47 UTC  PaintResult.Regions: the painted rectangles for the live 3D view.
//   2026-12-23 11:31 UTC  T1: asks RouteAccess first (read-only route).
//   2026-12-23 17:05 UTC  ForTexture: the material of a texture chosen with Browse.
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-29 03:36 UTC  Paint takes a heading for a square brush: straight edges at that heading, and Solid fills the way since the last dab, so a
//                         fast drag has no gaps and its edge stays straight.
//   2026-12-31 14:31 UTC  Turned: the material of a turned copy of a texture.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace ORE.Terrain
{
    public sealed class TerrainMaterial
    {
        public uint Uid;
        public string Name;
        public string Texture;
        public string DetailTexture = "microtex.ace";
        public float DetailScale = 32f;
    }

    /// <summary>route\terrainmaterials.dat.</summary>
    public sealed class MaterialLibrary
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public string Path { get; private set; }
        public readonly List<TerrainMaterial> Materials = new List<TerrainMaterial>();
        public ulong NextUid = 1;
        public bool Dirty;

        public static MaterialLibrary Load(string routePath)
        {
            var lib = new MaterialLibrary { Path = TerrainTile.FindFile(routePath, "terrainmaterials.dat") ?? System.IO.Path.Combine(routePath, "terrainmaterials.dat") };
            if (!File.Exists(lib.Path)) return lib;
            var file = new Orts.Formats.Msts.TerrainMaterialFile(lib.Path);
            foreach (var m in file.Materials.Values.OrderBy(m => m.Uid))
                lib.Materials.Add(new TerrainMaterial { Uid = m.Uid, Name = m.Name, Texture = m.Texture, DetailTexture = m.DetailTexture, DetailScale = m.DetailScale });
            lib.NextUid = file.NextUid;
            return lib;
        }

        public TerrainMaterial Find(uint uid) => Materials.FirstOrDefault(m => m.Uid == uid);
        public TerrainMaterial FindByName(string name) => Materials.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));

        /// <summary>The first material that shows this TERRTEX texture; made when there is none, under a name not yet used.</summary>
        public TerrainMaterial ForTexture(string texture, out bool added)
        {
            texture = texture.Replace('\\', '/');
            var has = Materials.FirstOrDefault(m => string.Equals(m.Texture?.Replace('\\', '/'), texture, StringComparison.OrdinalIgnoreCase));
            added = has == null;
            if (has != null) return has;
            var plain = System.IO.Path.GetFileNameWithoutExtension(texture);
            var name = plain;
            for (var i = 2; FindByName(name) != null; i++) name = plain + " " + i;
            return Add(name, texture);
        }

        /// <summary>The material of a turned copy of a material's texture (MaterialTurn): the one there is, or a new one with the same close-up detail.</summary>
        public TerrainMaterial Turned(TerrainMaterial of, string texture, out bool added)
        {
            var stem = System.IO.Path.GetFileNameWithoutExtension(texture);
            var has = Materials.FirstOrDefault(m => string.Equals(System.IO.Path.ChangeExtension(m.Texture, null), stem, StringComparison.OrdinalIgnoreCase)
                && string.Equals(m.DetailTexture, of.DetailTexture, StringComparison.OrdinalIgnoreCase) && Math.Abs(m.DetailScale - of.DetailScale) < 0.01f);
            added = has == null;
            if (has != null) return has;
            var name = stem;
            for (var i = 2; FindByName(name) != null; i++) name = stem + " " + i;
            return Add(name, texture, of.DetailTexture, of.DetailScale);
        }

        /// <summary>Adds a material (texture relative to TERRTEX, forward slashes only, as Open Rails requires).</summary>
        public TerrainMaterial Add(string name, string texture, string detailTexture = "microtex.ace", float detailScale = 32f)
        {
            texture = texture.Replace('\\', '/');
            detailTexture = (detailTexture ?? "microtex.ace").Replace('\\', '/');
            if (!Orts.Formats.Msts.TerrainMaterialFile.IsSafeRelativePath(texture) || !Orts.Formats.Msts.TerrainMaterialFile.IsSafeRelativePath(detailTexture))
                throw new ArgumentException("Material textures must be file names inside TERRTEX (no drive, no '..').");
            var m = new TerrainMaterial { Uid = (uint)NextUid, Name = name, Texture = texture, DetailTexture = detailTexture, DetailScale = detailScale };
            NextUid++;
            Materials.Add(m);
            Dirty = true;
            return m;
        }

        public string Text()
        {
            var sb = new StringBuilder();
            sb.Append("SIMISA@@@@@@@@@@JINX0t1t______\r\n\r\n");
            sb.Append("TSRE_Terrain_Materials (\r\n");
            sb.Append("\tVersion ( 1 )\r\n");
            sb.Append("\tNextUiD ( ").Append(NextUid.ToString(Inv)).Append(" )\r\n");
            foreach (var m in Materials)
            {
                sb.Append("\tMaterial (\r\n");
                sb.Append("\t\tUiD ( ").Append(m.Uid.ToString(Inv)).Append(" )\r\n");
                sb.Append("\t\tName ( \"").Append(m.Name.Replace("\"", "'")).Append("\" )\r\n");
                sb.Append("\t\tTexture ( \"").Append(m.Texture).Append("\" )\r\n");
                sb.Append("\t\tDetailTexture ( \"").Append(m.DetailTexture).Append("\" )\r\n");
                sb.Append("\t\tDetailScale ( ").Append(m.DetailScale.ToString("0.###", Inv)).Append(" )\r\n");
                sb.Append("\t)\r\n");
            }
            sb.Append(")\r\n");
            return sb.ToString();
        }

        public List<string> Save(string stamp)
        {
            var backups = new List<string>();
            if (!Dirty) return backups;
            ORE.Formats.RouteAccess.Demand(Path);
            if (File.Exists(Path)) backups.Add(ORE.TrackDb.TrackDatabaseFiles.Backup(Path, stamp));
            File.WriteAllBytes(Path, new byte[] { 0xFF, 0xFE }.Concat(Encoding.Unicode.GetBytes(Text())).ToArray());
            Dirty = false;
            return backups;
        }
    }

    public sealed class PaintResult
    {
        public int Texels;
        public HashSet<(int, int)> Tiles = new HashSet<(int, int)>();
        public List<string> Problems = new List<string>();
        /// <summary>What was painted on each tile, for the live 3D view.</summary>
        public List<Orts.Viewer3D.TerrainPaintRegion> Regions = new List<Orts.Viewer3D.TerrainPaintRegion>();
    }

    /// <summary>Material brush types. Solid: every texel in the radius. Airbrush: soft edge, builds up with each pass.</summary>
    public enum PaintBrushType { Solid, Airbrush }

    /// <summary>Outline of the material brush. Square: its sides lie along and across the view, so its strokes have straight edges.</summary>
    public enum PaintBrushShape { Round, Square }

    public static class MaterialPaint
    {
        /// <summary>Chance (0..1) that a texel this far from the centre (or centre line) takes the paint in one pass.</summary>
        public static double Coverage(PaintBrushType type, double distance, double radius, double intensity)
        {
            if (distance > radius) return 0;
            if (type == PaintBrushType.Solid) return 1;
            var t = radius <= 0 ? 0 : distance / radius;
            return Math.Max(0, Math.Min(1, intensity)) * 0.5 * (1 + Math.Cos(Math.PI * t));
        }

        /// <summary>Loads the tile's material map (made when there is none) and finds the id of the material on it.
        /// False when this tile can't be painted (problem says why) or has nothing to restore.</summary>
        internal static bool Prepare(MstsTerrainStore.Snapshot undo, TerrainTile tile, uint uid, int newSide, out byte id, out string problem)
        {
            id = 0;
            if (!tile.LoadMaterials(out problem)) { problem = tile.BaseName + ": " + problem; return false; }
            problem = null;
            if (uid == 0 && tile.PmapIds == null) return false;     // nothing painted here: imagery already shows
            var known = uid == 0 ? 0 : tile.MaterialIdOf(uid);
            if (known < 0 && !tile.HasMaterialRoom()) { problem = tile.BaseName + ": 255 materials already used on this tile."; return false; }
            undo.Keep(tile);
            if (known < 0) known = tile.AddMaterialId(uid);
            id = (byte)known;
            if (tile.PmapIds == null) tile.CreateMaterialMap(newSide);
            return true;
        }

        /// <summary>Is a place inside a square with half side r that is moved in a straight line? All in the square's own directions:
        /// (u, v) = the place seen from where the square starts, (du, dv) = the way it moves.</summary>
        internal static bool InSweep(double u, double v, double du, double dv, double r)
        {
            double t0 = 0, t1 = 1;
            bool Clip(double at, double way)
            {
                if (Math.Abs(way) < 1e-9) return Math.Abs(at) <= r;
                double a = (at - r) / way, b = (at + r) / way;
                t0 = Math.Max(t0, Math.Min(a, b)); t1 = Math.Min(t1, Math.Max(a, b));
                return t0 <= t1;
            }
            return Clip(u, du) && Clip(v, dv);
        }

        /// <summary>Paints one material at a world point; uid 0 = restore imagery (patch texture). Round, or with squareHeading (degrees) a square
        /// with half side radius turned to that heading; a solid square also covers the way from the place "from" (the last dab).
        /// Tiles without a map get one (side from Settings > Terrain, default 4096). Locked samples are not painted.</summary>
        public static PaintResult Paint(MstsTerrainStore store, MstsTerrainStore.Snapshot undo, double cx, double cz, float radius, uint uid, int newSide = 4096, TrackCorridor locked = null,
            PaintBrushType type = PaintBrushType.Solid, double intensity = 1, Random random = null, double? squareHeading = null, (double X, double Z)? from = null)
        {
            var result = new PaintResult();
            random = random ?? new Random();
            var turn = (squareHeading ?? 0) * Math.PI / 180;
            double sin = Math.Sin(turn), cos = Math.Cos(turn);
            var reach = squareHeading == null ? radius : radius * (Math.Abs(sin) + Math.Abs(cos));
            var start = squareHeading != null && type == PaintBrushType.Solid && from != null ? from.Value : (X: cx, Z: cz);
            double west = Math.Min(cx, start.X) - reach, east = Math.Max(cx, start.X) + reach, south = Math.Min(cz, start.Z) - reach, north = Math.Max(cz, start.Z) + reach;
            double du = (cx - start.X) * cos - (cz - start.Z) * sin, dv = (cx - start.X) * sin + (cz - start.Z) * cos;
            for (var tz = MstsTerrainStore.TileOf(south); tz <= MstsTerrainStore.TileOf(north); tz++)
                for (var tx = MstsTerrainStore.TileOf(west); tx <= MstsTerrainStore.TileOf(east); tx++)
                {
                    var tile = store.Tile(tx, tz);
                    if (tile == null) continue;
                    if (!Prepare(undo, tile, uid, newSide, out var id, out var problem))
                    {
                        if (problem != null) result.Problems.Add(problem);
                        continue;
                    }
                    var side = tile.PmapSide;
                    var texel = TerrainTile.TileSize / side;
                    var baseX = MstsTerrainStore.WorldX(tx, -1024f);
                    var baseZ = MstsTerrainStore.WorldZ(tz, 1024f);
                    var x0 = Math.Max(0, (int)Math.Floor((west - baseX) / texel));
                    var x1 = Math.Min(side - 1, (int)Math.Ceiling((east - baseX) / texel));
                    var z0 = Math.Max(0, (int)Math.Floor((baseZ - north) / texel));
                    var z1 = Math.Min(side - 1, (int)Math.Ceiling((baseZ - south) / texel));
                    var r2 = (double)radius * radius;
                    var count = 0;
                    for (var z = z0; z <= z1; z++)
                    {
                        var wz = baseZ - (z + 0.5) * texel;
                        for (var x = x0; x <= x1; x++)
                        {
                            var wx = baseX + (x + 0.5) * texel;
                            double distance;
                            if (squareHeading == null)
                            {
                                var d2 = (wx - cx) * (wx - cx) + (wz - cz) * (wz - cz);
                                if (d2 > r2) continue;
                                distance = Math.Sqrt(d2);
                            }
                            else
                            {
                                double ex = wx - start.X, ez = wz - start.Z, u = ex * cos - ez * sin, v = ex * sin + ez * cos;
                                if (!InSweep(u, v, du, dv, radius)) continue;
                                distance = Math.Max(Math.Abs(u), Math.Abs(v));
                            }
                            if (type == PaintBrushType.Airbrush && random.NextDouble() >= Coverage(type, distance, radius, intensity)) continue;
                            if (locked != null && locked.Contains(wx, wz, locked.MaxReach)) continue;
                            var i = z * side + x;
                            if (tile.PmapIds[i] == id) continue;
                            tile.PmapIds[i] = id;
                            count++;
                        }
                    }
                    if (count > 0) { tile.PDirty = true; result.Texels += count; result.Tiles.Add((tx, tz));
                        result.Regions.Add(new Orts.Viewer3D.TerrainPaintRegion { TileX = tx, TileZ = tz, Side = side, Texels = new Microsoft.Xna.Framework.Rectangle(x0, z0, x1 - x0 + 1, z1 - z0 + 1), Id = id, Uid = uid }); }
                }
            return result;
        }

        /// <summary>Material uid at a world point (0 = imagery / patch texture).</summary>
        public static uint MaterialAt(MstsTerrainStore store, double wx, double wz)
        {
            var tx = MstsTerrainStore.TileOf(wx); var tz = MstsTerrainStore.TileOf(wz);
            var tile = store.Tile(tx, tz);
            if (tile == null || !tile.LoadMaterials(out _) || tile.PmapIds == null) return 0;
            var texel = TerrainTile.TileSize / tile.PmapSide;
            var x = Math.Max(0, Math.Min(tile.PmapSide - 1, (int)((MstsTerrainStore.LocalOf(wx, tx) + 1024f) / texel)));
            var z = Math.Max(0, Math.Min(tile.PmapSide - 1, (int)((1024f - MstsTerrainStore.LocalOf(wz, tz)) / texel)));
            var id = tile.PmapIds[z * tile.PmapSide + x];
            return id == 0 ? 0 : tile.MaterialUidOf(id);
        }
    }
}
