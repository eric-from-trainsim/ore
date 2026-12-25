// ORE - Other Route Editor
// File: Units.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-23 11:33 UTC  Created (user 2026-12-23, T6: imperial units). Settings > General > Use imperial units: feet, miles and mph
//                         on screen. Files, settings and everything ORE works with stay metric.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace ORE
{
    public static class Units
    {
        public const double FeetPerMetre = 1 / 0.3048;
        public const double FeetPerMile = 5280;
        public const double MphPerMs = 3600 / 1609.344;
        public const double MphPerKmh = 1 / 1.609344;

        public static bool Imperial { get; private set; }

        /// <summary>Raised on the window's thread when the units were switched.</summary>
        public static event Action Changed;

        /// <summary>Read the setting again (route open, Settings closed).</summary>
        public static void Refresh() => Set(EditorSettings.Current.GetBool("useImperial", true));

        public static void Set(bool imperial)
        {
            if (Imperial == imperial) return;
            Imperial = imperial;
            Changed?.Invoke();
        }

        static readonly Regex Metric = new Regex(@"(?<![\w.,])([+-]?\d+(?:\.\d+)?)((?: x [+-]?\d+(?:\.\d+)?)*) (m|km/h|m/s)\b(?![/\u00B2\u00B3])", RegexOptions.CultureInvariant);

        /// <summary>A length for the screen: "12.5 m" or "41.0 ft", "1.25 mi" from a mile when no decimals are asked.</summary>
        public static string Length(double metres, int decimals) => Imperial ? Feet(metres, decimals) : metres.ToString("F" + decimals, CultureInfo.InvariantCulture) + " m";

        static string Feet(double metres, int decimals)
        {
            var feet = metres * FeetPerMetre;
            return decimals == 0 && Math.Abs(feet) >= FeetPerMile ? (feet / FeetPerMile).ToString("0.00", CultureInfo.InvariantCulture) + " mi" : feet.ToString("F" + Math.Min(decimals, 2), CultureInfo.InvariantCulture) + " ft";
        }

        /// <summary>A message with metric values ("120 m", "2.5 x 4.0 x 3.1 m", "80 km/h") as it is shown: unchanged, or in feet, miles and mph.</summary>
        public static string Say(string text) => Imperial && !string.IsNullOrEmpty(text) ? ToImperial(text) : text;

        internal static string ToImperial(string text) => Metric.Replace(text, m =>
        {
            var first = m.Groups[1].Value;
            var unit = m.Groups[3].Value;
            var dot = first.IndexOf('.');
            var decimals = dot < 0 ? 0 : first.Length - dot - 1;
            var plus = first[0] == '+' ? "+" : "";
            var value = double.Parse(first, NumberStyles.Float, CultureInfo.InvariantCulture);
            if (m.Groups[2].Length == 0)
                return plus + (unit == "m" ? Feet(value, decimals) : (value * (unit == "m/s" ? MphPerMs : MphPerKmh)).ToString("F" + decimals, CultureInfo.InvariantCulture) + " mph");
            if (unit != "m") return m.Value;
            var parts = new List<string>();
            foreach (var n in m.Value.Substring(0, m.Value.Length - 2).Split(new[] { " x " }, StringSplitOptions.None))
                parts.Add((double.Parse(n, NumberStyles.Float, CultureInfo.InvariantCulture) * FeetPerMetre).ToString("F" + Math.Min(decimals, 2), CultureInfo.InvariantCulture));
            return string.Join(" x ", parts) + " ft";
        });

        /// <summary>The caption of a value: "Reach (m)" or "Reach (ft)".</summary>
        public static string Caption(string metric) => !Imperial || metric == null ? metric
            : metric.Replace("(m)", "(ft)").Replace("(m,", "(ft,").Replace(", m)", ", ft)").Replace("m/s", "mph");
    }
}
