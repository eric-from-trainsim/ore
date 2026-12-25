// ORE - Other Route Editor
// File: Formats/Core/RouteTrkFile.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-21 23:48 UTC  Created (P6 Route > Properties). Reads a route's .trk with the exact-text STF reader
//                         (StfDocument) and changes only the fields you edit: a changed value keeps its place, line and
//                         spacing; a new field goes in just before Tr_RouteFile's closing bracket on its own line; a
//                         cleared optional field is taken out. The file is written back in its own encoding (UTF-16 LE
//                         for MSTS files) through a temp file, after a <name>YYYYMMDD-HHMM.bak copy. The field list is
//                         what Open Rails' RouteFile.cs reads; RouteID is read-only (user decision 6), Name and
//                         Description are editable (ORTSMaxViewingDistance is left out: Open Rails reads it from a separate _OpenRails block,
//                         not from Tr_RouteFile). Nested blocks (Environment, ORTSSuperElevation...) are left alone.
//                         Harness-compilable (no WinForms / MonoGame).
//   2026-12-22 18:17 UTC  GantrySet field.
//   2026-12-23 11:16 UTC  User: backups go through BackupStore (Settings > Cleanup > Backup folder).
//   2026-12-23 11:31 UTC  T1: asks RouteAccess first (read-only route).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using ORE.TrackDb;

namespace ORE.Formats
{
    public enum TrkFieldType { Text, Number, Integer, Bool, Flag, Values }

    public sealed class TrkField
    {
        public readonly string Token, Tab, Label, Help, Unit;
        public readonly TrkFieldType Type;
        public readonly bool ReadOnly;
        public TrkField(string tab, string token, TrkFieldType type, string label, string unit, string help, bool readOnly = false)
        {
            Tab = tab; Token = token; Type = type; Label = label; Unit = unit; Help = help; ReadOnly = readOnly;
        }
    }

