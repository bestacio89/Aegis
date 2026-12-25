namespace Aegis.Architecture.Analysis.Semantics;

internal interface IPythonWorkerClient
{
    bool IsConfigured { get; }

    ValueTask<PythonWorkerAnalysisResult> AnalyzeAsync(
        IReadOnlyList<string> sourceFiles,
        string projectPath,
        CancellationToken cancellationToken = default);
}
