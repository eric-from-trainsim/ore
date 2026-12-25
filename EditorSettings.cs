// ORE - Other Route Editor
// File: EditorSettings.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-15 18:45 UTC  Created. Editor settings (TSRE settings.txt equivalents). Defaults, types and
//                         descriptions are read at run time from the reference file ORE.defaults.ini;
//                         user values are kept in ORE.ini through Open Rails' SettingsBase/SettingsStore,
//                         which (like OpenRails.ini) only stores values that differ from the default.
//   2026-12-15 19:45 UTC  Save now reads every value back from ORE.ini and reports any that did not stick
//                         (file path included), and logs what was written to OreLog.txt. Added ChangedCount.
//   2026-12-15 23:17 UTC  Renamed: ORE = Other Route Editor.
//   2026-12-18 00:33 UTC  New type choice(a|b|c): one of a fixed list (drop-down in the Settings page), e.g. the tool panel position.
//   2026-12-18 04:58 UTC  Route overrides (user: per-route preferences file). UseRoute(path) reads ORE-route.ini [Settings];
//                         GetText returns the route's value where it has one, else the ORE.ini value. GetGlobalText,
//                         HasRouteValue, SetRouteValues / SaveRoute for the Settings page's "This route" mode.
//   2026-12-20 16:53 UTC  User rule: names, keys and file names compare case-insensitively (no case-sensitive lookups).
//   2026-12-23 11:16 UTC  Type age: empty, a number of days or a date (Settings > Cleanup).
//   2026-12-23 18:34 UTC  The age type went: the backup age is a number of days (user).
//   2026-12-23 22:36 UTC  User: libraries in a subfolder; program files are looked for there (ProgramFolders).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using ORTS.Common;

namespace ORE
{
    /// <summary>Value types a setting can have in ORE.defaults.ini.</summary>
    public enum SettingType
    {
        Bool,
        Int,
        Float,
        String,
        Dir,
        Color,
        Float2,
        /// <summary>One of a fixed list, written choice(a|b|c):a in ORE.defaults.ini.</summary>
        Choice,
    }

    /// <summary>One setting as described in ORE.defaults.ini.</summary>
    public sealed class SettingDefinition
    {
        public string Section { get; }
        public string Key { get; }
        public SettingType Type { get; }
        /// <summary>Default value in normalized text form (see <see cref="EditorSettings.TryNormalize"/>).</summary>
        public string DefaultText { get; }
        public string Label { get; }
        public string Help { get; }
        /// <summary>Allowed values of a Choice setting (empty for other types).</summary>
        public string[] Choices { get; set; } = new string[0];

        public SettingDefinition(string section, string key, SettingType type, string defaultText, string label, string help)
        {
            Section = section;
            Key = key;
            Type = type;
            DefaultText = defaultText;
            Label = label;
            Help = help;
        }

        /// <summary>Type used in the Open Rails settings store: bool and int natively, everything else as text.</summary>
        public Type StoreType => Type == SettingType.Bool ? typeof(bool) : Type == SettingType.Int ? typeof(int) : typeof(string);
    }

    /// <summary>
    /// ORE editor settings. Call <see cref="Current"/> anywhere in ORE to read a value, e.g.
    /// <c>EditorSettings.Current.GetFloat("cameraSpeedStd", 3f)</c>.
    /// </summary>
    public sealed class EditorSettings
    {
        public const string DefaultsFileName = "ORE.defaults.ini";

        /// <summary>Full path of the reference defaults file beside ORE.exe.</summary>
        public static string DefaultsFilePath => Path.Combine(ProgramFolders.Libraries, DefaultsFileName);

        static EditorSettings current;

        /// <summary>The settings in use, loaded on first access.</summary>
        public static EditorSettings Current => current ?? (current = Load(Environment.GetCommandLineArgs().Skip(1)));

        /// <summary>Setting sections (Settings page tabs) in file order.</summary>
        public IReadOnlyList<string> Sections { get; }

        /// <summary>All settings in file order.</summary>
        public IReadOnlyList<SettingDefinition> Definitions { get; }

        /// <summary>Set when ORE.defaults.ini could not be read; the getters then return their fallbacks.</summary>
        public string LoadError { get; }

        readonly Dictionary<string, SettingDefinition> ByKey;
        readonly Dictionary<string, SectionStore> Stores;

