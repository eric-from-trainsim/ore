// ORE - Other Route Editor
// File: TrackDb/PathShift.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-31 02:28 UTC  Created (user: train paths go along when tiles are lifted and shifted). TrackIndex finds the track at a place;
//                         PathShift moves the points of the .pat files (TrackPDP) with the track they lie on. Nothing else in a file changes.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Xna.Framework;

namespace ORE.TrackDb
{
    /// <summary>The track of a database in squares, to find the piece at a place quickly.</summary>
    public sealed class TrackIndex
    {
        const double Cell = 32, Step = 4;
        readonly Dictionary<(int, int), List<(double E0, double N0, double E1, double N1, PieceKey Piece)>> cells = new Dictionary<(int, int), List<(double, double, double, double, PieceKey)>>();

        public static double East(in TrackPose p) => p.TileX * 2048.0 + p.P.X;
        public static double North(in TrackPose p) => p.TileZ * 2048.0 + p.P.Z;

        public TrackIndex(TdbModel model, TsectionCatalog catalog)
        {
            foreach (var node in model.AllNodes)
                foreach (var section in node.Sections)
                {
                    var geom = catalog.Section(section.SectionIndex);
                    var length = TrackGeometry.Length(geom);
                    var steps = Math.Max(1, (int)Math.Ceiling(length / Step));
                    var from = section.Start;
                    for (var i = 1; i <= steps; i++)
                    {
                        var to = TrackGeometry.Advance(section.Start, geom, length * i / steps);
                        Add(East(from), North(from), East(to), North(to), section.Piece);
                        from = to;
                    }
                }
        }

        void Add(double e0, double n0, double e1, double n1, PieceKey piece)
        {
            for (var x = (int)Math.Floor((Math.Min(e0, e1) - 1) / Cell); x <= (int)Math.Floor((Math.Max(e0, e1) + 1) / Cell); x++)
                for (var z = (int)Math.Floor((Math.Min(n0, n1) - 1) / Cell); z <= (int)Math.Floor((Math.Max(n0, n1) + 1) / Cell); z++)
                {
                    if (!cells.TryGetValue((x, z), out var list)) cells[(x, z)] = list = new List<(double, double, double, double, PieceKey)>();
                    list.Add((e0, n0, e1, n1, piece));
                }
        }

        /// <summary>The nearest piece that fits within reach (1 m at most), and how far off it is; null = none.</summary>
        public (PieceKey Piece, double Off)? At(double east, double north, double reach, Func<PieceKey, bool> fits = null)
        {
            if (!cells.TryGetValue(((int)Math.Floor(east / Cell), (int)Math.Floor(north / Cell)), out var list)) return null;
            (PieceKey, double)? best = null;
            foreach (var (e0, n0, e1, n1, piece) in list)
            {
                double de = e1 - e0, dn = n1 - n0, square = de * de + dn * dn;
                var t = square < 1e-9 ? 0 : Math.Max(0, Math.Min(1, ((east - e0) * de + (north - n0) * dn) / square));
                double x = e0 + t * de - east, z = n0 + t * dn - north, off = Math.Sqrt(x * x + z * z);
                if (off <= reach && (best == null || off < best.Value.Item2) && (fits == null || fits(piece))) best = (piece, off);
            }
            return best;
        }
    }

