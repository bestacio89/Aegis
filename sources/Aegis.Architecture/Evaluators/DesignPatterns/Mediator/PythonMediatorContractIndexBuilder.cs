using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

public static class PythonMediatorContractIndexBuilder
{
    /// <summary>Correlates exact Python inheritance identities with Python mediator policy entries.</summary>
    public static MediatorContractIndex Build(ProjectArchitectureContext context, MediatorContractRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(registry);
        var runs = context.SemanticAnalysisRuns.Where(run => StringComparer.OrdinalIgnoreCase.Equals(run.Language, "Python")).ToArray();
        if (runs.Length == 0) return Empty(MediatorContractIndexStatus.Incomplete);

        var messages = new List<MediatorContractMatch>();
        var handlers = new List<MediatorContractMatch>();
        var dispatchers = new List<MediatorContractMatch>();
        var stages = new List<MediatorContractMatch>();
        var ambiguous = new List<MediatorAmbiguousContract>();
        var complete = runs.All(run => run.IsComplete);

        foreach (var run in runs)
        {
            var byId = run.Symbols.Where(symbol => !string.IsNullOrWhiteSpace(symbol.Id))
                .GroupBy(symbol => symbol.Id, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);
            foreach (var relationship in run.Relationships.Where(item => item.Kind == SemanticRelationshipKind.Inherits))
            {
                if (relationship.ResolutionStatus != SemanticResolutionStatus.Resolved)
                {
                    complete = false;
                    continue;
                }
                if (string.IsNullOrWhiteSpace(relationship.SourceSymbolId)
                    || string.IsNullOrWhiteSpace(relationship.TargetSymbolId)
                    || !Single(byId, relationship.SourceSymbolId, out var implementation)
                    || !Single(byId, relationship.TargetSymbolId, out var contract))
                {
                    complete = false;
                    continue;
                }
                if (implementation.Origin == SemanticSymbolOrigin.External)
                    continue;

                var identity = relationship.TargetTypeIdentity;
                if (identity is null || identity.Kind != SemanticTypeIdentityKind.NamedType
                    || identity.ResolutionStatus != SemanticEvidenceResolutionStatus.Resolved
                    || string.IsNullOrWhiteSpace(identity.DefinitionName))
                {
                    complete = false;
                    continue;
                }

                var candidates = registry.FindExact("Python", identity.DefinitionName, identity.GenericArity);
                if (candidates.Count == 0) continue;
                if (candidates.Count > 1)
                {
                    ambiguous.Add(new MediatorAmbiguousContract(implementation, contract, Array.AsReadOnly(candidates.ToArray())));
                    complete = false;
                    continue;
                }

                var definition = candidates[0];
                if (definition.Role is not (MediatorContractRole.Message or MediatorContractRole.Handler
                    or MediatorContractRole.Dispatcher or MediatorContractRole.PipelineStage)) continue;

                string? handledMessage = null;
                SemanticTypeIdentity? handledMessageIdentity = null;
                if (definition.HandledMessageTypeArgumentPosition is int position)
                {
                    if (position >= identity.TypeArguments.Count)
                    {
                        complete = false;
                        continue;
                    }
                    var argument = identity.TypeArguments[position];
                    if (argument.Kind != SemanticTypeIdentityKind.NamedType
                        || argument.ResolutionStatus != SemanticEvidenceResolutionStatus.Resolved
                        || string.IsNullOrWhiteSpace(argument.DefinitionName))
                    {
                        complete = false;
                        continue;
                    }
                    handledMessage = argument.DefinitionName;
                    handledMessageIdentity = argument;
                }

                var match = new MediatorContractMatch(implementation, definition, handledMessage)
                {
                    ContractTypeIdentity = identity.DefinitionName,
                    HandledMessageTypeIdentity = handledMessageIdentity
                };
                switch (definition.Role)
                {
                    case MediatorContractRole.Message: messages.Add(match); break;
                    case MediatorContractRole.Handler: handlers.Add(match); break;
                    case MediatorContractRole.Dispatcher: dispatchers.Add(match); break;
                    case MediatorContractRole.PipelineStage: stages.Add(match); break;
                }
            }
        }

        var count = messages.Count + handlers.Count + dispatchers.Count + stages.Count;
        var status = !complete ? MediatorContractIndexStatus.Incomplete
            : count > 0 ? MediatorContractIndexStatus.Complete : MediatorContractIndexStatus.NotApplicable;
        return new MediatorContractIndex(Sort(messages), Sort(handlers), Sort(dispatchers), Sort(stages),
            Array.AsReadOnly(ambiguous.OrderBy(item => item.ImplementingSymbol.QualifiedName, StringComparer.Ordinal)
                .ThenBy(item => item.ContractSymbol.QualifiedName, StringComparer.Ordinal).ToArray()),
            Array.Empty<MediatorRegistrationMatch>(), Array.Empty<MediatorDispatchCallMatch>(),
            Array.Empty<MediatorDirectHandlerCallMatch>(), status);
    }

    private static bool Single(IReadOnlyDictionary<string, SemanticSymbol[]> symbols, string id, out SemanticSymbol symbol)
    {
        if (symbols.TryGetValue(id, out var matches) && matches.Length == 1)
        {
            symbol = matches[0];
            return true;
        }
        symbol = null!;
        return false;
    }

    private static IReadOnlyList<MediatorContractMatch> Sort(IEnumerable<MediatorContractMatch> matches) =>
        Array.AsReadOnly(matches.OrderBy(item => item.ImplementingSymbol.QualifiedName, StringComparer.Ordinal)
            .ThenBy(item => item.Definition.FullyQualifiedName, StringComparer.Ordinal).ToArray());

    private static MediatorContractIndex Empty(MediatorContractIndexStatus status) =>
        new(Array.Empty<MediatorContractMatch>(), Array.Empty<MediatorContractMatch>(), Array.Empty<MediatorContractMatch>(),
            Array.Empty<MediatorContractMatch>(), Array.Empty<MediatorAmbiguousContract>(), Array.Empty<MediatorRegistrationMatch>(),
            Array.Empty<MediatorDispatchCallMatch>(), Array.Empty<MediatorDirectHandlerCallMatch>(), status);
}
