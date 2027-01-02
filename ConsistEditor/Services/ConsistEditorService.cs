using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ORE.ConsistEditor.Models;

namespace ORE.ConsistEditor.Services
{
    public sealed class ConsistEditorService
    {
        public void AddUnits(
            Consist consist,
            RollingStock stock,
            InsertPosition position,
            int? targetIndex,
            int count,
            bool isFlipped = false)
        {
            if (consist == null) throw new ArgumentNullException(nameof(consist));
            if (stock == null) throw new ArgumentNullException(nameof(stock));
            if (count <= 0) return;

            for (int i = 0; i < count; i++)
            {
                ConsistUnit unit = CreateUnit(consist, stock, isFlipped);
                switch (position)
                {
                    case InsertPosition.Beginning:
                        consist.Units.Insert(0, unit);
                        break;
                    case InsertPosition.AfterSelected:
                        int insertAt = consist.Units.Count == 0
                            ? 0
                            : Math.Clamp((targetIndex ?? (consist.Units.Count - 1)) + 1, 0, consist.Units.Count);
                        consist.Units.Insert(insertAt, unit);
                        break;
                    default:
                        consist.Units.Add(unit);
                        break;
                }
            }

            consist.IsModified = true;
            Recalculate(consist);
        }

        public void AddConsistUnits(Consist target, Consist source, bool flipAndReverse)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (ReferenceEquals(target, source)) return;

            IEnumerable<ConsistUnit> items = flipAndReverse
                ? source.Units.AsEnumerable().Reverse()
                : source.Units;

            foreach (ConsistUnit src in items)
            {
                ConsistUnit copy = src.DeepCopy();
                copy.Uid = target.NextWagonUid++;
                copy.IsFlipped = flipAndReverse ? !src.IsFlipped : src.IsFlipped;
                target.Units.Add(copy);
            }

            target.IsModified = true;
            Recalculate(target);
        }

        public void RemoveUnit(Consist consist, int index)
        {
            if (consist == null || index < 0 || index >= consist.Units.Count) return;
            consist.Units.RemoveAt(index);
            consist.IsModified = true;
            Recalculate(consist);
        }

        public void MoveUnit(Consist consist, int fromIndex, int toIndex)
        {
            if (consist == null) return;
            if (fromIndex < 0 || fromIndex >= consist.Units.Count) return;
            if (toIndex < 0 || toIndex >= consist.Units.Count) return;
            if (fromIndex == toIndex) return;

            ConsistUnit unit = consist.Units[fromIndex];
            consist.Units.RemoveAt(fromIndex);
            consist.Units.Insert(toIndex, unit);
            consist.IsModified = true;
            Recalculate(consist);
        }

        public void FlipUnit(Consist consist, int index)
        {
            if (consist == null || index < 0 || index >= consist.Units.Count) return;
            consist.Units[index].IsFlipped = !consist.Units[index].IsFlipped;
            consist.IsModified = true;
        }

        public void ReverseConsist(Consist consist)
        {
            if (consist == null) return;
            consist.Units.Reverse();
            for (int i = 0; i < consist.Units.Count; i++)
            {
                consist.Units[i].IsFlipped = !consist.Units[i].IsFlipped;
                consist.Units[i].Uid = i;
            }

            consist.IsModified = true;
            Recalculate(consist);
        }

        public void ReplaceUnitAt(Consist consist, int index, RollingStock replacement)
        {
            if (consist == null) throw new ArgumentNullException(nameof(consist));
            if (replacement == null) throw new ArgumentNullException(nameof(replacement));
            if (index < 0 || index >= consist.Units.Count)
                throw new ArgumentOutOfRangeException(nameof(index), index, "Unit index is out of range.");

            ApplyReplacement(consist.Units[index], replacement);
            consist.IsModified = true;
            Recalculate(consist);
        }

        public int ReplaceAllInConsist(Consist consist, RollingStockId oldId, RollingStock replacement)
        {
            if (consist == null || replacement == null) return 0;
            int count = 0;
            foreach (ConsistUnit unit in consist.Units)
            {
                if (unit.RollingStockId == oldId)
                {
                    ApplyReplacement(unit, replacement);
                    count++;
                }
            }

            if (count > 0)
            {
                consist.IsModified = true;
                Recalculate(consist);
            }

            return count;
        }

        public int ReplaceAllInWorkspace(IEnumerable<Consist> consists, RollingStockId oldId, RollingStock replacement)
        {
            int total = 0;
            foreach (Consist consist in consists)
            {
                total += ReplaceAllInConsist(consist, oldId, replacement);
            }

            return total;
        }

        public void Recalculate(Consist consist)
        {
            if (consist == null) return;

            double runningLength = 0;
            double totalMass = 0;
            double engineMass = 0;
            double maxSpeedKmh = 0;
            double totalForceN = 0;

            foreach (ConsistUnit unit in consist.Units)
            {
                unit.CumulativeStartLength = runningLength;
                RollingStock stock = unit.RollingStock;
                if (stock == null || stock.LoadStatus != LoadStatus.Loaded)
                {
                    unit.CenterOffsetZ = runningLength;
                    continue;
                }

                double len = stock.FullLengthMeters;
                unit.CenterOffsetZ = runningLength + (len / 2.0);
                runningLength += len;
                totalMass += stock.MassTonnes;

                // Explicitly exclude EOT (category 7) from engine mass/traction metrics
                if (stock.IsEngine)
                {
                    engineMass += stock.MassTonnes;
                    if (stock.MaxSpeedKmh > maxSpeedKmh)
                        maxSpeedKmh = stock.MaxSpeedKmh;
                    totalForceN += stock.MaxForceNewtons;
                }
            }

            double calcMaxVelMps = maxSpeedKmh / 3.6;
            double calcAccel = totalMass > 0
                ? Math.Clamp((0.8 * totalForceN * 0.001) / totalMass, 0.001, 1.0)
                : 0.001;

            if (!consist.IsMaxVelocityManual)
            {
                consist.MaxVelocityMps = calcMaxVelMps;
                consist.AccelFactor = calcAccel;
            }

            consist.Metrics = new ConsistMetrics(
                totalMass,
                engineMass,
                totalMass - engineMass,
                runningLength,
                consist.Units.Count,
                calcMaxVelMps,
                calcAccel);
        }

        private static ConsistUnit CreateUnit(Consist consist, RollingStock stock, bool isFlipped) => new ConsistUnit
        {
            Uid = consist.NextWagonUid++,
            Kind = stock.ToUnitKind(),
            RollingStockId = stock.Id,
            EntityName = Path.GetFileNameWithoutExtension(stock.FileName),
            RelativeFolder = stock.RelativeFolder,
            IsFlipped = isFlipped,
            RollingStock = stock
        };

        private static void ApplyReplacement(ConsistUnit unit, RollingStock replacement)
        {
            unit.Kind = replacement.ToUnitKind();
            unit.RollingStockId = replacement.Id;
            unit.EntityName = Path.GetFileNameWithoutExtension(replacement.FileName);
            unit.RelativeFolder = replacement.RelativeFolder;
            unit.RollingStock = replacement;
        }
    }
}
