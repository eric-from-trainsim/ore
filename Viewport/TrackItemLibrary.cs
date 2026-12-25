// ORE - Other Route Editor
// File: Viewport/TrackItemLibrary.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-19 19:45 UTC  Created (P4). Track item kinds, the P4 settings (Settings > Items) and the library entries
//                         for them: "(Signals)" from sigcfg.dat's SignalShapes, "(Speed posts)" from speedpost.dat sets
//                         (limit, warning, resume, mile post), "(Track items)" Platform, Siding, Car spawner, Sound
//                         region. .ref entries of kind Signal, LevelCr, Pickup, Hazard and CarSpawner are items too.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using ORE.Formats;
using ORE.TrackDb;
using Orts.Formats.Msts;

namespace Orts.Viewer3D
{
    using MstsSignalShape = Orts.Formats.Msts.SignalShape;
    public enum ItemKind { None, Platform, Siding, Signal, SpeedLimit, SpeedWarning, SpeedResume, Milepost, LevelCrossing, Pickup, Hazard, CarSpawner, SoundRegion }

    /// <summary>Settings > Items (P4).</summary>
    public static class ItemSettings
    {
        static ORE.EditorSettings S => ORE.EditorSettings.Current;
        public static float LinesideOffset => Math.Max(0f, S.GetFloat("linesideOffset", 3f));
        public static bool LinesideRight => !(S.GetString("linesideSide", "right") ?? "right").Trim().StartsWith("l", StringComparison.OrdinalIgnoreCase);
        public static float SnapDistance => Math.Max(0.5f, S.GetFloat("itemSnapDistance", 4f));
        public static float PostSpanDistance => Math.Max(0f, S.GetFloat("postSpanDistance", 15f));
        public static float PlatformLength => Math.Max(2f, S.GetFloat("platformLength", 100f));
        public static float SidingLength => Math.Max(2f, S.GetFloat("sidingLength", 100f));
        public static float CarSpawnerLength => Math.Max(2f, S.GetFloat("carSpawnerLength", 50f));
        public static float SignalLinkSearch => Math.Max(50f, S.GetFloat("signalLinkSearch", 1000f));
        public static float AutoSignalBeforeJunction => Math.Max(0f, S.GetFloat("autoSignalBeforeJunction", 50f));
        public static float AutoSignalAfterPlatform => Math.Max(0f, S.GetFloat("autoSignalAfterPlatform", 10f));
        public static float AutoSignalBlockInterval => S.GetFloat("autoSignalBlockInterval", 0f);
        public static float GantryInterval => Math.Max(5f, S.GetFloat("gantryInterval", 50f));
        public static float DefaultSpeedLimit => S.GetFloat("defaultSpeedLimit", 60f);
    }

    /// <summary>One Speedpost_Set of speedpost.dat.</summary>
    public sealed class SpeedpostSet
    {
        public string Name = "";
        public string SignShape, WarningShape, ResumeShape, MilepostShape;
        public float[] SignData, WarningData, ResumeData, MilepostData;   // count, then x y z angle per sign face
        public string DigitTex = "", MilepostDigitTex = "";
        public string TextSize = "0.08 1 0", MilepostTextSize = "0.08 1 0";

        public (string Shape, float[] Data, string Tex, string Size) For(ItemKind kind)
        {
            switch (kind)
            {
                case ItemKind.SpeedWarning: return (WarningShape, WarningData, DigitTex, TextSize);
                case ItemKind.SpeedResume: return (ResumeShape, ResumeData, DigitTex, TextSize);
                case ItemKind.Milepost: return (MilepostShape, MilepostData, MilepostDigitTex, MilepostTextSize);
                default: return (SignShape, SignData, DigitTex, TextSize);
            }
        }
    }

    public static class TrackItemLibrary
    {
        public const string SignalClass = "(Signals)";
        public const string PostClass = "(Speed posts)";
        public const string ItemClass = "(Track items)";

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>The route's signal configuration (route\OpenRails\sigcfg.dat first, as Open Rails reads it).</summary>
        public static SignalConfigurationFile Sigcfg;
        public static readonly List<SpeedpostSet> PostSets = new List<SpeedpostSet>();

        /// <summary>.ref kinds that make track database items.</summary>
        public static readonly HashSet<string> RefKinds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "Signal", "LevelCr", "Pickup", "Hazard", "CarSpawner", "Platform", "Siding", "Speedpost", "SoundRegion" };

        public static ItemKind KindOf(LibraryEntry e)
        {
            if (e == null) return ItemKind.None;
            if (e.Extra.TryGetValue("Item", out var item) && Enum.TryParse(item, true, out ItemKind k)) return k;
            switch (e.Kind.Trim().ToLowerInvariant())
            {
                case "signal": return ItemKind.Signal;
                case "levelcr": return ItemKind.LevelCrossing;
                case "pickup": return ItemKind.Pickup;
                case "hazard": return ItemKind.Hazard;
                case "carspawner": return ItemKind.CarSpawner;
                case "platform": return ItemKind.Platform;
                case "siding": return ItemKind.Siding;
                default: return ItemKind.None;   // .ref speed posts carry no speedpost.dat set: use "(Speed posts)"
            }
        }

        public static bool IsLineside(ItemKind k) => k == ItemKind.Signal || k == ItemKind.SpeedLimit || k == ItemKind.SpeedWarning || k == ItemKind.SpeedResume || k == ItemKind.Milepost;
        public static bool IsPost(ItemKind k) => k == ItemKind.SpeedLimit || k == ItemKind.SpeedWarning || k == ItemKind.SpeedResume || k == ItemKind.Milepost;

