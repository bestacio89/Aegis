using Aegis.Architecture.Evaluators.DesignPatterns.Mediator;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using FluentAssertions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class MediatorApplicabilityOwnershipProjectionBuilderTests
{
    [Fact]
    public void Build_resolves_declaration_through_code_container_and_explicit_membership()
    {
        var context = CreateContext(ProjectSourceRootOwnership.Production);

        var projection = MediatorApplicabilityOwnershipProjectionBuilder.Build(context);

        var ownership = projection.Symbols.Should().ContainSingle().Which;
        ownership.Status.Should().Be(MediatorApplicabilityOwnershipStatus.Resolved);
        ownership.IsResolvedProduction.Should().BeTrue();
        ownership.CodeComponentId.Should().Be("orders-application-code");
        ownership.ArchitecturalComponentId.Should().Be("application");
        ownership.ArchitecturalRole.Should().Be("Application");
        ownership.ClassificationSource.Should().Be(ArchitectureClassificationSource.ExplicitMapping);
        ownership.ClassificationRuleId.Should().Be("orders-application-map");
        ownership.Occurrence.RunIndex.Should().Be(0);
        ownership.Occurrence.SymbolIndex.Should().Be(0);
    }

    [Fact]
    public void Build_does_not_resolve_unclassified_membership()
    {
        var context = CreateContext(ProjectSourceRootOwnership.Production);
        context.ArchitecturalComponentMemberships[0] = new ArchitecturalComponentMembership
        {
            CodeComponentId = "orders-application-code",
            ClassificationSource = ArchitectureClassificationSource.Unclassified,
            Explanation = "No reliable mapping."
        };

        var projection = MediatorApplicabilityOwnershipProjectionBuilder.Build(context);

        var ownership = projection.Symbols.Should().ContainSingle().Which;
        ownership.Status.Should().Be(MediatorApplicabilityOwnershipStatus.UnclassifiedMembership);
        ownership.IsResolvedProduction.Should().BeFalse();
    }

    [Fact]
    public void Build_preserves_ambiguous_code_container_identity()
    {
        var context = CreateContext(ProjectSourceRootOwnership.Production);
        context.ArchitectureComponents.Add(new ArchitectureComponentContext
        {
            Id = "orders-application-code-duplicate",
            Name = "Application duplicate",
            QualifiedName = "Orders.Application",
            Language = "Java",
            ComponentKind = "Package",
            BuildModuleName = "orders",
            BuildModulePath = context.RootPath
        });

        var projection = MediatorApplicabilityOwnershipProjectionBuilder.Build(context);

        projection.Symbols.Should().ContainSingle()
            .Which.Status.Should().Be(MediatorApplicabilityOwnershipStatus.AmbiguousCodeContainer);
    }

    [Fact]
    public void Build_does_not_treat_unknown_source_root_ownership_as_production()
    {
        var context = CreateContext(ProjectSourceRootOwnership.Unknown);

        var projection = MediatorApplicabilityOwnershipProjectionBuilder.Build(context);

        var ownership = projection.Symbols.Should().ContainSingle().Which;
        ownership.Status.Should().Be(MediatorApplicabilityOwnershipStatus.UnknownSourceOwnership);
        ownership.IsResolvedProduction.Should().BeFalse();
        projection.UnknownOwnershipSymbolCount.Should().Be(1);
    }

    [Fact]
    public void Build_keeps_test_owned_declarations_out_of_production_ownership()
    {
        var context = CreateContext(ProjectSourceRootOwnership.Test);

        var projection = MediatorApplicabilityOwnershipProjectionBuilder.Build(context);

        var ownership = projection.Symbols.Should().ContainSingle().Which;
        ownership.Status.Should().Be(MediatorApplicabilityOwnershipStatus.TestOwned);
        ownership.IsResolvedProduction.Should().BeFalse();
    }

    [Fact]
    public void Build_treats_test_project_kind_as_test_ownership_even_without_boolean_flags()
    {
        var context = CreateContext(ProjectSourceRootOwnership.Production);
        context.Modules[0].ProjectKind = "Test";

        var projection = MediatorApplicabilityOwnershipProjectionBuilder.Build(context);

        var ownership = projection.Symbols.Should().ContainSingle().Which;
        ownership.Status.Should().Be(MediatorApplicabilityOwnershipStatus.TestOwned);
        ownership.IsResolvedProduction.Should().BeFalse();
    }

    [Fact]
    public void Build_does_not_assign_external_symbols_to_the_consumer_project()
    {
        var context = CreateContext(ProjectSourceRootOwnership.Production);
        context.SemanticAnalysisRuns[0].Symbols[0] = new SemanticSymbol
        {
            Id = "external-service",
            Name = "ExternalService",
            Kind = SemanticSymbolKind.Method,
            ContainerName = "Orders.Application",
            ContainerKind = "Package",
            Language = "Java",
            FilePath = Path.Combine(context.RootPath, "src/main/java/Orders/Application.java"),
            Origin = SemanticSymbolOrigin.External
        };

        var projection = MediatorApplicabilityOwnershipProjectionBuilder.Build(context);

        projection.Symbols.Should().ContainSingle()
            .Which.Status.Should().Be(MediatorApplicabilityOwnershipStatus.NotProjectOwned);
    }

    private static ProjectArchitectureContext CreateContext(ProjectSourceRootOwnership ownership)
    {
        var root = Path.Combine(Path.GetTempPath(), "aegis-medi001-ownership");
        var sourceRoot = Path.Combine(root, "src", "main", "java");
        var filePath = Path.Combine(sourceRoot, "Orders", "Application.java");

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
                            Ownership = ownership,
                            Languages = ["Java"]
                        }
                    ]
                }
            ],
            ArchitectureComponents =
            [
                new ArchitectureComponentContext
                {
                    Id = "orders-application-code",
                    Name = "Application",
                    QualifiedName = "Orders.Application",
                    Language = "Java",
                    ComponentKind = "Package",
                    BuildModuleName = "orders",
                    BuildModulePath = root,
                    SourceOwnerships = [ownership.ToString()],
                    SourceFiles = [filePath]
                }
            ],
            ArchitecturalComponents =
            [
                new ArchitecturalComponentContext
                {
                    Id = "application",
                    Name = "Application",
                    Role = "Application"
                }
            ],
            ArchitecturalComponentMemberships =
            [
                new ArchitecturalComponentMembership
                {
                    CodeComponentId = "orders-application-code",
                    ArchitecturalComponentId = "application",
                    ClassificationSource = ArchitectureClassificationSource.ExplicitMapping,
                    Confidence = 1,
                    Explanation = "Explicit architecture map.",
                    ClassificationRuleId = "orders-application-map"
                }
            ],
            SemanticAnalysisRuns =
            [
                new SemanticAnalysisRun
                {
                    RunId = "orders-java",
                    Language = "Java",
                    EngineId = "test-provider",
                    ProjectPath = root,
                    Status = SemanticAnalysisStatus.Completed,
                    Symbols =
                    [
                        new SemanticSymbol
                        {
                            Id = "application-service",
                            Name = "ApplicationService",
                            Kind = SemanticSymbolKind.Method,
                            ContainerName = "Orders.Application",
                            ContainerKind = "Package",
                            Language = "Java",
                            FilePath = filePath,
                            Origin = SemanticSymbolOrigin.Source
                        }
                    ]
                }
            ]
        };
    }
}
