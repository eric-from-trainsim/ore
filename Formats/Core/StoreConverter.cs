// ORE - Other Route Editor
// File: Formats/Core/StoreConverter.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-17 19:08 UTC  Created (P1 storage layer). The ETL step between stores: read a route network from one store,
//                         write it into another store in a target folder, read it back and compare the two models
//                         node by node (kind, pins, sections, item references) and item by item (id, position,
//                         distance). With only the MSTS file store so far, MSTS -> MSTS is the round-trip check; a
//                         new store (SQLite, JSON, a future Open Rails format) gets the same check for free.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ORE.TrackDb;

namespace ORE.Formats
{
    public static class StoreConverter
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public sealed class Report
        {
            public StoreResult Written;
            public readonly List<string> Differences = new List<string>();
            public readonly List<string> Problems = new List<string>();
            public bool Ok => Problems.Count == 0 && Differences.Count == 0 && (Written?.Ok ?? false);
        }

        /// <summary>Copy the route network in routePath from one store into targetFolder in another, then check it.</summary>
        public static Report Convert(ITrackNetworkStore from, string routePath, ITrackNetworkStore to, string targetFolder)
        {
            var report = new Report();
            var source = from.Load(routePath);
            report.Problems.AddRange(source.Problems.Select(p => "read: " + p));
            report.Written = to.SaveCopy(source, targetFolder);
            report.Problems.AddRange(report.Written.Problems.Select(p => "write: " + p));
            if (!report.Written.Ok)
                return report;
            var copy = to.Load(targetFolder);
            report.Problems.AddRange(copy.Problems.Select(p => "read back: " + p));
            report.Differences.AddRange(Compare("TDB", source.Tdb, copy.Tdb));
            report.Differences.AddRange(Compare("RDB", source.Rdb, copy.Rdb));
            return report;
        }

        /// <summary>Differences between two models of the same database (empty = the same network).</summary>
        public static List<string> Compare(string name, TdbModel a, TdbModel b)
        {
            var list = new List<string>();
            if (a == null || b == null)
            {
                if ((a == null) != (b == null)) list.Add(name + ": present in only one store");
                return list;
            }
            if (a.Nodes.Count != b.Nodes.Count) list.Add(string.Format(Inv, "{0}: {1} nodes vs {2}", name, a.Nodes.Count - 1, b.Nodes.Count - 1));
            for (var id = 1; id < Math.Min(a.Nodes.Count, b.Nodes.Count) && list.Count < 200; id++)
            {
                var x = a.Nodes[id];
                var y = b.Nodes[id];
                if ((x == null) != (y == null)) { list.Add(name + " node " + id + ": present in only one store"); continue; }
                if (x == null) continue;
                if (x.Kind != y.Kind) list.Add(name + " node " + id + ": " + x.Kind + " vs " + y.Kind);
                if (!x.Pins.Select(p => p.ToString()).SequenceEqual(y.Pins.Select(p => p.ToString()))) list.Add(name + " node " + id + ": pins differ");
                if (!x.ItemRefs.SequenceEqual(y.ItemRefs)) list.Add(name + " node " + id + ": item references differ");
                if (x.Sections.Count != y.Sections.Count) { list.Add(name + " node " + id + ": section count differs"); continue; }
                for (var i = 0; i < x.Sections.Count; i++)
                {
                    var s = x.Sections[i];
                    var t = y.Sections[i];
                    if (s.SectionIndex != t.SectionIndex || s.ShapeIndex != t.ShapeIndex || s.Piece != t.Piece || s.Flag1 != t.Flag1 || s.Flag2 != t.Flag2
                        || TrackGeometry.Distance(s.Start, t.Start) > 0.001f || Math.Abs(TrackGeometry.HeadingDifference(s.Start.AY, t.Start.AY)) > 0.0001f)
                        list.Add(name + " node " + id + " section " + i + ": differs");
                }
                if (x.Kind != TdbNodeKind.Vector && (x.Piece != y.Piece || x.PieceEnd != y.PieceEnd || TrackGeometry.Distance(x.Pose, y.Pose) > 0.001f))
                    list.Add(name + " node " + id + ": place or piece differs");
            }
            if (a.Items.Count != b.Items.Count) list.Add(string.Format(Inv, "{0}: {1} items vs {2}", name, a.Items.Count, b.Items.Count));
            for (var id = 0; id < Math.Min(a.Items.Count, b.Items.Count) && list.Count < 400; id++)
            {
                var x = a.Items[id];
                var y = b.Items[id];
                if ((x == null) != (y == null)) { list.Add(name + " item " + id + ": present in only one store"); continue; }
                if (x == null) continue;
                var hasX = TdbModel.ItemPosition(x, out var px);
                var hasY = TdbModel.ItemPosition(y, out var py);
                if (x.Name != y.Name || hasX != hasY || (hasX && TrackGeometry.Distance(px, py) > 0.001f)
                    || Math.Abs(TdbModel.ItemDistance(x) - TdbModel.ItemDistance(y)) > 0.001f)
                    list.Add(name + " item " + id + " (" + x.Name + "): differs");
            }
            return list;
        }
    }
}
