using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// Correlates one registration declaration with one resolved mediator handler contract.
/// The registration remains source evidence and is not proof of runtime container state.
/// </summary>
public sealed record MediatorRegistrationMatch(
    SemanticRegistrationEvidence Registration,
    MediatorContractMatch HandlerContract,
    MediatorRegistrationCorrelationKind CorrelationKind);
