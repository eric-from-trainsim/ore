using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ORE.ConsistEditor.Models;

namespace ORE.ConsistEditor.Services
{
    /// <summary>
    /// Atomic UTF-16LE + BOM serializer for MSTS / Open Rails .con files.
    /// </summary>
    public static class ConsistWriter
    {
        private const string Header = "SIMISA@@@@@@@@@@JINX0D0t______";

        public static string QuoteIfRequired(string value)
        {
            if (string.IsNullOrEmpty(value))
                return "\"\"";

            if (value.Contains(' ') || value.Any(c => c > 255))
                return $"\"{value}\"";

            return value;
        }

        public static string Serialize(Consist consist)
        {
            if (consist == null) throw new ArgumentNullException(nameof(consist));

            StringBuilder sb = new StringBuilder();
            sb.AppendLine(Header);
            sb.AppendLine();
            sb.AppendLine("Train (");
            sb.AppendLine($"\tTrainCfg ( \"{consist.ConName}\"");

            if (!string.IsNullOrEmpty(consist.DisplayName))
                sb.AppendLine($"\t\tName ( \"{consist.DisplayName}\" )");

            if (consist.Serial > 0)
                sb.AppendLine($"\t\tSerial ( {consist.Serial} )");

            if (consist.IsDefault)
                sb.AppendLine("\t\tDefault ( )");

            sb.AppendLine(string.Create(
                CultureInfo.InvariantCulture,
                $"\t\tMaxVelocity ( {consist.MaxVelocityMps:F5} {consist.AccelFactor:F5} )"));

            sb.AppendLine($"\t\tNextWagonUID ( {consist.NextWagonUid} )");
            sb.AppendLine(string.Create(
                CultureInfo.InvariantCulture,
                $"\t\tDurability ( {consist.Durability:F5} )"));

            foreach (ConsistUnit unit in consist.Units)
            {
                string name = QuoteIfRequired(unit.EntityName);
                string folder = QuoteIfRequired(unit.RelativeFolder);

                switch (unit.Kind)
                {
                    case ConsistUnitKind.Eot:
                        sb.AppendLine("\t\tORTSEot (");
                        sb.AppendLine($"\t\t\tUiD ( {unit.Uid} )");
                        sb.AppendLine($"\t\t\tEOTData ( {name} {folder} )");
                        sb.AppendLine("\t\t)");
                        break;

                    case ConsistUnitKind.Engine:
                        sb.AppendLine("\t\tEngine (");
                        if (unit.IsFlipped)
                            sb.AppendLine("\t\t\tFlip ( )");
                        sb.AppendLine($"\t\t\tUiD ( {unit.Uid} )");
                        sb.AppendLine($"\t\t\tEngineData ( {name} {folder} )");
                        sb.AppendLine("\t\t)");
                        break;

                    default:
                        sb.AppendLine("\t\tWagon (");
                        sb.AppendLine($"\t\t\tWagonData ( {name} {folder} )");
                        if (unit.IsFlipped)
                            sb.AppendLine("\t\t\tFlip ( )");
                        sb.AppendLine($"\t\t\tUiD ( {unit.Uid} )");
                        sb.AppendLine("\t\t)");
                        break;
                }
            }

            sb.AppendLine("\t)");
            sb.AppendLine(")");
            return sb.ToString();
        }

        public static async Task WriteAtomicAsync(Consist consist, string targetPath, CancellationToken ct = default)
        {
            string directory = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            string tempPath = $"{targetPath}.tmp.{Guid.NewGuid():N}";
            UnicodeEncoding encoding = new UnicodeEncoding(bigEndian: false, byteOrderMark: true);
            string content = Serialize(consist);

            try
            {
                await File.WriteAllTextAsync(tempPath, content, encoding, ct).ConfigureAwait(false);
                File.Move(tempPath, targetPath, overwrite: true);
            }
            catch
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
                throw;
            }
        }
    }
}
