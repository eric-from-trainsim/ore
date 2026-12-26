// ORE - Other Route Editor
// File: Viewport/MenuGroups.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-25 22:17 UTC  Created: lines between the groups of a menu whose items come and go.

using System.Windows.Forms;

namespace ORE
{
    public static class MenuGroups
    {
        /// <summary>Shows a separator only between two groups that have something to show. False when nothing of the menu shows.</summary>
        public static bool Tidy(ToolStripItemCollection items)
        {
            ToolStripSeparator waiting = null;
            var any = false;
            foreach (ToolStripItem item in items)
            {
                if (item is ToolStripSeparator line)
                {
                    line.Available = false;
                    if (any) waiting = line;
                }
                else if (item.Available)
                {
                    if (waiting != null) { waiting.Available = true; waiting = null; }
                    any = true;
                }
            }
            return any;
        }
    }
}
