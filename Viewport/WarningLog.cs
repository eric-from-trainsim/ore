// ORE - Other Route Editor
// File: Viewport/WarningLog.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-15 19:38 UTC  Created. Collects every warning and error written with Trace (ORE's and Open Rails'),
//                         de-duplicated, grouped by kind, with the place in the route each one refers to
//                         (world object by tile + UiD, track database node, or tile) for the Warnings window.
//   2026-12-15 23:17 UTC  Renamed: ORE = Other Route Editor.
//   2026-12-18 00:45 UTC  Warnings naming ORE's own temporary files (%TEMP%\ORE-place) get no place, so clicking one no
//                         longer jumps the camera to tile 0 0.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace ORE
{
    /// <summary>Where a warning points to in the route, as far as the message tells.</summary>
    enum WarningPlaceKind
    {
        None,
        /// <summary>World file object: TileX/TileZ of the .w file and the object's UiD.</summary>
        WorldObject,
        /// <summary>Track database node index (.tdb).</summary>
        TrackNode,
        /// <summary>Only the tile is known.</summary>
        Tile,
    }

    /// <summary>One distinct warning message (exact text), with how many times it was written.</summary>
    class WarningEntry
    {
        public string Message;
        public TraceEventType Level;
        public int Count;
        public WarningGroup Group;
        public WarningPlaceKind PlaceKind;
        public int TileX, TileZ;
        /// <summary>World object UiD (WorldObject) or track node index (TrackNode).</summary>
        public int Id;
        /// <summary>Raised when Count changes; used by the window to refresh the line.</summary>
        public bool Changed;

        public string PlaceText
        {
            get
            {
                switch (PlaceKind)
                {
                    case WarningPlaceKind.WorldObject: return string.Format(CultureInfo.InvariantCulture, "tile {0} {1}, object {2}", TileX, TileZ, Id);
                    case WarningPlaceKind.TrackNode: return string.Format(CultureInfo.InvariantCulture, "track node {0}", Id);
                    case WarningPlaceKind.Tile: return string.Format(CultureInfo.InvariantCulture, "tile {0} {1}", TileX, TileZ);
                    default: return "";
                }
            }
        }
    }

    /// <summary>Warnings of the same kind: the message with numbers and tile names taken out.</summary>
    class WarningGroup
    {
        public string Pattern;
        public TraceEventType Level;
        public readonly List<WarningEntry> Entries = new List<WarningEntry>();
        public int Count;
        public bool Changed;
    }

    /// <summary>
    /// Trace listener plus store. Added in OreLog.Start(), so warnings written while the launcher runs and
    /// while the route loads are kept too. Thread-safe: Open Rails writes from its loader, updater and render threads.
    /// </summary>
    class WarningLog : TraceListener
    {
        public static readonly WarningLog Current = new WarningLog();

        public readonly object Lock = new object();
        readonly Dictionary<string, WarningEntry> ByMessage = new Dictionary<string, WarningEntry>(StringComparer.Ordinal);
        readonly Dictionary<string, WarningGroup> ByPattern = new Dictionary<string, WarningGroup>(StringComparer.Ordinal);
        /// <summary>Groups in the order they first appeared.</summary>
        public readonly List<WarningGroup> Groups = new List<WarningGroup>();
        /// <summary>Total warnings written (with repeats).</summary>
        public int Total;
        /// <summary>Goes up on every change, so the window only refreshes when needed.</summary>
        public int Version;

        WarningLog()
            : base("ORE warnings")
        {
        }

        public override void TraceEvent(TraceEventCache eventCache, string source, TraceEventType eventType, int id, string format, params object[] args)
        {
            if (!IsKept(eventType))
                return;
            string message;
            try
            {
                message = args == null || args.Length == 0 ? format : string.Format(CultureInfo.InvariantCulture, format, args);
            }
            catch (FormatException)
            {
                message = format;
            }
            Add(eventType, message);
        }

        public override void TraceEvent(TraceEventCache eventCache, string source, TraceEventType eventType, int id, string message)
        {
            if (IsKept(eventType))
                Add(eventType, message);
        }

        public override void Fail(string message, string detailMessage)
        {
            Add(TraceEventType.Error, string.IsNullOrEmpty(detailMessage) ? message : message + " " + detailMessage);
        }

        // Plain Write/WriteLine is the log text (start-up steps, stack traces), not warnings.
        public override void Write(string message) { }
        public override void WriteLine(string message) { }

        static bool IsKept(TraceEventType eventType)
        {
            return eventType == TraceEventType.Warning || eventType == TraceEventType.Error || eventType == TraceEventType.Critical;
        }

        void Add(TraceEventType level, string message)
        {
            if (string.IsNullOrEmpty(message))
                return;
            message = message.Trim();
            lock (Lock)
            {
                Total++;
                Version++;
                if (ByMessage.TryGetValue(message, out var entry))
                {
                    entry.Count++;
                    entry.Changed = true;
                    entry.Group.Count++;
                    entry.Group.Changed = true;
                    return;
                }

                entry = new WarningEntry { Message = message, Level = level, Count = 1, Changed = true };
                FindPlace(entry);

                var pattern = Pattern(message);
                if (!ByPattern.TryGetValue(pattern, out var group))
                {
                    group = new WarningGroup { Pattern = pattern, Level = level };
                    ByPattern.Add(pattern, group);
                    Groups.Add(group);
                }
                if (level < group.Level)
                    group.Level = level; // Critical < Error < Warning: show the worst
                entry.Group = group;
                group.Entries.Add(entry);
                group.Count++;
                group.Changed = true;
                ByMessage.Add(message, entry);
            }
        }

        // "{TileX:-11538 TileZ:14422} track node 341 could not be found in TDB"
        //   (Orts.Formats.Msts TrackDatabaseFile: 341 is the UiD of the track object in that tile's .w file)
        static readonly Regex TileUid = new Regex(@"\{TileX:(-?\d+) TileZ:(-?\d+)\} track node (\d+)", RegexOptions.Compiled);
        // "w-011538+014422.w scenery object 3621 with StaticFlags ..." (Viewer3D Scenery.cs: UiD in that .w file)
        static readonly Regex WorldFileObject = new Regex(@"\bw([+-]\d+)([+-]\d+)\.w\b.*?\bobject (\d+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        // "Track node 204 pin 0 has invalid link ..." / "Ignored invalid track node 204 pin [0,0] ..."
        static readonly Regex TrackNodeIndex = new Regex(@"\b[Tt]rack node (\d+) pin\b", RegexOptions.Compiled);
        static readonly Regex TileOnly = new Regex(@"\{TileX:(-?\d+) TileZ:(-?\d+)\}", RegexOptions.Compiled);
        static readonly Regex WorldFileOnly = new Regex(@"\bw([+-]\d+)([+-]\d+)\.w\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        static void FindPlace(WarningEntry entry)
        {
            var text = entry.Message;
            if (text.IndexOf("ORE-place", StringComparison.OrdinalIgnoreCase) >= 0)
                return; // ORE's own temporary file, not a route tile
            var inv = CultureInfo.InvariantCulture;
            Match m;
            if ((m = TileUid.Match(text)).Success || (m = WorldFileObject.Match(text)).Success)
            {
                entry.PlaceKind = WarningPlaceKind.WorldObject;
                entry.TileX = int.Parse(m.Groups[1].Value, NumberStyles.AllowLeadingSign, inv);
                entry.TileZ = int.Parse(m.Groups[2].Value, NumberStyles.AllowLeadingSign, inv);
                entry.Id = int.Parse(m.Groups[3].Value, inv);
            }
            else if ((m = TrackNodeIndex.Match(text)).Success)
            {
                entry.PlaceKind = WarningPlaceKind.TrackNode;
                entry.Id = int.Parse(m.Groups[1].Value, inv);
            }
            else if ((m = TileOnly.Match(text)).Success || (m = WorldFileOnly.Match(text)).Success)
            {
                entry.PlaceKind = WarningPlaceKind.Tile;
                entry.TileX = int.Parse(m.Groups[1].Value, NumberStyles.AllowLeadingSign, inv);
                entry.TileZ = int.Parse(m.Groups[2].Value, NumberStyles.AllowLeadingSign, inv);
            }
        }

        static readonly Regex TileText = new Regex(@"\{TileX:-?\d+ TileZ:-?\d+\}", RegexOptions.Compiled);
        static readonly Regex WorldFileName = new Regex(@"\bw[+-]\d+[+-]\d+\.w\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex Number = new Regex(@"(?<![\w.])-?\d+(\.\d+)?(?![\w])", RegexOptions.Compiled);
        static readonly Regex HexFlags = new Regex(@"\b[0-9A-Fa-f]{8}\b", RegexOptions.Compiled);

        /// <summary>The kind of a warning: tile names, file line numbers, ids and flags replaced by #,
        /// so "track node 341 ..." and "track node 342 ..." fall in one group. File names (shapes) are kept.</summary>
        static string Pattern(string message)
        {
            var p = TileText.Replace(message, "{tile}");
            p = WorldFileName.Replace(p, "w-file");
            p = HexFlags.Replace(p, "#");
            p = Number.Replace(p, "#");
            return p;
        }
    }
}
