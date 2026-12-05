using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Aegis.Shared.Architecture.Models.Policies.Architecture;

namespace Aegis.Architecture.Evaluators.DesignPatterns.Repository;

/// <summary>
/// Correlates resolved Python implementation inheritance and constructor annotations
/// with explicitly configured repository contract identities. It does not infer
/// Protocol conformance, dependency injection or runtime behavior.
/// </summary>
public static class PythonRepositoryContractIndexBuilder
{
    public static PythonRepositoryContractIndex Build(
        IEnumerable<SemanticAnalysisRun> semanticRuns,
        IReadOnlyCollection<PythonRepositoryContractDefinition> definitions)
    {
        ArgumentNullException.ThrowIfNull(semanticRuns);
        ArgumentNullException.ThrowIfNull(definitions);

        var runs = semanticRuns
            .Where(run => StringComparer.OrdinalIgnoreCase.Equals(run.Language, "Python"))
            .ToArray();

        var matches = new List<PythonRepositoryContractMatch>();
        var ambiguities = new List<PythonRepositoryContractAmbiguity>();
        var complete = runs.Length > 0
            && definitions.Count > 0
            && runs.All(run => run.IsComplete);

        foreach (var run in runs)
        {
            var symbolsById = run.Symbols
                .Where(symbol => !string.IsNullOrWhiteSpace(symbol.Id))
                .GroupBy(symbol => symbol.Id, StringComparer.Ordinal)
                .ToDictionary(
                    group => group.Key,
                    group => group.ToArray(),
                    StringComparer.Ordinal);

            foreach (var relationship in run.Relationships.Where(
                item => item.Kind == SemanticRelationshipKind.Inherits))
            {
                if (relationship.ResolutionStatus != SemanticResolutionStatus.Resolved)
                {
                    complete = false;
                    continue;
                }

                if (!TryGetSingleSymbol(
                        symbolsById,
                        relationship.SourceSymbolId,
                        out var implementation)
                    || !TryGetSingleSymbol(
                        symbolsById,
                        relationship.TargetSymbolId,
                        out var contract))
                {
                    complete = false;
                    continue;
                }

                if (!StringComparer.OrdinalIgnoreCase.Equals(
                        implementation.Language,
                        "Python")
                    || implementation.Origin == SemanticSymbolOrigin.External
                    || implementation.IsTestCode
                    || relationship.IsTestCode)
                {
                    continue;
                }

                var identity = relationship.TargetTypeIdentity;
                if (identity is null
                    || identity.Kind != SemanticTypeIdentityKind.NamedType
                    || identity.ResolutionStatus != SemanticEvidenceResolutionStatus.Resolved
                    || string.IsNullOrWhiteSpace(identity.DefinitionName)
                    || !AreTypeArgumentsResolved(identity))
                {
                    complete = false;
                    continue;
                }

                var candidates = definitions
                    .Where(definition =>
                        StringComparer.Ordinal.Equals(
                            definition.FullyQualifiedName,
                            identity.DefinitionName)
                        && definition.GenericArity == identity.GenericArity)
                    .ToArray();

                if (candidates.Length == 0)
                    continue;

                if (candidates.Length > 1)
                {
                    ambiguities.Add(new PythonRepositoryContractAmbiguity(
                        implementation,
                        contract,
                        Array.AsReadOnly(candidates)));
                    complete = false;
                    continue;
                }

                matches.Add(new PythonRepositoryContractMatch(
                    implementation,
                    contract,
                    identity));
            }
        }

        var consumers = new List<PythonRepositoryConsumerMatch>();
        var consumerAmbiguities = new List<PythonRepositoryConsumerAmbiguity>();

        foreach (var run in runs)
        {
            var symbolsById = run.Symbols
                .Where(symbol => !string.IsNullOrWhiteSpace(symbol.Id))
                .GroupBy(symbol => symbol.Id, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);

            foreach (var relationship in run.Relationships.Where(
                item => item.Kind == SemanticRelationshipKind.UsesAnnotation))
            {
                if (relationship.ResolutionStatus != SemanticResolutionStatus.Resolved)
                {
                    complete = false;
                    continue;
                }

                if (!TryGetSingleSymbol(symbolsById, relationship.SourceSymbolId, out var consumer)
                    || !TryGetSingleSymbol(symbolsById, relationship.TargetSymbolId, out var contract))
                {
                    complete = false;
                    continue;
                }

                if (!StringComparer.OrdinalIgnoreCase.Equals(consumer.Language, "Python")
                    || consumer.Origin == SemanticSymbolOrigin.External
                    || consumer.IsTestCode
                    || relationship.IsTestCode)
                    continue;

                var identity = relationship.TargetTypeIdentity;
                if (identity is null
                    || identity.Kind != SemanticTypeIdentityKind.NamedType
                    || identity.ResolutionStatus != SemanticEvidenceResolutionStatus.Resolved
                    || string.IsNullOrWhiteSpace(identity.DefinitionName)
                    || !AreTypeArgumentsResolved(identity))
                {
                    complete = false;
                    continue;
                }

                var candidates = definitions.Where(definition =>
                    StringComparer.Ordinal.Equals(definition.FullyQualifiedName, identity.DefinitionName)
                    && definition.GenericArity == identity.GenericArity).ToArray();

                if (candidates.Length == 0)
                    continue;
                if (candidates.Length > 1)
                {
                    consumerAmbiguities.Add(new PythonRepositoryConsumerAmbiguity(
                        consumer, contract, Array.AsReadOnly(candidates)));
                    complete = false;
                    continue;
                }

                consumers.Add(new PythonRepositoryConsumerMatch(consumer, contract, identity));
            }
        }

        return new PythonRepositoryContractIndex(
            Array.AsReadOnly(matches
                .OrderBy(match => match.Implementation.QualifiedName, StringComparer.Ordinal)
                .ThenBy(match => match.Contract.QualifiedName, StringComparer.Ordinal)
                .ToArray()),
            Array.AsReadOnly(ambiguities
                .OrderBy(item => item.Implementation.QualifiedName, StringComparer.Ordinal)
                .ThenBy(item => item.Contract.QualifiedName, StringComparer.Ordinal)
                .ToArray()),
            complete)
        {
            Consumers = Array.AsReadOnly(consumers
                .OrderBy(item => item.Consumer.QualifiedName, StringComparer.Ordinal)
                .ThenBy(item => item.Contract.QualifiedName, StringComparer.Ordinal)
                .ToArray()),
            ConsumerAmbiguities = Array.AsReadOnly(consumerAmbiguities
                .OrderBy(item => item.Consumer.QualifiedName, StringComparer.Ordinal)
                .ThenBy(item => item.Contract.QualifiedName, StringComparer.Ordinal)
                .ToArray())
        };
    }

    private static bool AreTypeArgumentsResolved(SemanticTypeIdentity identity) =>
        identity.TypeArguments.All(argument =>
            argument.ResolutionStatus == SemanticEvidenceResolutionStatus.Resolved
            && AreTypeArgumentsResolved(argument));

    private static bool TryGetSingleSymbol(
        IReadOnlyDictionary<string, SemanticSymbol[]> symbolsById,
        string? symbolId,
        out SemanticSymbol symbol)
    {
        if (!string.IsNullOrWhiteSpace(symbolId)
            && symbolsById.TryGetValue(symbolId, out var candidates)
            && candidates.Length == 1)
        {
            symbol = candidates[0];
            return true;
        }

        symbol = null!;
        return false;
    }
}
