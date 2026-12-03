using Aegis.Architecture.Evaluators.DesignPatterns.Mediator;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using FluentAssertions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class MediatorSemanticCallCorrelatorTests
{
    [Fact]
    public void Correlate_matches_direct_dispatcher_call_from_structural_receiver_identity()
    {
        var run = CreateRun(
            [
                Method("caller", "Caller", "caller-type"),
                Method("dispatcher-call", "Send", "dispatcher-type"),
                Type("dispatcher-type", "Franz.Common.Mediator.Dispatchers.IDispatcher",
                    SemanticSymbolKind.Interface, SemanticDeclarationRole.Interface)
            ],
            [
                Call("call-1", "caller", "dispatcher-call",
                    Named("Franz.Common.Mediator.Dispatchers.IDispatcher"), "dispatcher-type",
                    Named("Franz.Common.Mediator.Dispatchers.IDispatcher"))
            ]);

        var results = Correlate(run);

        results.Should().ContainSingle();
        results[0].Status.Should().Be(MediatorSemanticCallCorrelationStatus.Matched);
        results[0].ContractMatch.Definition!.Role.Should().Be(MediatorContractRole.Dispatcher);
        results[0].IsImplementationCall.Should().BeFalse();
    }

    [Fact]
    public void Correlate_matches_constructed_contract_call_when_definition_symbol_ids_differ()
    {
        var constructedContract = Named(
            "MediatR.IRequestHandler",
            1,
            Named("Sample.Order"));
        var run = CreateRun(
            [
                Method("caller", "Caller", "caller-type"),
                Method("contract-method", "Handle", "contract-definition-type", SemanticSymbolOrigin.External),
                Type("constructed-contract-type", "MediatR.IRequestHandler<Sample.Order>",
                    SemanticSymbolKind.Interface, SemanticDeclarationRole.Interface, SemanticSymbolOrigin.External),
                Type("contract-definition-type", "MediatR.IRequestHandler<TRequest>",
                    SemanticSymbolKind.Interface, SemanticDeclarationRole.Interface, SemanticSymbolOrigin.External)
            ],
            [
                Call("call-1", "caller", "contract-method",
                    constructedContract, "constructed-contract-type", constructedContract)
            ]);

        var results = Correlate(run);

        results.Should().ContainSingle();
        results[0].Status.Should().Be(MediatorSemanticCallCorrelationStatus.Matched);
        results[0].ContractMatch.Definition!.Role.Should().Be(MediatorContractRole.Handler);
        results[0].IsImplementationCall.Should().BeFalse();
    }

    [Fact]
    public void Correlate_does_not_match_direct_contract_call_when_target_type_identity_differs()
    {
        var receiver = Named("MediatR.IRequestHandler", 1, Named("Sample.Order"));
        var target = Named("MediatR.IRequestHandler", 1, Named("Sample.OtherOrder"));
        var run = CreateRun(
            [
                Method("caller", "Caller", "caller-type"),
                Method("contract-method", "Handle", "contract-definition-type", SemanticSymbolOrigin.External),
                Type("constructed-contract-type", "MediatR.IRequestHandler<Sample.Order>",
                    SemanticSymbolKind.Interface, SemanticDeclarationRole.Interface, SemanticSymbolOrigin.External),
                Type("contract-definition-type", "MediatR.IRequestHandler<TRequest>",
                    SemanticSymbolKind.Interface, SemanticDeclarationRole.Interface, SemanticSymbolOrigin.External)
            ],
            [
                Call("call-1", "caller", "contract-method",
                    receiver, "constructed-contract-type", target)
            ]);

        var results = Correlate(run);

        results.Should().ContainSingle();
        results[0].Status.Should().Be(MediatorSemanticCallCorrelationStatus.Unavailable);
    }

    [Fact]
    public void Correlate_does_not_match_unrelated_method_on_mediator_typed_receiver()
    {
        var run = CreateRun(
            [
                Method("caller", "Caller", "caller-type"),
                Method("unrelated-method", "RefreshCache", "other-type"),
                Type("dispatcher-type", "Franz.Common.Mediator.Dispatchers.IDispatcher",
                    SemanticSymbolKind.Interface, SemanticDeclarationRole.Interface),
                Type("other-type", "Sample.CacheService", SemanticSymbolKind.Class, SemanticDeclarationRole.Class)
            ],
            [
                Call("call-1", "caller", "unrelated-method",
                    Named("Franz.Common.Mediator.Dispatchers.IDispatcher"), "dispatcher-type",
                    Named("Sample.CacheService"))
            ]);

        var results = Correlate(run);

        results.Should().ContainSingle();
        results[0].Status.Should().Be(MediatorSemanticCallCorrelationStatus.Unavailable);
    }

    [Fact]
    public void Correlate_matches_concrete_handler_method_only_with_exact_member_and_type_implementation_evidence()
    {
        var run = CreateRun(
            [
                Method("caller", "Caller", "caller-type"),
                Method("handler-method", "Handle", "handler-type"),
                Type("handler-type", "Sample.OrderHandler", SemanticSymbolKind.Class, SemanticDeclarationRole.Class),
                Method("contract-method", "Handle", "constructed-contract-type", SemanticSymbolOrigin.External),
                Type("constructed-contract-type", "MediatR.IRequestHandler<Sample.Order>",
                    SemanticSymbolKind.Interface, SemanticDeclarationRole.Interface, SemanticSymbolOrigin.External),
                Type("contract-type", "MediatR.IRequestHandler<TRequest>", SemanticSymbolKind.Interface,
                    SemanticDeclarationRole.Interface, SemanticSymbolOrigin.External)
            ],
            [
                Call("call-1", "caller", "handler-method",
                    Named("Sample.OrderHandler"), "handler-type", Named("Sample.OrderHandler")),
                Relationship("implements-member", "handler-method", "contract-method",
                    SemanticRelationshipKind.ImplementsMember,
                    Named("MediatR.IRequestHandler", 1, Named("Sample.Order"))),
                Relationship("implements-type", "handler-type", "contract-type",
                    SemanticRelationshipKind.Implements,
                    Named("MediatR.IRequestHandler", 1, Named("Sample.Order")))
            ]);

        var results = Correlate(run);

        results.Should().ContainSingle();
        results[0].Status.Should().Be(MediatorSemanticCallCorrelationStatus.Matched);
        results[0].ContractMatch.Definition!.Role.Should().Be(MediatorContractRole.Handler);
        results[0].ContractMember.Should().NotBeNull();
        results[0].ContractMember!.Id.Should().Be("contract-method");
        results[0].IsImplementationCall.Should().BeTrue();
        results[0].ContractMatch.HandledMessageTypeIdentity!.DefinitionName.Should().Be("Sample.Order");
    }

    [Fact]
    public void Correlate_returns_unavailable_when_provider_has_no_method_implementation_evidence()
    {
        var run = CreateRun(
            [
                Method("caller", "Caller", "caller-type"),
                Method("target", "Handle", "handler-type"),
                Type("handler-type", "Sample.OrderHandler", SemanticSymbolKind.Class, SemanticDeclarationRole.Class)
            ],
            [
                Call("call-1", "caller", "target",
                    Named("Sample.OrderHandler"), "handler-type", Named("Sample.OrderHandler"))
            ]);

        var results = Correlate(run);

        results.Should().ContainSingle();
        results[0].Status.Should().Be(MediatorSemanticCallCorrelationStatus.Unavailable);
    }

    [Fact]
    public void Correlate_keeps_repeated_call_sites_as_distinct_evidence_occurrences()
    {
        var run = CreateRun(
            [
                Method("caller", "Caller", "caller-type"),
                Method("dispatcher-call", "Send", "dispatcher-type"),
                Type("dispatcher-type", "Franz.Common.Mediator.Dispatchers.IDispatcher",
                    SemanticSymbolKind.Interface, SemanticDeclarationRole.Interface)
            ],
            [
                Call("call-1", "caller", "dispatcher-call",
                    Named("Franz.Common.Mediator.Dispatchers.IDispatcher"), "dispatcher-type",
                    Named("Franz.Common.Mediator.Dispatchers.IDispatcher")),
                Call("call-2", "caller", "dispatcher-call",
                    Named("Franz.Common.Mediator.Dispatchers.IDispatcher"), "dispatcher-type",
                    Named("Franz.Common.Mediator.Dispatchers.IDispatcher"))
            ]);

        var results = Correlate(run);

        results.Should().HaveCount(2);
        results.Select(item => item.Evidence.RelationshipIndex).Should().OnlyHaveUniqueItems();
        results.Should().OnlyContain(item => item.Status == MediatorSemanticCallCorrelationStatus.Matched);
    }

    private static IReadOnlyList<MediatorSemanticCallCorrelation> Correlate(SemanticAnalysisRun run)
    {
        var relationships = SemanticRelationshipEvidenceRegistry.Create([run]);
        var symbols = SemanticSymbolIndex.Create([run]);
        return MediatorSemanticCallCorrelator.Correlate(
            relationships, symbols, MediatorContractRegistryLoader.Load(new()));
    }

    private static SemanticAnalysisRun CreateRun(
        List<SemanticSymbol> symbols,
        List<SemanticRelationship> relationships) => new()
    {
        RunId = "test-run",
        Language = "C#",
        EngineId = "test-provider",
        ProjectPath = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "aegis-m8c-tests")),
        Status = SemanticAnalysisStatus.Completed,
        Symbols = symbols,
        Relationships = relationships
    };

    private static SemanticSymbol Method(
        string id,
        string name,
        string containingTypeId,
        SemanticSymbolOrigin origin = SemanticSymbolOrigin.Source) => new()
    {
        Id = id,
        Name = name,
        QualifiedName = $"Sample.{name}",
        Language = "C#",
        Kind = SemanticSymbolKind.Method,
        DeclarationRole = SemanticDeclarationRole.Method,
        ContainingSymbolId = containingTypeId,
        Origin = origin
    };

    private static SemanticSymbol Type(
        string id,
        string name,
        SemanticSymbolKind kind,
        SemanticDeclarationRole role,
        SemanticSymbolOrigin origin = SemanticSymbolOrigin.Source) => new()
    {
        Id = id,
        Name = name,
        QualifiedName = name,
        Language = "C#",
        Kind = kind,
        DeclarationRole = role,
        Origin = origin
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

    private static SemanticRelationship Relationship(
        string id,
        string source,
        string target,
        SemanticRelationshipKind kind,
        SemanticTypeIdentity? targetIdentity = null) => new()
    {
        Id = id,
        SourceSymbolId = source,
        TargetSymbolId = target,
        TargetTypeIdentity = targetIdentity,
        Kind = kind,
        ResolutionStatus = SemanticResolutionStatus.Resolved
    };

    private static SemanticTypeIdentity Named(
        string name,
        int arity = 0,
        params SemanticTypeIdentity[] arguments) => new()
    {
        Kind = SemanticTypeIdentityKind.NamedType,
        DefinitionName = name,
        GenericArity = arity,
        TypeArguments = arguments,
        ResolutionStatus = SemanticEvidenceResolutionStatus.Resolved
    };
}
