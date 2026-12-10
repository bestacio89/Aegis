namespace Aegis.Architecture.Analysis.Semantics;

internal sealed record PythonWorkerImport
{
    public required string Kind { get; init; }
    public string? Module { get; init; }
    public string? Name { get; init; }
    public string? Alias { get; init; }
    public int Level { get; init; }
    public string Scope { get; init; } = string.Empty;
    public bool ModuleLevel { get; init; }
    public bool IsConditional { get; init; }
    public int? Line { get; init; }
    public int? Column { get; init; }
}
