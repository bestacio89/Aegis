using Aegis.Architecture.Evaluators.DesignPatterns.Mediator;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using FluentAssertions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class MediatorApplicabilityCandidateProjectionBuilderTests
{
    [Fact]
    public void Build_creates_candidate_for_one_method_calling_two_distinct_components_across_known_roles()
    {
        var context = CreateContext(
            CreateRun(
                CreateSymbol("source", "Execute", "Orders.Application", "Application.cs"),
                CreateSymbol("domain", "Validate", "Orders.Domain", "Domain.cs"),
                CreateSymbol("repository", "Save", "Orders.Infrastructure", "Repository.cs")),
            CreateCall("source", "domain", 41),
            CreateCall("source", "repository", 42));

        var projection = MediatorApplicabilityCandidateProjectionBuilder.Build(context);

        projection.IsComplete.Should().BeTrue();
        projection.CandidateCount.Should().Be(1);
        var candidate = projection.Candidates.Should().ContainSingle().Which;
        candidate.Source.Occurrence.Symbol.Name.Should().Be("Execute");
        candidate.DistinctTargetComponentCount.Should().Be(2);
        candidate.CallOccurrenceCount.Should().Be(2);
        candidate.Targets.Select(target => target.Ownership.ArchitecturalComponentId)
            .Should().BeEquivalentTo(new[] { "domain", "infrastructure" });
        candidate.Targets.SelectMany(target => target.Calls)
            .Select(call => call.Evidence.RelationshipIndex)
            .Should().BeEquivalentTo(new[] { 0, 1 });
        candidate.Targets.SelectMany(target => target.Calls)
            .Should().OnlyContain(call =>
                call.Evidence.RunIndex == 0
                && call.Provenance.Count == 1
                && call.Provenance[0].StartLine > 0);
    }

    [Fact]
    public void Build_does_not_count_repeated_calls_to_methods_in_one_component_as_multiple_targets()
    {
        var context = CreateContext(
            CreateRun(
                CreateSymbol("source", "Execute", "Orders.Application", "Application.cs"),
                CreateSymbol("domain-one", "Validate", "Orders.Domain", "Domain.cs"),
                CreateSymbol("domain-two", "Normalize", "Orders.Domain", "Domain.cs")),
            CreateCall("source", "domain-one", 41),
            CreateCall("source", "domain-two", 42));

        var projection = MediatorApplicabilityCandidateProjectionBuilder.Build(context);

        projection.IsComplete.Should().BeTrue();
        projection.CandidateCount.Should().Be(0);
        projection.Candidates.Should().BeEmpty();
    }

    [Fact]
    public void Build_does_not_treat_non_call_relationships_as_collaboration_calls()
    {
        var context = CreateContext(
            CreateRun(
                CreateSymbol("source", "Execute", "Orders.Application", "Application.cs"),
                CreateSymbol("domain", "Validate", "Orders.Domain", "Domain.cs"),
                CreateSymbol("repository", "Save", "Orders.Infrastructure", "Repository.cs")),
            CreateCall("source", "domain", 41),
            new SemanticRelationship
            {
                Id = "reference-to-repository",
                SourceSymbolId = "source",
                TargetSymbolId = "repository",
                Kind = SemanticRelationshipKind.References,
                ResolutionStatus = SemanticResolutionStatus.Resolved
            });

        var projection = MediatorApplicabilityCandidateProjectionBuilder.Build(context);

        projection.IsComplete.Should().BeTrue();
        projection.CandidateCount.Should().Be(0);
    }

    [Fact]
    public void Build_marks_projection_incomplete_when_production_call_target_is_unresolved()
    {
        var context = CreateContext(
            CreateRun(
                CreateSymbol("source", "Execute", "Orders.Application", "Application.cs"),
                CreateSymbol("domain", "Validate", "Orders.Domain", "Domain.cs")),
            CreateCall("source", "domain", 41),
            new SemanticRelationship
            {
                Id = "unresolved-call",
                SourceSymbolId = "source",
                TargetSymbolId = "missing-target",
                Kind = SemanticRelationshipKind.Calls,
                ResolutionStatus = SemanticResolutionStatus.Unresolved,
                Provenance = [CreateProvenance(42)]
            });

        var projection = MediatorApplicabilityCandidateProjectionBuilder.Build(context);

        projection.IsComplete.Should().BeFalse();
        projection.CandidateCount.Should().BeNull();
        projection.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Kind == MediatorApplicabilityProjectionDiagnosticKind.UnresolvedTargetEndpoint
            && diagnostic.RelationshipIndex == 1);
    }

    [Fact]
    public void Build_marks_projection_incomplete_when_a_production_call_target_has_unclassified_ownership()
    {
        var context = CreateContext(
            CreateRun(
                CreateSymbol("source", "Execute", "Orders.Application", "Application.cs"),
                CreateSymbol("domain", "Validate", "Orders.Domain", "Domain.cs"),
                CreateSymbol("repository", "Save", "Orders.Infrastructure", "Repository.cs")),
            CreateCall("source", "domain", 41),
            CreateCall("source", "repository", 42));

        context.ArchitecturalComponentMemberships[1] = new ArchitecturalComponentMembership
        {
            CodeComponentId = "domain-code",
            ClassificationSource = ArchitectureClassificationSource.Unclassified,
            Explanation = "No reliable architecture mapping."
        };

        var projection = MediatorApplicabilityCandidateProjectionBuilder.Build(context);

        projection.IsComplete.Should().BeFalse();
        projection.CandidateCount.Should().BeNull();
        projection.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Kind == MediatorApplicabilityProjectionDiagnosticKind.UnresolvedTargetOwnership
            && diagnostic.RelationshipIndex == 0);
    }

    [Fact]
    public void Build_does_not_combine_calls_from_separate_semantic_runs_to_manufacture_candidate()
    {
        var firstRun = CreateRun(
            CreateSymbol("source", "Execute", "Orders.Application", "Application.cs"),
            CreateSymbol("domain", "Validate", "Orders.Domain", "Domain.cs"));
        var secondRun = CreateRun(
            CreateSymbol("source", "Execute", "Orders.Application", "Application.cs"),
            CreateSymbol("repository", "Save", "Orders.Infrastructure", "Repository.cs"));

        var context = CreateContext(
            firstRun,
            CreateCall("source", "domain", 41));
        context.SemanticAnalysisRuns.Add(secondRun);
        secondRun.Relationships.Add(CreateCall("source", "repository", 42));

        var projection = MediatorApplicabilityCandidateProjectionBuilder.Build(context);

        projection.IsComplete.Should().BeFalse();
        projection.CandidateCount.Should().BeNull();
        projection.Candidates.Should().BeEmpty();
        projection.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Kind == MediatorApplicabilityProjectionDiagnosticKind.MultipleProductionSemanticRuns);
    }

    [Fact]
    public void Build_retains_run_local_candidates_but_withholds_count_for_cross_run_candidate_overlap()
    {
        var firstRun = CreateRun(
            CreateSymbol("source", "Execute", "Orders.Application", "Application.cs"),
            CreateSymbol("domain", "Validate", "Orders.Domain", "Domain.cs"),
            CreateSymbol("repository", "Save", "Orders.Infrastructure", "Repository.cs"));
        var secondRun = CreateRun(
            CreateSymbol("source", "Execute", "Orders.Application", "Application.cs"),
            CreateSymbol("domain", "Validate", "Orders.Domain", "Domain.cs"),
            CreateSymbol("repository", "Save", "Orders.Infrastructure", "Repository.cs"));

        var context = CreateContext(
            firstRun,
            CreateCall("source", "domain", 41),
            CreateCall("source", "repository", 42));
        context.SemanticAnalysisRuns.Add(secondRun);
        secondRun.Relationships.Add(CreateCall("source", "domain", 41));
        secondRun.Relationships.Add(CreateCall("source", "repository", 42));

        var projection = MediatorApplicabilityCandidateProjectionBuilder.Build(context);

        projection.IsComplete.Should().BeFalse();
        projection.Candidates.Should().HaveCount(2);
        projection.CandidateCount.Should().BeNull();
        projection.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Kind == MediatorApplicabilityProjectionDiagnosticKind.CrossRunCandidateOverlap);
    }

    [Fact]
    public void Build_does_not_emit_candidate_when_all_participants_have_same_architectural_role()
    {
        var context = CreateContext(
            CreateRun(
                CreateSymbol("source", "Execute", "Orders.Application", "Application.cs"),
                CreateSymbol("domain", "Validate", "Orders.Domain", "Domain.cs"),
                CreateSymbol("repository", "Save", "Orders.Infrastructure", "Repository.cs")),
            CreateCall("source", "domain", 41),
            CreateCall("source", "repository", 42));

        context.ArchitecturalComponents[1] = new ArchitecturalComponentContext
        {
            Id = "domain",
            Name = "Domain",
            Role = "Application"
        };
        context.ArchitecturalComponents[2] = new ArchitecturalComponentContext
        {
            Id = "infrastructure",
            Name = "Infrastructure",
            Role = "Application"
        };

        var projection = MediatorApplicabilityCandidateProjectionBuilder.Build(context);

        projection.IsComplete.Should().BeTrue();
        projection.CandidateCount.Should().Be(0);
    }

    [Fact]
    public void Build_marks_projection_incomplete_when_a_declared_production_language_has_no_semantic_run()
    {
        var context = CreateContext(
            CreateRun(
                CreateSymbol("source", "Execute", "Orders.Application", "Application.cs"),
                CreateSymbol("domain", "Validate", "Orders.Domain", "Domain.cs")));

        context.Modules[0].SourceRoots.Add(new ProjectSourceRoot
        {
            Directory = Path.Combine(context.RootPath, "src", "main", "kotlin"),
            Ownership = ProjectSourceRootOwnership.Production,
            Languages = ["Kotlin"]
        });

        var projection = MediatorApplicabilityCandidateProjectionBuilder.Build(context);

        projection.IsComplete.Should().BeFalse();
        projection.CandidateCount.Should().BeNull();
        projection.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Kind == MediatorApplicabilityProjectionDiagnosticKind.MissingProductionSemanticRun
            && diagnostic.Language == "Kotlin");
    }

    [Fact]
    public void Build_marks_projection_incomplete_when_call_site_has_no_file_and_line_provenance()
    {
        var relationship = CreateCall("source", "domain", 41, includeProvenance: false);

        var context = CreateContext(
            CreateRun(
                CreateSymbol("source", "Execute", "Orders.Application", "Application.cs"),
                CreateSymbol("domain", "Validate", "Orders.Domain", "Domain.cs"),
                CreateSymbol("repository", "Save", "Orders.Infrastructure", "Repository.cs")),
            relationship,
            CreateCall("source", "repository", 42));

        var projection = MediatorApplicabilityCandidateProjectionBuilder.Build(context);

        projection.IsComplete.Should().BeFalse();
        projection.CandidateCount.Should().BeNull();
        projection.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Kind == MediatorApplicabilityProjectionDiagnosticKind.MissingCallSiteProvenance
            && diagnostic.RelationshipIndex == 0);
    }

    [Fact]
    public void Build_reports_scope_and_call_edge_coverage_independently()
    {
        var context = CreateContext(
            CreateRun(
                CreateSymbol("source", "Execute", "Orders.Application", "Application.cs"),
                CreateSymbol("domain", "Validate", "Orders.Domain", "Domain.cs"),
                CreateSymbol("repository", "Save", "Orders.Infrastructure", "Repository.cs")),
            CreateCall("source", "domain", 41),
            CreateCall("source", "repository", 42));

        var projection = MediatorApplicabilityCandidateProjectionBuilder.Build(context);

        projection.Coverage.DeclaredProductionScopeCount.Should().Be(1);
        projection.Coverage.CompletedProductionScopeCount.Should().Be(1);
        projection.Coverage.ObservedProductionCallEdgeCount.Should().Be(2);
        projection.Coverage.ResolvedProductionCallEdgeCount.Should().Be(2);
        projection.Coverage.SemanticScopeCoverageRatio.Should().Be(1);
        projection.Coverage.ProductionCallEdgeCoverageRatio.Should().Be(1);
    }

    private static ProjectArchitectureContext CreateContext(
        SemanticAnalysisRun run,
        params SemanticRelationship[] relationships)
    {
        run.Relationships.AddRange(relationships);
        var root = Path.Combine(Path.GetTempPath(), "aegis-medi001-candidates");
        var sourceRoot = Path.Combine(root, "src", "main", "java");

        var codeComponents = new[]
        {
            CreateCodeComponent("application-code", "Orders.Application", root),
            CreateCodeComponent("domain-code", "Orders.Domain", root),
            CreateCodeComponent("infrastructure-code", "Orders.Infrastructure", root)
        };

        var logicalComponents = new[]
        {
            new ArchitecturalComponentContext { Id = "application", Name = "Application", Role = "Application" },
            new ArchitecturalComponentContext { Id = "domain", Name = "Domain", Role = "Domain" },
            new ArchitecturalComponentContext { Id = "infrastructure", Name = "Infrastructure", Role = "Infrastructure" }
        };

        var memberships = new[]
        {
            CreateMembership("application-code", "application"),
            CreateMembership("domain-code", "domain"),
            CreateMembership("infrastructure-code", "infrastructure")
        };

        return new ProjectArchitectureContext
        {
            ProjectName = "Orders",
            RootPath = root,
            Modules =
            [
                new ProjectModuleContext
                {
                    Name = "orders",
                    Path = root,
                    Languages = ["Java"],
                    SourceRoots =
                    [
                        new ProjectSourceRoot
                        {
                            Directory = sourceRoot,
                            Ownership = ProjectSourceRootOwnership.Production,
                            Languages = ["Java"]
                        }
                    ]
                }
            ],
            ArchitectureComponents = codeComponents.ToList(),
            ArchitecturalComponents = logicalComponents.ToList(),
            ArchitecturalComponentMemberships = memberships.ToList(),
            SemanticAnalysisRuns = [run]
        };
    }

    private static ArchitectureComponentContext CreateCodeComponent(
        string id,
        string qualifiedName,
        string modulePath) =>
        new()
        {
            Id = id,
            Name = qualifiedName.Split('.').Last(),
            QualifiedName = qualifiedName,
            Language = "Java",
            ComponentKind = "Package",
            BuildModuleName = "orders",
            BuildModulePath = modulePath
        };

    private static ArchitecturalComponentMembership CreateMembership(
        string codeComponentId,
        string architecturalComponentId) =>
        new()
        {
            CodeComponentId = codeComponentId,
            ArchitecturalComponentId = architecturalComponentId,
            ClassificationSource = ArchitectureClassificationSource.ExplicitMapping,
            Confidence = 1,
            Explanation = "Explicit architecture mapping.",
            ClassificationRuleId = $"map-{codeComponentId}"
        };

    private static SemanticSymbol CreateSymbol(
        string id,
        string name,
        string containerName,
        string fileName) =>
        new()
        {
            Id = id,
            Name = name,
            QualifiedName = $"{containerName}.{name}",
            Kind = SemanticSymbolKind.Method,
            ContainerName = containerName,
            ContainerKind = "Package",
            Language = "Java",
            FilePath = Path.Combine(
                Path.GetTempPath(),
                "aegis-medi001-candidates",
                "src",
                "main",
                "java",
                fileName),
            Origin = SemanticSymbolOrigin.Source,
            EvidenceResolutionStatus = SemanticEvidenceResolutionStatus.Resolved
        };

    private static SemanticAnalysisRun CreateRun(params SemanticSymbol[] symbols) =>
        new()
        {
            RunId = "orders-java",
            Language = "Java",
            EngineId = "test-provider",
            ProjectPath = Path.Combine(Path.GetTempPath(), "aegis-medi001-candidates"),
            Status = SemanticAnalysisStatus.Completed,
            AnalyzedFileCount = symbols.Select(symbol => symbol.FilePath).Distinct().Count(),
            Symbols = symbols.ToList()
        };

    private static SemanticRelationship CreateCall(
        string sourceSymbolId,
        string targetSymbolId,
        int line,
        bool includeProvenance = true) =>
        new()
        {
            Id = $"call-{sourceSymbolId}-{targetSymbolId}-{line}",
            SourceSymbolId = sourceSymbolId,
            TargetSymbolId = targetSymbolId,
            Kind = SemanticRelationshipKind.Calls,
            ResolutionStatus = SemanticResolutionStatus.Resolved,
            Provenance = includeProvenance ? [CreateProvenance(line)] : []
        };

    private static SemanticEvidenceProvenance CreateProvenance(int line) =>
        new()
        {
            AnalyzerId = "test-provider",
            FilePath = Path.Combine(
                Path.GetTempPath(),
                "aegis-medi001-candidates",
                "src",
                "main",
                "java",
                "Application.java"),
            StartLine = line,
            StartColumn = 9,
            Confidence = 1
        };
}
