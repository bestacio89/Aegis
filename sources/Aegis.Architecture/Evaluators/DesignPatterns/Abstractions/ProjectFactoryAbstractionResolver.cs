using System.Text.RegularExpressions;
using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Evaluators.DesignPatterns.Abstractions;

/// <summary>
/// Resolves Factory abstraction declarations through the detected production
/// project-reference graph. This is source-level structural evidence, not
/// compiler binding or proof that the projects build.
/// </summary>
internal sealed class ProjectFactoryAbstractionResolver
{
    private static readonly Regex InterfaceDeclarationRegex = new(
        @"\b(?<partial>partial\s+)?interface\s+(?<name>I[A-Za-z_$][A-Za-z0-9_$]*Factory)\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex PythonProtocolDeclarationRegex = new(
        @"^[ \t]*class[ \t]+(?<name>I[A-Za-z_][A-Za-z0-9_]*Factory)\b[^:]*\bProtocol\b[^:]*:",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.Multiline);

    private static readonly Regex CSharpNamespaceRegex = new(
        @"\bnamespace\s+(?<name>[A-Za-z_][A-Za-z0-9_.]*)\s*[;{]",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex JavaPackageRegex = new(
        @"\bpackage\s+(?<name>[A-Za-z_][A-Za-z0-9_.]*)\s*;",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex TypeScriptNamespaceRegex = new(
        @"\bnamespace\s+(?<name>[A-Za-z_][A-Za-z0-9_.]*)\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly ProjectArchitectureContext _context;
    private readonly StringComparer _pathComparer;
    private readonly bool _discoveryComplete;
    private readonly Dictionary<string, List<InterfaceDeclaration>> _declarations =
        new(StringComparer.Ordinal);

    public ProjectFactoryAbstractionResolver(
        ProjectArchitectureContext context,
        IReadOnlyDictionary<string, (string Source, string Sanitized, string Language, string ProjectPath)> documents,
        bool discoveryComplete,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(documents);

        _context = context;
        _pathComparer = OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;
        _discoveryComplete = discoveryComplete;

        foreach (var document in documents.OrderBy(
                     item => item.Key,
                     _pathComparer))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var language = document.Value.Language;
            var declarationRegex = language == "Python"
                ? PythonProtocolDeclarationRegex
                : InterfaceDeclarationRegex;

            foreach (Match match in declarationRegex.Matches(document.Value.Sanitized))
            {
                cancellationToken.ThrowIfCancellationRequested();

                var name = match.Groups["name"].Value;
                var lineNumber = GetLineNumber(
                    document.Value.Sanitized,
                    match.Index);
                var namespaceName = ResolveNamespace(
                    document.Value.Sanitized,
                    language,
                    document.Value.ProjectPath,
                    document.Key);
                var declaration = new InterfaceDeclaration(
                    name,
                    language,
                    NormalizePath(document.Value.ProjectPath),
                    NormalizePath(document.Key),
                    namespaceName,
                    language == "C#" && match.Groups["partial"].Success,
                    lineNumber,
                    GetSourceLine(document.Value.Source, lineNumber));

                var key = BuildKey(language, name);
                if (!_declarations.TryGetValue(key, out var declarations))
                {
                    declarations = [];
                    _declarations.Add(key, declarations);
                }

                declarations.Add(declaration);
            }
        }
    }

    public Resolution Resolve(
        string candidateProjectPath,
        string expectedInterface,
        string language,
        bool hasExplicitImplementationRelationship,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var declarations = _declarations.GetValueOrDefault(
            BuildKey(language, expectedInterface)) ?? [];

        var reachableProjects = GetReachableProjects(
            candidateProjectPath,
            cancellationToken);

        var reachableDeclarations = declarations
            .Where(declaration => reachableProjects.Contains(declaration.ProjectPath))
            .ToArray();

        if (reachableDeclarations.Length > 0)
        {
            var logicalDeclarations = CollapsePartialDeclarations(
                reachableDeclarations);

            if (logicalDeclarations.Count != 1)
            {
                return Resolution.Incomplete(
                    ResolutionStatus.Ambiguous,
                    "Multiple reachable Factory abstraction declarations match the expected interface.");
            }

            if (!_discoveryComplete)
            {
                return Resolution.Incomplete(
                    ResolutionStatus.Unresolved,
                    "A matching declaration was found, but incomplete source discovery prevents confirming uniqueness across the reachable project graph.");
            }

            var declaration = logicalDeclarations[0];
            if (!hasExplicitImplementationRelationship)
            {
                return new Resolution(
                    ResolutionStatus.NoImplementationRelationship,
                    declaration,
                    "No matching abstraction implementation relationship was declared; the abstraction is reachable, but the Factory declaration does not explicitly implement it.");
            }

            return new Resolution(
                ResolutionStatus.Resolved,
                declaration,
                "The Factory explicitly implements one matching abstraction declared in its production project-reference graph.");
        }

        if (declarations.Count > 0)
        {
            var declarationEvidence = declarations
                .OrderBy(declaration => declaration.FilePath, _pathComparer)
                .First();

            if (!_discoveryComplete)
            {
                return new Resolution(
                    ResolutionStatus.Unresolved,
                    declarationEvidence,
                    "A matching declaration exists outside the eligible graph, but incomplete source discovery prevents ruling out a reachable declaration.");
            }

            return new Resolution(
                ResolutionStatus.DeclaredInUnreachableProject,
                declarationEvidence,
                "A matching abstraction declaration exists, but only outside the eligible production project-reference graph.");
        }

        if (hasExplicitImplementationRelationship)
        {
            return Resolution.Incomplete(
                ResolutionStatus.Unresolved,
                "The Factory names the expected abstraction, but no matching source declaration was discovered; the type may be external or otherwise unresolved.");
        }

        if (_discoveryComplete)
        {
            return new Resolution(
                ResolutionStatus.NoDeclaration,
                null,
                "No matching abstraction declaration or explicit implementation relationship was found in the completely discovered source set.");
        }

        return Resolution.Incomplete(
            ResolutionStatus.Unresolved,
            "Source discovery was incomplete; absence of a matching abstraction cannot be established.");
    }

    private IReadOnlyList<InterfaceDeclaration> CollapsePartialDeclarations(
        IReadOnlyCollection<InterfaceDeclaration> declarations)
    {
        var moduleGroups = declarations
            .GroupBy(declaration => declaration.ProjectPath, _pathComparer)
            .ToArray();

        if (moduleGroups.Length != 1)
            return [];

        var typeGroups = moduleGroups[0]
            .GroupBy(
                declaration => $"{declaration.Namespace}|{declaration.Name}",
                StringComparer.Ordinal)
            .ToArray();

        if (typeGroups.Length != 1)
            return [];

        var group = typeGroups[0].ToArray();
        if (group.Length == 1)
            return [group[0]];

        if (group.All(declaration =>
                declaration.Language == "C#"
                && declaration.IsPartial))
        {
            return [group
                .OrderBy(declaration => declaration.FilePath, _pathComparer)
                .First()];
        }

        return [];
    }

    private HashSet<string> GetReachableProjects(
        string candidateProjectPath,
        CancellationToken cancellationToken)
    {
        var start = NormalizePath(candidateProjectPath);
        var reachable = new HashSet<string>(_pathComparer) { start };
        var pending = new Queue<string>();
        pending.Enqueue(start);

        var productionReferences = _context.ProductionDependencies
            .Where(dependency => string.Equals(
                dependency.DependencyType,
                "ProjectReference",
                StringComparison.OrdinalIgnoreCase))
            .ToArray();

        while (pending.TryDequeue(out var current))
        {
            cancellationToken.ThrowIfCancellationRequested();

            foreach (var dependency in productionReferences)
            {
                if (string.IsNullOrWhiteSpace(dependency.SourceProjectPath)
                    || string.IsNullOrWhiteSpace(dependency.TargetProjectPath))
                {
                    continue;
                }

                var source = NormalizePath(dependency.SourceProjectPath);
                if (!_pathComparer.Equals(source, current))
                    continue;

                var target = NormalizePath(dependency.TargetProjectPath);
                if (reachable.Add(target))
                    pending.Enqueue(target);
            }
        }

        return reachable;
    }

    private static string ResolveNamespace(
        string source,
        string language,
        string projectPath,
        string filePath)
    {
        var regex = language switch
        {
            "C#" => CSharpNamespaceRegex,
            "Java" => JavaPackageRegex,
            "TypeScript" => TypeScriptNamespaceRegex,
            _ => null
        };

        if (regex is not null)
        {
            var matches = regex.Matches(source);
            if (matches.Count == 1)
                return matches[0].Groups["name"].Value;

            if (matches.Count > 1)
                return string.Empty;
        }

        if (language == "Python")
        {
            var relativePath = Path.GetRelativePath(projectPath, filePath);
            var extension = Path.GetExtension(relativePath) ?? string.Empty;
            var modulePath = extension.Length == 0
                ? relativePath
                : relativePath[..^extension.Length];

            return modulePath
                .Replace(Path.DirectorySeparatorChar, '.')
                .Replace(Path.AltDirectorySeparatorChar, '.');
        }

        return string.Empty;
    }

    private string NormalizePath(string path) =>
        Path.GetFullPath(path).TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar);

    private static string BuildKey(string language, string name) =>
        $"{language}|{name}";

    private static int GetLineNumber(string content, int position)
    {
        var lineNumber = 1;
        for (var index = 0; index < position && index < content.Length; index++)
        {
            if (content[index] == '\n')
                lineNumber++;
        }

        return lineNumber;
    }

    private static string GetSourceLine(string content, int lineNumber)
    {
        var lines = content.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n');

        return lineNumber > 0 && lineNumber <= lines.Length
            ? lines[lineNumber - 1].Trim()
            : string.Empty;
    }

    internal enum ResolutionStatus
    {
        Resolved,
        NoImplementationRelationship,
        NoDeclaration,
        Ambiguous,
        DeclaredInUnreachableProject,
        Unresolved
    }

    internal sealed record InterfaceDeclaration(
        string Name,
        string Language,
        string ProjectPath,
        string FilePath,
        string Namespace,
        bool IsPartial,
        int LineNumber,
        string SourceLine);

    internal sealed record Resolution(
        ResolutionStatus Status,
        InterfaceDeclaration? Declaration,
        string Reason)
    {
        public bool IsComplete =>
            Status is ResolutionStatus.Resolved
                or ResolutionStatus.NoImplementationRelationship
                or ResolutionStatus.NoDeclaration;

        public static Resolution Incomplete(
            ResolutionStatus status,
            string reason) =>
            new(status, null, reason);
    }
}
