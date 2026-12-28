// ORE - Other Route Editor
// File: Viewport/WheelGuard.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-27 18:07 UTC  Created. User: the texture size on the Map tab changed from 2048 to 4096 by itself. Windows gives the wheel to
//                         whatever is under the pointer, so scrolling a pane changed each list or number box that came under it.
//                         Now the wheel scrolls the pane there; a list changes with the wheel only while it is open, a number box
//                         only after it was clicked.

using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ORE
{
    /// <summary>Keeps the mouse wheel from changing closed lists and number boxes. In all windows of the UI thread.</summary>
    sealed class WheelGuard : IMessageFilter
    {
        const int WM_MOUSEWHEEL = 0x020A;

        public bool PreFilterMessage(ref Message m)
        {
            if (m.Msg != WM_MOUSEWHEEL) return false;
            var box = Control.FromHandle(m.HWnd) ?? Control.FromChildHandle(m.HWnd);
            while (box != null && !(box is ComboBox || box is UpDownBase)) box = box.Parent;
            if (box == null || box is ComboBox list && list.DroppedDown || box is UpDownBase && box.ContainsFocus) return false;
            for (var pane = box.Parent; pane != null; pane = pane.Parent)
                if (pane is ScrollableControl s && s.VerticalScroll.Visible)
                {
                    SendMessage(pane.Handle, m.Msg, m.WParam, m.LParam);
                    break;
                }
            return true;
        }

        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, IntPtr l);
    }
}
