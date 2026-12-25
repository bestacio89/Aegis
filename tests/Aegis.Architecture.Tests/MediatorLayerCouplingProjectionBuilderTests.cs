using Aegis.Architecture.Evaluators.DesignPatterns.Mediator;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using FluentAssertions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class MediatorLayerCouplingProjectionBuilderTests
{
    [Fact]
    public void Build_projects_production_dependencies_between_distinct_architectural_layers()
    {
        var context = CreateCompleteContext();
        context.ArchitecturalComponents.AddRange(
        [
            new ArchitecturalComponentContext
            {
                Id = "presentation",
                Name = "Presentation",
                Role = "Presentation",
                ProductionSymbolCount = 4
            },
            new ArchitecturalComponentContext
            {
                Id = "application",
                Name = "Application",
                Role = "Application",
                ProductionSymbolCount = 8
            }
        ]);
        context.ArchitecturalComponentDependencies.Add(
            CreateDependency("presentation", "application"));

        var projection = MediatorLayerCouplingProjectionBuilder.Build(context);

        projection.Status.Should().Be(MediatorLayerCouplingProjectionStatus.Complete);
        projection.IsComplete.Should().BeTrue();
        projection.InterLayerDependencyCount.Should().Be(1);
        projection.InterLayerRelationshipCount.Should().Be(2);

        var edge = projection.Edges.Should().ContainSingle().Which;
        edge.SourceComponentId.Should().Be("presentation");
        edge.SourceLayer.Should().Be("Presentation");
        edge.TargetComponentId.Should().Be("application");
        edge.TargetLayer.Should().Be("Application");
        edge.RelationshipCount.Should().Be(2);
        edge.ResolvedRelationshipCount.Should().Be(2);
        edge.ContributingRelationships.Should().HaveCount(2);
        edge.EvidenceFiles.Should().ContainSingle().Which.Should().Be("/repo/src/Presentation/Orders.cs");
    }

    [Fact]
    public void Build_does_not_classify_same_layer_dependencies_as_inter_layer_coupling()
    {
        var context = CreateCompleteContext();
        context.ArchitecturalComponents.AddRange(
        [
            new ArchitecturalComponentContext
            {
                Id = "application-a",
                Name = "Application A",
                Role = "Application"
            },
            new ArchitecturalComponentContext
            {
                Id = "application-b",
                Name = "Application B",
                Role = " application "
            }
        ]);
        context.ArchitecturalComponentDependencies.Add(
            CreateDependency("application-a", "application-b"));

        var projection = MediatorLayerCouplingProjectionBuilder.Build(context);

        projection.Status.Should().Be(MediatorLayerCouplingProjectionStatus.Complete);
        projection.Edges.Should().BeEmpty();
        projection.InterLayerDependencyCount.Should().Be(0);
        projection.InterLayerRelationshipCount.Should().Be(0);
    }

    [Fact]
    public void Build_marks_projection_incomplete_when_dependency_layer_cannot_be_resolved()
    {
        var context = CreateCompleteContext();
        context.ArchitecturalComponents.Add(
            new ArchitecturalComponentContext
            {
                Id = "presentation",
                Name = "Presentation",
                Role = "Presentation"
            });
        context.ArchitecturalComponentDependencies.Add(
            CreateDependency("presentation", "missing"));

        var projection = MediatorLayerCouplingProjectionBuilder.Build(context);

        projection.Status.Should().Be(MediatorLayerCouplingProjectionStatus.Incomplete);
        projection.IsComplete.Should().BeFalse();
        projection.UnclassifiedDependencyCount.Should().Be(1);
        projection.Edges.Should().BeEmpty();
    }

    [Fact]
    public void Build_excludes_test_dependencies_from_production_layer_measurement()
    {
        var context = CreateCompleteContext();
        context.ArchitecturalComponents.AddRange(
        [
            new ArchitecturalComponentContext
            {
                Id = "presentation",
                Name = "Presentation",
                Role = "Presentation"
            },
            new ArchitecturalComponentContext
            {
                Id = "application",
                Name = "Application",
                Role = "Application"
            }
        ]);
        var testDependency = CreateDependency("presentation", "application");
        context.ArchitecturalComponentDependencies.Add(
            new ArchitecturalComponentDependencyContext
            {
                SourceComponentId = testDependency.SourceComponentId,
                SourceComponentName = testDependency.SourceComponentName,
                TargetComponentId = testDependency.TargetComponentId,
                TargetComponentName = testDependency.TargetComponentName,
                Scope = "Test",
                RelationshipCount = testDependency.RelationshipCount,
                ResolvedRelationshipCount = testDependency.ResolvedRelationshipCount,
                ContributingRelationships = testDependency.ContributingRelationships,
                EvidenceFiles = testDependency.EvidenceFiles
            });

        var projection = MediatorLayerCouplingProjectionBuilder.Build(context);

        projection.Status.Should().Be(MediatorLayerCouplingProjectionStatus.Complete);
        projection.Edges.Should().BeEmpty();
        projection.InterLayerRelationshipCount.Should().Be(0);
    }

    [Fact]
    public void Build_marks_projection_incomplete_when_any_semantic_run_is_partial()
    {
        var context = CreateCompleteContext();
        context.SemanticAnalysisRuns.Add(
            new SemanticAnalysisRun
            {
                RunId = "partial-run",
                Language = "C#",
                EngineId = "test-provider",
                ProjectPath = "/repo",
                Status = SemanticAnalysisStatus.PartiallyCompleted
            });

        var projection = MediatorLayerCouplingProjectionBuilder.Build(context);

        projection.Status.Should().Be(MediatorLayerCouplingProjectionStatus.Incomplete);
        projection.IsComplete.Should().BeFalse();
    }

    private static ProjectArchitectureContext CreateCompleteContext() =>
        new()
        {
            SemanticAnalysisRuns =
            [
                new SemanticAnalysisRun
                {
                    RunId = "complete-run",
                    Language = "C#",
                    EngineId = "test-provider",
                    ProjectPath = "/repo",
                    Status = SemanticAnalysisStatus.Completed
                }
            ]
        };

    private static ArchitecturalComponentDependencyContext CreateDependency(
        string sourceId,
        string targetId) =>
        new()
        {
            SourceComponentId = sourceId,
            SourceComponentName = sourceId,
            TargetComponentId = targetId,
            TargetComponentName = targetId,
            Scope = "Production",
            RelationshipCount = 2,
            ResolvedRelationshipCount = 2,
            ContributingRelationships =
            [
                new SemanticRelationshipReference
                {
                    RunId = "complete-run",
                    RelationshipId = "relationship-1",
                    RunIndex = 0,
                    RelationshipIndex = 0
                },
                new SemanticRelationshipReference
                {
                    RunId = "complete-run",
                    RelationshipId = "relationship-2",
                    RunIndex = 0,
                    RelationshipIndex = 1
                }
            ],
            EvidenceFiles = ["/repo/src/Presentation/Orders.cs"]
        };
}
