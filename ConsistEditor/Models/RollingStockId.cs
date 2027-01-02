using System;

namespace ORE.ConsistEditor.Models
{
    public readonly struct RollingStockId : IEquatable<RollingStockId>
    {
        public string NormalizedValue { get; }

        public RollingStockId(string normalizedValue)
        {
            NormalizedValue = normalizedValue ?? string.Empty;
        }

        public static RollingStockId FromRelativePath(string folderCategory, string relativeFolder, string fileName)
        {
            string raw = (folderCategory + "/" + relativeFolder + "/" + fileName).Replace('\\', '/');
            while (raw.Contains("//", StringComparison.Ordinal))
            {
                raw = raw.Replace("//", "/", StringComparison.Ordinal);
            }

            return new RollingStockId(raw.Trim('/').ToLowerInvariant());
        }

        public bool Equals(RollingStockId other) =>
            string.Equals(NormalizedValue, other.NormalizedValue, StringComparison.OrdinalIgnoreCase);

        public override bool Equals(object obj) => obj is RollingStockId other && Equals(other);

        public override int GetHashCode() =>
            StringComparer.OrdinalIgnoreCase.GetHashCode(NormalizedValue ?? string.Empty);

        public static bool operator ==(RollingStockId left, RollingStockId right) => left.Equals(right);
        public static bool operator !=(RollingStockId left, RollingStockId right) => !left.Equals(right);

        public override string ToString() => NormalizedValue;
    }
}
