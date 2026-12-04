namespace Aegis.Architecture.Analysis.Semantics;

internal enum PythonImportKind
{
    Import,
    From
}

/// <summary>Normalized syntax fact received from the CPython worker protocol.</summary>
internal sealed record PythonImportFact
{
    public required string SourceFilePath { get; init; }
    public required PythonImportKind Kind { get; init; }
    public string? Module { get; init; }
    public string? Name { get; init; }
    public string? Alias { get; init; }
    public int RelativeLevel { get; init; }
    public string Scope { get; init; } = string.Empty;
    public bool IsModuleLevel { get; init; } = true;
    public int? Line { get; init; }
    public int? Column { get; init; }
}

/// <summary>Normalized declaration fact received from the CPython worker protocol.</summary>
internal sealed record PythonDeclarationFact
{
    public required string SourceFilePath { get; init; }
    public required string Name { get; init; }
    public required string Kind { get; init; }
    public string Scope { get; init; } = string.Empty;
    public bool IsModuleLevel { get; init; } = true;
    public int? Line { get; init; }
    public int? Column { get; init; }
}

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
