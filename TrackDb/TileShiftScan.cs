// ORE - Other Route Editor
// File: TrackDb/TileShiftScan.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-27 21:01 UTC  Created (user: a lost list of shifted tiles can be found again from the .w files and their backups, by the uniform
//                         distance between them). Each .w file is compared with its backups, save by save; where nearly all its objects
//                         moved by one distance, the tile was shifted by it. Reads only.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using ORE.Formats;

namespace ORE.TrackDb
{
    /// <summary>Finds shifted tiles by comparing .w files with their backups.</summary>
    public static class TileShiftScan
    {
        public sealed class Result
        {
            /// <summary>How far each shifted tile was moved within the time looked at (x east, y up, z north, metres).</summary>
            public Dictionary<(int X, int Z), Vector3> Tiles = new Dictionary<(int X, int Z), Vector3>();
            /// <summary>.w files compared with a backup.</summary>
            public int Files;
            /// <summary>Files that are only online or could not be read.</summary>
            public int Skipped;
        }

        /// <summary>An object of a .w file: what it is, and where.</summary>
        public readonly struct Placed
        {
            public readonly string What;
            public readonly Vector3 At;
            public Placed(string what, Vector3 at) { What = what; At = at; }
        }

        /// <summary>Positions are written with six digits: up to 1 cm off east and north.</summary>
        const float Same = 0.025f, Least = 0.05f;
        /// <summary>From this share of the objects on, a common distance is a shift of the tile.</summary>
        const double Share = 0.6;
        /// <summary>With fewer objects one of them could have been moved by hand: the distance must be known from another tile.</summary>
        const int Enough = 3;

