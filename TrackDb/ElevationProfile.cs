// ORE - Other Route Editor
// File: TrackDb/ElevationProfile.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-24 21:24 UTC  Created (user: "show profile" for selected track, end to end; "select all track on this node").
//                         ElevationProfile.Build puts the selected pieces in order, end to end, and gives height and grade along
//                         them; pieces that do not join the others make another run. ConnectedRun: plain track joined to a piece,
//                         up to the next switch, crossing or open end (for track that is not in the database yet).

using System;
using System.Collections.Generic;
using System.Linq;

namespace ORE.TrackDb
{
    public sealed class ElevationProfile
    {
        /// <summary>A place on the line: metres from the start of the first run, height, the piece it lies on.</summary>
        public struct Point
        {
            public double Along;
            public float Height;
            public PieceKey Piece;
            public TrackPose Pose;
        }

        /// <summary>A stretch of one grade.</summary>
        public struct Grade
        {
            public double From, To;
            public float HeightFrom, HeightTo;
            public double Percent => To - From < 1e-6 ? 0 : (HeightTo - HeightFrom) / (To - From) * 100;
        }

        /// <summary>Pieces joined end to end.</summary>
        public sealed class Run
        {
            public readonly List<Point> Points = new List<Point>();
            public readonly List<PieceKey> Pieces = new List<PieceKey>();
            /// <summary>Where one piece ends and the next begins.</summary>
            public readonly List<double> Joints = new List<double>();
            public readonly List<Grade> Grades = new List<Grade>();
            /// <summary>Height differences at joints of more than 1 cm.</summary>
            public readonly List<(double Along, float Step)> Steps = new List<(double, float)>();
            public double From => Points[0].Along;
            public double To => Points[Points.Count - 1].Along;
        }

        public readonly List<Run> Runs = new List<Run>();
        /// <summary>Pieces whose shape is not known.</summary>
        public int Unknown;

        /// <summary>Track length shown (the space between runs left out).</summary>
        public double Length => Runs.Sum(r => r.To - r.From);
        public IEnumerable<Point> Points => Runs.SelectMany(r => r.Points);

        /// <summary>Ends this close (metres) are joined.</summary>
        const float Joint = 0.25f;
        const float Turn = 0.2f;

        static bool Meet(in TrackPose outward, in TrackPose otherOutward) => TrackGeometry.Distance(outward, otherOutward) <= Joint
            && Math.Abs(TrackGeometry.HeadingDifference(outward.AY, TrackGeometry.Reverse(otherOutward).AY)) < Turn;

        /// <summary>One way through a piece: a path of it, in either direction.</summary>
        sealed class Way
        {
            public PieceLayout Layout;
            public int Path;
            public bool Forward;
            List<PieceSegment> Segments => Layout.Paths[Path];
            public TrackPose EntryOutward => Forward ? TrackGeometry.Reverse(Segments[0].Start) : Segments[Segments.Count - 1].End;
            public TrackPose ExitOutward => Forward ? Segments[Segments.Count - 1].End : TrackGeometry.Reverse(Segments[0].Start);

            /// <summary>The path's places in walking order, with the metres to each from the entry.</summary>
            public IEnumerable<(double At, TrackPose Pose)> Places()
            {
                var at = 0.0;
                var list = Forward ? Segments : Enumerable.Reverse(Segments).ToList();
                var first = true;
                foreach (var s in list)
                {
                    var length = s.Geom.Length;
                    var steps = Math.Max(1, (int)Math.Ceiling(length / (s.Geom.IsCurve ? 5f : 25f)));
                    for (var i = first ? 0 : 1; i <= steps; i++)
                    {
                        var along = length * i / steps;
                        var pose = TrackGeometry.Advance(s.Start, s.Geom, Forward ? along : length - along);
                        yield return (at + along, Forward ? pose : TrackGeometry.Reverse(pose));
                    }
                    first = false;
                    at += length;
                }
            }
        }

