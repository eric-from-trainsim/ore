using System;
using System.Collections.Generic;

namespace ORE.ConsistEditor.Models
{
    public sealed class CouplingInfo
    {
        public string Type { get; }
        public double Velocity { get; }
        public double SpringR0Min { get; }
        public double SpringR0Max { get; }

        public CouplingInfo(string type, double velocity = 0, double springR0Min = 0, double springR0Max = 0)
        {
            Type = type ?? string.Empty;
            Velocity = velocity;
            SpringR0Min = springR0Min;
            SpringR0Max = springR0Max;
        }
    }

    public sealed class FreightAnimation
    {
        public string ShapeName { get; }
        public string AlternativeTexturePath { get; }
        public double OffsetX { get; }
        public double OffsetY { get; }
        public double OffsetZ { get; }
        public FreightAnimationSourceKind SourceKind { get; }

        public FreightAnimation(
            string shapeName,
            string alternativeTexturePath,
            double offsetX,
            double offsetY,
            double offsetZ,
            FreightAnimationSourceKind sourceKind)
        {
            ShapeName = shapeName ?? string.Empty;
            AlternativeTexturePath = alternativeTexturePath;
            OffsetX = offsetX;
            OffsetY = offsetY;
            OffsetZ = offsetZ;
            SourceKind = sourceKind;
        }
    }

    public sealed class RollingStock
    {
        public RollingStockId Id { get; set; }
        public string FileName { get; set; } = string.Empty;
        public string DirectoryPath { get; set; } = string.Empty;
        public string RelativeFolder { get; set; } = string.Empty;
        public string NormalizedPath { get; set; } = string.Empty;
        public string OrOverridePath { get; set; }
        public string EngName { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string SearchKeywords { get; set; }

        public RollingStockCategory Category { get; set; } = RollingStockCategory.Unknown;
        public string RawType { get; set; } = string.Empty;
        public string RawEngineType { get; set; }
        public string BrakeSystemType { get; set; }
        public List<CouplingInfo> Couplings { get; } = new List<CouplingInfo>();

        // Canonical SI units
        public double SizeX { get; set; }
        public double SizeY { get; set; }
        public double SizeZ { get; set; }
        public double MassTonnes { get; set; }

        public double MaxSpeedKmh { get; set; }
        public double MaxForceNewtons { get; set; }
        public double MaxPowerKw { get; set; }
        public double MaxCurrentAmps { get; set; }

        public string ShapeName { get; set; } = string.Empty;
        public List<FreightAnimation> FreightAnimations { get; } = new List<FreightAnimation>();
        public List<string> SourceFiles { get; } = new List<string>();
        public LoadStatus LoadStatus { get; set; } = LoadStatus.Loaded;
        public List<Diagnostic> Diagnostics { get; } = new List<Diagnostic>();

        public double FullLengthMeters =>
            Couplings.Count > 0 ? Couplings[0].SpringR0Min + SizeZ : SizeZ;

        public bool IsEngine =>
            Category == RollingStockCategory.ElectricEngine
            || Category == RollingStockCategory.DieselEngine
            || Category == RollingStockCategory.SteamEngine;

        public ConsistUnitKind ToUnitKind()
        {
            if (Category == RollingStockCategory.Eot)
                return ConsistUnitKind.Eot;
            if (IsEngine)
                return ConsistUnitKind.Engine;
            return ConsistUnitKind.Wagon;
        }

        public override string ToString() =>
            string.IsNullOrWhiteSpace(DisplayName) ? EngName : DisplayName;
    }
}
