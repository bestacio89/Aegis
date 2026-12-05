using Aegis.Architecture.Analysis.Classification;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class ArchitecturalClassificationEvidenceIntegrationTests
{
    [Fact]
    public void Classifier_attaches_semantic_evidence_to_explicit_membership_and_exposes_reverse_lookup()
    {
        var codeComponent = new ArchitectureComponentContext
        {
            Id = "java-package:/workspace/module:sample.domain",
            Name = "domain",
            QualifiedName = "sample.domain",
            Language = "Java",
            ComponentKind = "Package",
            BuildModuleName = "module",
            BuildModulePath = "/workspace/module",
            SourceFiles = ["/workspace/module/src/Order.java"],
            ProductionSymbolCount = 1
        };
        var context = new ProjectArchitectureContext
        {
            RootPath = "/workspace",
            ArchitectureComponents = [codeComponent],
            SemanticAnalysisRuns =
            [
                new SemanticAnalysisRun
                {
                    RunId = "run",
                    Language = "Java",
                    EngineId = "jdt",
                    ProjectPath = "/workspace/module",
                    Status = SemanticAnalysisStatus.Completed,
                    Symbols =
                    [
                        new SemanticSymbol
                        {
                            Id = "type-id",
                            Name = "Order",
                            QualifiedName = "sample.domain.Order",
                            ContainerName = "sample.domain",
                            ContainerKind = "Package",
                            Language = "Java",
                            FilePath = "/workspace/module/src/Order.java",
                            Origin = SemanticSymbolOrigin.Source,
                            EvidenceResolutionStatus = SemanticEvidenceResolutionStatus.Resolved
                        }
                    ]
                }
            ]
        };
        var configuration = new ArchitectureMapConfiguration
        {
            Mappings =
            [
                new ArchitectureComponentMapping
                {
                    Id = "domain-map",
                    ComponentId = "logical-domain",
                    ComponentName = "Domain",
                    MatchKind = ArchitectureMappingMatchKind.Exact,
                    Value = "sample.domain"
                }
            ]
        };

        ArchitecturalComponentClassifier.Classify(context, configuration);

        var membership = Assert.Single(context.ArchitecturalComponentMemberships);
        Assert.Equal(ArchitectureClassificationSource.ExplicitMapping, membership.ClassificationSource);
        Assert.Equal(["0:0"], membership.EvidenceIds);
        var registry = Assert.IsType<ArchitecturalClassificationEvidenceRegistry>(
            context.ClassificationEvidenceRegistry);
        var evidence = Assert.Single(registry.ForArchitecturalComponent(
            "logical-domain",
            context.ArchitecturalComponentMemberships));
        Assert.Equal("type-id", evidence.Occurrence.Symbol.Id);
        Assert.Equal("0:0", evidence.EvidenceId);
    }

    [Fact]
    public void Classifier_preserves_evidence_references_for_unclassified_memberships()
    {
        var codeComponent = new ArchitectureComponentContext
        {
            Id = "java-package:/workspace/module:sample.misc",
            Name = "misc",
            QualifiedName = "sample.misc",
            Language = "Java",
            ComponentKind = "Package",
            BuildModuleName = "module",
            BuildModulePath = "/workspace/module",
            SourceFiles = ["/workspace/module/src/Thing.java"]
        };
        var context = new ProjectArchitectureContext
        {
            RootPath = "/workspace",
            ArchitectureComponents = [codeComponent],
            SemanticAnalysisRuns =
            [
                new SemanticAnalysisRun
                {
                    RunId = "run",
                    Language = "Java",
                    EngineId = "jdt",
                    ProjectPath = "/workspace/module",
                    Status = SemanticAnalysisStatus.Completed,
                    Symbols =
                    [
                        new SemanticSymbol
                        {
                            Id = "thing-id",
                            Name = "Thing",
                            QualifiedName = "sample.misc.Thing",
                            ContainerName = "sample.misc",
                            ContainerKind = "Package",
                            Language = "Java",
                            FilePath = "/workspace/module/src/Thing.java",
                            Origin = SemanticSymbolOrigin.Source,
                            EvidenceResolutionStatus = SemanticEvidenceResolutionStatus.Declared
                        }
                    ]
                }
            ]
        };

        ArchitecturalComponentClassifier.Classify(context);

        var membership = Assert.Single(context.ArchitecturalComponentMemberships);
        Assert.Null(membership.ArchitecturalComponentId);
        Assert.Equal(["0:0"], membership.EvidenceIds);
        Assert.Equal(SemanticEvidenceResolutionStatus.Declared,
            Assert.Single(context.ClassificationEvidenceRegistry!.ForCodeComponent(codeComponent.Id)).ResolutionStatus);
    }
}
