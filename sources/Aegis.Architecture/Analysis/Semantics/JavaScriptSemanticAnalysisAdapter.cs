using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Analysis.Semantics;

/// <summary>Maps JavaScript projects through the shared TypeScript compiler engine.</summary>
public sealed class JavaScriptSemanticAnalysisAdapter : ISemanticAnalysisAdapter
{
    private static readonly IReadOnlyCollection<string> Capabilities =
        Array.AsReadOnly(new[]
        {
            "symbols", "relationships", "compiler-diagnostics", "server-api-endpoints", "api-client-requests", "message-integrations", "documentation-evidence"
        });

    private readonly ITypeScriptWorkerClient _workerClient;

    public JavaScriptSemanticAnalysisAdapter(ITypeScriptWorkerClient workerClient)
    {
        ArgumentNullException.ThrowIfNull(workerClient);
        _workerClient = workerClient;
    }

    public string AdapterId => "typescript-compiler-api-javascript";

    public string Language => "JavaScript";

    public IReadOnlyCollection<string> SupportedCapabilities => Capabilities;

    public bool CanAnalyze(SemanticAnalysisRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Language.Equals(Language, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(request.ProjectPath)
            && request.SourceFiles.Count > 0
            && request.SourceFiles.All(file => Path.GetExtension(file).ToLowerInvariant() is ".js" or ".jsx" or ".mjs" or ".cjs")
            && request.SourceRoots.Count > 0;
    }

    public ValueTask<SemanticAnalysisRun> AnalyzeAsync(
        SemanticAnalysisRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!CanAnalyze(request))
            throw new ArgumentException("The request does not describe an analyzable JavaScript module.", nameof(request));

        return AnalyzeWithDiagnosticsAsync(request, cancellationToken);
    }

    private async ValueTask<SemanticAnalysisRun> AnalyzeWithDiagnosticsAsync(
        SemanticAnalysisRequest request,
        CancellationToken cancellationToken)
    {
        var run = await _workerClient.AnalyzeAsync(request, cancellationToken).ConfigureAwait(false);
        return TypeScriptSemanticAnalysisAdapter.MergeInputDiagnostics(run, request);
    }
}
