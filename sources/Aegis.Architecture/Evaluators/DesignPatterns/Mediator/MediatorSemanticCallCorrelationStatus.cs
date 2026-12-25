namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>Outcome of correlating one resolved semantic call with a mediator contract.</summary>
public enum MediatorSemanticCallCorrelationStatus
{
    Unavailable = 0,
    NoMatch = 1,
    Matched = 2,
    Ambiguous = 3
}
