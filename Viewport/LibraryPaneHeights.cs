// ORE - Other Route Editor
// File: Viewport/LibraryPaneHeights.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-24 22:47 UTC  Created (user: the library list was hidden in a low window). Shares out the height of the Objects tab between
//                         the library, the placement settings and the list tabs: the list tabs give way first, and the library
//                         list always keeps a few rows.

using System;

namespace ORE
{
    /// <summary>The heights of the three parts of the Objects tab.</summary>
    public struct LibraryPaneHeights
    {
        public int Library, Placement, Lists;
        /// <summary>Is there room for the picture and details under the library list?</summary>
        public bool Preview;

        /// <summary>Below this the list tabs are hidden: they would show no line.</summary>
        public const int LeastLists = 70;

        /// <summary>
        /// total = the height for all parts together. wantLibrary and wantPlacement = the shares the user set with the bars (0 to 1; the
        /// lists get the rest). libraryRows = the library with its search row and three list rows, without the picture; preview =
        /// the picture's height; placement = the least height for the placement settings.
        /// What gives way, in this order: the list tabs, the placement settings down to their least, the picture, the
        /// placement settings altogether.
        /// </summary>
        public static LibraryPaneHeights Share(int total, double wantLibrary, double wantPlacement, int libraryRows, int preview, int placement)
        {
            total = Math.Max(0, total);
            var r = new LibraryPaneHeights { Preview = true };
            var full = libraryRows + preview;
            r.Library = Math.Max(full, (int)Math.Round(total * wantLibrary));
            r.Placement = Math.Max(placement, (int)Math.Round(total * wantPlacement));
            r.Lists = total - r.Library - r.Placement;
            var lists = (int)Math.Round(total * Math.Max(0, 1 - wantLibrary - wantPlacement));
            if (r.Lists < Math.Min(lists, LeastLists))
            {
                // No room for a line of the lists: before they go, the two others give what they have to spare.
                var spare = Math.Max(0, r.Library - full) + Math.Max(0, r.Placement - placement);
                if (lists >= LeastLists && r.Lists + spare >= LeastLists)
                    Take(ref r, LeastLists - r.Lists, full, placement);
                r.Lists = total - r.Library - r.Placement;
            }
            if (r.Lists >= LeastLists) return r;
            r.Lists = 0;
            var over = r.Library + r.Placement - total;
            if (over <= 0)
            {
                r.Library -= over;   // what the lists leave goes to the library list
                return r;
            }
            Take(ref r, over, full, placement);
            if (r.Library + r.Placement <= total) return r;
            r.Preview = false;
            r.Library = Math.Min(total, Math.Max(libraryRows, total - placement));
            r.Placement = total - r.Library;
            return r;
        }

        static void Take(ref LibraryPaneHeights r, int height, int leastLibrary, int leastPlacement)
        {
            var fromPlacement = Math.Min(height, Math.Max(0, r.Placement - leastPlacement));
            r.Placement -= fromPlacement;
            r.Library -= Math.Min(height - fromPlacement, Math.Max(0, r.Library - leastLibrary));
        }
    }
}