        static readonly Regex Start = new Regex(@"\b(?<kind>\w+)\s*\(\s*UiD\s*\(\s*(?<uid>\d+)\s*\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
        static readonly Regex Position = new Regex(@"\bPosition\s*\(\s*(?<x>[^\s()]+)\s+(?<y>[^\s()]+)\s+(?<z>[^\s()]+)\s*\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
        static readonly Regex Shape = new Regex(@"\bFileName\s*\(\s*(?<name>[^()]*?)\s*\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
        static readonly Regex WorldName = new Regex(@"^w(?<x>[+-]\d{6})(?<z>[+-]\d{6})\.w$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>The objects of a .w file's text by UiD.</summary>
        public static Dictionary<uint, Placed> Objects(string text)
        {
            var objects = new Dictionary<uint, Placed>();
            var starts = Start.Matches(text);
            for (var i = 0; i < starts.Count; i++)
            {
                var from = starts[i].Index;
                var length = (i + 1 < starts.Count ? starts[i + 1].Index : text.Length) - from;
                var at = Position.Match(text, from, length);
                if (!at.Success || !uint.TryParse(starts[i].Groups["uid"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var uid)) continue;
                bool Number(string group, out float value) => float.TryParse(at.Groups[group].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
                if (!Number("x", out var x) || !Number("y", out var y) || !Number("z", out var z)) continue;
                var shape = Shape.Match(text, from, length);
                objects[uid] = new Placed((starts[i].Groups["kind"].Value + " " + (shape.Success ? shape.Groups["name"].Value.Trim('"') : "")).ToLowerInvariant(), new Vector3(x, y, z));
            }
            return objects;
        }

        /// <summary>The distance nearly all objects moved that both files have, with how many they were; null when there is none.</summary>
        public static (Vector3 By, int Count)? Uniform(Dictionary<uint, Placed> before, Dictionary<uint, Placed> after)
        {
            var ways = new List<Vector3>();
            foreach (var pair in before)
                if (after.TryGetValue(pair.Key, out var now) && now.What == pair.Value.What) ways.Add(now.At - pair.Value.At);
            if (ways.Count == 0) return null;
            float Middle(Func<Vector3, float> axis) { var sorted = ways.Select(axis).OrderBy(v => v).ToList(); return sorted[sorted.Count / 2]; }
            var middle = new Vector3(Middle(v => v.X), Middle(v => v.Y), Middle(v => v.Z));
            var with = ways.Where(w => Near(w, middle)).ToList();
            if (with.Count < ways.Count * Share) return null;
            // The average takes the rounding of the files out.
            var by = with.Aggregate(Vector3.Zero, (sum, w) => sum + w) / with.Count;
            by = new Vector3((float)Math.Round(by.X, 2), (float)Math.Round(by.Y, 2), (float)Math.Round(by.Z, 2));
            return (by, with.Count);
        }

        static bool Near(Vector3 a, Vector3 b) => Math.Abs(a.X - b.X) <= Same && Math.Abs(a.Y - b.Y) <= Same && Math.Abs(a.Z - b.Z) <= Same;

        /// <summary>Looks through the .w files saved since a time. onlineOnly = files that are not on this disk; they are left out.</summary>
        public static Result Find(string routePath, DateTime since, Func<FileInfo, bool> onlineOnly = null)
        {
            var result = new Result(); var skipped = 0; var files = 0;
            var saves = RouteBackups.List(routePath).Where(e => e.Time >= since && e.OriginalExists && WorldName.IsMatch(Path.GetFileName(e.OriginalPath)))
                .GroupBy(e => e.OriginalPath, StringComparer.OrdinalIgnoreCase).ToList();
            var sure = new ConcurrentDictionary<(int X, int Z), Vector3>();
            // Few objects, or none left in the file: told by the distances of the other tiles.
            var doubtful = new ConcurrentDictionary<(int X, int Z), (Vector3? By, Dictionary<uint, Placed> Before, Dictionary<uint, Placed> After)>();
            var now = new ConcurrentDictionary<(int X, int Z), Dictionary<uint, Placed>>();
            Dictionary<uint, Placed> Read(string path)
            {
                try
                {
                    if (onlineOnly != null && onlineOnly(new FileInfo(path))) return null;
                    return Orts.Viewer3D.WorldFileWriter.TryDecode(File.ReadAllBytes(path), out var text, out _, out _) ? Objects(text) : null;
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { return null; }
            }
            Parallel.ForEach(saves, new ParallelOptions { MaxDegreeOfParallelism = 4 }, group =>
            {
                var tile = TileOf(group.Key);
                Dictionary<uint, Placed> first = null, last = null;
                var sum = Vector3.Zero; var most = 0; var read = 0; var missing = false;
                foreach (var path in group.OrderBy(e => e.Time).Select(e => e.BackupPath).Append(group.Key))
                {
                    var objects = Read(path);
                    if (objects == null) { missing = true; continue; }
                    read++;
                    if (last != null && Uniform(last, objects) is (Vector3 By, int Count) step && step.By.Length() >= Least) { sum += step.By; most = Math.Max(most, step.Count); }
                    first ??= objects; last = objects;
                }
                if (missing) System.Threading.Interlocked.Increment(ref skipped);
                if (read < 2) return;
                System.Threading.Interlocked.Increment(ref files);
                now[tile] = last;
                if (sum.Length() >= Least) { if (most >= Enough) sure[tile] = sum; else doubtful[tile] = (sum, first, last); }
                else if (first.Count > 0 && last.Count == 0) doubtful[tile] = (null, first, last);
            });
            foreach (var pair in sure) result.Tiles[pair.Key] = pair.Value;
            var known = new List<Vector3>();
            foreach (var by in sure.Values) if (!known.Any(k => Near(k, by))) known.Add(by);
            foreach (var pair in doubtful)
            {
                var (by, before, _) = pair.Value;
                if (by.HasValue) { if (known.Any(k => Near(k, by.Value))) result.Tiles[pair.Key] = by.Value; continue; }
                // Every object went over the border: they stand in the files of the tiles around, moved by a distance that is known.
                var there = new List<(string What, Vector3 At)>();
                for (var x = -1; x <= 1; x++)
                    for (var z = -1; z <= 1; z++)
                    {
                        var next = (pair.Key.X + x, pair.Key.Z + z);
                        if (next == pair.Key) continue;
                        if (!now.TryGetValue(next, out var objects))
                        {
                            var path = Path.Combine(Path.GetDirectoryName(saves[0].Key), FileName(next));
                            now[next] = objects = (File.Exists(path) ? Read(path) : null) ?? new Dictionary<uint, Placed>();
                        }
                        there.AddRange(objects.Values.Select(o => (o.What, o.At + new Vector3(2048f * x, 0, 2048f * z))));
                    }
                foreach (var k in known)
                    if (before.Values.All(o => there.Any(t => t.What == o.What && Near(t.At, o.At + k)))) { result.Tiles[pair.Key] = k; break; }
            }
            result.Files = files; result.Skipped = skipped;
            return result;
        }

        static (int X, int Z) TileOf(string path)
        {
            var m = WorldName.Match(Path.GetFileName(path));
            return (int.Parse(m.Groups["x"].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture), int.Parse(m.Groups["z"].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture));
        }

        static string FileName((int X, int Z) tile) => "w" + tile.X.ToString("+000000;-000000", CultureInfo.InvariantCulture) + tile.Z.ToString("+000000;-000000", CultureInfo.InvariantCulture) + ".w";
    }
}
