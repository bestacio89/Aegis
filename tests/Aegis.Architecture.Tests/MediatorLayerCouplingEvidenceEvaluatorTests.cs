using Aegis.Architecture.Evaluators.DesignPatterns;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class MediatorLayerCouplingEvidenceEvaluatorTests
{
    [Fact]
    public async Task EvaluateAsync_emits_diagnostic_measurements_for_complete_production_layer_evidence()
    {
        var evaluator = new MediatorLayerCouplingEvidenceEvaluator(
            NullLogger<MediatorLayerCouplingEvidenceEvaluator>.Instance);
        var context = new ProjectArchitectureContext
        {
            ProjectName = "Orders",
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
            ],
            ArchitecturalComponents =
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
            ],
            ArchitecturalComponentDependencies =
            [
                new ArchitecturalComponentDependencyContext
                {
                    SourceComponentId = "presentation",
                    SourceComponentName = "Presentation",
                    TargetComponentId = "application",
                    TargetComponentName = "Application",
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
                }
            ]
        };

        var results = (await evaluator.EvaluateAsync("/repo", context)).ToArray();

        var result = results.Should().ContainSingle().Which;
        result.Source.Should().Be("MediatorLayerCouplingEvidenceEvaluator");
        result.Metadata["ProjectionStatus"].Should().Be("Complete");
        result.Metadata["AnalysisComplete"].Should().Be("true");
        result.Metrics["ObservedInterLayerDependencyCount"].Should().Be(1);
        result.Metrics["ObservedInterLayerRelationshipCount"].Should().Be(2);
        result.Metadata["RuntimeExecutionEstablished"].Should().Be(bool.FalseString);
        result.Metadata["InterLayerDependencyEvidence"].Should().Contain("relationship-1");
    }

    [Fact]
    public async Task EvaluateAsync_withholds_numeric_measurements_when_semantic_coverage_is_incomplete()
    {
        var evaluator = new MediatorLayerCouplingEvidenceEvaluator(
            NullLogger<MediatorLayerCouplingEvidenceEvaluator>.Instance);
        var context = new ProjectArchitectureContext
        {
            ProjectName = "Orders",
            SemanticAnalysisRuns =
            [
                new SemanticAnalysisRun
                {
                    RunId = "partial-run",
                    Language = "C#",
                    EngineId = "test-provider",
                    ProjectPath = "/repo",
                    Status = SemanticAnalysisStatus.PartiallyCompleted
                }
            ]
        };

        var results = (await evaluator.EvaluateAsync("/repo", context)).ToArray();

        var result = results.Should().ContainSingle().Which;
        result.Metadata["ProjectionStatus"].Should().Be("Incomplete");
        result.Metadata["AnalysisComplete"].Should().Be("false");
        result.Metrics.Should().NotContainKey("ObservedInterLayerDependencyCount");
        result.Metrics.Should().NotContainKey("ObservedInterLayerRelationshipCount");
    }
}
