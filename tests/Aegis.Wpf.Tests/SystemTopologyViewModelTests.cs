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
    }

    [Fact]
    public void SelectNode_ChangesOnlyTopologySelectionState()
    {
        var landscape = new SystemLandscapeViewModel();
        var first = new SystemLandscapeTopologyNodeViewModel
        {
            Id = "system",
            Name = "System",
            Category = "Logical component",
            IsRegion = true
        };
        var second = new SystemLandscapeTopologyNodeViewModel
        {
            Id = "database",
            Name = "Orders database",
            Category = "External resource"
        };
        landscape.TopologyNodes.Add(first);
        landscape.TopologyNodes.Add(second);

        var viewModel = new SystemTopologyViewModel(landscape);

        viewModel.SelectNodeCommand.Execute(first);

        viewModel.SelectedNode.Should().BeSameAs(first);
        first.IsSelected.Should().BeTrue();
        first.IsRelated.Should().BeFalse();
        first.IsDimmed.Should().BeFalse();
        second.IsSelected.Should().BeFalse();
        second.IsRelated.Should().BeFalse();
        second.IsDimmed.Should().BeFalse();

        viewModel.SelectNodeCommand.Execute(first);

        viewModel.SelectedNode.Should().BeNull();
        first.IsSelected.Should().BeFalse();
    }

    [Fact]
    public void SelectionDoesNotCreateOrRequireRelationshipEdges()
    {
        var landscape = new SystemLandscapeViewModel();
        landscape.TopologyNodes.Add(new SystemLandscapeTopologyNodeViewModel
        {
            Id = "component",
            Name = "Component",
            Category = "Logical component",
            IsRegion = true
        });

        var viewModel = new SystemTopologyViewModel(landscape);
        viewModel.SelectNodeCommand.Execute(landscape.TopologyNodes.Single());

        landscape.TopologyEdges.Should().BeEmpty();
        viewModel.SelectedNode.Should().NotBeNull();
    }
}
