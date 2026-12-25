using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Analysis.Semantics;

/// <summary>Executes compiler-backed TypeScript/JavaScript analysis outside the host process.</summary>
public interface ITypeScriptWorkerClient
{
    bool IsConfigured { get; }

    ValueTask<SemanticAnalysisRun> AnalyzeAsync(
        SemanticAnalysisRequest request,
        CancellationToken cancellationToken = default);
}
