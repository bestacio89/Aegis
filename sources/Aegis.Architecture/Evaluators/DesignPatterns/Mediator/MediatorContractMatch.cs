using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

public sealed record MediatorContractMatch(
    SemanticSymbol ImplementingSymbol,
    MediatorContractDefinition Definition,
    string? HandledMessageType)
{
    /// <summary>
    /// Exact provider-emitted identity of the constructed contract type that was
    /// resolved for this implementation. Consumers must treat it as opaque.
    /// </summary>
    public string ContractTypeIdentity { get; init; } = string.Empty;

    /// <summary>Structural identity of the handled message type argument, when resolved.</summary>
    public SemanticTypeIdentity? HandledMessageTypeIdentity { get; init; }
}
