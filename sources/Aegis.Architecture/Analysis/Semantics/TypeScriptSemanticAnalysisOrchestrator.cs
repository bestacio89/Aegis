using System.Security;
using System.Text.RegularExpressions;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Microsoft.Extensions.Logging;

namespace Aegis.Architecture.Analysis.Semantics;

/// <summary>
/// Constructs isolated TypeScript/JavaScript semantic requests from discovered
/// npm module ownership and statically discovered compiler configuration files.
/// </summary>
public sealed class TypeScriptSemanticAnalysisOrchestrator : ISemanticAnalysisProjectAnalyzer
{
    private static readonly HashSet<string> SourceExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".ts", ".tsx", ".mts", ".cts", ".js", ".jsx", ".mjs", ".cjs"
    };

    private static readonly HashSet<string> ExcludedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".hg", ".svn", "node_modules", "dist", "build", "coverage",
        ".next", ".nuxt", ".angular", ".turbo", ".cache", "out", "generated"
    };

    private readonly SemanticAnalysisCoordinator _coordinator;
    private readonly ILogger<TypeScriptSemanticAnalysisOrchestrator> _logger;

    public string Language => "TypeScript";

    public int ExecutionOrder => 300;

    public TypeScriptSemanticAnalysisOrchestrator(
        IEnumerable<ISemanticAnalysisAdapter> adapters,
        ILogger<TypeScriptSemanticAnalysisOrchestrator> logger,
        SemanticAnalysisCoordinator? coordinator = null)
    {
        ArgumentNullException.ThrowIfNull(adapters);
        ArgumentNullException.ThrowIfNull(logger);
        _coordinator = coordinator ?? new SemanticAnalysisCoordinator(adapters);
        _logger = logger;
    }

    public Task AnalyzeAsync(ProjectArchitectureContext context, CancellationToken cancellationToken = default) =>
        AnalyzeCoreAsync(context, Language, cancellationToken);

    public Task AnalyzeJavaScriptAsync(ProjectArchitectureContext context, CancellationToken cancellationToken = default) =>
        AnalyzeCoreAsync(context, "JavaScript", cancellationToken);

    public Task AnalyzeAsync(
        ProjectArchitectureContext context,
        SemanticAnalysisExecutionContext executionContext,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(executionContext);
        return AnalyzeCoreAsync(context, Language, cancellationToken);
    }

    private async Task AnalyzeCoreAsync(ProjectArchitectureContext context, string language, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var modules = context.Modules
            .Where(module => module.Languages.Any(moduleLanguage =>
                moduleLanguage.Equals(language, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(module => module.Path, PathComparer)
            .ToArray();

        if (modules.Length == 0)
        {
            var rootPath = Path.GetFullPath(context.RootPath);
            var nestedModulePaths = context.Modules
                .Select(module => Path.GetFullPath(module.Path))
                .Where(modulePath => IsDescendant(modulePath, rootPath))
                .ToArray();
            var rootDiscovery = EnumerateModuleFiles(
                rootPath,
                nestedModulePaths,
                cancellationToken);
            context.DiscoveryDiagnostics.AddRange(rootDiscovery.Diagnostics);

            var expectedExtensions = language.Equals("TypeScript", StringComparison.OrdinalIgnoreCase)
                ? new HashSet<string>([".ts", ".tsx", ".mts", ".cts"], StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>([".js", ".jsx", ".mjs", ".cjs"], StringComparer.OrdinalIgnoreCase);
            if (rootDiscovery.Files.Any(file => expectedExtensions.Contains(Path.GetExtension(file))))
            {
                var rootModule = context.Modules.FirstOrDefault(module =>
                    PathComparer.Equals(Path.GetFullPath(module.Path), rootPath));
                if (rootModule is not null)
                {
                    if (!rootModule.Languages.Contains(language, StringComparer.OrdinalIgnoreCase))
                        rootModule.Languages.Add(language);
                    modules = [rootModule];
                }
                else
                {
                    var inferredRootModule = new ProjectModuleContext
                    {
                        Name = context.ProjectName,
                        Path = rootPath,
                        Languages = [language]
                    };
                    context.Modules.Add(inferredRootModule);
                    modules = [inferredRootModule];
                }
            }
            else if (rootDiscovery.Diagnostics.Count > 0
                || context.Language.Equals(language, StringComparison.OrdinalIgnoreCase))
            {
                AddUnavailableRun(
                    context,
                    rootPath,
                    language,
                    "TypeScriptRootSourceScopeUnavailable",
                    "The project language was detected, but no complete module-owned source scope could be established.");
            }
        }

        foreach (var module in modules)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var modulePath = Path.GetFullPath(module.Path);
            var nestedModulePaths = context.Modules
                .Where(candidate => !PathComparer.Equals(Path.GetFullPath(candidate.Path), modulePath)
                    && IsDescendant(Path.GetFullPath(candidate.Path), modulePath))
                .Select(candidate => Path.GetFullPath(candidate.Path))
                .ToArray();

            var discovery = EnumerateModuleFiles(modulePath, nestedModulePaths, cancellationToken);
            if (discovery.Diagnostics.Count > 0)
                context.DiscoveryDiagnostics.AddRange(discovery.Diagnostics);

            var sourceFiles = discovery.Files
                .Where(file => SourceExtensions.Contains(Path.GetExtension(file)))
                .ToArray();
            if (sourceFiles.Length == 0)
            {
                if (discovery.Diagnostics.Count > 0)
                    AddUnavailableRun(context, modulePath, language, "TypeScriptSourceCoverageIncomplete",
                        "The module source tree could not be completely enumerated; no semantic result was inferred.");
                continue;
            }

            var configFiles = discovery.Files
                .Where(file =>
                {
                    var name = Path.GetFileName(file);
                    return name.Equals("tsconfig.json", StringComparison.OrdinalIgnoreCase)
                        || name.Equals("jsconfig.json", StringComparison.OrdinalIgnoreCase);
                })
                .OrderBy(file => file, PathComparer)
                .ToArray();

            var matchingConfigurations = configFiles.Where(file =>
                language.Equals("TypeScript", StringComparison.OrdinalIgnoreCase)
                    ? Path.GetFileName(file).Equals("tsconfig.json", StringComparison.OrdinalIgnoreCase)
                    : (Path.GetFileName(file).Equals("jsconfig.json", StringComparison.OrdinalIgnoreCase)
                        || Path.GetFileName(file).Equals("tsconfig.json", StringComparison.OrdinalIgnoreCase)))
                .ToArray();
            if (language.Equals("JavaScript", StringComparison.OrdinalIgnoreCase)
                && matchingConfigurations.Any(file =>
                    Path.GetFileName(file).Equals("jsconfig.json", StringComparison.OrdinalIgnoreCase)))
            {
                matchingConfigurations = matchingConfigurations.Where(file =>
                    Path.GetFileName(file).Equals("jsconfig.json", StringComparison.OrdinalIgnoreCase)).ToArray();
            }
            var configurations = matchingConfigurations.Length == 0
                ? new string?[] { null }
                : matchingConfigurations.Select(file => (string?)file).ToArray();

            foreach (var configuration in configurations)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var scopedFiles = sourceFiles
                    .Where(file => language.Equals("TypeScript", StringComparison.OrdinalIgnoreCase)
                        ? Path.GetExtension(file).ToLowerInvariant() is ".ts" or ".tsx" or ".mts" or ".cts"
                        : Path.GetExtension(file).ToLowerInvariant() is ".js" or ".jsx" or ".mjs" or ".cjs")
                    .ToArray();

                if (scopedFiles.Length == 0)
                    continue;

                var sourceScopes = new List<(string Name, bool IncludeTestCode)>();
                if (scopedFiles.Any(file => !IsTestSourceFile(file)))
                    sourceScopes.Add(("production", false));
                if (scopedFiles.Any(IsTestSourceFile))
                    sourceScopes.Add(("test", true));

                foreach (var sourceScope in sourceScopes)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var request = new SemanticAnalysisRequest
                    {
                        Language = language,
                        ProjectPath = modulePath,
                        WorkspaceRoot = Path.GetFullPath(context.RootPath),
                        ModuleName = module.Name,
                        BuildSystem = module.BuildSystem.ToString(),
                        SourceFiles = scopedFiles,
                        SourceRoots = [modulePath],
                        InputDiagnostics = discovery.Diagnostics,
                        TargetName = configuration is null
                            ? "inferred"
                            : Path.GetRelativePath(modulePath, configuration).Replace(Path.DirectorySeparatorChar, '/'),
                        SourceSetNames = [sourceScope.Name],
                        RequestedCapabilities = [],
                        ProviderOptions = new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            ["typescript.configPath"] = configuration ?? string.Empty,
                            ["typescript.configurationMode"] = configuration is null ? "inferred" : "declared",
                            ["typescript.sourceScope"] = sourceScope.Name
                        },
                        IncludeGeneratedCode = false,
                        IncludeTestCode = sourceScope.IncludeTestCode
                    };

                    var run = await _coordinator.AnalyzeAsync(request, cancellationToken).ConfigureAwait(false);
                    if (configuration is null)
                        run = MarkInferredConfiguration(run, request);
                    context.SemanticAnalysisRuns.Add(run);

                    if (run.MessageIntegrations.Count > 0)
                    {
                        var existing = context.MessageIntegrationEvidenceRegistry?.Evidence
                            ?? Array.Empty<MessageIntegrationEvidence>();
                        context.MessageIntegrationEvidenceRegistry =
                            new IntegrationEvidenceRegistry<MessageIntegrationEvidence>(
                                existing.Concat(run.MessageIntegrations));
                    }

                    ReconcileApiEvidence(context, run, modulePath);
                    _logger.LogInformation(
                        "{Language} semantic analysis for {ModulePath} ({Target}/{SourceScope}) completed with {Status}: {Symbols} symbols, {Relationships} relationships, {Diagnostics} diagnostics.",
                        language, modulePath, request.TargetName, sourceScope.Name, run.Status,
                        run.Symbols.Count, run.Relationships.Count, run.Diagnostics.Count);
                }
            }
        }
    }

    private static readonly Regex TestSourcePattern = new(
        @"(^|[/\\])(test|tests|__tests__)([/\\]|$)|\.(spec|test)\.[cm]?[jt]sx?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static bool IsTestSourceFile(string filePath) =>
        TestSourcePattern.IsMatch(filePath);

    private static SemanticAnalysisRun MarkInferredConfiguration(
        SemanticAnalysisRun run,
        SemanticAnalysisRequest request)
    {
        if (run.Status is not (SemanticAnalysisStatus.Completed or SemanticAnalysisStatus.PartiallyCompleted))
            return run;

        return new SemanticAnalysisRun
        {
            RunId = run.RunId,
            Language = run.Language,
            EngineId = run.EngineId,
            EngineVersion = run.EngineVersion,
            ProjectPath = run.ProjectPath,
            TargetName = run.TargetName,
            SourceSetNames = run.SourceSetNames,
            Status = SemanticAnalysisStatus.PartiallyCompleted,
            StartedAtUtc = run.StartedAtUtc,
            CompletedAtUtc = run.CompletedAtUtc,
            AnalyzedFileCount = run.AnalyzedFileCount,
            SkippedFileCount = run.SkippedFileCount,
            Capabilities = run.Capabilities,
            Symbols = run.Symbols,
            Relationships = run.Relationships,
            ServerApiEndpoints = run.ServerApiEndpoints,
            ApiClientRequests = run.ApiClientRequests,
            MessageIntegrations = run.MessageIntegrations,
            Diagnostics = run.Diagnostics.Concat(
            [
                new AnalysisDiagnostic
                {
                    Code = "TypeScriptConfigurationInferred",
                    Component = nameof(TypeScriptSemanticAnalysisOrchestrator),
                    Message = "No tsconfig.json or jsconfig.json was declared for this scope; compiler options and module resolution use the host's conservative inferred defaults.",
                    Target = request.ProjectPath,
                    AffectsCoverage = true
                }
            ]).ToList()
        };
    }

    private static void ReconcileApiEvidence(
        ProjectArchitectureContext context,
        SemanticAnalysisRun run,
        string modulePath)
    {
        if (run.ApiClientRequests.Count > 0)
        {
            var existing = context.ApiClientRequestDiscoveryRegistry?.Evidence
                ?? Array.Empty<ApiClientRequestEvidence>();
            var semanticOccurrences = run.ApiClientRequests
                .Select(item => (Path.GetFullPath(item.SourceFile), item.StartLine, item.StartColumn))
                .ToHashSet();
            var retained = existing.Where(item =>
                !PathComparer.Equals(Path.GetFullPath(item.ModulePath), modulePath)
                || !semanticOccurrences.Contains((Path.GetFullPath(item.SourceFile), item.StartLine, item.StartColumn)));
            context.ApiClientRequestDiscoveryRegistry =
                new ApiClientRequestDiscoveryRegistry(retained.Concat(run.ApiClientRequests));
        }
    }

    private static (List<string> Files, List<AnalysisDiagnostic> Diagnostics) EnumerateModuleFiles(
        string modulePath,
        IReadOnlyCollection<string> nestedModules,
        CancellationToken cancellationToken)
    {
        var files = new List<string>();
        var diagnostics = new List<AnalysisDiagnostic>();
        var pending = new Stack<string>();
        pending.Push(modulePath);

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var directory = pending.Pop();
            if (nestedModules.Any(path => PathComparer.Equals(path, directory)))
                continue;

            try
            {
                foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly))
                {
                    var extension = Path.GetExtension(file);
                    var name = Path.GetFileName(file);
                    if (SourceExtensions.Contains(extension)
                        || name.Equals("tsconfig.json", StringComparison.OrdinalIgnoreCase)
                        || name.Equals("jsconfig.json", StringComparison.OrdinalIgnoreCase))
                        files.Add(Path.GetFullPath(file));

                    if (files.Count > 50_000)
                    {
                        diagnostics.Add(CreateDiagnostic("TypeScriptSourceLimitExceeded",
                            "The module exceeds the 50,000-file semantic discovery limit; remaining files were not analysed.",
                            directory));
                        return (files, diagnostics);
                    }
                }

                foreach (var child in Directory.EnumerateDirectories(directory, "*", SearchOption.TopDirectoryOnly))
                {
                    if (ExcludedDirectories.Contains(Path.GetFileName(child))
                        || nestedModules.Any(path => PathComparer.Equals(path, Path.GetFullPath(child))))
                        continue;

                    if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0)
                        pending.Push(child);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SecurityException)
            {
                diagnostics.Add(CreateDiagnostic("TypeScriptSourceDiscoveryFailed",
                    "A module directory could not be enumerated; its contents were not treated as clean.",
                    directory, exception.GetType().Name));
            }
        }

        files.Sort(PathComparer);
        return (files, diagnostics);
    }

    private static void AddUnavailableRun(
        ProjectArchitectureContext context,
        string modulePath,
        string language,
        string code,
        string message)
    {
        var now = DateTimeOffset.UtcNow;
        context.SemanticAnalysisRuns.Add(new SemanticAnalysisRun
        {
            RunId = Guid.NewGuid().ToString("N"),
            Language = language,
            EngineId = "typescript-compiler-api",
            ProjectPath = modulePath,
            Status = SemanticAnalysisStatus.PartiallyCompleted,
            StartedAtUtc = now,
            CompletedAtUtc = now,
            Diagnostics =
            [
                new AnalysisDiagnostic
                {
                    Code = code,
                    Component = nameof(TypeScriptSemanticAnalysisOrchestrator),
                    Message = message,
                    Target = modulePath,
                    AffectsCoverage = true
                }
            ]
        });
    }

    private static AnalysisDiagnostic CreateDiagnostic(
        string code,
        string message,
        string target,
        string? exceptionType = null) =>
        new()
        {
            Code = code,
            Component = nameof(TypeScriptSemanticAnalysisOrchestrator),
            Message = message,
            Target = target,
            ExceptionType = exceptionType,
            AffectsCoverage = true
        };

    private static bool IsDescendant(string candidate, string parent)
    {
        var relative = Path.GetRelativePath(parent, candidate);
        return !Path.IsPathRooted(relative)
            && relative != "."
            && relative != ".."
            && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
            && !relative.StartsWith($"..{Path.AltDirectorySeparatorChar}", StringComparison.Ordinal);
    }

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
}