        static IEnumerable<Way> WaysOf(PieceLayout layout)
        {
            for (var p = 0; p < layout.Paths.Count; p++)
            {
                if (layout.Paths[p].Count == 0) continue;
                yield return new Way { Layout = layout, Path = p, Forward = true };
                yield return new Way { Layout = layout, Path = p, Forward = false };
            }
        }

        /// <summary>Height along the pieces. Through a switch the way that goes on to another given piece is taken, else its first path.
        /// gap = metres of empty chart between runs.</summary>
        public static ElevationProfile Build(IEnumerable<PieceLayout> pieces, double gap = 0)
        {
            var profile = new ElevationProfile();
            var layouts = new List<PieceLayout>();
            var seen = new HashSet<PieceKey>();
            foreach (var l in pieces)
            {
                if (l?.Piece == null || !seen.Add(l.Piece.Key)) continue;
                if (l.Problem != null || l.Paths.All(p => p.Count == 0)) profile.Unknown++;
                else layouts.Add(l);
            }
            var ends = new Dictionary<(long, long), List<Way>>();
            foreach (var way in layouts.SelectMany(WaysOf))
            {
                var c = Cell(way.EntryOutward);
                if (!ends.TryGetValue(c, out var list)) ends[c] = list = new List<Way>();
                list.Add(way);
            }
            var used = new HashSet<PieceKey>();
            List<Way> Next(TrackPose exit, PieceKey self)
            {
                var found = new List<Way>();
                var (cx, cz) = Cell(exit);
                for (var dx = -1; dx <= 1; dx++)
                    for (var dz = -1; dz <= 1; dz++)
                        if (ends.TryGetValue((cx + dx, cz + dz), out var list))
                            found.AddRange(list.Where(w => w.Layout.Piece.Key != self && !used.Contains(w.Layout.Piece.Key) && w.Layout.Piece.IsRoad == layouts[0].Piece.IsRoad && Meet(exit, w.EntryOutward)));
                return found;
            }
            Way Best(List<Way> ways) => ways.OrderByDescending(w => Next(w.ExitOutward, w.Layout.Piece.Key).Count > 0).ThenBy(w => w.Path).First();

            var at = 0.0;
            while (true)
            {
                var left = layouts.Where(l => !used.Contains(l.Piece.Key)).ToList();
                if (left.Count == 0) break;
                // Start at an open end of the pieces left (west to east where there is a choice); none = a loop, start anywhere.
                var open = left.SelectMany(WaysOf).Where(w => Next(w.EntryOutward, w.Layout.Piece.Key).Count == 0).ToList();
                var starts = open.Where(w => Next(w.ExitOutward, w.Layout.Piece.Key).Count > 0).ToList();
                if (starts.Count == 0) starts = open.Count > 0 ? open : left.SelectMany(WaysOf).ToList();
                var way = starts.OrderBy(w => w.Path).ThenBy(w => w.EntryOutward.TileX * (double)TrackGeometry.TileSize + w.EntryOutward.P.X).First();
                var run = new Run();
                while (way != null)
                {
                    var key = way.Layout.Piece.Key;
                    used.Add(key);
                    var places = way.Places().ToList();
                    if (run.Points.Count > 0)
                    {
                        run.Joints.Add(at);
                        var step = places[0].Pose.P.Y - run.Points[run.Points.Count - 1].Height;
                        if (Math.Abs(step) > 0.01f) run.Steps.Add((at, step));
                    }
                    run.Pieces.Add(key);
                    foreach (var (d, pose) in places)
                        run.Points.Add(new Point { Along = at + d, Height = pose.P.Y, Piece = key, Pose = pose });
                    at = run.To;
                    var next = Next(way.ExitOutward, key);
                    way = next.Count == 0 ? null : Best(next);
                }
                AddGrades(run);
                profile.Runs.Add(run);
                at += gap;
            }
            return profile;
        }

        static (long, long) Cell(in TrackPose p) =>
            ((long)Math.Floor((p.TileX * (double)TrackGeometry.TileSize + p.P.X) / 4), (long)Math.Floor((p.TileZ * (double)TrackGeometry.TileSize + p.P.Z) / 4));