    public sealed class RouteTrkFile
    {
        public static readonly TrkField[] Fields =
        {
            new TrkField("General", "RouteID", TrkFieldType.Text, "Route ID", "", "Identifier other files use for this route (activities, paths). Read-only.", true),
            new TrkField("General", "Name", TrkFieldType.Text, "Name", "", "Name shown in the Open Rails menu and the ORE launcher"),
            new TrkField("General", "Description", TrkFieldType.Text, "Description", "", "Text shown under the route in the Open Rails menu"),
            new TrkField("General", "FileName", TrkFieldType.Text, "File name", "", "Base name of the route's files (the .tdb / .rdb / .ref share it)"),
            new TrkField("General", "RouteStart", TrkFieldType.Values, "Route start", "tileX tileZ x z", "Where explore mode and editors start: tile X, tile Z, x and z inside the tile"),
            new TrkField("General", "MilepostUnitsKilometers", TrkFieldType.Flag, "Mileposts in kilometres", "", "Present = mileposts and speed posts in km and km/h; absent = miles and mph"),
            new TrkField("General", "Graphic", TrkFieldType.Text, "Thumbnail", "", "Picture shown in the menu (.ace / .png)"),
            new TrkField("General", "LoadingScreen", TrkFieldType.Text, "Loading screen", "", "Picture shown while the route loads"),
            new TrkField("General", "ORTSLoadingScreenWide", TrkFieldType.Text, "Loading screen (wide)", "", "Wide-screen loading picture (Open Rails)"),

            new TrkField("Track", "SpeedLimit", TrkFieldType.Number, "Speed limit", "m/s (or with unit, e.g. 80mph)", "Route-wide top speed where no speed post says otherwise"),
            new TrkField("Track", "TempRestrictedSpeed", TrkFieldType.Number, "Temporary restricted speed", "m/s or unit", "Speed of temporary restrictions (activities)"),
            new TrkField("Track", "TrackGauge", TrkFieldType.Number, "Track gauge", "m (or 1435mm)", "Route gauge; Open Rails uses it for superelevation and the spike band width"),
            new TrkField("Track", "ORTSDistanceBetweenTrackJoints", TrkFieldType.Number, "Distance between rail joints", "m", "Open Rails: rail joint sound spacing"),
            new TrkField("Track", "ORTSConcreteSleepers", TrkFieldType.Number, "Concrete sleepers", "", "Open Rails: concrete sleeper setting"),
            new TrkField("Track", "ORTSForceSuperElevation", TrkFieldType.Bool, "Force superelevation", "", "Open Rails: superelevation on every curve even when the player has it off"),
            new TrkField("Track", "ORTSTrackSuperElevation", TrkFieldType.Values, "Superelevation table", "radius height pairs", "Open Rails interpolator: radius and height pairs (older form; ORTSSuperElevation blocks are kept untouched)"),

            new TrkField("Electrification", "Electrified", TrkFieldType.Bool, "Electrified", "", "Overhead wire drawn and electric locomotives can run"),
            new TrkField("Electrification", "MaxLineVoltage", TrkFieldType.Number, "Max line voltage", "V", "Line voltage"),
            new TrkField("Electrification", "GantrySet", TrkFieldType.Integer, "Gantry set", "", "Number of the set in gantry.dat that Tools > Gantry starts with (0 = the first)"),
            new TrkField("Electrification", "OverheadWireHeight", TrkFieldType.Number, "Overhead wire height", "m", "Height of the contact wire above the rail"),
            new TrkField("Electrification", "ORTSDoubleWireEnabled", TrkFieldType.Text, "Double wire", "On / Off", "Open Rails: a second (catenary) wire above the contact wire"),
            new TrkField("Electrification", "ORTSDoubleWireHeight", TrkFieldType.Number, "Double wire height", "m", "Open Rails: height of the second wire above the contact wire"),
            new TrkField("Electrification", "ORTSTriphaseEnabled", TrkFieldType.Text, "Three-phase wires", "On / Off", "Open Rails: two contact wires side by side"),
            new TrkField("Electrification", "ORTSTriphaseWidth", TrkFieldType.Number, "Three-phase wire spacing", "m", "Open Rails: distance between the two wires"),

            new TrkField("Tunnels and forest", "ORTSSingleTunnelArea", TrkFieldType.Number, "Single-track tunnel area", "m2 (or ft2)", "Open Rails tunnel aerodynamics"),
            new TrkField("Tunnels and forest", "ORTSSingleTunnelPerimeter", TrkFieldType.Number, "Single-track tunnel perimeter", "m", "Open Rails tunnel aerodynamics"),
            new TrkField("Tunnels and forest", "ORTSDoubleTunnelArea", TrkFieldType.Number, "Double-track tunnel area", "m2 (or ft2)", "Open Rails tunnel aerodynamics"),
            new TrkField("Tunnels and forest", "ORTSDoubleTunnelPerimeter", TrkFieldType.Number, "Double-track tunnel perimeter", "m", "Open Rails tunnel aerodynamics"),
            new TrkField("Tunnels and forest", "ORTSUserPreferenceForestClearDistance", TrkFieldType.Number, "Forest clear distance", "m", "Open Rails: trees kept this far from the track"),
            new TrkField("Tunnels and forest", "ORTSUserPreferenceRemoveForestTreesFromRoads", TrkFieldType.Bool, "Remove trees from roads", "", "Open Rails: no forest trees on roads"),

            new TrkField("Sounds", "DefaultCrossingSMS", TrkFieldType.Text, "Level crossing sound", ".sms", "Sound for level crossings"),
            new TrkField("Sounds", "DefaultSignalSMS", TrkFieldType.Text, "Signal sound", ".sms", "Sound when signals change"),
            new TrkField("Sounds", "DefaultWaterTowerSMS", TrkFieldType.Text, "Water tower sound", ".sms", ""),
            new TrkField("Sounds", "DefaultCoalTowerSMS", TrkFieldType.Text, "Coal tower sound", ".sms", ""),
            new TrkField("Sounds", "DefaultDieselTowerSMS", TrkFieldType.Text, "Diesel tower sound", ".sms", ""),
            new TrkField("Sounds", "ORTSDefaultTurntableSMS", TrkFieldType.Text, "Turntable sound", ".sms", "Open Rails"),
            new TrkField("Sounds", "ORTSSwitchSMSNumber", TrkFieldType.Integer, "Switch sound number", "", "Open Rails: entry of ttype.dat used over switches"),
            new TrkField("Sounds", "ORTSCurveSMSNumber", TrkFieldType.Integer, "Curve sound number", "", "Open Rails: entry used on curves"),
            new TrkField("Sounds", "ORTSCurveSwitchSMSNumber", TrkFieldType.Integer, "Curved switch sound number", "", "Open Rails"),
            new TrkField("Sounds", "ORTSPlayTrackSoundsBaseContinuous", TrkFieldType.Bool, "Continuous base track sound", "", "Open Rails"),
            new TrkField("Sounds", "ORTSOpenDoorsInAITrains", TrkFieldType.Bool, "Open doors in AI trains", "", "Open Rails"),
        };

