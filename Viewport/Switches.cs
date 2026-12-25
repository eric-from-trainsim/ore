// ORE - Other Route Editor
// File: Viewport/Switches.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-16 02:02 UTC  Created. Setting switches (junctions) in the viewport: the junction of a selected track piece,
//                         main / diverging route from tsection.dat (TrackShape.MainRoute), throwing it, and finding the
//                         next junction ahead of or behind a Traveller (G / Shift+G). Open Rails' animated switch shapes
//                         follow TrJunctionNode.SelectedRoute, and camera snap follows the route that is set.
//                         Nothing is written to the TDB: switch positions are a viewing aid only.
//   2026-12-16 02:28 UTC  Version (goes up when a switch is thrown; signal arrows rebuild).
//   2026-12-22 17:58 UTC  Blocked: a switch under the placed consist is not thrown.

using Orts.Formats.Msts;
using Orts.Simulation;

namespace Orts.Viewer3D
{
    public static class Switches
    {
        /// <summary>Goes up whenever a switch is thrown.</summary>
        public static volatile int Version;
        /// <summary>The junction a world object belongs to (a TrackObj with JNodePosn), or null.</summary>
        public static TrJunctionNode JunctionOf(Viewer viewer, EditorObject obj)
        {
            if (!(obj?.Source is TrackObj track) || track.JNodePosn == null)
                return null;
            return viewer.Simulator.TDB?.GetTrJunctionNode(obj.TileX, obj.TileZ, (int)track.UID);
        }

        /// <summary>The main (straight) route of a junction from its track shape, 0 when unknown.</summary>
        public static int MainRoute(Viewer viewer, TrJunctionNode junction)
        {
            try
            {
                var shape = viewer.Simulator.TSectionDat.TrackShapes.Get(junction.ShapeIndex);
                return shape != null ? (int)shape.MainRoute : 0;
            }
            catch (System.Exception)
            {
                return 0;
            }
        }

        public static bool IsDiverging(Viewer viewer, TrJunctionNode junction) => junction.SelectedRoute != MainRoute(viewer, junction);

        /// <summary>True (with a message) while the placed consist stands on the junction.</summary>
        public static bool Blocked(Viewer viewer, TrJunctionNode junction)
        {
            if (!ORE.ConsistTool.StandsOn(viewer.Simulator, junction)) return false;
            viewer.Simulator.Confirmer?.Message(Orts.Simulation.ConfirmLevel.Warning, "The consist stands on this switch; slide it off first");
            return true;
        }

        /// <summary>Change the junction to its other route; returns true when it is now diverging.</summary>
        public static bool Throw(Viewer viewer, TrJunctionNode junction)
        {
            var main = MainRoute(viewer, junction);
            junction.SelectedRoute = junction.SelectedRoute == main ? (main == 0 ? 1 : 0) : main;
            Version++;
            return IsDiverging(viewer, junction);
        }

        /// <summary>The first junction the traveller reaches (up to 50 track nodes on), or null.</summary>
        public static TrJunctionNode NextJunction(Traveller start)
        {
            var traveller = new Traveller(start);
            for (var i = 0; i < 50; i++)
            {
                if (!traveller.NextTrackNode())
                    return null;
                if (traveller.IsJunction)
                    return traveller.TN.TrJunctionNode;
            }
            return null;
        }
    }
}
