// ORE - Other Route Editor
// File: SettingsTxtImport.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-25 22:01 UTC  Created (user request). Settings > General > Import TSRE settings: reads TSRE's settings.txt and turns
//                         every value with a meaning ORE shares into the ORE setting, with the units changed where they differ.
//                         Also the map services (imageMapsUrl, imageMapsZoomOffset, MapAPIKey; was in Map imagery) and gameRoot.
//   2026-12-26 17:01 UTC  Camera and mouse speeds down to 0.001.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using ORE.Imagery;

namespace ORE
{
    /// <summary>What a TSRE settings.txt holds that ORE can use. Reading changes nothing.</summary>
    public sealed class SettingsTxtImport
    {
        /// <summary>One value for an ORE setting.</summary>
        public sealed class Found
        {
            public string Key, Text;
            /// <summary>The line it comes from, as "name = value".</summary>
            public string Source;
            /// <summary>What was converted, or null.</summary>
            public string Note;
        }

        /// <summary>A map service: address, zoom offset and key; what the file does not give is null.</summary>
        public sealed class FoundService
        {
            public string Name, Url, Key;
            public int? ZoomOffset;
        }

        public readonly List<Found> Settings = new List<Found>();
        public readonly List<FoundService> Services = new List<FoundService>();
        /// <summary>gameRoot, for the launcher's folder list; null when not given.</summary>
        public string ContentFolder;
        /// <summary>Values ORE has a setting for but can't use, with the reason.</summary>
        public readonly List<string> NotUsed = new List<string>();
        /// <summary>Names in the file that mean nothing to ORE.</summary>
        public readonly List<string> NoCounterpart = new List<string>();

        public bool IsEmpty => Settings.Count == 0 && Services.Count == 0 && ContentFolder == null;

        public const string ImportedService = "Imported map";

        /// <summary>Spacing of the height samples that terrain sizes in settings.txt are counted in.</summary>
        const double SampleMetres = 8;

        /// <summary>One line of the table: name in settings.txt, ORE setting, limits, and the conversion where the units differ.</summary>
        sealed class Rule
        {
            public string From, To;
            public double Min = double.MinValue, Max = double.MaxValue;
            public Func<double, double> Convert;
            public string Note;
        }

