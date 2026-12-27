// ORE - Other Route Editor
// File: Terrain/TerrainCover.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-26 20:49 UTC  Created (user: colors in the plan view). What the ground of every tile of a route looks like: map pictures with heights,
//                         map pictures on flat ground, or plain terrain. Files are read once, in the background, without the
//                         height and flag buffers; tiles that are being edited are taken from memory.
//   2026-12-27 04:36 UTC  TakeLoaded: tiles taken out of the route lose their color.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ORE.Terrain
{
    public enum GroundCover
    {
        /// <summary>There is terrain, but its file is only in the cloud or can't be read.</summary>
        Unknown,
        /// <summary>Terrain without map pictures.</summary>
        Plain,
        /// <summary>Map pictures on ground that is flat all over.</summary>
        MapFlat,
        /// <summary>Map pictures and heights.</summary>
        Map,
    }

    public sealed class TerrainCover
    {
        readonly string tilesFolder;
        readonly ConcurrentDictionary<(int, int), GroundCover> tiles = new ConcurrentDictionary<(int, int), GroundCover>();
        readonly ConcurrentDictionary<(int, int), byte> onDisk = new ConcurrentDictionary<(int, int), byte>();
        volatile int version;
        volatile bool stop;

        /// <summary>Goes up when a tile was added or changed.</summary>
        public int Version => version;

        public TerrainCover(string routePath) { tilesFolder = TerrainTile.FindTilesFolder(routePath); }

        /// <summary>Null = no terrain there (or not read yet).</summary>
        public GroundCover? Of(int tileX, int tileZ) => tiles.TryGetValue((tileX, tileZ), out var cover) ? cover : (GroundCover?)null;

        public bool Any => !tiles.IsEmpty;

        public void Stop() => stop = true;

        void Set(int tileX, int tileZ, GroundCover cover)
        {
            if (tiles.TryGetValue((tileX, tileZ), out var was) && was == cover) return;
            tiles[(tileX, tileZ)] = cover;
            version++;
        }

        /// <summary>Reads every tile of the route. offline tells which files would have to be downloaded first; those are not opened.</summary>
        public void ReadAll(Func<FileInfo, bool> offline)
        {
            if (!Directory.Exists(tilesFolder)) return;
            var heights = new Dictionary<string, FileInfo>(StringComparer.OrdinalIgnoreCase);
            var found = new List<FileInfo>();
            foreach (var file in new DirectoryInfo(tilesFolder).EnumerateFiles())
            {
                if (string.Equals(file.Extension, ".t", StringComparison.OrdinalIgnoreCase)) found.Add(file);
                else if (file.Name.EndsWith("_y.raw", StringComparison.OrdinalIgnoreCase)) heights[file.Name.Substring(0, file.Name.Length - 6)] = file;
            }
            // The small tiles last: they win where a 4096 m tile lies under them.
            foreach (var file in found.OrderBy(f => f.Name.StartsWith("-", StringComparison.Ordinal) ? 1 : 0))
            {
                if (stop) return;
                if (!TerrainTile.TryParseName(file.Name, out var tileX, out var tileZ, out var level)) continue;
                var name = Path.GetFileNameWithoutExtension(file.Name);
                var cover = GroundCover.Unknown;
                try
                {
                    if (!offline(file))
                    {
                        var tile = new TerrainTile(tileX, tileZ) { TFile = SimisFile.Read(file.FullName, TerrainTile.Containers) };
                        cover = !HasMap(tile, name) ? GroundCover.Plain
                            : !heights.TryGetValue(name, out var raw) || offline(raw) || HasHeights(raw.FullName) ? GroundCover.Map : GroundCover.MapFlat;
                    }
                }
                catch (Exception) { }   // a broken tile: Unknown
                for (var x = tileX; x < tileX + level; x++)
                    for (var z = tileZ; z < tileZ + level; z++)
                    {
                        onDisk[(x, z)] = 1;
                        Set(x, z, cover);
                    }
            }
        }

        /// <summary>Tiles being edited: what is in memory counts. gate is held while one tile is looked at.</summary>
        public void TakeLoaded(IEnumerable<TerrainTile> loaded, object gate)
        {
            var seen = new HashSet<(int, int)>();
            foreach (var tile in loaded)
            {
                GroundCover cover;
                lock (gate)
                    cover = !HasMap(tile, TerrainTile.NameOf(tile.TileX, tile.TileZ)) ? GroundCover.Plain : tile.Raw.Any(h => h != tile.Raw[0]) ? GroundCover.Map : GroundCover.MapFlat;
                seen.Add((tile.TileX, tile.TileZ));
                if (!tile.IsNew) onDisk[(tile.TileX, tile.TileZ)] = 1;
                Set(tile.TileX, tile.TileZ, cover);
            }
            foreach (var gone in TileFileList.RemovedTiles)
                if (!seen.Contains(gone) && tiles.TryRemove(gone, out _)) version++;
            // A new tile that was taken back again.
            foreach (var key in tiles.Keys.Where(k => !seen.Contains(k) && !onDisk.ContainsKey(k)).ToList())
                if (tiles.TryRemove(key, out _)) version++;
        }

        /// <summary>One of the patches shows a picture made for this tile.</summary>
        public static bool HasMap(TerrainTile tile, string tileName)
        {
            var shaders = tile.Shaders();
            var pictures = new HashSet<int>(Enumerable.Range(0, shaders.Count).Where(i => IsPicture(shaders[i].MainTexture, tileName)));
            if (pictures.Count == 0) return false;
            var n = tile.PatchCount;
            for (var z = 0; z < n; z++)
                for (var x = 0; x < n; x++)
                    if (pictures.Contains(tile.GetPatch(x, z).ShaderIndex)) return true;
            return false;
        }

        /// <summary>Map pictures carry the name of their tile (&lt;tile&gt;_map_naip.ace, &lt;tile&gt;_00.ace); patches that ORE merged paint into do too.</summary>
        public static bool IsPicture(string texture, string tileName)
        {
            if (string.IsNullOrEmpty(texture)) return false;
            var name = Path.GetFileNameWithoutExtension(texture.Replace('\\', '/'));
            return name.StartsWith(tileName, StringComparison.OrdinalIgnoreCase)
                && !name.StartsWith(tileName + TerrainPaintMerge.Mark, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>False when every height in the file is the same. Stops at the first other one.</summary>
        static bool HasHeights(string file)
        {
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536))
            {
                int a = stream.ReadByte(), b = stream.ReadByte();
                for (int c = stream.ReadByte(), d = stream.ReadByte(); d >= 0; c = stream.ReadByte(), d = stream.ReadByte())
                    if (c != a || d != b) return true;
                return false;
            }
        }
    }
}
