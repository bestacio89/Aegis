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

    [Fact]
    public void Build_resolves_handler_contract_and_extracts_handled_message_type()
    {
        var context = CreateContext(
            SemanticAnalysisStatus.Completed,
            [
                SourceSymbol("handler", "Demo.GetOrderHandler", SemanticSymbolKind.Class),
                SourceSymbol("query", "Demo.GetOrderQuery", SemanticSymbolKind.Class),
                ExternalSymbol("handler-contract", "global::MediatR.IRequestHandler<global::Demo.GetOrderQuery, global::Demo.OrderDto>", SemanticSymbolKind.Interface)
            ],
            [Implements("handler", "handler-contract")]);

        var index = MediatorContractIndexBuilder.Build(
            context,
            MediatorContractRegistryLoader.Load(new DesignPatternPolicy()));

        var handler = Assert.Single(index.Handlers);
        Assert.Equal("Demo.GetOrderHandler", handler.ImplementingSymbol.QualifiedName);
        Assert.Equal("MediatR.IRequestHandler", handler.Definition.FullyQualifiedName);
        Assert.Equal("global::Demo.GetOrderQuery", handler.HandledMessageType);
        Assert.Equal(MediatorContractIndexStatus.Complete, index.Status);
        Assert.Empty(index.AmbiguousContracts);
    }

    [Fact]
    public void Build_uses_compiler_resolved_identity_independent_of_using_alias_spelling()
    {
        // Roslyn has already resolved a using alias to the canonical target symbol.
        var context = CreateContext(
            SemanticAnalysisStatus.Completed,
            [
                SourceSymbol("handler", "Demo.GetOrderHandler", SemanticSymbolKind.Class),
                ExternalSymbol("handler-contract", "global::MediatR.IRequestHandler<global::Demo.GetOrderQuery, global::Demo.OrderDto>", SemanticSymbolKind.Interface)
            ],
            [Implements("handler", "handler-contract")]);

        var index = MediatorContractIndexBuilder.Build(
            context,
            MediatorContractRegistryLoader.Load(new DesignPatternPolicy()));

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

        var index = MediatorContractIndexBuilder.Build(
            context,
            MediatorContractRegistryLoader.Load(new DesignPatternPolicy()));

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

        var index = MediatorContractIndexBuilder.Build(
            context,
            MediatorContractRegistryLoader.Load(new DesignPatternPolicy()));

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
                SourceSymbol("handler", "Demo.GetOrderHandler", SemanticSymbolKind.Class),
                ExternalSymbol("handler-contract", "global::MediatR.IRequestHandler<global::Demo.GetOrderQuery, global::Demo.OrderDto>", SemanticSymbolKind.Interface)
            ],
            [Implements("handler", "handler-contract")]);

        var index = MediatorContractIndexBuilder.Build(
            context,
            MediatorContractRegistryLoader.Load(policy));

        Assert.Empty(index.Handlers);
        Assert.Single(index.AmbiguousContracts);
        Assert.Equal(MediatorContractIndexStatus.Complete, index.Status);
    }

    [Fact]
    public void Build_does_not_treat_partial_semantic_analysis_as_proof_of_absence()
    {
        var context = CreateContext(
            SemanticAnalysisStatus.PartiallyCompleted,
            [],
            []);

        var index = MediatorContractIndexBuilder.Build(
            context,
            MediatorContractRegistryLoader.Load(new DesignPatternPolicy()));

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

        var index = MediatorContractIndexBuilder.Build(
            context,
            MediatorContractRegistryLoader.Load(new DesignPatternPolicy()));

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

        var index = MediatorContractIndexBuilder.Build(
            context,
            MediatorContractRegistryLoader.Load(new DesignPatternPolicy()));

        var message = Assert.Single(index.Messages);
        Assert.Equal("Demo.GetOrderQuery", message.ImplementingSymbol.QualifiedName);
        Assert.Equal("MediatR.IRequest", message.Definition.FullyQualifiedName);
        Assert.Empty(index.Handlers);
    }

    private static ProjectArchitectureContext CreateContext(
        SemanticAnalysisStatus status,
        IReadOnlyList<SemanticSymbol> symbols,
        IReadOnlyList<SemanticRelationship> relationships)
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
