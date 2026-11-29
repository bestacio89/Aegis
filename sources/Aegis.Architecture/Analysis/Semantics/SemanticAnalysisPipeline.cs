using Aegis.Architecture.Analysis.Classification;
using Aegis.Architecture.Analysis.Detectors;
using Aegis.Architecture.Analysis.Projection;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Microsoft.Extensions.Logging;

namespace Aegis.Architecture.Analysis.Semantics;

/// <summary>
/// Executes the registered language-specific semantic project analyzers in a
/// deterministic order while keeping failures isolated to their language provider.
/// </summary>
public sealed class SemanticAnalysisPipeline
{
    private readonly IReadOnlyList<ISemanticAnalysisProjectAnalyzer> _analyzers;
    private readonly ILogger<SemanticAnalysisPipeline> _logger;

    public SemanticAnalysisPipeline(
        IEnumerable<ISemanticAnalysisProjectAnalyzer> analyzers,
        ILogger<SemanticAnalysisPipeline> logger)
    {
        ArgumentNullException.ThrowIfNull(analyzers);
        ArgumentNullException.ThrowIfNull(logger);

        _analyzers = analyzers
            .OrderBy(analyzer => analyzer.ExecutionOrder)
            .ThenBy(analyzer => analyzer.Language, StringComparer.OrdinalIgnoreCase)
            .ThenBy(analyzer => analyzer.GetType().FullName, StringComparer.Ordinal)
            .ToArray();
        _logger = logger;

        _logger.LogInformation(
            "Registered semantic project analyzers: {Languages}.",
            RegisteredLanguages.Count == 0 ? "None" : string.Join(", ", RegisteredLanguages));
    }

