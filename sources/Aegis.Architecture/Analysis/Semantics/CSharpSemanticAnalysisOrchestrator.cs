using System.Security;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Microsoft.Extensions.Logging;

namespace Aegis.Architecture.Analysis.Semantics;

/// <summary>
/// Builds conservative Roslyn requests from statically discovered C# module ownership.
/// Project files are never evaluated and no build or restore process is started.
/// </summary>
public sealed class CSharpSemanticAnalysisOrchestrator : ISemanticAnalysisProjectAnalyzer
{
    private const int MaximumSourceFiles = 50_000;

    private static readonly HashSet<string> ExcludedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".hg", ".svn", ".vs", "bin", "obj", "packages", "node_modules",
        "generated", "coverage", "testresults"
    };

    private readonly SemanticAnalysisCoordinator _coordinator;
    private readonly ILogger<CSharpSemanticAnalysisOrchestrator> _logger;

    public string Language => "C#";

    public int ExecutionOrder => 400;

    public CSharpSemanticAnalysisOrchestrator(
        IEnumerable<ISemanticAnalysisAdapter> adapters,
        ILogger<CSharpSemanticAnalysisOrchestrator> logger,
        SemanticAnalysisCoordinator? coordinator = null)
    {
        ArgumentNullException.ThrowIfNull(adapters);
        ArgumentNullException.ThrowIfNull(logger);

        _coordinator = coordinator ?? new SemanticAnalysisCoordinator(adapters);
        _logger = logger;
    }

    public Task AnalyzeAsync(
        ProjectArchitectureContext context,
        CancellationToken cancellationToken = default) =>
        AnalyzeCoreAsync(context, cancellationToken);

    public Task AnalyzeAsync(
        ProjectArchitectureContext context,
        SemanticAnalysisExecutionContext executionContext,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(executionContext);
        return AnalyzeCoreAsync(context, cancellationToken);
    }

    private async Task AnalyzeCoreAsync(
        ProjectArchitectureContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        var modules = context.Modules
            .Where(module => module.Languages.Contains(Language, StringComparer.OrdinalIgnoreCase))
            .OrderBy(module => module.Path, PathComparer)
            .ToArray();

        if (modules.Length == 0 && context.Language.Equals(Language, StringComparison.OrdinalIgnoreCase))
        {
            var rootPath = Path.GetFullPath(context.RootPath);
            var nestedModules = GetNestedModulePaths(context.Modules, rootPath);
            var discovery = EnumerateSourceFiles(rootPath, nestedModules, cancellationToken);

            if (discovery.Files.Count > 0)
            {
                var rootModule = context.Modules.FirstOrDefault(module =>
                    PathComparer.Equals(Path.GetFullPath(module.Path), rootPath));

                if (rootModule is null)
                {
                    rootModule = new ProjectModuleContext
                    {
                        Name = context.ProjectName,
                        Path = rootPath,
                        Languages = [Language]
                    };
                    context.Modules.Add(rootModule);
                }
                else if (!rootModule.Languages.Contains(Language, StringComparer.OrdinalIgnoreCase))
                {
                    rootModule.Languages.Add(Language);
                }

                modules = [rootModule];
                context.DiscoveryDiagnostics.AddRange(discovery.Diagnostics);
            }
            else
            {
                context.DiscoveryDiagnostics.AddRange(discovery.Diagnostics);
                AddUnavailableRun(
                    context,
                    rootPath,
                    discovery.Diagnostics.Count > 0 ? "CSharpSourceScopeUnavailable" : "CSharpNoSourceFiles",
                    discovery.Diagnostics.Count > 0
                        ? "C# was detected, but a complete module-owned source scope could not be established."
                        : "C# was detected, but no eligible source files were found.");
            }
        }

        foreach (var module in modules)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var modulePath = Path.GetFullPath(module.Path);
            var nestedModules = GetNestedModulePaths(context.Modules, modulePath);
            var discovery = EnumerateSourceFiles(modulePath, nestedModules, cancellationToken);
            if (discovery.Diagnostics.Count > 0)
                context.DiscoveryDiagnostics.AddRange(discovery.Diagnostics);

            if (discovery.Files.Count == 0)
            {
                AddUnavailableRun(
                    context,
                    modulePath,
                    discovery.Diagnostics.Count > 0 ? "CSharpSourceCoverageIncomplete" : "CSharpNoSourceFiles",
                    discovery.Diagnostics.Count > 0
                        ? "The C# module could not be completely enumerated; no clean semantic result was inferred."
                        : "The discovered C# module contains no eligible source files.");
                continue;
            }

            var productionFiles = discovery.Files
                .Where(file => !IsTestSource(file, module.IsTestProject || module.IsTestSupport
                    || module.ProjectKind.Equals("Test", StringComparison.OrdinalIgnoreCase)))
                .ToArray();
            var testFiles = discovery.Files
                .Where(file => IsTestSource(file, module.IsTestProject))
                .ToArray();

            if (productionFiles.Length > 0)
            {
                await AnalyzeScopeAsync(
                    context, module, modulePath, productionFiles, "production", false,
                    discovery.Diagnostics, cancellationToken).ConfigureAwait(false);
            }

            if (testFiles.Length > 0)
            {
                await AnalyzeScopeAsync(
                    context, module, modulePath, testFiles, "test", true,
                    discovery.Diagnostics, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task AnalyzeScopeAsync(
        ProjectArchitectureContext context,
        ProjectModuleContext module,
        string modulePath,
        IReadOnlyList<string> sourceFiles,
        string sourceSet,
        bool includeTestCode,
        IReadOnlyList<AnalysisDiagnostic> discoveryDiagnostics,
        CancellationToken cancellationToken)
    {
        var sourceRoots = ResolveSourceRoots(module, modulePath, includeTestCode);
        var projectFiles = module.ProjectFiles
            .Append(module.ProjectFile ?? string.Empty)
            .Where(file => !string.IsNullOrWhiteSpace(file))
            .Select(file => Path.IsPathRooted(file) ? Path.GetFullPath(file) : Path.GetFullPath(Path.Combine(modulePath, file)))
            .Distinct(PathComparer)
            .OrderBy(file => file, PathComparer)
            .ToArray();

        var inputDiagnostics = discoveryDiagnostics.ToList();
        if (projectFiles.Length > 0)
        {
            inputDiagnostics.Add(CreateDiagnostic(
                "CSharpBuildConfigurationNotEvaluated",
                "The C# project file was discovered but was not evaluated. Roslyn uses conservative host references; target-specific properties, package assets, generated compiler inputs and project-reference outputs are not claimed as resolved.",
                modulePath));
        }
        else
        {
            inputDiagnostics.Add(CreateDiagnostic(
                "CSharpProjectConfigurationInferred",
                "No C# project file was discovered for this source scope. Roslyn analysis uses conservative inferred compiler inputs.",
                modulePath));
        }

        var request = new SemanticAnalysisRequest
        {
            Language = Language,
            ProjectPath = modulePath,
            WorkspaceRoot = Path.GetFullPath(context.RootPath),
            ModuleName = module.Name,
            BuildSystem = module.BuildSystem.ToString(),
            SourceFiles = sourceFiles,
            SourceRoots = sourceRoots,
            BuildFiles = projectFiles,
            TargetName = "static-inferred",
            SourceSetNames = [sourceSet],
            InputDiagnostics = inputDiagnostics,
            RequestedCapabilities = [],
            ProviderOptions = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["csharp.configurationMode"] = "static-inferred",
                ["csharp.sourceScope"] = sourceSet
            },
            ClasspathResolutionComplete = false,
            HasDeclaredDependencies = false,
            IncludeGeneratedCode = false,
            IncludeTestCode = includeTestCode
        };

        var run = await _coordinator.AnalyzeAsync(request, cancellationToken).ConfigureAwait(false);
        context.SemanticAnalysisRuns.Add(run);

        _logger.LogInformation(
            "C# semantic analysis for {ModulePath} ({SourceSet}) completed with {Status}: {Symbols} symbols, {Relationships} relationships, {Diagnostics} diagnostics.",
            modulePath,
            sourceSet,
            run.Status,
            run.Symbols.Count,
            run.Relationships.Count,
            run.Diagnostics.Count);
    }

    private static IReadOnlyList<string> ResolveSourceRoots(
        ProjectModuleContext module,
        string modulePath,
        bool includeTestCode)
    {
        var roots = module.SourceRoots
            .Where(root => root.ContainsLanguage("C#")
                && !root.IsGenerated
                && (root.Ownership == ProjectSourceRootOwnership.Unknown
                    || (includeTestCode
                        ? root.Ownership == ProjectSourceRootOwnership.Test
                        : root.Ownership == ProjectSourceRootOwnership.Production)))
            .Select(root => Path.GetFullPath(root.Directory))
            .Where(path => IsWithin(path, modulePath))
            .Distinct(PathComparer)
            .OrderBy(path => path, PathComparer)
            .ToArray();

        return roots.Length == 0 ? [modulePath] : roots;
    }

    private static List<string> GetNestedModulePaths(
        IEnumerable<ProjectModuleContext> modules,
        string modulePath) =>
        modules
            .Where(module => !string.IsNullOrWhiteSpace(module.Path))
            .Select(module => Path.GetFullPath(module.Path))
            .Where(path => !PathComparer.Equals(path, modulePath) && IsWithin(path, modulePath))
            .Distinct(PathComparer)
            .OrderBy(path => path, PathComparer)
            .ToList();

    private static (List<string> Files, List<AnalysisDiagnostic> Diagnostics) EnumerateSourceFiles(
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
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!Path.GetExtension(file).Equals(".cs", StringComparison.OrdinalIgnoreCase)
                        || (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0
                        || IsGeneratedSource(file))
                    {
                        continue;
                    }

                    files.Add(Path.GetFullPath(file));
                    if (files.Count > MaximumSourceFiles)
                    {
                        diagnostics.Add(CreateDiagnostic(
                            "CSharpSourceLimitExceeded",
                            $"The module exceeds the {MaximumSourceFiles:N0}-file semantic discovery limit; remaining files were not analysed.",
                            directory));
                        files.RemoveAt(files.Count - 1);
                        files.Sort(PathComparer);
                        return (files, diagnostics);
                    }
                }

                foreach (var child in Directory.EnumerateDirectories(directory, "*", SearchOption.TopDirectoryOnly))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (ExcludedDirectories.Contains(Path.GetFileName(child))
                        || nestedModules.Any(path => PathComparer.Equals(path, Path.GetFullPath(child))))
                    {
                        continue;
                    }

                    if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0)
                        pending.Push(Path.GetFullPath(child));
                }
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or SecurityException)
            {
                diagnostics.Add(CreateDiagnostic(
                    "CSharpSourceDiscoveryFailed",
                    "A module directory could not be enumerated; its contents were not treated as clean.",
                    directory,
                    exception.GetType().Name));
            }
        }

        files.Sort(PathComparer);
        return (files, diagnostics);
    }

    private static bool IsGeneratedSource(string filePath)
    {
        var name = Path.GetFileName(filePath);
        return name.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".generated.cs", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsTestSource(string filePath, bool testProject)
    {
        if (testProject)
            return true;

        var normalized = filePath.Replace(Path.DirectorySeparatorChar, '/');
        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Any(segment =>
                segment.Equals("test", StringComparison.OrdinalIgnoreCase)
                || segment.Equals("tests", StringComparison.OrdinalIgnoreCase))
            || Path.GetFileName(filePath).Contains(".Tests.", StringComparison.OrdinalIgnoreCase)
            || Path.GetFileName(filePath).Contains(".Test.", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsWithin(string candidate, string parent)
    {
        var relative = Path.GetRelativePath(parent, candidate);
        return !Path.IsPathRooted(relative)
            && relative != "."
            && relative != ".."
            && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
            && !relative.StartsWith($"..{Path.AltDirectorySeparatorChar}", StringComparison.Ordinal);
    }

    private static void AddUnavailableRun(
        ProjectArchitectureContext context,
        string modulePath,
        string code,
        string message)
    {
        var now = DateTimeOffset.UtcNow;
        context.SemanticAnalysisRuns.Add(new SemanticAnalysisRun
        {
            RunId = Guid.NewGuid().ToString("N"),
            Language = "C#",
            EngineId = nameof(CSharpSemanticAnalysisOrchestrator),
            ProjectPath = modulePath,
            Status = SemanticAnalysisStatus.PartiallyCompleted,
            StartedAtUtc = now,
            CompletedAtUtc = now,
            Diagnostics =
            [
                CreateDiagnostic(code, message, modulePath)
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
            Component = nameof(CSharpSemanticAnalysisOrchestrator),
            Source = "SemanticAnalysis",
            Language = "C#",
            EngineId = nameof(CSharpSemanticAnalysisOrchestrator),
            ProjectPath = target,
            Message = message,
            Target = target,
            ExceptionType = exceptionType,
            AffectsCoverage = true
        };

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
}
