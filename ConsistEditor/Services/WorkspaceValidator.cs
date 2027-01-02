using System.Collections.Generic;
using System.IO;
using System.Linq;
using ORE.ConsistEditor.Models;

namespace ORE.ConsistEditor.Services
{
    public sealed class WorkspaceValidator
    {
        public WorkspaceValidationResult ValidateRoot(string rootPath)
        {
            var diagnostics = new List<Diagnostic>();
            if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
            {
                diagnostics.Add(new Diagnostic(
                    DiagnosticSeverity.Error,
                    "ROOT_MISSING",
                    $"Content root directory does not exist: {rootPath}",
                    rootPath));
                return new WorkspaceValidationResult(false, 0, 0, false, diagnostics);
            }

            string consistsDir = Path.Combine(rootPath, "TRAINS", "CONSISTS");
            string trainsetDir = Path.Combine(rootPath, "TRAINS", "TRAINSET");
            string eotDir = Path.Combine(rootPath, "TRAINS", "ORTS_EOT");

            bool hasConsists = Directory.Exists(consistsDir);
            bool hasTrainset = Directory.Exists(trainsetDir);
            bool hasEot = Directory.Exists(eotDir);

            if (!hasConsists)
                diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, "CONSISTS_MISSING", "Missing TRAINS/CONSISTS folder.", consistsDir));
            if (!hasTrainset)
                diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, "TRAINSET_MISSING", "Missing TRAINS/TRAINSET folder.", trainsetDir));
            if (!hasEot)
                diagnostics.Add(new Diagnostic(DiagnosticSeverity.Warning, "EOT_MISSING", "TRAINS/ORTS_EOT folder not found; EOT library will be empty.", eotDir));

            int conCount = hasConsists ? Directory.EnumerateFiles(consistsDir, "*.con", SearchOption.TopDirectoryOnly).Count() : 0;
            int trainsetCount = hasTrainset ? Directory.EnumerateDirectories(trainsetDir).Count() : 0;

            return new WorkspaceValidationResult(hasConsists && hasTrainset, conCount, trainsetCount, hasEot, diagnostics);
        }
    }
}
