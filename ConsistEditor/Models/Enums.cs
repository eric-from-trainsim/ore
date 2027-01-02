namespace ORE.ConsistEditor.Models
{
    public enum RollingStockCategory
    {
        Unknown = 0,
        Carriage = 1,
        Freight = 2,
        Tender = 3,
        ElectricEngine = 4,
        DieselEngine = 5,
        SteamEngine = 6,
        Eot = 7
    }

    public enum ConsistUnitKind
    {
        Wagon = 0,
        Engine = 1,
        Eot = 2
    }

    public enum LoadStatus
    {
        Loaded = 0,
        Missing = 1,
        Error = 2
    }

    public enum FreightAnimationSourceKind
    {
        Msts = 0,
        OrtsStatic = 1,
        OrtsLoadOr = 2
    }

    public enum DiagnosticSeverity
    {
        Info = 0,
        Warning = 1,
        Error = 2
    }

    public enum InsertPosition
    {
        Beginning = 0,
        AfterSelected = 1,
        End = 2
    }

    public enum OverwritePolicy
    {
        Prompt = 0,
        Overwrite = 1,
        Cancel = 2
    }
}
