using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// Resolves one semantic declaration occurrence through its language-level code
/// container and declared logical architecture membership. The original source
/// occurrence and classification provenance remain available to downstream
/// projections.
/// </summary>
public sealed record MediatorApplicabilitySymbolOwnership(
    SemanticSymbolOccurrence Occurrence,
    MediatorApplicabilityOwnershipStatus Status,
    string? CodeComponentId,
    string? ArchitecturalComponentId,
    string? ArchitecturalComponentName,
    string? ArchitecturalRole,
    ArchitectureClassificationSource? ClassificationSource,
    double? ClassificationConfidence,
    string? ClassificationRuleId,
    string? ClassificationExplanation,
    ProjectSourceRootOwnership SourceOwnership)
{
    public bool IsResolvedProduction =>
        Status == MediatorApplicabilityOwnershipStatus.Resolved
        && SourceOwnership == ProjectSourceRootOwnership.Production
        && !string.IsNullOrWhiteSpace(ArchitecturalComponentId)
        && !string.IsNullOrWhiteSpace(ArchitecturalRole);
}
