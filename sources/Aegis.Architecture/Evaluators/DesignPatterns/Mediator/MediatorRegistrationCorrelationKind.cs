namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// Describes how a source registration relates to a resolved mediator handler.
/// These values do not imply runtime service resolution or execution.
/// </summary>
public enum MediatorRegistrationCorrelationKind
{
    ServiceContractMapping = 0,
    SelfRegisteredImplementation = 1
}
