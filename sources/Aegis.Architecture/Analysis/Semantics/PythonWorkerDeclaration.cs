namespace Aegis.Architecture.Analysis.Semantics;

internal sealed record PythonWorkerDeclaration
{
    public required string Kind { get; init; }
    public required string Name { get; init; }
    public required string QualifiedName { get; init; }
    public string Scope { get; init; } = string.Empty;
    public bool ModuleLevel { get; init; }
    public int? Line { get; init; }
    public int? Column { get; init; }
}
