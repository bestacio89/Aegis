namespace Aegis.Architecture.Analysis.Semantics;

/// <summary>
/// Literal module-level __all__ evidence. Null Names means no statically
/// established literal export list; IsComplete distinguishes absence from
/// dynamic or otherwise incomplete assignments.
/// </summary>
internal sealed record PythonModuleExportFact
{
    public required string SourceFilePath { get; init; }
    public IReadOnlyList<string>? Names { get; init; }
    public bool IsComplete { get; init; }
}
