// ORE - Other Route Editor
// File: Orts/OrtsProgram.cs
//
// Change history:
//   2026-12-15 18:05 UTC  Created from Open Rails 1.6.1 RunActivity/Program.cs. Keeps the static
//                         fields the viewer code reads (Program.Simulator, Program.Viewer, ...);
//                         Main() removed because ORE has its own entry point.
//   2026-12-15 18:10 UTC  Added EditorMode (viewer runs with no player train).
//   2026-12-15 23:17 UTC  Renamed: ORE = Other Route Editor.
//
// Original: COPYRIGHT 2009 - 2022 by the Open Rails project. GPL-3.0-or-later.

using Orts.Simulation;
using Orts.Viewer3D;
using Orts.Viewer3D.Debugging;
using ORTS.Common;

namespace Orts
{
    static class Program
    {
        public static Simulator Simulator;
        public static Viewer Viewer;
        public static MapViewer MapForm;
        public static SoundDebugForm SoundDebugForm;
        public static ORTraceListener ORTraceListener;
        public static string logFileName = "";          // contains path to file
        public static string EvaluationFilename = "";   // contains path to file

        /// <summary>ORE: true when the viewer runs as the route editor viewport (no train, no activity).</summary>
        public static bool EditorMode;
    }
}
