using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// Correlates resolved call occurrences with mediator contracts using provider-neutral
/// semantic identities. Method implementation correlation requires explicit
/// ImplementsMember evidence and a matching type-level Implements relationship.
/// Direct contract calls also require the target method's containing declaration
/// to have the same resolved structural type identity as the call receiver. Results are static
/// source evidence and never assert runtime dispatch or method execution.
/// </summary>
public static class MediatorSemanticCallCorrelator
{
    public static IReadOnlyList<MediatorSemanticCallCorrelation> Correlate(
        SemanticRelationshipEvidenceRegistry relationshipRegistry,
        SemanticSymbolIndex symbolIndex,
        MediatorContractRegistry contractRegistry)
    {
        ArgumentNullException.ThrowIfNull(relationshipRegistry);
        ArgumentNullException.ThrowIfNull(symbolIndex);
        ArgumentNullException.ThrowIfNull(contractRegistry);

        var results = new List<MediatorSemanticCallCorrelation>();
        foreach (var runGroup in relationshipRegistry.Evidence.GroupBy(item => item.RunIndex))
        {
            var runEvidence = runGroup.ToArray();
            var symbols = symbolIndex.ForRun(runGroup.Key)
                .Where(item => !string.IsNullOrWhiteSpace(item.Symbol.Id))
                .GroupBy(item => item.Symbol.Id, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Select(item => item.Symbol).ToArray(),
                    StringComparer.Ordinal);
            var implementations = runEvidence
                .Where(item => item.Relationship.Kind == SemanticRelationshipKind.ImplementsMember
                    && item.Relationship.ResolutionStatus == SemanticResolutionStatus.Resolved)
                .ToArray();

            foreach (var evidence in runEvidence.Where(item =>
                         item.Relationship.Kind == SemanticRelationshipKind.Calls))
            {
                results.Add(CorrelateCall(evidence, runEvidence, implementations, symbols, contractRegistry));
            }
        }

        return Array.AsReadOnly(results
            .OrderBy(item => item.Evidence.RunIndex)
            .ThenBy(item => item.Evidence.RelationshipIndex)
            .ToArray());
    }

