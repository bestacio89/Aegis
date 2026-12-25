namespace Aegis.Architecture.Analysis.Semantics;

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
    public bool IsConditional { get; init; }
    public int? Line { get; init; }
    public int? Column { get; init; }
}
