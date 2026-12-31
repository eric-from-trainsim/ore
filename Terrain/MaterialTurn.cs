// ORE - Other Route Editor
// File: Terrain/MaterialTurn.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-31 14:31 UTC  Created. User: paint along matches the heading of a vector or the orientation of a shape, with a rotation and a texture size.
//                         Open Rails lays a material north up, once over every 128 m patch, and can't turn or resize it. So a turned and resized copy
//                         of its texture is made, as a material of its own that fits to itself over 128 m (MaterialTurn). TurnPlan divides the lines
//                         into headings: as fine as the numbers of materials Open Rails draws on a patch and on a tile allow.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using ORE.Imagery;

namespace ORE.Terrain
{
    /// <summary>The turned and resized copies of a material.</summary>
    public static class MaterialTurn
    {
        public const int MinSize = 5, MaxSize = 400;
        static readonly Regex Named = new Regex(@"^(?<of>.+)_turn(?<turn>\d{3})_size(?<size>\d{3})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        static string Stem(string texture) => Path.ChangeExtension(texture.Replace('\\', '/'), null).Replace('/', '_');

        /// <summary>Whole degrees, 0 to 359, clockwise.</summary>
        public static int Whole(double degrees) => (int)(((long)Math.Round(degrees) % 360 + 360) % 360);

        /// <summary>The texture name (without its type) of a copy. Turn in degrees clockwise, size in percent (100 = once over 128 m).</summary>
        public static string NameOf(string texture, int turn, int size) => string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}_turn{1:000}_size{2:000}", Stem(texture), turn, size);

        public static bool IsCopy(TerrainMaterial m) => m?.Texture != null && Named.IsMatch(Stem(m.Texture));

        /// <summary>The material a copy was made from, so a copy is never turned again; any other material is its own.</summary>
        public static TerrainMaterial Original(MaterialLibrary library, TerrainMaterial m)
        {
            var match = m?.Texture == null ? Match.Empty : Named.Match(Stem(m.Texture));
            if (!match.Success) return m;
            return library.Materials.FirstOrDefault(o => o != m && o.Texture != null && !IsCopy(o) && string.Equals(Stem(o.Texture), match.Groups["of"].Value, StringComparison.OrdinalIgnoreCase)) ?? m;
        }
    }

    /// <summary>Which copy each piece of the painted lines gets.</summary>
    public sealed class TurnPlan
    {
        /// <summary>One turn for each line piece, in the order TerrainPaintPath.Along goes through them: line, then piece.</summary>
        public readonly List<int[]> Turns = new List<int[]>();
        /// <summary>Degrees between two copies along a curve.</summary>
        public int Step;
        public List<int> All => Turns.SelectMany(t => t).Distinct().OrderBy(t => t).ToList();

        // Open Rails draws 5 materials on a patch and 32 on a tile; the ground beside the line needs some too.
        const int PerPatch = 4, PerTile = 16, PerPass = 36;
        static readonly int[] Steps = { 1, 5, 10, 15, 30, 45, 90 };

        /// <summary>Compass heading of a piece: 0 = north, 90 = east.</summary>
        public static double Heading(TrackCorridor.Point a, TrackCorridor.Point b) => Math.Atan2(b.X - a.X, b.Z - a.Z) * 180 / Math.PI;

        /// <param name="headings">For each line: the heading of the object itself, or null to follow the line.</param>
        /// <param name="match">False: the rotation alone, from north.</param>
        public static TurnPlan Make(IList<IList<TrackCorridor.Point>> lines, IList<double?> headings, bool match, double rotation, double radius)
        {
            for (var s = 0; ; s++)
            {
                var step = Steps[s];
                var plan = new TurnPlan { Step = step };
                var patches = new Dictionary<(int, int), HashSet<int>>();
                var tiles = new Dictionary<(int, int), HashSet<int>>();
                void Count(Dictionary<(int, int), HashSet<int>> into, double size, TrackCorridor.Point a, TrackCorridor.Point b, int turn)
                {
                    // Patches and tiles both begin 1024 m from the middle of a tile.
                    int Key(double v) => (int)Math.Floor((v + 1024) / size);
                    for (var z = Key(Math.Min(a.Z, b.Z) - radius); z <= Key(Math.Max(a.Z, b.Z) + radius); z++)
                        for (var x = Key(Math.Min(a.X, b.X) - radius); x <= Key(Math.Max(a.X, b.X) + radius); x++)
                        {
                            if (!into.TryGetValue((x, z), out var set)) into[(x, z)] = set = new HashSet<int>();
                            set.Add(turn);
                        }
                }
                for (var l = 0; l < lines.Count; l++)
                {
                    var line = lines[l];
                    var own = headings != null && l < headings.Count ? headings[l] : null;
                    var turns = new int[Math.Max(1, line.Count - 1)];
                    var last = 0.0;
                    for (var i = 0; i < turns.Length; i++)
                    {
                        TrackCorridor.Point a = line[i], b = line[Math.Min(i + 1, line.Count - 1)];
                        // Two sections meet in one place: such a piece has no direction of its own.
                        if (own != null) last = own.Value;
                        else if (Math.Abs(a.X - b.X) + Math.Abs(a.Z - b.Z) > 0.01) last = Heading(a, b);
                        turns[i] = MaterialTurn.Whole(match ? Math.Round(last / step) * step + rotation : rotation);
                        Count(patches, 128, a, b, turns[i]);
                        Count(tiles, TerrainTile.TileSize, a, b, turns[i]);
                    }
                    plan.Turns.Add(turns);
                }
                if (s == Steps.Length - 1 || patches.Values.All(p => p.Count <= PerPatch) && tiles.Values.All(t => t.Count <= PerTile) && plan.All.Count <= PerPass) return plan;
            }
        }
    }

