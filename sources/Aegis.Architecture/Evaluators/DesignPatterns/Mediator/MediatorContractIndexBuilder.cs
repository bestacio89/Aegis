using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// Builds the C# mediator contract and call-evidence view from one semantic context.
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
        var dispatchCalls = new List<MediatorDispatchCallMatch>();
        var directHandlerCalls = new List<MediatorDirectHandlerCallMatch>();
        var isComplete = csharpRunIndexes.All(item => item.run.IsComplete);

        foreach (var (run, runIndex) in csharpRunIndexes)
        {
            var symbolsById = symbolIndex.ForRun(runIndex)
                .Where(item => !string.IsNullOrWhiteSpace(item.Symbol.Id))
                .GroupBy(item => item.Symbol.Id, StringComparer.Ordinal)
                .ToDictionary(
                    group => group.Key,
                    group => group.Select(item => item.Symbol).ToArray(),
                    StringComparer.Ordinal);

            var resolvedRelationships = run.Relationships
                .Select((relationship, index) => (relationship, index))
                .Where(item =>
                    item.relationship.ResolutionStatus == SemanticResolutionStatus.Resolved
                    && !string.IsNullOrWhiteSpace(item.relationship.SourceSymbolId)
                    && !string.IsNullOrWhiteSpace(item.relationship.TargetSymbolId))
                .ToArray();

            foreach (var item in resolvedRelationships.Where(item =>
                         item.relationship.Kind == SemanticRelationshipKind.Implements))
            {
                if (!TryGetSingleSymbol(symbolsById, item.relationship.SourceSymbolId, out var implementingSymbol)
                    || !TryGetSingleSymbol(symbolsById, item.relationship.TargetSymbolId!, out var contractSymbol))
                {
                    isComplete = false;
                    continue;
                }

                if (implementingSymbol.Origin == SemanticSymbolOrigin.External
                    || contractSymbol.Origin != SemanticSymbolOrigin.External)
                    continue;

                if (!TryResolveDefinition(contractSymbol, registry, null, out var candidates))
                {
                    if (candidates.Count > 1)
                    {
                        ambiguous.Add(new MediatorAmbiguousContract(
                            implementingSymbol,
                            contractSymbol,
                            Array.AsReadOnly(candidates.ToArray())));
                    }
                    else if (candidates.Count == 0
                        && !CSharpConstructedContractIdentity.TryParse(contractSymbol.QualifiedName, out _))
                    {
                        isComplete = false;
                    }

                    continue;
                }

                var definition = candidates[0];
                if (definition.Role is not (
                    MediatorContractRole.Message
                    or MediatorContractRole.Handler
                    or MediatorContractRole.Dispatcher
                    or MediatorContractRole.PipelineStage))
                    continue;

                string? handledMessageType = null;
                if (definition.HandledMessageTypeArgumentPosition is int argumentPosition)
                {
                    if (!CSharpConstructedContractIdentity.TryParse(contractSymbol.QualifiedName, out var identity)
                        || argumentPosition >= identity.TypeArguments.Count)
                    {
                        isComplete = false;
                        continue;
                    }

                    handledMessageType = identity.TypeArguments[argumentPosition];
                }

                var match = new MediatorContractMatch(implementingSymbol, definition, handledMessageType)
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

            foreach (var item in run.Relationships.Select((relationship, index) => (relationship, index)))
            {
                var relationship = item.relationship;
                if (relationship.Kind != SemanticRelationshipKind.Calls
                    || relationship.ResolutionStatus != SemanticResolutionStatus.Resolved
                    || string.IsNullOrWhiteSpace(relationship.SourceSymbolId)
                    || string.IsNullOrWhiteSpace(relationship.TargetSymbolId))
                {
                    continue;
                }

                if (!TryGetSingleSymbol(symbolsById, relationship.SourceSymbolId, out var caller)
                    || !TryGetSingleSymbol(symbolsById, relationship.TargetSymbolId, out var targetMethod))
                {
                    isComplete = false;
                    continue;
                }

                if (targetMethod.Kind == SemanticSymbolKind.Constructor
                    || targetMethod.DeclarationRole == SemanticDeclarationRole.Constructor)
                {
                    continue;
                }

                if (!IsMethod(targetMethod))
                {
                    isComplete = false;
                    continue;
                }

                if (targetMethod.ContainingSymbolId is null
                    || !TryGetSingleSymbol(symbolsById, targetMethod.ContainingSymbolId, out var targetType))
                {
                    isComplete = false;
                    continue;
                }

                var evidence = new SemanticRelationshipEvidence(
                    runIndex,
                    item.index,
                    run.RunId,
                    run.Language,
                    run.EngineId,
                    run.ProjectPath,
                    run.Status,
                    relationship);

                var dispatcher = ResolveCallContract(
                    targetMethod,
                    targetType,
                    resolvedRelationships,
                    symbolsById,
                    registry,
                    MediatorContractRole.Dispatcher);

                if (dispatcher.Ambiguous)
                {
                    isComplete = false;
                    continue;
                }

                if (dispatcher.ContractType is not null && dispatcher.Definition is not null)
                {
                    dispatchCalls.Add(new MediatorDispatchCallMatch(
                        evidence,
                        caller,
                        targetMethod,
                        dispatcher.ContractType,
                        dispatcher.Definition));
                }

                var handler = ResolveCallContract(
                    targetMethod,
                    targetType,
                    resolvedRelationships,
                    symbolsById,
                    registry,
                    MediatorContractRole.Handler);

                if (handler.Ambiguous)
                {
                    isComplete = false;
                    continue;
                }

                if (handler.ContractType is not null && handler.Definition is not null)
                {
                    directHandlerCalls.Add(new MediatorDirectHandlerCallMatch(
                        evidence,
                        caller,
                        targetMethod,
                        handler.ContractType,
                        handler.Definition,
                        handler.IsImplementation ? targetType : null));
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
            SortDispatchCalls(dispatchCalls),
            SortDirectHandlerCalls(directHandlerCalls),
            !isComplete
                ? MediatorContractIndexStatus.Incomplete
                : messages.Count == 0
                    && handlers.Count == 0
                    && dispatchers.Count == 0
                    && pipelineStages.Count == 0
                    && ambiguous.Count == 0
                    && dispatchCalls.Count == 0
                    && directHandlerCalls.Count == 0
                    ? MediatorContractIndexStatus.NotApplicable
                    : MediatorContractIndexStatus.Complete);
    }

    private static (
        SemanticSymbol? ContractType,
        MediatorContractDefinition? Definition,
        bool IsImplementation,
        bool Ambiguous)
        ResolveCallContract(
            SemanticSymbol targetMethod,
            SemanticSymbol targetType,
            IReadOnlyList<(SemanticRelationship relationship, int index)> resolvedRelationships,
            IReadOnlyDictionary<string, SemanticSymbol[]> symbolsById,
            MediatorContractRegistry registry,
            MediatorContractRole role)
    {
        if (!CSharpConstructedContractIdentity.TryParse(targetType.QualifiedName, out var targetIdentity))
            return (null, null, false, false);

        var directCandidates = registry.FindExact(
                "C#",
                targetIdentity.DefinitionName,
                targetIdentity.GenericArity)
            .Where(definition => definition.Role == role)
            .ToArray();

        if (directCandidates.Length > 1)
            return (null, null, false, true);

        if (directCandidates.Length == 1)
            return (targetType, directCandidates[0], false, false);

        var implementationCandidates = new List<(SemanticSymbol ContractType, MediatorContractDefinition Definition)>();
        foreach (var item in resolvedRelationships.Where(item =>
                     item.relationship.Kind == SemanticRelationshipKind.ImplementsMember
                     && StringComparer.Ordinal.Equals(item.relationship.SourceSymbolId, targetMethod.Id)))
        {
            if (!TryGetSingleSymbol(symbolsById, item.relationship.TargetSymbolId!, out var contractMethod)
                || contractMethod.ContainingSymbolId is null
                || !TryGetSingleSymbol(symbolsById, contractMethod.ContainingSymbolId, out var contractType)
                || !CSharpConstructedContractIdentity.TryParse(contractType.QualifiedName, out var contractIdentity))
            {
                continue;
            }

            var definitions = registry.FindExact(
                    "C#",
                    contractIdentity.DefinitionName,
                    contractIdentity.GenericArity)
                .Where(definition => definition.Role == role)
                .ToArray();

            if (definitions.Length > 1)
                return (null, null, true, true);

            if (definitions.Length == 1)
                implementationCandidates.Add((contractType, definitions[0]));
        }

        var distinctCandidates = implementationCandidates
            .GroupBy(candidate => (
                candidate.ContractType.Id,
                candidate.Definition.FullyQualifiedName,
                candidate.Definition.GenericArity))
            .Select(group => group.First())
            .ToArray();

        return distinctCandidates.Length switch
        {
            0 => (null, null, false, false),
            1 => (
                distinctCandidates[0].ContractType,
                distinctCandidates[0].Definition,
                true,
                false),
            _ => (null, null, true, true)
        };
    }

    private static bool TryResolveDefinition(
        SemanticSymbol contractSymbol,
        MediatorContractRegistry registry,
        MediatorContractRole? role,
        out IReadOnlyList<MediatorContractDefinition> candidates)
    {
        if (!CSharpConstructedContractIdentity.TryParse(contractSymbol.QualifiedName, out var identity))
        {
            candidates = Array.Empty<MediatorContractDefinition>();
            return false;
        }

        candidates = registry.FindExact("C#", identity.DefinitionName, identity.GenericArity)
            .Where(definition => role is null || definition.Role == role)
            .ToArray();
        return candidates.Count == 1;
    }

    private static bool TryGetSingleSymbol(
        IReadOnlyDictionary<string, SemanticSymbol[]> symbolsById,
        string symbolId,
        out SemanticSymbol symbol)
    {
        if (symbolsById.TryGetValue(symbolId, out var matches) && matches.Length == 1)
        {
            symbol = matches[0];
            return true;
        }

        symbol = null!;
        return false;
    }

    private static bool IsMethod(SemanticSymbol symbol) =>
        symbol.Kind == SemanticSymbolKind.Method
        && symbol.DeclarationRole == SemanticDeclarationRole.Method;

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

    private static IReadOnlyList<MediatorDispatchCallMatch> SortDispatchCalls(
        IEnumerable<MediatorDispatchCallMatch> matches) =>
        Array.AsReadOnly(matches
            .OrderBy(item => item.Evidence.RunIndex)
            .ThenBy(item => item.Evidence.RelationshipIndex)
            .ThenBy(item => item.Definition.FullyQualifiedName, StringComparer.Ordinal)
            .ToArray());

    private static IReadOnlyList<MediatorDirectHandlerCallMatch> SortDirectHandlerCalls(
        IEnumerable<MediatorDirectHandlerCallMatch> matches) =>
        Array.AsReadOnly(matches
            .OrderBy(item => item.Evidence.RunIndex)
            .ThenBy(item => item.Evidence.RelationshipIndex)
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
            Array.Empty<MediatorDispatchCallMatch>(),
            Array.Empty<MediatorDirectHandlerCallMatch>(),
            status);
}
