// ORE - Other Route Editor
// File: Viewport/UnitBox.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-23 11:33 UTC  Created (user 2026-12-23, T6). A number box whose Value is always metric and whose text is in the chosen units.

using System;
using System.Globalization;
using System.Windows.Forms;

namespace ORE
{
    /// <summary>Metres (or metres a second) in Value, Minimum, Maximum and Increment; feet (or mph) on screen with imperial units.</summary>
    public class UnitBox : NumericUpDown
    {
        /// <summary>Metres a second and mph instead of metres and feet.</summary>
        public bool Speed;

        decimal Factor => (decimal)(Speed ? Units.MphPerMs : Units.FeetPerMetre);

        public UnitBox() { Units.Changed += UpdateEditText; }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Units.Changed -= UpdateEditText;
            base.Dispose(disposing);
        }

        /// <summary>A label (or check box) that follows the units: "Reach (m)" / "Reach (ft)".</summary>
        public static T Follow<T>(T control) where T : Control
        {
            var metric = control.Text;
            if (Units.Caption(metric) == metric && metric.IndexOf("(m", StringComparison.Ordinal) < 0 && metric.IndexOf(", m)", StringComparison.Ordinal) < 0 && metric != "m/s") return control;
            void Show() => control.Text = Units.Caption(metric);
            Show();
            Units.Changed += Show;
            control.Disposed += (s, e) => Units.Changed -= Show;
            return control;
        }

        /// <summary>The increment in feet: the metric one, rounded to one digit (0.5 m = 2 ft, 0.1 m = 0.3 ft).</summary>
        decimal Step
        {
            get
            {
                var step = (double)(Increment * Factor);
                if (step <= 0) return 0;
                var unit = Math.Pow(10, Math.Floor(Math.Log10(step)));
                return Math.Max((decimal)(Math.Round(step / unit) * unit), DecimalPlaces == 0 ? 1 : 0);
            }
        }

        void Go(int way)
        {
            if (UserEdit) ValidateEditText();
            if (!Units.Imperial) { if (way > 0) base.UpButton(); else base.DownButton(); return; }
            Put((decimal.Parse(Shown(), NumberStyles.Number, CultureInfo.CurrentCulture) + way * Step) / Factor);
        }

        public override void UpButton() => Go(1);
        public override void DownButton() => Go(-1);

        void Put(decimal metric) => Value = Math.Max(Minimum, Math.Min(Maximum, metric));

        string Shown() => (Value * Factor).ToString("F" + DecimalPlaces, CultureInfo.CurrentCulture);

        protected override void ValidateEditText()
        {
            if (!Units.Imperial) { base.ValidateEditText(); return; }
            var typed = Text;
            UserEdit = false; // before Value is read: it would come back here
            if (typed != Shown() && decimal.TryParse(typed, NumberStyles.Number, CultureInfo.CurrentCulture, out var value) && Math.Abs(value) < 1000000000m) Put(value / Factor);
            UpdateEditText();
        }

        protected override void UpdateEditText()
        {
            if (!Units.Imperial) { base.UpdateEditText(); return; }
            if (UserEdit) { ValidateEditText(); return; }
            ChangingText = true;
            Text = Shown();
        }
    }
}
