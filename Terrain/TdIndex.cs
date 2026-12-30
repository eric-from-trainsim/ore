// ORE - Other Route Editor
// File: Terrain/TdIndex.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-21 16:28 UTC  Created (P5 terrain, build step 8; user: TD\td_idx.dat kept up to date as the route grid grows).
//                         The MSTS terrain quadtree: td_idx.dat (UTF-16 text listing TdFile ( x z )
//                         blocks of 512 x 512 tiles, x = floor(tileX / 512), z = floor(tileZ / 512)) and one binary .td per
//                         block holding the tree (a byte per node: high nibble = children present, low nibble = populated
//                         tiles, children in the order (0,1) (1,1) (1,0) (0,0)). AddTile marks a tile populated; Save writes
//                         the changed .td files and td_idx.dat (when a block was added), backups first. Open Rails does not
//                         read these files; MSTS does. lo_td_idx.dat (distant terrain) is left alone.
//   2026-12-23 11:31 UTC  T1: asks RouteAccess first (read-only route).
//   2026-12-23 18:42 UTC  User: with Settings > Use quad tree ticked the TD folder is made and rebuilt as needed, other programs may
//                         require it: Keep / Sync put it in step with the .t files (2 and 4 km tiles). Compressed files are read,
//                         a damaged .td is filled again.
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-30 04:51 UTC  Tiles(): what the tree lists, for Tile cleanup.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ORE.Terrain
{
    public sealed class TdIndex
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        sealed class Node
        {
            public readonly int Level, X, Z;
            public readonly Node[,] Child = new Node[2, 2];
            public readonly bool[,] Populated = new bool[2, 2];
            public Node(int level, int x, int z) { Level = level; X = x; Z = z; }

            /// <summary>level 1 = a 2 km tile, 2 = a 4 km tile.</summary>
            public void Add(int tileX, int tileZ, int level = 1)
            {
                var px = tileX >= X + Level ? 1 : 0;
                var pz = tileZ >= Z + Level ? 1 : 0;
                if (Level == level) { Populated[px, pz] = true; return; }
                if (Child[px, pz] == null) Child[px, pz] = new Node(Level / 2, X + px * Level, Z + pz * Level);
                Child[px, pz].Add(tileX, tileZ, level);
            }

            /// <summary>The 2 km and 4 km tiles marked in the tree.</summary>
            public IEnumerable<(int X, int Z, int Level)> Tiles()
            {
                foreach (var (x, z, _) in Order)
                {
                    if (Populated[x, z] && Level <= 2) yield return (X + x * Level, Z + z * Level, Level);
                    if (Child[x, z] != null)
                        foreach (var t in Child[x, z].Tiles()) yield return t;
                }
            }

            /// <summary>Take a tile out, with the branches left empty.</summary>
            public void Remove(int tileX, int tileZ, int level)
            {
                var px = tileX >= X + Level ? 1 : 0;
                var pz = tileZ >= Z + Level ? 1 : 0;
                if (Level == level) { Populated[px, pz] = false; return; }
                var child = Child[px, pz];
                if (child == null) return;
                child.Remove(tileX, tileZ, level);
                if (child.Empty) Child[px, pz] = null;
            }

            bool Empty => !Child.Cast<Node>().Any(c => c != null) && !Populated.Cast<bool>().Any(p => p);

            public bool Has(int tileX, int tileZ)
            {
                var px = tileX >= X + Level ? 1 : 0;
                var pz = tileZ >= Z + Level ? 1 : 0;
                if (Level == 1) return Populated[px, pz];
                return Child[px, pz]?.Has(tileX, tileZ) ?? false;
            }

            static readonly (int X, int Z, int Bit)[] Order = { (0, 1, 8), (1, 1, 4), (1, 0, 2), (0, 0, 1) };

            public void Save(List<byte> data)
            {
                int divided = 0, populated = 0;
                foreach (var (x, z, bit) in Order)
                {
                    if (Child[x, z] != null) divided |= bit;
                    if (Populated[x, z]) populated |= bit;
                }
                data.Add((byte)((divided << 4) | populated));
                foreach (var (x, z, _) in Order)
                    Child[x, z]?.Save(data);
            }

            public void Load(byte[] data, ref int pos)
            {
                var b = data[pos++];
                int divided = b >> 4, populated = b & 15;
                foreach (var (x, z, bit) in Order)
                {
                    if ((divided & bit) != 0) Child[x, z] = new Node(Level / 2, X + x * Level, Z + z * Level);
                    if ((populated & bit) != 0) Populated[x, z] = true;
                }
                foreach (var (x, z, _) in Order)
                    Child[x, z]?.Load(data, ref pos);
            }
        }

        sealed class Block
        {
            public int BX, BZ;
            public Node Root;
            public bool Modified;
            public string Path;
        }

        readonly Dictionary<(int, int), Block> Blocks = new Dictionary<(int, int), Block>();
        public string Folder { get; private set; }
        public string IndexPath { get; private set; }
        public long DescSize = 67108864;
        public int Depth = 6;
        bool IndexDirty;
        public bool Dirty => IndexDirty || Blocks.Values.Any(b => b.Modified);

        static string NameXY(int e) => (e < 0 ? "-" : "+") + Math.Abs(e).ToString("00000", Inv);
        public static string TdName(int bx, int bz) => NameXY(bx) + NameXY(bz) + ".td";

        public static TdIndex Load(string routePath)
        {
            var folder = Directory.Exists(routePath) ? Directory.GetDirectories(routePath).FirstOrDefault(d => string.Equals(System.IO.Path.GetFileName(d), "TD", StringComparison.OrdinalIgnoreCase)) : null;
            var r = new TdIndex { Folder = folder ?? System.IO.Path.Combine(routePath, "TD") };
            r.IndexPath = TerrainTile.FindFile(r.Folder, "td_idx.dat") ?? System.IO.Path.Combine(r.Folder, "td_idx.dat");
            if (!File.Exists(r.IndexPath)) return r;
            var text = ReadText(r.IndexPath);
            var m = Regex.Match(text, @"terrain_desc_size\s*\(\s*(\d+)", RegexOptions.IgnoreCase);
            if (m.Success) r.DescSize = long.Parse(m.Groups[1].Value, Inv);
            m = Regex.Match(text, @"Depth\s*\(\s*(\d+)", RegexOptions.IgnoreCase);
            if (m.Success) r.Depth = int.Parse(m.Groups[1].Value, Inv);
            foreach (Match t in Regex.Matches(text, @"TdFile\s*\(\s*(-?\d+)\s+(-?\d+)\s*\)", RegexOptions.IgnoreCase))
            {
                var bx = int.Parse(t.Groups[1].Value, Inv);
                var bz = int.Parse(t.Groups[2].Value, Inv);
                var block = new Block { BX = bx, BZ = bz, Root = new Node(256, bx * 512, bz * 512) };
                block.Path = TerrainTile.FindFile(r.Folder, TdName(bx, bz)) ?? System.IO.Path.Combine(r.Folder, TdName(bx, bz));
                if (File.Exists(block.Path))
                {
                    try
                    {
                        var bytes = ReadBytes(block.Path);
                        var pos = 32 + 9 + 9 + 4;
                        if (bytes.Length > pos) block.Root.Load(bytes, ref pos);
                    }
                    catch (Exception e) when (e is IndexOutOfRangeException || e is InvalidDataException)
                    {
                        block.Root = new Node(256, bx * 512, bz * 512); // damaged: Sync fills it from the tile files
                    }
                }
                r.Blocks[(bx, bz)] = block;
            }
            return r;
        }

        /// <summary>The file's bytes, unpacked when MSTS stored it compressed (SIMISA@F).</summary>
        static byte[] ReadBytes(string path)
        {
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length < 18 || Encoding.ASCII.GetString(bytes, 0, 8) != "SIMISA@F") return bytes;
            var to = new MemoryStream();
            to.Write(bytes, 0, 16);
            using (var from = new System.IO.Compression.DeflateStream(new MemoryStream(bytes, 18, bytes.Length - 18), System.IO.Compression.CompressionMode.Decompress))
                from.CopyTo(to);
            return to.ToArray();
        }

        /// <summary>Settings > Route Files > Use quad tree: keep the TD folder in step with the tile files. Off = it is never written.</summary>
        public static Func<bool> Enabled = () => EditorSettings.Current.GetBool("useQuadTree", true);

        /// <summary>Makes the route's quad tree when it is missing and puts it in step with the .t files in TILES (tiles not
        /// listed go in, listed tiles without a file go out). Writes only what differs. Backups made, and what was done (null = nothing).</summary>
        public static (List<string> Backups, string Done) Keep(string routePath, string stamp = null)
        {
            var none = (new List<string>(), (string)null);
            if (!Enabled()) return none;
            var folder = TerrainTile.FindTilesFolder(routePath);
            if (!Directory.Exists(folder)) return none;
            var tiles = new HashSet<(int, int, int)>();
            foreach (var file in Directory.EnumerateFiles(folder))
                if (System.IO.Path.GetExtension(file).Equals(".t", StringComparison.OrdinalIgnoreCase) && TerrainTile.TryParseName(file, out var x, out var z, out var level))
                    tiles.Add((x, z, level));
            if (tiles.Count == 0) return none;
            var index = Load(routePath);
            var made = !File.Exists(index.IndexPath);
            var (added, removed) = index.Sync(tiles);
            if (!index.Dirty) return none;
            var backups = index.Save(stamp);
            return (backups, (made ? "made" : "updated") + ", " + added + " tile(s) added, " + removed + " without a file taken out");
        }

        /// <summary>Makes the tree list exactly these tiles (x, z, 1 = 2 km or 2 = 4 km); larger tiles in it stay.</summary>
        public (int Added, int Removed) Sync(ICollection<(int X, int Z, int Level)> tiles)
        {
            int added = 0, removed = 0;
            var listed = new HashSet<(int, int, int)>(Blocks.Values.SelectMany(b => b.Root.Tiles()));
            foreach (var t in listed.Except(tiles).ToList())
            {
                var (x, z, level) = t;
                var block = Blocks[BlockOf(x, z)];
                block.Root.Remove(x, z, level);
                block.Modified = true;
                removed++;
            }
            foreach (var t in tiles)
                if (!listed.Contains(t)) { Mark(t.X, t.Z, t.Level); added++; }
            return (added, removed);
        }

        /// <summary>The 2 km (level 1) and 4 km (level 2) tiles in the tree.</summary>
        public IEnumerable<(int X, int Z, int Level)> Tiles() => Blocks.Values.SelectMany(b => b.Root.Tiles());

        static string ReadText(string path)
        {
            var bytes = ReadBytes(path);
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            return Encoding.ASCII.GetString(bytes);
        }

        public static (int BX, int BZ) BlockOf(int tileX, int tileZ) => ((int)Math.Floor(tileX / 512.0), (int)Math.Floor(tileZ / 512.0));

        public bool Has(int tileX, int tileZ)
        {
            var (bx, bz) = BlockOf(tileX, tileZ);
            return Blocks.TryGetValue((bx, bz), out var b) && b.Root.Has(tileX, tileZ);
        }

        /// <summary>Marks a tile populated; false when it already was.</summary>
        public bool AddTile(int tileX, int tileZ)
        {
            if (Has(tileX, tileZ)) return false;
            Mark(tileX, tileZ, 1);
            return true;
        }

        void Mark(int tileX, int tileZ, int level)
        {
            var (bx, bz) = BlockOf(tileX, tileZ);
            if (!Blocks.TryGetValue((bx, bz), out var block))
            {
                block = new Block { BX = bx, BZ = bz, Root = new Node(256, bx * 512, bz * 512), Path = System.IO.Path.Combine(Folder, TdName(bx, bz)) };
                Blocks[(bx, bz)] = block;
                IndexDirty = true;
            }
            block.Root.Add(tileX, tileZ, level);
            block.Modified = true;
        }

        public byte[] TdBytes(int bx, int bz)
        {
            var tree = new List<byte>();
            Blocks[(bx, bz)].Root.Save(tree);
            var ms = new MemoryStream();
            var header = Encoding.ASCII.GetBytes("SIMISA@@@@@@@@@@JINX0d1b______\r\n");
            ms.Write(header, 0, header.Length);
            void I(int v) => ms.Write(BitConverter.GetBytes(v), 0, 4);
            I(0x84); I(tree.Count + 14); ms.WriteByte(0);
            I(0x87); I(tree.Count + 5); ms.WriteByte(0);
            I(tree.Count);
            ms.Write(tree.ToArray(), 0, tree.Count);
            return ms.ToArray();
        }

        public string IndexText()
        {
            var sb = new StringBuilder();
            sb.Append("SIMISA@@@@@@@@@@JINX0D0t______\r\n\r\n");
            sb.Append("terrain_desc (\r\n");
            sb.Append("\tterrain_desc_size ( ").Append(DescSize.ToString(Inv)).Append(" )\r\n");
            sb.Append("\tDepth ( ").Append(Depth.ToString(Inv)).Append(" )\r\n");
            sb.Append("\tterrain_desc_tiles ( \r\n");
            foreach (var b in Blocks.Values.OrderBy(b => b.BX).ThenBy(b => b.BZ))
                sb.Append("\t\tTdFile ( ").Append(b.BX.ToString(Inv)).Append(' ').Append(b.BZ.ToString(Inv)).Append(" )\r\n");
            sb.Append("\t) \r\n) \r\n");
            return sb.ToString();
        }

        /// <summary>Writes changed .td files and, when a block was added, td_idx.dat (backups first). Returns the backups.</summary>
        public List<string> Save(string stamp = null)
        {
            stamp = stamp ?? DateTime.Now.ToString("yyyyMMdd-HHmm", Inv);
            var backups = new List<string>();
            ORE.Formats.RouteAccess.Demand(IndexPath ?? Path.Combine(Folder, "td_idx.dat"));
            Directory.CreateDirectory(Folder);
            foreach (var b in Blocks.Values.Where(b => b.Modified))
            {
                if (File.Exists(b.Path)) backups.Add(ORE.TrackDb.TrackDatabaseFiles.Backup(b.Path, stamp));
                File.WriteAllBytes(b.Path, TdBytes(b.BX, b.BZ));
                b.Modified = false;
            }
            if (IndexDirty)
            {
                if (File.Exists(IndexPath)) backups.Add(ORE.TrackDb.TrackDatabaseFiles.Backup(IndexPath, stamp));
                var text = Encoding.Unicode.GetBytes(IndexText());
                File.WriteAllBytes(IndexPath, new byte[] { 0xFF, 0xFE }.Concat(text).ToArray());
                IndexDirty = false;
            }
            return backups;
        }
    }
}
