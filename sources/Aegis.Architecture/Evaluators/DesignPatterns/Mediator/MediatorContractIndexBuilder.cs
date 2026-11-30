using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// Builds the C# mediator contract view from existing semantic relationships.
/// Compiler-specific display syntax is normalized only within this C# boundary.
/// </summary>
public static class MediatorContractIndexBuilder
{
    public static MediatorContractIndex Build(
        ProjectArchitectureContext context,
        MediatorContractRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(registry);

        var semanticRuns = context.SemanticAnalysisRuns;
        var symbolIndex = context.SemanticSymbolIndex;
        if (symbolIndex is null || semanticRuns.Count == 0)
            return Empty(MediatorContractIndexStatus.Incomplete);

        var csharpRunIndexes = semanticRuns
            .Select((run, index) => (run, index))
            .Where(item => string.Equals(item.run.Language, "C#", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        if (csharpRunIndexes.Length == 0)
            return Empty(MediatorContractIndexStatus.Incomplete);

        var messages = new List<MediatorContractMatch>();
        var handlers = new List<MediatorContractMatch>();
        var dispatchers = new List<MediatorContractMatch>();
        var pipelineStages = new List<MediatorContractMatch>();
        var ambiguous = new List<MediatorAmbiguousContract>();
        var registrationMatches = new List<MediatorRegistrationMatch>();
        var isComplete = csharpRunIndexes.All(item => item.run.IsComplete);

        foreach (var (run, runIndex) in csharpRunIndexes)
        {
            var occurrences = symbolIndex.ForRun(runIndex);
            var symbolsById = occurrences
                .Where(item => !string.IsNullOrWhiteSpace(item.Symbol.Id))
                .GroupBy(item => item.Symbol.Id, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);

            foreach (var relationship in run.Relationships)
            {
                if (relationship.Kind != SemanticRelationshipKind.Implements)
                    continue;

                if (relationship.ResolutionStatus != SemanticResolutionStatus.Resolved
                    || string.IsNullOrWhiteSpace(relationship.SourceSymbolId)
                    || string.IsNullOrWhiteSpace(relationship.TargetSymbolId))
                {
                    isComplete = false;
                    continue;
                }

                if (!symbolsById.TryGetValue(relationship.SourceSymbolId, out var sourceMatches)
                    || sourceMatches.Length != 1
                    || !symbolsById.TryGetValue(relationship.TargetSymbolId, out var targetMatches)
                    || targetMatches.Length != 1)
                {
                    isComplete = false;
                    continue;
                }

                var implementingSymbol = sourceMatches[0].Symbol;
                var contractSymbol = targetMatches[0].Symbol;
                if (implementingSymbol.Origin is SemanticSymbolOrigin.External
                    || contractSymbol.Origin is not SemanticSymbolOrigin.External)
                    continue;

                if (!CSharpConstructedContractIdentity.TryParse(
                    contractSymbol.QualifiedName,
                    out var identity))
                {
                    isComplete = false;
                    continue;
                }

                var candidates = registry.FindExact("C#", identity.DefinitionName, identity.GenericArity);
                if (candidates.Count == 0)
                    continue;

                if (candidates.Count > 1)
                {
                    ambiguous.Add(new MediatorAmbiguousContract(
                        implementingSymbol,
                        contractSymbol,
                        Array.AsReadOnly(candidates.ToArray())));
                    continue;
                }

                var definition = candidates[0];
                if (definition.Role is not (
                    MediatorContractRole.Message
                    or MediatorContractRole.Handler
                    or MediatorContractRole.Dispatcher
                    or MediatorContractRole.PipelineStage))
                {
                    continue;
                }

                string? handledMessageType = null;
                if (definition.HandledMessageTypeArgumentPosition is int argumentPosition)
                {
                    if (argumentPosition >= identity.TypeArguments.Count)
                    {
                        isComplete = false;
                        continue;
                    }

                    handledMessageType = identity.TypeArguments[argumentPosition];
                }

                var match = new MediatorContractMatch(
                    implementingSymbol,
                    definition,
                    handledMessageType)
                {
                    ContractTypeIdentity = contractSymbol.QualifiedName
                };

                switch (definition.Role)
                {
                    case MediatorContractRole.Message:
                        messages.Add(match);
                        break;
                    case MediatorContractRole.Handler:
                        handlers.Add(match);
                        AddRegistrationMatches(run.Registrations, match, registrationMatches);
                        break;
                    case MediatorContractRole.Dispatcher:
                        dispatchers.Add(match);
                        break;
                    case MediatorContractRole.PipelineStage:
                        pipelineStages.Add(match);
                        break;
                }
            }
        }

        return new MediatorContractIndex(
            Sort(messages),
            Sort(handlers),
            Sort(dispatchers),
            Sort(pipelineStages),
            Array.AsReadOnly(ambiguous
                .OrderBy(item => item.ImplementingSymbol.QualifiedName, StringComparer.Ordinal)
                .ThenBy(item => item.ContractSymbol.QualifiedName, StringComparer.Ordinal)
                .ToArray()),
            Array.AsReadOnly(registrationMatches
                .OrderBy(item => item.HandlerContract.ImplementingSymbol.QualifiedName, StringComparer.Ordinal)
                .ThenBy(item => item.Registration.RegistrationCallSiteId, StringComparer.Ordinal)
                .ThenBy(item => item.CorrelationKind)
                .ToArray()),
            !isComplete
                ? MediatorContractIndexStatus.Incomplete
                : messages.Count == 0
                    && handlers.Count == 0
                    && dispatchers.Count == 0
                    && pipelineStages.Count == 0
                    && ambiguous.Count == 0
                    ? MediatorContractIndexStatus.NotApplicable
                    : MediatorContractIndexStatus.Complete);
    }

    private static void AddRegistrationMatches(
        IReadOnlyList<SemanticRegistrationEvidence> registrations,
        MediatorContractMatch handler,
        ICollection<MediatorRegistrationMatch> matches)
    {
        var implementationIdentity = handler.ImplementingSymbol.QualifiedName;
        if (string.IsNullOrWhiteSpace(implementationIdentity)
            || string.IsNullOrWhiteSpace(handler.ContractTypeIdentity))
            return;

        foreach (var registration in registrations)
        {
            if (registration.ResolutionStatus != SemanticResolutionStatus.Resolved
                || string.IsNullOrWhiteSpace(registration.RegistrationCallSiteId)
                || !StringComparer.Ordinal.Equals(
                    registration.ImplementationTypeIdentity,
                    implementationIdentity))
            {
                continue;
            }

            if (registration.Mechanism == SemanticRegistrationMechanism.ExplicitTypeMapping
                && StringComparer.Ordinal.Equals(
                    registration.RegisteredServiceTypeIdentity,
                    handler.ContractTypeIdentity))
            {
                matches.Add(new MediatorRegistrationMatch(
                    registration,
                    handler,
                    MediatorRegistrationCorrelationKind.ServiceContractMapping));
                continue;
            }

            if (registration.Mechanism == SemanticRegistrationMechanism.SelfRegistration
                && StringComparer.Ordinal.Equals(
                    registration.RegisteredServiceTypeIdentity,
                    implementationIdentity))
            {
                matches.Add(new MediatorRegistrationMatch(
                    registration,
                    handler,
                    MediatorRegistrationCorrelationKind.SelfRegisteredImplementation));
            }
        }
    }

    private static IReadOnlyList<MediatorContractMatch> Sort(
        IEnumerable<MediatorContractMatch> matches) =>
        Array.AsReadOnly(matches
            .OrderBy(item => item.ImplementingSymbol.QualifiedName, StringComparer.Ordinal)
            .ThenBy(item => item.Definition.FullyQualifiedName, StringComparer.Ordinal)
            .ToArray());

    private static MediatorContractIndex Empty(MediatorContractIndexStatus status) =>
        new(
            Array.Empty<MediatorContractMatch>(),
            Array.Empty<MediatorContractMatch>(),
            Array.Empty<MediatorContractMatch>(),
            Array.Empty<MediatorContractMatch>(),
            Array.Empty<MediatorAmbiguousContract>(),
            Array.Empty<MediatorRegistrationMatch>(),
            status);
}
