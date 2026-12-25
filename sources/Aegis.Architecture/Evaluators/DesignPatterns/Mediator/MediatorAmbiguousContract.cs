using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

public sealed record MediatorAmbiguousContract(
    SemanticSymbol ImplementingSymbol,
    SemanticSymbol ContractSymbol,
    IReadOnlyList<MediatorContractDefinition> Candidates);