        public readonly string Path;
        public readonly StfDocument Document;
        readonly StfBlock route;

        RouteTrkFile(string path, StfDocument document)
        {
            Path = path;
            Document = document;
            route = document.Block("Tr_RouteFile") ?? throw new InvalidDataException("no Tr_RouteFile block in " + System.IO.Path.GetFileName(path));
        }

        public static RouteTrkFile Read(string path) => new RouteTrkFile(path, StfDocument.FromBytes(File.ReadAllBytes(path)));

        /// <summary>The route's .trk (the one Open Rails reads: the first *.trk in the route folder).</summary>
        public static string Find(string routePath) =>
            Directory.Exists(routePath) ? Directory.EnumerateFiles(routePath, "*.trk").OrderBy(p => p, StringComparer.OrdinalIgnoreCase).FirstOrDefault() : null;

        public static TrkField Field(string token) => Fields.FirstOrDefault(f => f.Token.Equals(token, StringComparison.OrdinalIgnoreCase));

        public bool Has(string token) => route.Block(token) != null;

        /// <summary>A field's text as the dialog shows it: strings unquoted (pieces joined by + put together), flags
        /// "1" / "" (present / absent), other values space separated. Null when the field is absent.</summary>
        public string Get(string token)
        {
            var block = route.Block(token);
            if (block == null) return null;
            var field = Field(token);
            if (field?.Type == TrkFieldType.Flag) return "1";
            var values = block.Values.Select(v => v.Raw).ToList();
            if (field?.Type == TrkFieldType.Text)
                return string.Concat(values.Where(v => v != "+").Select(Unquote));
            return string.Join(" ", values);
        }

        static string Unquote(string raw) => raw.Length >= 2 && raw[0] == '"' && raw[raw.Length - 1] == '"'
            ? raw.Substring(1, raw.Length - 2).Replace("\\n", "\n").Replace("\\\"", "\"") : raw;

        static string Quote(string text) => "\"" + (text ?? "").Replace("\"", "\\\"").Replace("\r\n", "\\n").Replace("\n", "\\n") + "\"";

