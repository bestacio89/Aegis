using Aegis.Shared.Architecture.Models;
using Aegis.Shared.Architecture.Models.Policies.Architecture;

namespace Aegis.Architecture.Evaluators.DesignPatterns.Repository;

/// <summary>Ambiguous policy matches for a declared Python repository consumer dependency.</summary>
public sealed record PythonRepositoryConsumerAmbiguity(
    SemanticSymbol Consumer,
    SemanticSymbol Contract,
    IReadOnlyList<PythonRepositoryContractDefinition> Candidates);
