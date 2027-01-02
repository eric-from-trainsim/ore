using System;
using System.IO;
using ORE.ConsistEditor.Models;
using Orts.Parsers.Msts;

namespace ORE.ConsistEditor.Services
{
    /// <summary>
    /// Reads .eng / .wag / .eot metadata via Open Rails STFReader.
    /// </summary>
    public sealed class OpenRailsRollingStockAdapter
    {
        public RollingStock LoadFromFile(string filePath, string folderCategory, OpenRailsReaderOptions options)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                return null;

            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            if (ext == ".inc")
                return null; // Include files are not standalone rolling stock entries.

            string fileName = Path.GetFileName(filePath);
            string dir = Path.GetDirectoryName(filePath) ?? string.Empty;
            string relativeFolder = Path.GetFileName(dir);
            string stem = Path.GetFileNameWithoutExtension(fileName);

            var stock = new RollingStock
            {
                Id = RollingStockId.FromRelativePath(folderCategory, relativeFolder, fileName),
                FileName = fileName,
                DirectoryPath = dir,
                RelativeFolder = relativeFolder,
                NormalizedPath = filePath.Replace('\\', '/').ToLowerInvariant(),
                EngName = stem,
                DisplayName = stem,
                Category = ext == ".eot" ? RollingStockCategory.Eot : RollingStockCategory.Unknown,
                LoadStatus = LoadStatus.Loaded
            };
            stock.SourceFiles.Add(filePath);

            try
            {
                using var stf = new STFReader(filePath, false);
                stf.ParseBlock(new STFReader.TokenProcessor[]
                {
                    new STFReader.TokenProcessor("wagon", () => ParseWagonBlock(stf, stock)),
                    new STFReader.TokenProcessor("engine", () => ParseEngineBlock(stf, stock)),
                    new STFReader.TokenProcessor("eot", () => ParseWagonBlock(stf, stock))
                });

                if (stock.Category == RollingStockCategory.Unknown)
                    stock.Category = MapCategory(stock.RawType, stock.RawEngineType, ext);
            }
            catch (Exception ex)
            {
                stock.LoadStatus = LoadStatus.Error;
                stock.Diagnostics.Add(new Diagnostic(
                    DiagnosticSeverity.Error,
                    "STF_PARSE_ERROR",
                    ex.Message,
                    filePath));
            }

            return stock;
        }

        private static void ParseWagonBlock(STFReader stf, RollingStock stock)
        {
            stf.MustMatch("(");
            string tokenName = stf.ReadString();
            if (!string.IsNullOrWhiteSpace(tokenName))
                stock.EngName = tokenName;

            stf.ParseBlock(new STFReader.TokenProcessor[]
            {
                new STFReader.TokenProcessor("name", () => stock.DisplayName = stf.ReadStringBlock(stock.DisplayName)),
                new STFReader.TokenProcessor("type", () => stock.RawType = stf.ReadStringBlock(stock.RawType)),
                new STFReader.TokenProcessor("wagonshape", () => stock.ShapeName = stf.ReadStringBlock(stock.ShapeName)),
                new STFReader.TokenProcessor("brakesystemtype", () => stock.BrakeSystemType = stf.ReadStringBlock(stock.BrakeSystemType)),
                new STFReader.TokenProcessor("size", () =>
                {
                    stf.MustMatch("(");
                    stock.SizeX = stf.ReadFloat(STFReader.UNITS.Distance, 0f);
                    stock.SizeY = stf.ReadFloat(STFReader.UNITS.Distance, 0f);
                    stock.SizeZ = stf.ReadFloat(STFReader.UNITS.Distance, 0f);
                    stf.SkipRestOfBlock();
                }),
                new STFReader.TokenProcessor("mass", () =>
                {
                    stock.MassTonnes = stf.ReadFloatBlock(STFReader.UNITS.Mass, 0f) / 1000.0;
                }),
                new STFReader.TokenProcessor("coupling", () => ParseCoupling(stf, stock))
            });
        }