        static readonly Rule[] Rules =
        {
            new Rule { From = "numRecentItems", To = "numRecentItems", Min = 1, Max = 1000 },
            new Rule { From = "useImperial", To = "useImperial" },
            new Rule { From = "logFileMax", To = "logKeepCount", Min = 1 },
            new Rule { From = "logFileDays", To = "logKeepDays", Min = 1 },
            new Rule { From = "writeEnabled", To = "writeEnabled" },
            new Rule { From = "deleteTrWatermarks", To = "deleteTrWatermarks" },
            new Rule { From = "deleteViewDbSpheres", To = "deleteViewDbSpheres" },
            new Rule { From = "legacySupport", To = "legacySupport" },
            new Rule { From = "sortTileObjects", To = "sortTileObjects" },
            new Rule { From = "useQuadTree", To = "useQuadTree" },
            new Rule { From = "deepUnderground", To = "deepObjectDepth", Min = 0, Convert = v => -v, Note = "a depth, so without the minus sign" },
            new Rule { From = "defaultMoveStep", To = "defaultMoveStep", Min = 0.0001 },
            new Rule { From = "maxAutoPlacement", To = "maxAutoPlacement", Min = 1 },
            new Rule { From = "snapableRadius", To = "snapableRadius", Min = 0 },
            new Rule { From = "snapableOnlyRot", To = "snapableOnlyRot" },
            new Rule { From = "trackGap", To = "tdbJoinGap", Min = 0.0001 },
            new Rule { From = "markerLines", To = "showLocationFlags" },
            new Rule { From = "sigOffset", To = "linesideOffset", Min = 0.0001 },
            new Rule { From = "terrainBrushSize", To = "terrainBrushRadius", Min = 1, Max = 500, Convert = v => v * SampleMetres, Note = "height samples of 8 m, now metres" },
            new Rule { From = "terrainBrushIntensity", To = "terrainBrushIntensity", Min = 0.01, Max = 50, Convert = v => v / 10, Note = "percent, now metres per step" },
            new Rule { From = "terrainSize", To = "terrainFormationWidth", Min = 0.5, Max = 30, Convert = v => (2 * v - 1) * SampleMetres / 2, Note = "height samples of 8 m, now metres each side" },
            new Rule { From = "terrainCut", To = "terrainCutSlope", Min = 0.25, Max = 2, Convert = v => SampleMetres / v, Note = "metres per 8 m sample, now the nearest H:V slope" },
            new Rule { From = "terrainEmbankment", To = "terrainFillSlope", Min = 0.25, Max = 2, Convert = v => SampleMetres / v, Note = "metres per 8 m sample, now the nearest H:V slope" },
            new Rule { From = "terrainRadius", To = "terrainReach", Min = 2, Max = 200, Convert = v => v * SampleMetres, Note = "height samples of 8 m, now metres" },
            new Rule { From = "geoPath", To = "geoPath" },
            new Rule { From = "mapImageResolution", To = "imagerySize" },
            new Rule { From = "cameraSpeedStd", To = "cameraSpeedStd", Min = 0.001, Max = 1000 },
            new Rule { From = "cameraSpeedMin", To = "cameraSpeedMin", Min = 0.001, Max = 1000 },
            new Rule { From = "cameraSpeedMax", To = "cameraSpeedMax", Min = 0.001, Max = 1000 },
            new Rule { From = "mouseSpeed", To = "mouseSpeed", Min = 0.001, Max = 20 },
            new Rule { From = "wireLineHeight", To = "wireLineHeight", Min = 0, Max = 1000 },
            new Rule { From = "selectedColor", To = "selectedColor" },
            new Rule { From = "selectedWidth", To = "selectedWidth", Min = 1, Max = 10 },
        };

        /// <summary>Names handled outside the table.</summary>
        static readonly string[] Special =
        {
            "gameRoot", "debugOutput", "extendedDebug", "mapEngine", "imageMapsUrl", "imageMapsZoomOffset", "MapAPIKey",
            "MapboxImageMapsUrl", "MapboxImageMapsZoomOffset", "MapboxMapAPIKey", "GoogleImageMapsUrl", "GoogleMapAPIKey",
        };

        /// <summary>Read the file; definition gives an ORE setting by its key (null = this ORE has none).</summary>
        public static SettingsTxtImport Read(string path, Func<string, SettingDefinition> definition)
        {
            var values = ReadValues(File.ReadAllLines(path));
            var result = new SettingsTxtImport();
            foreach (var rule in Rules)
                if (values.TryGetValue(rule.From, out var text) && definition(rule.To) is SettingDefinition target)
                    result.Add(rule, target, text);
            result.AddLogLevel(values, definition);
            result.AddServices(values, definition);
            if (values.TryGetValue("gameRoot", out var root)) result.ContentFolder = root.Replace('/', '\\');
            result.NoCounterpart.AddRange(values.Keys.Where(k => !Rules.Any(r => Same(r.From, k)) && !Special.Any(s => Same(s, k))));
            return result;
        }

