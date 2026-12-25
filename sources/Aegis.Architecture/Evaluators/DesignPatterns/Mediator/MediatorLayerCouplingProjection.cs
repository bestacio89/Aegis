namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// Snapshot-scoped projection of production dependencies crossing logical
/// architectural component roles. It does not infer that mediation is required
/// or that any observed dependency is an architectural violation.
/// </summary>
public sealed record MediatorLayerCouplingProjection(
    MediatorLayerCouplingProjectionStatus Status,
    IReadOnlyList<MediatorLayerCouplingEdgeProjection> Edges,
    int UnclassifiedDependencyCount)
{
    public int InterLayerDependencyCount => Edges.Count;

    public int InterLayerRelationshipCount =>
        Edges.Sum(edge => edge.RelationshipCount);

    public bool IsComplete =>
        Status == MediatorLayerCouplingProjectionStatus.Complete;
}
