namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>Outcome of matching a constructed semantic type to a mediator contract definition.</summary>
public enum MediatorContractMatchStatus
{
    Unavailable = 0,
    NoMatch = 1,
    Matched = 2,
    Ambiguous = 3
}
