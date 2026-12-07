using Aegis.Wpf.ViewModels.Architecture;
using FluentAssertions;
using Xunit;

namespace Aegis.Wpf.Tests;

public sealed class ArchitectureExplorerProjectionTests
{
    [Fact]
    public void Build_PreservesDeclaredRegionHierarchyAndCodeContainerIdentity()
    {
        var codeContainer = new SystemLandscapeCodeContainerViewModel(
            "code:orders",
            "Orders.Application",
            "C#",
            "Project",
            "ExplicitMapping",
            0.96,
            "Explicitly mapped application project.");

        var childRegion = new SystemLandscapeRegionViewModel(
            "region:orders",
            "Orders",
            "Business",
            "Order management",
            [],
            [codeContainer],
            false);

        var rootRegion = new SystemLandscapeRegionViewModel(
            "region:commerce",
            "Commerce",
            "Business",
            "Commerce capability",
            [childRegion],
            [],
            false);

        var landscape = new SystemLandscapeViewModel();
        landscape.RootRegions.Add(rootRegion);

        var projection = new ArchitectureExplorerProjectionBuilder().Build(landscape);

        projection.Children.Should().ContainSingle()
            .Which.Id.Should().Be("region:commerce");

        var commerce = projection.Children[0];
        commerce.Children.Should().ContainSingle()
            .Which.Id.Should().Be("region:orders");

        var orders = commerce.Children[0];
        orders.Children.Should().ContainSingle()
            .Which.Id.Should().Be("code:orders");

        orders.Children[0].ContributingElementIds.Should().ContainSingle()
            .Which.Should().Be("code:orders");
        commerce.ContributingElementIds.Should().Contain("region:commerce");
    }

    [Fact]
    public void Build_ExposesUnresolvedResponsibilityAndStructuralCollectionsSeparately()
    {
        var landscape = new SystemLandscapeViewModel();
        landscape.UnresolvedResponsibilityContainers.Add(
            new SystemLandscapeCodeContainerViewModel(
                "code:unknown",
                "Unknown.Project",
                "C#",
                "Project",
                "Unclassified",
                0,
                "No unique owner was resolved."));
        landscape.BuildModules.Add(
            new SystemLandscapeElementViewModel(
                "module:root",
                "Root.Build",
                "MSBuild",
                "Solution build module",
                false));
        landscape.ExternalResources.Add(
            new SystemLandscapeElementViewModel(
                "resource:database",
                "Orders database",
                "Database",
                "External database resource",
                false));

        var projection = new ArchitectureExplorerProjectionBuilder().Build(landscape);

        projection.Children.Select(node => node.Id).Should().Contain(new[]
        {
            "collection:unresolved-responsibility",
            "collection:build-modules",
            "collection:external-resources"
        });

        var unresolved = projection.Children.Single(
            node => node.Id == "collection:unresolved-responsibility");
        unresolved.Children.Should().ContainSingle()
            .Which.Id.Should().Be("code:unknown");
        unresolved.Detail.Should().Contain("no unique");
    }

    [Fact]
    public void Build_DoesNotInventC4ContainerSemanticsForBuildModules()
    {
        var landscape = new SystemLandscapeViewModel();
        landscape.BuildModules.Add(
            new SystemLandscapeElementViewModel(
                "module:api",
                "Api.csproj",
                "MSBuild",
                "Build project",
                false));

        var projection = new ArchitectureExplorerProjectionBuilder().Build(landscape);
        var module = projection.Children.Single().Children.Single();

        module.Category.Should().Be("Build module");
        module.Category.Should().NotBe("C4 Container");
    }

    [Fact]
    public void Layout_IsStableWhenInputEnumerationChanges()
    {
        var layout = new ArchitectureExplorerLayout();
        var nodes = new[]
        {
            CreateNode("b", "Beta"),
            CreateNode("a", "Alpha"),
            CreateNode("c", "Charlie")
        };

        var first = layout.Arrange(nodes);
        var second = layout.Arrange(nodes.Reverse().ToArray());

        first.Select(node => (node.Id, node.Location))
            .Should().Equal(second.Select(node => (node.Id, node.Location)));
    }

    private static ArchitectureExplorerNodeViewModel CreateNode(string id, string name) =>
        new(
            id,
            name,
            "Logical component",
            string.Empty,
            Array.Empty<ArchitectureExplorerNodeViewModel>(),
            Array.AsReadOnly(Array.Empty<string>()));
}