        /// <summary>The sigcfg.dat MstsSignalShape for a shape file name (case ignored), or null.</summary>
        public static MstsSignalShape ShapeFor(string fileName)
        {
            if (Sigcfg?.SignalShapes == null || string.IsNullOrEmpty(fileName)) return null;
            var name = Path.GetFileName(fileName);
            foreach (var pair in Sigcfg.SignalShapes)
                if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase) || string.Equals(pair.Value.ShapeFileName, name, StringComparison.OrdinalIgnoreCase))
                    return pair.Value;
            return null;
        }

        /// <summary>Read sigcfg.dat and speedpost.dat and add the item entries to the library.</summary>
        public static void AddEntries(ReferenceLibrary lib, string routePath)
        {
            try
            {
                var orFile = Path.Combine(routePath, "OpenRails", "sigcfg.dat");
                var mstsFile = Path.Combine(routePath, "sigcfg.dat");
                Sigcfg = File.Exists(orFile) ? new SignalConfigurationFile(orFile, true) : File.Exists(mstsFile) ? new SignalConfigurationFile(mstsFile, false) : null;
            }
            catch (Exception error)
            {
                Sigcfg = null;
                Trace.TraceWarning("ORE items: sigcfg.dat not read: {0}", error.Message);
            }
            if (Sigcfg?.SignalShapes != null)
            {
                foreach (var shape in Sigcfg.SignalShapes.Values.OrderBy(s => s.Description ?? s.ShapeFileName))
                {
                    var e = new LibraryEntry { Kind = "Signal", Class = SignalClass, Description = string.IsNullOrEmpty(shape.Description) ? shape.ShapeFileName : shape.Description, Source = "sigcfg.dat" };
                    e.Filenames.Add(shape.ShapeFileName);
                    e.Extra["Item"] = ItemKind.Signal.ToString();
                    lib.Entries.Add(e);
                }
            }
            PostSets.Clear();
            try { ReadSpeedposts(Path.Combine(routePath, "speedpost.dat")); }
            catch (Exception error) { Trace.TraceWarning("ORE items: speedpost.dat not read: {0}", error.Message); }
            for (var i = 0; i < PostSets.Count; i++)
            {
                var set = PostSets[i];
                foreach (var (kind, label) in new[] { (ItemKind.SpeedLimit, "speed limit"), (ItemKind.SpeedWarning, "speed warning"), (ItemKind.SpeedResume, "speed resume"), (ItemKind.Milepost, "mile post") })
                {
                    var shape = set.For(kind).Shape;
                    if (string.IsNullOrEmpty(shape)) continue;
                    var e = new LibraryEntry { Kind = "Speedpost", Class = PostClass, Description = set.Name + ": " + label, Source = "speedpost.dat" };
                    e.Filenames.Add(shape);
                    e.Extra["Item"] = kind.ToString();
                    e.Extra["PostSet"] = i.ToString(Inv);
                    lib.Entries.Add(e);
                }
            }
            foreach (var (kind, label) in new[] { (ItemKind.Platform, "Platform"), (ItemKind.Siding, "Siding"), (ItemKind.CarSpawner, "Car spawner (road)"), (ItemKind.SoundRegion, "Sound region") })
            {
                var e = new LibraryEntry { Kind = kind.ToString(), Class = ItemClass, Description = label, Source = "ORE" };
                e.Extra["Item"] = kind.ToString();
                lib.Entries.Add(e);
            }
            Trace.TraceInformation("ORE items: {0} signal shapes, {1} speed post sets", Sigcfg?.SignalShapes?.Count ?? 0, PostSets.Count);
        }

        static void ReadSpeedposts(string path)
        {
            if (!File.Exists(path)) return;
            var doc = StfDocument.FromBytes(File.ReadAllBytes(path));
            foreach (var setBlock in doc.Blocks.Where(b => b.Name.Equals("Speedpost_Set", StringComparison.OrdinalIgnoreCase)))
            {
                var set = new SpeedpostSet { Name = Val(setBlock, "Name") ?? "Speed posts" };
                (string, float[]) ShapeOf(string name)
                {
                    var b = setBlock.Block(name);
                    if (b == null) return (null, null);
                    var v = b.Values.Select(x => x.Raw.Trim('"')).ToList();
                    if (v.Count < 2) return (null, null);
                    var nums = v.Skip(1).Select(x => float.TryParse(x, NumberStyles.Float, Inv, out var f) ? f : 0f).ToArray();
                    return (v[0], nums);
                }
                (set.SignShape, set.SignData) = ShapeOf("Speed_Sign_Shape");
                (set.WarningShape, set.WarningData) = ShapeOf("Speed_Warning_Sign_Shape");
                (set.ResumeShape, set.ResumeData) = ShapeOf("Speed_Resume_Sign_Shape");
                (set.MilepostShape, set.MilepostData) = ShapeOf("Milepost_Shape");
                set.DigitTex = Val(setBlock, "Speed_Digit_Tex") ?? "";
                set.MilepostDigitTex = Val(setBlock, "Milepost_Digit_Tex") ?? set.DigitTex;
                set.TextSize = AllVals(setBlock, "Speed_Text_Size") ?? set.TextSize;
                set.MilepostTextSize = AllVals(setBlock, "Milepost_Text_Size") ?? set.TextSize;
                PostSets.Add(set);
            }
        }

        static string Val(StfBlock b, string name) => b.Block(name)?.Values.FirstOrDefault()?.Raw.Trim('"');
        static string AllVals(StfBlock b, string name)
        {
            var v = b.Block(name)?.Values.Select(x => x.Raw).ToList();
            return v == null || v.Count == 0 ? null : string.Join(" ", v);
        }
    }
}
