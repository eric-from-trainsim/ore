// ORE - Other Route Editor
// File: TrackDb/TrackSnap.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-18 13:50 UTC  Created (P3 track laying). Piece ends and end-to-end snapping:
//                           Ends()      every end of a piece layout, facing outward (away from the piece)
//                           OpenEnds()  ends of a set of pieces that no other end meets within the join gap; this
//                                       covers TDB end nodes, open junction pins and pieces not in the database alike
//                           Nearest()   the open end nearest a place (horizontal distance), track or road only
//                           Solve()     the pose that puts end N of a new piece exactly on a target end, facing
//                                       away from it, with the target's grade (or level).
//                                       Solved numerically on the real
//                                       layout, so the .w QDirection conventions can't be got wrong.
//                           MstsRotation() heading / pitch / roll in degrees -> .w QDirection quaternion, the same
//                                       conversion the editor uses for placed objects.
//   2026-12-18 14:11 UTC  Components(): which pieces are connected (ends meeting within the join gap), so laying a piece that
//                         joins two ends of one network can warn about a loop (user: loops allowed, warned).
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-25 23:32 UTC  User: some track ends had no post. OpenEnds: an end is only met by one that faces it (30 degrees, the most Rebuild
//                         TDB can join), not by any end lying there. BestPair: which end of a moved piece joins which open end (user: the far end
//                         did not snap): ends that came closer in the move go before the joint the piece came from.
//   2026-12-27 00:37 UTC  User: X looks in all three dimensions. NearestPair: the open end nearest an end of a piece, height included.
//   2026-12-29 05:16 UTC  User: double-track pieces. SameSide: the ends of a piece that lie side by side; PlainTrack: only tracks beside each other, no junction.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;

namespace ORE.TrackDb
{
    /// <summary>One end of a track piece. Outward faces away from the piece (the way new track would leave it).</summary>
    public struct PieceEnd
    {
        public PieceKey Piece;
        public int End;
        public TrackPose Outward;
        public bool IsRoad;
        /// <summary>True when the end belongs to a junction (two or more paths start there).</summary>
        public bool AtJunction;
        public override string ToString() => Piece + " end " + End;
    }

    /// <summary>Result of Solve: where the new piece goes.</summary>
    public struct SnapPose
    {
        public int TileX, TileZ;
        public Vector3 Position;
        /// <summary>Heading (compass degrees, clockwise), pitch and roll in degrees, as the editor's PlacePose.</summary>
        public Vector3 Hpr;
        /// <summary>The attached end after solving, and how far off it ended (metres, degrees), for the log.</summary>
        public float ErrorM, ErrorDeg;
    }

    public static class TrackSnap
    {
        /// <summary>.w QDirection for heading/pitch/roll in degrees (same as the editor's QDirectionOf).</summary>
        public static Quaternion MstsRotation(Vector3 hprDeg)
        {
            var r = hprDeg * (float)(Math.PI / 180);
            var q = Quaternion.CreateFromYawPitchRoll(-r.X, r.Y, r.Z);
            return new Quaternion(q.X, q.Y, -q.Z, q.W);
        }

        /// <summary>Every end of a layout, outward. A junction's shared start is listed once.</summary>
        public static List<PieceEnd> Ends(PieceLayout layout)
        {
            var result = new List<PieceEnd>();
            if (layout?.Piece == null) return result;
            var seen = new HashSet<int>();
            var junctionEnds = new HashSet<int>(layout.Junctions.Select(j => j.End));
            foreach (var path in layout.Paths)
            {
                if (path.Count == 0) continue;
                var first = path[0];
                var last = path[path.Count - 1];
                if (seen.Add(first.EndFrom))
                    result.Add(new PieceEnd { Piece = layout.Piece.Key, End = first.EndFrom, Outward = TrackGeometry.Reverse(first.Start), IsRoad = layout.Piece.IsRoad, AtJunction = junctionEnds.Contains(first.EndFrom) });
                if (seen.Add(last.EndTo))
                    result.Add(new PieceEnd { Piece = layout.Piece.Key, End = last.EndTo, Outward = last.End, IsRoad = layout.Piece.IsRoad, AtJunction = junctionEnds.Contains(last.EndTo) });
            }
            return result;
        }

        static (long, long) Cell(in TrackPose p, float size) =>
            ((long)Math.Floor((p.TileX * (double)TrackGeometry.TileSize + p.P.X) / size), (long)Math.Floor((p.TileZ * (double)TrackGeometry.TileSize + p.P.Z) / size));

        /// <summary>The ends of a piece on the same side as one of them, that one first: a double-track piece has two on each side.</summary>
        public static List<PieceEnd> SameSide(IList<PieceEnd> ends, PieceEnd end) => ends.Where(e => e.End == end.End).Concat(ends.Where(e => e.End != end.End && Beside(e, end))).ToList();

        static bool Beside(in PieceEnd a, in PieceEnd b) => Math.Abs(TrackGeometry.HeadingDifference(a.Outward.AY, b.Outward.AY)) < 0.035f
            && Math.Abs(Vector3.Dot(TrackGeometry.Delta(a.Outward, b.Outward), TrackGeometry.Forward(a.Outward))) < 0.5f;

        /// <summary>One track, or several that run beside each other from one side of the piece to the other: no junction, no crossing.</summary>
        public static bool PlainTrack(PieceLayout layout)
        {
            if (layout?.Piece == null || layout.Problem != null || layout.Paths.Count == 0 || layout.Junctions.Count > 0 || layout.Paths.Any(p => p.Count == 0)) return false;
            var ends = Ends(layout);
            if (ends.Count != 2 * layout.Paths.Count) return false;
            for (var i = 2; i < ends.Count; i += 2)
                if (!(Beside(ends[i], ends[0]) && Beside(ends[i + 1], ends[1])) && !(Beside(ends[i], ends[1]) && Beside(ends[i + 1], ends[0]))) return false;
            return true;
        }

        /// <summary>Do two ends point at each other within maxTurn degrees?</summary>
        public static bool Facing(in PieceEnd a, in PieceEnd b, float maxTurn) =>
            Math.Abs(TrackGeometry.HeadingDifference(a.Outward.AY, b.Outward.AY + MathHelper.Pi)) <= MathHelper.ToRadians(maxTurn);

        /// <summary>
        /// The end of a moved piece (index into ends) and the open end it should join. before = the same ends before the move.
        /// Within radius, a pair that came closer in the move goes first (else the joint the piece was just dragged from keeps
        /// winning), then one that faces, then the nearest. distance = horizontal distance of the pair, or of the nearest pair
        /// when none is within radius. False when there is no open end of the kind at all.
        /// </summary>
        public static bool BestPair(IList<PieceEnd> ends, IList<PieceEnd> before, IEnumerable<PieceEnd> open, float radius, bool road, out int end, out PieceEnd target, out float distance)
        {
            end = -1;
            target = default;
            distance = float.MaxValue;
            var bestRank = int.MaxValue;
            foreach (var o in open)
            {
                if (o.IsRoad != road) continue;
                for (var k = 0; k < ends.Count; k++)
                {
                    var h = Flat(ends[k], o);
                    var rank = 4;
                    if (h <= radius)
                    {
                        var closer = before == null || k >= before.Count || h < Flat(before[k], o) - 0.01f;
                        rank = (closer ? 0 : 2) + (Facing(ends[k], o, 90) ? 0 : 1);
                    }
                    if (rank > bestRank || rank == bestRank && h >= distance) continue;
                    bestRank = rank;
                    distance = h;
                    end = k;
                    target = o;
                }
            }
            return end >= 0;
        }

        /// <summary>
        /// The end of a piece (index into ends) and the open end nearest to it, height included, so track on a bridge does not take the
        /// place of the track beside the piece. radius limits the distance; with flatRadius only its horizontal part (a piece that
        /// is to be tilted onto a higher or lower end). notEnd and notOpen are left out (-1 / null = none). False when none is in reach.
        /// </summary>
        public static bool NearestPair(IList<PieceEnd> ends, IEnumerable<PieceEnd> open, float radius, bool road, int notEnd, PieceEnd? notOpen, bool flatRadius, out int end, out PieceEnd target)
        {
            end = -1;
            target = default;
            var best = float.MaxValue;
            foreach (var o in open)
            {
                if (o.IsRoad != road || notOpen.HasValue && o.Piece.Equals(notOpen.Value.Piece) && o.End == notOpen.Value.End) continue;
                for (var k = 0; k < ends.Count; k++)
                {
                    if (k == notEnd) continue;
                    var d = TrackGeometry.Distance(ends[k].Outward, o.Outward);
                    if (d >= best || (flatRadius ? Flat(ends[k], o) : d) >= radius) continue;
                    best = d;
                    end = k;
                    target = o;
                }
            }
            return end >= 0;
        }

        static float Flat(in PieceEnd a, in PieceEnd b)
        {
            var d = TrackGeometry.Delta(a.Outward, b.Outward);
            return (float)Math.Sqrt(d.X * d.X + d.Z * d.Z);
        }

        /// <summary>Ends that no other end meets: within gap metres (horizontal and vertical) and facing it within maxTurn degrees.</summary>
        public static List<PieceEnd> OpenEnds(IEnumerable<PieceLayout> layouts, float gap = 0.19f, float maxTurn = 30f)
        {
            var all = layouts.Where(l => l != null && l.Problem == null).SelectMany(Ends).ToList();
            var cells = new Dictionary<(long, long), List<int>>();
            const float size = 4f;
            for (var i = 0; i < all.Count; i++)
            {
                var c = Cell(all[i].Outward, size);
                if (!cells.TryGetValue(c, out var list)) cells[c] = list = new List<int>();
                list.Add(i);
            }
            var result = new List<PieceEnd>();
            for (var i = 0; i < all.Count; i++)
            {
                var (cx, cz) = Cell(all[i].Outward, size);
                var met = false;
                for (var dx = -1; dx <= 1 && !met; dx++)
                    for (var dz = -1; dz <= 1 && !met; dz++)
                        if (cells.TryGetValue((cx + dx, cz + dz), out var list))
                            foreach (var j in list)
                            {
                                if (j == i || all[j].IsRoad != all[i].IsRoad) continue;
                                if (all[j].Piece == all[i].Piece && all[j].End == all[i].End) continue;
                                if (TrackGeometry.Distance(all[i].Outward, all[j].Outward) <= gap && Facing(all[i], all[j], maxTurn)) { met = true; break; }
                            }
                if (!met) result.Add(all[i]);
            }
            return result;
        }

        /// <summary>Connected groups of pieces: ends of the same kind meeting within gap join their pieces. Piece -> group number.</summary>
        public static Dictionary<PieceKey, int> Components(IEnumerable<PieceLayout> layouts, float gap = 0.19f)
        {
            var all = layouts.Where(l => l != null && l.Problem == null).SelectMany(Ends).ToList();
            var parent = new Dictionary<PieceKey, PieceKey>();
            PieceKey Find(PieceKey k)
            {
                while (!parent[k].Equals(k)) { parent[k] = parent[parent[k]]; k = parent[k]; }
                return k;
            }
            foreach (var e in all) if (!parent.ContainsKey(e.Piece)) parent[e.Piece] = e.Piece;
            const float size = 4f;
            var cells = new Dictionary<(long, long), List<int>>();
            for (var i = 0; i < all.Count; i++)
            {
                var c = Cell(all[i].Outward, size);
                if (!cells.TryGetValue(c, out var list)) cells[c] = list = new List<int>();
                list.Add(i);
            }
            for (var i = 0; i < all.Count; i++)
            {
                var (cx, cz) = Cell(all[i].Outward, size);
                for (var dx = -1; dx <= 1; dx++)
                    for (var dz = -1; dz <= 1; dz++)
                        if (cells.TryGetValue((cx + dx, cz + dz), out var list))
                            foreach (var j in list)
                            {
                                if (j <= i || all[j].IsRoad != all[i].IsRoad || all[j].Piece.Equals(all[i].Piece)) continue;
                                if (TrackGeometry.Distance(all[i].Outward, all[j].Outward) > gap) continue;
                                var a = Find(all[i].Piece);
                                var b = Find(all[j].Piece);
                                if (!a.Equals(b)) parent[a] = b;
                            }
            }
            var groups = new Dictionary<PieceKey, int>();
            var numbers = new Dictionary<PieceKey, int>();
            foreach (var k in parent.Keys.ToList())
            {
                var root = Find(k);
                if (!numbers.TryGetValue(root, out var n)) numbers[root] = n = numbers.Count;
                groups[k] = n;
            }
            return groups;
        }

        /// <summary>The open end nearest place within radius (horizontal distance), of the same kind (track or road).</summary>
        public static PieceEnd? Nearest(IEnumerable<PieceEnd> ends, in TrackPose place, float radius, bool road)
        {
            PieceEnd? best = null;
            var bestD = radius;
            foreach (var e in ends)
            {
                if (e.IsRoad != road) continue;
                var d = TrackGeometry.Delta(place, e.Outward);
                var h = (float)Math.Sqrt(d.X * d.X + d.Z * d.Z);
                if (h <= bestD) { bestD = h; best = e; }
            }
            return best;
        }

        /// <summary>How many distinct ends a piece has (what X cycles through).</summary>
        public static int EndCount(TrackPiece proto, TsectionCatalog catalog)
        {
            var piece = Copy(proto, 0, 0, Vector3.Zero, Vector3.Zero);
            return Ends(TrackPieces.Layout(piece, catalog)).Count;
        }

        static TrackPiece Copy(TrackPiece proto, int tileX, int tileZ, Vector3 position, Vector3 hprDeg)
        {
            var piece = new TrackPiece
            {
                Key = new PieceKey(tileX, tileZ, -1),
                FileName = proto.FileName,
                ShapeIndex = proto.ShapeIndex,
                IsDynamic = proto.IsDynamic,
                IsRoad = proto.IsRoad,
                Position = position,
                Rotation = MstsRotation(hprDeg),
            };
            piece.DynamicSections.AddRange(proto.DynamicSections);
            return piece;
        }

        /// <summary>The end (by index into Ends) of proto placed at tile/position/hpr, facing into the piece.</summary>
        static bool InwardEnd(TrackPiece proto, TsectionCatalog catalog, int tileX, int tileZ, Vector3 position, Vector3 hpr, int endIndex, out TrackPose inward)
        {
            inward = default;
            var layout = TrackPieces.Layout(Copy(proto, tileX, tileZ, position, hpr), catalog);
            if (layout.Problem != null) return false;
            var ends = Ends(layout);
            if (ends.Count == 0) return false;
            inward = TrackGeometry.Reverse(ends[((endIndex % ends.Count) + ends.Count) % ends.Count].Outward);
            return true;
        }

        /// <summary>Pitch (radians, MSTS AX convention) of a grade: AX = -asin(rise per metre along).</summary>
        static float Wrap(float a) => MathHelper.WrapAngle(a);

        /// <summary>
        /// Pose that puts end endIndex of proto on target, facing away from it (along target.Outward). With matchGrade
        /// the piece takes the target's grade; without, it is level (gradeAx = 0) unless a grade is given.
        /// </summary>
        public static bool Solve(TrackPiece proto, TsectionCatalog catalog, int endIndex, in TrackPose target, bool matchGrade, out SnapPose result, float? gradeAx = null)
        {
            result = default;
            var wantAy = target.AY;
            var wantAx = gradeAx ?? (matchGrade ? target.AX : 0f);
            var hpr = Vector3.Zero;
            var tileX = target.TileX;
            var tileZ = target.TileZ;
            var position = Vector3.Zero;
            // Heading and pitch: a few Newton steps with finite differences on the real layout.
            for (var iteration = 0; iteration < 6; iteration++)
            {
                if (!InwardEnd(proto, catalog, tileX, tileZ, position, hpr, endIndex, out var e)) return false;
                var dAy = Wrap(wantAy - e.AY);
                var dAx = Wrap(wantAx - e.AX);
                if (Math.Abs(dAy) < 1e-6 && Math.Abs(dAx) < 1e-6) break;
                const float h = 0.001f;   // degrees
                if (!InwardEnd(proto, catalog, tileX, tileZ, position, hpr + new Vector3(h, 0, 0), endIndex, out var eh)) return false;
                if (!InwardEnd(proto, catalog, tileX, tileZ, position, hpr + new Vector3(0, h, 0), endIndex, out var ep)) return false;
                // Jacobian of (AY, AX) by (heading deg, pitch deg).
                var a11 = Wrap(eh.AY - e.AY) / h; var a21 = Wrap(eh.AX - e.AX) / h;
                var a12 = Wrap(ep.AY - e.AY) / h; var a22 = Wrap(ep.AX - e.AX) / h;
                var det = a11 * a22 - a12 * a21;
                if (Math.Abs(det) < 1e-12)
                {
                    // Only the heading can be solved (e.g. a vertical end); fall back to heading alone.
                    if (Math.Abs(a11) < 1e-12) return false;
                    hpr.X += dAy / a11;
                }
                else
                {
                    hpr.X += (a22 * dAy - a12 * dAx) / det;
                    hpr.Y += (-a21 * dAy + a11 * dAx) / det;
                }
                hpr.X = (hpr.X % 360f + 360f) % 360f;
            }
            // Position: move the piece so the end sits on the target.
            if (!InwardEnd(proto, catalog, tileX, tileZ, position, hpr, endIndex, out var placed)) return false;
            var shift = TrackGeometry.Delta(placed, target);
            var at = TrackGeometry.Normalize(new TrackPose(tileX, tileZ, position + shift, 0, 0, 0));
            if (!InwardEnd(proto, catalog, at.TileX, at.TileZ, at.P, hpr, endIndex, out var check)) return false;
            result = new SnapPose
            {
                TileX = at.TileX,
                TileZ = at.TileZ,
                Position = at.P,
                Hpr = hpr,
                ErrorM = TrackGeometry.Distance(check, target),
                ErrorDeg = MathHelper.ToDegrees(Math.Abs(Wrap(check.AY - wantAy)) + Math.Abs(Wrap(check.AX - wantAx))),
            };
            return true;
        }

        /// <summary>The tiles a placed piece touches (its section ends and midpoints).</summary>
        public static HashSet<(int, int)> TilesTouched(PieceLayout layout)
        {
            var tiles = new HashSet<(int, int)>();
            foreach (var s in layout.Segments)
            {
                tiles.Add((s.Start.TileX, s.Start.TileZ));
                tiles.Add((s.End.TileX, s.End.TileZ));
                var length = s.Length;
                for (var d = 5f; d < length; d += 5f)
                {
                    var p = TrackGeometry.Advance(s.Start, s.Geom, d);
                    tiles.Add((p.TileX, p.TileZ));
                }
            }
            return tiles;
        }
    }
}
