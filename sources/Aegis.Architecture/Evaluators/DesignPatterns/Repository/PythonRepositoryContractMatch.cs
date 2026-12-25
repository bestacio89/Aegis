using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Evaluators.DesignPatterns.Repository;

/// <summary>
/// A uniquely resolved implementation-to-contract relationship.
/// </summary>
public sealed record PythonRepositoryContractMatch(
    SemanticSymbol Implementation,
    SemanticSymbol Contract,
    SemanticTypeIdentity ContractTypeIdentity);
