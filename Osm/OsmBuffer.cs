// ORE - Other Route Editor
// File: Osm/OsmBuffer.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-27 14:12 UTC  EXPERIMENTAL-OSM. User: a map line beside track that is there may only be placed a little off, keep 25 m. What counts as
//                         laid already, the free part of a line and of a branch, and the way over from the track to a map line beside it.

using System;
using System.Collections.Generic;
using System.Linq;

namespace ORE.Osm
{
    /// <summary>The track that is there, against the map's lines: a line that runs beside it within the distance counts as laid.</summary>
    public sealed class OsmBuffer
    {
        const double SameTrack = 2.5, Reach = 4, Parallel = 0.2;
        readonly List<(MapPoint At, double Heading)> there;

        /// <summary>Distance (m) in which a line beside track is taken for that track.</summary>
        public double Metres { get; }

        /// <summary>there = places on the middle of the track, every few metres.</summary>
        public OsmBuffer(IEnumerable<(MapPoint At, double Heading)> there, double metres) { this.there = there.ToList(); Metres = Math.Max(SameTrack, metres); }

        /// <summary>True when track runs along the line there; track that only crosses does not count.</summary>
        public bool Laid(FittedLine line, int i)
        {
            var p = line.Points[i]; var heading = line.Heading(i); double sin = Math.Sin(heading), cos = Math.Cos(heading), box = Metres + Reach;
            foreach (var (at, way) in there)
            {
                double e = at.E - p.E, n = at.N - p.N;
                if (Math.Abs(e) >= box || Math.Abs(n) >= box) continue;
                if (Math.Abs(e * cos - n * sin) < Metres && Math.Abs(e * sin + n * cos) < Reach && Math.Abs(Math.Sin(way - heading)) < Parallel) return true;
            }
            return false;
        }

        /// <summary>The part without track around a point, in the point's tile; null when there is track at the point.</summary>
        public (int From, int To)? Free(OsmTrack track, int index, double most)
        {
            var line = track.Line;
            if (Laid(line, index)) return null;
            var (from, to) = OsmTracks.InTile(track, index, most);
            var a = index; while (a > from && !Laid(line, a - 1)) a--;
            var b = index; while (b < to && !Laid(line, b + 1)) b++;
            return (a, b);
        }

        /// <summary>What can be laid of a switch's branch. Problem is set when there is nothing.</summary>
        public struct BranchPart { public int Stop; public bool MeetsTrack, ToSwitch; public string Problem; }

        static OsmTrack OtherAt(OsmSwitch s, OsmTrack track) => s == null ? null : s.Through == track ? s.Branch : s.Through;

        /// <summary>
        /// The branch from its switch on. Near the switch it has to be beside the through line; it only counts as a line of its own when it goes
        /// further away than the distance, or over to another line. clear = metres the switch itself needs.
        /// </summary>
        public BranchPart Branch(OsmSwitch s, double clear, double most)
        {
            var branch = s.Branch; var line = branch.Line; var forward = branch.From == s; var way = forward ? 1 : -1;
            int begin = forward ? 0 : line.Points.Length - 1, last = line.Points.Length - 1 - begin, limit = (int)(most / line.Step), need = (int)Math.Ceiling(clear / line.Step);
            var farSwitch = forward ? branch.To : branch.From; var farTrack = OtherAt(farSwitch, branch);
            bool Beside(OsmTrack other, int i, int times = 1) => other != null && other.Line.Nearest(line.Points[i]).Off < Metres * times;
            // Beside the through line.
            var at = begin; var beside = true;
            while (true)
            {
                var near = Beside(s.Through, at);
                if (!near && Math.Abs(at - begin) >= need) break;
                beside &= near;
                if (at == last)
                    return beside && (farTrack == null || farTrack == s.Through)
                        ? new BranchPart { Problem = "The branch stays within " + Metres.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " m of the track all the way" }
                        : new BranchPart { Stop = last, ToSwitch = farSwitch != null };
                at += way;
            }
            // The through track may lie the distance away on the branch's side, so up to twice as far track beside the branch can still be that
            // one. Where the branch gets there with track still beside it, that is the branch's own.
            var run = at;
            while (at != last && Beside(s.Through, at, 2)) { if (!Laid(line, at)) run = at + way; at += way; }
            if (Laid(line, at)) return new BranchPart { Stop = run, MeetsTrack = true };
            // On its own, to the next track or the end of the tile.
            var tile = line.Points[at];
            while (at != last && Math.Abs(at - begin) < limit && line.Points[at + way].TileX == tile.TileX && line.Points[at + way].TileZ == tile.TileZ)
            {
                if (Laid(line, at + way))
                {
                    var i = at + way;
                    while (i != last && Beside(farTrack, i, 2)) i += way;
                    return i == last && farSwitch != null ? new BranchPart { Stop = last, ToSwitch = true } : new BranchPart { Stop = at, MeetsTrack = true };
                }
                at += way;
            }
            return new BranchPart { Stop = at, ToSwitch = at == last && farSwitch != null };
        }

        /// <summary>
        /// Lead the spikes over from track that lies beside the map's line: moved by the whole distance at that end, less and less further on.
        /// start / end = from the line to the track there (null: nothing to meet); before = metres between the start and the first spike.
        /// </summary>
        public static void LeadOver(List<OsmSpike> spikes, MapPoint? start, MapPoint? end, double before = 0)
        {
            if (spikes.Count == 0) return;
            var along = new double[spikes.Count]; along[0] = before;
            for (var i = 1; i < spikes.Count; i++) along[i] = along[i - 1] + spikes[i].At.DistanceTo(spikes[i - 1].At);
            var total = along[spikes.Count - 1];
            for (var i = 0; i < spikes.Count; i++)
            {
                var s = spikes[i]; double cos = Math.Cos(s.Heading), sin = Math.Sin(s.Heading), move = 0, slope = 0;
                void Part(MapPoint? off, double from, int sign)
                {
                    if (off == null) return;
                    var side = off.Value.E * cos - off.Value.N * sin;
                    // Long enough for curves of about 800 m radius.
                    var length = Math.Min(Math.Max(1, total), Math.Max(100, Math.Sqrt(6 * 800 * off.Value.Length)));
                    var u = from / length;
                    if (u >= 1) return;
                    move += side * (1 - u * u * (3 - 2 * u));
                    slope -= sign * side * 6 * u * (1 - u) / length;
                }
                Part(start, along[i], 1); Part(end, total - along[i], -1);
                s.At += new MapPoint(cos * move, -sin * move); s.Heading += Math.Atan(slope);
                spikes[i] = s;
            }
        }
    }
}
