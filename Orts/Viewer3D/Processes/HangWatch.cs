// ORE - Other Route Editor
// File: Orts/Viewer3D/Processes/HangWatch.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-23 04:06 UTC  Created (user's crash 2026-12-22 22:56 on UB_MidDivision: "fatal crash"). Open Rails' hang guard
//                         ends the program when a thread does nothing for 10 s. In an editor that throws away unsaved
//                         work, and Windows itself holds the window's thread for as long as a scroll bar or a window
//                         edge is held. ORE now only writes down what is stuck and goes on; this class decides when.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Orts.Viewer3D.Processes
{
    /// <summary>When a stuck program is written to the log: at once, after 30 s, 1 minute, then every 5 minutes, and once
    /// when it goes on. Called once a second by the watchdog's thread; time is counted in those calls.</summary>
    public class HangWatch
    {
        int Seconds = -1;

        /// <summary>One second passed. stuck = names of the threads that do nothing (empty = all well). details is only asked
        /// for when a line is written. Returns the line for the log, or null.</summary>
        public string Step(IReadOnlyCollection<string> stuck, int alreadyStuckFor, Func<string> details)
        {
            if (stuck.Count == 0)
            {
                if (Seconds < 0) return null;
                var total = Seconds;
                Seconds = -1;
                return "ORE goes on again after standing still for about " + total + " s.";
            }
            if (Seconds < 0)
            {
                Seconds = alreadyStuckFor;
                return Line(stuck, details);
            }
            Seconds++;
            return Seconds == 30 || Seconds == 60 || Seconds % 300 == 0 ? Line(stuck, details) : null;
        }

        string Line(IReadOnlyCollection<string> stuck, Func<string> details) =>
            "ORE stands still for " + Seconds + " s (" + string.Join(", ", stuck) + "). It is left running so nothing unsaved is lost. " + details();
    }

    /// <summary>What Windows says about the thread of ORE's windows.</summary>
    static class GuiThread
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Rect { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        struct Info
        {
            public int Size;
            public int Flags;
            public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
            public Rect CaretRect;
        }

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool GetGUIThreadInfo(uint thread, ref Info info);

        [DllImport("kernel32.dll")]
        static extern uint GetCurrentThreadId();

        const int InMoveSize = 2, InMenuMode = 4, SystemMenuMode = 8, PopupMenuMode = 16;

        /// <summary>Windows' number of the calling thread (0 when not on Windows).</summary>
        public static uint CurrentId()
        {
            try { return GetCurrentThreadId(); }
            catch (Exception error) when (error is DllNotFoundException || error is EntryPointNotFoundException) { return 0; }
        }

        public static string Describe(uint thread)
        {
            if (thread == 0) return "";
            try
            {
                var info = new Info { Size = Marshal.SizeOf<Info>() };
                if (!GetGUIThreadInfo(thread, ref info)) return "Windows gives no state for the window.";
                if ((info.Flags & InMoveSize) != 0) return "A window is being moved or resized.";
                if ((info.Flags & (InMenuMode | SystemMenuMode | PopupMenuMode)) != 0) return "A menu is open.";
                if (info.Capture != IntPtr.Zero) return "The mouse is held in a window (scroll bar, column edge or drag).";
                return "No mouse hold, menu or window move.";
            }
            catch (Exception error) when (error is DllNotFoundException || error is EntryPointNotFoundException) { return ""; }
        }
    }
}
