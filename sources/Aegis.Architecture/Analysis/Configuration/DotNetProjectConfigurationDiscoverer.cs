using System.Collections.Immutable;
using System.Xml;
using System.Xml.Linq;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Analysis.Configuration;

/// <summary>
/// Discovers immutable .NET project declarations from bounded XML reads.
/// This component never evaluates MSBuild or executes project-controlled code.
/// </summary>
internal sealed class DotNetProjectConfigurationDiscoverer
{
    private const long MaximumXmlFileBytes = 4 * 1024 * 1024;
    private const long MaximumTotalBytesPerProject = 32 * 1024 * 1024;
    private const long MaximumXmlCharacters = 4 * 1024 * 1024;
    private const int MaximumProjects = 2_000;
    private const int MaximumTargetsPerProject = 64;
    private const int MaximumImportsPerProject = 512;
    private const int MaximumImportDepth = 32;

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public DotNetProjectConfigurationRegistry Discover(
        string workspaceRoot,
        IReadOnlyCollection<string> governedFiles,
        ICollection<AnalysisDiagnostic> diagnostics)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceRoot);
        ArgumentNullException.ThrowIfNull(governedFiles);
        ArgumentNullException.ThrowIfNull(diagnostics);

        var root = Path.GetFullPath(workspaceRoot);
        var projects = governedFiles
            .Where(path => Path.GetExtension(path).Equals(".csproj", StringComparison.OrdinalIgnoreCase))
            .Select(Path.GetFullPath)
            .Where(path => IsWithinWorkspace(path, root))
            .Distinct(PathComparer)
            .OrderBy(path => path, PathComparer)
            .Take(MaximumProjects + 1)
            .ToArray();

        if (projects.Length > MaximumProjects)
        {
            diagnostics.Add(CreateDiagnostic(
                "DotNetProjectDiscoveryLimitExceeded",
                $"The governed workspace contains more than {MaximumProjects} .NET projects; the deterministic path-ordered prefix was discovered.",
                root));
            projects = projects.Take(MaximumProjects).ToArray();
        }

        var snapshots = ImmutableArray.CreateBuilder<DotNetProjectConfigurationSnapshot>(projects.Length);
        foreach (var projectPath in projects)
        {
            var discovery = new ProjectDiscovery(root, projectPath);
            var snapshot = discovery.Run();
            snapshots.Add(snapshot);
            foreach (var diagnostic in snapshot.Diagnostics)
                diagnostics.Add(diagnostic);
        }

        return new DotNetProjectConfigurationRegistry(snapshots.ToImmutable());
    }

    private static bool IsWithinWorkspace(string path, string root)
    {
        var relative = Path.GetRelativePath(root, path);
        return !Path.IsPathRooted(relative)
            && relative != ".."
            && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
            && !relative.StartsWith($"..{Path.AltDirectorySeparatorChar}", StringComparison.Ordinal);
    }

    private static AnalysisDiagnostic CreateDiagnostic(string code, string message, string target) =>
        new()
        {
            Code = code,
            Component = nameof(DotNetProjectConfigurationDiscoverer),
            Source = "dotnet-project-discovery",
            Language = "C#",
            ProjectPath = target,
            Target = target,
            Message = message,
            AffectsCoverage = true
        };

    private sealed class ProjectDiscovery
    {
        private readonly string _workspaceRoot;
        private readonly string _projectPath;
        private readonly List<DotNetProjectPropertyDeclaration> _properties = [];
        private readonly List<DotNetProjectItemDeclaration> _items = [];
        private readonly List<DotNetProjectImportDeclaration> _imports = [];
        private readonly List<AnalysisDiagnostic> _diagnostics = [];
        private readonly HashSet<string> _activeImports = new(PathComparer);
        private readonly List<string> _directoryProps = [];
        private readonly List<string> _directoryTargets = [];
        private long _totalBytes;
        private int _importCount;
        private string? _sdk;

        public ProjectDiscovery(string workspaceRoot, string projectPath)
        {
            _workspaceRoot = workspaceRoot;
            _projectPath = projectPath;
        }

        public DotNetProjectConfigurationSnapshot Run()
        {
            if (!File.Exists(_projectPath))
            {
                AddDiagnostic("DotNetProjectFileUnavailable", "The discovered project file no longer exists.", _projectPath);
                return BuildSnapshot(DotNetConfigurationEvidenceStatus.Unavailable);
            }

            DiscoverNearestDirectoryFiles();
            ProcessFile(_directoryProps.FirstOrDefault(), null, 0, isRoot: false);
            ProcessFile(_projectPath, null, 0, isRoot: true);
            ProcessFile(_directoryTargets.FirstOrDefault(), null, 0, isRoot: false);

            var frameworks = _properties
                .Where(property =>
                    property.Name.Equals("TargetFramework", StringComparison.OrdinalIgnoreCase)
                    || property.Name.Equals("TargetFrameworks", StringComparison.OrdinalIgnoreCase))
                .SelectMany(property => SplitLiteralFrameworks(property.Value))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
                .Take(MaximumTargetsPerProject + 1)
                .ToArray();

            if (frameworks.Length > MaximumTargetsPerProject)
            {
                AddDiagnostic(
                    "DotNetTargetFrameworkLimitExceeded",
                    $"The project declares more than {MaximumTargetsPerProject} literal target frameworks; the deterministic prefix was retained.",
                    _projectPath);
                frameworks = frameworks.Take(MaximumTargetsPerProject).ToArray();
            }

            // Each target view retains the project's raw declarations and their
            // conditions. This is a target-attributed evidence projection, not
            // an assertion that any condition was evaluated or applied.
            var targetProperties = _properties.ToImmutableArray();
            var targetItems = _items.ToImmutableArray();
            var targets = frameworks.Select(framework =>
                new DotNetTargetConfigurationSnapshot(
                    framework,
                    DotNetConfigurationEvidenceStatus.Declared,
                    targetProperties,
                    targetItems)).ToImmutableArray();

            var status = _diagnostics.Count == 0
                ? DotNetConfigurationEvidenceStatus.Declared
                : DotNetConfigurationEvidenceStatus.Unavailable;

            if (!string.IsNullOrWhiteSpace(_sdk))
            {
                // SDK declarations are explicit metadata, not proof that the SDK was resolved.
            }

            return new DotNetProjectConfigurationSnapshot(
                _projectPath,
                _sdk,
                status,
                _properties.OrderBy(item => item.SourceFile, PathComparer)
                    .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(item => item.Condition, StringComparer.Ordinal)
                    .ToImmutableArray(),
                _items.OrderBy(item => item.SourceFile, PathComparer)
                    .ThenBy(item => item.ItemType, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(item => item.Include ?? item.Update ?? item.Remove, StringComparer.Ordinal)
                    .ToImmutableArray(),
                _imports.OrderBy(item => item.SourceFile, PathComparer)
                    .ThenBy(item => item.ProjectExpression, StringComparer.Ordinal)
                    .ThenBy(item => item.Condition, StringComparer.Ordinal)
                    .ToImmutableArray(),
                targets,
                _diagnostics.ToImmutableArray());
        }

        private DotNetProjectConfigurationSnapshot BuildSnapshot(DotNetConfigurationEvidenceStatus status) =>
            new(
                _projectPath,
                _sdk,
                status,
                _properties.ToImmutableArray(),
                _items.ToImmutableArray(),
                _imports.ToImmutableArray(),
                diagnostics: _diagnostics.ToImmutableArray());

        private void DiscoverNearestDirectoryFiles()
        {
            var directory = Path.GetDirectoryName(_projectPath);
            while (!string.IsNullOrWhiteSpace(directory) && IsWithinWorkspace(directory, _workspaceRoot))
            {
                var props = Path.Combine(directory, "Directory.Build.props");
                var targets = Path.Combine(directory, "Directory.Build.targets");
                if (_directoryProps.Count == 0 && File.Exists(props))
                {
                    var safeProps = !HasReparsePoint(props);
                    _imports.Add(new DotNetProjectImportDeclaration(
                        "Directory.Build.props (nearest)",
                        null,
                        _projectPath,
                        safeProps ? DotNetConfigurationEvidenceStatus.Resolved : DotNetConfigurationEvidenceStatus.Unavailable,
                        safeProps ? props : null));
                    if (safeProps)
                        _directoryProps.Add(props);
                    else
                        AddDiagnostic("DotNetImportReparsePointRejected", "Directory.Build.props is reached through a reparse point and was not traversed.", props);
                }
                if (_directoryTargets.Count == 0 && File.Exists(targets))
                {
                    var safeTargets = !HasReparsePoint(targets);
                    _imports.Add(new DotNetProjectImportDeclaration(
                        "Directory.Build.targets (nearest)",
                        null,
                        _projectPath,
                        safeTargets ? DotNetConfigurationEvidenceStatus.Resolved : DotNetConfigurationEvidenceStatus.Unavailable,
                        safeTargets ? targets : null));
                    if (safeTargets)
                        _directoryTargets.Add(targets);
                    else
                        AddDiagnostic("DotNetImportReparsePointRejected", "Directory.Build.targets is reached through a reparse point and was not traversed.", targets);
                }

                if (PathComparer.Equals(directory, _workspaceRoot))
                    break;

                directory = Directory.GetParent(directory)?.FullName;
            }

        }

        private void ProcessFile(string? filePath, string? inheritedCondition, int depth, bool isRoot)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                return;

            var fullPath = Path.GetFullPath(filePath);
            if (!IsWithinWorkspace(fullPath, _workspaceRoot))
            {
                AddDiagnostic("DotNetImportOutsideWorkspace", "The configuration file is outside the governed workspace and was not traversed.", fullPath);
                return;
            }

            if (depth > MaximumImportDepth)
            {
                AddDiagnostic("DotNetImportDepthLimitExceeded", $"Import traversal exceeded depth {MaximumImportDepth}.", fullPath);
                return;
            }

            if (HasReparsePoint(fullPath))
            {
                AddDiagnostic("DotNetProjectPathReparsePointRejected", "Configuration files reached through reparse points are not traversed.", fullPath);
                return;
            }

            if (!_activeImports.Add(fullPath))
            {
                AddDiagnostic("DotNetImportCycleDetected", "A cyclic import was detected; recursive traversal stopped.", fullPath);
                return;
            }

            try
            {
                if (!TryLoadDocument(fullPath, out var document))
                    return;

                var root = document!.Root;
                if (root is null || !root.Name.LocalName.Equals("Project", StringComparison.Ordinal))
                {
                    AddDiagnostic("DotNetProjectXmlInvalidRoot", "The XML document does not have a Project root element.", fullPath);
                    return;
                }

                if (isRoot)
                    _sdk = root.Attribute("Sdk")?.Value?.Trim();

                foreach (var group in root.Elements().Where(element =>
                             element.Name.LocalName is "PropertyGroup" or "ItemGroup" or "Import" or "ImportGroup"))
                {
                    var groupCondition = CombineConditions(inheritedCondition, (string?)group.Attribute("Condition"));
                    if (group.Name.LocalName == "Import")
                    {
                        ProcessImport(group, fullPath, groupCondition, depth);
                        continue;
                    }

                    if (group.Name.LocalName == "ImportGroup")
                    {
                        foreach (var import in group.Elements().Where(element => element.Name.LocalName == "Import"))
                        {
                            ProcessImport(
                                import,
                                fullPath,
                                CombineConditions(groupCondition, (string?)import.Attribute("Condition")),
                                depth);
                        }
                        continue;
                    }

                    if (group.Name.LocalName == "PropertyGroup")
                    {
                        foreach (var property in group.Elements())
                        {
                            var value = property.Value;
                            _properties.Add(new DotNetProjectPropertyDeclaration(
                                property.Name.LocalName,
                                value,
                                CombineConditions(groupCondition, (string?)property.Attribute("Condition")),
                                fullPath));
                        }
                    }
                    else
                    {
                        foreach (var item in group.Elements())
                        {
                            var metadata = item.Elements().ToImmutableDictionary(
                                element => element.Name.LocalName,
                                element => element.Value,
                                StringComparer.OrdinalIgnoreCase);
                            _items.Add(new DotNetProjectItemDeclaration(
                                item.Name.LocalName,
                                (string?)item.Attribute("Include"),
                                (string?)item.Attribute("Update"),
                                (string?)item.Attribute("Remove"),
                                CombineConditions(groupCondition, (string?)item.Attribute("Condition")),
                                fullPath,
                                metadata));
                        }
                    }
                }
            }
            finally
            {
                _activeImports.Remove(fullPath);
            }
        }

        private void ProcessImport(XElement import, string sourceFile, string? condition, int depth)
        {
            _importCount++;
            var expression = (string?)import.Attribute("Project") ?? string.Empty;
            if (import.Attribute("Sdk") is not null)
            {
                _imports.Add(new DotNetProjectImportDeclaration(
                    string.IsNullOrWhiteSpace(expression) ? "<SDK import>" : expression,
                    condition,
                    sourceFile,
                    DotNetConfigurationEvidenceStatus.Unavailable));
                AddDiagnostic("DotNetSdkImportUnavailable", "SDK-qualified imports require SDK resolution and were not traversed.", sourceFile);
                return;
            }

            if (_importCount > MaximumImportsPerProject)
            {
                _imports.Add(new DotNetProjectImportDeclaration(
                    string.IsNullOrWhiteSpace(expression) ? "<missing>" : expression,
                    condition,
                    sourceFile,
                    DotNetConfigurationEvidenceStatus.Unavailable));
                AddDiagnostic("DotNetImportCountLimitExceeded", $"Import traversal exceeded {MaximumImportsPerProject} declarations.", sourceFile);
                return;
            }

            if (string.IsNullOrWhiteSpace(expression))
            {
                AddDiagnostic("DotNetImportExpressionMissing", "An Import element has no Project expression.", sourceFile);
                return;
            }

            var expanded = expression.Replace("$(MSBuildThisFileDirectory)", Path.GetDirectoryName(sourceFile) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            if (expanded.Contains("$(", StringComparison.Ordinal)
                || expanded.Contains("@(", StringComparison.Ordinal)
                || expanded.Contains("%(", StringComparison.Ordinal)
                || expanded.IndexOfAny(['*', '?']) >= 0)
            {
                _imports.Add(new DotNetProjectImportDeclaration(
                    expression, condition, sourceFile, DotNetConfigurationEvidenceStatus.Unavailable));
                AddDiagnostic("DotNetImportExpressionUnsupported", "The import contains a dynamic property, item or metadata expression, or wildcard and was not expanded.", sourceFile);
                return;
            }

            var resolved = Path.GetFullPath(Path.IsPathRooted(expanded)
                ? expanded
                : Path.Combine(Path.GetDirectoryName(sourceFile)!, expanded));
            if (!IsWithinWorkspace(resolved, _workspaceRoot))
            {
                _imports.Add(new DotNetProjectImportDeclaration(
                    expression, condition, sourceFile, DotNetConfigurationEvidenceStatus.Unavailable));
                AddDiagnostic("DotNetImportOutsideWorkspace", "The import resolves outside the governed workspace and was not traversed.", resolved);
                return;
            }

            if (!File.Exists(resolved))
            {
                _imports.Add(new DotNetProjectImportDeclaration(
                    expression, condition, sourceFile, DotNetConfigurationEvidenceStatus.Unavailable));
                AddDiagnostic("DotNetImportTargetUnavailable", "The literal import target does not exist.", resolved);
                return;
            }

            if (HasReparsePoint(resolved))
            {
                _imports.Add(new DotNetProjectImportDeclaration(
                    expression, condition, sourceFile, DotNetConfigurationEvidenceStatus.Unavailable));
                AddDiagnostic("DotNetImportReparsePointRejected", "The import target or one of its parent directories is a reparse point and was not traversed.", resolved);
                return;
            }

            _imports.Add(new DotNetProjectImportDeclaration(
                expression, condition, sourceFile, DotNetConfigurationEvidenceStatus.Resolved, resolved));
            ProcessFile(resolved, condition, depth + 1, isRoot: false);
        }

        private bool HasReparsePoint(string path)
        {
            var relativePath = Path.GetRelativePath(_workspaceRoot, path);
            var currentPath = _workspaceRoot;

            foreach (var segment in relativePath.Split(
                         [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                         StringSplitOptions.RemoveEmptyEntries))
            {
                currentPath = Path.Combine(currentPath, segment);
                try
                {
                    if ((File.GetAttributes(currentPath) & FileAttributes.ReparsePoint) != 0)
                        return true;
                }
                catch (FileNotFoundException)
                {
                    return false;
                }
                catch (DirectoryNotFoundException)
                {
                    return false;
                }
                catch (Exception exception) when (
                    exception is IOException or UnauthorizedAccessException)
                {
                    return true;
                }
            }

            return false;
        }

        private bool TryLoadDocument(string path, out XDocument? document)
        {
            document = null;
            try
            {
                var info = new FileInfo(path);
                if (info.Length <= 0 || info.Length > MaximumXmlFileBytes
                    || _totalBytes + info.Length > MaximumTotalBytesPerProject)
                {
                    AddDiagnostic("DotNetProjectXmlSizeLimitExceeded", "The XML file or cumulative project configuration exceeds the configured byte limit.", path);
                    return false;
                }

                _totalBytes += info.Length;
                var settings = new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null,
                    MaxCharactersInDocument = MaximumXmlCharacters,
                    MaxCharactersFromEntities = 0,
                    IgnoreComments = false,
                    IgnoreWhitespace = false,
                    CloseInput = true
                };

                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                using var reader = XmlReader.Create(stream, settings);
                document = XDocument.Load(reader, LoadOptions.None);
                return true;
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or XmlException
                    or System.Security.SecurityException)
            {
                AddDiagnostic("DotNetProjectXmlUnavailable", "The project configuration XML could not be read safely.", path, exception.GetType().Name);
                return false;
            }
        }

        private void AddDiagnostic(string code, string message, string target, string? exceptionType = null) =>
            _diagnostics.Add(new AnalysisDiagnostic
            {
                Code = code,
                Component = nameof(DotNetProjectConfigurationDiscoverer),
                Source = "dotnet-project-discovery",
                Language = "C#",
                ProjectPath = _projectPath,
                Target = target,
                Message = message,
                ExceptionType = exceptionType,
                AffectsCoverage = true
            });

        private static string? CombineConditions(string? inherited, string? local)
        {
            if (string.IsNullOrWhiteSpace(inherited))
                return string.IsNullOrWhiteSpace(local) ? null : local.Trim();
            if (string.IsNullOrWhiteSpace(local))
                return inherited.Trim();
            return $"({inherited.Trim()}) AND ({local.Trim()})";
        }

        private static IEnumerable<string> SplitLiteralFrameworks(string value)
        {
            if (value.Contains("$(", StringComparison.Ordinal)
                || value.Contains("@(", StringComparison.Ordinal)
                || value.Contains("%(", StringComparison.Ordinal))
                yield break;

            foreach (var framework in value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (framework.Length <= 128
                    && framework.Any(char.IsDigit)
                    && framework.All(character => char.IsLetterOrDigit(character) || character is '.' or '-' or '_'))
                    yield return framework;
            }
        }
    }
}
