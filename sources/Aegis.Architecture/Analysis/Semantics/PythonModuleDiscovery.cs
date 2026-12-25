using System.Security;
using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Analysis.Semantics;

/// <summary>
/// Discovers bounded, module-owned Python source scopes without importing or
/// executing repository code. Filesystem traversal is host-owned and does not
/// follow symbolic links or reparse points.
/// </summary>
public sealed class PythonModuleDiscovery
{
    private const int MaximumSourceFilesPerModule = 50_000;

    private static readonly HashSet<string> SourceExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".py"
    };

    private static readonly HashSet<string> ExcludedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".hg", ".svn", ".venv", "venv", "env", ".tox", ".nox",
        ".pytest_cache", ".mypy_cache", ".ruff_cache", ".pytype", "__pycache__",
        "site-packages", "dist-packages", "node_modules", "dist", "build",
        ".eggs", "eggs"
    };

    private static readonly HashSet<string> TestDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "test", "tests", "testing", "__tests__"
    };

    /// <summary>
    /// Discovers Python source ownership for the modules already established by
    /// static project discovery. If no Python module exists, a root-owned scope
    /// is inferred only when Python is the detected language or Python source
    /// files are observed under the workspace root.
    /// </summary>
    public IReadOnlyList<PythonModuleScope> Discover(
        ProjectArchitectureContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(context.RootPath))
            throw new ArgumentException("The project root path is required.", nameof(context));

        var workspaceRoot = Path.GetFullPath(context.RootPath);
        if (!Directory.Exists(workspaceRoot))
        {
            context.DiscoveryDiagnostics.Add(CreateDiagnostic(
                "PythonWorkspaceRootMissing",
                "The Python workspace root does not exist; no source ownership was inferred.",
                workspaceRoot));
            return Array.Empty<PythonModuleScope>();
        }

        var modules = context.Modules
            .Where(module => module.Languages.Contains("Python", StringComparer.OrdinalIgnoreCase))
            .OrderBy(module => Path.GetFullPath(module.Path), PathComparer)
            .ToArray();

        if (modules.Length == 0)
        {
            if (!context.Language.Equals("Python", StringComparison.OrdinalIgnoreCase))
                return Array.Empty<PythonModuleScope>();

            modules =
            [
                new ProjectModuleContext
                {
                    Name = string.IsNullOrWhiteSpace(context.ProjectName)
                        ? Path.GetFileName(workspaceRoot)
                        : context.ProjectName,
                    Path = workspaceRoot,
                    Languages = ["Python"]
                }
            ];
        }

        var allModulePaths = context.Modules
            .Select(module => Path.GetFullPath(module.Path))
            .Where(path => !PathComparer.Equals(path, workspaceRoot))
            .Distinct(PathComparer)
            .ToArray();

        var scopes = new List<PythonModuleScope>(modules.Length);
        foreach (var module in modules)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var modulePath = Path.GetFullPath(module.Path);
            if (!IsSameOrDescendantPath(modulePath, workspaceRoot))
            {
                context.DiscoveryDiagnostics.Add(CreateDiagnostic(
                    "PythonModuleOutsideWorkspace",
                    "A Python module path falls outside the declared workspace boundary and was excluded.",
                    modulePath));
                continue;
            }

            if (!Directory.Exists(modulePath))
            {
                context.DiscoveryDiagnostics.Add(CreateDiagnostic(
                    "PythonModuleDirectoryMissing",
                    "The Python module directory does not exist; its source ownership is incomplete.",
                    modulePath));
                continue;
            }

            var nestedModules = allModulePaths
                .Where(path => IsDescendantPath(path, modulePath))
                .ToHashSet(PathComparer);
            var discovery = EnumerateSourceFiles(modulePath, nestedModules, cancellationToken);
            context.DiscoveryDiagnostics.AddRange(discovery.Diagnostics);

            var generated = new List<string>();
            var tests = new List<string>();
            var production = new List<string>();
            var unclassified = new List<string>();
            var hasDeclaredPythonRoots = module.SourceRoots.Any(root => root.ContainsLanguage("Python"));
            var diagnosticsBeforeOwnership = context.DiscoveryDiagnostics.Count;
            var ownershipRoots = ResolveOwnershipRoots(module, modulePath, workspaceRoot, context);

            foreach (var file in discovery.Files)
            {
                var ownership = ResolveFileOwnership(file, modulePath, ownershipRoots, hasDeclaredPythonRoots);
                switch (ownership)
                {
                    case SourceOwnership.Generated:
                        generated.Add(file);
                        break;
                    case SourceOwnership.Test:
                        tests.Add(file);
                        break;
                    case SourceOwnership.Production:
                        production.Add(file);
                        break;
                    default:
                        unclassified.Add(file);
                        break;
                }
            }

            var unknownOwnershipTargets = ownershipRoots
                .Where(root => root.Ownership == SourceOwnership.Unknown)
                .Select(root => root.Path)
                .Concat(unclassified.Select(file =>
                    ownershipRoots.FirstOrDefault(root => IsSameOrDescendantPath(file, root.Path))?.Path
                    ?? modulePath))
                .Distinct(PathComparer)
                .OrderBy(path => path, PathComparer);

            foreach (var target in unknownOwnershipTargets)
            {
                context.DiscoveryDiagnostics.Add(CreateDiagnostic(
                    "PythonSourceOwnershipUnknown",
                    "Python source files remain visible but are excluded from production and test semantic scopes because their source-root ownership is unknown. Declare an explicit Python source root or use a recognized source layout.",
                    target));
            }

            scopes.Add(new PythonModuleScope
            {
                ModuleName = module.Name,
                ModulePath = modulePath,
                SourceFiles = discovery.Files,
                ProductionFiles = production,
                TestFiles = tests,
                GeneratedFiles = generated,
                UnclassifiedFiles = unclassified,
                SourceRoots = ownershipRoots.Select(root => new PythonSourceRootScope
                {
                    Path = root.Path,
                    Ownership = root.Ownership.ToString(),
                    Origin = root.Origin
                }).ToArray(),
                IsComplete = discovery.Diagnostics.Count == 0
                    && context.DiscoveryDiagnostics.Count == diagnosticsBeforeOwnership
                    && unclassified.Count == 0
            });
        }

        return scopes
            .OrderBy(scope => scope.ModulePath, PathComparer)
            .ToArray();
    }

    private static (IReadOnlyList<string> Files, IReadOnlyList<AnalysisDiagnostic> Diagnostics)
        EnumerateSourceFiles(
            string modulePath,
            IReadOnlySet<string> nestedModules,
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

            if (nestedModules.Contains(directory))
                continue;

            try
            {
                foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!SourceExtensions.Contains(Path.GetExtension(file)))
                        continue;

                    if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                    {
                        diagnostics.Add(CreateDiagnostic(
                            "PythonSourceFileLinkSkipped",
                            "A symbolic-link or reparse-point source file was excluded to preserve workspace containment.",
                            file));
                        continue;
                    }

                    files.Add(Path.GetFullPath(file));
                    if (files.Count > MaximumSourceFilesPerModule)
                    {
                        diagnostics.Add(CreateDiagnostic(
                            "PythonSourceLimitExceeded",
                            $"The module exceeds the {MaximumSourceFilesPerModule:N0}-file semantic discovery limit; remaining files were not analysed.",
                            directory));
                        files.Sort(PathComparer);
                        return (files, diagnostics);
                    }
                }

                foreach (var child in Directory.EnumerateDirectories(directory, "*", SearchOption.TopDirectoryOnly))
                {
                    var childPath = Path.GetFullPath(child);
                    var name = Path.GetFileName(child);
                    if (ExcludedDirectories.Contains(name) || nestedModules.Contains(childPath))
                        continue;

                    if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0)
                        pending.Push(childPath);
                    else
                        diagnostics.Add(CreateDiagnostic(
                            "PythonSourceDirectoryLinkSkipped",
                            "A symbolic-link or reparse-point directory was excluded to preserve workspace containment.",
                            childPath));
                }
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or SecurityException)
            {
                diagnostics.Add(CreateDiagnostic(
                    "PythonSourceDiscoveryFailed",
                    "A module directory could not be completely enumerated; missing contents were not treated as clean.",
                    directory,
                    exception.GetType().Name));
            }
        }

        files.Sort(PathComparer);
        return (files, diagnostics);
    }

    private static IReadOnlyList<OwnershipRoot> ResolveOwnershipRoots(
        ProjectModuleContext module,
        string modulePath,
        string workspaceRoot,
        ProjectArchitectureContext context)
    {
        var roots = new List<OwnershipRoot>();
        foreach (var declared in module.SourceRoots.Where(root => root.ContainsLanguage("Python")))
        {
            string candidate;
            try
            {
                candidate = Path.IsPathRooted(declared.Directory)
                    ? Path.GetFullPath(declared.Directory)
                    : Path.GetFullPath(Path.Combine(modulePath, declared.Directory));
            }
            catch (Exception exception) when (
                exception is ArgumentException or IOException or NotSupportedException)
            {
                context.DiscoveryDiagnostics.Add(CreateDiagnostic(
                    "PythonSourceRootPathInvalid",
                    "A declared Python source root contains an invalid or unsupported path and was excluded.",
                    declared.Directory,
                    exception.GetType().Name));
                continue;
            }

            if (!IsSameOrDescendantPath(candidate, modulePath)
                || !IsSameOrDescendantPath(candidate, workspaceRoot))
            {
                context.DiscoveryDiagnostics.Add(CreateDiagnostic(
                    "PythonSourceRootOutsideBoundary",
                    "A declared Python source root falls outside its owning module or workspace and was excluded.",
                    candidate));
                continue;
            }

            if (!Directory.Exists(candidate))
            {
                context.DiscoveryDiagnostics.Add(CreateDiagnostic(
                    "PythonSourceRootMissing",
                    "A declared Python source root does not exist; its expected source coverage is unavailable.",
                    candidate));
                continue;
            }

            try
            {
                if ((File.GetAttributes(candidate) & FileAttributes.ReparsePoint) != 0)
                {
                    context.DiscoveryDiagnostics.Add(CreateDiagnostic(
                        "PythonSourceRootLinkSkipped",
                        "A symbolic-link or reparse-point source root was excluded.",
                        candidate));
                    continue;
                }
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or SecurityException)
            {
                context.DiscoveryDiagnostics.Add(CreateDiagnostic(
                    "PythonSourceRootInspectionFailed",
                    "A declared Python source root could not be inspected safely.",
                    candidate,
                    exception.GetType().Name));
                continue;
            }

            roots.Add(new OwnershipRoot(
                Path.TrimEndingDirectorySeparator(candidate),
                declared.IsGenerated ? SourceOwnership.Generated : declared.Ownership switch
                {
                    Aegis.Shared.Architecture.Enums.ProjectSourceRootOwnership.Production => SourceOwnership.Production,
                    Aegis.Shared.Architecture.Enums.ProjectSourceRootOwnership.Test => SourceOwnership.Test,
                    _ => SourceOwnership.Unknown
                },
                declared.Origin.ToString()));
        }

        if (!module.SourceRoots.Any(root => root.ContainsLanguage("Python")))
        {
            AddConventionalRoot("src", SourceOwnership.Production);
            AddConventionalRoot("tests", SourceOwnership.Test);
            AddConventionalRoot("test", SourceOwnership.Test);
            AddConventionalRoot("testing", SourceOwnership.Test);
            AddConventionalRoot("__tests__", SourceOwnership.Test);
            AddConventionalRoot("generated", SourceOwnership.Generated);
            AddConventionalRoot("_generated", SourceOwnership.Generated);
            AddConventionalRoot("gen", SourceOwnership.Generated);
        }

        return roots
            .GroupBy(root => root.Path, PathComparer)
            .Select(group => group.Select(root => root.Ownership).Distinct().Count() == 1
                ? group.First()
                : new OwnershipRoot(group.Key, SourceOwnership.Unknown, "Conflicting"))
            .OrderByDescending(root => root.Path.Length)
            .ThenBy(root => root.Path, PathComparer)
            .ToArray();

        void AddConventionalRoot(string relativePath, SourceOwnership ownership)
        {
            var candidate = Path.GetFullPath(Path.Combine(modulePath, relativePath));
            if (Directory.Exists(candidate)
                && IsSameOrDescendantPath(candidate, modulePath)
                && (File.GetAttributes(candidate) & FileAttributes.ReparsePoint) == 0)
            {
                roots.Add(new OwnershipRoot(
                    Path.TrimEndingDirectorySeparator(candidate),
                    ownership,
                    "Convention"));
            }
        }
    }

    private static SourceOwnership ResolveFileOwnership(
        string filePath,
        string modulePath,
        IReadOnlyList<OwnershipRoot> roots,
        bool hasDeclaredPythonRoots)
    {
        var matchingRoot = roots.FirstOrDefault(root =>
            IsSameOrDescendantPath(filePath, root.Path));

        if (matchingRoot is not null)
            return matchingRoot.Ownership;

        if (!hasDeclaredPythonRoots && IsTestSource(filePath, modulePath))
            return SourceOwnership.Test;

        return SourceOwnership.Unknown;
    }

    private sealed record OwnershipRoot(string Path, SourceOwnership Ownership, string Origin);

    private enum SourceOwnership
    {
        Unknown,
        Production,
        Test,
        Generated
    }

    private static bool IsTestSource(string filePath, string modulePath)
    {
        var relative = Path.GetRelativePath(modulePath, filePath);
        var segments = relative.Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);

        return segments.Any(TestDirectories.Contains)
            || Path.GetFileName(filePath).Equals("conftest.py", StringComparison.OrdinalIgnoreCase)
            || Path.GetFileName(filePath).StartsWith("test_", StringComparison.OrdinalIgnoreCase)
            || Path.GetFileName(filePath).EndsWith("_test.py", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSameOrDescendantPath(string candidate, string parent) =>
        PathComparer.Equals(Path.TrimEndingDirectorySeparator(candidate), Path.TrimEndingDirectorySeparator(parent))
        || IsDescendantPath(candidate, parent);

    private static bool IsDescendantPath(string candidate, string parent)
    {
        var relative = Path.GetRelativePath(parent, candidate);
        return !Path.IsPathRooted(relative)
            && relative != "."
            && relative != ".."
            && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
            && !relative.StartsWith($"..{Path.AltDirectorySeparatorChar}", StringComparison.Ordinal);
    }

    private static AnalysisDiagnostic CreateDiagnostic(
        string code,
        string message,
        string target,
        string? exceptionType = null) =>
        new()
        {
            Code = code,
            Component = nameof(PythonModuleDiscovery),
            Source = "discovery",
            Language = "Python",
            Message = message,
            Target = target,
            ExceptionType = exceptionType,
            AffectsCoverage = true
        };

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
}
