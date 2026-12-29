// ORE - Other Route Editor
// File: Formats/Core/WorldBlocks.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-17 22:28 UTC  Created (P2 object placement). The .w block text of a new object made from a library entry,
//                         and the text of an empty .w / .ws file. Layout follows MSTS RE files:
//                         Static, Gantry and CollideObject get UiD, FileName,
//                         StaticFlags, Position, QDirection, VDbId, StaticDetailLevel; Transfer adds Width/Height and
//                         uses the texture as FileName; Forest gets TreeTexture, ScaleRange, Area, Population, TreeSize.
//                         Position and rotation are placeholders: the world writer replaces UiD, Position and
//                         QDirection when it saves (as for pasted objects).
//   2026-12-18 13:57 UTC  P3: track shape entries make a TrackObj block (MSTS RE layout: UiD, SectionIdx, Elevation,
//                         [JNodePosn for junction shapes, with the tile], CollideFlags 39, FileName, StaticFlags 00200180,
//                         Position, QDirection, VDbId).
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
//   2026-12-29 02:37 UTC  Forests without an area or number of trees of their own get those of the Forest tab (ForestArea, ForestTrees).

using System;
using System.Globalization;
using System.Text;

namespace ORE.Formats
{
    public static class WorldBlocks
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public const string WorldHeader = "SIMISA@@@@@@@@@@JINX0w0t______";

        /// <summary>An empty .w file (what MSTS RE writes for a tile with no objects).</summary>
        public static string EmptyWorldFile() => WorldHeader + "\r\n\r\nTr_Worldfile (\r\n)";

        /// <summary>An empty .ws file.</summary>
        public static string EmptyWorldSoundFile() => WorldHeader + "\r\n\r\nTr_Worldsoundfile (\r\n)";

        /// <summary>StaticFlags for an entry: its own StaticFlags, else the shadow type from the .ref (Open Rails flag bits).</summary>
        public static uint StaticFlagsFor(LibraryEntry entry)
        {
            if (!string.IsNullOrWhiteSpace(entry.StaticFlags) && uint.TryParse(entry.StaticFlags.Trim(), NumberStyles.HexNumber, Inv, out var flags))
                return flags;
            switch ((entry.Shadow ?? "").Trim().ToUpperInvariant())
            {
                case "ROUND": return 0x2000;
                case "RECT": case "RECTANGULAR": return 0x4000;
                case "TREE": case "TREELINE": return 0x8000;
                case "DYNAMIC": return 0x10000;
                default: return 0;
            }
        }

        static string Q(string s)
        {
            s = s ?? "";
            return s.IndexOfAny(new[] { ' ', '\t', '(', ')', '"' }) >= 0 ? "\"" + s.Replace("\"", "'") + "\"" : s;
        }

        /// <summary>Area in metres and number of trees of a new forest whose entry names none.</summary>
        public static volatile string ForestArea = "50 50", ForestTrees = "50";

        static string Extra(LibraryEntry e, string name, string fallback)
        {
            if (e.Extra.TryGetValue(name, out var text) && !string.IsNullOrWhiteSpace(text))
                return text.Trim();
            return fallback;
        }

