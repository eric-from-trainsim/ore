// ORE - Other Route Editor
// File: TrackDb/WorkProgress.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-28 17:23 UTC  Created. User: a progress indicator while the track database is checked or rebuilt.

using System;
using System.Diagnostics;

namespace ORE.TrackDb
{
    /// <summary>How far a long piece of work has come. The thread that does the work follows one of these; the code it runs
    /// says which step it is at (Step, At) without knowing who looks. Nothing happens on a thread that follows none.
    /// A window reads Text, Count and Fraction from its own thread.</summary>
    public sealed class WorkProgress
    {
        [ThreadStatic] static WorkProgress Current;

        public readonly Stopwatch Clock = Stopwatch.StartNew();
        volatile string text = "Starting";
        volatile int done, total;
        // Part of the whole this step stands for (0 to 1), and the part of the whole all steps now fall in.
        double stepFrom, stepTo, partFrom, partTo = 1;
        string partName = "";
        long stepStart;

        /// <summary>What is being done now.</summary>
        public string Text => text;
        /// <summary>Done and total of this step; total 0 = not counted.</summary>
        public (int Done, int Total) Count => (Math.Min(done, total), total);
        /// <summary>The whole work, 0 to 1. The shares of the steps are measured on large routes, so it is an estimate.</summary>
        public double Fraction
        {
            get
            {
                var all = total;
                var inside = all > 0 ? Math.Min(1.0, (double)done / all) : 0;
                return Math.Max(0, Math.Min(1, stepFrom + (stepTo - stepFrom) * inside));
            }
        }

        sealed class Following : IDisposable
        {
            public WorkProgress Before;
            public void Dispose()
            {
                Current?.Log();
                Current = Before;
            }
        }

        /// <summary>The steps of this thread are told to this progress until the result is disposed.</summary>
        public IDisposable Follow()
        {
            var following = new Following { Before = Current };
            Current = this;
            return following;
        }

        /// <summary>The next steps make up this part of the whole work; name goes in front of their text ("Track: ...").</summary>
        public static void Part(double from, double to, string name = "")
        {
            var p = Current;
            if (p == null) return;
            p.partFrom = from; p.partTo = to; p.partName = name;
        }

        /// <summary>A new step: from and to are its share of the part; total = how many things At will count.</summary>
        public static void Step(string what, double from, double to, int total = 0)
        {
            var p = Current;
            if (p == null) return;
            p.Log();
            p.total = 0;
            p.done = 0;
            p.stepFrom = p.partFrom + (p.partTo - p.partFrom) * from;
            p.stepTo = p.partFrom + (p.partTo - p.partFrom) * to;
            p.total = total;
            p.text = p.partName.Length > 0 ? p.partName + what : char.ToUpperInvariant(what[0]) + what.Substring(1);
        }

        /// <summary>So many of the step's things are done.</summary>
        public static void At(int count)
        {
            var p = Current;
            if (p != null) p.done = count;
        }

        /// <summary>One more of the step's things is done.</summary>
        public static void Next()
        {
            var p = Current;
            if (p != null) p.done++;
        }

        void Log()
        {
            var now = Clock.ElapsedMilliseconds;
            if (DebugLog.On && now > stepStart) DebugLog.Write("progress", text + ", " + (now - stepStart) + " ms");
            stepStart = now;
        }
    }
}
