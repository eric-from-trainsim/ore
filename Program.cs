// ORE - Other Route Editor
// File: Program.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-15 17:20 UTC  Created. Entry point: shows the launch page, then a placeholder for the editor window.
//   2026-12-15 17:24 UTC  Retargeted to .NET Framework 4.7.2 (removed SetHighDpiMode, not available there).
//   2026-12-15 18:10 UTC  Open Route now opens the world viewport (Open Rails viewer, no train, noon)
//                         instead of the placeholder message.
//   2026-12-15 18:25 UTC  Log (OreLog.txt) starts on the first line of Main; each start-up step is logged.
//   2026-12-15 18:38 UTC  .NET 6: SetHighDpiMode(SystemAware) restored.
//   2026-12-15 19:56 UTC  Passes the launcher's start location, time, season and weather to the viewport.
//   2026-12-15 23:17 UTC  Renamed: ORE = Other Route Editor.
//   2026-12-16 01:25 UTC  File > Reopen starts ORE with --ore-reopen (skips the launcher); File > Open / Reopen
//                         start ORE again after the 3D window has closed (EditorSession).
//   2026-12-23 11:16 UTC  Old logs are deleted in the background (LogCleanup).
//   2026-12-23 11:31 UTC  T1: asks RouteAccess first (read-only route).
//   2026-12-23 22:36 UTC  User: the empty AppData\Roaming folder the Open Rails libraries make is removed at the end.
//   2026-12-27 16:01 UTC  ORE-Downloads.exe starts the same library and gets the download program (DownloadProgram).
//   2026-12-28 06:36 UTC  ORE-ShapeViewer.exe starts the same library and gets the shape viewer alone (ShapeViewerProgram).
//   2026-12-28 21:59 UTC  Editing lock: asked for at Reopen, given back when the 3D window closes.
//   2026-12-29 23:51 UTC  Ends with Environment.Exit, so a loading thread can't keep ORE alive after its window closed.

using System;
using System.Diagnostics;
using System.Windows.Forms;
using ORE.Formats;
using Orts.Viewer3D.Processes;

namespace ORE
{
    static class Program
    {
        [STAThread] // Required for FolderBrowserDialog.
        static void Main(string[] args)
        {
            Application.SetHighDpiMode(HighDpiMode.SystemAware);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (ORE.Downloads.DownloadProgram.IsThis)
            {
                ORE.Downloads.DownloadProgram.Run(args);
                return;
            }
            if (ShapeViewerProgram.IsThis)
            {
                ShapeViewerProgram.Run(args);
                return;
            }
            if (ORE.ConsistEditor.ConsistEditorProgram.IsThis)
            {
                ORE.ConsistEditor.ConsistEditorProgram.Run(args);
                return;
            }

            OreLog.Start();
            DebugLog.Refresh();
            LogCleanup.Start();
            OreLog.Step("Main: arguments = " + string.Join(" ", args));

            if (Debugger.IsAttached)
            {
                Run(args);
            }
            else
            {
                try
                {
                    Run(args);
                }
                catch (Exception error)
                {
                    OreLog.Fatal("ORE stopped", error);
                }
            }
            OreLog.Step("Main: exit");
            ProgramFolders.RemoveIfEmpty(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ORE - Other Route Editor"));
            Trace.Flush();
            // A thread that still loads scenery must not keep the program alive.
            Environment.Exit(0);
        }

        static void Run(string[] args)
        {
            // File > Reopen: same route and settings, camera where it was; no launcher.
            var start = EditorSession.FromArgs(args);
            if (start != null)
            {
                OreLog.Step("Reopen: " + start.RoutePath);
                if (RouteLockQuestion.Open(null, start.RoutePath, start.ReadOnly)) Edit(start);
                else EditorSession.Exit = ViewportExit.Launcher;
                EditorSession.StartNextIfAsked();
                return;
            }

            OreLog.Step("Launcher: opening");
            using (var launcher = new LaunchForm(args))
            {
                if (launcher.ShowDialog() != DialogResult.OK)
                {
                    OreLog.Step("Launcher: closed without opening a route");
                    return;
                }

                // Route, start position, time, season and weather as chosen in the launcher (Menu.exe layout).
                start = new OreRouteStart
                {
                    RoutePath = launcher.SelectedRoute.Path,
                    Time = launcher.SelectedTime,
                    Season = launcher.SelectedSeason,
                    Weather = launcher.SelectedWeather,
                    StartLocation = launcher.SelectedStart,
                    ReadOnly = launcher.SelectedReadOnly,
                };
            }
            OreLog.Step("Launcher: Open Route " + start.RoutePath);

            // The launcher is closed before the 3D window opens; ORE exits when the viewport closes.
            Edit(start);
            EditorSession.StartNextIfAsked();
        }

        /// <summary>The 3D window; the route's editing lock goes when it closes, before another ORE is started.</summary>
        static void Edit(OreRouteStart start)
        {
            try { OreViewport.Run(start); }
            finally { RouteLock.Release(); }
        }
    }
}
