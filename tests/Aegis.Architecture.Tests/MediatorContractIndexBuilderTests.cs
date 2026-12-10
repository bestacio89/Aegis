using Aegis.Architecture.Analysis.Semantics;
using Aegis.Architecture.Evaluators.DesignPatterns.Mediator;
using Aegis.Shared.Architecture.Models;
using Aegis.Shared.Architecture.Models.Policies.Architecture;
using FluentAssertions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class MediatorContractIndexBuilderTests
{
    [Fact]
    public async Task Build_correlates_dispatch_and_direct_handler_calls_without_name_heuristics()
    {
        using var workspace = new TemporaryCSharpWorkspace();
        workspace.Write("Mediator.cs", """
            namespace MediatR
            {
                public interface IMediator
                {
                    void Send(object message);
                }

                public interface ISender
                {
                    void Send(object message);
                }

                public interface IPublisher
                {
                    void Publish(object message);
                }

                public interface IRequestHandler<TRequest>
                {
                    void Handle(TRequest request);
                }
            }

            namespace Sample
            {
                public sealed class Request { }

                public sealed class RequestHandler : MediatR.IRequestHandler<Request>
                {
                    public void Handle(Request request) { }
                    public void Helper() { }
                }

                public sealed class Other
                {
                    public void Send() { }
                    public void Handle() { }
                }

                public sealed class Caller
                {
                    private readonly MediatR.IMediator _mediator;
                    private readonly MediatR.ISender _sender;
                    private readonly MediatR.IPublisher _publisher;
                    private readonly MediatR.IRequestHandler<Request> _handler;

                    public Caller(
                        MediatR.IMediator mediator,
                        MediatR.ISender sender,
                        MediatR.IPublisher publisher,
                        MediatR.IRequestHandler<Request> handler)
                    {
                        _mediator = mediator;
                        _sender = sender;
                        _publisher = publisher;
                        _handler = handler;
                    }

                    public void Dispatch(Request request)
                    {
                        _mediator.Send(request);
                        _mediator.Send(request);
                        _sender.Send(request);
                        _publisher.Publish(request);
                        _handler.Handle(request);
                        _handler.Handle(request);
                    }

                    public void Direct(RequestHandler handler, Request request)
                    {
                        handler.Handle(request);
                        handler.Helper();
                    }

                    public RequestHandler CreateHandler() => new RequestHandler();

                    public void Unrelated(Other other)
                    {
                        other.Send();
                        other.Handle();
                    }
                }
            }
            """);

        var run = await new CSharpSemanticAnalysisAdapter().AnalyzeAsync(CreateRequest(workspace));
        var context = new ProjectArchitectureContext
        {
            SemanticAnalysisRuns = [run],
            SemanticSymbolIndex = SemanticSymbolIndex.Create([run])
        };
        var registry = MediatorContractRegistryLoader.Load(new DesignPatternPolicy());

        var index = MediatorContractIndexBuilder.Build(context, registry);

        index.Status.Should().Be(MediatorContractIndexStatus.Complete);
        index.DispatchCalls.Should().HaveCount(4);
        index.DispatchCalls.Select(call => call.Definition.FullyQualifiedName)
            .Should().BeEquivalentTo(new[]
            {
                "MediatR.IMediator",
                "MediatR.IMediator",
                "MediatR.ISender",
                "MediatR.IPublisher"
            });
        index.DispatchCalls.Should().OnlyContain(call =>
            call.TargetMethod.Name == "Send" || call.TargetMethod.Name == "Publish");
        index.DispatchCalls.Should().OnlyContain(call =>
            call.Evidence.Relationship.ReceiverTypeSymbolId != null);
        index.DispatchCalls.Select(call => call.Evidence.RelationshipIndex)
            .Should().OnlyHaveUniqueItems();

        index.DirectHandlerCalls.Should().HaveCount(3);
        index.DirectHandlerCalls.Should().OnlyContain(call =>
            call.Definition.FullyQualifiedName == "MediatR.IRequestHandler"
            && call.TargetMethod.Name == "Handle");
        index.DirectHandlerCalls.Should().OnlyContain(call =>
            call.Evidence.Relationship.ReceiverTypeSymbolId != null);
        index.DirectHandlerCalls.Select(call => call.Evidence.RelationshipIndex)
            .Should().OnlyHaveUniqueItems();
        index.DirectHandlerCalls.Should().ContainSingle(call =>
            call.HandlerImplementationSymbol != null
            && call.HandlerImplementationSymbol.Name == "RequestHandler");
        index.DirectHandlerCalls.Should().Contain(call =>
            call.HandlerImplementationSymbol == null
            && call.HandlerContractSymbol.QualifiedName.Contains(
                "MediatR.IRequestHandler",
                StringComparison.Ordinal));
    }

    [Fact]
    public async Task Build_recognizes_franz_and_team_defined_dispatcher_contracts_and_preserves_test_scope()
    {
        using var workspace = new TemporaryCSharpWorkspace();
        workspace.Write("Dispatchers.cs", """
            namespace Franz.Common.Mediator.Dispatchers
            {
                public interface IDispatcher
                {
                    void Dispatch(object message);
                }
            }

            namespace Sample
            {
                public interface ICustomDispatcher
                {
                    void Route(object message);
                }

                public sealed class Caller
                {
                    public void Run(
                        Franz.Common.Mediator.Dispatchers.IDispatcher franz,
                        ICustomDispatcher custom,
                        object message)
                    {
                        franz.Dispatch(message);
                        custom.Route(message);
                    }
                }
            }
            """);

        var request = new SemanticAnalysisRequest
        {
            Language = "C#",
            ProjectPath = workspace.Root,
            WorkspaceRoot = workspace.Root,
            ModuleName = "Fixture",
            BuildSystem = "DotNet",
            SourceRoots = [workspace.Root],
            SourceFiles = workspace.SourceFiles,
            ClasspathResolutionComplete = true,
            IncludeTestCode = true
        };
        var run = await new CSharpSemanticAnalysisAdapter().AnalyzeAsync(request);
        var policy = new DesignPatternPolicy();
        policy.MediatorContractEntries.Add(new MediatorContractPolicyEntry
        {
            Language = "C#",
            Library = "Sample.CustomMediator",
            Role = "Dispatcher",
            FullyQualifiedName = "Sample.ICustomDispatcher",
            GenericArity = 0
        });
        var context = new ProjectArchitectureContext
        {
            SemanticAnalysisRuns = [run],
            SemanticSymbolIndex = SemanticSymbolIndex.Create([run])
        };

        var index = MediatorContractIndexBuilder.Build(
            context,
            MediatorContractRegistryLoader.Load(policy));

        index.Status.Should().Be(MediatorContractIndexStatus.Complete);
        index.DispatchCalls.Should().HaveCount(2);
        index.DispatchCalls.Select(call => call.Definition.FullyQualifiedName)
            .Should().BeEquivalentTo(new[]
            {
                "Franz.Common.Mediator.Dispatchers.IDispatcher",
                "Sample.ICustomDispatcher"
            });
        index.DispatchCalls.Should().OnlyContain(call => call.Evidence.Relationship.IsTestCode);
    }

    [Fact]
    public async Task Build_does_not_classify_unresolved_dispatch_calls()
    {
        using var workspace = new TemporaryCSharpWorkspace();
        workspace.Write("Unresolved.cs", """
            namespace MediatR
            {
                public interface IMediator
                {
                    void Send(object message);
                }
            }

            namespace Sample
            {
                public sealed class Caller
                {
                    public void Dispatch(MediatR.IMediator mediator, object message)
                    {
                        mediator.SendUnknown(message);
                    }
                }
            }
            """);

        var run = await new CSharpSemanticAnalysisAdapter().AnalyzeAsync(CreateRequest(workspace));
        var context = new ProjectArchitectureContext
        {
            SemanticAnalysisRuns = [run],
            SemanticSymbolIndex = SemanticSymbolIndex.Create([run])
        };

        var index = MediatorContractIndexBuilder.Build(
            context,
            MediatorContractRegistryLoader.Load(new DesignPatternPolicy()));

        run.Status.Should().Be(Aegis.Shared.Architecture.Enums.SemanticAnalysisStatus.PartiallyCompleted);
        run.Relationships.Should().Contain(relationship =>
            relationship.Kind == Aegis.Shared.Architecture.Enums.SemanticRelationshipKind.Calls
            && relationship.ResolutionStatus == Aegis.Shared.Architecture.Enums.SemanticResolutionStatus.Unresolved);
        index.DispatchCalls.Should().BeEmpty();
        index.Status.Should().Be(MediatorContractIndexStatus.Incomplete);
    }

    [Fact]
    public async Task Build_does_not_correlate_handler_calls_with_member_contracts_from_another_run()
    {
        using var workspace = new TemporaryCSharpWorkspace();
        workspace.Write("CrossRun.cs", """
            namespace MediatR
            {
                public interface IRequestHandler<TRequest>
                {
                    void Handle(TRequest request);
                }
            }

            namespace Sample
            {
                public sealed class Request { }

                public sealed class RequestHandler : MediatR.IRequestHandler<Request>
                {
                    public void Handle(Request request) { }
                }

                public sealed class Caller
                {
                    public void Direct(RequestHandler handler, Request request) =>
                        handler.Handle(request);
                }
            }
            """);

        var completeRun = await new CSharpSemanticAnalysisAdapter().AnalyzeAsync(CreateRequest(workspace));
        var callRun = CopyRun(
            completeRun,
            completeRun.Relationships.Where(relationship =>
                relationship.Kind == Aegis.Shared.Architecture.Enums.SemanticRelationshipKind.Calls),
            "calls");
        var implementationRun = CopyRun(
            completeRun,
            completeRun.Relationships.Where(relationship =>
                relationship.Kind == Aegis.Shared.Architecture.Enums.SemanticRelationshipKind.ImplementsMember),
            "implementations");
        var runs = new[] { callRun, implementationRun };
        var context = new ProjectArchitectureContext
        {
            SemanticAnalysisRuns = runs.ToList(),
            SemanticSymbolIndex = SemanticSymbolIndex.Create(runs)
        };

        var index = MediatorContractIndexBuilder.Build(
            context,
            MediatorContractRegistryLoader.Load(new DesignPatternPolicy()));

        index.DirectHandlerCalls.Should().BeEmpty();
        index.Status.Should().Be(MediatorContractIndexStatus.NotApplicable);
    }

    [Fact]
    public async Task Build_rejects_ambiguous_handler_contract_implementation_for_a_call_site()
    {
        using var workspace = new TemporaryCSharpWorkspace();
        workspace.Write("Ambiguous.cs", """
            namespace Sample
            {
                public sealed class Request { }

                public interface IHandlerA
                {
                    void Handle(Request request);
                }

                public interface IHandlerB
                {
                    void Handle(Request request);
                }

                public sealed class RequestHandler : IHandlerA, IHandlerB
                {
                    public void Handle(Request request) { }
                }

                public sealed class Caller
                {
                    public void Direct(RequestHandler handler, Request request) =>
                        handler.Handle(request);
                }
            }
            """);

        var policy = new DesignPatternPolicy();
        policy.MediatorContractEntries.Add(new MediatorContractPolicyEntry
        {
            Language = "C#",
            Library = "Sample.HandlerA",
            Role = "Handler",
            FullyQualifiedName = "Sample.IHandlerA",
            GenericArity = 0
        });
        policy.MediatorContractEntries.Add(new MediatorContractPolicyEntry
        {
            Language = "C#",
            Library = "Sample.HandlerB",
            Role = "Handler",
            FullyQualifiedName = "Sample.IHandlerB",
            GenericArity = 0
        });
        var run = await new CSharpSemanticAnalysisAdapter().AnalyzeAsync(CreateRequest(workspace));
        var context = new ProjectArchitectureContext
        {
            SemanticAnalysisRuns = [run],
            SemanticSymbolIndex = SemanticSymbolIndex.Create([run])
        };

        var index = MediatorContractIndexBuilder.Build(
            context,
            MediatorContractRegistryLoader.Load(policy));

        index.DirectHandlerCalls.Should().BeEmpty();
        index.Status.Should().Be(MediatorContractIndexStatus.Incomplete);
    }

    private static SemanticAnalysisRequest CreateRequest(TemporaryCSharpWorkspace workspace) =>
        new()
        {
            Language = "C#",
            ProjectPath = workspace.Root,
            WorkspaceRoot = workspace.Root,
            ModuleName = "Fixture",
            BuildSystem = "DotNet",
            SourceRoots = [workspace.Root],
            SourceFiles = workspace.SourceFiles,
            ClasspathResolutionComplete = true
        };

    private static SemanticAnalysisRun CopyRun(
        SemanticAnalysisRun source,
        IEnumerable<Aegis.Shared.Architecture.Models.SemanticRelationship> relationships,
        string suffix) =>
        new()
        {
            RunId = source.RunId + suffix,
            Language = source.Language,
            EngineId = source.EngineId,
            EngineVersion = source.EngineVersion,
            ProjectPath = source.ProjectPath,
            TargetName = source.TargetName,
            SourceSetNames = source.SourceSetNames.ToList(),
            Status = source.Status,
            StartedAtUtc = source.StartedAtUtc,
            CompletedAtUtc = source.CompletedAtUtc,
            AnalyzedFileCount = source.AnalyzedFileCount,
            SkippedFileCount = source.SkippedFileCount,
            Capabilities = source.Capabilities.ToList(),
            Symbols = source.Symbols.ToList(),
            Relationships = relationships.ToList(),
            Registrations = source.Registrations.ToList()
        };

    private sealed class TemporaryCSharpWorkspace : IDisposable
    {
        private readonly string _root = Path.Combine(
            Path.GetTempPath(),
            "aegis-mediator-index-tests",
            Guid.NewGuid().ToString("N"));

        public string Root => _root;

        public IReadOnlyList<string> SourceFiles =>
            Directory.Exists(_root)
                ? Directory.GetFiles(_root, "*.cs", SearchOption.TopDirectoryOnly)
                : Array.Empty<string>();

        public TemporaryCSharpWorkspace() => Directory.CreateDirectory(_root);

        public void Write(string fileName, string content) =>
            File.WriteAllText(Path.Combine(_root, fileName), content);

        public void Dispose()
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
    }
}
