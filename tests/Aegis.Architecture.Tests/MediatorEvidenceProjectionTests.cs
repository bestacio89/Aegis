using Aegis.Architecture.Analysis.Semantics;
using Aegis.Architecture.Evaluators;
using Aegis.Architecture.Evaluators.DesignPatterns;
using Aegis.Architecture.Evaluators.DesignPatterns.Mediator;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Aegis.Shared.Architecture.Models.Policies;
using Aegis.Shared.Architecture.Models.Policies.Architecture;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class MediatorEvidenceProjectionTests
{
    [Fact]
    public async Task Build_projects_resolved_calls_with_source_provenance_and_module_ownership()
    {
        using var workspace = new TemporaryCSharpWorkspace();
        var run = await AnalyzeAsync(workspace);
        var context = CreateContext(workspace, [run], ProjectSourceRootOwnership.Production);

        var projection = BuildProjection(context);

        projection.Status.Should().Be(MediatorEvidenceProjectionStatus.Complete);
        var file = projection.Files.Should().ContainSingle().Subject;
        file.FilePath.Should().Be(Path.Combine(workspace.Root, "Mediator.cs"));
        file.Ownership.Should().Be(ProjectSourceRootOwnership.Production);
        file.ObservedDispatchCallCount.Should().Be(1);
        file.ObservedDirectHandlerCallCount.Should().Be(2);
        file.DispatchEvidenceIds.Should().ContainSingle();
        file.DirectHandlerEvidenceIds.Should().HaveCount(2);
        file.EvidenceLines.Should().HaveCount(3);
        file.DispatchAttributionAmbiguous.Should().BeFalse();
        file.DirectHandlerAttributionAmbiguous.Should().BeFalse();
        projection.UnattributedEvidenceCount.Should().Be(0);
        projection.AmbiguousFileCount.Should().Be(0);

        var evaluator = new MediatorSemanticEvidenceEvaluator(
            NullLogger<MediatorSemanticEvidenceEvaluator>.Instance,
            Options.Create(new AegisArchitecturePolicy()));
        var results = (await evaluator.EvaluateAsync(workspace.Root, context)).ToArray();

        var fileFact = results.Should().ContainSingle(result =>
            result.Metadata.GetValueOrDefault(BaseArchitectureEvaluator.FilePathMetadataKey)
                == file.FilePath).Subject;
        fileFact.Metrics["ObservedMediatorDispatchCallCount"].Should().Be(1);
        fileFact.Metrics["ObservedDirectHandlerCallCount"].Should().Be(2);
        fileFact.Metrics["MediatorDirectCallCount"].Should().Be(2);
        fileFact.Metadata["MetricUnit.MediatorDirectCallCount"].Should().Be("ResolvedProductionSourceCallSiteCount");
        fileFact.Metadata["SemanticEvidenceLevel"].Should().Be("Observed");
        fileFact.Metadata["RuntimeExecutionEstablished"].Should().Be(bool.FalseString);
        fileFact.Metadata["MediatorSourceOwnership"].Should().Be("Production");

        var statusFact = results.Should().ContainSingle(result =>
            result.Metadata.GetValueOrDefault(BaseArchitectureEvaluator.EvaluationScopeMetadataKey)
                == BaseArchitectureEvaluator.ProjectScope).Subject;
        statusFact.Metrics.Should().BeEmpty();
        statusFact.Metadata["ProjectionStatus"].Should().Be("Complete");
    }

    [Fact]
    public async Task Build_collapses_duplicate_build_observations_only_at_exact_matching_source_sites()
    {
        using var workspace = new TemporaryCSharpWorkspace();
        var run = await AnalyzeAsync(workspace);
        var duplicateRun = CopyRun(run, "duplicate");
        var runs = new[] { run, duplicateRun };
        var context = CreateContext(workspace, runs, ProjectSourceRootOwnership.Production);

        var projection = BuildProjection(context);

        projection.Status.Should().Be(MediatorEvidenceProjectionStatus.Complete);
        var file = projection.Files.Should().ContainSingle().Subject;
        file.ObservedDispatchCallCount.Should().Be(1);
        file.ObservedDirectHandlerCallCount.Should().Be(2);
        file.DispatchEvidenceIds.Should().HaveCount(2);
        file.DirectHandlerEvidenceIds.Should().HaveCount(4);
        file.DuplicateObservationsCollapsed.Should().Be(3);
        projection.DuplicateObservationsCollapsed.Should().Be(3);
    }

    [Fact]
    public async Task Build_withholds_file_measurements_when_duplicate_runs_have_no_column_identity()
    {
        using var workspace = new TemporaryCSharpWorkspace();
        var run = await AnalyzeAsync(workspace);
        var duplicateRun = CopyRun(
            run,
            "without-columns",
            relationship => CopyRelationship(
                relationship,
                relationship.Provenance.Select(provenance =>
                    new SemanticEvidenceProvenance
                    {
                        AnalyzerId = provenance.AnalyzerId,
                        Source = provenance.Source,
                        FilePath = provenance.FilePath,
                        StartLine = provenance.StartLine,
                        StartColumn = null,
                        Confidence = provenance.Confidence
                    }).ToList()));
        var context = CreateContext(
            workspace,
            [run, duplicateRun],
            ProjectSourceRootOwnership.Production);

        var projection = BuildProjection(context);

        projection.Status.Should().Be(MediatorEvidenceProjectionStatus.Ambiguous);
        projection.AmbiguousFileCount.Should().Be(1);
        var file = projection.Files.Should().ContainSingle().Subject;
        file.ObservedDispatchCallCount.Should().BeNull();
        file.ObservedDirectHandlerCallCount.Should().BeNull();
        file.DispatchAttributionAmbiguous.Should().BeTrue();
        file.DirectHandlerAttributionAmbiguous.Should().BeTrue();

        var evaluator = new MediatorSemanticEvidenceEvaluator(
            NullLogger<MediatorSemanticEvidenceEvaluator>.Instance,
            Options.Create(new AegisArchitecturePolicy()));
        var results = (await evaluator.EvaluateAsync(workspace.Root, context)).ToArray();
        var fileFact = results.Should().ContainSingle(result =>
            result.Metadata.GetValueOrDefault(BaseArchitectureEvaluator.FilePathMetadataKey)
                == file.FilePath).Subject;
        fileFact.Metrics.Should().BeEmpty();
        fileFact.Metadata["DispatchMeasurementStatus"].Should().Be("AmbiguousAttribution");
        fileFact.Metadata["DirectHandlerMeasurementStatus"].Should().Be("AmbiguousAttribution");
    }

    [Fact]
    public async Task Build_marks_call_observations_without_source_file_provenance_unattributed()
    {
        using var workspace = new TemporaryCSharpWorkspace();
        var run = await AnalyzeAsync(workspace);
        var runWithoutCallLocations = CopyRun(
            run,
            "without-locations",
            relationship => relationship.Kind == SemanticRelationshipKind.Calls
                ? CopyRelationship(relationship, [])
                : relationship);
        var context = CreateContext(
            workspace,
            [runWithoutCallLocations],
            ProjectSourceRootOwnership.Production);

        var projection = BuildProjection(context);

        projection.Status.Should().Be(MediatorEvidenceProjectionStatus.Incomplete);
        projection.UnattributedEvidenceCount.Should().Be(3);
        projection.Files.Should().BeEmpty();
    }

    [Fact]
    public async Task Build_uses_discovered_source_root_ownership_and_keeps_unknown_ownership_unknown()
    {
        using var workspace = new TemporaryCSharpWorkspace();
        var run = await AnalyzeAsync(workspace);

        var testContext = CreateContext(workspace, [run], ProjectSourceRootOwnership.Test);
        var testProjection = BuildProjection(testContext);
        testProjection.Files.Should().ContainSingle().Which.Ownership
            .Should().Be(ProjectSourceRootOwnership.Test);

        var unknownContext = CreateContext(workspace, [run], null);
        var unknownProjection = BuildProjection(unknownContext);
        unknownProjection.Files.Should().ContainSingle().Which.Ownership
            .Should().Be(ProjectSourceRootOwnership.Unknown);
    }

    [Fact]
    public async Task Evaluator_reports_missing_symbol_index_without_fabricating_numeric_measurements()
    {
        using var workspace = new TemporaryCSharpWorkspace();
        var context = new ProjectArchitectureContext
        {
            ProjectName = "MissingSemanticIndexFixture",
            RootPath = workspace.Root,
            Language = "C#",
            SemanticAnalysisRuns = []
        };
        var evaluator = new MediatorSemanticEvidenceEvaluator(
            NullLogger<MediatorSemanticEvidenceEvaluator>.Instance,
            Options.Create(new AegisArchitecturePolicy()));

        var results = (await evaluator.EvaluateAsync(workspace.Root, context)).ToArray();

        var statusFact = results.Should().ContainSingle().Subject;
        statusFact.Metadata["ProjectionStatus"].Should().Be("Incomplete");
        statusFact.Metadata["SemanticIndexStatus"].Should().Be("Unavailable");
        statusFact.Metrics.Should().BeEmpty();
    }

    [Fact]
    public async Task Build_preserves_observed_calls_but_marks_projection_incomplete_for_partial_semantic_runs()
    {
        using var workspace = new TemporaryCSharpWorkspace();
        var completeRun = await AnalyzeAsync(workspace);
        var partialRun = CopyRun(
            completeRun,
            "partial",
            status: SemanticAnalysisStatus.PartiallyCompleted);
        var context = CreateContext(
            workspace,
            [partialRun],
            ProjectSourceRootOwnership.Production);

        var projection = BuildProjection(context);

        projection.Status.Should().Be(MediatorEvidenceProjectionStatus.Incomplete);
        var file = projection.Files.Should().ContainSingle().Subject;
        file.ObservedDispatchCallCount.Should().Be(1);
        file.ObservedDirectHandlerCallCount.Should().Be(2);
    }

    private static MediatorEvidenceProjection BuildProjection(
        ProjectArchitectureContext context)
    {
        var index = MediatorSemanticCallCorrelationIndexBuilder.Build(
            context,
            MediatorContractRegistryLoader.Load(new DesignPatternPolicy()));

        return MediatorEvidenceProjectionBuilder.Build(context, index);
    }

    private static async Task<SemanticAnalysisRun> AnalyzeAsync(
        TemporaryCSharpWorkspace workspace)
    {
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

                public sealed class Handler : MediatR.IRequestHandler<Request>
                {
                    public void Handle(Request request) { }
                }

                public sealed class Caller
                {
                    public void Run(
                        MediatR.IMediator mediator,
                        MediatR.IRequestHandler<Request> handler,
                        Handler concreteHandler,
                        Request request)
                    {
                        mediator.Send(request);
                        handler.Handle(request);
                        concreteHandler.Handle(request);
                    }
                }
            }
            """);

        return await new CSharpSemanticAnalysisAdapter().AnalyzeAsync(new SemanticAnalysisRequest
        {
            Language = "C#",
            ProjectPath = workspace.Root,
            WorkspaceRoot = workspace.Root,
            ModuleName = "Fixture",
            BuildSystem = "DotNet",
            SourceRoots = [workspace.Root],
            SourceFiles = workspace.SourceFiles,
            ClasspathResolutionComplete = true
        });
    }

    private static ProjectArchitectureContext CreateContext(
        TemporaryCSharpWorkspace workspace,
        IEnumerable<SemanticAnalysisRun> runs,
        ProjectSourceRootOwnership? ownership)
    {
        var semanticRuns = runs.ToList();
        return new ProjectArchitectureContext
        {
            ProjectName = "MediatorProjectionFixture",
            RootPath = workspace.Root,
            Language = "C#",
            Modules =
            [
                new ProjectModuleContext
                {
                    Name = "Fixture",
                    Path = workspace.Root,
                    ProjectKind = "Library",
                    SourceRoots = ownership is null
                        ? []
                        :
                        [
                            new ProjectSourceRoot
                            {
                                Directory = workspace.Root,
                                Ownership = ownership.Value,
                                Origin = ProjectSourceRootOrigin.Explicit,
                                Languages = ["C#"]
                            }
                        ]
                }
            ],
            SemanticAnalysisRuns = semanticRuns,
            SemanticSymbolIndex = SemanticSymbolIndex.Create(semanticRuns)
        };
    }

    private static SemanticAnalysisRun CopyRun(
        SemanticAnalysisRun source,
        string suffix,
        Func<SemanticRelationship, SemanticRelationship>? relationshipTransform = null,
        SemanticAnalysisStatus? status = null) =>
        new()
        {
            RunId = source.RunId + suffix,
            Language = source.Language,
            EngineId = source.EngineId,
            EngineVersion = source.EngineVersion,
            ProjectPath = source.ProjectPath,
            TargetName = source.TargetName,
            SourceSetNames = source.SourceSetNames.ToList(),
            Status = status ?? source.Status,
            StartedAtUtc = source.StartedAtUtc,
            CompletedAtUtc = source.CompletedAtUtc,
            AnalyzedFileCount = source.AnalyzedFileCount,
            SkippedFileCount = source.SkippedFileCount,
            Capabilities = source.Capabilities.ToList(),
            Symbols = source.Symbols.ToList(),
            Relationships = source.Relationships
                .Select(relationshipTransform ?? (relationship => relationship))
                .ToList(),
            Registrations = source.Registrations.ToList()
        };

    private static SemanticRelationship CopyRelationship(
        SemanticRelationship source,
        List<SemanticEvidenceProvenance> provenance) =>
        new()
        {
            Id = source.Id,
            SourceSymbolId = source.SourceSymbolId,
            TargetSymbolId = source.TargetSymbolId,
            ReceiverTypeSymbolId = source.ReceiverTypeSymbolId,
            TargetTypeIdentity = source.TargetTypeIdentity,
            ReceiverTypeIdentity = source.ReceiverTypeIdentity,
            UnresolvedTarget = source.UnresolvedTarget,
            Kind = source.Kind,
            ResolutionStatus = source.ResolutionStatus,
            IsTestCode = source.IsTestCode,
            Provenance = provenance
        };

    private sealed class TemporaryCSharpWorkspace : IDisposable
    {
        private readonly string _root = Path.Combine(
            Path.GetTempPath(),
            "aegis-mediator-projection-tests",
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
