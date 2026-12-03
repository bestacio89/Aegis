using Aegis.Shared.Architecture.Models;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Aegis.Architecture.Evaluators.DesignPatterns.Abstractions;

/// <summary>
/// Resolves explicit C# interface base declarations against source declarations
/// reachable through detected project references. This is syntax evidence, not
/// compiler binding or proof that the project builds.
/// </summary>
internal sealed class ProjectInterfaceResolver
{
    private readonly ProjectArchitectureContext _context;
    private readonly StringComparer _pathComparer;
    private readonly Dictionary<string, ParsedSource> _sources;
    private readonly Dictionary<string, List<TypeDeclaration>> _declarations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _globalUsingsByProject =
        new(OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal);

    public ProjectInterfaceResolver(
        ProjectArchitectureContext context,
        IReadOnlyDictionary<string, (string Source, string ProjectScopePath)> documents,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(documents);

        _context = context;
        _pathComparer = OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;
        _sources = new Dictionary<string, ParsedSource>(_pathComparer);

        var options = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Latest);
        foreach (var document in documents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!string.Equals(Path.GetExtension(document.Key), ".cs", StringComparison.OrdinalIgnoreCase))
                continue;

            var filePath = NormalizePath(document.Key);
            var source = new ParsedSource(
                filePath,
                NormalizePath(document.Value.ProjectScopePath),
                document.Value.Source,
                CSharpSyntaxTree.ParseText(
                    document.Value.Source,
                    options,
                    filePath,
                    cancellationToken: cancellationToken).GetCompilationUnitRoot(cancellationToken),
                false);

            var tree = source.Root.SyntaxTree;
            source = source with
            {
                HasSyntaxErrors = tree.GetDiagnostics(cancellationToken)
                    .Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            };

