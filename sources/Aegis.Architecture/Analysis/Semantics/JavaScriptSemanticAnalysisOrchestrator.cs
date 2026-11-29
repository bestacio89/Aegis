using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Analysis.Semantics;

/// <summary>Registers JavaScript as a first-class pipeline language while sharing the TypeScript compiler engine.</summary>
public sealed class JavaScriptSemanticAnalysisOrchestrator : ISemanticAnalysisProjectAnalyzer
{
    private readonly TypeScriptSemanticAnalysisOrchestrator _orchestrator;

    public string Language => "JavaScript";
    public int ExecutionOrder => 301;

    public JavaScriptSemanticAnalysisOrchestrator(TypeScriptSemanticAnalysisOrchestrator orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        _orchestrator = orchestrator;
    }

    public Task AnalyzeAsync(ProjectArchitectureContext context, CancellationToken cancellationToken = default) =>
        _orchestrator.AnalyzeJavaScriptAsync(context, cancellationToken);

    public Task AnalyzeAsync(ProjectArchitectureContext context, SemanticAnalysisExecutionContext executionContext,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(executionContext);
        return _orchestrator.AnalyzeJavaScriptAsync(context, cancellationToken);
    }
}
