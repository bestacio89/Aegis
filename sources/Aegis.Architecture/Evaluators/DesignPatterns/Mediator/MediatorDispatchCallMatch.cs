using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// One resolved source call site targeting a method on a registered dispatcher contract.
/// This records source intent, not runtime dispatch or handler execution.
/// </summary>
public sealed record MediatorDispatchCallMatch(
    SemanticRelationshipEvidence Evidence,
    SemanticSymbol CallerMethod,
    SemanticSymbol TargetMethod,
    SemanticSymbol DispatcherContractSymbol,
    MediatorContractDefinition Definition);
