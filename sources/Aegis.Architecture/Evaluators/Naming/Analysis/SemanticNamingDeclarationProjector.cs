using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Evaluators.Naming.Analysis;

/// <summary>Projects normalized semantic declarations without rediscovering source declarations.</summary>
public sealed class SemanticNamingDeclarationProjector
{
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public SemanticNamingProjection Project(
        SemanticSymbolIndex index,
        string projectRoot,
        bool hasSemanticRuns = true,
        IReadOnlyCollection<SemanticAnalysisRun>? semanticRuns = null)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectRoot);
        var root = Normalize(projectRoot);
        var declarations = new Dictionary<string, List<NamingDeclaration>>(PathComparer);
        var diagnostics = new List<NamingAnalysisDiagnostic>();
        var candidates = new Dictionary<SemanticSymbolIdentity, List<SemanticSymbolOccurrence>>(SemanticSymbolIdentity.Comparer);

        if (!hasSemanticRuns)
            diagnostics.Add(new("SEMANTIC_ANALYSIS_NOT_REQUESTED",
                "No semantic-analysis run is available; declaration absence cannot establish naming compliance.", root, null, null));

        var runs = semanticRuns ?? index.Occurrences
            .Select(occurrence => occurrence.Run)
            .Distinct()
            .ToArray();
        foreach (var run in runs)
        {
            if (run.Status == SemanticAnalysisStatus.PartiallyCompleted)
                diagnostics.Add(new("SEMANTIC_RUN_PARTIAL",
                    $"Semantic run '{run.RunId}' completed only partially.", run.ProjectPath, null, null));
            else if (run.Status != SemanticAnalysisStatus.Completed)
                diagnostics.Add(new("SEMANTIC_RUN_INCOMPLETE",
                    $"Semantic run '{run.RunId}' has status '{run.Status}'.", run.ProjectPath, null, null));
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
            if (sourcePath is null || !IsWithin(root, sourcePath))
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
                item.Symbol.Name, item.Symbol.DeclarationRole, item.Symbol.StartLine, item.Symbol.StartColumn)).ToArray();
            if (unique.Length != 1)
            {
                foreach (var conflictingOccurrence in pair.Value
                    .DistinctBy(item => item.Symbol.FilePath, PathComparer))
                {
                    var symbol = conflictingOccurrence.Symbol;
                    diagnostics.Add(new("SEMANTIC_IDENTITY_CONFLICT",
                        $"Semantic identity '{pair.Key.SymbolId}' maps to conflicting source declarations and was excluded.",
                        symbol.FilePath ?? conflictingOccurrence.Run.ProjectPath,
                        symbol.StartLine,
                        symbol.StartColumn));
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
                symbol.SemanticAnnotations.Any(annotation =>
                    annotation.Key.Contains("test", StringComparison.OrdinalIgnoreCase)
                    && bool.TryParse(annotation.Value, out var isTest) && isTest),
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

    private sealed record OccurrenceKey(string Path, string Name, SemanticDeclarationRole Role, int? Line, int? Column);
}
