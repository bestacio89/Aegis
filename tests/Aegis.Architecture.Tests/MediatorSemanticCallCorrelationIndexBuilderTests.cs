using Aegis.Architecture.Evaluators.DesignPatterns.Mediator;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Aegis.Shared.Architecture.Models.Policies.Architecture;
using FluentAssertions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class MediatorSemanticCallCorrelationIndexBuilderTests
{
    [Fact]
    public void Build_projects_matched_dispatcher_calls_from_provider_neutral_correlations()
    {
        var dispatcherIdentity = Named("Franz.Common.Mediator.Dispatchers.IDispatcher");
        var run = CreateRun(
            [
                Method("caller", "Caller", "caller-type"),
                Method("dispatch", "Dispatch", "dispatcher-type"),
                Type("caller-type", "Sample.Caller", SemanticSymbolKind.Class, SemanticDeclarationRole.Class),
                Type("dispatcher-type", "Franz.Common.Mediator.Dispatchers.IDispatcher",
                    SemanticSymbolKind.Interface, SemanticDeclarationRole.Interface)
            ],
            [
                Call("call-1", "caller", "dispatch", dispatcherIdentity, "dispatcher-type", dispatcherIdentity)
            ]);
        var context = CreateContext(run);

        var index = MediatorSemanticCallCorrelationIndexBuilder.Build(
            context,
            MediatorContractRegistryLoader.Load(new DesignPatternPolicy()));

        index.DispatchCalls.Should().ContainSingle();
        index.DispatchCalls[0].Evidence.RelationshipIndex.Should().Be(0);
        index.DispatchCalls[0].Definition.Role.Should().Be(MediatorContractRole.Dispatcher);
        index.DirectHandlerCalls.Should().BeEmpty();
        index.Status.Should().Be(MediatorContractIndexStatus.Complete);
        index.SemanticCallCorrelationUnavailableCount.Should().Be(0);
        index.SemanticCallCorrelationAmbiguousCount.Should().Be(0);
    }

    [Fact]
    public void Build_withholds_legacy_false_positive_when_target_is_not_owned_by_mediator_receiver()
    {
        var dispatcherIdentity = Named("Franz.Common.Mediator.Dispatchers.IDispatcher");
        var run = CreateRun(
            [
                Method("caller", "Caller", "caller-type"),
                Method("refresh", "RefreshCache", "cache-type"),
                Type("caller-type", "Sample.Caller", SemanticSymbolKind.Class, SemanticDeclarationRole.Class),
                Type("cache-type", "Sample.CacheService", SemanticSymbolKind.Class, SemanticDeclarationRole.Class),
                Type("dispatcher-type", "Franz.Common.Mediator.Dispatchers.IDispatcher",
                    SemanticSymbolKind.Interface, SemanticDeclarationRole.Interface)
            ],
            [
                Call("call-1", "caller", "refresh", dispatcherIdentity, "dispatcher-type", Named("Sample.CacheService"))
            ]);
        var context = CreateContext(run);

        var index = MediatorSemanticCallCorrelationIndexBuilder.Build(
            context,
            MediatorContractRegistryLoader.Load(new DesignPatternPolicy()));

        index.DispatchCalls.Should().BeEmpty();
        index.DirectHandlerCalls.Should().BeEmpty();
        index.SemanticCallCorrelationUnavailableCount.Should().Be(1);
        index.Status.Should().Be(MediatorContractIndexStatus.Incomplete);
    }

    private static ProjectArchitectureContext CreateContext(SemanticAnalysisRun run) =>
        new()
        {
            SemanticAnalysisRuns = [run],
            SemanticSymbolIndex = SemanticSymbolIndex.Create([run]),
            RelationshipEvidenceRegistry = SemanticRelationshipEvidenceRegistry.Create([run])
        };

    private static SemanticAnalysisRun CreateRun(
        List<SemanticSymbol> symbols,
        List<SemanticRelationship> relationships) => new()
    {
        RunId = "m8d-test-run",
        Language = "C#",
        EngineId = "m8d-test-provider",
        ProjectPath = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "aegis-m8d-tests")),
        Status = SemanticAnalysisStatus.Completed,
        Symbols = symbols,
        Relationships = relationships
    };

    private static SemanticSymbol Method(
        string id,
        string name,
        string containingTypeId) => new()
    {
        Id = id,
        Name = name,
        QualifiedName = $"Sample.{name}",
        Language = "C#",
        Kind = SemanticSymbolKind.Method,
        DeclarationRole = SemanticDeclarationRole.Method,
        ContainingSymbolId = containingTypeId,
        Origin = SemanticSymbolOrigin.Source
    };

    private static SemanticSymbol Type(
        string id,
        string name,
        SemanticSymbolKind kind,
        SemanticDeclarationRole role) => new()
    {
        Id = id,
        Name = name,
        QualifiedName = name,
        Language = "C#",
        Kind = kind,
        DeclarationRole = role,
        Origin = name.StartsWith("Franz.", StringComparison.Ordinal)
            ? SemanticSymbolOrigin.External
            : SemanticSymbolOrigin.Source
    };

    private static SemanticRelationship Call(
        string id,
        string caller,
        string target,
        SemanticTypeIdentity receiver,
        string receiverTypeId,
        SemanticTypeIdentity targetTypeIdentity) => new()
    {
        Id = id,
        SourceSymbolId = caller,
        TargetSymbolId = target,
        ReceiverTypeSymbolId = receiverTypeId,
        TargetTypeIdentity = targetTypeIdentity,
        ReceiverTypeIdentity = receiver,
        Kind = SemanticRelationshipKind.Calls,
        ResolutionStatus = SemanticResolutionStatus.Resolved
    };

    private static SemanticTypeIdentity Named(string name) => new()
    {
        Kind = SemanticTypeIdentityKind.NamedType,
        DefinitionName = name,
        GenericArity = 0,
        TypeArguments = [],
        ResolutionStatus = SemanticEvidenceResolutionStatus.Resolved
    };
}
