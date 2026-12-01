namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// Snapshot-scoped ownership projection for semantic declaration occurrences.
/// It preserves unresolved and ambiguous classifications instead of silently
/// assigning declarations to a guessed architectural component.
/// </summary>
public sealed record MediatorApplicabilityOwnershipProjection(
    IReadOnlyList<MediatorApplicabilitySymbolOwnership> Symbols)
{
    public int ResolvedProductionSymbolCount =>
        Symbols.Count(symbol => symbol.IsResolvedProduction);

    public int UnclassifiedSymbolCount =>
        Symbols.Count(symbol =>
            symbol.Status is MediatorApplicabilityOwnershipStatus.MissingCodeContainer
                or MediatorApplicabilityOwnershipStatus.AmbiguousCodeContainer
                or MediatorApplicabilityOwnershipStatus.MissingMembership
                or MediatorApplicabilityOwnershipStatus.AmbiguousMembership
                or MediatorApplicabilityOwnershipStatus.UnclassifiedMembership
                or MediatorApplicabilityOwnershipStatus.MissingArchitecturalComponent
                or MediatorApplicabilityOwnershipStatus.AmbiguousArchitecturalComponent
                or MediatorApplicabilityOwnershipStatus.MissingArchitecturalRole);

    public int UnknownOwnershipSymbolCount =>
        Symbols.Count(symbol =>
            symbol.Status == MediatorApplicabilityOwnershipStatus.UnknownSourceOwnership);
}
