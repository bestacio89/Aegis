namespace Aegis.Architecture.Analysis.Semantics;

/// <summary>
/// Immutable snapshot of Python source ownership for one discovered project module.
/// Generated source is retained separately and never silently folded into production.
/// </summary>
public sealed record PythonModuleScope
{
    public required string ModuleName { get; init; }

    public required string ModulePath { get; init; }

    public required IReadOnlyList<string> SourceFiles { get; init; }

    public required IReadOnlyList<string> ProductionFiles { get; init; }

    public required IReadOnlyList<string> TestFiles { get; init; }

    public required IReadOnlyList<string> GeneratedFiles { get; init; }

    public required bool IsComplete { get; init; }
}
