using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// One production semantic dependency between distinct logical architectural
/// components assigned to different architectural roles. The projection retains
/// source relationship references rather than reconstructing evidence from counts.
/// </summary>
public sealed record MediatorLayerCouplingEdgeProjection(
    string SourceComponentId,
    string SourceComponentName,
    string SourceLayer,
    string TargetComponentId,
    string TargetComponentName,
    string TargetLayer,
    int RelationshipCount,
    int ResolvedRelationshipCount,
    int PartiallyResolvedRelationshipCount,
    int UnreferencedRelationshipCount,
    IReadOnlyList<SemanticRelationshipReference> ContributingRelationships,
    IReadOnlyList<string> EvidenceFiles);
