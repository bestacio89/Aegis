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
                    private readonly MediatR.IRequestHandler<Request> _handler;

                    public Caller(
                        MediatR.IMediator mediator,
                        MediatR.IRequestHandler<Request> handler)
                    {
                        _mediator = mediator;
                        _handler = handler;
                    }

                    public void Dispatch(Request request)
                    {
                        _mediator.Send(request);
                        _mediator.Send(request);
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
        index.DispatchCalls.Should().HaveCount(2);
        index.DispatchCalls.Should().OnlyContain(call =>
            call.Definition.FullyQualifiedName == "MediatR.IMediator"
            && call.TargetMethod.Name == "Send");
        index.DispatchCalls.Select(call => call.Evidence.RelationshipIndex)
            .Should().OnlyHaveUniqueItems();

        index.DirectHandlerCalls.Should().HaveCount(3);
        index.DirectHandlerCalls.Should().OnlyContain(call =>
            call.Definition.FullyQualifiedName == "MediatR.IRequestHandler"
            && call.TargetMethod.Name == "Handle");
        index.DirectHandlerCalls.Select(call => call.Evidence.RelationshipIndex)
            .Should().OnlyHaveUniqueItems();
        index.DirectHandlerCalls.Should().ContainSingle(call =>
            call.HandlerImplementationSymbol is not null
            && call.HandlerImplementationSymbol.Name == "RequestHandler");
        index.DirectHandlerCalls.Should().Contain(call =>
            call.HandlerImplementationSymbol is null
            && call.HandlerContractSymbol.QualifiedName.Contains(
                "MediatR.IRequestHandler",
                StringComparison.Ordinal));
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
