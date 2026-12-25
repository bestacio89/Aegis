namespace Aegis.Architecture.Analysis.Semantics;

internal sealed record PythonWorkerAnalysisResult
{
    public required string EngineId { get; init; }
    public required string EngineVersion { get; init; }
    public required IReadOnlyList<PythonWorkerFileResult> Files { get; init; }
    public required int AnalyzedFileCount { get; init; }
    public required int IncompleteFileCount { get; init; }
    public required bool FactLimitExceeded { get; init; }
}
