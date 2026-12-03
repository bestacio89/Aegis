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

    private static readonly HashSet<string> GeneratedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "generated", "_generated", "gen"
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
            if (!context.Language.Equals("Python", StringComparison.OrdinalIgnoreCase)
                && !ContainsPythonSource(workspaceRoot, cancellationToken))
            {
                return Array.Empty<PythonModuleScope>();
            }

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

            foreach (var file in discovery.Files)
            {
                if (IsGeneratedSource(file, modulePath))
                {
                    generated.Add(file);
                }
                else if (IsTestSource(file, modulePath))
                {
                    tests.Add(file);
                }
                else
                {
                    production.Add(file);
                }
            }

            scopes.Add(new PythonModuleScope
            {
                ModuleName = module.Name,
                ModulePath = modulePath,
                SourceFiles = discovery.Files,
                ProductionFiles = production,
                TestFiles = tests,
                GeneratedFiles = generated,
                IsComplete = discovery.Diagnostics.Count == 0
            });
        }

        return scopes
            .OrderBy(scope => scope.ModulePath, PathComparer)
            .ToArray();
    }

    private static bool ContainsPythonSource(string root, CancellationToken cancellationToken)
    {
        var pending = new Stack<string>();
        pending.Push(root);

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var directory = pending.Pop();

            try
            {
                if (Directory.EnumerateFiles(directory, "*.py", SearchOption.TopDirectoryOnly).Any())
                    return true;

                foreach (var child in Directory.EnumerateDirectories(directory, "*", SearchOption.TopDirectoryOnly))
                {
                    var name = Path.GetFileName(child);
                    if (ExcludedDirectories.Contains(name)
                        || (File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0)
                    {
                        continue;
                    }

                    pending.Push(child);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SecurityException)
            {
                // Discovery below records the coverage diagnostic with the module context.
                return true;
            }
        }

        return false;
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

    private static bool IsGeneratedSource(string filePath, string modulePath)
    {
        var relative = Path.GetRelativePath(modulePath, filePath);
        return relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                StringSplitOptions.RemoveEmptyEntries)
            .Any(GeneratedDirectories.Contains);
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