    /// <summary>Moves the points of train paths with the track they lie on.</summary>
    public static class PathShift
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly Regex Pdp = new Regex(@"(?<=\bTrackPDP\s*\(\s*)(-?\d+)(\s+)(-?\d+)(\s+)(\S+)(\s+)(\S+)(\s+)(\S+)(?=\s)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        /// <summary>A point further from the track than this is not on it.</summary>
        const double Reach = 1;
        /// <summary>A point this near lies on the track.</summary>
        const double Exact = 0.1;

        public sealed class Result
        {
            /// <summary>File, its text before and after.</summary>
            public readonly List<(string File, string Before, string After)> Files = new List<(string, string, string)>();
            /// <summary>Points moved; of these: with tiles that were moved before; not on any track, so moved by their tile.</summary>
            public int Points, Earlier, OffTrack;
        }

        /// <param name="index">The track before this move.</param>
        /// <param name="homeOf">The tile a piece is moved with.</param>
        /// <param name="earlier">Tiles moved before, without their paths, and how far. A point that fits the track there only once it is moved too is brought along.</param>
        /// <param name="tiles">The tiles that are moved now (may be empty) by this much.</param>
        public static Result Plan(IEnumerable<(string File, string Text)> paths, TrackIndex index, Func<PieceKey, (int X, int Z)> homeOf,
            IReadOnlyDictionary<(int X, int Z), Vector3> earlier, ICollection<(int X, int Z)> tiles, Vector3 by)
        {
            var result = new Result();
            var ways = earlier.Values.Distinct().ToList();
            foreach (var (file, text) in paths)
            {
                var found = Pdp.Matches(text).Cast<Match>().ToList();
                var points = new List<(double E, double N, double Y)>();
                foreach (var m in found)
                {
                    if (!double.TryParse(m.Groups[5].Value, NumberStyles.Float, Inv, out var x) || !double.TryParse(m.Groups[7].Value, NumberStyles.Float, Inv, out var y)
                        || !double.TryParse(m.Groups[9].Value, NumberStyles.Float, Inv, out var z)) { points.Clear(); break; }
                    points.Add((int.Parse(m.Groups[1].Value, Inv) * 2048.0 + x, int.Parse(m.Groups[3].Value, Inv) * 2048.0 + z, y));
                }
                if (points.Count == 0) continue;
                var shifts = Left(points, index, homeOf, earlier, ways);
                result.Earlier += shifts.Count(v => v != Vector3.Zero);
                if (tiles.Count > 0)
                {
                    // 1 = its track is moved now, 0 = its track stays, -1 = no track there: as the nearest point of the path that is on one, else as its tile.
                    var told = new int[points.Count];
                    for (var i = 0; i < points.Count; i++)
                    {
                        var under = index.At(points[i].E + shifts[i].X, points[i].N + shifts[i].Z, Reach);
                        told[i] = under == null ? -1 : tiles.Contains(homeOf(under.Value.Piece)) ? 1 : 0;
                    }
                    for (var i = 0; i < points.Count; i++)
                    {
                        var go = Told(told, i);
                        if (go < 0) go = tiles.Contains(TileOf(points[i].E + shifts[i].X, points[i].N + shifts[i].Z)) ? 1 : 0;
                        if (go == 0) continue;
                        if (told[i] < 0) result.OffTrack++;
                        shifts[i] += by;
                    }
                }
                if (shifts.All(v => v == Vector3.Zero)) continue;
                result.Points += shifts.Count(v => v != Vector3.Zero);
                var next = 0;
                var after = Pdp.Replace(text, m =>
                {
                    var (point, shift) = (points[next], shifts[next]);
                    next++;
                    if (shift == Vector3.Zero) return m.Value;
                    double e = point.E + shift.X, n = point.N + shift.Z;
                    var (tx, tz) = TileOf(e, n);
                    var g = m.Groups;
                    return Whole(tx, g[1]) + g[2].Value + Whole(tz, g[3]) + g[4].Value + Number(e - tx * 2048.0, g[5]) + g[6].Value + Number(point.Y + shift.Y, g[7]) + g[8].Value + Number(n - tz * 2048.0, g[9]);
                });
                result.Files.Add((file, text, after));
            }
            return result;
        }

        static (int X, int Z) TileOf(double e, double n) => ((int)Math.Floor((e + 1024) / 2048), (int)Math.Floor((n + 1024) / 2048));
        static string Whole(int value, Group old) => value.ToString(Inv).PadLeft(old.Length);
        static string Number(double value, Group old) => value.ToString("0.000", Inv).PadLeft(old.Length);

        /// <summary>For each point, how far it was left behind by the tiles moved before; zero = it is where it belongs. In a yard a single point
        /// can fit another track by chance, so all points a path has on one tile tell together: do more of them lie on the track as they are, or once moved?</summary>
        static List<Vector3> Left(List<(double E, double N, double Y)> points, TrackIndex index, Func<PieceKey, (int X, int Z)> homeOf, IReadOnlyDictionary<(int X, int Z), Vector3> earlier, List<Vector3> ways)
        {
            var shifts = points.Select(p => Vector3.Zero).ToList();
            if (ways.Count == 0) return shifts;
            var told = new int[points.Count];
            var groups = new Dictionary<(int X, int Z), (int Stay, int Go, List<int> Points)>();
            for (var i = 0; i < points.Count; i++)
            {
                var (e, n, _) = points[i];
                var stay = index.At(e, n, Reach);
                (PieceKey Piece, double Off)? go = null;
                foreach (var way in ways)
                {
                    var found = index.At(e + way.X, n + way.Z, Reach, piece => earlier.TryGetValue(homeOf(piece), out var by) && by == way);
                    if (found != null && (go == null || found.Value.Off < go.Value.Off)) go = found;
                }
                var stays = stay != null && earlier.ContainsKey(homeOf(stay.Value.Piece));
                var tile = go != null ? homeOf(go.Value.Piece) : stays ? homeOf(stay.Value.Piece) : TileOf(e, n);
                if (go == null && !stays && (stay != null || !earlier.ContainsKey(tile))) continue;
                shifts[i] = earlier[tile];
                // On track that was never moved: right as it is, unless it fits the moved track as well.
                if (stay != null && !stays && stay.Value.Off <= Exact) { told[i] = go.Value.Off <= Exact ? -1 : 0; continue; }
                if (!groups.TryGetValue(tile, out var group)) group = (0, 0, new List<int>());
                if (stay != null && stay.Value.Off <= Exact) group.Stay++;
                if (go != null && go.Value.Off <= Exact) group.Go++;
                group.Points.Add(i);
                groups[tile] = group;
            }
            foreach (var g in groups.Values)
                foreach (var i in g.Points) told[i] = g.Go > g.Stay ? 1 : g.Stay > g.Go ? 0 : -1;
            for (var i = 0; i < points.Count; i++)
                if (Told(told, i) != 1) shifts[i] = Vector3.Zero;
            return shifts;
        }
        /// <summary>What a point tells (1 or 0), or the nearest one in the path that does; -1 = none does.</summary>
        static int Told(int[] told, int i)
        {
            var sure = told[i];
            for (var d = 1; sure < 0 && d < told.Length; d++)
                sure = Math.Max(i - d >= 0 ? told[i - d] : -1, i + d < told.Length ? told[i + d] : -1);
            return sure;
        }
    }

