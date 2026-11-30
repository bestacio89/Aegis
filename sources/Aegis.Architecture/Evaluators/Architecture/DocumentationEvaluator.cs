using Aegis.Architecture.Diagnostics;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Aegis.Shared.Diagnostics;
using Franz.Common.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aegis.Architecture.Evaluators.Architecture;

/// <summary>
/// Measures public API documentation coverage from language-native documentation
/// association evidence attached to semantic declaration identities.
/// </summary>
public sealed class DocumentationEvaluator :
    BaseArchitectureEvaluator,
    IScopedDependency
{
    private static readonly HashSet<SemanticDeclarationRole> ApiDeclarationRoles =
    [
        SemanticDeclarationRole.Type,
        SemanticDeclarationRole.Class,
        SemanticDeclarationRole.Interface,
        SemanticDeclarationRole.Record,
        SemanticDeclarationRole.Enum,
        SemanticDeclarationRole.Annotation,
        SemanticDeclarationRole.Delegate,
        SemanticDeclarationRole.Function,
        SemanticDeclarationRole.Method,
        SemanticDeclarationRole.Constructor,
        SemanticDeclarationRole.Event,
        SemanticDeclarationRole.Field,
        SemanticDeclarationRole.Property,
        SemanticDeclarationRole.Accessor,
        SemanticDeclarationRole.RecordComponent,
        SemanticDeclarationRole.Constant,
        SemanticDeclarationRole.EnumMember,
        SemanticDeclarationRole.TypeAlias,
        SemanticDeclarationRole.Extension,
        SemanticDeclarationRole.Other
    ];

    private static readonly HashSet<SemanticDeclarationRole> AccessibilityContainerRoles =
    [
        SemanticDeclarationRole.Type,
        SemanticDeclarationRole.Class,
        SemanticDeclarationRole.Interface,
        SemanticDeclarationRole.Record,
        SemanticDeclarationRole.Enum,
        SemanticDeclarationRole.Annotation,
        SemanticDeclarationRole.Delegate
    ];

    private static readonly HashSet<SemanticDeclarationRole> NonApiContainerRoles =
    [
        SemanticDeclarationRole.Method,
        SemanticDeclarationRole.Function,
        SemanticDeclarationRole.Constructor,
        SemanticDeclarationRole.Accessor,
        SemanticDeclarationRole.Property,
        SemanticDeclarationRole.Accessor,
        SemanticDeclarationRole.Event,
        SemanticDeclarationRole.Field,
        SemanticDeclarationRole.LocalVariable,
        SemanticDeclarationRole.Parameter
    ];

    private static readonly HashSet<string> SupportedLanguageNames =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "C#",
            "Java",
            "Kotlin",
            "TypeScript",
            "JavaScript",
            "Python"
        };

    public override string Name => "DocumentationEvaluator";

    public override string[] SupportedLanguages =>
    [
        "C#",
        "Java",
        "Kotlin",
        "TypeScript",
        "JavaScript",
        "Python"
    ];

    public override string[] SupportedFrameworks => ["*"];

    public DocumentationEvaluator(ILogger<DocumentationEvaluator> logger)
        : base(logger)
    {
    }

    protected override Task<IEnumerable<ArchitectureEvaluatorResult>> EvaluateCoreAsync(
        string projectPath,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        if (Context is null)
            return Task.FromResult<IEnumerable<ArchitectureEvaluatorResult>>([]);

        var semanticRuns = Context.SemanticAnalysisRuns ?? [];
        var symbolIndex = Context.SemanticSymbolIndex
            ?? SemanticSymbolIndex.Create(semanticRuns);
        var scopes = BuildProjectScopes(projectPath, semanticRuns);
        var results = new List<ArchitectureEvaluatorResult>(scopes.Count);

        foreach (var scope in scopes)
        {
            token.ThrowIfCancellationRequested();

            var incompleteReasons = new List<string>();
            var languages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var knownDeclarations = new Dictionary<SemanticSymbolIdentity, DeclarationDocumentationState>(
                SemanticSymbolIdentity.Comparer);

            ValidateScopeRuns(scope, incompleteReasons, languages);

            var scopeRunSet = scope.Runs.ToHashSet();
            var occurrences = symbolIndex.Occurrences
                .Where(occurrence => scopeRunSet.Contains(occurrence.Run))
                .Where(occurrence => PathEquals(
                    occurrence.OwnerProjectPath,
                    scope.Path))
                .ToArray();

            foreach (var occurrence in occurrences)
            {
                token.ThrowIfCancellationRequested();

                var symbol = occurrence.Symbol;
                if (symbol.Origin != SemanticSymbolOrigin.Source || symbol.IsTestCode)
                    continue;

                if (symbol.DeclarationRole == SemanticDeclarationRole.Accessor
                    && IsAccessorRepresentedByProperty(occurrence))
                {
                    continue;
                }

                if (!ApiDeclarationRoles.Contains(symbol.DeclarationRole))
                {
                    if (symbol.DeclarationRole == SemanticDeclarationRole.Unknown
                        && symbol.EffectiveAccessibility is SemanticAccessibility.Public
                            or SemanticAccessibility.Protected
                            or SemanticAccessibility.Unknown
                            or SemanticAccessibility.Restricted
                            or SemanticAccessibility.NotApplicable)
                    {
                        incompleteReasons.Add(
                            $"Declaration '{symbol.QualifiedName}' has no normalized declaration role.");
                    }

                    continue;
                }

                if (symbol.EvidenceResolutionStatus is not (
                    SemanticEvidenceResolutionStatus.Declared
                    or SemanticEvidenceResolutionStatus.Resolved))
                {
                    incompleteReasons.Add(
                        $"Declaration '{symbol.QualifiedName}' has {symbol.EvidenceResolutionStatus} identity evidence.");
                    continue;
                }

                var accessibility = ResolveEffectiveApiAccessibility(occurrence, incompleteReasons);
                if (accessibility == ApiAccessibility.NotPublic)
                    continue;
                if (accessibility == ApiAccessibility.Incomplete)
                    continue;

                if (occurrence.Identity is null)
                {
                    incompleteReasons.Add(
                        $"Declaration '{symbol.QualifiedName}' has no canonical project-owned identity.");
                    continue;
                }

                var documentation = ResolveDocumentationAssociation(occurrence);
                if (documentation.Association == DocumentationAssociation.Incomplete)
                {
                    incompleteReasons.Add(
                        $"Documentation association for '{symbol.QualifiedName}' is unavailable or ambiguous.");
                    continue;
                }

                var filePath = documentation.FilePath ?? symbol.FilePath;
                if (!TryNormalizeSourcePath(filePath, out var normalizedFilePath))
                {
                    incompleteReasons.Add(
                        $"Source location for '{symbol.QualifiedName}' is missing or is not a fully qualified path.");
                    continue;
                }

                var sourceLine = documentation.StartLine ?? symbol.StartLine;
                if (sourceLine is null or <= 0)
                {
                    incompleteReasons.Add(
                        $"Source line for '{symbol.QualifiedName}' is unavailable.");
                    continue;
                }

                var declarationState = new DeclarationDocumentationState(
                    documentation.Association,
                    occurrence.Language,
                    symbol.QualifiedName,
                    normalizedFilePath,
                    sourceLine);

                if (knownDeclarations.TryGetValue(occurrence.Identity, out var existing))
                    knownDeclarations[occurrence.Identity] = existing.Merge(declarationState);
                else
                    knownDeclarations.Add(occurrence.Identity, declarationState);
            }

            var isComplete = incompleteReasons.Count == 0;
            if (!isComplete)
            {
                var status = CreateExecutionStatusFact(
                    scope.Path,
                    "Incomplete",
                    $"Documentation analysis is incomplete: {string.Join(" ", incompleteReasons.Distinct(StringComparer.Ordinal).Take(12))}");

                ApplyProjectIdentity(status, scope);
                status.Metadata["AnalysisComplete"] = "false";
                status.Metadata["AnalysisStatus"] = "Incomplete";
                status.Metadata["MeasurementMethod"] = "LanguageNativeDocumentationEvidence";
                status.Metadata["FilesAnalyzed"] = scope.Runs.Sum(run => run.AnalyzedFileCount).ToString();
                status.Metadata["DocumentationDiscoveredFileCount"] =
                    scope.Runs.Sum(run => run.AnalyzedFileCount).ToString();
                status.Metadata["KnownPublicDeclarations"] = knownDeclarations.Count.ToString();
                status.Metadata["IncompleteEvidenceCount"] = incompleteReasons
                    .Distinct(StringComparer.Ordinal)
                    .Count()
                    .ToString();
                status.Metadata["Languages"] = languages.Count == 0
                    ? "Unknown"
                    : string.Join(", ", languages.OrderBy(language => language, StringComparer.OrdinalIgnoreCase));
                results.Add(status);
                continue;
            }

            if (knownDeclarations.Count == 0)
            {
                var status = CreateExecutionStatusFact(
                    scope.Path,
                    "NoApplicableDeclarations",
                    "A complete language-native documentation scan found no eligible public declarations.");

                ApplyProjectIdentity(status, scope);
                status.Metadata["AnalysisComplete"] = "true";
                status.Metadata["AnalysisStatus"] = "Completed";
                status.Metadata["MeasurementMethod"] = "LanguageNativeDocumentationEvidence";
                status.Metadata["FilesAnalyzed"] = scope.Runs.Sum(run => run.AnalyzedFileCount).ToString();
                status.Metadata["DocumentationDiscoveredFileCount"] =
                    scope.Runs.Sum(run => run.AnalyzedFileCount).ToString();
                status.Metadata["Languages"] = languages.Count == 0
                    ? "Unknown"
                    : string.Join(", ", languages.OrderBy(language => language, StringComparer.OrdinalIgnoreCase));
                results.Add(status);
                continue;
            }

            var documentedDeclarations = knownDeclarations.Values.Count(
                state => state.Association == DocumentationAssociation.Documented);
            var totalDeclarations = knownDeclarations.Count;
            var coverage = documentedDeclarations * 100.0 / totalDeclarations;
            var evidence = BuildEvidence(knownDeclarations, scope.Path);
            var summary = CreateProjectSummary(
                scope,
                coverage,
                totalDeclarations,
                documentedDeclarations,
                scope.Runs.Sum(run => run.AnalyzedFileCount),
                evidence,
                languages);

            results.Add(summary);

            AegisDiagnostics.Report(
                Name,
                DiagnosticLevel.Info,
                $"Documentation analysis completed for {scope.Name}. " +
                $"Coverage={coverage:0.0}%; documented={documentedDeclarations}; " +
                $"declarations={totalDeclarations}; files={scope.Runs.Sum(run => run.AnalyzedFileCount)}.");
        }

        return Task.FromResult<IEnumerable<ArchitectureEvaluatorResult>>(results);
    }

    private IReadOnlyList<DocumentationProjectScope> BuildProjectScopes(
        string projectPath,
        IReadOnlyCollection<SemanticAnalysisRun> semanticRuns)
    {
        var allModules = Context!.Modules
            .Where(module => !string.IsNullOrWhiteSpace(module.Path))
            .OrderByDescending(module => NormalizePath(module.Path).Length)
            .ToArray();
        var modules = allModules
            .Where(module => !module.IsTestProject
                && !string.Equals(module.ProjectKind, "Test", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        if (modules.Length == 0)
        {
            if (Context.Modules.Count > 0)
                return [];

            var runs = semanticRuns
                .Where(run => IsSameOrDescendantPath(run.ProjectPath, projectPath))
                .ToArray();
            var expectedLanguages = Context.Modules
                .Where(module => !module.IsTestProject)
                .SelectMany(module => module.Languages)
                .Concat([Context.Language])
                .Where(IsSupportedLanguage)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            return
            [
                new DocumentationProjectScope(
                    Context.ProjectName,
                    Path.GetFullPath(projectPath),
                    "Unknown",
                    Context.Framework,
                    runs,
                    expectedLanguages)
            ];
        }

        var assignedRuns = modules.ToDictionary(
            module => module,
            _ => new List<SemanticAnalysisRun>());

        var unownedRuns = new List<SemanticAnalysisRun>();
        foreach (var run in semanticRuns)
        {
            var owner = allModules.FirstOrDefault(module =>
                IsSameOrDescendantPath(run.ProjectPath, module.Path));
            if (owner is null)
            {
                unownedRuns.Add(run);
                continue;
            }

            if (owner.IsTestProject
                || string.Equals(owner.ProjectKind, "Test", StringComparison.OrdinalIgnoreCase))
                continue;

            assignedRuns[owner].Add(run);
        }

        var scopes = modules.Select(module =>
        {
            var runs = assignedRuns[module].ToArray();
            var expectedLanguages = module.Languages
                .Where(IsSupportedLanguage)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            return new DocumentationProjectScope(
                module.Name,
                Path.GetFullPath(module.Path),
                module.ProjectKind,
                module.Framework,
                runs,
                expectedLanguages);
        }).ToList();

        if (unownedRuns.Count > 0)
        {
            scopes.Add(new DocumentationProjectScope(
                Context.ProjectName,
                Path.GetFullPath(Context.RootPath),
                "Unknown",
                Context.Framework,
                unownedRuns.ToArray(),
                unownedRuns.Select(run => run.Language)
                    .Where(IsSupportedLanguage)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray()));
        }

        return scopes;
    }

    private static void ValidateScopeRuns(
        DocumentationProjectScope scope,
        ICollection<string> incompleteReasons,
        ISet<string> languages)
    {
        foreach (var language in scope.ExpectedLanguages)
        {
            if (!scope.Runs.Any(run => run.Language.Equals(language, StringComparison.OrdinalIgnoreCase)))
                incompleteReasons.Add($"No semantic analysis run was recorded for {language}.");
        }

        if (scope.Runs.Count == 0)
            incompleteReasons.Add("No semantic analysis runs were recorded for this project scope.");

        foreach (var run in scope.Runs)
        {
            languages.Add(run.Language);

            if (run.Status != SemanticAnalysisStatus.Completed)
            {
                incompleteReasons.Add(
                    $"{run.Language} semantic analysis ended with status {run.Status}.");
            }

            if (!run.Capabilities.Contains("documentation-evidence", StringComparer.OrdinalIgnoreCase))
            {
                incompleteReasons.Add(
                    $"{run.Language} provider did not produce documentation association evidence.");
            }

            if (run.Diagnostics.Any(diagnostic => diagnostic.AffectsCoverage))
            {
                incompleteReasons.Add(
                    $"{run.Language} semantic analysis reported coverage-affecting diagnostics.");
            }
        }
    }

    private static bool IsAccessorRepresentedByProperty(SemanticSymbolOccurrence occurrence)
    {
        var symbol = occurrence.Symbol;
        if (string.IsNullOrWhiteSpace(symbol.ContainingSymbolId))
            return false;

        var containing = occurrence.Run.Symbols.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, symbol.ContainingSymbolId, StringComparison.Ordinal));
        if (containing?.DeclarationRole == SemanticDeclarationRole.Property)
            return true;

        var propertyName = symbol.Name.StartsWith("get_", StringComparison.Ordinal)
            || symbol.Name.StartsWith("set_", StringComparison.Ordinal)
                ? symbol.Name[4..]
                : symbol.Name;

        return occurrence.Run.Symbols.Any(candidate =>
            candidate.DeclarationRole == SemanticDeclarationRole.Property
            && string.Equals(candidate.Name, propertyName, StringComparison.Ordinal)
            && string.Equals(
                candidate.ContainingSymbolId,
                symbol.ContainingSymbolId,
                StringComparison.Ordinal));
    }

    private static ApiAccessibility ResolveEffectiveApiAccessibility(
        SemanticSymbolOccurrence occurrence,
        ICollection<string> incompleteReasons)
    {
        var symbol = occurrence.Symbol;
        var direct = ClassifyAccessibility(symbol.EffectiveAccessibility);
        if (direct == ApiAccessibility.NotPublic)
            return ApiAccessibility.NotPublic;

        var visited = new HashSet<string>(StringComparer.Ordinal);
        var containingSymbolId = symbol.ContainingSymbolId;
        while (!string.IsNullOrWhiteSpace(containingSymbolId))
        {
            if (!visited.Add(containingSymbolId))
            {
                incompleteReasons.Add(
                    $"Containing declaration chain for '{symbol.QualifiedName}' contains a cycle.");
                return ApiAccessibility.Incomplete;
            }

            var containing = occurrence.Run.Symbols.FirstOrDefault(candidate =>
                string.Equals(candidate.Id, containingSymbolId, StringComparison.Ordinal));
            if (containing is null)
            {
                incompleteReasons.Add(
                    $"Containing declaration for '{symbol.QualifiedName}' is absent from its semantic run.");
                return ApiAccessibility.Incomplete;
            }

            if (NonApiContainerRoles.Contains(containing.DeclarationRole))
                return ApiAccessibility.NotPublic;

            if (containing.DeclarationRole is SemanticDeclarationRole.Namespace
                or SemanticDeclarationRole.Package)
            {
                return direct == ApiAccessibility.Public
                    ? ApiAccessibility.Public
                    : AddIncompleteAccessibility(symbol, incompleteReasons);
            }

            if (containing.DeclarationRole == SemanticDeclarationRole.Module)
            {
                if (occurrence.Language is not ("TypeScript" or "JavaScript"))
                    return AddIncompleteAccessibility(symbol, incompleteReasons);

                var moduleAccessibility = ClassifyAccessibility(containing.EffectiveAccessibility);
                if (moduleAccessibility == ApiAccessibility.NotPublic)
                    return ApiAccessibility.NotPublic;
                if (moduleAccessibility == ApiAccessibility.Incomplete)
                    return AddIncompleteAccessibility(symbol, incompleteReasons);

                containingSymbolId = containing.ContainingSymbolId;
                continue;
            }

            if (!AccessibilityContainerRoles.Contains(containing.DeclarationRole))
            {
                incompleteReasons.Add(
                    $"Containing declaration for '{symbol.QualifiedName}' has an unsupported declaration role.");
                return ApiAccessibility.Incomplete;
            }

            var containingAccessibility = ClassifyAccessibility(containing.EffectiveAccessibility);
            if (containingAccessibility != ApiAccessibility.Public)
                return containingAccessibility == ApiAccessibility.NotPublic
                    ? ApiAccessibility.NotPublic
                    : AddIncompleteAccessibility(symbol, incompleteReasons);

            containingSymbolId = containing.ContainingSymbolId;
        }

        return direct == ApiAccessibility.Public
            ? ApiAccessibility.Public
            : AddIncompleteAccessibility(symbol, incompleteReasons);
    }

    private static ApiAccessibility AddIncompleteAccessibility(
        SemanticSymbol symbol,
        ICollection<string> incompleteReasons)
    {
        incompleteReasons.Add(
            $"Containing declaration for '{symbol.QualifiedName}' has unknown or restricted accessibility.");
        return ApiAccessibility.Incomplete;
    }

    private static ApiAccessibility ClassifyAccessibility(SemanticAccessibility accessibility) =>
        accessibility switch
        {
            SemanticAccessibility.Public or SemanticAccessibility.Protected => ApiAccessibility.Public,
            SemanticAccessibility.Private
                or SemanticAccessibility.Internal
                or SemanticAccessibility.Package
                or SemanticAccessibility.Module
                or SemanticAccessibility.File => ApiAccessibility.NotPublic,
            _ => ApiAccessibility.Incomplete
        };

    private static DocumentationAssociationResult ResolveDocumentationAssociation(
        SemanticSymbolOccurrence occurrence)
    {
        var evidence = occurrence.Run.DocumentationEvidence
            .Where(item => string.Equals(item.SymbolId, occurrence.Symbol.Id, StringComparison.Ordinal))
            .ToArray();

        if (evidence.Length == 0
            || evidence.Any(item => item.AssociationStatus is
                SemanticDocumentationAssociationStatus.Unavailable
                or SemanticDocumentationAssociationStatus.Ambiguous))
        {
            return new DocumentationAssociationResult(DocumentationAssociation.Incomplete, null, null);
        }

        var association = evidence.Any(item =>
                item.AssociationStatus == SemanticDocumentationAssociationStatus.Documented)
            ? DocumentationAssociation.Documented
            : evidence.All(item =>
                item.AssociationStatus == SemanticDocumentationAssociationStatus.Undocumented)
                ? DocumentationAssociation.Undocumented
                : DocumentationAssociation.Incomplete;

        var selectedEvidence = evidence
            .Where(item => item.AssociationStatus == SemanticDocumentationAssociationStatus.Documented)
            .Concat(evidence)
            .First();

        return new DocumentationAssociationResult(association, selectedEvidence.FilePath, selectedEvidence.StartLine);
    }

    private static IReadOnlyCollection<string> BuildEvidence(
        IReadOnlyDictionary<SemanticSymbolIdentity, DeclarationDocumentationState> declarations,
        string scopePath)
    {
        return declarations.Values
            .OrderBy(item => item.Language, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.FilePath, PathComparer)
            .ThenBy(item => item.StartLine)
            .ThenBy(item => item.QualifiedName, StringComparer.Ordinal)
            .Select(item =>
            {
                var state = item.Association == DocumentationAssociation.Documented
                    ? "documented"
                    : "missing documentation";
                var relativePath = string.IsNullOrWhiteSpace(item.FilePath)
                    ? "unknown source"
                    : Path.GetRelativePath(scopePath, item.FilePath);
                var line = item.StartLine?.ToString() ?? "?";
                return $"{relativePath}:{line}: {item.Language} {item.QualifiedName}: {state}";
            })
            .Take(101)
            .ToArray();
    }

    private ArchitectureEvaluatorResult CreateProjectSummary(
        DocumentationProjectScope scope,
        double coverage,
        int totalDeclarations,
        int documentedDeclarations,
        int analyzedFiles,
        IReadOnlyCollection<string> evidence,
        IReadOnlyCollection<string> languages)
    {
        var evidenceItems = evidence.Take(100).ToArray();
        return new ArchitectureEvaluatorResult(Name, scope.Name)
        {
            ProjectName = scope.Name,
            Category = nameof(ArchitectureRuleCategory.Architecture),
            Metrics = new Dictionary<string, double>
            {
                ["DocumentationCoverage"] = Math.Round(coverage, 2),
                ["DocumentationCompliance"] = Math.Round(coverage, 2),
                ["TotalDeclarations"] = totalDeclarations,
                ["DocumentedDeclarations"] = documentedDeclarations,
                ["MissingDocumentation"] = totalDeclarations - documentedDeclarations,
                ["DocumentationAnalysisFileCount"] = analyzedFiles,
                ["DocumentationDiscoveredFileCount"] = analyzedFiles
            },
            Evidence = string.Join(Environment.NewLine, evidenceItems),
            Metadata = new Dictionary<string, string>
            {
                [EvaluationScopeMetadataKey] = ProjectScope,
                ["MetricScope"] = ProjectScope,
                ["ProjectName"] = scope.Name,
                ["ProjectPath"] = scope.Path,
                ["ProjectKind"] = scope.ProjectKind,
                ["Language"] = languages.Count == 1
                    ? languages.Single()
                    : languages.Count == 0 ? "Unknown" : "Multi-Language",
                ["Framework"] = scope.Framework ?? "Unknown",
                ["MeasurementMethod"] = "LanguageNativeDocumentationEvidence",
                ["CoverageUnit"] = "Percent",
                ["AnalysisStatus"] = "Completed",
                ["AnalysisComplete"] = "true",
                ["Evidence.DocumentationCoverage"] = string.Join(Environment.NewLine, evidenceItems),
                ["EvidenceSummary.DocumentationCoverage"] =
                    $"{documentedDeclarations} of {totalDeclarations} public declarations have associated documentation.",
                ["EvidenceTruncated"] = (evidence.Count > evidenceItems.Length).ToString()
            }
        };
    }

    private static void ApplyProjectIdentity(
        ArchitectureEvaluatorResult result,
        DocumentationProjectScope scope)
    {
        result.ProjectName = scope.Name;
        result.Target = scope.Name;
        result.Metadata["ProjectName"] = scope.Name;
        result.Metadata["ProjectPath"] = scope.Path;
        result.Metadata["ProjectKind"] = scope.ProjectKind;
        result.Metadata["Framework"] = scope.Framework ?? "Unknown";
        result.Metadata[EvaluationScopeMetadataKey] = ProjectScope;
    }

    private static bool IsSupportedLanguage(string language) =>
        !string.IsNullOrWhiteSpace(language)
        && SupportedLanguageNames.Contains(language);

    private static bool PathEquals(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
            return false;

        try
        {
            return PathComparer.Equals(NormalizePath(left), NormalizePath(right));
        }
        catch (Exception exception) when (
            exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static bool IsSameOrDescendantPath(string candidate, string parent)
    {
        if (!TryNormalizePath(candidate, out var normalizedCandidate)
            || !TryNormalizePath(parent, out var normalizedParent))
            return false;

        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        return PathComparer.Equals(normalizedCandidate, normalizedParent)
            || normalizedCandidate.StartsWith(
                normalizedParent + Path.DirectorySeparatorChar,
                comparison);
    }

    private static bool TryNormalizePath(string? path, out string normalizedPath)
    {
        normalizedPath = string.Empty;
        if (string.IsNullOrWhiteSpace(path))
            return false;

        try
        {
            normalizedPath = NormalizePath(path);
            return true;
        }
        catch (Exception exception) when (
            exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static bool TryNormalizeSourcePath(
        string? filePath,
        out string normalizedPath)
    {
        normalizedPath = string.Empty;
        if (string.IsNullOrWhiteSpace(filePath) || !Path.IsPathFullyQualified(filePath))
            return false;

        try
        {
            normalizedPath = Path.GetFullPath(filePath);
            return true;
        }
        catch (Exception exception) when (
            exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static string NormalizePath(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private sealed record DocumentationProjectScope(
        string Name,
        string Path,
        string ProjectKind,
        string? Framework,
        IReadOnlyList<SemanticAnalysisRun> Runs,
        IReadOnlyCollection<string> ExpectedLanguages);

    private enum ApiAccessibility
    {
        Public,
        NotPublic,
        Incomplete
    }

    private enum DocumentationAssociation
    {
        Documented,
        Undocumented,
        Incomplete
    }

    private sealed record DocumentationAssociationResult(
        DocumentationAssociation Association,
        string? FilePath,
        int? StartLine);

    private sealed record DeclarationDocumentationState(
        DocumentationAssociation Association,
        string Language,
        string QualifiedName,
        string? FilePath,
        int? StartLine)
    {
        public DeclarationDocumentationState Merge(DeclarationDocumentationState other) =>
            new(
                Association == DocumentationAssociation.Documented
                    || other.Association == DocumentationAssociation.Documented
                        ? DocumentationAssociation.Documented
                        : Association == DocumentationAssociation.Incomplete
                            || other.Association == DocumentationAssociation.Incomplete
                                ? DocumentationAssociation.Incomplete
                                : DocumentationAssociation.Undocumented,
                Language,
                QualifiedName,
                FilePath ?? other.FilePath,
                StartLine ?? other.StartLine);
    }
}