        /// <summary>Why a typed value can't be written, or null.</summary>
        public static string Check(TrkField field, string text)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) return null;
            switch (field.Type)
            {
                case TrkFieldType.Number:
                    var number = new string(text.TakeWhile(c => char.IsDigit(c) || c == '.' || c == '-' || c == '+' || c == 'e' || c == 'E').ToArray());
                    var unit = text.Substring(number.Length).Trim();
                    if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) return field.Label + ": not a number (use a dot for decimals)";
                    if (unit.Length > 0 && !unit.All(c => char.IsLetter(c) || c == '/' || c == '2')) return field.Label + ": unit \"" + unit + "\" not understood";
                    return null;
                case TrkFieldType.Integer:
                    return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out _) ? null : field.Label + ": a whole number is needed";
                case TrkFieldType.Bool:
                    return new[] { "0", "1", "true", "false" }.Contains(text.ToLowerInvariant()) ? null : field.Label + ": 0 or 1";
                case TrkFieldType.Values:
                    if (field.Token.Equals("RouteStart", StringComparison.OrdinalIgnoreCase))
                    {
                        var parts = text.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length != 4 || parts.Any(p => !double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out _)))
                            return field.Label + ": four numbers (tile X, tile Z, x, z)";
                    }
                    return null;
                default:
                    return null;
            }
        }

        /// <summary>Change one field. Null or empty text = take the field out (Flag: "" absent, anything else present).
        /// Returns false when nothing changed.</summary>
        public bool Set(string token, string text)
        {
            var field = Field(token) ?? throw new ArgumentException("unknown .trk field " + token);
            if (field.ReadOnly) throw new InvalidOperationException(field.Label + " is read-only");
            text = field.Type == TrkFieldType.Text ? (text ?? "") : (text ?? "").Trim();
            var block = route.Block(field.Token);
            if (field.Type == TrkFieldType.Flag)
            {
                var want = text.Length > 0 && text != "0" && !text.Equals("false", StringComparison.OrdinalIgnoreCase);
                if (want == (block != null)) return false;
                if (want) Insert(new StfBlock(field.Token));
                else route.Items.Remove(block);
                return true;
            }
            if (text.Length == 0 && field.Type != TrkFieldType.Text || text.Length == 0 && block == null)
            {
                if (block == null) return false;
                route.Items.Remove(block);
                return true;
            }
            if (block != null && Get(field.Token) == text) return false;
            var raws = field.Type == TrkFieldType.Text ? new List<string> { Quote(text) }
                : text.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            if (block == null)
            {
                block = new StfBlock(field.Token);
                foreach (var raw in raws) block.Items.Add(new StfValue(raw) { Lead = " " });
                Insert(block);
                return true;
            }
            // Keep the block's place and the spacing in front of its first value; values after a nested item stay.
            var firstLead = block.Values.FirstOrDefault()?.Lead ?? " ";
            block.Items.RemoveAll(i => i is StfValue);
            for (var i = 0; i < raws.Count; i++)
                block.Items.Insert(i, new StfValue(raws[i]) { Lead = i == 0 ? firstLead : " " });
            return true;
        }

        void Insert(StfBlock block)
        {
            // Same indent as the other fields: the lead of the last block inside Tr_RouteFile, else a new line and a tab.
            var last = route.Blocks.LastOrDefault();
            var lead = last?.Lead ?? "\r\n\t";
            if (!lead.Contains("\n")) lead = "\r\n\t";
            block.Lead = lead;
            block.CloseLead = " ";
            route.Items.Add(block);
        }

        /// <summary>Nested blocks the dialog doesn't edit (shown read-only).</summary>
        public IEnumerable<string> OtherBlocks() => route.Blocks.Where(b => Field(b.Name) == null).Select(b => b.Name).Distinct(StringComparer.OrdinalIgnoreCase);

        /// <summary>The text of a nested block, for the read-only Environment tab.</summary>
        public string BlockText(string name)
        {
            var b = route.Block(name);
            return b == null ? null : StfDocument.ItemText(b).Trim();
        }

        /// <summary>Write back: .bak copy of the original first (name + yyyyMMdd-HHmm + .bak), then temp file + replace.
        /// Returns the backup path.</summary>
        public string Save(DateTime now)
        {
            var bytes = Document.Encode(Document.ToText());
            var folder = System.IO.Path.GetDirectoryName(Path);
            var bak = System.IO.Path.Combine(folder, System.IO.Path.GetFileNameWithoutExtension(Path) + now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture) + ".bak");
            if (File.Exists(Path)) bak = BackupStore.Copy(Path, bak).Backup;
            SafeWrite(Path, bytes);
            return bak;
        }

        /// <summary>Write through a temp file in the same folder, then swap it in (the original is never half written).</summary>
        public static void SafeWrite(string path, byte[] bytes)
        {
            RouteAccess.Demand(path);
            var temp = path + ".oretmp";
            File.WriteAllBytes(temp, bytes);
            if (File.Exists(path))
            {
                var attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReadOnly) != 0) { File.Delete(temp); throw new UnauthorizedAccessException(System.IO.Path.GetFileName(path) + " is read-only"); }
                File.Replace(temp, path, null);
            }
            else File.Move(temp, path);
        }
    }
}
