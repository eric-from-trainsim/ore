// ORE - Other Route Editor
// File: TrackDb/TrackOverlays.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-21 13:12 UTC  Created (user: Check TDB should find dynamic track overlays and leave them out of the TDB).
//                         TrackOverlays: <route>\ORE-overlays.txt, the dynamic tracks that only draw rails on top of other
//                         track (one "tileX tileZ UiD" per line). ORE keeps them out of the TDB / RDB like spike switch
//                         overlays: ReadRoute, Z, Alt+Z and the rebuilds leave them out. Find: dynamic tracks whose whole
//                         centre line runs along other track pieces (within OffLimit metres and AngleLimit degrees);
//                         newer pieces (higher UiD) are tested first, so of two dynamic tracks lying on each other only
//                         the newer one is an overlay.
//   2026-12-21 16:52 UTC  Backup named <file>.YYYYMMDD-HHMM.bak like the other ORE backups.
//   2026-12-23 11:16 UTC  User: backups go through BackupStore (Settings > Cleanup > Backup folder).
//   2026-12-23 11:31 UTC  T1: asks RouteAccess first (read-only route).
//   2026-12-26 14:17 UTC  User: track on top of track makes new nodes. FindDuplicates: pieces not in the database that lie exactly on track that is.
//   2026-12-26 15:45 UTC  FindDuplicates: dynamic track counts within 20 cm on request (for the salmon shading).
//   2026-12-28 17:23 UTC  Both searches tell how far they are (WorkProgress).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace ORE.TrackDb
{
    public sealed class TrackOverlays
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public const string FileName = "ORE-overlays.txt";
        /// <summary>A sample point counts as on other track within this distance of its centre line, metres.</summary>
        public const float OffLimit = 0.2f;
        /// <summary>... and when the headings differ by less than this, degrees.</summary>
        public const float AngleLimit = 2f;

        readonly HashSet<PieceKey> Keys = new HashSet<PieceKey>();
        public string FilePath { get; private set; }
        public bool Dirty { get; private set; }

        public bool Contains(PieceKey key)
        {
            lock (Keys) return Keys.Contains(key);
        }

        public bool Add(PieceKey key)
        {
            lock (Keys)
            {
                if (!Keys.Add(key)) return false;
                Dirty = true;
                return true;
            }
        }

        public bool Remove(PieceKey key)
        {
            lock (Keys)
            {
                if (!Keys.Remove(key)) return false;
                Dirty = true;
                return true;
            }
        }

        /// <summary>For undo snapshots.</summary>
        public HashSet<PieceKey> Copy()
        {
            lock (Keys) return new HashSet<PieceKey>(Keys);
        }

        public void Restore(HashSet<PieceKey> keys)
        {
            lock (Keys)
            {
                if (Keys.SetEquals(keys)) return;
                Keys.Clear();
                Keys.UnionWith(keys);
                Dirty = true;
            }
        }

        public static TrackOverlays Load(string routePath)
        {
            var r = new TrackOverlays { FilePath = Path.Combine(routePath, FileName) };
            var existing = Directory.Exists(routePath)
                ? Directory.GetFiles(routePath).FirstOrDefault(f => string.Equals(Path.GetFileName(f), FileName, StringComparison.OrdinalIgnoreCase))
                : null;
            if (existing == null) return r;
            r.FilePath = existing;
            foreach (var raw in File.ReadAllLines(existing))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                var v = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (v.Length < 3) continue;
                if (int.TryParse(v[0], NumberStyles.Integer, Inv, out var x) && int.TryParse(v[1], NumberStyles.Integer, Inv, out var z) && int.TryParse(v[2], NumberStyles.Integer, Inv, out var uid))
                    r.Keys.Add(new PieceKey(x, z, uid));
            }
            return r;
        }

        /// <summary>Writes the list (backup of the old file as &lt;name&gt;YYYYMMDD-HHMM.bak first).</summary>
        public bool Save(out string backup, out string error)
        {
            backup = null;
            error = null;
            if (!Dirty) return true;
            try
            {
                ORE.Formats.RouteAccess.Demand(FilePath);
                if (File.Exists(FilePath))
                {
                    backup = ORE.Formats.BackupStore.Copy(FilePath, FilePath + "." + DateTime.Now.ToString("yyyyMMdd-HHmm", Inv) + ".bak").Backup;
                }
                var sb = new StringBuilder();
                sb.Append("# ORE overlays: dynamic tracks that only draw rails on top of other track: tileX tileZ UiD\r\n");
                sb.Append("# ORE keeps them out of the track and road databases. Delete a line to let that piece in again.\r\n");
                lock (Keys)
                    foreach (var k in Keys.OrderBy(k => k.TileX).ThenBy(k => k.TileZ).ThenBy(k => k.UiD))
                        sb.Append(string.Join(" ", k.TileX.ToString(Inv), k.TileZ.ToString(Inv), k.UiD.ToString(Inv))).Append("\r\n");
                File.WriteAllText(FilePath, sb.ToString());
                Dirty = false;
                return true;
            }
            catch (Exception e)
            {
                error = e.Message;
                return false;
            }
        }

        /// <summary>Pieces of "added" that lie within 5 cm of the pieces "there" over their whole length (every path), with the pieces under
        /// them (from, to: share of the progress bar). In the database they would only double the line: loose nodes on top, or a node split where an end is taken.</summary>
        public static List<(TrackPiece Piece, List<PieceKey> Under)> FindDuplicates(IEnumerable<TrackPiece> added, IEnumerable<TrackPiece> there, TsectionCatalog catalog, bool looseDynamic = false,
            double from = 0, double to = 1)
        {
            var found = new List<(TrackPiece, List<PieceKey>)>();
            var list = added.ToList();
            if (list.Count == 0) return found;
            var near = new HashSet<(int, int)>();
            foreach (var p in list)
                for (var x = -1; x <= 1; x++)
                    for (var z = -1; z <= 1; z++) near.Add((p.Key.TileX + x, p.Key.TileZ + z));
            var segments = there.Where(p => near.Contains((p.Key.TileX, p.Key.TileZ))).Select(p => TrackPieces.Layout(p, catalog)).Where(l => l.Problem == null)
                .SelectMany(l => l.Segments).Where(s => s.Geom != null).ToList();
            var cos = Math.Cos(AngleLimit * Math.PI / 180);
            WorkProgress.Step("looking for overlapping pieces", from, to, list.Count);
            foreach (var piece in list)
            {
                WorkProgress.Next();
                var layout = TrackPieces.Layout(piece, catalog);
                var own = layout.Problem != null ? new List<PieceSegment>() : layout.Segments.ToList();
                if (own.Count == 0 || own.Any(s => s.Geom == null)) continue;
                var under = new HashSet<PieceKey>();
                var all = true;
                var limit = looseDynamic && piece.IsDynamic ? OffLimit : 0.05f;
                foreach (var s in own)
                {
                    var length = TrackGeometry.Length(s.Geom);
                    var steps = Math.Max(1, (int)Math.Ceiling(length / 2f));
                    var close = segments.Where(o => TrackGeometry.Distance(o.Start, s.Start) <= length + TrackGeometry.Length(o.Geom) + 1).ToList();
                    for (var i = 0; i <= steps && all; i++)
                    {
                        var at = TrackGeometry.Advance(s.Start, s.Geom, length * i / steps);
                        var hit = close.FirstOrDefault(o =>
                        {
                            if (TrackGeometry.Distance(o.Start, at) > TrackGeometry.Length(o.Geom) + 1) return false;
                            TrackGeometry.Project(o.Start, o.Geom, at, out var along, out var off);
                            return off <= limit && Math.Abs(Math.Cos(TrackGeometry.Advance(o.Start, o.Geom, along).AY - at.AY)) >= cos;
                        });
                        if (hit == null) all = false; else under.Add(hit.Piece);
                    }
                    if (!all) break;
                }
                if (all) found.Add((piece, under.ToList()));
            }
            return found;
        }

        /// <summary>Dynamic tracks lying on other track over their whole length, with the pieces under them.</summary>
        public static List<(TrackPiece Overlay, List<PieceKey> Under)> Find(IList<TrackPiece> pieces, TsectionCatalog catalog)
        {
            var found = new List<(TrackPiece, List<PieceKey>)>();
            var layouts = new List<(TrackPiece Piece, PieceLayout Layout, float Length)>();
            foreach (var p in pieces)
            {
                var l = TrackPieces.Layout(p, catalog);
                if (l.Problem != null) continue;
                var segs = l.Segments.Where(s => s.Geom != null).ToList();
                if (segs.Count == 0) continue;
                layouts.Add((p, l, segs.Sum(s => TrackGeometry.Length(s.Geom))));
            }
            var overlays = new HashSet<PieceKey>();
            var cos = Math.Cos(AngleLimit * Math.PI / 180);
            var dynamics = layouts.Where(x => x.Piece.IsDynamic).OrderByDescending(x => x.Piece.Key.UiD).ToList();
            WorkProgress.Step("looking for dynamic track on other track", 0, 1, dynamics.Count);
            foreach (var d in dynamics)
            {
                WorkProgress.Next();
                // Sample points every 2 m (and both ends) with their headings.
                var samples = new List<TrackPose>();
                foreach (var s in d.Layout.Segments.Where(s => s.Geom != null))
                {
                    var len = TrackGeometry.Length(s.Geom);
                    var steps = Math.Max(1, (int)Math.Ceiling(len / 2f));
                    for (var i = 0; i <= steps; i++)
                        samples.Add(TrackGeometry.Advance(s.Start, s.Geom, len * i / steps));
                }
                if (samples.Count == 0) continue;
                var first = samples[0];
                var candidates = layouts.Where(o => o.Piece.Key != d.Piece.Key && o.Piece.IsRoad == d.Piece.IsRoad && !overlays.Contains(o.Piece.Key)
                    && o.Layout.Segments.Any(s => s.Geom != null && TrackGeometry.Distance(s.Start, first) <= d.Length + TrackGeometry.Length(s.Geom) + 1)).ToList();
                if (candidates.Count == 0) continue;
                var under = new HashSet<PieceKey>();
                var all = true;
                foreach (var sample in samples)
                {
                    var hit = false;
                    foreach (var o in candidates)
                    {
                        foreach (var s in o.Layout.Segments)
                        {
                            if (s.Geom == null) continue;
                            var len = TrackGeometry.Length(s.Geom);
                            if (TrackGeometry.Distance(s.Start, sample) > len + 1) continue;
                            TrackGeometry.Project(s.Start, s.Geom, sample, out var along, out var off);
                            if (off > OffLimit) continue;
                            var at = TrackGeometry.Advance(s.Start, s.Geom, along);
                            // Same line either way round: compare headings modulo 180 degrees.
                            if (Math.Abs(Math.Cos(at.AY - sample.AY)) < cos) continue;
                            hit = true;
                            under.Add(o.Piece.Key);
                            break;
                        }
                        if (hit) break;
                    }
                    if (!hit) { all = false; break; }
                }
                if (!all) continue;
                overlays.Add(d.Piece.Key);
                found.Add((d.Piece, under.ToList()));
            }
            return found;
        }
    }
}