            _sources.Add(filePath, source);
            IndexDeclarations(source);
            IndexGlobalUsings(source);
        }
    }

    public Resolution Resolve(
        string filePath,
        int classIdentifierPosition,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_sources.TryGetValue(NormalizePath(filePath), out var source)
            || source.HasSyntaxErrors)
        {
            return Resolution.Incomplete(
                ResolutionStatus.Unresolved,
                "The repository declaration could not be resolved from a complete C# syntax tree.");
        }

        var repositoryClass = source.Root.DescendantNodes()
            .OfType<ClassDeclarationSyntax>()
            .FirstOrDefault(declaration => declaration.Identifier.SpanStart == classIdentifierPosition);

        if (repositoryClass is null)
        {
            return Resolution.Incomplete(
                ResolutionStatus.Unresolved,
                "The repository candidate did not map to a C# class declaration.");
        }

        if (repositoryClass.BaseList is null || repositoryClass.BaseList.Types.Count == 0)
        {
            return Resolution.NoDeclaration(
                "The repository class declares no direct base types or interfaces.");
        }

        var reachableProjects = GetReachableProjects(source.ModulePath);
        var baseResolutions = repositoryClass.BaseList.Types
            .Select(baseType => ResolveBaseType(
                baseType.Type,
                source,
                repositoryClass,
                reachableProjects))
            .ToArray();

        var resolved = baseResolutions
            .Where(result => result.Status == ResolutionStatus.Resolved)
            .GroupBy(result => $"{result.ModulePath}|{result.InterfaceName}|{result.GenericArity}", StringComparer.Ordinal)
            .Select(group => group.First())
            .ToArray();

        if (resolved.Length == 1)
            return resolved[0];

        if (resolved.Length > 1 || baseResolutions.Any(result => result.Status == ResolutionStatus.Ambiguous))
        {
            return Resolution.Incomplete(
                ResolutionStatus.Ambiguous,
                "Multiple reachable interface declarations match the repository base list.");
        }

        if (baseResolutions.Any(result => result.Status == ResolutionStatus.DeclaredInUnreachableProject))
        {
            return Resolution.Incomplete(
                ResolutionStatus.DeclaredInUnreachableProject,
                "A matching declaration exists outside the eligible project-reference graph.");
        }

        if (baseResolutions.Any(result => result.Status == ResolutionStatus.BaseClass))
        {
            return Resolution.Incomplete(
                ResolutionStatus.BaseClass,
                "The repository inherits from a declared class; inherited interface implementation is not inferred.");
        }

        return Resolution.Incomplete(
            ResolutionStatus.Unresolved,
            "The declared base type could not be matched to a reachable project interface declaration.");
    }

    private Resolution ResolveBaseType(
        TypeSyntax baseType,
        ParsedSource source,
        ClassDeclarationSyntax repositoryClass,
        IReadOnlySet<string> reachableProjects)
    {
        var simpleName = baseType switch
        {
            QualifiedNameSyntax qualified => qualified.Right,
            AliasQualifiedNameSyntax aliasQualified => aliasQualified.Name,
            SimpleNameSyntax simple => simple,
            _ => null
        };

        if (simpleName is null)
        {
            return Resolution.Incomplete(
                ResolutionStatus.Unresolved,
                "The base type syntax is not a supported named type.");
        }

        var name = simpleName.Identifier.ValueText;
        var arity = simpleName is GenericNameSyntax generic
            ? generic.TypeArgumentList.Arguments.Count
            : 0;
        var candidates = GetCandidateNames(baseType, name, source, repositoryClass);

        var declarations = candidates
            .SelectMany(candidate => _declarations.GetValueOrDefault(BuildKey(candidate, arity)) ?? [])
            .Distinct()
            .ToArray();

        var interfaces = declarations.Where(declaration => declaration.IsInterface).ToArray();
        var reachableInterfaces = interfaces
            .Where(declaration => reachableProjects.Contains(declaration.Source.ModulePath))
            .ToArray();

        if (reachableInterfaces.Length > 0)
        {
            var logicalInterfaces = CollapsePartialDeclarations(reachableInterfaces);
            if (logicalInterfaces.Count != 1)
            {
                return Resolution.Incomplete(
                    ResolutionStatus.Ambiguous,
                    $"Interface '{name}' has multiple reachable declarations.");
            }

            var declaration = logicalInterfaces[0];
            if (declaration.Source.HasSyntaxErrors)
            {
                return Resolution.Incomplete(
                    ResolutionStatus.Unresolved,
                    $"Interface '{name}' is declared in a source file with syntax errors.");
            }

            return new Resolution(
                ResolutionStatus.Resolved,
                declaration.Name,
                declaration.Source.FilePath,
                declaration.LineNumber,
                declaration.SourceLine,
                declaration.Source.ModulePath,
                declaration.GenericArity,
                $"The class explicitly declares interface '{declaration.Name}' in a reachable project.");
        }

        if (interfaces.Length > 0)
        {
            return Resolution.Incomplete(
                ResolutionStatus.DeclaredInUnreachableProject,
                $"Interface '{name}' is declared only outside the eligible project-reference graph.");
        }

        if (declarations.Any(declaration =>
                !declaration.IsInterface
                && reachableProjects.Contains(declaration.Source.ModulePath)))
        {
            return Resolution.Incomplete(
                ResolutionStatus.BaseClass,
                $"Base type '{name}' resolves to a class declaration, not an interface.");
        }

        if (declarations.Any(declaration => !declaration.IsInterface))
        {
            return Resolution.Incomplete(
                ResolutionStatus.DeclaredInUnreachableProject,
                $"Base class '{name}' is declared outside the eligible project-reference graph.");
        }

        return Resolution.Incomplete(
            ResolutionStatus.Unresolved,
            $"No reachable source interface declaration was found for base type '{name}'.");
    }

    private IReadOnlyCollection<string> GetCandidateNames(
        TypeSyntax baseType,
        string name,
        ParsedSource source,
        ClassDeclarationSyntax repositoryClass)
    {
        var candidates = new HashSet<string>(StringComparer.Ordinal);
        var typeName = name;

        if (baseType is AliasQualifiedNameSyntax aliasQualified)
        {
            if (aliasQualified.Alias.Identifier.ValueText == "global")
                candidates.Add(typeName);

            return candidates;
        }

        if (baseType is QualifiedNameSyntax qualified)
        {
            var qualifier = qualified.Left.ToString()
                .Replace("global::", string.Empty, StringComparison.Ordinal);
            candidates.Add($"{qualifier}.{typeName}");

            var currentNamespace = GetNamespaceName(repositoryClass);
            if (!string.IsNullOrWhiteSpace(currentNamespace))
                candidates.Add($"{currentNamespace}.{qualifier}.{typeName}");

            return candidates;
        }

        var namespaceName = GetNamespaceName(repositoryClass);
        if (!string.IsNullOrWhiteSpace(namespaceName))
            candidates.Add($"{namespaceName}.{typeName}");

        foreach (var usingNamespace in GetUsingNamespaces(source, repositoryClass))
            candidates.Add($"{usingNamespace}.{typeName}");

        candidates.Add(typeName);
        return candidates;
    }

    private IEnumerable<string> GetUsingNamespaces(
        ParsedSource source,
        ClassDeclarationSyntax declaration)
    {
        if (_globalUsingsByProject.TryGetValue(source.ModulePath, out var globalUsings))
        {
            foreach (var globalUsing in globalUsings)
                yield return globalUsing;
        }

        foreach (var directive in GetScopedUsings(source, declaration))
        {
            // Alias and static imports are intentionally not guessed. Their use
            // remains unresolved until a dedicated binding rule is introduced.
            if (directive.Alias is not null
                || directive.StaticKeyword != default
                || directive.Name is null)
            {
                continue;
            }

            yield return directive.Name.ToString().Replace("global::", string.Empty, StringComparison.Ordinal);
        }
    }

    private static IEnumerable<UsingDirectiveSyntax> GetScopedUsings(
        ParsedSource source,
        ClassDeclarationSyntax declaration)
    {
        foreach (var directive in source.Root.Usings)
            yield return directive;

        foreach (var namespaceDeclaration in declaration.Ancestors().OfType<BaseNamespaceDeclarationSyntax>())
        {
            foreach (var directive in namespaceDeclaration.Usings)
                yield return directive;
        }
    }

    private void IndexGlobalUsings(ParsedSource source)
    {
        foreach (var directive in source.Root.Usings.Where(item => item.GlobalKeyword != default))
        {
            if (directive.Alias is not null
                || directive.StaticKeyword != default
                || directive.Name is null)
            {
                continue;
            }

            if (!_globalUsingsByProject.TryGetValue(source.ModulePath, out var namespaces))
            {
                namespaces = new HashSet<string>(StringComparer.Ordinal);
                _globalUsingsByProject.Add(source.ModulePath, namespaces);
            }

            namespaces.Add(
                directive.Name.ToString().Replace("global::", string.Empty, StringComparison.Ordinal));
        }
    }

    private void IndexDeclarations(ParsedSource source)
    {
        foreach (var declaration in source.Root.DescendantNodes().OfType<InterfaceDeclarationSyntax>())
        {
            if (declaration.Ancestors().OfType<TypeDeclarationSyntax>().Any())
                continue;

            AddDeclaration(
                source,
                declaration,
                true,
                declaration.Modifiers.Any(SyntaxKind.PartialKeyword));
        }

        foreach (var declaration in source.Root.DescendantNodes().OfType<ClassDeclarationSyntax>())
        {
            if (declaration.Ancestors().OfType<TypeDeclarationSyntax>().Any())
                continue;

            AddDeclaration(
                source,
                declaration,
                false,
                declaration.Modifiers.Any(SyntaxKind.PartialKeyword));
        }
    }

    private void AddDeclaration(
        ParsedSource source,
        TypeDeclarationSyntax declaration,
        bool isInterface,
        bool isPartial)
    {
        var name = declaration.Identifier.ValueText;
        var namespaceName = GetNamespaceName(declaration);
        var fullName = string.IsNullOrWhiteSpace(namespaceName)
            ? name
            : $"{namespaceName}.{name}";
        var arity = declaration.TypeParameterList?.Parameters.Count ?? 0;
        var key = BuildKey(fullName, arity);

        if (!_declarations.TryGetValue(key, out var declarations))
        {
            declarations = [];
            _declarations.Add(key, declarations);
        }

        var line = declaration.Identifier.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
        declarations.Add(new TypeDeclaration(
            source,
            name,
            arity,
            isInterface,
            isPartial,
            line,
            GetSourceLine(source.Source, line)));
    }

    private static IReadOnlyList<TypeDeclaration> CollapsePartialDeclarations(
        IReadOnlyCollection<TypeDeclaration> declarations)
    {
        var logical = new List<TypeDeclaration>();
        var comparer = OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

        foreach (var group in declarations.GroupBy(item => item.Source.ModulePath, comparer))
        {
            var items = group.ToArray();
            if (items.Length > 1 && items.All(item => item.IsPartial))
            {
                logical.Add(items.OrderBy(item => item.Source.FilePath, StringComparer.Ordinal).First());
            }
            else
            {
                logical.AddRange(items);
            }
        }

        return logical;
    }

    private HashSet<string> GetReachableProjects(string sourceProjectPath)
    {
        var reachable = new HashSet<string>(_pathComparer) { sourceProjectPath };
        var sourceIsTest = _context.Modules.Any(module =>
            !string.IsNullOrWhiteSpace(module.Path)
            && PathsEqual(module.Path, sourceProjectPath)
            && (module.IsTestProject
                || module.IsTestSupport
                || string.Equals(module.Type, "Test", StringComparison.OrdinalIgnoreCase)
                || string.Equals(module.Type, "TestSupport", StringComparison.OrdinalIgnoreCase)
                || string.Equals(module.ProjectKind, "Test", StringComparison.OrdinalIgnoreCase)
                || string.Equals(module.ProjectKind, "TestSupport", StringComparison.OrdinalIgnoreCase)));
        var eligibleScope = sourceIsTest ? "Test" : "Production";
        var pending = new Queue<string>();
        pending.Enqueue(sourceProjectPath);

        while (pending.TryDequeue(out var current))
        {
            foreach (var dependency in _context.Dependencies.Where(item =>
                         string.Equals(item.DependencyType, "ProjectReference", StringComparison.OrdinalIgnoreCase)
                         && string.Equals(item.Scope, eligibleScope, StringComparison.OrdinalIgnoreCase)
                         && !string.IsNullOrWhiteSpace(item.SourceProjectPath)
                         && !string.IsNullOrWhiteSpace(item.TargetProjectPath)
                         && PathsEqual(item.SourceProjectPath, current)))
            {
                var target = NormalizePath(dependency.TargetProjectPath);
                if (reachable.Add(target))
                    pending.Enqueue(target);
            }
        }

        return reachable;
    }

    private static string GetNamespaceName(SyntaxNode declaration) =>
        string.Join(
            ".",
            declaration.Ancestors()
                .OfType<BaseNamespaceDeclarationSyntax>()
                .Reverse()
                .Select(item => item.Name.ToString()));

    private static string BuildKey(string fullName, int arity) => $"{fullName}|{arity}";

    private static string NormalizePath(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private bool PathsEqual(string left, string right) =>
        _pathComparer.Equals(NormalizePath(left), NormalizePath(right));

    private static string GetSourceLine(string source, int lineNumber)
    {
        var lines = source.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n');

        return lineNumber > 0 && lineNumber <= lines.Length
            ? lines[lineNumber - 1].Trim()
            : string.Empty;
    }

    internal enum ResolutionStatus
    {
        Resolved,
        NoDeclaration,
        BaseClass,
        Ambiguous,
        DeclaredInUnreachableProject,
        Unresolved
    }

    internal sealed record Resolution(
        ResolutionStatus Status,
        string? InterfaceName,
        string? FilePath,
        int? LineNumber,
        string? SourceLine,
        string? ModulePath,
        int GenericArity,
        string Reason)
    {
        public static Resolution NoDeclaration(string reason) =>
            new(ResolutionStatus.NoDeclaration, null, null, null, null, null, 0, reason);

        public static Resolution Incomplete(ResolutionStatus status, string reason) =>
            new(status, null, null, null, null, null, 0, reason);
    }

    private sealed record ParsedSource(
        string FilePath,
        string ModulePath,
        string Source,
        CompilationUnitSyntax Root,
        bool HasSyntaxErrors);

    private sealed record TypeDeclaration(
        ParsedSource Source,
        string Name,
        int GenericArity,
        bool IsInterface,
        bool IsPartial,
        int LineNumber,
        string SourceLine);
}
