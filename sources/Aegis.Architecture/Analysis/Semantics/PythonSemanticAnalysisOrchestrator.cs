using System.Text.Json;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Microsoft.Extensions.Logging;

namespace Aegis.Architecture.Analysis.Semantics;

/// <summary>
/// Discovers Python source ownership and submits one combined source request per
/// module. The adapter then applies distinct production and test resolution indexes.
/// </summary>
public sealed class PythonSemanticAnalysisOrchestrator : ISemanticAnalysisProjectAnalyzer
{
    private const string ScopeOption = "python.moduleScopes";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly SemanticAnalysisCoordinator _coordinator;
    private readonly PythonModuleDiscovery _discovery;
    private readonly ILogger<PythonSemanticAnalysisOrchestrator> _logger;

    public PythonSemanticAnalysisOrchestrator(
        SemanticAnalysisCoordinator coordinator,
        PythonModuleDiscovery discovery,
        ILogger<PythonSemanticAnalysisOrchestrator> logger)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        ArgumentNullException.ThrowIfNull(discovery);
        ArgumentNullException.ThrowIfNull(logger);
        _coordinator = coordinator;
        _discovery = discovery;
        _logger = logger;
    }

    public string Language => "Python";

    public int ExecutionOrder => 250;

    public Task AnalyzeAsync(
        ProjectArchitectureContext context,
        CancellationToken cancellationToken = default) =>
        AnalyzeCoreAsync(context, null, cancellationToken);

    private async Task AnalyzeCoreAsync(
        ProjectArchitectureContext context,
        SemanticAnalysisExecutionContext? executionContext,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var scopes = _discovery.Discover(context, cancellationToken);
        var analyzedDependencyModules = new HashSet<string>(PathComparer);
        foreach (var scope in scopes)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var modulePath = Path.GetFullPath(scope.ModulePath);
            if (analyzedDependencyModules.Add(modulePath))
            {
                var module = context.Modules.FirstOrDefault(candidate =>
                    PathComparer.Equals(Path.GetFullPath(candidate.Path), modulePath))
                    ?? new ProjectModuleContext
                    {
                        Name = scope.ModuleName,
                        Path = modulePath,
                        Languages = [Language]
                    };
                PythonDependencyManifestAnalyzer.Analyze(context, module);
            }
            var sourceFiles = scope.ProductionFiles
                .Concat(scope.TestFiles)
                .Distinct(PathComparer)
                .OrderBy(path => path, PathComparer)
                .ToArray();

            if (sourceFiles.Length == 0)
            {
                context.DiscoveryDiagnostics.Add(new AnalysisDiagnostic
                {
                    Code = "PythonSemanticSourceFilesNotFound",
                    Component = nameof(PythonSemanticAnalysisOrchestrator),
                    Source = "discovery",
                    Language = Language,
                    Message = "The discovered Python module has no source files with known production or test ownership. Unclassified files were retained as discovery evidence and not promoted.",
                    Target = scope.ModulePath,
                    AffectsCoverage = true
                });
                continue;
            }

            var sourceSets = new List<string>(2);
            if (scope.ProductionFiles.Count > 0)
                sourceSets.Add("production");
            if (scope.TestFiles.Count > 0)
                sourceSets.Add("test");

            var request = new SemanticAnalysisRequest
            {
                Language = Language,
                ProjectPath = Path.GetFullPath(scope.ModulePath),
                WorkspaceRoot = Path.GetFullPath(context.RootPath),
                ModuleName = scope.ModuleName,
                SourceFiles = sourceFiles,
                SourceRoots = scope.SourceRoots.Select(root => root.Path).ToArray(),
                TestSourceRoots = scope.SourceRoots
                    .Where(root => root.Ownership == "Test")
                    .Select(root => root.Path)
                    .ToArray(),
                GeneratedSourceRoots = scope.SourceRoots
                    .Where(root => root.Ownership == "Generated")
                    .Select(root => root.Path)
                    .ToArray(),
                SourceSetNames = sourceSets,
                IncludeTestCode = scope.TestFiles.Count > 0,
                IncludeGeneratedCode = false,
                ProviderOptions = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    [ScopeOption] = JsonSerializer.Serialize(new[] { scope }, JsonOptions)
                }
            };

            var run = executionContext is null
                ? await _coordinator.AnalyzeAsync(request, cancellationToken).ConfigureAwait(false)
                : await _coordinator.AnalyzeAsync(request, executionContext, cancellationToken).ConfigureAwait(false);
            context.SemanticAnalysisRuns.Add(run);
            _logger.LogInformation(
                "Python semantic analysis for module {ModuleName} completed with status {Status}: {SymbolCount} symbols, {RelationshipCount} relationships, {DiagnosticCount} diagnostics.",
                scope.ModuleName,
                run.Status,
                run.Symbols.Count,
                run.Relationships.Count,
                run.Diagnostics.Count);
        }
    }

    public Task AnalyzeAsync(
        ProjectArchitectureContext context,
        SemanticAnalysisExecutionContext executionContext,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(executionContext);
        return AnalyzeCoreAsync(context, executionContext, cancellationToken);
    }

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
}