    public IReadOnlyCollection<string> RegisteredLanguages =>
        _analyzers
            .Select(analyzer => analyzer.Language)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(language => language, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public async Task AnalyzeAsync(
        ProjectArchitectureContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        await using var executionContext = new SemanticAnalysisExecutionContext(_logger);

        foreach (var analyzer in _analyzers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var startedAtUtc = DateTimeOffset.UtcNow;

            try
            {
                await analyzer.AnalyzeAsync(context, executionContext, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                var completedAtUtc = DateTimeOffset.UtcNow;
                _logger.LogError(
                    exception,
                    "Semantic project analysis failed for {Language} at {ProjectPath}.",
                    analyzer.Language,
                    context.RootPath);

                context.SemanticAnalysisRuns.Add(new SemanticAnalysisRun
                {
                    RunId = Guid.NewGuid().ToString("N"),
                    Language = analyzer.Language,
                    EngineId = analyzer.GetType().Name,
                    ProjectPath = context.RootPath,
                    Status = SemanticAnalysisStatus.Failed,
                    StartedAtUtc = startedAtUtc,
                    CompletedAtUtc = completedAtUtc,
                    Diagnostics =
                    [
                        new AnalysisDiagnostic
                        {
                            Code = "SemanticProjectAnalysisFailed",
                            Component = analyzer.Language,
                            Message = $"Semantic analysis failed for {analyzer.Language}: {exception.Message}",
                            Target = context.RootPath,
                            AffectsCoverage = true
                        }
                    ]
                });
            }
        }

        RecordMissingLanguageAnalyzers(context);
        MergeServerEndpointEvidence(context);
        ModuleRoleDetector.Analyze(context.Modules);

        var architectureMap = await ArchitectureMapConfigurationLoader.LoadAsync(
            context.RootPath,
            cancellationToken).ConfigureAwait(false);

        ProjectArchitectureComponents(context, architectureMap.Configuration);
        context.IntegrationEvidenceCatalog = new IntegrationEvidenceCatalog(
            context.MessageIntegrationEvidenceRegistry,
            context.RpcIntegrationEvidenceRegistry,
            context.DataAccessEvidenceRegistry);
        MatchApiClientRequestsToServerEndpoints(context);
        context.ArchitectureClassificationDiagnostics.InsertRange(0, architectureMap.Diagnostics);
    }


    private static void MatchApiClientRequestsToServerEndpoints(ProjectArchitectureContext context)
    {
        var clientRequests = context.ApiClientRequestDiscoveryRegistry
            ?? new ApiClientRequestDiscoveryRegistry(Array.Empty<ApiClientRequestEvidence>());
        var serverEndpoints = context.ServerApiEndpointDiscoveryRegistry
            ?? new ServerApiEndpointDiscoveryRegistry(Array.Empty<ApiEndpointEvidence>());
        context.ApiClientRequestEndpointMatchRegistry =
            new Aegis.Architecture.Analysis.Api.ApiClientRequestEndpointMatcher()
                .Match(clientRequests, serverEndpoints);
    }

    private static void MergeServerEndpointEvidence(ProjectArchitectureContext context)
    {
        var evidence = (context.ServerApiEndpointDiscoveryRegistry?.Evidence
                ?? Array.Empty<ApiEndpointEvidence>())
            .Concat(context.SemanticAnalysisRuns.SelectMany(run => run.ServerApiEndpoints))
            .ToArray();
        var reconciled = evidence
            .GroupBy(item => (
                File: Path.GetFullPath(item.SourceFile),
                item.StartLine,
                item.StartColumn,
                item.HandlerIdentity,
                Route: item.RouteTemplate ?? string.Empty,
                Methods: string.Join(",", item.HttpMethods.OrderBy(method => method, StringComparer.Ordinal))),
                new ApiEndpointOccurrenceComparer())
            .Select(group => group
                .OrderByDescending(item => item.ProviderId.StartsWith("typescript-semantic-", StringComparison.Ordinal))
                .First())
            .ToArray();
        context.ServerApiEndpointDiscoveryRegistry = new ServerApiEndpointDiscoveryRegistry(reconciled);
    }


    private sealed class ApiEndpointOccurrenceComparer :
        IEqualityComparer<(string File, int StartLine, int StartColumn, string HandlerIdentity, string Route, string Methods)>
    {
        public bool Equals(
            (string File, int StartLine, int StartColumn, string HandlerIdentity, string Route, string Methods) left,
            (string File, int StartLine, int StartColumn, string HandlerIdentity, string Route, string Methods) right) =>
            PathComparer.Equals(left.File, right.File)
            && left.StartLine == right.StartLine
            && left.StartColumn == right.StartColumn
            && string.Equals(left.HandlerIdentity, right.HandlerIdentity, StringComparison.Ordinal)
            && string.Equals(left.Route, right.Route, StringComparison.Ordinal)
            && string.Equals(left.Methods, right.Methods, StringComparison.Ordinal);

        public int GetHashCode((string File, int StartLine, int StartColumn, string HandlerIdentity, string Route, string Methods) value) =>
            HashCode.Combine(
                PathComparer.GetHashCode(value.File),
                value.StartLine,
                value.StartColumn,
                StringComparer.Ordinal.GetHashCode(value.HandlerIdentity),
                StringComparer.Ordinal.GetHashCode(value.Route),
                StringComparer.Ordinal.GetHashCode(value.Methods));
    }

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private void RecordMissingLanguageAnalyzers(ProjectArchitectureContext context)
    {
        var registeredLanguages = _analyzers
            .Select(analyzer => analyzer.Language)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var discoveredLanguages = context.ProductionModules
            .SelectMany(module => module.Languages)
            .Append(context.Language)
            .Where(language => !string.IsNullOrWhiteSpace(language)
                && !language.Equals("Unknown", StringComparison.OrdinalIgnoreCase)
                && !language.Equals("Multi-Language", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (var language in discoveredLanguages)
        {
            if (registeredLanguages.Contains(language)
                || context.SemanticAnalysisRuns.Any(run =>
                    run.Language.Equals(language, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var now = DateTimeOffset.UtcNow;
            context.SemanticAnalysisRuns.Add(new SemanticAnalysisRun
            {
                RunId = Guid.NewGuid().ToString("N"),
                Language = language,
                EngineId = nameof(SemanticAnalysisPipeline),
                ProjectPath = context.RootPath,
                Status = SemanticAnalysisStatus.Unsupported,
                StartedAtUtc = now,
                CompletedAtUtc = now,
                Diagnostics =
                [
                    new AnalysisDiagnostic
                    {
                        Code = "SemanticProjectAnalyzerNotRegistered",
                        Component = nameof(SemanticAnalysisPipeline),
                        Message = $"No semantic project analyzer is registered for discovered language '{language}'.",
                        Target = context.RootPath,
                        AffectsCoverage = true
                    }
                ]
            });

            _logger.LogWarning(
                "No semantic project analyzer is registered for discovered language {Language} in {ProjectPath}.",
                language,
                context.RootPath);
        }
    }

    /// <summary>
    /// Projects all available language-provider semantic runs into the shared
    /// language-native architecture component graph.
    /// </summary>
    public static void ProjectArchitectureComponents(
        ProjectArchitectureContext context,
        ArchitectureMapConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        SemanticArchitectureComponentDetector.Analyze(context);
        ArchitecturalComponentClassifier.Classify(context, configuration);
        ArchitecturalComponentDependencyProjector.Project(context);
        ArchitectureDependencyCycleAnalyzer.Analyze(context);
        context.ArchitectureGraphProjection = UnifiedArchitectureGraphProjector.Project(context);
    }
}
