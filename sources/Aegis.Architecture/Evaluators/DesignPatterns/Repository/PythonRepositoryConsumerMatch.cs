using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Evaluators.DesignPatterns.Repository;

/// <summary>A uniquely resolved constructor-annotation dependency on a configured repository contract.</summary>
public sealed record PythonRepositoryConsumerMatch(
    SemanticSymbol Consumer,
    SemanticSymbol Contract,
    SemanticTypeIdentity ContractTypeIdentity);
