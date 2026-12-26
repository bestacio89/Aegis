using Aegis.Shared.Architecture.Enums;

namespace Aegis.Shared.Architecture.Models;

/// <summary>
/// One independently explainable architectural classification claim.
/// Evidence identifiers reference occurrences in snapshot-scoped evidence
/// registries; evidence itself is not copied.
/// </summary>
public sealed record ArchitecturalClassificationClaim
{
    /// <summary>Stable taxonomy value, such as Application or Messaging.</summary>
    public string Value { get; init; } = string.Empty;

    /// <summary>Stable rule identity that produced this claim.</summary>
    public string RuleId { get; init; } = string.Empty;

    /// <summary>Evidence-derived confidence for this claim, bounded to [0, 1].</summary>
    public double Confidence { get; init; }

    /// <summary>Human-readable explanation of the evidence supporting this claim.</summary>
    public string Explanation { get; init; } = string.Empty;

    /// <summary>
    /// Legacy declaration-occurrence identifiers. New claims should use
    /// <see cref="EvidenceReferences"/> to preserve the owning evidence source.
    /// </summary>
    public List<string> EvidenceIds { get; init; } = [];

    /// <summary>Typed references to declaration, relationship, and other evidence sources.</summary>
    public List<ArchitecturalClassificationEvidenceReference> EvidenceReferences { get; init; } = [];
}