    private static MediatorSemanticCallCorrelation CorrelateCall(
        SemanticRelationshipEvidence evidence,
        IReadOnlyList<SemanticRelationshipEvidence> runEvidence,
        IReadOnlyList<SemanticRelationshipEvidence> implementationEvidence,
        IReadOnlyDictionary<string, SemanticSymbol[]> symbols,
        MediatorContractRegistry contractRegistry)
    {
        var relationship = evidence.Relationship;
        if (relationship.ResolutionStatus != SemanticResolutionStatus.Resolved
            || string.IsNullOrWhiteSpace(relationship.SourceSymbolId)
            || string.IsNullOrWhiteSpace(relationship.TargetSymbolId)
            || !TryGetSingle(symbols, relationship.SourceSymbolId, out var caller)
            || !TryGetSingle(symbols, relationship.TargetSymbolId, out var targetMethod)
            || relationship.ReceiverTypeIdentity is null)
        {
            return Result(MediatorSemanticCallCorrelationStatus.Unavailable, evidence,
                null, null, Unavailable(), null, false);
        }

        var directMatch = MediatorContractMatcher.Match(
            evidence.Language, relationship.ReceiverTypeIdentity, contractRegistry);
        var isDirectContractMember =
            !string.IsNullOrWhiteSpace(relationship.ReceiverTypeSymbolId)
            && TryGetSingle(symbols, relationship.ReceiverTypeSymbolId, out _)
            && !string.IsNullOrWhiteSpace(targetMethod.ContainingSymbolId)
            && TryGetSingle(symbols, targetMethod.ContainingSymbolId, out _)
            && relationship.ReceiverTypeIdentity.ResolutionStatus
                == SemanticEvidenceResolutionStatus.Resolved
            && relationship.TargetTypeIdentity?.ResolutionStatus
                == SemanticEvidenceResolutionStatus.Resolved
            && AreEquivalentTypeIdentities(
                relationship.ReceiverTypeIdentity,
                relationship.TargetTypeIdentity);

        if (isDirectContractMember && IsSupportedRole(directMatch))
        {
            return Result(MediatorSemanticCallCorrelationStatus.Matched, evidence,
                caller, targetMethod, directMatch, null, false);
        }

        if (isDirectContractMember && directMatch.Status == MediatorContractMatchStatus.Ambiguous)
        {
            return Result(MediatorSemanticCallCorrelationStatus.Ambiguous, evidence,
                caller, targetMethod, directMatch, null, false);
        }

        if (implementationEvidence.Count == 0)
        {
            return Result(MediatorSemanticCallCorrelationStatus.Unavailable, evidence,
                caller, targetMethod, Unavailable(), null, false);
        }

        if (string.IsNullOrWhiteSpace(relationship.ReceiverTypeSymbolId))
        {
            return Result(MediatorSemanticCallCorrelationStatus.Unavailable, evidence,
                caller, targetMethod, Unavailable(), null, false);
        }

        var candidates = new List<(SemanticSymbol ContractMember, MediatorContractMatchResolution Match)>();
        var unavailable = false;
        foreach (var implementation in implementationEvidence.Where(item =>
                     StringComparer.Ordinal.Equals(
                         item.Relationship.SourceSymbolId, targetMethod.Id)))
        {
            var contractMemberId = implementation.Relationship.TargetSymbolId;
            if (string.IsNullOrWhiteSpace(contractMemberId)
                || !TryGetSingle(symbols, contractMemberId, out var contractMember)
                || string.IsNullOrWhiteSpace(contractMember.ContainingSymbolId))
            {
                unavailable = true;
                continue;
            }

            var contractTypeId = contractMember.ContainingSymbolId;
            if (string.IsNullOrWhiteSpace(contractTypeId)
                || !TryGetSingle(symbols, contractTypeId, out _))
            {
                unavailable = true;
                continue;
            }

            var contractMemberTypeIdentity = implementation.Relationship.TargetTypeIdentity;
            if (contractMemberTypeIdentity is null
                || contractMemberTypeIdentity.ResolutionStatus
                    != SemanticEvidenceResolutionStatus.Resolved)
            {
                unavailable = true;
                continue;
            }

            var typeImplementations = runEvidence.Where(item =>
                    item.Relationship.Kind == SemanticRelationshipKind.Implements
                    && item.Relationship.ResolutionStatus == SemanticResolutionStatus.Resolved
                    && StringComparer.Ordinal.Equals(
                        item.Relationship.SourceSymbolId, relationship.ReceiverTypeSymbolId)
                    && AreEquivalentTypeIdentities(
                        item.Relationship.TargetTypeIdentity,
                        contractMemberTypeIdentity))
                .ToArray();

            if (typeImplementations.Length == 0)
                continue;

            foreach (var typeImplementation in typeImplementations)
            {
                var match = MediatorContractMatcher.Match(
                    evidence.Language,
                    typeImplementation.Relationship.TargetTypeIdentity!,
                    contractRegistry);
                if (IsSupportedRole(match))
                    candidates.Add((contractMember, match));
                else if (match.Status == MediatorContractMatchStatus.Ambiguous)
                    return Result(MediatorSemanticCallCorrelationStatus.Ambiguous, evidence,
                        caller, targetMethod, match, contractMember, true);
                else if (match.Status == MediatorContractMatchStatus.Unavailable)
                    unavailable = true;
            }
        }

        var distinct = candidates
            .GroupBy(item => (
                item.ContractMember.Id,
                item.Match.Definition!.Language,
                item.Match.Definition.FullyQualifiedName,
                item.Match.Definition.GenericArity,
                item.Match.ConstructedTypeIdentity!.DefinitionName))
            .Select(group => group.First())
            .ToArray();

        return distinct.Length switch
        {
            1 => Result(MediatorSemanticCallCorrelationStatus.Matched, evidence,
                caller, targetMethod, distinct[0].Match, distinct[0].ContractMember, true),
            > 1 => Result(MediatorSemanticCallCorrelationStatus.Ambiguous, evidence,
                caller, targetMethod, Unavailable(), null, true),
            _ when unavailable => Result(MediatorSemanticCallCorrelationStatus.Unavailable, evidence,
                caller, targetMethod, Unavailable(), null, false),
            _ => Result(MediatorSemanticCallCorrelationStatus.NoMatch, evidence,
                caller, targetMethod, directMatch, null, false)
        };
    }

    private static bool IsSupportedRole(MediatorContractMatchResolution match) =>
        match.Status == MediatorContractMatchStatus.Matched
        && match.Definition?.Role is MediatorContractRole.Dispatcher or MediatorContractRole.Handler;

    private static bool AreEquivalentTypeIdentities(
        SemanticTypeIdentity? left,
        SemanticTypeIdentity? right)
    {
        if (left is null || right is null
            || left.Kind != right.Kind
            || !StringComparer.Ordinal.Equals(left.DefinitionName, right.DefinitionName)
            || left.GenericArity != right.GenericArity
            || !StringComparer.Ordinal.Equals(left.SymbolIdentity, right.SymbolIdentity)
            || left.ArrayRank != right.ArrayRank
            || left.ResolutionStatus != right.ResolutionStatus
            || left.TypeArguments.Count != right.TypeArguments.Count)
        {
            return false;
        }

        for (var index = 0; index < left.TypeArguments.Count; index++)
        {
            if (!AreEquivalentTypeIdentities(
                    left.TypeArguments[index],
                    right.TypeArguments[index]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryGetSingle(
        IReadOnlyDictionary<string, SemanticSymbol[]> symbols,
        string symbolId,
        out SemanticSymbol symbol)
    {
        if (symbols.TryGetValue(symbolId, out var matches) && matches.Length == 1)
        {
            symbol = matches[0];
            return true;
        }

        symbol = null!;
        return false;
    }

    private static MediatorContractMatchResolution Unavailable() =>
        new(
            MediatorContractMatchStatus.Unavailable,
            null,
            null,
            null,
            Array.Empty<MediatorContractDefinition>());

    private static MediatorSemanticCallCorrelation Result(
        MediatorSemanticCallCorrelationStatus status,
        SemanticRelationshipEvidence evidence,
        SemanticSymbol? caller,
        SemanticSymbol? targetMethod,
        MediatorContractMatchResolution match,
        SemanticSymbol? contractMember,
        bool isImplementationCall) =>
        new(status, evidence, caller, targetMethod, match, contractMember, isImplementationCall);
}
