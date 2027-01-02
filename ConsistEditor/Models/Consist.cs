using System;
using System.Collections.Generic;
using System.Linq;

namespace ORE.ConsistEditor.Models
{
    public sealed class ConsistUnit
    {
        public int Uid { get; set; }
        public ConsistUnitKind Kind { get; set; }
        public RollingStockId RollingStockId { get; set; }
        public string EntityName { get; set; } = string.Empty;
        public string RelativeFolder { get; set; } = string.Empty;
        public bool IsFlipped { get; set; }

        public double CenterOffsetZ { get; set; }
        public double CumulativeStartLength { get; set; }
        public RollingStock RollingStock { get; set; }

        public bool IsBroken => RollingStock == null || RollingStock.LoadStatus != LoadStatus.Loaded;

        public ConsistUnit DeepCopy() => new ConsistUnit
        {
            Uid = Uid,
            Kind = Kind,
            RollingStockId = RollingStockId,
            EntityName = EntityName,
            RelativeFolder = RelativeFolder,
            IsFlipped = IsFlipped,
            CenterOffsetZ = CenterOffsetZ,
            CumulativeStartLength = CumulativeStartLength,
            RollingStock = RollingStock
        };

        public override string ToString()
        {
            string prefix = string.Empty;
            if (IsBroken) prefix += "[BROKEN] ";
            if (IsFlipped) prefix += "[F] ";
            string label = (RollingStock != null && !string.IsNullOrWhiteSpace(RollingStock.DisplayName))
                ? RollingStock.DisplayName
                : EntityName;
            return prefix + label;
        }
    }

    public sealed class ConsistMetrics
    {
        public double TotalMassTonnes { get; }
        public double EngineMassTonnes { get; }
        public double WagonMassTonnes { get; }
        public double TotalLengthMeters { get; }
        public int UnitCount { get; }
        public double CalculatedMaxVelocityMps { get; }
        public double CalculatedAccelFactor { get; }

        public ConsistMetrics(
            double totalMassTonnes,
            double engineMassTonnes,
            double wagonMassTonnes,
            double totalLengthMeters,
            int unitCount,
            double calculatedMaxVelocityMps,
            double calculatedAccelFactor)
        {
            TotalMassTonnes = totalMassTonnes;
            EngineMassTonnes = engineMassTonnes;
            WagonMassTonnes = wagonMassTonnes;
            TotalLengthMeters = totalLengthMeters;
            UnitCount = unitCount;
            CalculatedMaxVelocityMps = calculatedMaxVelocityMps;
            CalculatedAccelFactor = calculatedAccelFactor;
        }
    }

    public sealed class ConsistSnapshot
    {
        public string ConName { get; }
        public string DisplayName { get; }
        public int Serial { get; }
        public bool IsDefault { get; }
        public double Durability { get; }
        public int NextWagonUid { get; }
        public double MaxVelocityMps { get; }
        public double AccelFactor { get; }
        public bool IsMaxVelocityManual { get; }
        public bool IsModified { get; }
        public List<ConsistUnit> Units { get; }

        public ConsistSnapshot(Consist c)
        {
            ConName = c.ConName;
            DisplayName = c.DisplayName;
            Serial = c.Serial;
            IsDefault = c.IsDefault;
            Durability = c.Durability;
            NextWagonUid = c.NextWagonUid;
            MaxVelocityMps = c.MaxVelocityMps;
            AccelFactor = c.AccelFactor;
            IsMaxVelocityManual = c.IsMaxVelocityManual;
            IsModified = c.IsModified;
            Units = c.Units.Select(u => u.DeepCopy()).ToList();
        }
    }

    public sealed class Consist
    {
        public const double MinDurability = 0.0;
        public const double MaxDurability = 1.0;

        public string Id { get; } = Guid.NewGuid().ToString("N");
        public string FileName { get; set; } = string.Empty;
        public string DirectoryPath { get; set; } = string.Empty;
        public string ConName { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string ShowName => string.IsNullOrWhiteSpace(DisplayName) ? ConName : DisplayName;

        public int Serial { get; set; } = 1;
        public bool IsDefault { get; set; }

        private double _durability = 1.0;
        public double Durability
        {
            get => _durability;
            set => _durability = Math.Clamp(value, MinDurability, MaxDurability);
        }

        public int NextWagonUid { get; set; }
        public double MaxVelocityMps { get; set; }
        public double AccelFactor { get; set; } = 0.001;
        public bool IsMaxVelocityManual { get; set; }

        public List<ConsistUnit> Units { get; } = new List<ConsistUnit>();

        public bool IsNew { get; set; }
        public bool IsModified { get; set; }
        public bool IsUnsaved => IsNew || IsModified;
        public bool IsBroken => Units.Any(u => u.IsBroken);

        public ConsistMetrics Metrics { get; set; } = new ConsistMetrics(0, 0, 0, 0, 0, 0, 0.001);

        public ConsistSnapshot CaptureSnapshot() => new ConsistSnapshot(this);

        public void RestoreSnapshot(ConsistSnapshot snapshot)
        {
            ConName = snapshot.ConName;
            DisplayName = snapshot.DisplayName;
            Serial = snapshot.Serial;
            IsDefault = snapshot.IsDefault;
            Durability = snapshot.Durability;
            NextWagonUid = snapshot.NextWagonUid;
            MaxVelocityMps = snapshot.MaxVelocityMps;
            AccelFactor = snapshot.AccelFactor;
            IsMaxVelocityManual = snapshot.IsMaxVelocityManual;
            IsModified = snapshot.IsModified;
            Units.Clear();
            Units.AddRange(snapshot.Units.Select(u => u.DeepCopy()));
        }

        public override string ToString() => ShowName;
    }

    public sealed class EngSet
    {
        public Consist Consist { get; }
        public string Name { get; }

        public EngSet(Consist consist, string name)
        {
            Consist = consist;
            Name = name ?? string.Empty;
        }

        public override string ToString() => Name;
    }
}
