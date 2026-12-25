// ORE - Other Route Editor
// File: Orts/Viewer3D/Processes/UpdaterProcess.cs
// Copied from Open Rails unstable source (commit 8ba3dde, 2026-12-14), Source/RunActivity. GPL-3.0-or-later.
//
// Change history:
//   2026-12-15 18:30 UTC  Copied unmodified from the Open Rails unstable source.
//   2026-12-15 23:17 UTC  Renamed: ORE = Other Route Editor.
//   2026-12-16 20:49 UTC  EditorWatchdogToken: lets ORE give this thread extra time while a modal question is open.
//   2026-12-23 11:17 UTC  Debug output hooks (DebugLog).

// COPYRIGHT 2009, 2010, 2011, 2012, 2013, 2014 by the Open Rails project.
// 
// This file is part of Open Rails.
// 
// Open Rails is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
// 
// Open Rails is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
// 
// You should have received a copy of the GNU General Public License
// along with Open Rails.  If not, see <http://www.gnu.org/licenses/>.

// This file is the responsibility of the 3D & Environment Team. 

using Orts.Processes;
using ORTS.Common;
using System;
using System.Diagnostics;
using System.Threading;

namespace Orts.Viewer3D.Processes
{
    public class UpdaterProcess
    {
        public readonly Profiler Profiler = new Profiler("Updater");
        readonly ProcessState State = new ProcessState("Updater");
        readonly Game Game;
        readonly Thread Thread;
        readonly WatchdogToken WatchdogToken;
        /// <summary>ORE: this thread's watchdog token (see GameStateOreEditor.AskModal).</summary>
        public WatchdogToken EditorWatchdogToken => WatchdogToken;

        public UpdaterProcess(Game game)
        {
            Game = game;
            Thread = new Thread(UpdaterThread);
            WatchdogToken = new WatchdogToken(Thread);
        }

        public void Start()
        {
            Game.WatchdogProcess.Register(WatchdogToken);
            Thread.Start();
        }

        public void Stop()
        {
            Game.WatchdogProcess.Unregister(WatchdogToken);
            State.SignalTerminate();
        }

        public void WaitTillFinished()
        {
            State.WaitTillFinished();
        }

        [ThreadName("Updater")]
        void UpdaterThread()
        {
            Profiler.SetThread();
            Game.SetThreadLanguage();

            while (true)
            {
                // Wait for a new Update() command
                State.WaitTillStarted();
                if (State.Terminated)
                    break;
                try
                {
                    if (!DoUpdate())
                        return;
                }
                finally
                {
                    // Signal finished so RenderProcess can start drawing
                    State.SignalFinish();
                }
            }
        }

        RenderFrame CurrentFrame;
        double TotalRealSeconds;

        [CallOnThread("Render")]
        internal void StartUpdate(RenderFrame frame, double totalRealSeconds)
        {
            Debug.Assert(State.Finished);
            CurrentFrame = frame;
            TotalRealSeconds = totalRealSeconds;
            State.SignalStart();
        }

        [ThreadName("Updater")]
        bool DoUpdate()
        {
            if (Debugger.IsAttached)
            {
                Update();
            }
            else
            {
                try
                {
                    Update();
                }
                catch (Exception error)
                {
                    // Unblock anyone waiting for us, report error and die.
                    State.SignalTerminate();
                    Game.ProcessReportError(error);
                    return false;
                }
            }
            return true;
        }

        [CallOnThread("Updater")]
        public void Update()
        {
            Profiler.Start();
            // ORE debug output: how long this update takes, and how long nothing asked for one (Windows held the window).
            var debug = ORE.DebugLog.On;
            var began = Stopwatch.GetTimestamp();
            if (debug && LastUpdateEnd != 0 && Milliseconds(LastUpdateEnd, began) >= 1000)
                ORE.DebugLog.Write("slow", "no frame for " + Milliseconds(LastUpdateEnd, began) + " ms");
            try
            {
                WatchdogToken.Ping();
                CurrentFrame.Clear();
                if (Game.State != null)
                {
                    Game.State.Update(CurrentFrame, TotalRealSeconds);
                    CurrentFrame.Sort();
                }
            }
            finally
            {
                Profiler.Stop();
                LastUpdateEnd = Stopwatch.GetTimestamp();
                if (debug && Milliseconds(began, LastUpdateEnd) >= 250)
                    ORE.DebugLog.Write("slow", "one update took " + Milliseconds(began, LastUpdateEnd) + " ms");
            }
        }

        long LastUpdateEnd;

        static long Milliseconds(long from, long to) => (to - from) * 1000 / Stopwatch.Frequency;
    }
}
