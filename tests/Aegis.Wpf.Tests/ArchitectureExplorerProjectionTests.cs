using Aegis.Wpf.ViewModels.Architecture;
using FluentAssertions;
using System.Windows;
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
        var nodes = CreateNodes(10);

        var first = layout.Arrange(nodes, new Size(1440, 900));
        var second = layout.Arrange(nodes.Reverse().ToArray(), new Size(1440, 900));

        first.Select(node => (node.Id, node.Location, node.CardWidth))
            .Should().Equal(second.Select(node => (node.Id, node.Location, node.CardWidth)));
    }

    [Fact]
    public void Layout_UsesAvailableWidthToAdaptColumnCountAndCardWidth()
    {
        var layout = new ArchitectureExplorerLayout();
        var nodes = CreateNodes(12);

        var compact = layout.Arrange(nodes, new Size(900, 760));
        var expanded = layout.Arrange(nodes, new Size(1800, 760));

        compact.Select(node => node.Location.X).Distinct().Should().HaveCountLessThan(
            expanded.Select(node => node.Location.X).Distinct().Count());
        expanded[0].CardWidth.Should().NotBe(compact[0].CardWidth);
        compact[0].CardWidth.Should().BeInRange(260, 360);
        expanded[0].CardWidth.Should().BeInRange(260, 360);
    }

    [Fact]
    public void Layout_UsesAvailableHeightToDistributeRowsWithoutChangingIdentity()
    {
        var layout = new ArchitectureExplorerLayout();
        var nodes = CreateNodes(10);

        var compact = layout.Arrange(nodes, new Size(1200, 680));
        var expanded = layout.Arrange(nodes, new Size(1200, 1100));

        var compactRows = compact.Select(node => node.Location.Y).Distinct().Order().ToArray();
        var expandedRows = expanded.Select(node => node.Location.Y).Distinct().Order().ToArray();

        compactRows.Should().HaveCount(3);
        expandedRows.Should().HaveCount(3);
        (expandedRows[1] - expandedRows[0]).Should().BeGreaterThan(
            compactRows[1] - compactRows[0]);
        expanded.Select(node => node.Id).Should().Equal(compact.Select(node => node.Id));
    }

    [Fact]
    public void Layout_UsesDeterministicFallbackForInvalidViewportDimensions()
    {
        var layout = new ArchitectureExplorerLayout();
        var nodes = CreateNodes(8);

        var invalid = layout.Arrange(nodes, new Size(double.NaN, 0));
        var fallback = layout.Arrange(nodes, new Size(1280, 800));

        invalid.Select(node => (node.Id, node.Location, node.CardWidth))
            .Should().Equal(fallback.Select(node => (node.Id, node.Location, node.CardWidth)));
    }

    [Fact]
    public void Build_AssignsExplicitPresentationKindsWithoutChangingElementIdentity()
    {
        var landscape = new SystemLandscapeViewModel();
        landscape.RootRegions.Add(new SystemLandscapeRegionViewModel(
            "region:commerce",
            "Commerce",
            "Business",
            "Commerce capability",
            [],
            [
                new SystemLandscapeCodeContainerViewModel(
                    "code:orders",
                    "Orders.Api",
                    "C#",
                    "Project",
                    "ExplicitMapping",
                    0.96,
                    "Explicitly mapped.")
            ],
            false));
        landscape.UnresolvedResponsibilityContainers.Add(
            new SystemLandscapeCodeContainerViewModel(
                "code:unresolved",
                "Unknown.Project",
                "C#",
                "Project",
                "Unclassified",
                0,
                "No unique owner."));
        landscape.BuildModules.Add(new SystemLandscapeElementViewModel(
            "module:build", "Root.Build", "MSBuild", "Build module", false));
        landscape.ExternalResources.Add(new SystemLandscapeElementViewModel(
            "resource:database", "Orders database", "Database", "External database", false));

        var root = new ArchitectureExplorerProjectionBuilder().Build(landscape);

        root.NodeKind.Should().Be(ArchitectureExplorerNodeKind.SystemRoot);
        root.Children.Single(node => node.Id == "region:commerce")
            .NodeKind.Should().Be(ArchitectureExplorerNodeKind.LogicalComponent);
        root.Children.Single(node => node.Id == "collection:unresolved-responsibility")
            .NodeKind.Should().Be(ArchitectureExplorerNodeKind.UnresolvedResponsibilityGroup);
        root.Children.Single(node => node.Id == "collection:unresolved-responsibility")
            .Children.Single().NodeKind.Should().Be(ArchitectureExplorerNodeKind.UnresolvedCodeContainer);
        root.Children.Single(node => node.Id == "collection:build-modules")
            .NodeKind.Should().Be(ArchitectureExplorerNodeKind.Collection);
        root.Children.Single(node => node.Id == "collection:build-modules")
            .Children.Single().NodeKind.Should().Be(ArchitectureExplorerNodeKind.BuildModule);
        root.Children.Single(node => node.Id == "collection:external-resources")
            .Children.Single().NodeKind.Should().Be(ArchitectureExplorerNodeKind.ExternalResource);

        var logical = root.Children.Single(node => node.Id == "region:commerce");
        logical.Children.Single().NodeKind.Should().Be(ArchitectureExplorerNodeKind.CodeContainer);
        logical.Children.Single().ContributingElementIds.Should().ContainSingle()
            .Which.Should().Be("code:orders");
    }

    [Fact]
    public void Layout_UsesNodeKindAsDeterministicPrimaryOrderingKey()
    {
        var logical = new ArchitectureExplorerNodeViewModel(
            "logical:1", "Same", "Same", string.Empty, [], [])
        {
            NodeKind = ArchitectureExplorerNodeKind.LogicalComponent
        };
        var external = new ArchitectureExplorerNodeViewModel(
            "external:1", "Same", "Same", string.Empty, [], [])
        {
            NodeKind = ArchitectureExplorerNodeKind.ExternalResource
        };
        var code = new ArchitectureExplorerNodeViewModel(
            "code:1", "Same", "Same", string.Empty, [], [])
        {
            NodeKind = ArchitectureExplorerNodeKind.CodeContainer
        };

        var arranged = new ArchitectureExplorerLayout().Arrange(
            [logical, external, code],
            new Size(1280, 800));

        arranged.Select(node => node.NodeKind).Should().Equal(
            ArchitectureExplorerNodeKind.LogicalComponent,
            ArchitectureExplorerNodeKind.CodeContainer,
            ArchitectureExplorerNodeKind.ExternalResource);
    }

    [Fact]
    public void NodePresentation_UsesDistinctTextAndGlyphForEveryArchitectureElementKind()
    {
        var expected = new[]
        {
            (ArchitectureExplorerNodeKind.SystemRoot, "SYSTEM ROOT", "◈"),
            (ArchitectureExplorerNodeKind.LogicalComponent, "ARCHITECTURE", "◇"),
            (ArchitectureExplorerNodeKind.CodeContainer, "CODE CONTAINER", "▣"),
            (ArchitectureExplorerNodeKind.Collection, "INVENTORY", "▤"),
            (ArchitectureExplorerNodeKind.UnresolvedResponsibilityGroup, "OWNERSHIP UNRESOLVED", "!"),
            (ArchitectureExplorerNodeKind.UnresolvedCodeContainer, "RESPONSIBILITY UNRESOLVED", "!"),
            (ArchitectureExplorerNodeKind.BuildModule, "BUILD ARTIFACT", "▦"),
            (ArchitectureExplorerNodeKind.ExternalResource, "EXTERNAL RESOURCE", "◎")
        };

        foreach (var (kind, label, glyph) in expected)
        {
            var node = new ArchitectureExplorerNodeViewModel(
                $"element:{kind}",
                "Representative element",
                "Architecture element",
                "Evidence-backed detail.",
                [],
                [])
            {
                NodeKind = kind
            };

            node.PresentationLabel.Should().Be(label);
            node.PresentationGlyph.Should().Be(glyph);
            node.AutomationName.Should().Be("Architecture element: Representative element");
            node.AutomationHelpText.Should().Contain($"Identity: element:{kind}.");
        }
    }

    private static ArchitectureExplorerNodeViewModel[] CreateNodes(int count) =>
        Enumerable.Range(0, count)
            .Select(index => new ArchitectureExplorerNodeViewModel(
                $"component:{index:D2}",
                $"Component {index:D2}",
                "Logical component",
                "Architecture element detail.",
                Array.Empty<ArchitectureExplorerNodeViewModel>(),
                Array.AsReadOnly(new[] { $"component:{index:D2}" })))
            .ToArray();
}
