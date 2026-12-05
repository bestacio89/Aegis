using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Analysis.Projection;

/// <summary>A presentation-level package group retaining its exact leaf graph nodes.</summary>
public sealed record ArchitectureGraphRollupNode
{
    public string GroupKey { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public int Depth { get; init; }
    public IReadOnlyList<string> LeafComponentIds { get; init; } = Array.Empty<string>();
    public IReadOnlyDictionary<string, int> InternalRelationshipCounts { get; init; } =
        new Dictionary<string, int>(StringComparer.Ordinal);
    public ArchitectureGraphNodeKind Kind { get; init; }
    /// <summary>
    /// The language family for mixed-language groups; otherwise the source language.
    /// Java and Kotlin groups use <c>JVM</c>.
    /// </summary>
    public string? Language { get; init; }
    /// <summary>The sorted, distinct source languages represented by this group.</summary>
    public IReadOnlyList<string> Languages { get; init; } = Array.Empty<string>();
    public string? ComponentKind { get; init; }
    public string? ArchitecturalRole { get; init; }
    public IReadOnlyList<string> ArchitecturalRoles { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> ArchitecturalComponentIds { get; init; } = Array.Empty<string>();
    public ArchitectureClassificationStatus ClassificationStatus { get; init; } = ArchitectureClassificationStatus.Unknown;
    public ArchitecturalComponentConfidenceSummary ClassificationConfidence { get; init; } =
        ArchitecturalComponentConfidenceSummary.Empty;
    public int ClassifiedLeafCount { get; init; }
    public int UnknownLeafCount { get; init; }
    public int ConflictingLeafCount { get; init; }
    public string? ModulePath { get; init; }
    public string? ResourceProvider { get; init; }
    public string? ResourceIdentity { get; init; }
    public string? ResourceKind { get; init; }
    public bool IsTestScoped { get; init; }
}
