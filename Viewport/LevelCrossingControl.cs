// ORE - Other Route Editor
// File: Viewport/LevelCrossingControl.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-16 05:44 UTC  Created. Closing and opening level crossings in the viewport (no trains in the editor, so
//                         Open Rails never closes them itself). A crossing is known by the TDB LevelCrItem ids its
//                         .w LevelCr object lists (TrItemId ( 0 id )). It can be toggled from the LevelCr object or
//                         from a TrackObj whose track node carries one of those items within 60 m of the piece. LevelCrossingShape plays its
//                         closing / closed / opening animations (and sound) as if a train were there. View aid only.
//   2026-12-17 04:13 UTC  IsClosedAt(): road cars stop at a crossing closed by hand (user), see RoadCars.cs.

using System.Collections.Generic;
using System.Linq;
using Orts.Formats.Msts;

namespace Orts.Viewer3D
{
    public static class LevelCrossingControl
    {
        static readonly HashSet<int> Closed = new HashSet<int>();
        static readonly object Lock = new object();
        const double NearTrackM = 60;

        /// <summary>True when the editor has closed this crossing (any of its TDB item ids).</summary>
        public static bool IsClosed(LevelCrossingObj crossing)
        {
            if (crossing?.trItemIDList == null)
                return false;
            lock (Lock)
            {
                if (Closed.Count == 0)
                    return false;
                return crossing.trItemIDList.Any(t => t.db == 0 && Closed.Contains(t.dbID));
            }
        }

        /// <summary>TDB LevelCrItem ids of the crossing an object belongs to: a LevelCr object, or a track piece carrying one.</summary>
        public static List<int> ItemsOf(Viewer viewer, EditorObject obj)
        {
            var result = new List<int>();
            if (obj?.Source is LevelCrossingObj crossing)
            {
                result.AddRange(crossing.trItemIDList.Where(t => t.db == 0).Select(t => t.dbID));
                return result;
            }
            if (!(obj?.Source is TrackObj))
                return result;
            var tdb = viewer.Simulator.TDB?.TrackDB;
            if (tdb?.TrackNodes == null || tdb.TrItemTable == null)
                return result;
            var uid = obj.Source.UID;
            foreach (var node in tdb.TrackNodes)
            {
                var vector = node?.TrVectorNode;
                if (vector?.TrVectorSections == null || vector.TrItemRefs == null)
                    continue;
                if (!vector.TrVectorSections.Any(s => s.WFNameX == obj.TileX && s.WFNameZ == obj.TileZ && s.WorldFileUiD == uid))
                    continue;
                foreach (var id in vector.TrItemRefs)
                {
                    if (id < 0 || id >= tdb.TrItemTable.Length || !(tdb.TrItemTable[id] is LevelCrItem item))
                        continue;
                    // Only crossings on or next to this piece, not anywhere along a long node.
                    var position = obj.Source.Position;
                    if (position != null)
                    {
                        var dx = (item.TileX - obj.TileX) * 2048.0 + item.X - position.X;
                        var dz = (item.TileZ - obj.TileZ) * 2048.0 + item.Z - position.Z;
                        if (dx * dx + dz * dz > NearTrackM * NearTrackM)
                            continue;
                    }
                    result.Add(id);
                }
            }
            return result;
        }

        /// <summary>Number of crossings items closed by hand (0 = nothing to check).</summary>
        public static int ClosedCount { get { lock (Lock) return Closed.Count; } }

        /// <summary>
        /// Road cars: true when the crossing this road item belongs to was closed by hand in the editor. Open Rails'
        /// own crossing items don't expose their database ids, so the check is by place: the road item's track
        /// partner (or the road item itself) within 25 m of a closed TDB LevelCrItem.
        /// </summary>
        public static bool IsClosedAt(Orts.Simulation.LevelCrossingItem roadItem, Orts.Simulation.Simulator simulator)
        {
            if (roadItem == null || simulator?.TDB?.TrackDB?.TrItemTable == null)
                return false;
            int[] closed;
            lock (Lock)
            {
                if (Closed.Count == 0)
                    return false;
                closed = Closed.ToArray();
            }
            var location = roadItem.Location;
            if (simulator.LevelCrossings != null && simulator.LevelCrossings.RoadToTrackCrossingItems.TryGetValue(roadItem, out var trackItem) && trackItem != null)
                location = trackItem.Location;
            var table = simulator.TDB.TrackDB.TrItemTable;
            foreach (var id in closed)
            {
                if (id < 0 || id >= table.Length || !(table[id] is LevelCrItem item))
                    continue;
                var dx = (item.TileX - location.TileX) * 2048.0 + item.X - location.Location.X;
                var dz = (item.TileZ - location.TileZ) * 2048.0 + item.Z - location.Location.Z;
                if (dx * dx + dz * dz <= 25 * 25)
                    return true;
            }
            return false;
        }

        public static bool AnyClosed(IEnumerable<int> items)
        {
            lock (Lock)
                return items.Any(Closed.Contains);
        }

        /// <summary>Close (or open) the crossing(s) these items belong to.</summary>
        public static void Set(IEnumerable<int> items, bool closed)
        {
            lock (Lock)
                foreach (var id in items)
                    if (closed)
                        Closed.Add(id);
                    else
                        Closed.Remove(id);
        }
    }
}
