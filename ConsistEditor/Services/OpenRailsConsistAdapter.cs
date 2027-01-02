using System;
using System.IO;
using ORE.ConsistEditor.Models;
using Orts.Parsers.Msts;

namespace ORE.ConsistEditor.Services
{
    /// <summary>
    /// Reads .con files via Open Rails STFReader. Saving is handled by ConsistWriter.
    /// </summary>
    public sealed class OpenRailsConsistAdapter
    {
        public Consist LoadFromFile(string filePath)
        {
            string fileName = Path.GetFileName(filePath);
            string dir = Path.GetDirectoryName(filePath) ?? string.Empty;
            string stem = Path.GetFileNameWithoutExtension(fileName);

            var consist = new Consist
            {
                FileName = fileName,
                DirectoryPath = dir,
                ConName = stem,
                DisplayName = stem
            };

            if (!File.Exists(filePath))
                return consist;

            using var stf = new STFReader(filePath, false);
            stf.ParseBlock(new STFReader.TokenProcessor[]
            {
                new STFReader.TokenProcessor("train", () => ParseTrain(stf, consist))
            });

            return consist;
        }

        private static void ParseTrain(STFReader stf, Consist consist)
        {
            stf.MustMatch("(");
            stf.ParseBlock(new STFReader.TokenProcessor[]
            {
                new STFReader.TokenProcessor("traincfg", () => ParseTrainCfg(stf, consist))
            });
        }

        private static void ParseTrainCfg(STFReader stf, Consist consist)
        {
            stf.MustMatch("(");
            consist.ConName = stf.ReadString();

            stf.ParseBlock(new STFReader.TokenProcessor[]
            {
                new STFReader.TokenProcessor("name", () => consist.DisplayName = stf.ReadStringBlock(consist.ConName)),
                new STFReader.TokenProcessor("serial", () => consist.Serial = stf.ReadIntBlock(1)),
                new STFReader.TokenProcessor("default", () => { consist.IsDefault = true; stf.SkipBlock(); }),
                new STFReader.TokenProcessor("maxvelocity", () =>
                {
                    stf.MustMatch("(");
                    consist.MaxVelocityMps = stf.ReadFloat(STFReader.UNITS.Speed, 0f);
                    consist.AccelFactor = stf.ReadFloat(STFReader.UNITS.None, 0.001f);
                    stf.SkipRestOfBlock();
                    consist.IsMaxVelocityManual = consist.MaxVelocityMps > 0;
                }),
                new STFReader.TokenProcessor("nextwagonuid", () => consist.NextWagonUid = stf.ReadIntBlock(0)),
                new STFReader.TokenProcessor("durability", () => consist.Durability = stf.ReadFloatBlock(STFReader.UNITS.None, 1.0f)),
                new STFReader.TokenProcessor("engine", () => consist.Units.Add(ParseUnit(stf, ConsistUnitKind.Engine))),
                new STFReader.TokenProcessor("wagon", () => consist.Units.Add(ParseUnit(stf, ConsistUnitKind.Wagon))),
                new STFReader.TokenProcessor("eot", () => consist.Units.Add(ParseUnit(stf, ConsistUnitKind.Eot)))
            });
        }

        private static ConsistUnit ParseUnit(STFReader stf, ConsistUnitKind kind)
        {
            var unit = new ConsistUnit { Kind = kind };
            stf.MustMatch("(");
            stf.ParseBlock(new STFReader.TokenProcessor[]
            {
                new STFReader.TokenProcessor("uid", () => unit.Uid = stf.ReadIntBlock(0)),
                new STFReader.TokenProcessor("flip", () => { unit.IsFlipped = true; stf.SkipBlock(); }),
                new STFReader.TokenProcessor("enginedata", () => ReadDataPair(stf, unit)),
                new STFReader.TokenProcessor("wagondata", () => ReadDataPair(stf, unit)),
                new STFReader.TokenProcessor("eotdata", () => ReadDataPair(stf, unit))
            });
            return unit;
        }

        private static void ReadDataPair(STFReader stf, ConsistUnit unit)
        {
            stf.MustMatch("(");
            unit.EntityName = stf.ReadString() ?? string.Empty;
            unit.RelativeFolder = stf.ReadString() ?? string.Empty;
            stf.SkipRestOfBlock();
        }
    }
}