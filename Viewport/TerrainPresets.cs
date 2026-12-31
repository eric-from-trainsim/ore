// ORE - Other Route Editor
// File: Viewport/TerrainPresets.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-31 14:11 UTC  Created (user request): Preset 1 to 3 of the Terrain pane, one set for cut and fill and one for the brush. The values
//                         are ordinary settings (Settings > Presets), read when a preset is used. So are the names on the buttons.

using System;
using System.Globalization;
using ORE.Terrain;

namespace ORE
{
    /// <summary>Three saved sets of cut and fill values, and three of brush values (size, intensity, falloff).</summary>
    public static class TerrainPresets
    {
        public const int Count = 3;

        static string CutKey(int n, string value) => "cutFillPreset" + n + value;
        static string BrushKey(int n, string value) => "brushPreset" + n + value;
        static string Text(float value, string format) => value.ToString(format, CultureInfo.InvariantCulture);

        /// <summary>The names on the buttons.</summary>
        public static string CutFillName(int n) => Name(CutKey(n, "Name"), n);
        public static string BrushName(int n) => Name(BrushKey(n, "Name"), n);

        static string Name(string key, int n)
        {
            var name = EditorSettings.Current.GetString(key, "").Trim();
            return name.Length > 0 ? name : "Preset " + n;
        }

        public static CutFillSettings CutFill(int n)
        {
            var s = EditorSettings.Current;
            var c = new CutFillSettings();
            c.FormationHalfWidth = TerrainSession.Clamp(s.GetFloat(CutKey(n, "Width"), c.FormationHalfWidth), 0.5f, 30f);
            c.CutSlope = TerrainSession.Clamp(s.GetFloat(CutKey(n, "CutSlope"), c.CutSlope), 0.25f, 2f);
            c.FillSlope = TerrainSession.Clamp(s.GetFloat(CutKey(n, "FillSlope"), c.FillSlope), 0.25f, 2f);
            c.Reach = TerrainSession.Clamp(s.GetFloat(CutKey(n, "Reach"), c.Reach), 2f, 200f);
            c.Ballast = TerrainSession.Clamp(s.GetFloat(CutKey(n, "Ballast"), c.Ballast), -CutFillSettings.BallastLimit, CutFillSettings.BallastLimit);
            return c;
        }

        public static BrushSettings Brush(int n)
        {
            var s = EditorSettings.Current;
            return new BrushSettings
            {
                Radius = TerrainSession.Clamp(s.GetFloat(BrushKey(n, "Radius"), 20f), 1f, 500f),
                Intensity = TerrainSession.Clamp(s.GetFloat(BrushKey(n, "Intensity"), 0.5f), 0.01f, 50f),
                Falloff = TerrainSession.FalloffOf(s.GetString(BrushKey(n, "Falloff"), "smooth")),
            };
        }

        /// <summary>The preset's values become the ones cut and fill works with.</summary>
        public static void UseCutFill(int n)
        {
            var from = CutFill(n);
            var to = TerrainSession.CutFill;
            to.FormationHalfWidth = from.FormationHalfWidth;
            to.CutSlope = from.CutSlope;
            to.FillSlope = from.FillSlope;
            to.Reach = from.Reach;
            to.Ballast = from.Ballast;
        }

        /// <summary>Size, intensity and falloff; the height mode and its target stay as they are.</summary>
        public static void UseBrush(int n)
        {
            var from = Brush(n);
            var to = TerrainSession.Brush;
            to.Radius = from.Radius;
            to.Intensity = from.Intensity;
            to.Falloff = from.Falloff;
        }

        public static void SaveCutFill(int n)
        {
            var c = TerrainSession.CutFill;
            Save((CutKey(n, "Width"), Text(c.FormationHalfWidth, "0.####")),
                (CutKey(n, "CutSlope"), Text(c.CutSlope, "0.##")),
                (CutKey(n, "FillSlope"), Text(c.FillSlope, "0.##")),
                (CutKey(n, "Reach"), Text(c.Reach, "0.####")),
                (CutKey(n, "Ballast"), Text(c.Ballast, "0.####")));
        }

        public static void SaveBrush(int n)
        {
            var b = TerrainSession.Brush;
            Save((BrushKey(n, "Radius"), Text(b.Radius, "0.####")),
                (BrushKey(n, "Intensity"), Text(b.Intensity, "0.####")),
                (BrushKey(n, "Falloff"), b.Falloff.ToString().ToLowerInvariant()));
        }

        static void Save(params (string Key, string Value)[] values)
        {
            var s = EditorSettings.Current;
            foreach (var (key, value) in values)
            {
                if (!s.TrySetText(key, value, out var problem)) throw new InvalidOperationException("Preset not saved: " + problem);
                s.Save(key);
            }
        }

        /// <summary>In metres; the pane turns it into feet when those are chosen (Units.Say).</summary>
        public static string Describe(CutFillSettings c) => string.Format(CultureInfo.InvariantCulture,
            "formation {0:0.0} m each side, cut {1:0.##}:1, fill {2:0.##}:1, reach {3:0} m, ballast {4:0.00} m {5} rail",
            c.FormationHalfWidth, c.CutSlope, c.FillSlope, c.Reach, Math.Abs(c.Ballast), c.Ballast < 0 ? "above" : "below");

        public static string Describe(BrushSettings b) => string.Format(CultureInfo.InvariantCulture,
            "size {0:0.0} m, intensity {1:0.##}, falloff {2}", b.Radius, b.Intensity, b.Falloff.ToString().ToLowerInvariant());
    }
}
