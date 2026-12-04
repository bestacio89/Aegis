namespace Aegis.Architecture.Analysis.Semantics;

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
