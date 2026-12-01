using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// One resolved source call site directly invoking a registered handler contract member
/// or a compiler-confirmed implementation of that member. It does not prove execution.
/// </summary>
public sealed record MediatorDirectHandlerCallMatch(
    SemanticRelationshipEvidence Evidence,
    SemanticSymbol CallerMethod,
    SemanticSymbol TargetMethod,
    SemanticSymbol HandlerContractSymbol,
    MediatorContractDefinition Definition,
    SemanticSymbol? HandlerImplementationSymbol);
