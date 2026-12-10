namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// Snapshot-scoped, run-isolated Mediator applicability candidates and the
/// diagnostics that determine whether a project-wide count is defensible.
/// Candidate records may be retained for investigation when the overall
/// projection is incomplete; CandidateCount is then unavailable.
/// </summary>
public sealed record MediatorApplicabilityCandidateProjection(
    MediatorApplicabilityProjectionStatus Status,
    IReadOnlyList<MediatorApplicabilityCandidate> Candidates,
    IReadOnlyList<MediatorApplicabilityProjectionDiagnostic> Diagnostics,
    MediatorApplicabilityCoverageSummary Coverage)
{
    public bool IsComplete => Status == MediatorApplicabilityProjectionStatus.Complete;

    public int ObservedCandidateCount => Candidates.Count;

    public int? CandidateCount => IsComplete ? Candidates.Count : null;
}
