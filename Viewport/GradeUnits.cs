// ORE - how grades are shown and typed (Settings > Track > Grade unit): per mille, percent, degrees, or 1 in X.
// Change history:
//   2026-12-27 13:41 UTC  User: fourth way "1 in X" (1 in 80 climbs 1 for 80 along, whatever the length unit; larger X = gentler).
//                         GradeUnits moved here from TrackLaying.cs. A minus is down, as in the other units; level is 0 or "level" (X has no end there).

using System;
using System.Globalization;
using System.Windows.Forms;
using Microsoft.Xna.Framework;
using ORE.TrackDb;

namespace ORE
{
    /// <summary>How grades are shown and typed (Settings > Track, gradeUnit). A rise is metres up per metre along.</summary>
    public static class GradeUnits
    {
        public const string OneIn = "1 in X";
        /// <summary>Gentler than 1 in 100,000 (1 cm in a kilometre) is level.</summary>
        const float LevelRise = 1e-5f;

        public static string Unit => UnitOf(EditorSettings.Current.GetString("gradeUnit", "permille"));

        public static string UnitOf(string text)
        {
            var u = (text ?? "").Trim().ToLowerInvariant();
            return u.StartsWith("1") || u.StartsWith("one") ? OneIn : u.StartsWith("deg") ? "degrees" : u.StartsWith("perc") || u == "%" ? "percent" : "permille";
        }

        public static bool IsOneIn => Unit == OneIn;

        /// <summary>For the name of a box: "Grade (‰)", "Grade (1 in X)".</summary>
        public static string Label => Unit == OneIn ? OneIn : Unit == "degrees" ? "deg" : Unit == "percent" ? "%" : "‰";

        /// <summary>Rise per metre -> the chosen unit. 1 in X: X, minus = down, 0 = level.</summary>
        public static float FromRise(float rise) => FromRise(rise, Unit);

        public static float FromRise(float rise, string unit)
        {
            switch (unit)
            {
                case OneIn: return Math.Abs(rise) < LevelRise * 0.999f ? 0 : 1 / rise;
                case "degrees": return MathHelper.ToDegrees((float)Math.Atan(rise));
                case "percent": return rise * 100f;
                default: return rise * 1000f;
            }
        }

        /// <summary>The chosen unit -> rise per metre.</summary>
        public static float ToRise(float value) => ToRise(value, Unit);

        public static float ToRise(float value, string unit)
        {
            switch (unit)
            {
                case OneIn: return Math.Abs(value) < 1e-6f ? 0 : 1 / value;
                case "degrees": return (float)Math.Tan(MathHelper.ToRadians(value));
                case "percent": return value / 100f;
                default: return value / 1000f;
            }
        }

        /// <summary>A grade in a sentence: "12.5 ‰", "1 in 80", "-1 in 80" (down), "level".</summary>
        public static string Say(float rise, string format = "0.#")
        {
            var value = FromRise(rise);
            return IsOneIn ? OneInText(rise) : value.ToString(format, CultureInfo.InvariantCulture) + " " + Label;
        }

        /// <summary>"1 in 80", "-1 in 80", "level". Whole numbers from 1 in 100 on, one decimal below.</summary>
        public static string OneInText(float rise)
        {
            var x = FromRise(rise, OneIn);
            return x == 0 ? "level" : (x < 0 ? "-" : "") + "1 in " + Math.Abs(x).ToString(Math.Abs(x) < 100 ? "0.#" : "0", CultureInfo.InvariantCulture);
        }

        /// <summary>The text of a box a grade is typed in.</summary>
        public static string BoxText(float rise)
        {
            var value = FromRise(rise);
            return IsOneIn && value == 0 ? "level" : value.ToString(IsOneIn ? "0.##" : "0.###", CultureInfo.InvariantCulture);
        }

        /// <summary>A typed grade: a number in the chosen unit, or in every unit "1 in 80", "-1 in 80", "1:80", "level".</summary>
        public static bool TryParse(string text, out float rise) => TryParse(text, Unit, CultureInfo.InvariantCulture, out rise);

        public static bool TryParse(string text, string unit, CultureInfo culture, out float rise)
        {
            rise = 0;
            var t = (text ?? "").Trim().ToLowerInvariant();
            if (t == "level") return true;
            var down = t.StartsWith("-");
            var ratio = (down ? t.Substring(1) : t).Trim();
            if (ratio.StartsWith("1") && (ratio.Substring(1).TrimStart().StartsWith("in") || ratio.Substring(1).TrimStart().StartsWith(":")))
            {
                ratio = ratio.Substring(1).TrimStart();
                t = ratio.Substring(ratio[0] == ':' ? 1 : 2).Trim();
                unit = OneIn;
            }
            else down = false;
            if (!float.TryParse(t, NumberStyles.Float, culture, out var value) || float.IsNaN(value) || float.IsInfinity(value)) return false;
            rise = ToRise(down ? -value : value, unit);
            return true;
        }

        /// <summary>The same grade as a setting's text when the unit is changed there.</summary>
        public static string Converted(string text, string from, string to)
        {
            if (UnitOf(from) == UnitOf(to) || !float.TryParse((text ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) return text;
            return FromRise(ToRise(value, UnitOf(from)), UnitOf(to)).ToString("0.###", CultureInfo.InvariantCulture);
        }

        public static float RiseOfAx(float ax) => TrackGrade.RiseOfAx(ax);
        public static float AxOfRise(float rise) => TrackGrade.AxOfRise(rise);
    }

    /// <summary>A number box for a grade in the chosen unit. With 1 in X the number is X, and level is shown as a word.</summary>
    public class GradeBox : NumericUpDown
    {
        readonly bool OneIn = GradeUnits.IsOneIn;

        public GradeBox()
        {
            Minimum = OneIn ? -100000 : -1000;
            Maximum = -Minimum;
            DecimalPlaces = 2;
            Increment = OneIn ? 1 : 0.1m;
            Width = 100;
        }

        public float Rise
        {
            get => GradeUnits.ToRise((float)Value);
            set => Value = Math.Max(Minimum, Math.Min(Maximum, Math.Round((decimal)GradeUnits.FromRise(value), 3)));
        }

        // From level the arrows start at a gentle grade, not at 1 in 1.
        public override void UpButton() { if (OneIn && Value == 0) Value = 500; else base.UpButton(); }
        public override void DownButton() { if (OneIn && Value == 0) Value = -500; else base.DownButton(); }

        protected override void ValidateEditText()
        {
            if (!OneIn) { base.ValidateEditText(); return; }
            var typed = Text;
            UserEdit = false; // before Value is read: it would come back here
            if (GradeUnits.TryParse(typed, GradeUnits.OneIn, CultureInfo.CurrentCulture, out var rise)) Rise = rise;
            UpdateEditText();
        }

        protected override void UpdateEditText()
        {
            if (!OneIn) { base.UpdateEditText(); return; }
            if (UserEdit) { ValidateEditText(); return; }
            ChangingText = true;
            Text = Value == 0 ? "level" : Value.ToString("0.##", CultureInfo.CurrentCulture);
        }
    }
}