    /// <summary>Path files changed in this session and not saved yet.</summary>
    public static class PathEdits
    {
        static readonly Dictionary<string, (string Disk, string Now)> pending = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);

        public static int Count => pending.Count;
        public static bool Has(string file) => pending.ContainsKey(file);
        public static void Forget(string file) => pending.Remove(file);
        public static void Clear() => pending.Clear();

        static string ReadDisk(string file, out Encoding encoding)
        {
            using (var reader = new StreamReader(file, Encoding.Latin1, true))
            {
                var text = reader.ReadToEnd();
                encoding = reader.CurrentEncoding;
                return text;
            }
        }

        /// <summary>The text of a path with its unsaved changes.</summary>
        public static string Read(string file) => pending.TryGetValue(file, out var p) ? p.Now : ReadDisk(file, out _);

        /// <summary>Gives a file a new text when it still has the one expected. The file itself is written by Save.</summary>
        public static bool Put(string file, string expected, string text)
        {
            if (!pending.TryGetValue(file, out var p))
            {
                if (!File.Exists(file)) return false;
                var disk = ReadDisk(file, out _);
                p = (disk, disk);
            }
            if (p.Now != expected) return false;
            if (text == p.Disk) pending.Remove(file); else pending[file] = (p.Disk, text);
            return true;
        }

        /// <summary>Writes the files, each with a backup. One that another program changed since is left alone.</summary>
        public static (int Written, List<string> Problems) Save()
        {
            var problems = new List<string>();
            var written = 0;
            var stamp = "." + DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture) + ".bak";
            foreach (var (file, p) in pending.Select(p => (p.Key, p.Value)).ToList())
                try
                {
                    if (ReadDisk(file, out var encoding) != p.Disk) { problems.Add(Path.GetFileName(file) + " was changed by another program, so it was not moved"); continue; }
                    Formats.BackupStore.Copy(file, file + stamp);
                    Formats.RouteTrkFile.SafeWrite(file, encoding.GetPreamble().Concat(encoding.GetBytes(p.Now)).ToArray());
                    pending.Remove(file);
                    written++;
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { problems.Add(Path.GetFileName(file) + ": " + error.Message); }
            return (written, problems);
        }
    }
}
