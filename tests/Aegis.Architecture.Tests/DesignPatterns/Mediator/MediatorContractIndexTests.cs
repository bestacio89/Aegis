using System;
using System.Collections.Generic;
using System.Linq;
using Aegis.Architecture.Evaluators.DesignPatterns.Mediator;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Aegis.Shared.Architecture.Models.Policies.Architecture;
using Xunit;

namespace Aegis.Architecture.Tests.DesignPatterns.Mediator;

public sealed class MediatorContractIndexTests
{
    private const string ProjectPath = "/workspace/demo.csproj";
    private const string HandlerType = "Demo.GetOrderHandler";
    private const string HandlerContractType =
        "global::MediatR.IRequestHandler<global::Demo.GetOrderQuery, global::Demo.OrderDto>";

    [Fact]
    public void Build_resolves_handler_contract_and_extracts_handled_message_type()
    {
        var context = CreateContext(
            SemanticAnalysisStatus.Completed,
            [
                SourceSymbol("handler", HandlerType, SemanticSymbolKind.Class),
                SourceSymbol("query", "Demo.GetOrderQuery", SemanticSymbolKind.Class),
                ExternalSymbol("handler-contract", HandlerContractType, SemanticSymbolKind.Interface)
            ],
            [Implements("handler", "handler-contract")]);

        var index = Build(context);

        var handler = Assert.Single(index.Handlers);
        Assert.Equal(HandlerType, handler.ImplementingSymbol.QualifiedName);
        Assert.Equal("MediatR.IRequestHandler", handler.Definition.FullyQualifiedName);
        Assert.Equal("global::Demo.GetOrderQuery", handler.HandledMessageType);
        Assert.Equal(HandlerContractType, handler.ContractTypeIdentity);
        Assert.Equal(MediatorContractIndexStatus.Complete, index.Status);
        Assert.Empty(index.AmbiguousContracts);
    }

    [Fact]
    public void Build_uses_compiler_resolved_identity_independent_of_using_alias_spelling()
    {
        var context = CreateContext(
            SemanticAnalysisStatus.Completed,
            [
                SourceSymbol("handler", HandlerType, SemanticSymbolKind.Class),
                ExternalSymbol("handler-contract", HandlerContractType, SemanticSymbolKind.Interface)
            ],
            [Implements("handler", "handler-contract")]);

        var index = Build(context);

        Assert.Single(index.Handlers);
        Assert.Equal(MediatorContractIndexStatus.Complete, index.Status);
    }

    [Fact]
    public void Build_does_not_infer_handler_from_class_name_suffix()
    {
        var context = CreateContext(
            SemanticAnalysisStatus.Completed,
            [SourceSymbol("handler", "Demo.OrderHandler", SemanticSymbolKind.Class)],
            []);

        var index = Build(context);

        Assert.Empty(index.Handlers);
        Assert.Equal(MediatorContractIndexStatus.NotApplicable, index.Status);
    }

    [Fact]
    public void Build_resolves_dispatcher_and_pipeline_stage_contracts_separately()
    {
        var context = CreateContext(
            SemanticAnalysisStatus.Completed,
            [
                SourceSymbol("dispatcher", "Demo.OrderDispatcher", SemanticSymbolKind.Class),
                SourceSymbol("pipeline", "Demo.OrderValidationPipeline", SemanticSymbolKind.Class),
                ExternalSymbol("dispatcher-contract", "global::MediatR.IMediator", SemanticSymbolKind.Interface),
                ExternalSymbol("pipeline-contract", "global::MediatR.IPipelineBehavior<global::Demo.GetOrderQuery, global::Demo.OrderDto>", SemanticSymbolKind.Interface)
            ],
            [
                Implements("dispatcher", "dispatcher-contract"),
                Implements("pipeline", "pipeline-contract")
            ]);

        var index = Build(context);

        var dispatcher = Assert.Single(index.Dispatchers);
        Assert.Equal("Demo.OrderDispatcher", dispatcher.ImplementingSymbol.QualifiedName);
        Assert.Equal("MediatR.IMediator", dispatcher.Definition.FullyQualifiedName);
        Assert.Null(dispatcher.HandledMessageType);

        var pipeline = Assert.Single(index.PipelineStages);
        Assert.Equal("Demo.OrderValidationPipeline", pipeline.ImplementingSymbol.QualifiedName);
        Assert.Equal("MediatR.IPipelineBehavior", pipeline.Definition.FullyQualifiedName);
        Assert.Null(pipeline.HandledMessageType);

        Assert.Empty(index.Messages);
        Assert.Empty(index.Handlers);
        Assert.Equal(MediatorContractIndexStatus.Complete, index.Status);
    }

