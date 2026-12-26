using Aegis.Architecture.Analysis.Classification;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class ArchitecturalRoleTaxonomyTests
{
    [Theory]
    [InlineData("Kotlin", "sample.business.handlers", "Business")]
    [InlineData("TypeScript", "src.business.workflows", "Business")]
    [InlineData("Python", "sample.business.usecases", "Business")]
    [InlineData("Kotlin", "sample.services.processors", "Services")]
    [InlineData("TypeScript", "src.services.jobs", "Services")]
    [InlineData("Python", "sample.services.workers", "Services")]
    [InlineData("Kotlin", "sample.application", "Application")]
    [InlineData("TypeScript", "src.application", "Application")]
    [InlineData("Python", "sample.application", "Application")]
    public void Equivalent_language_vocabulary_maps_to_canonical_role(
        string language,
        string qualifiedName,
        string expectedRole)
    {
        var context = CreateContext(language, qualifiedName);

        ArchitecturalComponentClassifier.Classify(context);

        var membership = Assert.Single(context.ArchitecturalComponentMemberships);
        Assert.NotNull(membership.ArchitecturalComponentId);
        Assert.Equal(expectedRole, Assert.Single(context.ArchitecturalComponents).Role);
        Assert.Equal(ArchitectureClassificationSource.Convention, membership.ClassificationSource);
        Assert.StartsWith($"taxonomy:{language.ToLowerInvariant()}:", membership.ClassificationRuleId);
    }

    [Theory]
    [InlineData("Kotlin")]
    [InlineData("TypeScript")]
    [InlineData("Python")]
    public void Conflicting_canonical_roles_remain_unclassified(string language)
    {
        var context = CreateContext(language, "sample.domain.infrastructure");

        ArchitecturalComponentClassifier.Classify(context);

        var membership = Assert.Single(context.ArchitecturalComponentMemberships);
        Assert.Null(membership.ArchitecturalComponentId);
        Assert.Empty(context.ArchitecturalComponents);
        Assert.Contains(context.ArchitectureClassificationDiagnostics,
            diagnostic => diagnostic.Code == "ArchitectureClassificationProjectOwnershipUnavailable");
    }

    [Fact]
    public void Csharp_conflicting_taxonomy_signals_remain_unclassified_with_high_confidence_matching_layer()
    {
        var component = Component("component", "C#", "sample.domain.infrastructure");
        var context = CreateContext("C#", "sample.domain.infrastructure");
        context.ArchitectureComponents = [component];
        context.Modules =
        [
            new ProjectModuleContext
            {
                Name = "Kernel",
                Path = "/workspace",
                Layers = [new ProjectLayerContext { Name = "Domain", Confidence = 0.85 }]
            }
        ];

        ArchitecturalComponentClassifier.Classify(context);

        var membership = Assert.Single(context.ArchitecturalComponentMemberships);
        Assert.Null(membership.ArchitecturalComponentId);
        Assert.Empty(context.ArchitecturalComponents);
        Assert.Contains(context.ArchitectureClassificationDiagnostics,
            diagnostic => diagnostic.Code == "ArchitectureClassificationProjectOwnershipUnavailable");
    }

    [Fact]
    public void Csharp_conflicting_taxonomy_signals_remain_unclassified_with_weak_layer_evidence()
    {
        var context = CreateContext("C#", "sample.domain.infrastructure");
        context.Modules =
        [
            new ProjectModuleContext
            {
                Name = "Kernel",
                Path = "/workspace",
                Layers = [new ProjectLayerContext { Name = "Domain", Confidence = 0.25 }]
            }
        ];

        ArchitecturalComponentClassifier.Classify(context);

        var membership = Assert.Single(context.ArchitecturalComponentMemberships);
        Assert.Null(membership.ArchitecturalComponentId);
        Assert.Empty(context.ArchitecturalComponents);
        Assert.Contains(context.ArchitectureClassificationDiagnostics,
            diagnostic => diagnostic.Code == "ArchitectureClassificationProjectOwnershipUnavailable");
    }

    [Fact]
    public void Csharp_conflicting_taxonomy_signals_are_not_resolved_by_project_name_layer_evidence()
    {
        var context = CreateContext("C#", "sample.domain.infrastructure");
        context.Modules =
        [
            new ProjectModuleContext
            {
                Name = "Kernel",
                Path = "/workspace",
                Layers = [new ProjectLayerContext { Name = "Domain", Confidence = 0.90 }]
            }
        ];

        ArchitecturalComponentClassifier.Classify(context);

        var membership = Assert.Single(context.ArchitecturalComponentMemberships);
        Assert.Null(membership.ArchitecturalComponentId);
        Assert.Empty(context.ArchitecturalComponents);
        Assert.Contains(context.ArchitectureClassificationDiagnostics,
            diagnostic => diagnostic.Code == "ArchitectureClassificationProjectOwnershipUnavailable");
    }

    [Fact]
    public void Csharp_unique_taxonomy_role_remains_classified_when_layer_hints_conflict()
    {
        var context = CreateContext("C#", "sample.domain");
        context.ArchitectureClassificationDiagnostics =
        [
            new ArchitectureClassificationDiagnostic
            {
                Code = "ModuleLayerHintsAmbiguous",
                ModulePath = "/workspace",
                AffectsCoverage = true
            }
        ];

        ArchitecturalComponentClassifier.Classify(context);

        var membership = Assert.Single(context.ArchitecturalComponentMemberships);
        Assert.Null(membership.ArchitecturalComponentId);
        Assert.Empty(context.ArchitecturalComponents);
        Assert.Contains(context.ArchitectureClassificationDiagnostics,
            diagnostic => diagnostic.Code == "ArchitectureClassificationProjectOwnershipUnavailable");
    }

    [Fact]
    public void Csharp_unique_folder_layer_does_not_resolve_taxonomy_conflict()
    {
        var context = CreateContext("C#", "sample.domain.infrastructure");
        context.Modules =
        [
            new ProjectModuleContext
            {
                Name = "Kernel",
                Path = "/workspace",
                Layers = [new ProjectLayerContext { Name = "Infrastructure", Confidence = 0.85 }]
            }
        ];

        ArchitecturalComponentClassifier.Classify(context);

        var membership = Assert.Single(context.ArchitecturalComponentMemberships);
        Assert.Null(membership.ArchitecturalComponentId);
        Assert.Empty(context.ArchitecturalComponents);
        Assert.Contains(context.ArchitectureClassificationDiagnostics,
            diagnostic => diagnostic.Code == "ArchitectureClassificationProjectOwnershipUnavailable");
    }

    [Fact]
    public void Non_csharp_conflicting_taxonomy_signals_remain_unclassified_even_with_matching_layer()
    {
        var context = CreateContext("Python", "sample.domain.infrastructure");
        context.Modules =
        [
            new ProjectModuleContext
            {
                Name = "Kernel",
                Path = "/workspace",
                Layers = [new ProjectLayerContext { Name = "Domain", Confidence = 0.95 }]
            }
        ];

        ArchitecturalComponentClassifier.Classify(context);

        var membership = Assert.Single(context.ArchitecturalComponentMemberships);
        Assert.Null(membership.ArchitecturalComponentId);
        Assert.Empty(context.ArchitecturalComponents);
    }

    [Fact]
    public void Business_services_and_application_remain_distinct_roles()
    {
        var context = new ProjectArchitectureContext
        {
            ProjectName = "taxonomy",
            RootPath = "/workspace",
            ArchitectureComponents =
            [
                Component("business", "C#", "sample.business.usecases"),
                Component("services", "Kotlin", "sample.services.workers"),
                Component("application", "TypeScript", "sample.application")
            ]
        };

        ArchitecturalComponentClassifier.Classify(context);

        Assert.Equal(
            new[] { "Application", "Services" },
            context.ArchitecturalComponents.Select(component => component.Role)
                .OrderBy(role => role, StringComparer.Ordinal)
                .ToArray());
        Assert.Equal(2, context.ArchitecturalComponents.Select(component => component.Id)
            .Distinct(StringComparer.Ordinal).Count());

        var csharpMembership = Assert.Single(context.ArchitecturalComponentMemberships,
            membership => membership.CodeComponentId == "business");
        Assert.Null(csharpMembership.ArchitecturalComponentId);
        Assert.Contains(context.ArchitectureClassificationDiagnostics,
            diagnostic => diagnostic.Code == "ArchitectureClassificationProjectOwnershipUnavailable"
                && diagnostic.CodeComponentId == "business");
    }

    [Fact]
    public void Explicit_mapping_remains_authoritative_over_taxonomy()
    {
        var context = CreateContext("Python", "sample.business.usecases");
        var configuration = new ArchitectureMapConfiguration
        {
            Mappings =
            [
                new ArchitectureComponentMapping
                {
                    Id = "explicit-business",
                    ComponentId = "strategic-capability",
                    ComponentName = "Strategic Capability",
                    ComponentRole = "Capability",
                    MatchKind = ArchitectureMappingMatchKind.Exact,
                    Value = "sample.business.usecases"
                }
            ]
        };

        ArchitecturalComponentClassifier.Classify(context, configuration);

        var membership = Assert.Single(context.ArchitecturalComponentMemberships);
        Assert.Equal("strategic-capability", membership.ArchitecturalComponentId);
        Assert.Equal(ArchitectureClassificationSource.ExplicitMapping, membership.ClassificationSource);
        Assert.Equal("Capability", Assert.Single(context.ArchitecturalComponents).Role);
    }

    private static ProjectArchitectureContext CreateContext(string language, string qualifiedName) =>
        new()
        {
            ProjectName = "taxonomy",
            RootPath = "/workspace",
            ArchitectureComponents = [Component("component", language, qualifiedName)]
        };

    private static ArchitectureComponentContext Component(
        string id,
        string language,
        string qualifiedName) =>
        new()
        {
            Id = id,
            Name = qualifiedName.Split('.').Last(),
            QualifiedName = qualifiedName,
            Language = language,
            ComponentKind = "Package",
            BuildModuleName = "sample",
            BuildModulePath = "/workspace",
            ProductionSymbolCount = 1
        };
}
