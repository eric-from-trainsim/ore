// ORE - Other Route Editor
// File: Viewport/DebugFrame.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-23 11:17 UTC  Created (user 2026-12-23). Debug output of the 3D window, looked at once a frame: a new selection, a
//                         new state of the track database, and once a minute the camera's tile, frames, unsaved changes
//                         and memory.

using System.Diagnostics;
using System.Globalization;
using ORE;

namespace Orts.Viewer3D.Processes
{
    public partial class GameStateOreEditor
    {
        EditorObject DebugFocus;
        int DebugSelected, DebugTdbVersion, DebugFrames;
        bool DebugTdbWorking;
        readonly Stopwatch DebugClock = Stopwatch.StartNew();

        void DebugFrame()
        {
            if (!DebugLog.On) return;
            DebugFrames++;
            var selection = Viewer.EditorSelection;
            if (selection != null)
            {
                var focus = selection.Focus;
                var count = selection.Selected.Count;
                if (!ReferenceEquals(focus, DebugFocus) || count != DebugSelected)
                {
                    DebugFocus = focus;
                    DebugSelected = count;
                    DebugLog.Write("select", focus == null ? "nothing" : focus + ", tile " + focus.TileX + " " + focus.TileZ + ", UiD " + focus.Source?.UID + (count > 1 ? " and " + (count - 1) + " more" : ""));
                }
            }
            if (TdbSession.Version != DebugTdbVersion || TdbSession.Working != DebugTdbWorking)
            {
                DebugTdbVersion = TdbSession.Version;
                DebugTdbWorking = TdbSession.Working;
                DebugLog.Write("tdb", "state " + DebugTdbVersion + (DebugTdbWorking ? ", working" : ", idle") + ", " + TdbSession.PendingCount + " piece(s) waiting");
            }
            if (DebugClock.ElapsedMilliseconds < 60000) return;
            var camera = Viewer.Camera;
            DebugLog.Write("state", string.Format(CultureInfo.InvariantCulture, "tile {0} {1}, {2:0} frames/s, {3} unsaved, {4}", camera?.TileX, camera?.TileZ,
                DebugFrames * 1000.0 / DebugClock.ElapsedMilliseconds, UnsavedCount, DebugLog.Memory()));
            DebugFrames = 0;
            DebugClock.Restart();
        }
    }
}
