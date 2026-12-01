namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// Describes whether a semantic declaration can be assigned to one production
/// logical architectural component without guessing.
/// </summary>
public enum MediatorApplicabilityOwnershipStatus
{
    Resolved,
    NotProjectOwned,
    MissingCodeContainer,
    AmbiguousCodeContainer,
    MissingMembership,
    AmbiguousMembership,
    UnclassifiedMembership,
    MissingArchitecturalComponent,
    AmbiguousArchitecturalComponent,
    MissingArchitecturalRole,
    UnknownSourceOwnership,
    TestOwned
}
