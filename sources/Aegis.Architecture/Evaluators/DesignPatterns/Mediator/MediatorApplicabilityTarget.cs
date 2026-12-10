namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// One distinct logical architectural component coordinated by a candidate
/// source method. Repeated calls to methods within this component are retained
/// as call evidence but do not increase the distinct-target count.
/// </summary>
public sealed record MediatorApplicabilityTarget(
    MediatorApplicabilitySymbolOwnership Ownership,
    IReadOnlyList<MediatorApplicabilityCallEvidence> Calls);
