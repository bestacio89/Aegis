namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// Snapshot-scoped projection of resolved mediator call-site evidence.
/// The projection reports source observations only and makes no runtime claims.
/// </summary>
public sealed record MediatorEvidenceProjection(
    MediatorContractIndexStatus IndexStatus,
    MediatorEvidenceProjectionStatus Status,
    IReadOnlyList<MediatorFileEvidenceProjection> Files,
    int UnattributedEvidenceCount,
    int AmbiguousFileCount,
    int DuplicateObservationsCollapsed)
{
    public bool HasCallEvidence =>
        UnattributedEvidenceCount > 0
        || Files.Any(file =>
            file.DispatchEvidenceIds.Count > 0
            || file.DirectHandlerEvidenceIds.Count > 0);
}
