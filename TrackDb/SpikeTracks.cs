// ORE - Other Route Editor
// File: TrackDb/SpikeTracks.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-27 02:34 UTC  Created (user). Beside: a second track along a spike path, left or right of it at the track spacing. Follow: the
//                         spikes of a stored path go to where its track lies now (moved, graded or laid on the ground after it was built).
//   2026-12-27 02:57 UTC  Follow turns the kept direction of a spike with its track.
//   2026-12-29 06:00 UTC  User: Smooth curve and Straighten track take all tracks of a path. Alongside: the pieces of its other tracks beside the given ones.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;

namespace ORE.TrackDb
{
    public static class SpikeTracks
    {
        /// <summary>The tightest curve a track beside a path may get, metres.</summary>
        public const float TightestRadius = 10;

        /// <summary>The place offset metres to the right (negative = left) of a pose, level with it.</summary>
        public static TrackPose Aside(TrackPose pose, float offset)
        {
            pose.P += new Vector3((float)Math.Cos(pose.AY), 0, -(float)Math.Sin(pose.AY)) * offset;
            return TrackGeometry.Normalize(pose);
        }

        static float turnsRight;
        /// <summary>1 when a curve with a positive angle turns to the right of the way it is followed, else -1.</summary>
        static float TurnsRight
        {
            get
            {
                if (turnsRight == 0)
                {
                    var end = TrackGeometry.Advance(new TrackPose(0, 0, Vector3.Zero, 0, 0, 0), DynSection.Arc(0.1f, 10).Geom(0));
                    turnsRight = end.P.X > 0 ? 1 : -1;
                }
                return turnsRight;
            }
        }

        /// <summary>Track parallel to a path: curves on the same centres, level with the path all along. Each piece of the path gets its own
        /// piece or pieces, which start exactly beside it, so nothing adds up over a long path. Null with a reason when it can't be made.</summary>
        public static List<DynObjectPlan> Beside(IList<DynObjectPlan> path, float offset, TsectionCatalog catalog, bool road, out string problem)
        {
            problem = null;
            var result = new List<DynObjectPlan>();
            foreach (var piece in path)
            {
                var from = piece.Layout.Paths[0][0].Start;
                var sections = new List<DynSection>();
                foreach (var s in piece.Sections)
                {
                    if (!s.Curve) { sections.Add(s); continue; }
                    var radius = s.R - offset * Math.Sign(s.A) * TurnsRight;
                    if (radius < TightestRadius)
                    {
                        problem = string.Format(System.Globalization.CultureInfo.InvariantCulture, "the track on the {0} would lie inside a curve of {1:0} m radius: use fewer tracks, a smaller track spacing or a wider curve",
                            offset > 0 ? "right" : "left", s.R);
                        return null;
                    }
                    sections.Add(DynSection.Arc(s.A, radius));
                }
                var length = sections.Sum(s => s.Length);
                if (length < 1e-3f) continue;
                var rise = TrackGeometry.Delta(from, piece.End).Y / length;
                // A dynamic track is flat and tilted as a whole, so in a curve the rise along it is not even: aimed until the end has the
                // height of the path there.
                var to = Aside(piece.End, offset);
                List<DynObjectPlan> parts = null;
                for (var attempt = 0; attempt < 6; attempt++)
                {
                    parts = DynamicTrackPlan.Split(Aside(from, offset), sections.Select(s => (s, rise)).ToList(), catalog, road, out problem);
                    if (parts == null || parts.Count == 0) return null;
                    var miss = TrackGeometry.Delta(parts[parts.Count - 1].End, to).Y;
                    var ahead = Vector3.Dot(TrackGeometry.Delta(from, piece.End), new Vector3((float)Math.Sin(from.AY), 0, (float)Math.Cos(from.AY)));
                    if (Math.Abs(miss) < 0.0005f || Math.Abs(ahead) < length / 4) break;
                    rise += miss / ahead;
                }
                result.AddRange(parts);
            }
            return result;
        }

