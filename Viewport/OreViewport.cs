// ORE - Other Route Editor
// File: Viewport/OreViewport.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-15 18:10 UTC  Created. Starts the Open Rails 3D window for a route (same start-up as
//                         RunActivity's Main: Open Rails settings, native OpenAL folder, log file).
//   2026-12-15 18:25 UTC  Log moved to OreLog (started in Main); each start-up step is logged.
//   2026-12-15 21:54 UTC  Editor mode is set before the 3D window is created, so the window code (resizable,
//                         size setting, never full screen) runs; it was set too late, in the loading state.
//   2026-12-15 23:17 UTC  Renamed: ORE = Other Route Editor.

//   2026-12-20 15:02 UTC  Loading splash (OreSplash) shown while the route loads; closed on the first frame or when the window closes.
//   2026-12-23 22:36 UTC  User: libraries in a subfolder; program files are looked for there (ProgramFolders).
//   2026-12-29 23:51 UTC  Closing: the graphics are left to Windows (user's log: ORE took 107 s to close and kept the route locked).
//   2026-12-31 01:49 UTC  User: only the camera's tile and the 8 around it are loaded (onlyNearTiles): no distant mountains, viewing distance at most 2000 m.
using System;
using System.IO;
using System.Runtime.InteropServices;
using Orts.Viewer3D.Processes;
using ORTS.Common;
using ORTS.Settings;

namespace ORE
{
    /// <summary>Opens the world viewport for a route, using the Open Rails 1.6.1 viewer.</summary>
    static class OreViewport
    {
        [DllImport("kernel32.dll", CallingConvention = CallingConvention.StdCall)]
        static extern bool SetDllDirectory(string pathName);

        /// <summary>The camera's tile and the 8 around it, unless the user wants all that Open Rails shows. Only for this run:
        /// nothing may save these settings as a whole, they are Open Rails' own.</summary>
        internal static void LimitTiles(UserSettings settings, bool onlyNear)
        {
            if (onlyNear)
            {
                settings.DistantMountains = false;
                settings.ViewingDistance = Math.Min(settings.ViewingDistance, 2000);   // more than 2048 m is a second ring of tiles
            }
            var ring = 2 * (int)Math.Ceiling(settings.ViewingDistance / 2048f) + 1;
            OreLog.Step("Viewport: viewing distance " + settings.ViewingDistance + " m, " + ring + " x " + ring + " tiles, distant mountains " + (settings.DistantMountains ? "on" : "off"));
        }

        /// <summary>
        /// Runs the viewport on the calling (main, STA) thread until its window is closed.
        /// </summary>
        public static void Run(OreRouteStart start)
        {
            OreLog.Step("Viewport: Open Rails " + VersionInfo.VersionOrBuild);
            OreLog.Step("Viewport: route " + start.RoutePath + ", time " + start.Time + ", " + start.Season + ", " + start.Weather);

            // Open Rails' own settings (viewing distance, FOV, graphics options...), so the editor
            // draws the route the way the simulator does on this computer.
            OreLog.Step("Viewport: reading Open Rails settings");
            var settings = new UserSettings(new string[0]);
            LimitTiles(settings, EditorSettings.Current.GetBool("onlyNearTiles", true));

            // Same as RunActivity: OpenAL32.dll is loaded from Native\X64 or Native\X86.
            var nativePath = Path.Combine(ProgramFolders.Libraries, "Native", Environment.Is64BitProcess ? "X64" : "X86");
            OreLog.Step("Viewport: native DLL folder " + nativePath + (Directory.Exists(nativePath) ? "" : " (MISSING)"));
            SetDllDirectory(nativePath);

            // Must be on before Game/RenderProcess are created: the window set-up checks it.
            Orts.Program.EditorMode = true;

            OreSplash.Show();
            OreLog.Step("Viewport: creating the 3D window");
            try
            {
                // Never disposed: after hours of editing that frees hundreds of thousands of graphics buffers one by one, each looked up
                // in a list, and kept the route locked for minutes. ORE ends right after this, and Windows frees them at once.
                var game = new Game(settings);
                game.PushState(new GameStateOreEditorLoading(start));
                OreLog.Step("Viewport: running");
                game.Run();
            }
            finally
            {
                OreSplash.Close();
            }
            OreLog.Step("Viewport: closed");
        }
    }
}