    [Fact]
    public void Build_preserves_ambiguous_registry_identity_without_selecting_a_framework()
    {
        var policy = new DesignPatternPolicy();
        policy.MediatorContractEntries.Add(new MediatorContractPolicyEntry
        {
            Language = "C#",
            Library = "Company.MediatR.Compatibility",
            PackageId = "Company.MediatR.Compatibility",
            Role = "Message",
            FullyQualifiedName = "MediatR.IRequestHandler",
            GenericArity = 2,
            HandledMessageTypeArgumentPosition = 0
        });

        var context = CreateContext(
            SemanticAnalysisStatus.Completed,
            [
                SourceSymbol("handler", HandlerType, SemanticSymbolKind.Class),
                ExternalSymbol("handler-contract", HandlerContractType, SemanticSymbolKind.Interface)
            ],
            [Implements("handler", "handler-contract")]);

        var index = MediatorContractIndexBuilder.Build(
            context,
            MediatorContractRegistryLoader.Load(policy));

        Assert.Empty(index.Handlers);
        Assert.Single(index.AmbiguousContracts);
        Assert.Equal(MediatorContractIndexStatus.Complete, index.Status);
        Assert.Empty(index.RegistrationMatches);
    }

    [Fact]
    public void Build_does_not_treat_partial_semantic_analysis_as_proof_of_absence()
    {
        var context = CreateContext(
            SemanticAnalysisStatus.PartiallyCompleted,
            [],
            []);

        var index = Build(context);

        Assert.Equal(MediatorContractIndexStatus.Incomplete, index.Status);
        Assert.Empty(index.Handlers);
        Assert.Empty(index.Messages);
    }

    [Fact]
    public void Build_reports_not_applicable_only_after_complete_analysis_with_no_contracts()
    {
        var context = CreateContext(
            SemanticAnalysisStatus.Completed,
            [SourceSymbol("ordinary", "Demo.OrderService", SemanticSymbolKind.Class)],
            []);

        var index = Build(context);

        Assert.Equal(MediatorContractIndexStatus.NotApplicable, index.Status);
    }

    [Fact]
    public void Build_resolves_message_contracts_separately_from_handlers()
    {
        var context = CreateContext(
            SemanticAnalysisStatus.Completed,
            [
                SourceSymbol("query", "Demo.GetOrderQuery", SemanticSymbolKind.Class),
                ExternalSymbol("request-contract", "global::MediatR.IRequest<global::Demo.OrderDto>", SemanticSymbolKind.Interface)
            ],
            [Implements("query", "request-contract")]);

        var index = Build(context);

        var message = Assert.Single(index.Messages);
        Assert.Equal("Demo.GetOrderQuery", message.ImplementingSymbol.QualifiedName);
        Assert.Equal("MediatR.IRequest", message.Definition.FullyQualifiedName);
        Assert.Empty(index.Handlers);
        Assert.Empty(index.RegistrationMatches);
    }

    [Fact]
    public void Build_correlates_explicit_registration_to_exact_handler_contract()
    {
        var registration = Registration(
            "registration-explicit",
            SemanticRegistrationMechanism.ExplicitTypeMapping,
            HandlerContractType,
            HandlerType);
        var context = CreateHandlerContext([registration]);

        var index = Build(context);
        var match = Assert.Single(index.RegistrationMatches);

        Assert.Same(registration, match.Registration);
        Assert.Equal(MediatorRegistrationCorrelationKind.ServiceContractMapping, match.CorrelationKind);
        Assert.Equal(HandlerType, match.HandlerContract.ImplementingSymbol.QualifiedName);
        Assert.Equal(MediatorContractIndexStatus.Complete, index.Status);
    }