        /// <summary>The pieces of a path with several tracks that lie beside the chosen ones: the same stretch of every track. Indexes into
        /// pieces, the chosen ones among them.</summary>
        public static HashSet<int> Alongside(IList<PieceLayout> pieces, IEnumerable<int> chosen)
        {
            var usable = Enumerable.Range(0, pieces.Count).Where(i => Usable(pieces[i])).ToList();
            var length = pieces.Select(p => Usable(p) ? p.Paths[0].Sum(s => s.Length) : 0).ToList();
            var middle = pieces.Select((p, i) => Usable(p) ? Middle(p, length[i]) : default).ToList();
            var result = new HashSet<int>(chosen.Where(i => Usable(pieces[i])));
            var work = new Queue<int>(result);
            // The middle of one lies beside the other, not before or after it.
            bool Beside(int a, int b)
            {
                var on = Nearest(pieces[a], middle[b]);
                var along = pieces[a].Paths[0].Take(on.Section).Sum(s => s.Length) + on.Along;
                return along > 0.01f && along < length[a] - 0.01f;
            }
            while (work.Count > 0)
            {
                var a = work.Dequeue();
                foreach (var b in usable)
                {
                    if (result.Contains(b)) continue;
                    if (TrackGeometry.Distance(middle[a], middle[b]) > 2100 || !(length[a] >= length[b] ? Beside(a, b) : Beside(b, a))) continue;
                    result.Add(b);
                    work.Enqueue(b);
                }
            }
            return result;
        }

        static TrackPose Middle(PieceLayout layout, float length)
        {
            var rest = length / 2;
            foreach (var s in layout.Paths[0])
            {
                if (rest <= s.Length) return TrackGeometry.Advance(s.Start, s.Geom, rest);
                rest -= s.Length;
            }
            return layout.Paths[0][layout.Paths[0].Count - 1].End;
        }

        // ------------------------------------------------------------------ spikes on track that was moved

        /// <summary>Nearest place on a piece from above: its section, the distance along that section and how far off it is.</summary>
        static (int Section, float Along, float Off) Nearest(PieceLayout layout, TrackPose place)
        {
            var best = (Section: 0, Along: 0f, Off: float.MaxValue);
            var path = layout.Paths[0];
            float OffAt(int i, float along)
            {
                var d = TrackGeometry.Delta(TrackGeometry.Advance(path[i].Start, path[i].Geom, along), place);
                return (float)Math.Sqrt(d.X * d.X + d.Z * d.Z);
            }
            for (var i = 0; i < path.Count; i++)
            {
                var length = path[i].Length;
                var steps = Math.Max(1, (int)Math.Ceiling(length / 5));
                var near = 0f;
                var off = float.MaxValue;
                for (var k = 0; k <= steps; k++)
                {
                    var h = OffAt(i, length * k / steps);
                    if (h < off) { off = h; near = length * k / steps; }
                }
                for (var step = length / steps / 2; step > 0.0005f; step /= 2)
                    foreach (var along in new[] { near - step, near + step })
                    {
                        if (along < 0 || along > length) continue;
                        var h = OffAt(i, along);
                        if (h < off) { off = h; near = along; }
                    }
                if (off < best.Off) best = (i, near, off);
            }
            return best;
        }

        static TrackPose At(PieceLayout layout, int section, float along)
        {
            var s = layout.Paths[0][Math.Min(section, layout.Paths[0].Count - 1)];
            return TrackGeometry.Advance(s.Start, s.Geom, Math.Min(along, s.Length));
        }

        static bool Usable(PieceLayout layout) => layout != null && layout.Problem == null && layout.Paths.Count > 0 && layout.Paths[0].Count > 0;

