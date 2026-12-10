using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Analysis.Semantics;

/// <summary>Maps the TypeScript compiler worker into the shared semantic contract.</summary>
public sealed class TypeScriptSemanticAnalysisAdapter : ISemanticAnalysisAdapter
{
    private static readonly IReadOnlyCollection<string> Capabilities =
        Array.AsReadOnly(new[]
        {
            "symbols", "relationships", "compiler-diagnostics", "server-api-endpoints", "api-client-requests", "message-integrations", "documentation-evidence"
        });

    private readonly ITypeScriptWorkerClient _workerClient;

    public TypeScriptSemanticAnalysisAdapter(ITypeScriptWorkerClient workerClient)
    {
        ArgumentNullException.ThrowIfNull(workerClient);
        _workerClient = workerClient;
    }

    public string AdapterId => "typescript-compiler-api";

    public string Language => "TypeScript";

    public IReadOnlyCollection<string> SupportedCapabilities => Capabilities;

    public bool CanAnalyze(SemanticAnalysisRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Language.Equals(Language, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(request.ProjectPath)
            && request.SourceFiles.Count > 0
            && request.SourceFiles.All(file => Path.GetExtension(file).ToLowerInvariant() is ".ts" or ".tsx" or ".mts" or ".cts")
            && request.SourceRoots.Count > 0;
    }

    public async ValueTask<SemanticAnalysisRun> AnalyzeAsync(
        SemanticAnalysisRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!CanAnalyze(request))
            throw new ArgumentException("The request does not describe an analyzable TypeScript module.", nameof(request));

        var run = await _workerClient.AnalyzeAsync(request, cancellationToken).ConfigureAwait(false);
        return MergeInputDiagnostics(run, request);

    }

    internal static SemanticAnalysisRun MergeInputDiagnostics(
        SemanticAnalysisRun run,
        SemanticAnalysisRequest request)
    {
        if (request.InputDiagnostics.Count == 0)
            return run;

        var diagnostics = run.Diagnostics.Concat(request.InputDiagnostics).ToList();
        return new SemanticAnalysisRun
        {
            RunId = run.RunId,
            Language = run.Language,
            EngineId = run.EngineId,
            EngineVersion = run.EngineVersion,
            ProjectPath = run.ProjectPath,
            TargetName = run.TargetName,
            SourceSetNames = run.SourceSetNames,
            Status = run.Status == SemanticAnalysisStatus.Completed
                && request.InputDiagnostics.Any(diagnostic => diagnostic.AffectsCoverage)
                    ? SemanticAnalysisStatus.PartiallyCompleted
                    : run.Status,
            StartedAtUtc = run.StartedAtUtc,
            CompletedAtUtc = run.CompletedAtUtc,
            AnalyzedFileCount = run.AnalyzedFileCount,
            SkippedFileCount = run.SkippedFileCount,
            Capabilities = run.Capabilities,
            Symbols = run.Symbols,
            DocumentationEvidence = run.DocumentationEvidence,
            Relationships = run.Relationships,
            ServerApiEndpoints = run.ServerApiEndpoints,
            ApiClientRequests = run.ApiClientRequests,
            MessageIntegrations = run.MessageIntegrations,
            Diagnostics = diagnostics
        };
    }
}