    [Fact]
    public void Build_correlates_self_registration_without_claiming_service_contract_mapping()
    {
        var registration = Registration(
            "registration-self",
            SemanticRegistrationMechanism.SelfRegistration,
            HandlerType,
            HandlerType);
        var context = CreateHandlerContext([registration]);

        var index = Build(context);
        var match = Assert.Single(index.RegistrationMatches);

        Assert.Equal(MediatorRegistrationCorrelationKind.SelfRegisteredImplementation, match.CorrelationKind);
    }

    [Fact]
    public void Build_does_not_correlate_unrelated_service_mapping()
    {
        var registration = Registration(
            "registration-unrelated",
            SemanticRegistrationMechanism.ExplicitTypeMapping,
            "global::Demo.IOrderRepository",
            HandlerType);
        var context = CreateHandlerContext([registration]);

        var index = Build(context);

        Assert.Empty(index.RegistrationMatches);
    }

    [Fact]
    public void Build_preserves_distinct_registration_occurrences_for_same_handler()
    {
        var first = Registration("registration-first", SemanticRegistrationMechanism.ExplicitTypeMapping, HandlerContractType, HandlerType);
        var second = Registration("registration-second", SemanticRegistrationMechanism.ExplicitTypeMapping, HandlerContractType, HandlerType);
        var context = CreateHandlerContext([first, second]);

        var index = Build(context);

        Assert.Equal(2, index.RegistrationMatches.Count);
        Assert.Equal(
            new[] { "registration-first", "registration-second" },
            index.RegistrationMatches.Select(item => item.Registration.RegistrationCallSiteId).OrderBy(value => value, StringComparer.Ordinal));
    }

    [Fact]
    public void Build_ignores_unresolved_registration_evidence()
    {
        var registration = Registration(
            "registration-unresolved",
            SemanticRegistrationMechanism.ExplicitTypeMapping,
            HandlerContractType,
            HandlerType,
            SemanticResolutionStatus.Unresolved);
        var context = CreateHandlerContext([registration]);

        var index = Build(context);

        Assert.Empty(index.RegistrationMatches);
    }

    [Fact]
    public void Build_ignores_assembly_scan_without_resolved_implementation_identity()
    {
        var registration = Registration(
            "registration-scan",
            SemanticRegistrationMechanism.AssemblyScanning,
            null,
            null);
        var context = CreateHandlerContext([registration]);

        var index = Build(context);

        Assert.Empty(index.RegistrationMatches);
    }

    [Fact]
    public void Build_preserves_test_code_classification_on_registration_evidence()
    {
        var registration = Registration(
            "registration-test",
            SemanticRegistrationMechanism.ExplicitTypeMapping,
            HandlerContractType,
            HandlerType,
            isTestCode: true);
        var context = CreateHandlerContext([registration]);

        var index = Build(context);
        var match = Assert.Single(index.RegistrationMatches);

        Assert.True(match.Registration.IsTestCode);
    }

    [Fact]
    public void Build_does_not_correlate_registration_from_another_semantic_run()
    {
        var handlerContext = CreateHandlerContext([]);
        var otherRun = new SemanticAnalysisRun
        {
            RunId = "other-run",
            Language = "C#",
            EngineId = "roslyn-csharp",
            ProjectPath = "/workspace/other.csproj",
            Status = SemanticAnalysisStatus.Completed,
            Registrations =
            [
                Registration(
                    "other-run-registration",
                    SemanticRegistrationMechanism.ExplicitTypeMapping,
                    HandlerContractType,
                    HandlerType)
            ]
        };
        var context = new ProjectArchitectureContext
        {
            ProjectName = "Demo",
            RootPath = "/workspace",
            Language = "C#",
            SemanticAnalysisRuns = [handlerContext.SemanticAnalysisRuns[0], otherRun]
        };
        context.SemanticSymbolIndex = SemanticSymbolIndex.Create(context.SemanticAnalysisRuns);

        var index = Build(context);

        Assert.Empty(index.RegistrationMatches);
    }