    public sealed partial class TerrainPaintMerge
    {
        const int TurnMinSide = 512, TurnMaxSide = 2048;

        /// <summary>Makes the copies of a texture that are not there yet (or older than it), with the Snow, Spring and Autumn versions it has.
        /// Returns the texture name for every turn.</summary>
        public Dictionary<int, string> MakeTurned(string texture, IEnumerable<int> turns, int size)
        {
            Found.Clear();
            var folder = TerrainTextures.Folder(RoutePath);
            var images = new ConcurrentDictionary<string, Lazy<Picture>>(StringComparer.OrdinalIgnoreCase);
            var made = new Dictionary<int, string>();
            var source = SeasonFile("", texture) ?? throw new FileNotFoundException(texture + " not found in TERRTEX");
            foreach (var turn in turns)
            {
                var name = MaterialTurn.NameOf(texture, turn, size) + (Ace ? ".ace" : ".dds");
                made[turn] = name;
                foreach (var season in Seasons)
                {
                    var from = season.Length == 0 ? source : SeasonFile(season, texture);
                    if (from == null) continue;
                    var place = season.Length == 0 ? folder : Directory.GetDirectories(folder).First(d => string.Equals(Path.GetFileName(d), season, StringComparison.OrdinalIgnoreCase));
                    var there = TerrainTextures.FileOf(RoutePath, season.Length == 0 ? name : season + "/" + name);
                    if (there != null && File.GetLastWriteTimeUtc(there) >= File.GetLastWriteTimeUtc(from)) continue;
                    var path = Path.Combine(place, name);
                    ORE.Formats.RouteAccess.Demand(path);
                    var picture = Load(season, texture, images);
                    var side = TurnMinSide;
                    while (side < TurnMaxSide && side < picture.Width * 100.0 / size) side *= 2;
                    var image = Turned(picture, turn, size / 100.0, side);
                    var temp = path + ".oretmp";
                    if (Ace) TextureWriters.WriteAce(image, temp); else TextureWriters.WriteDds(image, temp);
                    File.Move(temp, path, true);
                    lock (Written) Written.Add(name);
                }
            }
            Found.Clear();
            return made;
        }

        /// <summary>The texture turned clockwise and resized, over one patch (1 = the patch's width), north up. It fits to itself: where whole repeats
        /// come close enough to the wanted turn and size they are used, else its west and north edges fade over from the opposite ones.</summary>
        static RgbaImage Turned(Picture picture, double degrees, double size, int side)
        {
            double sin = Math.Sin(degrees * Math.PI / 180) / size, cos = Math.Cos(degrees * Math.PI / 180) / size;
            double ue = cos, us = sin, ve = -sin, vs = cos;   // texture place per patch width east and south
            var band = 0.1;
            double rue = Math.Round(ue), rus = Math.Round(us);
            // Same shape after rounding (still a square), at most 2 % or about one degree off.
            if (Math.Sqrt((rue - ue) * (rue - ue) + (rus - us) * (rus - us)) * size <= 0.02) { ue = vs = rue; us = rus; ve = -rus; band = 0; }
            var level = picture.LevelFor(picture.Width / size / side);
            var image = new RgbaImage(side, side);
            Parallel.For(0, side, y =>
            {
                var rgb = new float[3];
                var sum = new float[3];
                var s = (y + 0.5) / side;
                // 0 at the edge, 1 where the band ends.
                double Own(double at) { if (at >= band) return 1; var t = at / band; return t * t * (3 - 2 * t); }
                var ws = Own(s);
                for (var x = 0; x < side; x++)
                {
                    var e = (x + 0.5) / side;
                    var we = Own(e);
                    sum[0] = sum[1] = sum[2] = 0;
                    for (var j = 0; j < 2; j++)
                        for (var i = 0; i < 2; i++)
                        {
                            var w = (float)((i == 0 ? we : 1 - we) * (j == 0 ? ws : 1 - ws));
                            if (w <= 0) continue;
                            double pe = e + i, ps = s + j;
                            Picture.Sample(level, pe * ue + ps * us, pe * ve + ps * vs, rgb);
                            for (var c = 0; c < 3; c++) sum[c] += w * rgb[c];
                        }
                    var o = (y * side + x) * 4;
                    for (var c = 0; c < 3; c++) image.Data[o + c] = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(sum[c])));
                    image.Data[o + 3] = 255;
                }
            });
            return image;
        }
    }
}
