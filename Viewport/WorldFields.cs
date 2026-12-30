// ORE - Other Route Editor
// File: Viewport/WorldFields.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-22 19:58 UTC  Created (MSTS guide gaps G7, G8, G9). Fields of a .w object that Open Rails' classes keep read-only or skip
//                         (platform side, crossing times, pickup capacity, detail level, transfer size...) are edited as
//                         the block's own text: name -> values. They travel with ObjectState / WorldObjectEdit, so Undo
//                         and Save treat them like the other values. FieldRows says which rows the F2 window shows.
//   2026-12-26 23:04 UTC  User: collision of a static object as a choice (none, switched off, immovable, buffer).
//   2026-12-30 21:05 UTC  User: StaticDetailLevel is any whole number, below 0 too, also for track, dynamic track and forests.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using Orts.Formats.Msts;

namespace Orts.Viewer3D
{
    /// <summary>Edited fields of a world object: block name to the text between its brackets. Null = none edited.</summary>
    public static class WorldFields
    {
        static readonly ConditionalWeakTable<WorldObject, Dictionary<string, string>> Edited = new ConditionalWeakTable<WorldObject, Dictionary<string, string>>();
        static readonly ConditionalWeakTable<WorldObject, float[]> AsRead = new ConditionalWeakTable<WorldObject, float[]>();
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static Dictionary<string, string> Of(WorldObject w) => w != null && Edited.TryGetValue(w, out var fields) ? fields : null;

        /// <summary>Sets the edited fields (the dictionary is not changed afterwards) and what the 3D view shows of them.</summary>
        public static void Set(WorldObject w, Dictionary<string, string> fields)
        {
            if (w == null) return;
            Edited.Remove(w);
            if (fields == null) fields = new Dictionary<string, string>();
            if (fields.Count > 0) Edited.Add(w, fields);
            // What Open Rails' classes hold of them; the values as read come back when an edit is undone.
            if (w is TransferObj transfer)
            {
                var read = AsRead.GetValue(w, _ => new[] { transfer.Width, transfer.Height });
                transfer.Width = Number(fields, "Width", out var width) ? width : read[0];
                transfer.Height = Number(fields, "Height", out var height) ? height : read[1];
            }
            else if (w is TrackObj track)
            {
                var read = AsRead.GetValue(w, _ => new[] { (float)track.SectionIdx });
                track.SectionIdx = fields.TryGetValue("SectionIdx", out var text) && uint.TryParse(text, NumberStyles.Integer, Inv, out var shape) ? shape : (uint)read[0];
            }
        }

        static bool Number(Dictionary<string, string> fields, string name, out float value)
        {
            value = 0;
            return fields.TryGetValue(name, out var text) && float.TryParse(text, NumberStyles.Float, Inv, out value);
        }

        public static bool Same(Dictionary<string, string> a, Dictionary<string, string> b)
        {
            if ((a?.Count ?? 0) != (b?.Count ?? 0)) return false;
            return a == null || a.All(p => b.TryGetValue(p.Key, out var v) && v == p.Value);
        }

