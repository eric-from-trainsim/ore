// ORE - Other Route Editor
// File: Viewport/MovingTableInfo.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-17 05:19 UTC  Created. Remembers, for each turntable / transfer table in openrails\turntables.dat whose
//                         shape the viewer has built, whether Open Rails found its animation (the matrix named by
//                         Animation ( ... ) in the shape, and the shape has animation frames). The Edit window (F2)
//                         shows "Animated=True" (or False with the reason) for that track object (user).

using System;
using System.Collections.Generic;

namespace Orts.Viewer3D
{
    public static class MovingTableInfo
    {
        static readonly Dictionary<string, string> Status = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static readonly object Lock = new object();

        static string Key(string worldFileName, int uid) => (worldFileName ?? "") + "|" + uid;

        /// <summary>Called when a TurntableShape / TransfertableShape is built (loader thread).</summary>
        public static void Record(string kind, string worldFileName, int uid, string animationName, int animationMatrix, int animationCount)
        {
            string text;
            if (animationMatrix >= 0 && animationCount > 0)
                text = kind + "  Animated=True";
            else if (animationMatrix < 0)
                text = kind + "  Animated=False (no matrix named \"" + animationName + "\" in the shape)";
            else
                text = kind + "  Animated=False (the shape has no animation)";
            lock (Lock)
                Status[Key(worldFileName, uid)] = text;
        }

        /// <summary>"Turntable  Animated=True" for a moving table's track object, or null for any other object.</summary>
        public static string Describe(string worldFileName, int uid)
        {
            lock (Lock)
                return Status.TryGetValue(Key(worldFileName, uid), out var text) ? text : null;
        }
    }
}
