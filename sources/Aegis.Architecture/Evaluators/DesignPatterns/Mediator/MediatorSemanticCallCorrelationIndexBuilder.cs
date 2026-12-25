using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// Replaces the legacy call classification in the mediator contract index with
/// M8-C provider-neutral call correlations. Contract declarations and registration
/// evidence continue to come from the established index builder.
/// </summary>
public static class MediatorSemanticCallCorrelationIndexBuilder
{
    public static MediatorContractIndex Build(
        ProjectArchitectureContext context,
        MediatorContractRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(registry);

        var contractIndex = MediatorContractIndexBuilder.Build(context, registry);
        var symbolIndex = context.SemanticSymbolIndex;
        if (symbolIndex is null)
        {
            return WithCorrelations(
                contractIndex,
                Array.Empty<MediatorDispatchCallMatch>(),
                Array.Empty<MediatorDirectHandlerCallMatch>(),
                unavailableCount: 0,
                ambiguousCount: 0);
        }

        var relationshipRegistry = context.RelationshipEvidenceRegistry
            ?? SemanticRelationshipEvidenceRegistry.Create(context.SemanticAnalysisRuns);
        var correlations = MediatorSemanticCallCorrelator.Correlate(
            relationshipRegistry,
            symbolIndex,
            registry);

        var dispatchCalls = new List<MediatorDispatchCallMatch>();
        var directHandlerCalls = new List<MediatorDirectHandlerCallMatch>();
        var unavailableCount = 0;
        var ambiguousCount = 0;

        foreach (var correlation in correlations)
        {
            switch (correlation.Status)
            {
                case MediatorSemanticCallCorrelationStatus.Unavailable:
                    unavailableCount++;
                    continue;
                case MediatorSemanticCallCorrelationStatus.Ambiguous:
                    ambiguousCount++;
                    continue;
                case MediatorSemanticCallCorrelationStatus.NoMatch:
                    continue;
                case MediatorSemanticCallCorrelationStatus.Matched:
                    break;
                default:
                    throw new ArgumentOutOfRangeException(
                        nameof(correlation.Status),
                        correlation.Status,
                        "Unsupported mediator call correlation status.");
            }

            if (correlation.Caller is null
                || correlation.TargetMethod is null
                || correlation.ContractMatch.Definition is not { } definition)
            {
                unavailableCount++;
                continue;
            }

            var contractTypeId = correlation.IsImplementationCall
                ? correlation.ContractMember?.ContainingSymbolId
                : correlation.Evidence.Relationship.ReceiverTypeSymbolId;

            if (string.IsNullOrWhiteSpace(contractTypeId)
                || !TryGetSingleSymbol(
                    symbolIndex,
                    correlation.Evidence.RunIndex,
                    contractTypeId,
                    out var contractType))
            {
                unavailableCount++;
                continue;
            }

            switch (definition.Role)
            {
                case MediatorContractRole.Dispatcher:
                    dispatchCalls.Add(new MediatorDispatchCallMatch(
                        correlation.Evidence,
                        correlation.Caller,
                        correlation.TargetMethod,
                        contractType,
                        definition));
                    break;

                case MediatorContractRole.Handler:
                    SemanticSymbol? implementation = null;
                    if (correlation.IsImplementationCall)
                    {
                        if (string.IsNullOrWhiteSpace(
                                correlation.Evidence.Relationship.ReceiverTypeSymbolId)
                            || !TryGetSingleSymbol(
                                symbolIndex,
                                correlation.Evidence.RunIndex,
                                correlation.Evidence.Relationship.ReceiverTypeSymbolId,
                                out var resolvedImplementation))
                        {
                            unavailableCount++;
                            continue;
                        }

                        implementation = resolvedImplementation;
                    }

                    directHandlerCalls.Add(new MediatorDirectHandlerCallMatch(
                        correlation.Evidence,
                        correlation.Caller,
                        correlation.TargetMethod,
                        contractType,
                        definition,
                        implementation));
                    break;

                default:
                    unavailableCount++;
                    break;
            }
        }

        return WithCorrelations(
            contractIndex,
            Array.AsReadOnly(dispatchCalls.ToArray()),
            Array.AsReadOnly(directHandlerCalls.ToArray()),
            unavailableCount,
            ambiguousCount);
    }

    private static bool TryGetSingleSymbol(
        SemanticSymbolIndex symbolIndex,
        int runIndex,
        string symbolId,
        out SemanticSymbol symbol)
    {
        var matches = symbolIndex.ForRun(runIndex)
            .Where(item => StringComparer.Ordinal.Equals(item.Symbol.Id, symbolId))
            .Select(item => item.Symbol)
            .Take(2)
            .ToArray();

        if (matches.Length == 1)
        {
            symbol = matches[0];
            return true;
        }

        symbol = null!;
        return false;
    }

    private static MediatorContractIndex WithCorrelations(
        MediatorContractIndex source,
        IReadOnlyList<MediatorDispatchCallMatch> dispatchCalls,
        IReadOnlyList<MediatorDirectHandlerCallMatch> directHandlerCalls,
        int unavailableCount,
        int ambiguousCount)
    {
        var status = source.Status == MediatorContractIndexStatus.Incomplete
            || unavailableCount > 0
            || ambiguousCount > 0
                ? MediatorContractIndexStatus.Incomplete
                : source.Status;

        return new MediatorContractIndex(
            source.Messages,
            source.Handlers,
            source.Dispatchers,
            source.PipelineStages,
            source.AmbiguousContracts,
            source.RegistrationMatches,
            dispatchCalls,
            directHandlerCalls,
            status,
            unavailableCount,
            ambiguousCount);
    }
}
