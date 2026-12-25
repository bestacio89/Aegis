namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// A production source method observed calling methods in at least two distinct
/// production logical architectural components across at least two known roles.
/// This is a review candidate, not proof that Mediator is the correct remedy.
/// </summary>
public sealed record MediatorApplicabilityCandidate(
    MediatorApplicabilitySymbolOwnership Source,
    IReadOnlyList<MediatorApplicabilityTarget> Targets)
{
    public int DistinctTargetComponentCount => Targets.Count;

    public int CallOccurrenceCount => Targets.Sum(target => target.Calls.Count);
}
