using System.Collections.ObjectModel;
using System.IO;
using Aegis.Shared.Architecture.Enums;

namespace Aegis.Shared.Architecture.Models;

/// <summary>
/// Lossless, snapshot-scoped index of semantic declaration occurrences relevant
/// to architectural classification. It preserves run status, declaration
/// resolution, duplicate provider identities and unmapped occurrences.
/// </summary>
public sealed class ArchitecturalClassificationEvidenceRegistry
{
    private readonly IReadOnlyDictionary<string, ArchitecturalClassificationEvidence> _byId;
    private readonly IReadOnlyDictionary<string, IReadOnlyList<ArchitecturalClassificationEvidence>> _byCodeComponent;

    private ArchitecturalClassificationEvidenceRegistry(
        IReadOnlyList<ArchitecturalClassificationEvidence> evidence,
        IReadOnlyDictionary<string, ArchitecturalClassificationEvidence> byId,
        IReadOnlyDictionary<string, IReadOnlyList<ArchitecturalClassificationEvidence>> byCodeComponent)
    {
        Evidence = evidence;
        _byId = byId;
        _byCodeComponent = byCodeComponent;
    }

    public IReadOnlyList<ArchitecturalClassificationEvidence> Evidence { get; }

    public int Count => Evidence.Count;

    public static ArchitecturalClassificationEvidenceRegistry Create(
        SemanticSymbolIndex symbolIndex,
        IReadOnlyCollection<ArchitectureComponentContext> codeComponents)
    {
        ArgumentNullException.ThrowIfNull(symbolIndex);
        ArgumentNullException.ThrowIfNull(codeComponents);

        var evidence = new List<ArchitecturalClassificationEvidence>(symbolIndex.Count);
        foreach (var occurrence in symbolIndex.Occurrences)
        {
            var codeComponentId = ResolveCodeComponentId(occurrence, codeComponents);
            evidence.Add(new ArchitecturalClassificationEvidence(
                $"{occurrence.RunIndex}:{occurrence.SymbolIndex}",
                codeComponentId,
                occurrence));
        }

        var evidenceArray = evidence.ToArray();
        var byId = evidenceArray.ToDictionary(item => item.EvidenceId, StringComparer.Ordinal);
        var byCodeComponent = evidenceArray
            .Where(item => item.CodeComponentId is not null)
            .GroupBy(item => item.CodeComponentId!, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<ArchitecturalClassificationEvidence>)Array.AsReadOnly(
                    group.OrderBy(item => item.Occurrence.RunIndex)
                        .ThenBy(item => item.Occurrence.SymbolIndex)
                        .ToArray()),
                StringComparer.Ordinal);

        return new ArchitecturalClassificationEvidenceRegistry(
            Array.AsReadOnly(evidenceArray),
            new ReadOnlyDictionary<string, ArchitecturalClassificationEvidence>(byId),
            new ReadOnlyDictionary<string, IReadOnlyList<ArchitecturalClassificationEvidence>>(byCodeComponent));
    }

    public IReadOnlyList<ArchitecturalClassificationEvidence> ForCodeComponent(string codeComponentId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(codeComponentId);
        return _byCodeComponent.TryGetValue(codeComponentId, out var evidence)
            ? evidence
            : Array.Empty<ArchitecturalClassificationEvidence>();
    }

    public IReadOnlyList<ArchitecturalClassificationEvidence> ForArchitecturalComponent(
        string architecturalComponentId,
        IEnumerable<ArchitecturalComponentMembership> memberships)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(architecturalComponentId);
        ArgumentNullException.ThrowIfNull(memberships);

        var evidenceIds = memberships
            .Where(membership => string.Equals(
                membership.ArchitecturalComponentId,
                architecturalComponentId,
                StringComparison.Ordinal))
            .SelectMany(membership => membership.EvidenceIds)
            .Distinct(StringComparer.Ordinal);

        return Array.AsReadOnly(evidenceIds
            .Where(_byId.ContainsKey)
            .Select(evidenceId => _byId[evidenceId])
            .OrderBy(item => item.Occurrence.RunIndex)
            .ThenBy(item => item.Occurrence.SymbolIndex)
            .ToArray());
    }

    private static string? ResolveCodeComponentId(
        SemanticSymbolOccurrence occurrence,
        IReadOnlyCollection<ArchitectureComponentContext> codeComponents)
    {
        var symbol = occurrence.Symbol;
        if (symbol.Origin is not (SemanticSymbolOrigin.Source or SemanticSymbolOrigin.Generated)
            || string.IsNullOrWhiteSpace(symbol.FilePath)
            || !TryNormalizePath(symbol.FilePath, out var filePath)
            || !TryNormalizePath(occurrence.Run.ProjectPath, out var modulePath))
        {
            return null;
        }

        var language = occurrence.Language;
        var isCSharp = language.Equals("C#", StringComparison.OrdinalIgnoreCase)
            || language.Equals("CSharp", StringComparison.OrdinalIgnoreCase);

        var candidates = codeComponents.Where(component =>
        {
            if (!component.Language.Equals(language, StringComparison.OrdinalIgnoreCase)
                || !TryNormalizePath(component.BuildModulePath, out var componentModulePath)
                || !PathComparer.Equals(modulePath, componentModulePath)
                || !component.SourceFiles.Any(sourceFile =>
                    TryNormalizePath(sourceFile, out var normalizedSourceFile)
                    && PathComparer.Equals(filePath, normalizedSourceFile)))
            {
                return false;
            }

            if (isCSharp)
                return component.ComponentKind.Equals("Project", StringComparison.OrdinalIgnoreCase);

            var containerName = string.IsNullOrWhiteSpace(symbol.ContainerName)
                ? "<default>"
                : symbol.ContainerName.Trim();

            return component.QualifiedName.Equals(containerName, StringComparison.Ordinal)
                && (string.IsNullOrWhiteSpace(symbol.ContainerKind)
                    || component.ComponentKind.Equals(symbol.ContainerKind, StringComparison.OrdinalIgnoreCase));
        }).ToArray();

        return candidates.Length == 1 ? candidates[0].Id : null;
    }

    private static bool TryNormalizePath(string? path, out string normalizedPath)
    {
        normalizedPath = string.Empty;
        if (string.IsNullOrWhiteSpace(path))
            return false;

        try
        {
            normalizedPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            return true;
        }
        catch (Exception exception) when (
            exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
}