        public static Dictionary<string, string> With(Dictionary<string, string> fields, string name, string value)
        {
            var result = fields == null ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) : new Dictionary<string, string>(fields, StringComparer.OrdinalIgnoreCase);
            result[name] = value;
            return result;
        }
    }

    /// <summary>One row of the F2 window's property table.</summary>
    public sealed class FieldRow
    {
        public string Label, Help;
        /// <summary>Block in the .w object, and which of its values.</summary>
        public string Block;
        public int Index;
        /// <summary>Choices (text, bits) for a row that sets bits; null = a number.</summary>
        public (string Text, uint Bits)[] Choices;
        public uint Mask;
        /// <summary>The bits are written as 8 hex digits (flags), else decimal.</summary>
        public bool Hex;

        /// <summary>The rows for an object; blocks = the blocks its .w text has.</summary>
        public static List<FieldRow> For(WorldObject w, ICollection<string> blocks)
        {
            var rows = new List<FieldRow>();
            if (w == null || w is SoundSourceObj || w is SoundRegionObj) return rows;
            void Num(string label, string block, int index, string help) => rows.Add(new FieldRow { Label = label, Block = block, Index = index, Help = help });
            void DetailLevel() => Num("StaticDetailLevel", "StaticDetailLevel", 0, "Any whole number. The object is shown when the scenery detail (Open Rails: World object density) is at least this, 0 = always. 2 or 3 on track = no overhead wire. Save puts the object under a Tr_Watermark of this level (10 for all above 10), which is what Open Rails reads");
            if (w is TrackObj || w is DyntrackObj) { DetailLevel(); return rows; }
            void Choice(string label, string block, uint mask, bool hex, string help, params (string, uint)[] choices) =>
                rows.Add(new FieldRow { Label = label, Block = block, Mask = mask, Hex = hex, Help = help, Choices = choices });
            if (!(w is ForestObj) && !(w is TransferObj) && !(w is PlatformObj) && !(w is SidingObj) && !(w is CarSpawnerObj))
            {
                Choice("Shadow", "StaticFlags", 0x1E000, true, "Shadow the object casts (Open Rails draws the object's real shadow for any of these)",
                    ("None", 0), ("Round", 0x2000), ("Rectangular", 0x4000), ("Treeline", 0x8000), ("Dynamic", 0x10000));
                Choice("Terrain object", "StaticFlags", 0x40000, true, "The object is part of the ground, such as a road, a platform top or a hill side (MSTS: shadows fall on it). Open Rails reads it but does nothing with it", ("No", 0), ("Yes", 0x40000));
            }
            switch (w)
            {
                case TransferObj _:
                    Num("Width (m)", "Width", 0, "Size of the transfer along its X axis");
                    Num("Height (m)", "Height", 0, "Size of the transfer along its Z axis");
                    break;
                case PlatformObj _:
                    Choice("Platform side", "PlatformData", 6, true, "Side of the track the platform is on; Open Rails opens the doors there", ("Not set", 0), ("Left", 2), ("Right", 4), ("Both", 6));
                    break;
                case LevelCrossingObj _:
                    Num("Warning time (s)", "LevelCrParameters", 0, "The crossing closes this long before the train arrives");
                    Num("Minimum distance (m)", "LevelCrParameters", 1, "The crossing is closed at least from this distance");
                    Num("Crash probability (%)", "CrashProbability", 0, "MSTS: chance that a car stands on the crossing");
                    Num("Timing: warning (s)", "LevelCrTiming", 0, "First value of LevelCrTiming");
                    Num("Timing: serious (s)", "LevelCrTiming", 1, "Second value of LevelCrTiming");
                    Num("Timing: animation (s)", "LevelCrTiming", 2, "Third value of LevelCrTiming: duration of the gates' animation");
                    Choice("Shown", "LevelCrData", 1, true, "Hidden crossings still stop the road traffic", ("Yes", 0), ("Hidden", 1));
                    Choice("Sound", "LevelCrData", 6, true, "Silent: no bell", ("On", 0), ("Silent", 6));
                    break;
                case PickupObj _:
                    Num("Pickup type", "PickupType", 0, "1 freight grain, 2 freight coal, 3 freight gravel, 4 freight sand, 5 water, 6 coal, 7 diesel, 8 wood, 9 sand, 10 freight general, 11 freight livestock, 12 freight fuel, 13 freight milk, 14 special mail, 15 container");
                    Num("Speed from (m/s)", "SpeedRange", 0, "Lowest speed at which the pickup works");
                    Num("Speed to (m/s)", "SpeedRange", 1, "Highest speed at which the pickup works");
                    Num("Capacity (kg)", "PickupCapacity", 0, "Quantity available (0 = no limit)");
                    Num("Fill rate (kg/s)", "PickupCapacity", 1, "How fast it fills (0 = Open Rails' own rate)");
                    break;
            }
            DetailLevel();
            if (w is StaticObj && blocks.Any(b => b.Equals(WorldFileWriter.CollisionField, StringComparison.OrdinalIgnoreCase)))
                Choice("Collision", WorldFileWriter.CollisionField, 3, true, "What happens in MSTS when a train hits the object: nothing, it stands firm, or it works as a buffer. Open Rails does not use it",
                    ("None", 0), ("Switched off", 1), ("Immovable", 2), ("Buffer", 3));
            else if (blocks.Any(b => b.Equals("CollideFlags", StringComparison.OrdinalIgnoreCase)))
                Num("Collision flags", "CollideFlags", 0, "Collision setting as MSTS writes it (a number). Open Rails does not use it");
            return rows;
        }

        static List<string> Parts(string values) => (values ?? "").Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).ToList();

        /// <summary>What the row shows for a block's values ("" = the object has no such value).</summary>
        public string Shown(string values)
        {
            var parts = Parts(values);
            if (Choices == null) return parts.Count > Index ? parts[Index] : "";
            var bits = Bits(parts);
            foreach (var c in Choices) if ((bits & Mask) == c.Bits) return c.Text;
            return Choices[0].Text;
        }

        uint Bits(List<string> parts) => parts.Count > 0 && uint.TryParse(parts[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b) ? b : 0;

        /// <summary>The block's values with this row changed, or null with the problem.</summary>
        public string Changed(string values, string shown, out string problem)
        {
            problem = null;
            var parts = Parts(values);
            shown = (shown ?? "").Trim();
            if (Choices != null)
            {
                var bits = (Bits(parts) & ~Mask) | Choices.First(c => c.Text == shown).Bits;
                var text = bits.ToString("x8", CultureInfo.InvariantCulture);
                if (parts.Count == 0) parts.Add(text); else parts[0] = text;
                return string.Join(" ", parts);
            }
            if (Block == "StaticDetailLevel")
            {
                // A 32-bit number in the .w format; as an int, so large ones are not rounded.
                if (!int.TryParse(shown, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var level))
                {
                    problem = Label + ": a whole number (" + int.MinValue.ToString(CultureInfo.InvariantCulture) + " to " + int.MaxValue.ToString(CultureInfo.InvariantCulture) + ")";
                    return null;
                }
                return level.ToString(CultureInfo.InvariantCulture);
            }
            if (!float.TryParse(shown, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || float.IsNaN(number) || float.IsInfinity(number) || number < 0)
            {
                problem = Label + ": a number, 0 or more";
                return null;
            }
            if ((Block == "Width" || Block == "Height") && number <= 0) { problem = Label + " must be more than 0"; return null; }
            var whole = Block == "PickupType" || Block == "CollideFlags" || Block == "CrashProbability";
            if (whole && number != Math.Floor(number)) { problem = Label + ": a whole number"; return null; }
            var need = Block == "LevelCrTiming" ? 3 : Block == "LevelCrParameters" || Block == "SpeedRange" || Block == "PickupCapacity" || Block == "PickupType" ? 2 : 1;
            while (parts.Count < need) parts.Add("0");
            parts[Index] = number.ToString("0.######", CultureInfo.InvariantCulture);
            return string.Join(" ", parts);
        }
    }
}
