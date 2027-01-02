using System.IO;

namespace ORE.ConsistEditor.Services
{
    public sealed class OpenRailsReaderOptions
    {
        public string RootPath { get; set; } = string.Empty;
        public bool EnableOpenRailsOverrides { get; set; } = true;
        public string IncludeFolderName { get; set; } = "OpenRails";
        public bool CheckBraces { get; set; }

        public string ConsistsPath => Path.Combine(RootPath, "TRAINS", "CONSISTS");
        public string TrainsetPath => Path.Combine(RootPath, "TRAINS", "TRAINSET");
        public string EotPath => Path.Combine(RootPath, "TRAINS", "ORTS_EOT");
    }
}
