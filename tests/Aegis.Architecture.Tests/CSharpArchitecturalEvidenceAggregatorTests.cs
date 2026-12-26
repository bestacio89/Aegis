using System.Collections.Immutable;
using System.IO;
using Aegis.Architecture.Analysis.Classification;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class CSharpArchitecturalEvidenceAggregatorTests
{
    [Fact]
    public void Aggregate_resolves_unique_project_and_preserves_typed_declaration_and_relationship_references()
    {
        var context = CreateContext(
            CreateRun(
                SemanticAnalysisStatus.Completed,
                [
                    CreateSymbol("source", "OrderService", "/workspace/src/App/OrderService.cs"),
                    CreateSymbol("target", "IOrderRepository", "/workspace/src/App/OrderService.cs")
                ],
                [
                    new SemanticRelationship
                    {
                        Id = "relationship",
                        SourceSymbolId = "source",
                        TargetSymbolId = "target",
                        Kind = SemanticRelationshipKind.DependsOn,
                        ResolutionStatus = SemanticResolutionStatus.Resolved
                    }
                ]));

        var result = CSharpArchitecturalEvidenceAggregator.Aggregate(
            context,
            Assert.Single(context.ArchitectureComponents));

        Assert.Equal(CSharpProjectOwnershipStatus.Resolved, result.ProjectOwnershipStatus);
        Assert.Equal(Path.GetFullPath("/workspace/src/App/App.csproj"), result.ProjectPath);
        Assert.True(result.ProjectConfigurationComplete);
        Assert.Equal(2, result.Declarations.Count);
        Assert.Equal(2, result.ResolvedDeclarations.Count);
        Assert.Single(result.Relationships);
        Assert.Single(result.ResolvedRelationships);
        Assert.Contains(result.EvidenceReferences, reference =>
            reference.Kind == ArchitecturalClassificationEvidenceKind.Declaration
            && reference.EvidenceId == "0:0");
        Assert.Contains(result.EvidenceReferences, reference =>
            reference.Kind == ArchitecturalClassificationEvidenceKind.Declaration
            && reference.EvidenceId == "0:1");
        Assert.Contains(result.EvidenceReferences, reference =>
            reference.Kind == ArchitecturalClassificationEvidenceKind.Relationship
            && reference.EvidenceId == "0:0");
        Assert.True(result.SemanticCoverageComplete);
    }

    [Fact]
    public void Aggregate_does_not_assign_project_ownership_when_directory_contains_multiple_projects()
    {
        var context = CreateContext(
            CreateRun(
                SemanticAnalysisStatus.Completed,
                [CreateSymbol("source", "OrderService", "/workspace/src/App/OrderService.cs")],
                []));

        context.DotNetProjectConfigurations = new DotNetProjectConfigurationRegistry(
            ImmutableArray.Create(
                CreateProject("/workspace/src/App/App.csproj"),
                CreateProject("/workspace/src/App/App.Tests.csproj")));

        var result = CSharpArchitecturalEvidenceAggregator.Aggregate(
            context,
            Assert.Single(context.ArchitectureComponents));

        Assert.Equal(CSharpProjectOwnershipStatus.Ambiguous, result.ProjectOwnershipStatus);
        Assert.Null(result.ProjectPath);
        Assert.Single(result.Declarations);
        Assert.Empty(result.ResolvedDeclarations);
        Assert.Empty(result.EvidenceReferences);
        Assert.False(result.SemanticCoverageComplete);
    }

    [Fact]
    public void Aggregate_retains_partial_run_observations_without_promoting_them_to_authoritative_evidence()
    {
        var context = CreateContext(
            CreateRun(
                SemanticAnalysisStatus.PartiallyCompleted,
                [CreateSymbol("source", "OrderService", "/workspace/src/App/OrderService.cs")],
                [
                    new SemanticRelationship
                    {
                        Id = "relationship",
                        SourceSymbolId = "source",
                        TargetSymbolId = "missing",
                        Kind = SemanticRelationshipKind.DependsOn,
                        ResolutionStatus = SemanticResolutionStatus.Unresolved
                    }
                ]));

        var result = CSharpArchitecturalEvidenceAggregator.Aggregate(
            context,
            Assert.Single(context.ArchitectureComponents));

        Assert.Equal(CSharpProjectOwnershipStatus.Resolved, result.ProjectOwnershipStatus);
        Assert.Single(result.Declarations);
        Assert.Empty(result.ResolvedDeclarations);
        Assert.Single(result.Relationships);
        Assert.Empty(result.ResolvedRelationships);
        Assert.Empty(result.EvidenceReferences);
        Assert.False(result.SemanticCoverageComplete);
    }

    [Fact]
    public void Aggregate_requires_unique_resolved_relationship_endpoints()
    {
        var context = CreateContext(
            CreateRun(
                SemanticAnalysisStatus.Completed,
                [
                    CreateSymbol("source", "OrderService", "/workspace/src/App/OrderService.cs"),
                    CreateSymbol("target", "IOrderRepository", "/workspace/src/App/OrderService.cs"),
                    CreateSymbol("target", "IOrderRepository", "/workspace/src/App/OrderService.cs")
                ],
                [
                    new SemanticRelationship
                    {
                        Id = "relationship",
                        SourceSymbolId = "source",
                        TargetSymbolId = "target",
                        Kind = SemanticRelationshipKind.DependsOn,
                        ResolutionStatus = SemanticResolutionStatus.Resolved
                    }
                ]));

        var result = CSharpArchitecturalEvidenceAggregator.Aggregate(
            context,
            Assert.Single(context.ArchitectureComponents));

        Assert.Equal(3, result.Declarations.Count);
        Assert.Equal(3, result.ResolvedDeclarations.Count);
        Assert.Single(result.Relationships);
        Assert.Empty(result.ResolvedRelationships);
        Assert.DoesNotContain(result.EvidenceReferences, reference =>
            reference.Kind == ArchitecturalClassificationEvidenceKind.Relationship);
    }

    private static ProjectArchitectureContext CreateContext(SemanticAnalysisRun run)
    {
        var projectPath = "/workspace/src/App/App.csproj";
        var modulePath = "/workspace/src/App";

        return new ProjectArchitectureContext
        {
            RootPath = "/workspace",
            DotNetProjectConfigurations = new DotNetProjectConfigurationRegistry(
                ImmutableArray.Create(CreateProject(projectPath))),
            ArchitectureComponents =
            [
                new ArchitectureComponentContext
                {
                    Id = "app-project",
                    Name = "App",
                    QualifiedName = "App",
                    Language = "C#",
                    ComponentKind = "Project",
                    BuildModuleName = "App",
                    BuildModulePath = modulePath,
                    SourceFiles =
                    [
                        "/workspace/src/App/OrderService.cs",
                        "/workspace/src/App/IOrderRepository.cs"
                    ]
                }
            ],
            SemanticAnalysisRuns = [run]
        };
    }

    private static DotNetProjectConfigurationSnapshot CreateProject(string projectPath) =>
        new(
            projectPath,
            "Microsoft.NET.Sdk",
            DotNetConfigurationEvidenceStatus.Resolved);

    private static SemanticAnalysisRun CreateRun(
        SemanticAnalysisStatus status,
        List<SemanticSymbol> symbols,
        List<SemanticRelationship> relationships) =>
        new()
        {
            RunId = "csharp-run",
            Language = "C#",
            EngineId = "roslyn",
            ProjectPath = "/workspace/src/App",
            Status = status,
            AnalyzedFileCount = 1,
            SkippedFileCount = status == SemanticAnalysisStatus.Completed ? 0 : 1,
            Symbols = symbols,
            Relationships = relationships
        };

    private static SemanticSymbol CreateSymbol(string id, string name, string filePath) =>
        new()
        {
            Id = id,
            Name = name,
            QualifiedName = $"App.{name}",
            Language = "C#",
            ProjectPath = "/workspace/src/App",
            FilePath = filePath,
            Origin = SemanticSymbolOrigin.Source,
            DeclarationRole = SemanticDeclarationRole.Class,
            EvidenceResolutionStatus = SemanticEvidenceResolutionStatus.Resolved
        };
}
