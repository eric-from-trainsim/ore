// ORE - Other Route Editor
// File: Viewport/TrackDbReload.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-19 06:01 UTC  Created. Reloads the saved track and road databases into the running 3D view, so a TDB save
//                         no longer needs File > Reopen. Runs on the loader thread (SceneryDrawer.Load): reads
//                         tsection.dat (same order as Open Rails' Simulator), the .tdb and the .rdb again, rebuilds
//                         signals, superelevation, moving tables and level crossings like the editor start does, then
//                         asks every loaded tile to be rebuilt so signal, crossing and turntable shapes bind to the new
//                         objects. On any failure the old objects are put back and the user is told to use File > Reopen.

//   2026-12-20 14:12 UTC  Request(message): also used once after the first frame to build the whole route's signals when the
//                         editor started with the start area's signals only (quickSignalStart).
//   2026-12-24 18:56 UTC  World files that are not downloaded yet are left out of the signals instead of waited for (user).
//   2026-12-24 18:51 UTC  Stops quietly when the window closes during the scan (it said loaded, then crashed; user).
//   2026-12-24 21:21 UTC  Items on track Open Rails can't follow are left out (LoadableItems).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Orts.Formats.Msts;
using Orts.Simulation;
using Orts.Simulation.Signalling;
using ORTS.Common;

namespace Orts.Viewer3D
{
    public static class TrackDbReload
    {
        static volatile bool Requested;

        /// <summary>Goes up after every successful reload (markers, labels and the camera rebuild their caches).</summary>
        public static volatile int Version;

        /// <summary>Ask the loader thread to reload the track databases at its next pass.</summary>
        public static void Request(string message = null)
        {
            DoneMessage = message ?? "Track database reloaded in the 3D view";
            Requested = true;
        }

        static volatile string DoneMessage = "Track database reloaded in the 3D view";

        /// <summary>
        /// Open Rails' Signals of the whole route. World files that Dropbox or OneDrive has not downloaded yet are left out, so
        /// the loader does not wait for them: Signals then reads a temporary folder with the files that are here. It gets that
        /// folder through a copy of the Simulator object, because the running editor saves files under the real RoutePath.
        /// </summary>
        static Signals BuildSignals(Simulator sim, CancellationToken cancellation)
        {
            var temp = Path.Combine(Path.GetTempPath(), "ORE", "world-" + Process.GetCurrentProcess().Id);
            try
            {
                if (Directory.Exists(temp)) Directory.Delete(temp, true);
                var absent = ORE.OnlineFiles.CopyLocalWorld(sim.RoutePath, temp);
                if (absent == 0) return new Signals(sim, sim.SIGCFG, cancellation);
                var scripts = Path.Combine(sim.RoutePath, "Script", "Signal");
                if (Directory.Exists(scripts))
                    Processes.GameStateOreEditorLoading.CopyFolder(scripts, Path.Combine(temp, "Script", "Signal"));
                var signals = new Signals(WithRoutePath(sim, temp), sim.SIGCFG, cancellation);
                SetSimulator(signals, sim);
                ORE.OreLog.Step(string.Format("Signals: {0} world file(s) not downloaded yet are left out", absent));
                return signals;
            }
            finally
            {
                try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch (Exception) { }
            }
        }

        const System.Reflection.BindingFlags Hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;

        internal static Simulator WithRoutePath(Simulator sim, string routePath)
        {
            var copy = (Simulator)typeof(object).GetMethod("MemberwiseClone", Hidden).Invoke(sim, null);
            copy.RoutePath = routePath;
            return copy;
        }

        internal static void SetSimulator(Signals signals, Simulator sim)
        {
            typeof(Signals).GetField("Simulator", Hidden).SetValue(signals, sim);
        }

        /// <summary>Loader thread: reload when asked. True when a reload ran and worked (tiles must be rebuilt).</summary>
        [CallOnThread("Loader")]
        public static bool RunIfRequested(Viewer viewer)
        {
            if (!Requested)
                return false;
            Requested = false;
            var sim = viewer.Simulator;

            var oldTsection = sim.TSectionDat;
            var oldTdb = sim.TDB;
            var oldRdb = sim.RDB;
            var oldSignals = sim.Signals;
            var oldSuper = sim.SuperElevation;
            var oldCrossings = sim.LevelCrossings;
            var oldTables = sim.MovingTables;
            var oldTableFile = sim.TurntableFile;
            var oldActive = sim.ActiveMovingTableIndex;
            var watch = Stopwatch.StartNew();
            try
            {
                var route = sim.RoutePath;
                var name = sim.TRK.Tr_RouteFile.FileName;

                TrackSectionsFile tsection;
                if (File.Exists(Path.Combine(route, "Openrails", "TSECTION.DAT")))
                    tsection = new TrackSectionsFile(route + @"\Openrails\TSECTION.DAT");
                else if (File.Exists(Path.Combine(route, "GLOBAL", "TSECTION.DAT")))
                    tsection = new TrackSectionsFile(route + @"\GLOBAL\TSECTION.DAT");
                else
                    tsection = new TrackSectionsFile(sim.BasePath + @"\GLOBAL\TSECTION.DAT");
                if (File.Exists(Path.Combine(route, "TSECTION.DAT")))
                    tsection.AddRouteTSectionDatFile(route + @"\TSECTION.DAT");

                var tdb = new TrackDatabaseFile(route + @"\" + name + ".tdb");
                var rdbPath = route + @"\" + name + ".rdb";
                var rdb = File.Exists(rdbPath) ? new RoadDatabaseFile(rdbPath) : null;

                // Same steps as the editor start (GameStateOreEditorLoading.StartWithoutTrains).
                sim.TSectionDat = tsection;
                sim.TDB = tdb;
                LoadableItems.LeaveOutUnreachable(tdb?.TrackDB, tsection);
                sim.RDB = rdb;
                sim.ActiveMovingTableIndex = -1;
                sim.Signals = BuildSignals(sim, viewer.LoaderProcess.CancellationToken);
                // The window was closed during the scan: Signals stops half way, so the old objects stay.
                if (viewer.LoaderProcess.CancellationToken.IsCancellationRequested)
                    throw new OperationCanceledException();
                sim.SuperElevation = new SuperElevation(sim);
                sim.MovingTables = new List<MovingTable>();
                Processes.GameStateOreEditorLoading.LoadMovingTables(sim);
                sim.LevelCrossings = new LevelCrossings(sim);

                Version++;
                SignalControl.Version++;
                Switches.Version++;
                ORE.OreLog.Step(string.Format("{0} ({1} ms)", DoneMessage, watch.ElapsedMilliseconds));
                sim.Confirmer?.Message(ConfirmLevel.Information, DoneMessage);
                return true;
            }
            catch (Exception error)
            {
                sim.TSectionDat = oldTsection;
                sim.TDB = oldTdb;
                sim.RDB = oldRdb;
                sim.Signals = oldSignals;
                sim.SuperElevation = oldSuper;
                sim.LevelCrossings = oldCrossings;
                sim.MovingTables = oldTables;
                sim.TurntableFile = oldTableFile;
                sim.ActiveMovingTableIndex = oldActive;
                if (error is OperationCanceledException)
                {
                    ORE.OreLog.Step("Reading the signals of the whole route stopped: the window was closed");
                    return false;
                }
                Trace.TraceWarning("ORE: reloading the saved track database into the 3D view failed: {0}", error);
                ORE.OreLog.Step("Track database reload failed: " + error.Message);
                sim.Confirmer?.Message(ConfirmLevel.Warning, "The saved track database could not be reloaded in the 3D view; use File > Reopen");
                return false;
            }
        }
    }
}
