using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

public sealed record MediatorContractMatch(
    SemanticSymbol ImplementingSymbol,
    MediatorContractDefinition Definition,
    string? HandledMessageType);