        /// <summary>Route whose overrides are in use (null = none).</summary>
        public string RoutePath { get; private set; }
        readonly Dictionary<string, string> RouteValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        EditorSettings(List<SettingDefinition> definitions, string loadError, IEnumerable<string> options)
        {
            Definitions = definitions;
            LoadError = loadError;
            Sections = definitions.Select(d => d.Section).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            ByKey = new Dictionary<string, SettingDefinition>(StringComparer.OrdinalIgnoreCase);
            foreach (var definition in definitions)
                ByKey[definition.Key] = definition;

            Stores = new Dictionary<string, SectionStore>(StringComparer.OrdinalIgnoreCase);
            if (definitions.Count > 0)
            {
                OreSettings.EnsureFileExists();
                foreach (var section in Sections)
                    Stores[section] = new SectionStore(section, definitions.Where(d => string.Equals(d.Section, section, StringComparison.OrdinalIgnoreCase)), options);
            }
        }

        /// <summary>Read ORE.defaults.ini and the user's values from ORE.ini.</summary>
        public static EditorSettings Load(IEnumerable<string> options)
        {
            List<SettingDefinition> definitions;
            string error = null;
            try
            {
                definitions = ReadDefaults(DefaultsFilePath);
            }
            catch (Exception e)
            {
                definitions = new List<SettingDefinition>();
                error = e.Message;
            }
            current = new EditorSettings(definitions, error, options ?? new string[0]);
            return current;
        }

        #region Reading values

        public bool Contains(string key) => ByKey.ContainsKey(key);

        public SettingDefinition GetDefinition(string key) => ByKey.TryGetValue(key, out var d) ? d : null;

        /// <summary>Current value as normalized text (the route's value where it has one), or null for an unknown key.</summary>
        public string GetText(string key)
        {
            if (!ByKey.TryGetValue(key, out var definition))
                return null;
            if (RouteValues.TryGetValue(definition.Key, out var routeValue))
                return routeValue;
            return Stores[definition.Section].GetText(definition.Key);
        }

        /// <summary>The ORE.ini value (all routes), ignoring route overrides.</summary>
        public string GetGlobalText(string key)
        {
            if (!ByKey.TryGetValue(key, out var definition))
                return null;
            return Stores[definition.Section].GetText(definition.Key);
        }

        #endregion

        #region Route overrides

        /// <summary>Use a route's overrides from its ORE-route.ini [Settings] (null = none). Invalid or unknown keys are
        /// skipped with a log line.</summary>
        public void UseRoute(string routePath)
        {
            RoutePath = routePath;
            RouteValues.Clear();
            if (string.IsNullOrEmpty(routePath))
                return;
            try
            {
                foreach (var pair in ORE.Formats.RoutePreferences.ReadSettings(routePath))
                {
                    var definition = GetDefinition(pair.Key);
                    if (definition == null || !TryNormalize(definition.Type, pair.Value, out var normalized, out _))
                    {
                        OreLog.Step("Settings: route override " + pair.Key + " = " + pair.Value + " skipped (unknown or invalid)");
                        continue;
                    }
                    RouteValues[definition.Key] = normalized;
                }
                if (RouteValues.Count > 0)
                    OreLog.Step("Settings: " + RouteValues.Count + " route override(s) from " + ORE.Formats.RoutePreferences.PathFor(routePath));
            }
            catch (Exception error)
            {
                OreLog.Step("Settings: route overrides not read: " + error.Message);
            }
        }

        public bool HasRouteValue(string key) => RouteValues.ContainsKey(key);

        public int RouteValueCount => RouteValues.Count;

        /// <summary>A route's overrides as written in its ORE-route.ini [Settings], normalized (unknown / invalid left out).</summary>
        public Dictionary<string, string> ReadRouteValues(string routePath)
        {
            if (string.Equals(routePath, RoutePath, StringComparison.OrdinalIgnoreCase))
                return new Dictionary<string, string>(RouteValues, StringComparer.OrdinalIgnoreCase);
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in ORE.Formats.RoutePreferences.ReadSettings(routePath))
            {
                var definition = GetDefinition(pair.Key);
                if (definition != null && TryNormalize(definition.Type, pair.Value, out var normalized, out _))
                    result[definition.Key] = normalized;
            }
            return result;
        }

