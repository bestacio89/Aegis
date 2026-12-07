using Aegis.Wpf.ViewModels.Architecture;
using FluentAssertions;
using System.Windows;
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

    [Fact]
    public void ViewportResize_RepositionsVisibleNodesWithoutChangingTheirIdentity()
    {
        var landscape = new SystemLandscapeViewModel();
        for (var index = 0; index < 10; index++)
        {
            landscape.RootRegions.Add(new SystemLandscapeRegionViewModel(
                $"region:{index:D2}",
                $"Region {index:D2}",
                "Business",
                string.Empty,
                [],
                [],
                false));
        }

        var viewModel = new SystemTopologyViewModel(landscape);
        var initial = viewModel.VisibleNodes
            .Select(node => (node.Id, node.Location))
            .ToArray();

        viewModel.UpdateViewportSize(new Size(1800, 1100));

        var resized = viewModel.VisibleNodes
            .Select(node => (node.Id, node.Location))
            .ToArray();

        resized.Select(item => item.Id).Should().Equal(initial.Select(item => item.Id));
        resized.Select((item, index) => item.Location != initial[index].Location)
            .Should().ContainTrue();
    }

    [Fact]
    public void ViewportResize_IgnoresTransientInvalidMeasurements()
    {
        var landscape = new SystemLandscapeViewModel();
        landscape.RootRegions.Add(new SystemLandscapeRegionViewModel(
            "region:system",
            "System",
            "Business",
            string.Empty,
            [],
            [],
            false));

        var viewModel = new SystemTopologyViewModel(landscape);
        var initial = viewModel.VisibleNodes.Single().Location;

        viewModel.UpdateViewportSize(new Size(0, double.NaN));

        viewModel.VisibleNodes.Single().Location.Should().Be(initial);
    }
}