        /// <summary>Points of the same grade (within 0.02 %) together; height steps at joints are not a grade.</summary>
        static void AddGrades(Run run)
        {
            for (var i = 0; i + 1 < run.Points.Count; i++)
            {
                var a = run.Points[i];
                var b = run.Points[i + 1];
                if (b.Along - a.Along < 1e-4) continue;
                var g = new Grade { From = a.Along, To = b.Along, HeightFrom = a.Height, HeightTo = b.Height };
                if (run.Grades.Count > 0)
                {
                    var last = run.Grades[run.Grades.Count - 1];
                    if (Math.Abs(last.Percent - g.Percent) < 0.02 && Math.Abs(last.HeightTo - g.HeightFrom) < 0.02)
                    {
                        last.To = g.To;
                        last.HeightTo = g.HeightTo;
                        run.Grades[run.Grades.Count - 1] = last;
                        continue;
                    }
                }
                run.Grades.Add(g);
            }
        }

        /// <summary>The place at a distance on the chart; null between runs and past the ends.</summary>
        public Point? At(double along, out Grade grade)
        {
            grade = default;
            foreach (var run in Runs)
            {
                if (along < run.From || along > run.To) continue;
                for (var i = 0; i + 1 < run.Points.Count; i++)
                {
                    var a = run.Points[i];
                    var b = run.Points[i + 1];
                    if (along > b.Along || b.Along - a.Along < 1e-6) continue;
                    var t = (float)((along - a.Along) / (b.Along - a.Along));
                    var pose = a.Pose;
                    pose.P += TrackGeometry.Delta(a.Pose, b.Pose) * t;
                    grade = run.Grades.FirstOrDefault(g => along >= g.From - 1e-6 && along <= g.To + 1e-6);
                    return new Point { Along = along, Height = a.Height + (b.Height - a.Height) * t, Piece = b.Piece, Pose = TrackGeometry.Normalize(pose) };
                }
            }
            return null;
        }

        /// <summary>The plain pieces (one path) joined to a piece, both ways, up to a switch, a crossing or an open end; the piece
        /// itself included. tile = the pieces of a tile as they are now.</summary>
        public static List<PieceKey> ConnectedRun(TrackPiece start, Func<int, int, IEnumerable<TrackPiece>> tile, TsectionCatalog catalog, int most = 20000)
        {
            var found = new List<PieceKey> { start.Key };
            var known = new HashSet<PieceKey>(found);
            var loaded = new Dictionary<(int, int), List<PieceLayout>>();
            List<PieceLayout> Tile(int x, int z)
            {
                if (!loaded.TryGetValue((x, z), out var list))
                    loaded[(x, z)] = list = tile(x, z).Where(p => p != null && p.IsRoad == start.IsRoad).Select(p => TrackPieces.Layout(p, catalog)).Where(l => l.Problem == null && l.Paths.Count == 1 && l.Paths[0].Count > 0).ToList();
                return list;
            }
            var layout = TrackPieces.Layout(start, catalog);
            if (layout.Problem != null || layout.Paths.Count != 1 || layout.Paths[0].Count == 0) return found;
            foreach (var first in WaysOf(layout).ToList())
            {
                var way = first;
                while (way != null && found.Count < most)
                {
                    var exit = way.ExitOutward;
                    Way next = null;
                    // A piece can stand in the .w file of a neighbour tile.
                    for (var x = exit.TileX - 1; x <= exit.TileX + 1 && next == null; x++)
                        for (var z = exit.TileZ - 1; z <= exit.TileZ + 1 && next == null; z++)
                            next = Tile(x, z).Where(l => !known.Contains(l.Piece.Key)).SelectMany(WaysOf).FirstOrDefault(w => Meet(exit, w.EntryOutward));
                    if (next != null && known.Add(next.Layout.Piece.Key)) found.Add(next.Layout.Piece.Key);
                    way = next;
                }
            }
            return found;
        }
    }
}