        /// <summary>Replace a route's overrides (key -> text; checked like TrySetText) and write its ORE-route.ini [Settings].
        /// When it is the route in use, its values take effect at once.</summary>
        public void SaveRoute(string routePath, IDictionary<string, string> values)
        {
            if (string.IsNullOrEmpty(routePath))
                throw new InvalidOperationException("No route chosen.");
            var clean = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in values)
            {
                var definition = GetDefinition(pair.Key);
                if (definition != null && TryNormalize(definition.Type, pair.Value, out var normalized, out _))
                    clean[definition.Key] = normalized;
            }
            var result = ORE.Formats.RoutePreferences.WriteSettings(routePath, clean);
            if (!result.Ok)
                throw new IOException(string.Join("\n", result.Problems));
            if (string.Equals(routePath, RoutePath, StringComparison.OrdinalIgnoreCase))
            {
                RouteValues.Clear();
                foreach (var pair in clean)
                    RouteValues[pair.Key] = pair.Value;
            }
            OreLog.Step("Settings: " + clean.Count + " route override(s) saved to " + ORE.Formats.RoutePreferences.PathFor(routePath));
        }

        public bool IsDefault(string key)
        {
            var definition = GetDefinition(key);
            return definition == null || GetText(key) == definition.DefaultText;
        }

        public bool GetBool(string key, bool fallback = false)
        {
            var text = GetText(key);
            return text == null ? fallback : string.Equals(text.Trim(), "true", StringComparison.OrdinalIgnoreCase);
        }

        public int GetInt(string key, int fallback = 0)
        {
            return int.TryParse(GetText(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;
        }

        public float GetFloat(string key, float fallback = 0f)
        {
            return float.TryParse(GetText(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : fallback;
        }

        public string GetString(string key, string fallback = "")
        {
            return GetText(key) ?? fallback;
        }

        public Color GetColor(string key, Color fallback)
        {
            var text = GetText(key);
            if (text == null)
                return fallback;
            try
            {
                return ColorTranslator.FromHtml(text);
            }
            catch (Exception)
            {
                return fallback;
            }
        }

        public float[] GetFloat2(string key, float a = 0f, float b = 0f)
        {
            var text = GetText(key);
            if (text != null && TryParseFloat2(text, out var x, out var y))
                return new[] { x, y };
            return new[] { a, b };
        }

        #endregion

        #region Changing values

        /// <summary>Set a value from text. Returns false (and leaves the value unchanged) when the text is not valid for the setting's type.</summary>
        public bool TrySetText(string key, string text, out string error)
        {
            error = null;
            if (!ByKey.TryGetValue(key, out var definition))
            {
                error = "Unknown setting " + key;
                return false;
            }
            if (!TryNormalize(definition.Type, text, out var normalized, out error))
                return false;
            Stores[definition.Section].SetText(definition.Key, normalized);
            return true;
        }

        /// <summary>Put every setting in a section (or all sections when null) back to its default.</summary>
        public void ResetToDefaults(string section = null)
        {
            foreach (var store in Stores.Values)
                if (section == null || string.Equals(store.Section, section, StringComparison.OrdinalIgnoreCase))
                    store.Reset();
        }

        /// <summary>Number of settings whose value differs from the default.</summary>
        public int ChangedCount => Definitions.Count(d => GetGlobalText(d.Key) != d.DefaultText);

        /// <summary>
        /// Write to ORE.ini: values equal to the default are removed, others written. Every value is then
        /// read back from the file with a fresh Open Rails INI store; if any did not stick an IOException
        /// lists them, so a failed save is never silent.
        /// </summary>
        public void Save()
        {
            OreSettings.EnsureFileExists();
            foreach (var store in Stores.Values)
                store.Save();

            var problems = new List<string>();
            foreach (var section in Sections)
            {
                var check = SettingsStore.GetSettingStore(OreSettings.FilePath, null, section);
                foreach (var definition in Definitions.Where(d => string.Equals(d.Section, section, StringComparison.OrdinalIgnoreCase)))
                {
                    var expected = GetGlobalText(definition.Key);
                    var stored = check.GetUserValue(definition.Key, definition.StoreType);
                    var storedText = stored == null ? definition.DefaultText
                        : stored is bool b ? (b ? "true" : "false")
                        : Convert.ToString(stored, CultureInfo.InvariantCulture);
                    TryNormalize(definition.Type, storedText, out var storedNormalized, out _);
                    if (storedNormalized != expected)
                        problems.Add($"[{section}] {definition.Key}: expected '{expected}', file has '{storedText}'");
                    else if (expected != definition.DefaultText)
                        OreLog.Step($"Settings: [{section}] {definition.Key} = {expected}");
                }
            }
            OreLog.Step($"Settings: saved to {OreSettings.FilePath}, {ChangedCount} value(s) differ from the defaults, {problems.Count} problem(s)");
            if (problems.Count > 0)
                throw new IOException("These settings did not save to " + OreSettings.FilePath + ":\n" + string.Join("\n", problems));
        }

        #endregion

        #region Text forms

        /// <summary>
        /// Check text for a setting type and return its normalized form: bool "true"/"false",
        /// numbers in invariant culture, colours "#RRGGBB", float2 "a, b".
        /// </summary>
        public static bool TryNormalize(SettingType type, string text, out string normalized, out string error)
        {
            text = (text ?? "").Trim();
            normalized = null;
            error = null;
            switch (type)
            {
                case SettingType.Bool:
                    var lower = text.ToLowerInvariant();
                    if (lower == "true" || lower == "on" || lower == "yes" || lower == "1") { normalized = "true"; return true; }
                    if (lower == "false" || lower == "off" || lower == "no" || lower == "0") { normalized = "false"; return true; }
                    error = "must be true or false";
                    return false;

                case SettingType.Int:
                    if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)) { normalized = i.ToString(CultureInfo.InvariantCulture); return true; }
                    error = "must be a whole number";
                    return false;

                case SettingType.Float:
                    if (TryParseFloat(text, out var f)) { normalized = f.ToString("R", CultureInfo.InvariantCulture); return true; }
                    error = "must be a number";
                    return false;

                case SettingType.Float2:
                    if (TryParseFloat2(text, out var a, out var b))
                    {
                        normalized = a.ToString("R", CultureInfo.InvariantCulture) + ", " + b.ToString("R", CultureInfo.InvariantCulture);
                        return true;
                    }
                    error = "must be two numbers separated by a comma";
                    return false;

                case SettingType.Color:
                    var hex = text.StartsWith("#") ? text.Substring(1) : text;
                    if (hex.Length == 6 && int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
                    {
                        normalized = "#" + hex.ToUpperInvariant();
                        return true;
                    }
                    error = "must be a colour like #1B2E29";
                    return false;

                default: // String, Dir
                    normalized = text;
                    return true;
            }
        }

        static bool TryParseFloat(string text, out float value)
        {
            return float.TryParse((text ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        static bool TryParseFloat2(string text, out float a, out float b)
        {
            a = b = 0f;
            var parts = (text ?? "").Split(',');
            return parts.Length == 2 && TryParseFloat(parts[0], out a) && TryParseFloat(parts[1], out b);
        }

        #endregion

        #region ORE.defaults.ini

        /// <summary>Parse the reference file. Lines: [Section] and  key = type:value ; Label | Help</summary>
        static List<SettingDefinition> ReadDefaults(string path)
        {
            if (!File.Exists(path))
                throw new FileNotFoundException("The editor defaults file was not found: " + path);

            var definitions = new List<SettingDefinition>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string section = null;
            var lineNumber = 0;
            foreach (var rawLine in File.ReadAllLines(path))
            {
                lineNumber++;
                var line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#"))
                    continue;

                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    section = line.Substring(1, line.Length - 2).Trim();
                    continue;
                }

                var equals = line.IndexOf('=');
                if (equals <= 0 || section == null)
                    throw new FormatException($"{DefaultsFileName} line {lineNumber}: expected [Section] or key = type:value");

                var key = line.Substring(0, equals).Trim();
                var rest = line.Substring(equals + 1);
                var label = key;
                var help = "";
                var comment = rest.IndexOf(';');
                if (comment >= 0)
                {
                    var description = rest.Substring(comment + 1).Trim();
                    rest = rest.Substring(0, comment);
                    var bar = description.IndexOf('|');
                    if (bar >= 0)
                    {
                        label = description.Substring(0, bar).Trim();
                        help = description.Substring(bar + 1).Trim();
                    }
                    else if (description.Length > 0)
                        label = description;
                }

                rest = rest.Trim();
                var colon = rest.IndexOf(':');
                var typeText = colon > 0 ? rest.Substring(0, colon).Trim() : "";
                var choices = new string[0];
                SettingType type;
                if (typeText.StartsWith("choice(", StringComparison.OrdinalIgnoreCase) && typeText.EndsWith(")"))
                {
                    type = SettingType.Choice;
                    choices = typeText.Substring(7, typeText.Length - 8).Split('|').Select(c => c.Trim()).Where(c => c.Length > 0).ToArray();
                    if (choices.Length == 0)
                        throw new FormatException($"{DefaultsFileName} line {lineNumber}: '{key}' choice needs values, e.g. choice(a|b):a");
                }
                else if (colon <= 0 || !Enum.TryParse(typeText, true, out type))
                    throw new FormatException($"{DefaultsFileName} line {lineNumber}: '{key}' needs a type, e.g. bool:true");

                if (!TryNormalize(type, rest.Substring(colon + 1), out var defaultText, out var error))
                    throw new FormatException($"{DefaultsFileName} line {lineNumber}: default for '{key}' {error}");

                if (!seen.Add(key))
                    throw new FormatException($"{DefaultsFileName} line {lineNumber}: '{key}' is listed twice");

                definitions.Add(new SettingDefinition(section, key, type, defaultText, label, help) { Choices = choices });
            }
            return definitions;
        }

        #endregion

        /// <summary>
        /// One section of ORE.ini, handled the Open Rails way: SettingsBase supplies loading from the
        /// store with command-line overrides, and saving that removes values equal to the default.
        /// </summary>
        sealed class SectionStore : SettingsBase
        {
            public readonly string Section;
            readonly Dictionary<string, SettingDefinition> Definitions;
            readonly Dictionary<string, object> Values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

            public SectionStore(string section, IEnumerable<SettingDefinition> definitions, IEnumerable<string> options)
                : base(SettingsStore.GetSettingStore(OreSettings.FilePath, null, section))
            {
                Section = section;
                Definitions = definitions.ToDictionary(d => d.Key, StringComparer.OrdinalIgnoreCase);
                Load(options);
            }

            public override object GetDefaultValue(string name)
            {
                var definition = Definitions[name];
                switch (definition.Type)
                {
                    case SettingType.Bool: return definition.DefaultText == "true";
                    case SettingType.Int: return int.Parse(definition.DefaultText, CultureInfo.InvariantCulture);
                    default: return definition.DefaultText;
                }
            }

            protected override object GetValue(string name) => Values[name];

            protected override void SetValue(string name, object value)
            {
                var definition = Definitions[name];
                // Values typed into ORE.ini by hand (or given on the command line) must still be valid.
                var text = Convert.ToString(value, CultureInfo.InvariantCulture);
                if (definition.Type == SettingType.Bool && value is bool b)
                    text = b ? "true" : "false";
                if (!TryNormalize(definition.Type, text, out var normalized, out _))
                    throw new ArgumentException("Invalid value for " + name);
                Values[name] = ToStoreValue(definition, normalized);
            }

            protected override void Load(Dictionary<string, string> optionsDictionary)
            {
                foreach (var definition in Definitions.Values)
                    Load(optionsDictionary, definition.Key, definition.StoreType);
            }

            public override void Save()
            {
                foreach (var definition in Definitions.Values)
                    Save(definition.Key);
            }

            public override void Save(string name)
            {
                Save(name, Definitions[name].StoreType);
            }

            public override void Reset()
            {
                foreach (var definition in Definitions.Values)
                    Values[definition.Key] = GetDefaultValue(definition.Key);
            }

            public string GetText(string key)
            {
                var value = Values[key];
                return value is bool b ? (b ? "true" : "false") : Convert.ToString(value, CultureInfo.InvariantCulture);
            }

            public void SetText(string key, string normalized)
            {
                Values[key] = ToStoreValue(Definitions[key], normalized);
            }

            static object ToStoreValue(SettingDefinition definition, string normalized)
            {
                switch (definition.Type)
                {
                    case SettingType.Bool: return normalized == "true";
                    case SettingType.Int: return int.Parse(normalized, CultureInfo.InvariantCulture);
                    default: return normalized;
                }
            }
        }
    }
}
