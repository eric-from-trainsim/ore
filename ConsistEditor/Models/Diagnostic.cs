namespace ORE.ConsistEditor.Models
{
    public sealed class Diagnostic
    {
        public DiagnosticSeverity Severity { get; }
        public string Code { get; }
        public string Message { get; }
        public string FilePath { get; }
        public string Context { get; }

        public Diagnostic(DiagnosticSeverity severity, string code, string message, string filePath = null, string context = null)
        {
            Severity = severity;
            Code = code ?? string.Empty;
            Message = message ?? string.Empty;
            FilePath = filePath;
            Context = context;
        }

        public override string ToString() => $"[{Severity}] {Code}: {Message}";
    }
}
