using System.Collections.Generic;

namespace ORE.ConsistEditor.Models
{
    public sealed class WorkspaceValidationResult
    {
        public bool IsValid { get; }
        public int ConsistFileCount { get; }
        public int TrainsetDirectoryCount { get; }
        public bool HasEotDirectory { get; }
        public List<Diagnostic> Diagnostics { get; }

        public WorkspaceValidationResult(
            bool isValid,
            int consistFileCount,
            int trainsetDirectoryCount,
            bool hasEotDirectory,
            List<Diagnostic> diagnostics)
        {
            IsValid = isValid;
            ConsistFileCount = consistFileCount;
            TrainsetDirectoryCount = trainsetDirectoryCount;
            HasEotDirectory = hasEotDirectory;
            Diagnostics = diagnostics ?? new List<Diagnostic>();
        }
    }

    public static class CategoryGlyphs
    {
        private static readonly Dictionary<RollingStockCategory, (string Glyph, bool Highlight)> Map =
            new Dictionary<RollingStockCategory, (string, bool)>
            {
                [RollingStockCategory.Carriage] = ("C", false),
                [RollingStockCategory.Freight] = ("F", false),
                [RollingStockCategory.Tender] = ("T", false),
                [RollingStockCategory.ElectricEngine] = ("E", true),
                [RollingStockCategory.DieselEngine] = ("D", true),
                [RollingStockCategory.SteamEngine] = ("S", true),
                [RollingStockCategory.Eot] = ("O", true)
            };

        public static (string Glyph, bool Highlight) Get(RollingStockCategory category) =>
            Map.TryGetValue(category, out var value) ? value : ("?", false);
    }
}