        /// <summary>
        /// Spikes, start and end of a stored path are taken along to where its track is now. built = the path as it was laid, worked out
        /// from the spikes; now = the same pieces as they lie in the route (null = deleted), in the same order. A spike beside a deleted
        /// piece goes along with the nearest piece that is left. Returns the largest move in metres (0 = the track lies as it was built).
        /// </summary>
        public static float Follow(IList<DynObjectPlan> built, IList<PieceLayout> now, List<Spike> spikes, ref TrackPose? start, ref TrackPose? end)
        {
            var left = Enumerable.Range(0, Math.Min(built.Count, now.Count)).Where(i => Usable(now[i]) && Usable(built[i].Layout)).ToList();
            if (left.Count == 0) return 0;
            var largest = 0f;
            // Where a place of the built path is now, as a move.
            (Vector3 By, TrackPose Now, float Turn) MoveOf(TrackPose place)
            {
                var near = Enumerable.Range(0, built.Count).Where(i => Usable(built[i].Layout)).Select(i => (Piece: i, On: Nearest(built[i].Layout, place))).OrderBy(x => x.On.Off).First();
                var piece = near.Piece;
                var on = near.On;
                if (!left.Contains(piece))
                {
                    piece = left.OrderBy(i => Math.Abs(i - near.Piece)).First();
                    on = Nearest(built[piece].Layout, place);
                }
                var was = At(built[piece].Layout, on.Section, on.Along);
                var isNow = At(now[piece], on.Section, on.Along);
                return (TrackGeometry.Delta(was, isNow), isNow, TrackGeometry.HeadingDifference(was.AY, isNow.AY));
            }
            for (var i = 0; i < spikes.Count; i++)
            {
                var s = spikes[i];
                var (by, _, turn) = MoveOf(new TrackPose(s.TileX, s.TileZ, s.P, 0, 0, 0));
                if (by.Length() < 0.01f && Math.Abs(turn) < 1e-3f) continue;
                largest = Math.Max(largest, by.Length());
                var p = TrackGeometry.Normalize(new TrackPose(s.TileX, s.TileZ, s.P + by, 0, 0, 0));
                spikes[i] = new Spike { TileX = p.TileX, TileZ = p.TileZ, P = p.P, Heading = s.Heading + turn };
            }
            // The fixed ends keep their direction unless their own piece was turned.
            TrackPose? Fixed(TrackPose? pose, bool atEnd)
            {
                var own = atEnd ? built.Count - 1 : 0;
                if (!pose.HasValue || !left.Contains(own)) return pose;
                TrackPose Place(PieceLayout l) => atEnd ? l.Paths[0][l.Paths[0].Count - 1].End : l.Paths[0][0].Start;
                var was = Place(built[own].Layout);
                var isNow = Place(now[own]);
                var by = TrackGeometry.Delta(was, isNow);
                var turn = TrackGeometry.HeadingDifference(was.AY, isNow.AY);
                if (by.Length() < 0.01f && Math.Abs(turn) < 1e-3f) return pose;
                var p = pose.Value;
                p.P += by;
                p.AY = isNow.AY;
                p.AX = isNow.AX;
                return TrackGeometry.Normalize(p);
            }
            start = Fixed(start, false);
            end = Fixed(end, true);
            return largest;
        }

        /// <summary>The same for a path whose pieces can't be told apart any more (some were cut or replaced): each spike goes onto the nearest
        /// track of the path, when that is within reach metres seen from above.</summary>
        public static float FollowNearest(IList<PieceLayout> now, List<Spike> spikes, float reach)
        {
            var usable = now.Where(Usable).ToList();
            if (usable.Count == 0) return 0;
            var largest = 0f;
            for (var i = 0; i < spikes.Count; i++)
            {
                var place = new TrackPose(spikes[i].TileX, spikes[i].TileZ, spikes[i].P, 0, 0, 0);
                var (layout, on) = usable.Select(l => (l, Nearest(l, place))).OrderBy(x => x.Item2.Off).First();
                if (on.Off > reach) continue;
                var to = At(layout, on.Section, on.Along);
                var by = TrackGeometry.Distance(place, to);
                if (by < 0.01f) continue;
                largest = Math.Max(largest, by);
                spikes[i] = new Spike { TileX = to.TileX, TileZ = to.TileZ, P = to.P };
            }
            return largest;
        }
    }
}
