// ORE - Other Route Editor
// File: Terrain/TerrainCover.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-26 20:49 UTC  Created (user: colors in the plan view). What the ground of every tile of a route looks like: map pictures with heights,
//                         map pictures on flat ground, or plain terrain. Files are read once, in the background, without the
//                         height and flag buffers; tiles that are being edited are taken from memory.
//   2026-12-27 04:36 UTC  TakeLoaded: tiles taken out of the route lose their color.
//   2026-12-27 17:52 UTC  User: the year of a tile's map texture in the plan view. PicturesOf: the dates of the texture files a tile shows.
//   2026-12-30 05:39 UTC  Fixed: after the undo of a removal, tiles that were not in memory had no color in the plan view until the route was opened again.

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
        readonly ConcurrentDictionary<(int, int), (DateTime First, DateTime Last)> dates = new ConcurrentDictionary<(int, int), (DateTime, DateTime)>();
        readonly string texturesFolder;
        volatile int version;
        volatile bool stop;

        /// <summary>Goes up when a tile was added or changed.</summary>
        public int Version => version;

        public TerrainCover(string routePath)
        {
            tilesFolder = TerrainTile.FindTilesFolder(routePath);
            texturesFolder = Directory.Exists(routePath) ? Directory.GetDirectories(routePath).FirstOrDefault(d => string.Equals(Path.GetFileName(d), "TERRTEX", StringComparison.OrdinalIgnoreCase)) : null;
        }

        /// <summary>The oldest and newest file date (local time) of the map pictures a tile shows; null without any.</summary>
        public (DateTime First, DateTime Last)? PicturesOf(int tileX, int tileZ) => dates.TryGetValue((tileX, tileZ), out var d) ? d : ((DateTime, DateTime)?)null;

        public bool AnyPictures => !dates.IsEmpty;

        /// <summary>Null = no terrain there (or not read yet).</summary>
        public GroundCover? Of(int tileX, int tileZ) => tiles.TryGetValue((tileX, tileZ), out var cover) ? cover : (GroundCover?)null;

        public bool Any => !tiles.IsEmpty;

        public void Stop() => stop = true;

        void Set(int tileX, int tileZ, GroundCover cover, (DateTime, DateTime)? pictures)
        {
            var key = (tileX, tileZ);
            var same = tiles.TryGetValue(key, out var was) && was == cover;
            tiles[key] = cover;
            if (pictures == null) same &= !dates.TryRemove(key, out _);
            else
            {
                same &= dates.TryGetValue(key, out var before) && before.Equals(pictures.Value);
                dates[key] = pictures.Value;
            }
            if (!same) version++;
        }

        static (DateTime, DateTime)? Span(IEnumerable<DateTime> found)
        {
            var list = found.ToList();
            return list.Count == 0 ? ((DateTime, DateTime)?)null : (list.Min(), list.Max());
        }

        static string BaseName(string texture) => Path.GetFileNameWithoutExtension(texture.Replace('\\', '/'));

        /// <summary>The date of the file a texture name stands for: Open Rails takes the .dds when there is one.</summary>
        DateTime? DateOf(string texture)
        {
            if (texturesFolder == null) return null;
            foreach (var file in new[] { BaseName(texture) + ".dds", Path.GetFileName(texture.Replace('\\', '/')) })
            {
                var info = new FileInfo(Path.Combine(texturesFolder, file));
                if (info.Exists) return info.LastWriteTime;
            }
            return null;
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
            // Only the folder's list is read, no texture is opened.
            var textures = new Dictionary<string, (bool Dds, DateTime Date)>(StringComparer.OrdinalIgnoreCase);
            if (texturesFolder != null)
                foreach (var file in new DirectoryInfo(texturesFolder).EnumerateFiles())
                {
                    var dds = string.Equals(file.Extension, ".dds", StringComparison.OrdinalIgnoreCase);
                    if (!dds && !string.Equals(file.Extension, ".ace", StringComparison.OrdinalIgnoreCase) && !string.Equals(file.Extension, ".png", StringComparison.OrdinalIgnoreCase)) continue;
                    var texture = Path.GetFileNameWithoutExtension(file.Name);
                    if (dds || !textures.TryGetValue(texture, out var there) || !there.Dds) textures[texture] = (dds, file.LastWriteTime);
                }
            // The small tiles last: they win where a 4096 m tile lies under them.
            foreach (var file in found.OrderBy(f => f.Name.StartsWith("-", StringComparison.Ordinal) ? 1 : 0))
            {
                if (stop) return;
                if (!TerrainTile.TryParseName(file.Name, out var tileX, out var tileZ, out var level)) continue;
                var name = Path.GetFileNameWithoutExtension(file.Name);
                var cover = GroundCover.Unknown;
                (DateTime, DateTime)? pictures = null;
                try
                {
                    if (!offline(file))
                    {
                        var tile = new TerrainTile(tileX, tileZ) { TFile = SimisFile.Read(file.FullName, TerrainTile.Containers) };
                        var maps = MapsOf(tile, name);
                        pictures = Span(maps.Where(m => textures.ContainsKey(BaseName(m))).Select(m => textures[BaseName(m)].Date));
                        cover = maps.Count == 0 ? GroundCover.Plain
                            : !heights.TryGetValue(name, out var raw) || offline(raw) || HasHeights(raw.FullName) ? GroundCover.Map : GroundCover.MapFlat;
                    }
                }
                catch (Exception) { }   // a broken tile: Unknown
                for (var x = tileX; x < tileX + level; x++)
                    for (var z = tileZ; z < tileZ + level; z++)
                    {
                        onDisk[(x, z)] = 1;
                        Set(x, z, cover, pictures);
                    }
            }
        }

        /// <summary>What removed tiles showed, for their undo. Used by TakeLoaded alone.</summary>
        readonly Dictionary<(int, int), (GroundCover Cover, (DateTime, DateTime)? Pictures)> taken = new Dictionary<(int, int), (GroundCover, (DateTime, DateTime)?)>();

        /// <summary>Tiles being edited: what is in memory counts. gate is held while one tile is looked at.</summary>
        public void TakeLoaded(IEnumerable<TerrainTile> loaded, object gate)
        {
            var seen = new HashSet<(int, int)>();
            foreach (var tile in loaded)
            {
                GroundCover cover;
                List<string> maps;
                lock (gate)
                    cover = (maps = MapsOf(tile, TerrainTile.NameOf(tile.TileX, tile.TileZ))).Count == 0 ? GroundCover.Plain : tile.Raw.Any(h => h != tile.Raw[0]) ? GroundCover.Map : GroundCover.MapFlat;
                seen.Add((tile.TileX, tile.TileZ));
                if (!tile.IsNew) onDisk[(tile.TileX, tile.TileZ)] = 1;
                Set(tile.TileX, tile.TileZ, cover, Span(maps.Select(DateOf).Where(d => d != null).Select(d => d.Value)));
            }
            var removed = new HashSet<(int, int)>(TileFileList.RemovedTiles);
            foreach (var gone in removed)
                if (!seen.Contains(gone) && tiles.TryRemove(gone, out var was)) { taken[gone] = (was, dates.TryRemove(gone, out var date) ? date : ((DateTime, DateTime)?)null); version++; }
            // Undo brought them back. One that is not in memory has the ground it had before.
            foreach (var back in taken.Keys.Where(k => !removed.Contains(k)).ToList())
            {
                if (!seen.Contains(back)) Set(back.Item1, back.Item2, taken[back].Cover, taken[back].Pictures);
                taken.Remove(back);
            }
            // A new tile that was taken back again.
            foreach (var key in tiles.Keys.Where(k => !seen.Contains(k) && !onDisk.ContainsKey(k)).ToList())
                if (tiles.TryRemove(key, out _)) { dates.TryRemove(key, out _); version++; }
        }

        /// <summary>The pictures made for this tile that its patches show.</summary>
        public static List<string> MapsOf(TerrainTile tile, string tileName)
        {
            var shaders = tile.Shaders();
            var pictures = new HashSet<int>(Enumerable.Range(0, shaders.Count).Where(i => IsPicture(shaders[i].MainTexture, tileName)));
            if (pictures.Count == 0) return new List<string>();
            var n = tile.PatchCount;
            var used = new HashSet<int>();
            for (var z = 0; z < n; z++)
                for (var x = 0; x < n; x++)
                    if (tile.GetPatch(x, z).ShaderIndex is var i && pictures.Contains(i)) used.Add(i);
            return used.Select(i => shaders[i].MainTexture).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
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