        /// <summary>The names and values in the file, without comments and quotes. The last of a repeated name counts; empty ones are left out.</summary>
        internal static Dictionary<string, string> ReadValues(IEnumerable<string> lines)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in lines)
            {
                var line = raw.Trim().TrimStart('\uFEFF');
                var equals = line.IndexOf('=');
                if (equals <= 0 || line.StartsWith("#") || line.StartsWith("//")) continue;
                var name = line.Substring(0, equals).Trim();
                var value = (" " + line.Substring(equals + 1)).Replace('\t', ' ');
                // An address holds "//" itself, so there a comment needs a space in front.
                var comment = value.IndexOf(value.Contains("://") ? " //" : "//", StringComparison.Ordinal);
                if (comment >= 0) value = value.Substring(0, comment);
                value = value.Trim();
                comment = value.IndexOf(" #", StringComparison.Ordinal);
                if (comment >= 0) value = value.Substring(0, comment);
                value = value.Replace("\"", "").Trim().TrimEnd(';').Trim();
                if (value.Length > 0) values[name] = value;
                else values.Remove(name);
            }
            return values;
        }

        void Add(Rule rule, SettingDefinition target, string text)
        {
            var source = rule.From + " = " + text;
            string value, note = null;
            switch (target.Type)
            {
                case SettingType.Bool:
                    value = IsOn(text) ? "true" : "false";
                    break;
                case SettingType.Color:
                    if (!TryColor(text, out value)) { NotUsed.Add(source + ": not a color"); return; }
                    break;
                case SettingType.Dir:
                    value = text.Replace('/', '\\');
                    if (!Directory.Exists(value)) note = "this folder is not there now";
                    break;
                default:
                    if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || double.IsNaN(number) || double.IsInfinity(number)) { NotUsed.Add(source + ": not a number"); return; }
                    if (rule.Convert != null) { number = rule.Convert(number); note = rule.Note; }
                    if (double.IsNaN(number) || number < rule.Min || number > rule.Max)
                    {
                        NotUsed.Add(source + ": " + (rule.Convert != null && !double.IsInfinity(number) ? "is " + Number(number) + " in ORE, " : "") + "outside the range of " + target.Label);
                        return;
                    }
                    if (target.Type == SettingType.Int) number = Math.Round(number);
                    value = Number(number);
                    if (target.Type == SettingType.Choice)
                    {
                        // Converted values go to the nearest choice; the others have to be in the list.
                        value = rule.Convert != null
                            ? target.Choices.OrderBy(c => Math.Abs(double.Parse(c, CultureInfo.InvariantCulture) - number)).First()
                            : target.Choices.FirstOrDefault(c => Same(c, value));
                        if (value == null) { NotUsed.Add(source + ": ORE has " + string.Join(", ", target.Choices)); return; }
                    }
                    break;
            }
            AddSetting(target, value, source, note);
        }

        void AddSetting(SettingDefinition target, string text, string source, string note)
        {
            if (EditorSettings.TryNormalize(target.Type, text, out var normalized, out var error))
                Settings.Add(new Found { Key = target.Key, Text = normalized, Source = source, Note = note });
            else
                NotUsed.Add(source + ": " + error);
        }

        void AddLogLevel(Dictionary<string, string> values, Func<string, SettingDefinition> definition)
        {
            var target = definition("logLevel");
            var names = new[] { "debugOutput", "extendedDebug" }.Where(values.ContainsKey).ToList();
            if (target == null || names.Count == 0) return;
            var debug = names.Any(n => IsOn(values[n]) || Same(values[n], "ext"));
            AddSetting(target, debug ? "debug" : "normal", string.Join(", ", names.Select(n => n + " = " + values[n])), null);
        }

        #region Map services

        void AddServices(Dictionary<string, string> values, Func<string, SettingDefinition> definition)
        {
            string Value(string name) => values.TryGetValue(name, out var v) ? v : null;
            AddService("Mapbox", Value("MapboxImageMapsUrl"), Value("MapboxImageMapsZoomOffset"), Value("MapboxMapAPIKey"));
            AddService("Google Maps", Value("GoogleImageMapsUrl"), null, Value("GoogleMapAPIKey"));

            string url = Value("imageMapsUrl"), offset = Value("imageMapsZoomOffset"), key = Value("MapAPIKey"), engine = Value("mapEngine");
            var name = ServiceOf(url) ?? ServiceOf(engine) ?? (url != null ? ImportedService : null);
            if (name != null)
                AddService(name, url, offset, key);
            else if (offset != null || key != null)
                NotUsed.Add(string.Join(", ", new[] { offset != null ? "imageMapsZoomOffset" : null, key != null ? "MapAPIKey" : null }.Where(s => s != null)) + ": no imageMapsUrl that says for which map service");

            if (name != null && definition("imagerySource") is SettingDefinition target)
                AddSetting(target, name, url != null ? "imageMapsUrl" : "mapEngine = " + engine, null);
        }

        static string ServiceOf(string text) => text == null ? null
            : text.IndexOf("mapbox", StringComparison.OrdinalIgnoreCase) >= 0 ? "Mapbox"
            : text.IndexOf("google", StringComparison.OrdinalIgnoreCase) >= 0 ? "Google Maps" : null;

        void AddService(string name, string url, string offsetText, string key)
        {
            int? offset = null;
            if (offsetText != null)
            {
                if (int.TryParse(offsetText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var o)) offset = o;
                else NotUsed.Add("imageMapsZoomOffset = " + offsetText + ": not a whole number");
            }
            if (key != null && key.StartsWith("{")) key = null;   // the placeholder of the sample file
            if (url != null)
            {
                url = SplitKey(url, out var inUrl);
                key = inUrl ?? key;
                if (key != null && url.IndexOf("{key}", StringComparison.OrdinalIgnoreCase) < 0) url += "{key}";
            }
            if (url == null && offset == null && key == null) return;
            var service = Services.FirstOrDefault(s => Same(s.Name, name));
            if (service == null) Services.Add(service = new FoundService { Name = name });
            service.Url = url ?? service.Url;
            service.Key = key ?? service.Key;
            service.ZoomOffset = offset ?? service.ZoomOffset;
        }

        /// <summary>imageMapsUrl ends with the key, or MapAPIKey is put after it; ORE keeps the key apart as {key}.</summary>
        static string SplitKey(string url, out string key)
        {
            key = null;
            var at = -1;
            foreach (var name in new[] { "access_token=", "key=" })
            {
                var i = url.IndexOf(name, StringComparison.OrdinalIgnoreCase);
                if (i >= 0) { at = i + name.Length; break; }
            }
            if (at < 0) return url;
            var end = url.IndexOf('&', at);
            if (end < 0) end = url.Length;
            var found = url.Substring(at, end - at);
            if (found.Length > 0 && !found.StartsWith("{")) key = found;
            return url.Substring(0, at) + "{key}" + url.Substring(end);
        }

        /// <summary>Put the services into the list; one that is there keeps what the file does not give.</summary>
        public static void Apply(IEnumerable<FoundService> found, ImageryServiceStore store)
        {
            foreach (var from in found)
            {
                var service = store.Services.FirstOrDefault(s => Same(s.Name, from.Name));
                if (service == null)
                {
                    service = ImageryServiceStore.Presets().FirstOrDefault(s => Same(s.Name, from.Name)) ?? new ImageryService { Name = from.Name };
                    store.Services.Add(service);
                }
                if (from.Url != null) service.Url = from.Url;
                if (from.Key != null) service.Key = from.Key;
                if (from.ZoomOffset != null) service.ZoomOffset = from.ZoomOffset.Value;
            }
        }

        #endregion

        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        /// <summary>As settings.txt is read: these three mean on, anything else off.</summary>
        static bool IsOn(string text) => Same(text, "true") || Same(text, "on") || text == "1";

        static string Number(double value) => Math.Round(value, 4).ToString("0.####", CultureInfo.InvariantCulture);

        /// <summary>#RRGGBB, #RGB or a color name, as #RRGGBB.</summary>
        static bool TryColor(string text, out string hex)
        {
            hex = null;
            Color color;
            try { color = ColorTranslator.FromHtml(text); }
            catch (Exception) { return false; }
            if (color.IsEmpty || (color.IsNamedColor && !color.IsKnownColor)) return false;
            hex = string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", color.R, color.G, color.B);
            return true;
        }
    }
}
