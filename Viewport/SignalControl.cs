// ORE - Other Route Editor
// File: Viewport/SignalControl.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-16 02:25 UTC  Created. Setting signal aspects in the viewport. The editor runs no trains and no signal
//                         scripts, so each head keeps the aspect it is given: SignalHead.state plus the draw state
//                         from the head's sigcfg type (def_draw_state), which Open Rails' signal shapes draw.
//                         Only aspects the head's type defines are used. A viewing aid only: nothing is saved.
//   2026-12-16 02:28 UTC  Version (goes up on every change; signal arrows rebuild).

using System.Collections.Generic;
using System.Linq;
using Orts.Formats.Msts;
using Orts.Simulation.Signalling;

namespace Orts.Viewer3D
{
    public static class SignalControl
    {
        /// <summary>Goes up whenever an aspect is set.</summary>
        public static volatile int Version;
        /// <summary>The signal heads of a selected signal object (SignalObj with SignalUnits), or an empty list.</summary>
        public static List<SignalHead> HeadsOf(Viewer viewer, EditorObject obj)
        {
            var heads = new List<SignalHead>();
            if (!(obj?.Source is SignalObj signal) || signal.SignalUnits?.Units == null || viewer.Simulator.Signals == null)
                return heads;
            foreach (var unit in signal.SignalUnits.Units)
            {
                var found = viewer.Simulator.Signals.FindByTrItem(unit.TrItem);
                if (found.HasValue && found.Value.Value != null && !heads.Contains(found.Value.Value))
                    heads.Add(found.Value.Value);
            }
            return heads;
        }

        /// <summary>Aspects defined by any of the heads, most restrictive first.</summary>
        public static List<MstsSignalAspect> AspectsOf(IEnumerable<SignalHead> heads)
        {
            return heads.Where(h => h.signalType?.Aspects != null)
                .SelectMany(h => h.signalType.Aspects.Select(a => a.Aspect))
                .Distinct().OrderBy(a => a).ToList();
        }

        /// <summary>Show this aspect on a head; when the head's type lacks it, the nearest defined aspect.</summary>
        public static void SetAspect(SignalHead head, MstsSignalAspect wanted)
        {
            var defined = head.signalType?.Aspects?.Select(a => a.Aspect).OrderBy(a => a).ToList();
            if (defined == null || defined.Count == 0)
                return;
            var aspect = defined.Contains(wanted) ? wanted
                : defined.Where(a => a <= wanted).DefaultIfEmpty(defined[0]).Max();
            head.state = aspect;
            head.draw_state = head.def_draw_state(aspect);
            Version++;
        }

        /// <summary>Every head of every signal to its least (clear) or most (stop) restrictive aspect. Returns the head count.</summary>
        public static int SetAll(Viewer viewer, bool clear)
        {
            var objects = viewer.Simulator.Signals?.SignalObjects;
            if (objects == null)
                return 0;
            var count = 0;
            foreach (var signal in objects)
            {
                if (signal?.SignalHeads == null)
                    continue;
                foreach (var head in signal.SignalHeads)
                {
                    var defined = head.signalType?.Aspects?.Select(a => a.Aspect).ToList();
                    if (defined == null || defined.Count == 0)
                        continue;
                    SetAspect(head, clear ? defined.Max() : defined.Min());
                    count++;
                }
            }
            return count;
        }

        /// <summary>Readable aspect name, e.g. APPROACH_1 -> "Approach 1".</summary>
        public static string Name(MstsSignalAspect aspect)
        {
            var text = aspect.ToString().Replace('_', ' ').ToLowerInvariant();
            return char.ToUpperInvariant(text[0]) + text.Substring(1);
        }
    }
}
