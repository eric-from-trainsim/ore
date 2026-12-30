// ORE - Other Route Editor
// File: Viewport/VirtualRows.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-30 19:46 UTC  Created. User: error in the object list's search box, the list scrolled down (NullReferenceException in set_TopItem).

using System.Windows.Forms;

namespace ORE
{
    /// <summary>Lists that ask for their rows as they are shown.</summary>
    static class VirtualRows
    {
        /// <summary>Gives the list its new number of rows and shows the first. Windows Forms tries to keep the row at the top when the number
        /// changes; when that row is gone, or the list shows no whole row, it fails with a NullReferenceException. An empty list has no row to keep.</summary>
        public static void Show(ListView list, int count)
        {
            if (list.IsHandleCreated && list.VirtualListSize > 0)
            {
                list.EnsureVisible(0);
                list.SelectedIndices.Clear();
                list.VirtualListSize = 0;
            }
            list.VirtualListSize = count;
            list.Invalidate();
        }
    }
}