        /// <summary>The .w block for a new object of this entry using the given file name (one of entry.Filenames).
        /// Null when the kind can not be placed. Tabs and CRLF as in MSTS files; the block starts at its name.</summary>
        public static string NewObjectBlock(LibraryEntry entry, string fileName, uint uid, int tileX = 0, int tileZ = 0)
        {
            if (entry.IsDynamic)
                return null;   // dynamic track blocks are made with their sections (DynamicTrackBlocks)
            if (entry.IsTrackShape)
                return NewTrackBlock(entry.TrackShapeIndex, fileName, uid, entry.IsJunctionShape, tileX, tileZ);
            var kind = entry.Kind.Trim();
            var flags = StaticFlagsFor(entry).ToString("x8", Inv);
            var sb = new StringBuilder();
            switch (kind.ToLowerInvariant())
            {
                case "static":
                case "gantry":
                case "collideobject":
                    var name = kind.Equals("gantry", StringComparison.OrdinalIgnoreCase) ? "Gantry"
                        : kind.Equals("collideobject", StringComparison.OrdinalIgnoreCase) ? "CollideObject" : "Static";
                    sb.Append(name).Append(" (\r\n");
                    sb.Append("\t\tUiD ( ").Append(uid.ToString(Inv)).Append(" )\r\n");
                    sb.Append("\t\tFileName ( ").Append(Q(fileName)).Append(" )\r\n");
                    sb.Append("\t\tStaticFlags ( ").Append(flags).Append(" )\r\n");
                    sb.Append("\t\tPosition ( 0 0 0 )\r\n");
                    sb.Append("\t\tQDirection ( 0 0 0 1 )\r\n");
                    sb.Append("\t\tVDbId ( 4294967294 )\r\n");
                    sb.Append("\t\tStaticDetailLevel ( 0 )\r\n");
                    sb.Append("\t)");
                    return sb.ToString();
                case "transfer":
                    sb.Append("Transfer (\r\n");
                    sb.Append("\t\tUiD ( ").Append(uid.ToString(Inv)).Append(" )\r\n");
                    sb.Append("\t\tWidth ( ").Append(Extra(entry, "Width", "10")).Append(" )\r\n");
                    sb.Append("\t\tHeight ( ").Append(Extra(entry, "Height", "10")).Append(" )\r\n");
                    sb.Append("\t\tFileName ( ").Append(Q(fileName)).Append(" )\r\n");
                    sb.Append("\t\tStaticFlags ( ").Append(flags).Append(" )\r\n");
                    sb.Append("\t\tPosition ( 0 0 0 )\r\n");
                    sb.Append("\t\tQDirection ( 0 0 0 1 )\r\n");
                    sb.Append("\t\tVDbId ( 4294967294 )\r\n");
                    sb.Append("\t\tStaticDetailLevel ( 0 )\r\n");
                    sb.Append("\t)");
                    return sb.ToString();
                case "forest":
                    sb.Append("Forest (\r\n");
                    sb.Append("\t\tUiD ( ").Append(uid.ToString(Inv)).Append(" )\r\n");
                    sb.Append("\t\tTreeTexture ( ").Append(Q(fileName)).Append(" )\r\n");
                    sb.Append("\t\tScaleRange ( ").Append(Extra(entry, "ScaleRange", "1 1")).Append(" )\r\n");
                    sb.Append("\t\tArea ( ").Append(Extra(entry, "Area", ForestArea)).Append(" )\r\n");
                    sb.Append("\t\tPopulation ( ").Append(Extra(entry, "Population", ForestTrees)).Append(" )\r\n");
                    sb.Append("\t\tTreeSize ( ").Append(Extra(entry, "TreeSize", "8 10")).Append(" )\r\n");
                    sb.Append("\t\tStaticFlags ( ").Append(flags).Append(" )\r\n");
                    sb.Append("\t\tPosition ( 0 0 0 )\r\n");
                    sb.Append("\t\tQDirection ( 0 0 0 1 )\r\n");
                    sb.Append("\t\tVDbId ( 4294967294 )\r\n");
                    sb.Append("\t\tStaticDetailLevel ( 0 )\r\n");
                    sb.Append("\t)");
                    return sb.ToString();
                default:
                    return null;
            }
        }

        /// <summary>A TrackObj block (MSTS RE layout). Junction shapes get JNodePosn with the tile; its x y z are
        /// kept in step with Position by the world writer.</summary>
        public static string NewTrackBlock(uint shapeIndex, string fileName, uint uid, bool junction, int tileX, int tileZ)
        {
            var sb = new StringBuilder();
            sb.Append("TrackObj (\r\n");
            sb.Append("\t\tUiD ( ").Append(uid.ToString(Inv)).Append(" )\r\n");
            sb.Append("\t\tSectionIdx ( ").Append(shapeIndex.ToString(Inv)).Append(" )\r\n");
            sb.Append("\t\tElevation ( 0 )\r\n");
            if (junction)
                sb.Append("\t\tJNodePosn ( ").Append(tileX.ToString(Inv)).Append(' ').Append(tileZ.ToString(Inv)).Append(" 0 0 0 )\r\n");
            sb.Append("\t\tCollideFlags ( 39 )\r\n");
            sb.Append("\t\tFileName ( ").Append(Q(fileName)).Append(" )\r\n");
            sb.Append("\t\tStaticFlags ( 00200180 )\r\n");
            sb.Append("\t\tPosition ( 0 0 0 )\r\n");
            sb.Append("\t\tQDirection ( 0 0 0 1 )\r\n");
            sb.Append("\t\tVDbId ( 4294967294 )\r\n");
            sb.Append("\t)");
            return sb.ToString();
        }

        static int sequence;
        static readonly Random random = new Random();

        /// <summary>The file name to use for the next placement (SequentialSelection / RandomSelection in the .ref).</summary>
        public static string NextFilename(LibraryEntry entry)
        {
            if (entry.Filenames.Count == 0) return "";
            if (entry.Filenames.Count == 1) return entry.Filenames[0];
            var method = (entry.SelectionMethod ?? "").Trim();
            if (method.Equals("RandomSelection", StringComparison.OrdinalIgnoreCase))
                lock (random) return entry.Filenames[random.Next(entry.Filenames.Count)];
            if (method.Equals("SequentialSelection", StringComparison.OrdinalIgnoreCase))
                return entry.Filenames[(sequence++ & int.MaxValue) % entry.Filenames.Count];
            return entry.Filenames[0];
        }

        /// <summary>A random number between from and to.</summary>
        public static float Between(float from, float to)
        {
            if (from == to) return from;
            lock (random) return (float)(from + (to - from) * random.NextDouble());
        }
    }
}
