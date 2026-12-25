// ORE - Other Route Editor
// File: Viewport/LoadableItems.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-24 21:21 UTC  Created. Open Rails stops loading a route when a track item (mostly a crossover item) lies on a track node it
//                         can't follow, for example because the node uses sections no tsection.dat has. ORE leaves such items out
//                         of the 3D view's copy of the track database, says so in the log and opens the route, so it can be
//                         repaired. The files and ORE's own editor copy keep them.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Orts.Formats.Msts;
using Orts.Simulation;

namespace Orts.Viewer3D
{
    static class LoadableItems
    {
        /// <summary>Take items Open Rails can't find on their track node off that node (memory only). Returns how many.</summary>
        public static int LeaveOutUnreachable(TrackDB tdb, TrackSectionsFile tsection)
        {
            if (tdb?.TrackNodes == null || tdb.TrItemTable == null || tsection?.TrackSections == null) return 0;
            var count = 0;
            var tiles = new HashSet<string>();
            foreach (var node in tdb.TrackNodes)
            {
                var vector = node?.TrVectorNode;
                if (vector?.TrItemRefs == null || vector.TrItemRefs.Length == 0 || vector.TrVectorSections == null) continue;
                var broken = vector.TrVectorSections.Any(s => !tsection.TrackSections.ContainsKey(s.SectionIndex));
                var keep = new List<int>();
                foreach (var id in vector.TrItemRefs)
                {
                    var item = id >= 0 && id < tdb.TrItemTable.Length ? tdb.TrItemTable[id] : null;
                    // Other items are placed by their distance; they need the search only where the node is broken anyway.
                    if (item == null || !(item is CrossoverItem) && !broken || Found(tdb, tsection, node, item)) { keep.Add(id); continue; }
                    count++;
                    tiles.Add(item.TileX + " " + item.TileZ);
                }
                if (keep.Count == vector.TrItemRefs.Length) continue;
                vector.TrItemRefs = keep.ToArray();
                vector.NoItemRefs = keep.Count;
            }
            if (count > 0)
                Trace.TraceWarning("ORE: {0} track item(s) lie on track Open Rails can't follow (tile {1}). They are left out of the 3D view so the route opens; Open Rails itself can't load the route like this. Tools > Rebuild TDB, then Save, repairs it",
                    count, string.Join(", ", tiles));
            return count;
        }

        static bool Found(TrackDB tdb, TrackSectionsFile tsection, TrackNode node, TrItem item)
        {
            try
            {
                new Traveller(tsection, tdb.TrackNodes, node, item.TileX, item.TileZ, item.X, item.Z, Traveller.TravellerDirection.Forward);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
