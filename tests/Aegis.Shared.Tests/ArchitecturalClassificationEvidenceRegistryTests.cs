using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Xunit;

namespace Aegis.Shared.Tests;

public sealed class ArchitecturalClassificationEvidenceRegistryTests
{
    [Fact]
    public void Registry_retains_duplicate_and_unresolved_declaration_occurrences()
    {
        var duplicate = new SemanticSymbol
        {
            Id = "provider-id",
            Name = "Order",
            QualifiedName = "sample.domain.Order",
            ContainerName = "sample.domain",
            ContainerKind = "Package",
            Language = "Java",
            FilePath = "/workspace/module/src/Order.java",
            Origin = SemanticSymbolOrigin.Source,
            EvidenceResolutionStatus = SemanticEvidenceResolutionStatus.Resolved
        };
        var unresolved = new SemanticSymbol
        {
            Id = "provider-id",
            Name = "Missing",
            QualifiedName = "sample.domain.Missing",
            ContainerName = "sample.domain",
            ContainerKind = "Package",
            Language = "Java",
            FilePath = "/workspace/module/src/Missing.java",
            Origin = SemanticSymbolOrigin.Source,
            EvidenceResolutionStatus = SemanticEvidenceResolutionStatus.Ambiguous
        };
        var run = new SemanticAnalysisRun
        {
            RunId = "run",
            Language = "Java",
            EngineId = "jdt",
            ProjectPath = "/workspace/module",
            Status = SemanticAnalysisStatus.PartiallyCompleted,
            Symbols = [duplicate, unresolved]
        };
        var component = new ArchitectureComponentContext
        {
            Id = "java-package:/workspace/module:sample.domain",
            QualifiedName = "sample.domain",
            Language = "Java",
            ComponentKind = "Package",
            BuildModulePath = "/workspace/module",
            SourceFiles =
            [
                "/workspace/module/src/Order.java",
                "/workspace/module/src/Missing.java"
            ]
        };

        var index = SemanticSymbolIndex.Create([run]);
        var registry = ArchitecturalClassificationEvidenceRegistry.Create(index, [component]);

        Assert.Equal(2, registry.Count);
        Assert.Equal(["0:0", "0:1"], registry.Evidence.Select(item => item.EvidenceId));
        Assert.Equal(2, registry.ForCodeComponent(component.Id).Count);
        Assert.Equal("provider-id", registry.Evidence[0].Occurrence.Symbol.Id);
        Assert.Equal("provider-id", registry.Evidence[1].Occurrence.Symbol.Id);
        Assert.Equal(SemanticEvidenceResolutionStatus.Resolved, registry.Evidence[0].ResolutionStatus);
        Assert.Equal(SemanticEvidenceResolutionStatus.Ambiguous, registry.Evidence[1].ResolutionStatus);
        Assert.All(registry.Evidence, item =>
        {
            Assert.Equal(component.Id, item.CodeComponentId);
            Assert.Equal(SemanticAnalysisStatus.PartiallyCompleted, item.RunStatus);
        });
    }

    [Fact]
    public void Registry_retains_failed_run_and_unmapped_external_declarations_without_assigning_them()
    {
        var external = new SemanticSymbol
        {
            Id = "external-id",
            Name = "ExternalType",
            QualifiedName = "external.ExternalType",
            ContainerName = "external",
            ContainerKind = "Package",
            Language = "Java",
            Origin = SemanticSymbolOrigin.External,
            EvidenceResolutionStatus = SemanticEvidenceResolutionStatus.Observed
        };
        var run = new SemanticAnalysisRun
        {
            RunId = "failed",
            Language = "Java",
            EngineId = "jdt",
            ProjectPath = "/workspace/module",
            Status = SemanticAnalysisStatus.Failed,
            Symbols = [external]
        };

        var registry = ArchitecturalClassificationEvidenceRegistry.Create(
            SemanticSymbolIndex.Create([run]),
            []);

        var evidence = Assert.Single(registry.Evidence);
        Assert.Equal("0:0", evidence.EvidenceId);
        Assert.Null(evidence.CodeComponentId);
        Assert.Equal(SemanticAnalysisStatus.Failed, evidence.RunStatus);
        Assert.Equal(SemanticEvidenceResolutionStatus.Observed, evidence.ResolutionStatus);
        Assert.Empty(registry.ForCodeComponent("missing"));
    }

    [Fact]
    public void Reverse_logical_component_lookup_is_derived_from_membership_evidence_references()
    {
        var run = new SemanticAnalysisRun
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
        };
        var component = new ArchitectureComponentContext
        {
            Id = "domain-package",
            QualifiedName = "sample.domain",
            Language = "Java",
            ComponentKind = "Package",
            BuildModulePath = "/workspace/module",
            SourceFiles = ["/workspace/module/src/Order.java"]
        };
        var registry = ArchitecturalClassificationEvidenceRegistry.Create(
            SemanticSymbolIndex.Create([run]),
            [component]);
        var memberships = new[]
        {
            new ArchitecturalComponentMembership
            {
                CodeComponentId = component.Id,
                ArchitecturalComponentId = "logical-domain",
                EvidenceIds = ["0:0"]
            }
        };

        var evidence = Assert.Single(registry.ForArchitecturalComponent("logical-domain", memberships));

        Assert.Equal("0:0", evidence.EvidenceId);
        Assert.Equal(component.Id, evidence.CodeComponentId);
        Assert.Empty(registry.ForArchitecturalComponent("other", memberships));
    }
}
