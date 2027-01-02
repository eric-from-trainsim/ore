using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ORE.ConsistEditor.Models;

namespace ORE.ConsistEditor.Services
{
    public static class LoadOrContainerParser
    {
        public static double GetDefaultContainerHeightMeters(string containerType)
        {
            string key = (containerType ?? string.Empty).Trim().ToLowerInvariant();
            switch (key)
            {
                case "c48ft":
                case "c53ft":
                case "c40fthc":
                case "c45fthc":
                    return 2.9;
                default:
                    return 2.6;
            }
        }

        public static bool TryParseFile(
            string filePath,
            string relativeFolder,
            string position,
            double baseOffsetX,
            double baseOffsetY,
            double baseOffsetZ,
            out FreightAnimation animation,
            out Diagnostic diagnostic)
        {
            animation = null;
            diagnostic = null;

            if (!File.Exists(filePath))
            {
                diagnostic = new Diagnostic(
                    DiagnosticSeverity.Warning,
                    "LOADOR_MISSING",
                    $"Container definition file not found: {filePath}",
                    filePath);
                return false;
            }

            try
            {
                using FileStream stream = File.OpenRead(filePath);
                using JsonDocument doc = JsonDocument.Parse(stream, new JsonDocumentOptions
                {
                    CommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true
                });

                JsonElement root = doc.RootElement;
                string shape = TryGetString(root, "shape");
                if (string.IsNullOrWhiteSpace(shape))
                {
                    diagnostic = new Diagnostic(
                        DiagnosticSeverity.Warning,
                        "LOADOR_NO_SHAPE",
                        $"Missing 'shape' field in container definition: {filePath}",
                        filePath);
                    return false;
                }

                string containerType = TryGetString(root, "containertype");
                double ox = 0, oy = 0, oz = 0;

                if (TryGetPropertyCaseInsensitive(root, "intrinsicshapeoffset", out JsonElement offsetProp)
                    && offsetProp.ValueKind == JsonValueKind.Array)
                {
                    List<JsonElement> values = offsetProp.EnumerateArray().ToList();
                    if (values.Count >= 3)
                    {
                        ox = values[0].GetDouble();
                        oy = values[1].GetDouble();
                        oz = values[2].GetDouble();
                    }
                }

                if (string.Equals(position, "above", StringComparison.OrdinalIgnoreCase))
                    oy += GetDefaultContainerHeightMeters(containerType);

                animation = new FreightAnimation(
                    "../" + shape,
                    relativeFolder,
                    baseOffsetX + ox,
                    baseOffsetY + oy,
                    baseOffsetZ + oz,
                    FreightAnimationSourceKind.OrtsLoadOr);
                return true;
            }
            catch (Exception ex) when (ex is JsonException || ex is IOException || ex is InvalidOperationException)
            {
                diagnostic = new Diagnostic(
                    DiagnosticSeverity.Error,
                    "LOADOR_PARSE_ERROR",
                    $"Failed to parse .load-or JSON: {ex.Message}",
                    filePath);
                return false;
            }
        }

        private static string TryGetString(JsonElement obj, string name) =>
            TryGetPropertyCaseInsensitive(obj, name, out JsonElement prop) && prop.ValueKind == JsonValueKind.String
                ? prop.GetString()
                : null;

        private static bool TryGetPropertyCaseInsensitive(JsonElement obj, string name, out JsonElement value)
        {
            if (obj.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty prop in obj.EnumerateObject())
                {
                    if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
                    {
                        value = prop.Value;
                        return true;
                    }
                }
            }

            value = default;
            return false;
        }
    }
}