        private static void ParseEngineBlock(STFReader stf, RollingStock stock)
        {
            stf.MustMatch("(");
            string tokenName = stf.ReadString();
            if (!string.IsNullOrWhiteSpace(tokenName))
                stock.EngName = tokenName;

            stf.ParseBlock(new STFReader.TokenProcessor[]
            {
                new STFReader.TokenProcessor("name", () => stock.DisplayName = stf.ReadStringBlock(stock.DisplayName)),
                new STFReader.TokenProcessor("type", () => stock.RawEngineType = stf.ReadStringBlock(stock.RawEngineType)),
                new STFReader.TokenProcessor("maxvelocity", () =>
                {
                    stock.MaxSpeedKmh = stf.ReadFloatBlock(STFReader.UNITS.Speed, 0f) * 3.6;
                }),
                new STFReader.TokenProcessor("maxforce", () =>
                {
                    stock.MaxForceNewtons = stf.ReadFloatBlock(STFReader.UNITS.Force, 0f);
                }),
                new STFReader.TokenProcessor("maxpower", () =>
                {
                    stock.MaxPowerKw = stf.ReadFloatBlock(STFReader.UNITS.Power, 0f) / 1000.0;
                }),
                new STFReader.TokenProcessor("maxcurrent", () =>
                {
                    stock.MaxCurrentAmps = stf.ReadFloatBlock(STFReader.UNITS.Current, 0f);
                })
            });
        }

        private static void ParseCoupling(STFReader stf, RollingStock stock)
        {
            string type = string.Empty;
            double velocity = 0;
            double r0Min = 0;
            double r0Max = 0;

            stf.MustMatch("(");
            stf.ParseBlock(new STFReader.TokenProcessor[]
            {
                new STFReader.TokenProcessor("type", () => type = stf.ReadStringBlock(string.Empty)),
                new STFReader.TokenProcessor("velocity", () => velocity = stf.ReadFloatBlock(STFReader.UNITS.Speed, 0f)),
                new STFReader.TokenProcessor("spring", () =>
                {
                    stf.MustMatch("(");
                    stf.ParseBlock(new STFReader.TokenProcessor[]
                    {
                        new STFReader.TokenProcessor("r0", () =>
                        {
                            stf.MustMatch("(");
                            r0Min = stf.ReadFloat(STFReader.UNITS.Distance, 0f);
                            r0Max = stf.ReadFloat(STFReader.UNITS.Distance, 0f);
                            stf.SkipRestOfBlock();
                        })
                    });
                })
            });

            if (!string.IsNullOrWhiteSpace(type))
                stock.Couplings.Add(new CouplingInfo(type, velocity, r0Min, r0Max));
        }

        private static RollingStockCategory MapCategory(string rawType, string rawEngineType, string ext)
        {
            if (ext == ".eot") return RollingStockCategory.Eot;

            string eng = (rawEngineType ?? string.Empty).Trim().ToLowerInvariant();
            if (eng.Contains("electric")) return RollingStockCategory.ElectricEngine;
            if (eng.Contains("diesel")) return RollingStockCategory.DieselEngine;
            if (eng.Contains("steam")) return RollingStockCategory.SteamEngine;

            string wag = (rawType ?? string.Empty).Trim().ToLowerInvariant();
            if (wag.Contains("carriage")) return RollingStockCategory.Carriage;
            if (wag.Contains("tender")) return RollingStockCategory.Tender;
            if (wag.Contains("freight")) return RollingStockCategory.Freight;

            return ext == ".eng" ? RollingStockCategory.DieselEngine : RollingStockCategory.Freight;
        }

        public static string ResolveRollingStockPath(OpenRailsReaderOptions options, ConsistUnit unit)
        {
            switch (unit.Kind)
            {
                case ConsistUnitKind.Eot:
                    return Path.Combine(options.EotPath, unit.RelativeFolder, unit.EntityName + ".eot");
                case ConsistUnitKind.Engine:
                    return Path.Combine(options.TrainsetPath, unit.RelativeFolder, unit.EntityName + ".eng");
                default:
                    return Path.Combine(options.TrainsetPath, unit.RelativeFolder, unit.EntityName + ".wag");
            }
        }
    }
}