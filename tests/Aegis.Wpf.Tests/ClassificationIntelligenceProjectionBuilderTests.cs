using Aegis.Shared.Architecture.Models;
using Aegis.Wpf.ViewModels.Architecture;
using FluentAssertions;
using Xunit;

namespace Aegis.Wpf.Tests;

public sealed class ClassificationIntelligenceProjectionBuilderTests
{
    [Fact]
    public void BuildBusiness_PreservesDomainBusinessAndApplicationAsDistinctGroups()
    {
        var context = CreateContext(
            new ArchitecturalComponentContext { Id = "app", Name = "Application", Role = "Application" },
            new ArchitecturalComponentContext { Id = "biz", Name = "Business", Role = "Business" },
            new ArchitecturalComponentContext { Id = "dom", Name = "Domain", Role = "Domain" },
            new ArchitecturalComponentContext { Id = "svc", Name = "Services", Role = "Services" });

        var projection = new ClassificationIntelligenceProjectionBuilder().BuildBusiness(context);

        projection.Groups.Select(group => group.Name)
            .Should().Equal("Domain", "Business", "Application");
        projection.Groups.SelectMany(group => group.Components).Select(component => component.Id)
            .Should().Equal("dom", "biz", "app");
    }

    [Fact]
    public void BuildServices_ContainsOnlyServicesAndInfrastructureRoles()
    {
        var context = CreateContext(
            new ArchitecturalComponentContext { Id = "infra", Name = "Infrastructure", Role = "Infrastructure" },
            new ArchitecturalComponentContext { Id = "svc", Name = "Services", Role = "Services" },
            new ArchitecturalComponentContext { Id = "app", Name = "Application", Role = "Application" });

        var projection = new ClassificationIntelligenceProjectionBuilder().BuildServices(context);

        projection.Groups.Select(group => group.Name).Should().Equal("Services", "Infrastructure");
        projection.Groups.SelectMany(group => group.Components).Select(component => component.Id)
            .Should().Equal("svc", "infra");
    }

    [Fact]
    public void BuildBusiness_UsesStableOrderingForComponents()
    {
        var context = CreateContext(
            new ArchitecturalComponentContext { Id = "z", Name = "Zulu", Role = "Domain" },
            new ArchitecturalComponentContext { Id = "b", Name = "Beta", Role = "Domain" },
            new ArchitecturalComponentContext { Id = "a", Name = "Alpha", Role = "Domain" });

        var builder = new ClassificationIntelligenceProjectionBuilder();

        var first = builder.BuildBusiness(context);
        var second = builder.BuildBusiness(context);

        first.Should().BeEquivalentTo(second);
        first.Groups[0].Components.Select(component => component.Id)
            .Should().Equal("a", "b", "z");
    }

    [Fact]
    public void BuildBusiness_DoesNotPromoteUnknownRolesIntoBusinessGroups()
    {
        var context = CreateContext(
            new ArchitecturalComponentContext { Id = "other", Name = "Other", Role = "Presentation" });

        var projection = new ClassificationIntelligenceProjectionBuilder().BuildBusiness(context);

        projection.Groups.Should().OnlyContain(group => group.Components.Count == 0);
    }

    [Fact]
    public void BuildBusiness_NullContextProducesEmptyUnloadedProjection()
    {
        var projection = new ClassificationIntelligenceProjectionBuilder().BuildBusiness(null);

        projection.ProjectName.Should().Be("No assessment loaded");
        projection.HasEvidenceRegistry.Should().BeFalse();
        projection.Groups.Should().BeEmpty();
    }

    private static ProjectArchitectureContext CreateContext(params ArchitecturalComponentContext[] components) =>
        new()
        {
            ProjectName = "Projection test",
            ArchitecturalComponents = [.. components]
        };
}
