using Aegis.Shared.Architecture.Models;
using Aegis.Shared.Architecture.Models.Policies.Architecture;

namespace Aegis.Architecture.Evaluators.DesignPatterns.Repository;

/// <summary>
/// Multiple policy definitions matched the same resolved Python base identity.
/// </summary>
public sealed record PythonRepositoryContractAmbiguity(
    SemanticSymbol Implementation,
    SemanticSymbol Contract,
    IReadOnlyList<PythonRepositoryContractDefinition> Candidates);