    private static MediatorContractIndex Build(ProjectArchitectureContext context) =>
        MediatorContractIndexBuilder.Build(
            context,
            MediatorContractRegistryLoader.Load(new DesignPatternPolicy()));

    private static ProjectArchitectureContext CreateHandlerContext(
        IReadOnlyList<SemanticRegistrationEvidence> registrations) =>
        CreateContext(
            SemanticAnalysisStatus.Completed,
            [
                SourceSymbol("handler", HandlerType, SemanticSymbolKind.Class),
                ExternalSymbol("handler-contract", HandlerContractType, SemanticSymbolKind.Interface)
            ],
            [Implements("handler", "handler-contract")],
            registrations);

    private static ProjectArchitectureContext CreateContext(
        SemanticAnalysisStatus status,
        IReadOnlyList<SemanticSymbol> symbols,
        IReadOnlyList<SemanticRelationship> relationships,
        IReadOnlyList<SemanticRegistrationEvidence>? registrations = null)
    {
        var run = new SemanticAnalysisRun
        {
            RunId = "mediator-index-test",
            Language = "C#",
            EngineId = "roslyn-csharp",
            ProjectPath = ProjectPath,
            Status = status,
            AnalyzedFileCount = 1,
            Symbols = symbols.ToList(),
            Relationships = relationships.ToList(),
            Registrations = registrations?.ToList() ?? [],
            Capabilities = ["semantic.declarations", "semantic.relationships"]
        };

        var context = new ProjectArchitectureContext
        {
            ProjectName = "Demo",
            RootPath = "/workspace",
            Language = "C#",
            SemanticAnalysisRuns = [run]
        };
        context.SemanticSymbolIndex = SemanticSymbolIndex.Create(context.SemanticAnalysisRuns);
        return context;
    }

    private static SemanticRegistrationEvidence Registration(
        string callSiteId,
        SemanticRegistrationMechanism mechanism,
        string? serviceType,
        string? implementationType,
        SemanticResolutionStatus resolutionStatus = SemanticResolutionStatus.Resolved,
        bool isTestCode = false) =>
        new()
        {
            EvidenceId = $"evidence-{callSiteId}",
            RegistrationCallSiteId = callSiteId,
            RegisteredServiceTypeIdentity = serviceType,
            ImplementationTypeIdentity = implementationType,
            Mechanism = mechanism,
            ResolutionStatus = resolutionStatus,
            IsTestCode = isTestCode
        };

    private static SemanticSymbol SourceSymbol(
        string id,
        string qualifiedName,
        SemanticSymbolKind kind) =>
        new()
        {
            Id = id,
            Name = qualifiedName[(qualifiedName.LastIndexOf('.') + 1)..],
            QualifiedName = qualifiedName,
            Language = "C#",
            Kind = kind,
            ProjectPath = ProjectPath,
            OwningProjectPath = ProjectPath,
            Origin = SemanticSymbolOrigin.Source,
            EvidenceResolutionStatus = SemanticEvidenceResolutionStatus.Resolved
        };

    private static SemanticSymbol ExternalSymbol(
        string id,
        string qualifiedName,
        SemanticSymbolKind kind) =>
        new()
        {
            Id = id,
            Name = qualifiedName[(qualifiedName.LastIndexOf('.') + 1)..],
            QualifiedName = qualifiedName,
            Language = "C#",
            Kind = kind,
            ProjectPath = ProjectPath,
            Origin = SemanticSymbolOrigin.External,
            EvidenceResolutionStatus = SemanticEvidenceResolutionStatus.Resolved
        };

    private static SemanticRelationship Implements(string sourceId, string targetId) =>
        new()
        {
            Id = $"{sourceId}->{targetId}",
            SourceSymbolId = sourceId,
            TargetSymbolId = targetId,
            Kind = SemanticRelationshipKind.Implements,
            ResolutionStatus = SemanticResolutionStatus.Resolved
        };
}
