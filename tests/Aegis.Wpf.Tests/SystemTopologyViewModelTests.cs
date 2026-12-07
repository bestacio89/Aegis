using Aegis.Wpf.ViewModels.Architecture;
using FluentAssertions;
using Xunit;

namespace Aegis.Wpf.Tests;

public sealed class SystemTopologyViewModelTests
{
    [Fact]
    public void Constructor_UsesTheSharedSystemProjection()
    {
        var landscape = new SystemLandscapeViewModel();

        var viewModel = new SystemTopologyViewModel(landscape);

        viewModel.Landscape.Should().BeSameAs(landscape);
        viewModel.Breadcrumbs.Should().ContainSingle()
            .Which.Id.Should().Be("aegis:assessment-root");
    }

    [Fact]
    public void NavigateInto_ChangesVisibleLevelWithoutChangingCanonicalIdentity()
    {
        var codeContainer = new SystemLandscapeCodeContainerViewModel(
            "code:orders",
            "Orders.Application",
            "C#",
            "Project",
            "ExplicitMapping",
            0.96,
            "Explicitly mapped.");

        var region = new SystemLandscapeRegionViewModel(
            "region:orders",
            "Orders",
            "Business",
            "Order management",
            [],
            [codeContainer],
            false);

        var landscape = new SystemLandscapeViewModel();
        landscape.RootRegions.Add(region);

        var viewModel = new SystemTopologyViewModel(landscape);
        var regionNode = viewModel.VisibleNodes.Single();

        viewModel.NavigateIntoCommand.Execute(regionNode);

        viewModel.CurrentNode.Id.Should().Be("region:orders");
        viewModel.Breadcrumbs.Should().HaveCount(2);
        viewModel.VisibleNodes.Should().ContainSingle()
            .Which.Id.Should().Be("code:orders");
    }

    [Fact]
    public void BreadcrumbNavigation_ReturnsToRequestedAncestor()
    {
        var child = new SystemLandscapeRegionViewModel(
            "region:child",
            "Child",
            "Business",
            string.Empty,
            [],
            [],
            false);
        var root = new SystemLandscapeRegionViewModel(
            "region:root",
            "Root",
            "Business",
            string.Empty,
            [child],
            [],
            false);

        var landscape = new SystemLandscapeViewModel();
        landscape.RootRegions.Add(root);

        var viewModel = new SystemTopologyViewModel(landscape);
        var rootNode = viewModel.VisibleNodes.Single();
        viewModel.NavigateIntoCommand.Execute(rootNode);
        var childNode = viewModel.VisibleNodes.Single();
        viewModel.NavigateIntoCommand.Execute(childNode);

        viewModel.NavigateToBreadcrumbCommand.Execute(rootNode);

        viewModel.CurrentNode.Id.Should().Be("region:root");
        viewModel.Breadcrumbs.Should().HaveCount(2);
        viewModel.VisibleNodes.Should().ContainSingle()
            .Which.Id.Should().Be("region:child");
    }

    [Fact]
    public void Selection_DoesNotCreateDependencyRelationships()
    {
        var landscape = new SystemLandscapeViewModel();
        var region = new SystemLandscapeRegionViewModel(
            "region:system",
            "System",
            "Business",
            string.Empty,
            [],
            [],
            false);
        landscape.RootRegions.Add(region);

        var viewModel = new SystemTopologyViewModel(landscape);
        var node = viewModel.VisibleNodes.Single();

        viewModel.SelectNodeCommand.Execute(node);

        viewModel.SelectedNode.Should().BeSameAs(node);
        landscape.TopologyEdges.Should().BeEmpty();
        landscape.Relationships.Should().BeEmpty();
    }
}
