namespace Aegis.Architecture.Analysis.Semantics;

internal sealed record PythonWorkerFileResult
{
    public required string Path { get; init; }
    public required string Status { get; init; }
    public required string SourceText { get; init; }
    public int NodeCount { get; init; }
    public int ScopeCount { get; init; }
    public int TokenCount { get; init; }
    public string? SyntaxErrorType { get; init; }
    public string? SyntaxErrorMessage { get; init; }
    public int? SyntaxErrorLine { get; init; }
    public int? SyntaxErrorColumn { get; init; }
    public bool FactsComplete { get; init; } = true;
    public int OmittedFactCount { get; init; }
    public IReadOnlyList<PythonWorkerDeclaration> Declarations { get; init; } = [];
    public IReadOnlyList<PythonWorkerImport> Imports { get; init; } = [];
    public IReadOnlyList<PythonWorkerSyntaxFact> SyntaxFacts { get; init; } = [];
    public IReadOnlyList<string>? Exports { get; init; }
    public bool ExportsComplete { get; init; }
}
