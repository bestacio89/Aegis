using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Analysis.Semantics;

/// <summary>
/// Deterministic index of statically discoverable Python modules and packages.
/// It records candidates only; it does not apply sys.path precedence or resolve
/// import statements.
/// </summary>
internal sealed class PythonModuleIndex
{
    private readonly IReadOnlyDictionary<string, IReadOnlyList<PythonModuleCandidate>> _entries;

    private PythonModuleIndex(
        IReadOnlyDictionary<string, IReadOnlyList<PythonModuleCandidate>> entries,
        IReadOnlyList<AnalysisDiagnostic> diagnostics,
        bool isComplete)
    {
        _entries = entries;
        Diagnostics = diagnostics;
        IsComplete = isComplete;
    }

    public IReadOnlyList<AnalysisDiagnostic> Diagnostics { get; }

    public bool IsComplete { get; }

    public IReadOnlyList<string> ModuleNames => _entries.Keys
        .OrderBy(name => name, StringComparer.Ordinal)
        .ToArray();

    public IReadOnlyList<PythonModuleCandidate> FindCandidates(string moduleName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleName);
        return _entries.TryGetValue(moduleName, out var candidates)
            ? candidates
            : Array.Empty<PythonModuleCandidate>();
    }

    public IReadOnlyList<string> FindModuleNamesForSourceFile(string sourceFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceFilePath);
        string normalizedPath;
        try
        {
            normalizedPath = Path.GetFullPath(sourceFilePath);
        }
        catch (Exception exception) when (
            exception is ArgumentException or IOException or NotSupportedException)
        {
            return Array.Empty<string>();
        }

        return _entries
            .Where(entry => entry.Value.Any(candidate => candidate.Locations.Any(location =>
                location.SourceFilePath is not null
                && PathComparer.Equals(location.SourceFilePath, normalizedPath))))
            .Select(entry => entry.Key)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
    }

    public static PythonModuleIndex Create(
        IEnumerable<PythonModuleScope> scopes,
        bool includeTestCode = false,
        bool includeGeneratedCode = false)
    {
        ArgumentNullException.ThrowIfNull(scopes);

        var scopeArray = scopes.ToArray();
        if (scopeArray.Any(scope => scope is null))
            throw new ArgumentException("Python module scopes cannot contain null entries.", nameof(scopes));

        var diagnostics = new List<AnalysisDiagnostic>();
        var candidates = new Dictionary<string, List<PythonModuleCandidate>>(StringComparer.Ordinal);
        var namespaceLocations = new Dictionary<string, Dictionary<string, PythonModuleCandidate.Location>>(
            StringComparer.Ordinal);

        foreach (var scope in scopeArray.OrderBy(item => item.ModulePath, PathComparer))
        {
            var selectedFiles = new List<(string Path, string Ownership)>();
            selectedFiles.AddRange(scope.ProductionFiles.Select(path => (path, "Production")));

            if (includeTestCode)
                selectedFiles.AddRange(scope.TestFiles.Select(path => (path, "Test")));

            if (includeGeneratedCode)
                selectedFiles.AddRange(scope.GeneratedFiles.Select(path => (path, "Generated")));

            var roots = scope.SourceRoots
                .Select(root => new
                {
                    root.Path,
                    root.Ownership,
                    root.Origin,
                    FullPath = TryGetFullPath(root.Path)
                })
                .Where(root => root.FullPath is not null)
                .OrderByDescending(root => root.FullPath!.Length)
                .ThenBy(root => root.FullPath, PathComparer)
                .ToArray();

            foreach (var source in selectedFiles
                .DistinctBy(item => Path.GetFullPath(item.Path), PathComparer)
                .OrderBy(item => item.Path, PathComparer))
            {
                string sourcePath;
                try
                {
                    sourcePath = Path.GetFullPath(source.Path);
                }
                catch (Exception exception) when (exception is ArgumentException or IOException or NotSupportedException)
                {
                    diagnostics.Add(CreateDiagnostic(
                        "PythonModuleSourcePathInvalid",
                        "A discovered Python source path could not be normalized and was excluded from the module index.",
                        source.Path,
                        exception.GetType().Name));
                    continue;
                }

                var root = roots.FirstOrDefault(item =>
                    item.FullPath is not null && IsSameOrDescendantPath(sourcePath, item.FullPath));

                if (root?.FullPath is null)
                {
                    diagnostics.Add(CreateDiagnostic(
                        "PythonModuleSourceRootUnavailable",
                        "A semantically eligible Python source file has no validated source-root identity and was excluded from the module index.",
                        sourcePath));
                    continue;
                }

                if (!root.Ownership.Equals(source.Ownership, StringComparison.Ordinal))
                {
                    diagnostics.Add(CreateDiagnostic(
                        "PythonModuleSourceOwnershipMismatch",
                        "The selected source-root ownership does not match the discovered file ownership; the file was excluded.",
                        sourcePath));
                    continue;
                }

                var relativePath = Path.GetRelativePath(root.FullPath, sourcePath);
                if (Path.IsPathRooted(relativePath)
                    || relativePath == ".."
                    || relativePath.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                    || relativePath.StartsWith($"..{Path.AltDirectorySeparatorChar}", StringComparison.Ordinal))
                {
                    diagnostics.Add(CreateDiagnostic(
                        "PythonModuleSourceOutsideRoot",
                        "A Python source file falls outside its validated source root and was excluded.",
                        sourcePath));
                    continue;
                }

                if (!Path.GetExtension(sourcePath).Equals(".py", StringComparison.OrdinalIgnoreCase))
                    continue;

                var segments = relativePath.Split(
                    [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                    StringSplitOptions.RemoveEmptyEntries);

                if (segments.Length == 0)
                {
                    diagnostics.Add(CreateDiagnostic(
                        "PythonModuleIdentityUnavailable",
                        "A Python source file has no root-relative module identity.",
                        sourcePath));
                    continue;
                }

                var isInitializer = Path.GetFileName(sourcePath).Equals("__init__.py", StringComparison.Ordinal);
                var moduleSegments = segments.ToArray();

                if (isInitializer)
                    moduleSegments = moduleSegments[..^1];
                else
                    moduleSegments[^1] = Path.GetFileNameWithoutExtension(moduleSegments[^1]);

                if (moduleSegments.Length == 0)
                {
                    diagnostics.Add(CreateDiagnostic(
                        "PythonModuleIdentityUnavailable",
                        "A source-root-level __init__.py has no statically established import package name.",
                        sourcePath));
                    continue;
                }

                var moduleName = string.Join('.', moduleSegments);
                var location = new PythonModuleCandidate.Location(
                    root.FullPath,
                    isInitializer ? Path.GetDirectoryName(sourcePath)! : sourcePath,
                    source.Ownership,
                    root.Origin,
                    sourcePath,
                    isInitializer);

                var kind = isInitializer
                    ? PythonModuleCandidate.CandidateKind.RegularPackage
                    : PythonModuleCandidate.CandidateKind.Module;

                AddCandidate(candidates, new PythonModuleCandidate
                {
                    ModuleName = moduleName,
                    Kind = kind,
                    Locations = [location]
                });

                var directorySegments = isInitializer
                    ? moduleSegments
                    : moduleSegments[..^1];

                for (var depth = 1; depth <= directorySegments.Length; depth++)
                {
                    var namespaceName = string.Join('.', directorySegments[..depth]);
                    var namespaceDirectory = Path.GetFullPath(Path.Combine(
                        root.FullPath,
                        Path.Combine(directorySegments[..depth])));

                    if (!namespaceLocations.TryGetValue(namespaceName, out var portions))
                    {
                        portions = new Dictionary<string, PythonModuleCandidate.Location>(PathComparer);
                        namespaceLocations.Add(namespaceName, portions);
                    }

                    portions.TryAdd(namespaceDirectory, new PythonModuleCandidate.Location(
                        root.FullPath,
                        namespaceDirectory,
                        source.Ownership,
                        root.Origin,
                        null,
                        false));
                }
            }

            if (!scope.IsComplete)
            {
                diagnostics.Add(CreateDiagnostic(
                    "PythonModuleScopeIncomplete",
                    "The Python source scope is incomplete; the resulting module index cannot claim complete coverage.",
                    scope.ModulePath));
            }

            if (scope.UnclassifiedFiles.Count > 0)
            {
                diagnostics.Add(CreateDiagnostic(
                    "PythonModuleScopeContainsUnclassifiedFiles",
                    "Unclassified Python files are retained by discovery but cannot become import candidates.",
                    scope.ModulePath));
            }
        }

        foreach (var (moduleName, locations) in namespaceLocations.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            if (candidates.ContainsKey(moduleName))
                continue;

            AddCandidate(candidates, new PythonModuleCandidate
            {
                ModuleName = moduleName,
                Kind = PythonModuleCandidate.CandidateKind.NamespacePackage,
                Locations = locations.Values
                    .OrderBy(location => location.SourceRootPath, PathComparer)
                    .ThenBy(location => location.Path, PathComparer)
                    .ToArray()
            });
        }

        var entries = candidates
            .OrderBy(item => item.Key, StringComparer.Ordinal)
            .ToDictionary(
                item => item.Key,
                item => (IReadOnlyList<PythonModuleCandidate>)item.Value
                    .OrderBy(candidate => candidate.Kind)
                    .ThenBy(candidate => candidate.Locations[0].Path, PathComparer)
                    .ToArray(),
                StringComparer.Ordinal);

        return new PythonModuleIndex(
            entries,
            diagnostics
                .OrderBy(diagnostic => diagnostic.Target, PathComparer)
                .ThenBy(diagnostic => diagnostic.Code, StringComparer.Ordinal)
                .ToArray(),
            diagnostics.Count == 0);
    }

    private static void AddCandidate(
        IDictionary<string, List<PythonModuleCandidate>> candidates,
        PythonModuleCandidate candidate)
    {
        if (!candidates.TryGetValue(candidate.ModuleName, out var existing))
        {
            candidates.Add(candidate.ModuleName, [candidate]);
            return;
        }

        var duplicate = existing.Any(item =>
            item.Kind == candidate.Kind
            && item.Locations.Count == candidate.Locations.Count
            && item.Locations.Zip(candidate.Locations).All(pair =>
                PathComparer.Equals(pair.First.Path, pair.Second.Path)));

        if (!duplicate)
            existing.Add(candidate);
    }

    private static string? TryGetFullPath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception exception) when (
            exception is ArgumentException or IOException or NotSupportedException)
        {
            return null;
        }
    }

    private static bool IsSameOrDescendantPath(string candidate, string parent)
    {
        var normalizedCandidate = Path.TrimEndingDirectorySeparator(candidate);
        var normalizedParent = Path.TrimEndingDirectorySeparator(parent);

        if (PathComparer.Equals(normalizedCandidate, normalizedParent))
            return true;

        var relative = Path.GetRelativePath(normalizedParent, normalizedCandidate);
        return !Path.IsPathRooted(relative)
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
            Component = nameof(PythonModuleIndex),
            Source = "semantic-index",
            Language = "Python",
            Message = message,
            Target = target,
            ExceptionType = exceptionType,
            AffectsCoverage = true
        };

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
}
