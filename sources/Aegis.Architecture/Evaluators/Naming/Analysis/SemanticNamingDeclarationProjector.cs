using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Evaluators.Naming.Analysis;

/// <summary>Projects normalized semantic declarations without rediscovering source declarations.</summary>
public sealed class SemanticNamingDeclarationProjector
{
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private const string TestMethodAnnotationKey = "testing.is-test-method";

    public SemanticNamingProjection Project(
        SemanticSymbolIndex index,
        string projectRoot,
        bool hasSemanticRuns = true,
        IReadOnlyCollection<SemanticAnalysisRun>? semanticRuns = null,
        IReadOnlyCollection<string>? sourceFiles = null)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectRoot);
        var root = Normalize(projectRoot);
        var declarations = new Dictionary<string, List<NamingDeclaration>>(PathComparer);
        var diagnostics = new List<NamingAnalysisDiagnostic>();
        var candidates = new Dictionary<SemanticSymbolIdentity, List<SemanticSymbolOccurrence>>(SemanticSymbolIdentity.Comparer);

        var runs = semanticRuns ?? index.Occurrences
            .Select(occurrence => occurrence.Run)
            .Distinct()
            .ToArray();

        if (sourceFiles is { Count: > 0 })
        {
            foreach (var sourceFile in sourceFiles)
            {
                var language = DetectLanguage(sourceFile);
                var isTestFile = IsTestSourceFile(sourceFile);
                var fileRuns = runs
                    .Where(run => LanguagesMatch(run.Language, language)
                        && IsRunScopeForFile(run.ProjectPath, sourceFile)
                        && SourceSetCoversFile(run.SourceSetNames, isTestFile))
                    .ToArray();

                if (fileRuns.Length == 0)
                {
                    diagnostics.Add(new("SEMANTIC_ANALYSIS_UNAVAILABLE_FOR_FILE",
                        $"No semantic-analysis run covers the {language} source file and source set; declaration absence cannot establish naming compliance.",
                        sourceFile, null, null));
                    continue;
                }

                foreach (var run in fileRuns)
                {
                    if (run.Status == SemanticAnalysisStatus.PartiallyCompleted)
                        diagnostics.Add(new("SEMANTIC_RUN_PARTIAL",
                            $"Semantic run '{run.RunId}' completed only partially.", sourceFile, null, null));
                    else if (run.Status != SemanticAnalysisStatus.Completed)
                        diagnostics.Add(new("SEMANTIC_RUN_INCOMPLETE",
                            $"Semantic run '{run.RunId}' has status '{run.Status}'.", sourceFile, null, null));
                }
            }
        }
        else
        {
            if (!hasSemanticRuns)
                diagnostics.Add(new("SEMANTIC_ANALYSIS_NOT_REQUESTED",
                    "No semantic-analysis run is available; declaration absence cannot establish naming compliance.", root, null, null));

            foreach (var run in runs)
            {
                if (run.Status == SemanticAnalysisStatus.PartiallyCompleted)
                    diagnostics.Add(new("SEMANTIC_RUN_PARTIAL",
                        $"Semantic run '{run.RunId}' completed only partially.", run.ProjectPath, null, null));
                else if (run.Status != SemanticAnalysisStatus.Completed)
                    diagnostics.Add(new("SEMANTIC_RUN_INCOMPLETE",
                        $"Semantic run '{run.RunId}' has status '{run.Status}'.", run.ProjectPath, null, null));
            }
        }

        foreach (var occurrence in index.Occurrences)
        {
            var run = occurrence.Run;
            if (run.Status is not (SemanticAnalysisStatus.Completed or SemanticAnalysisStatus.PartiallyCompleted))
                continue;

            var symbol = occurrence.Symbol;
            if (symbol.Origin is not (SemanticSymbolOrigin.Source or SemanticSymbolOrigin.Generated))
                continue;
            if (occurrence.OwnerProjectPath is null || !IsWithin(root, occurrence.OwnerProjectPath))
                continue;
            if (occurrence.Identity is null)
            {
                diagnostics.Add(new("SEMANTIC_IDENTITY_UNAVAILABLE",
                    $"Declaration '{symbol.Name}' has no defensible project-scoped identity.",
                    symbol.FilePath ?? run.ProjectPath, symbol.StartLine, symbol.StartColumn));
                continue;
            }
            if (symbol.EvidenceResolutionStatus is not (SemanticEvidenceResolutionStatus.Declared or SemanticEvidenceResolutionStatus.Resolved))
            {
                diagnostics.Add(new($"SEMANTIC_EVIDENCE_{symbol.EvidenceResolutionStatus.ToString().ToUpperInvariant()}",
                    $"Declaration '{symbol.Name}' was excluded because evidence state is '{symbol.EvidenceResolutionStatus}'.",
                    symbol.FilePath ?? run.ProjectPath, symbol.StartLine, symbol.StartColumn));
                continue;
            }
            if (string.IsNullOrWhiteSpace(symbol.FilePath) || symbol.StartLine is null or <= 0 || string.IsNullOrWhiteSpace(symbol.Name))
            {
                diagnostics.Add(new("SEMANTIC_SOURCE_LOCATION_UNAVAILABLE",
                    $"Declaration '{symbol.Name}' has no complete source location.",
                    symbol.FilePath ?? run.ProjectPath, symbol.StartLine, symbol.StartColumn));
                continue;
            }

            var sourcePath = ResolvePath(run.ProjectPath, symbol.FilePath);
            if (sourcePath is null
                || !IsWithin(root, sourcePath)
                || !IsWithin(occurrence.OwnerProjectPath!, sourcePath))
            {
                diagnostics.Add(new("SEMANTIC_SOURCE_PATH_INVALID",
                    $"Declaration '{symbol.Name}' has a source path outside its owning project.",
                    symbol.FilePath, symbol.StartLine, symbol.StartColumn));
                continue;
            }
            if (!candidates.TryGetValue(occurrence.Identity, out var matches))
                candidates.Add(occurrence.Identity, matches = []);
            matches.Add(occurrence);
        }

        foreach (var pair in candidates)
        {
            var unique = pair.Value.GroupBy(item => new OccurrenceKey(
                Normalize(ResolvePath(item.Run.ProjectPath, item.Symbol.FilePath!)!),
                item.Symbol.Name,
                item.Symbol.DeclarationRole,
                item.Symbol.StartLine,
                item.Symbol.StartColumn,
                item.Symbol.EffectiveAccessibility,
                item.Symbol.Mutability,
                item.Symbol.IsPublic,
                item.Symbol.IsTestCode,
                string.Join(",", item.Symbol.Modifiers.OrderBy(modifier => modifier, StringComparer.Ordinal)),
                string.Join(",", item.Symbol.SemanticAnnotations
                    .OrderBy(annotation => annotation.Key, StringComparer.Ordinal)
                    .Select(annotation => $"{annotation.Key}={annotation.Value}")))).ToArray();
            if (unique.Length != 1)
            {
                foreach (var conflictingOccurrence in pair.Value
                    .DistinctBy(item => item.Symbol.FilePath, PathComparer))
                {
                    var conflictingSymbol = conflictingOccurrence.Symbol;
                    diagnostics.Add(new("SEMANTIC_IDENTITY_CONFLICT",
                        $"Semantic identity '{pair.Key.SymbolId}' maps to conflicting source declarations and was excluded.",
                        conflictingSymbol.FilePath ?? conflictingOccurrence.Run.ProjectPath,
                        conflictingSymbol.StartLine,
                        conflictingSymbol.StartColumn));
                }

                continue;
            }

            var occurrence = unique[0].First();
            if (occurrence.Symbol.DeclarationRole == SemanticDeclarationRole.Field
                && string.Equals(occurrence.Language, "C#", StringComparison.OrdinalIgnoreCase)
                && occurrence.Symbol.EffectiveAccessibility is
                    SemanticAccessibility.Unknown
                    or SemanticAccessibility.Restricted
                    or SemanticAccessibility.NotApplicable)
            {
                diagnostics.Add(new("SEMANTIC_ACCESSIBILITY_UNKNOWN",
                    $"C# field '{occurrence.Symbol.Name}' was excluded because effective accessibility is unknown.",
                    occurrence.Symbol.FilePath ?? occurrence.Run.ProjectPath,
                    occurrence.Symbol.StartLine,
                    occurrence.Symbol.StartColumn));
                continue;
            }

            if (!TryMapRole(occurrence.Symbol.DeclarationRole, out var kind))
            {
                if (occurrence.Symbol.DeclarationRole == SemanticDeclarationRole.Unknown)
                {
                    diagnostics.Add(new("SEMANTIC_DECLARATION_ROLE_UNKNOWN",
                        $"Declaration '{occurrence.Symbol.Name}' has no normalized declaration role.",
                        occurrence.Symbol.FilePath ?? occurrence.Run.ProjectPath,
                        occurrence.Symbol.StartLine, occurrence.Symbol.StartColumn));
                }

                // Constructors, accessors, events, enum members, package/module
                // declarations and other roles have no applicable naming dimension
                // in the current R1-R9 contract. Their absence is not incomplete evidence.
                continue;
            }
            var symbol = occurrence.Symbol;
            var path = Normalize(ResolvePath(occurrence.Run.ProjectPath, symbol.FilePath!)!);
            if (!declarations.TryGetValue(path, out var fileDeclarations))
                declarations.Add(path, fileDeclarations = []);

            fileDeclarations.Add(new NamingDeclaration(
                symbol.Name, kind, path, symbol.StartLine!.Value, symbol.StartColumn ?? 1,
                occurrence.Language, null, $"SemanticIndex:{occurrence.Run.EngineId}",
                symbol.IsPublic,
                symbol.Modifiers.Contains("static", StringComparer.OrdinalIgnoreCase),
                symbol.DeclarationRole == SemanticDeclarationRole.Constant,
                symbol.SemanticAnnotations.TryGetValue(
                    TestMethodAnnotationKey,
                    out var testMethodValue)
                    && bool.TryParse(testMethodValue, out var isTestMethod)
                    && isTestMethod,
                AccessibilityName(symbol.EffectiveAccessibility)));
        }

        foreach (var items in declarations.Values)
            items.Sort(static (left, right) => left.StartLine != right.StartLine
                ? left.StartLine.CompareTo(right.StartLine)
                : left.StartColumn.CompareTo(right.StartColumn));

        return new SemanticNamingProjection(
            declarations.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<NamingDeclaration>)pair.Value.AsReadOnly(), PathComparer),
            diagnostics.AsReadOnly());
    }

    private static bool SourceSetCoversFile(
        IReadOnlyCollection<string> sourceSetNames,
        bool isTestFile)
    {
        if (sourceSetNames.Count == 0)
            return true;

        var names = sourceSetNames
            .Select(name => name.Trim())
            .Where(name => name.Length > 0)
            .ToArray();
        if (names.Length == 0)
            return true;

        var hasTestSet = names.Any(name =>
            name.Contains("test", StringComparison.OrdinalIgnoreCase));
        var hasProductionSet = names.Any(name =>
            name.Contains("main", StringComparison.OrdinalIgnoreCase)
            || name.Contains("production", StringComparison.OrdinalIgnoreCase)
            || name.Contains("prod", StringComparison.OrdinalIgnoreCase));

        if (hasTestSet && hasProductionSet)
            return true;
        if (isTestFile)
            return hasTestSet || !hasProductionSet;
        return hasProductionSet || !hasTestSet;
    }

    private static bool IsTestSourceFile(string filePath)
    {
        var segments = filePath.Replace(
                Path.AltDirectorySeparatorChar,
                Path.DirectorySeparatorChar)
            .Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);

        var fileName = Path.GetFileName(filePath);
        var fileStem = Path.GetFileNameWithoutExtension(filePath);

        return segments.Any(segment =>
                segment.Equals("test", StringComparison.OrdinalIgnoreCase)
                || segment.Equals("tests", StringComparison.OrdinalIgnoreCase)
                || segment.Equals("testing", StringComparison.OrdinalIgnoreCase)
                || segment.Equals("testFixtures", StringComparison.OrdinalIgnoreCase)
                || segment.EndsWith("Test", StringComparison.Ordinal)
                || segment.EndsWith("Tests", StringComparison.Ordinal)
                || segment.StartsWith("test", StringComparison.OrdinalIgnoreCase))
            || fileName.Contains(".Tests.", StringComparison.OrdinalIgnoreCase)
            || fileName.Contains(".Test.", StringComparison.OrdinalIgnoreCase)
            || fileName.Contains(".test.", StringComparison.OrdinalIgnoreCase)
            || fileName.Contains(".spec.", StringComparison.OrdinalIgnoreCase)
            || fileStem.EndsWith("Test", StringComparison.Ordinal)
            || fileStem.EndsWith("Tests", StringComparison.Ordinal);
    }

    private static string DetectLanguage(string filePath) =>
        Path.GetExtension(filePath).ToLowerInvariant() switch
        {
            ".cs" => "C#",
            ".java" => "Java",
            ".kt" => "Kotlin",
            ".py" => "Python",
            ".ts" or ".tsx" => "TypeScript",
            ".js" or ".jsx" => "JavaScript",
            _ => "Unknown"
        };

    private static bool LanguagesMatch(string runLanguage, string fileLanguage) =>
        string.Equals(NormalizeLanguage(runLanguage), NormalizeLanguage(fileLanguage), StringComparison.OrdinalIgnoreCase);

    private static string NormalizeLanguage(string language) => language.Trim().ToLowerInvariant() switch
    {
        "csharp" or "cs" or "c#" => "c#",
        "js" or "javascript" => "javascript",
        "ts" or "typescript" => "typescript",
        "kt" or "kotlin" => "kotlin",
        "py" or "python" => "python",
        "java" => "java",
        _ => language.Trim().ToLowerInvariant()
    };

    private static bool IsRunScopeForFile(string runProjectPath, string sourceFile)
    {
        try { return IsWithin(runProjectPath, sourceFile); }
        catch (Exception exception) when (
            exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static bool TryMapRole(SemanticDeclarationRole role, out NamingDeclarationKind kind)
    {
        kind = role switch
        {
            SemanticDeclarationRole.Class or SemanticDeclarationRole.Type or SemanticDeclarationRole.Record
                or SemanticDeclarationRole.Enum or SemanticDeclarationRole.Delegate or SemanticDeclarationRole.Annotation
                or SemanticDeclarationRole.TypeAlias => NamingDeclarationKind.Type,
            SemanticDeclarationRole.Interface => NamingDeclarationKind.Interface,
            SemanticDeclarationRole.Function or SemanticDeclarationRole.Method or SemanticDeclarationRole.Extension => NamingDeclarationKind.Method,
            SemanticDeclarationRole.Field => NamingDeclarationKind.Field,
            SemanticDeclarationRole.Property => NamingDeclarationKind.Property,
            SemanticDeclarationRole.Parameter => NamingDeclarationKind.Parameter,
            SemanticDeclarationRole.LocalVariable => NamingDeclarationKind.LocalVariable,
            SemanticDeclarationRole.Constant => NamingDeclarationKind.Constant,
            _ => default
        };
        return role is SemanticDeclarationRole.Class or SemanticDeclarationRole.Type or SemanticDeclarationRole.Record
            or SemanticDeclarationRole.Enum or SemanticDeclarationRole.Delegate or SemanticDeclarationRole.Annotation
            or SemanticDeclarationRole.TypeAlias or SemanticDeclarationRole.Interface or SemanticDeclarationRole.Function
            or SemanticDeclarationRole.Method or SemanticDeclarationRole.Extension or SemanticDeclarationRole.Field
            or SemanticDeclarationRole.Property or SemanticDeclarationRole.Parameter or SemanticDeclarationRole.LocalVariable
            or SemanticDeclarationRole.Constant;
    }

    private static string AccessibilityName(SemanticAccessibility value) => value switch
    {
        SemanticAccessibility.Public => "public",
        SemanticAccessibility.Protected => "protected",
        SemanticAccessibility.Internal => "internal",
        SemanticAccessibility.Package => "package",
        SemanticAccessibility.Module => "module",
        SemanticAccessibility.File => "file",
        SemanticAccessibility.Private => "private",
        SemanticAccessibility.Restricted => "restricted",
        SemanticAccessibility.NotApplicable => "not-applicable",
        _ => "unknown"
    };

    private static string? ResolvePath(string projectPath, string sourcePath)
    {
        try { return Path.GetFullPath(Path.IsPathFullyQualified(sourcePath) ? sourcePath : Path.Combine(projectPath, sourcePath)); }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static bool IsWithin(string root, string candidate)
    {
        var normalizedRoot = Normalize(root);
        var normalizedCandidate = Normalize(candidate);
        if (PathComparer.Equals(normalizedRoot, normalizedCandidate))
            return true;
        var prefix = Path.EndsInDirectorySeparator(normalizedRoot) ? normalizedRoot : normalizedRoot + Path.DirectorySeparatorChar;
        return normalizedCandidate.StartsWith(prefix, OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    private sealed record OccurrenceKey(
        string Path,
        string Name,
        SemanticDeclarationRole Role,
        int? Line,
        int? Column,
        SemanticAccessibility Accessibility,
        SemanticMutability Mutability,
        bool IsPublic,
        bool IsTestCode,
        string Modifiers,
        string Annotations);
}
