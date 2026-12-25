using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Aegis.Wpf.ViewModels.Architecture;
using FluentAssertions;
using Xunit;

namespace Aegis.Wpf.Tests;

public sealed class SystemLandscapeTopologyLayoutTests
{
    [Fact]
    public void Arrange_IsDeterministicAndIndependentOfRelationshipDensity()
    {
        var first = CreateNodes();
        var second = CreateNodes();
        var sparseEdges = new[]
        {
            new SystemLandscapeTopologyEdgeViewModel
            {
                Id = "edge-a",
                SourceNodeId = "region-a",
                TargetNodeId = "region-b",
                Domain = "DataAccess",
                Scope = "Production",
                RelationshipCount = 1
            }
        };
        var denseEdges = Enumerable.Range(0, 25)
            .Select(index => new SystemLandscapeTopologyEdgeViewModel
            {
                Id = $"edge-{index}",
                SourceNodeId = "region-a",
                TargetNodeId = "region-b",
                Domain = "DataAccess",
                Scope = $"Scope-{index}",
                RelationshipCount = 1000
            })
            .ToArray();

        SystemLandscapeTopologyLayout.Arrange(first, sparseEdges);
        SystemLandscapeTopologyLayout.Arrange(second, denseEdges);

        first.Select(node => new { node.Id, node.Left, node.Top })
            .Should().BeEquivalentTo(second.Select(node => new { node.Id, node.Left, node.Top }));

        var repeated = CreateNodes();
        SystemLandscapeTopologyLayout.Arrange(repeated, sparseEdges);
        var firstPlacement = repeated.Select(node => new { node.Id, node.Left, node.Top, node.Width, node.Height }).ToArray();
        SystemLandscapeTopologyLayout.Arrange(repeated, denseEdges);
        repeated.Select(node => new { node.Id, node.Left, node.Top, node.Width, node.Height })
            .Should().BeEquivalentTo(firstPlacement);
    }

    [Fact]
    public void Arrange_CreatesOrthogonalRoutesForKnownEndpoints()
    {
        var nodes = CreateNodes();
        var edge = new SystemLandscapeTopologyEdgeViewModel
        {
            Id = "edge-a",
            SourceNodeId = "region-a",
            TargetNodeId = "region-b",
            Domain = "DataAccess",
            Scope = "Production",
            RelationshipCount = 1
        };

        SystemLandscapeTopologyLayout.Arrange(nodes, [edge]);

        edge.Route.Should().NotBeSameAs(System.Windows.Media.Geometry.Empty);
        edge.Route.Bounds.Width.Should().BeGreaterThan(0);
        edge.Route.Bounds.Height.Should().BeGreaterThan(0);
        edge.ArrowHead.Bounds.Width.Should().BeGreaterThan(0);
        edge.ArrowHead.Bounds.Height.Should().BeGreaterThan(0);
    }

    [Fact]
    public void Arrange_NestsChildRegionsAndTheirImplementationBoundaries()
    {
        var nodes = new List<SystemLandscapeTopologyNodeViewModel>
        {
            new() { Id = "root", Name = "System", Category = "System", IsRegion = true },
            new() { Id = "domain", Name = "Orders", Category = "Domain", IsRegion = true, ParentRegionId = "root", HierarchyDepth = 1 },
            new() { Id = "package", Name = "Orders.Persistence", Category = "Package", ParentRegionId = "domain" }
        };

        SystemLandscapeTopologyLayout.Arrange(nodes, []);

        var root = nodes.Single(node => node.Id == "root");
        var domain = nodes.Single(node => node.Id == "domain");
        var package = nodes.Single(node => node.Id == "package");
        domain.Left.Should().BeGreaterThan(root.Left);
        domain.Top.Should().BeGreaterThan(root.Top);
        package.Left.Should().BeGreaterThan(domain.Left);
        package.Top.Should().BeGreaterThan(domain.Top);
        root.Width.Should().BeGreaterThan(domain.Width);
        root.Height.Should().BeGreaterThan(domain.Height);
    }

    [Fact]
    public void Arrange_PromotesCyclicRegionsWithoutRecursionFailure()
    {
        var nodes = new List<SystemLandscapeTopologyNodeViewModel>
        {
            new() { Id = "a", Name = "A", Category = "Domain", IsRegion = true, ParentRegionId = "b" },
            new() { Id = "b", Name = "B", Category = "Domain", IsRegion = true, ParentRegionId = "a" }
        };

        var action = () => SystemLandscapeTopologyLayout.Arrange(nodes, []);

        action.Should().NotThrow();
        nodes.Select(node => node.Top).Distinct().Should().HaveCount(2);
    }

    [Fact]
    public void Arrange_AssignsDeterministicDistinctTracksToParallelRelationships()
    {
        var firstNodes = CreateNodes();
        var secondNodes = CreateNodes();
        var firstEdges = CreateParallelEdges();
        var secondEdges = CreateParallelEdges().Reverse().ToArray();

        SystemLandscapeTopologyLayout.Arrange(firstNodes, firstEdges);
        SystemLandscapeTopologyLayout.Arrange(secondNodes, secondEdges);

        var firstRoutes = firstEdges
            .OrderBy(edge => edge.Id, StringComparer.Ordinal)
            .Select(edge => new { edge.Id, Route = edge.Route.ToString() })
            .ToArray();
        var secondRoutes = secondEdges
            .OrderBy(edge => edge.Id, StringComparer.Ordinal)
            .Select(edge => new { edge.Id, Route = edge.Route.ToString() })
            .ToArray();

        firstRoutes.Should().BeEquivalentTo(secondRoutes);
        firstRoutes.Select(route => route.Route).Distinct(StringComparer.Ordinal).Should().HaveCount(3);
        firstEdges.Should().OnlyContain(edge =>
            edge.Route.IsFrozen
            && edge.ArrowHead.IsFrozen
            && edge.ArrowHead.Bounds.Width > 0
            && edge.ArrowHead.Bounds.Height > 0);
    }

    [Fact]
    public void Arrange_CreatesDedicatedLoopGeometryForSelfRelationships()
    {
        var nodes = CreateNodes();
        var edge = new SystemLandscapeTopologyEdgeViewModel
        {
            Id = "self-edge",
            SourceNodeId = "region-a",
            TargetNodeId = "region-a",
            Domain = "NativeSemantic",
            Scope = "Production",
            RelationshipCount = 1
        };

        SystemLandscapeTopologyLayout.Arrange(nodes, [edge]);

        edge.Route.Bounds.Height.Should().BeGreaterThan(0);
        edge.Route.Bounds.Top.Should().BeLessThan(nodes.Single(node => node.Id == "region-a").Top);
        edge.ArrowHead.Bounds.Width.Should().BeGreaterThan(0);
        edge.ArrowHead.Bounds.Height.Should().BeGreaterThan(0);
        edge.Route.IsFrozen.Should().BeTrue();
        edge.ArrowHead.IsFrozen.Should().BeTrue();
    }

    [Fact]
    public void Arrange_OrdersSiblingComponentsByConnectivityAcrossResolvedRegionLanes()
    {
        var nodes = new List<SystemLandscapeTopologyNodeViewModel>
        {
            new() { Id = "region-a", Name = "A", Category = "Domain", IsRegion = true },
            new() { Id = "region-b", Name = "B", Category = "Domain", IsRegion = true },
            new() { Id = "a1", Name = "A1", Category = "Package", ParentRegionId = "region-a" },
            new() { Id = "a2", Name = "A2", Category = "Package", ParentRegionId = "region-a" },
            new() { Id = "b1", Name = "B1", Category = "Package", ParentRegionId = "region-b" },
            new() { Id = "b2", Name = "B2", Category = "Package", ParentRegionId = "region-b" }
        };
        var edges = new[]
        {
            new SystemLandscapeTopologyEdgeViewModel { Id = "a1-b2", SourceNodeId = "a1", TargetNodeId = "b2" },
            new SystemLandscapeTopologyEdgeViewModel { Id = "a2-b1", SourceNodeId = "a2", TargetNodeId = "b1" }
        };

        SystemLandscapeTopologyLayout.Arrange(nodes, edges);

        nodes.Single(node => node.Id == "b2").Left
            .Should().BeLessThan(nodes.Single(node => node.Id == "b1").Left);
    }

    [Fact]
    public void Arrange_ProducesIdenticalPlacementAndRoutesForPermutedInputs()
    {
        var firstNodes = CreateConnectedNodes();
        var secondNodes = CreateConnectedNodes().AsEnumerable().Reverse().ToArray();
        var firstEdges = CreateConnectedEdges();
        var secondEdges = CreateConnectedEdges().Reverse().ToArray();

        var firstSize = SystemLandscapeTopologyLayout.Arrange(firstNodes, firstEdges);
        var secondSize = SystemLandscapeTopologyLayout.Arrange(secondNodes, secondEdges);

        firstNodes.OrderBy(node => node.Id, StringComparer.Ordinal)
            .Select(node => new { node.Id, node.Left, node.Top, node.Width, node.Height })
            .Should().BeEquivalentTo(secondNodes.OrderBy(node => node.Id, StringComparer.Ordinal)
                .Select(node => new { node.Id, node.Left, node.Top, node.Width, node.Height }));
        firstEdges.OrderBy(edge => edge.Id, StringComparer.Ordinal)
            .Select(edge => new { edge.Id, Route = edge.Route.ToString(), Arrow = edge.ArrowHead.ToString() })
            .Should().BeEquivalentTo(secondEdges.OrderBy(edge => edge.Id, StringComparer.Ordinal)
                .Select(edge => new { edge.Id, Route = edge.Route.ToString(), Arrow = edge.ArrowHead.ToString() }));
        firstSize.Should().Be(secondSize);
    }

    [Fact]
    public void Arrange_UsesDistinctCorridorsForReciprocalRelationships()
    {
        var nodes = CreateNodes();
        var edges = new[]
        {
            new SystemLandscapeTopologyEdgeViewModel
            {
                Id = "a-to-b", SourceNodeId = "region-a", TargetNodeId = "region-b",
                Domain = "NativeSemantic", Scope = "Production"
            },
            new SystemLandscapeTopologyEdgeViewModel
            {
                Id = "b-to-a", SourceNodeId = "region-b", TargetNodeId = "region-a",
                Domain = "NativeSemantic", Scope = "Production"
            }
        };

        SystemLandscapeTopologyLayout.Arrange(nodes, edges);

        edges[0].Route.ToString().Should().NotBe(edges[1].Route.ToString());
        edges.Should().OnlyContain(edge => edge.Route.IsFrozen && edge.ArrowHead.IsFrozen);
    }

    [Fact]
    public void Arrange_RoutesAroundSiblingNodeObstacles()
    {
        var nodes = new List<SystemLandscapeTopologyNodeViewModel>
        {
            new() { Id = "region", Name = "Region", Category = "Domain", IsRegion = true },
            new() { Id = "a", Name = "A", Category = "Package", ParentRegionId = "region" },
            new() { Id = "b", Name = "B", Category = "Package", ParentRegionId = "region" },
            new() { Id = "c", Name = "C", Category = "Package", ParentRegionId = "region" },
            new() { Id = "d", Name = "D", Category = "Package", ParentRegionId = "region" }
        };
        var edge = new SystemLandscapeTopologyEdgeViewModel
        {
            Id = "a-d",
            SourceNodeId = "a",
            TargetNodeId = "d",
            Domain = "NativeSemantic",
            Scope = "Production"
        };

        SystemLandscapeTopologyLayout.Arrange(nodes, [edge]);

        edge.Route.Bounds.Top.Should().BeLessThan(nodes.Single(node => node.Id == "a").Top);
        edge.Route.IsFrozen.Should().BeTrue();
        edge.ArrowHead.IsFrozen.Should().BeTrue();
    }

    [Fact]
    public void Arrange_IncludesRouteAndArrowheadExtentsInCanvasBounds()
    {
        var nodes = CreateNodes();
        var edge = new SystemLandscapeTopologyEdgeViewModel
        {
            Id = "self-edge",
            SourceNodeId = "region-a",
            TargetNodeId = "region-a",
            Domain = "NativeSemantic",
            Scope = "Production"
        };

        var size = SystemLandscapeTopologyLayout.Arrange(nodes, [edge]);

        edge.Route.Bounds.Right.Should().BeLessThanOrEqualTo(size.Width);
        edge.Route.Bounds.Bottom.Should().BeLessThanOrEqualTo(size.Height);
        edge.ArrowHead.Bounds.Right.Should().BeLessThanOrEqualTo(size.Width);
        edge.ArrowHead.Bounds.Bottom.Should().BeLessThanOrEqualTo(size.Height);
        edge.Route.Bounds.Left.Should().BeGreaterThanOrEqualTo(0);
        edge.Route.Bounds.Top.Should().BeGreaterThanOrEqualTo(0);
    }

    private static List<SystemLandscapeTopologyNodeViewModel> CreateConnectedNodes() =>
    [
        new() { Id = "region-a", Name = "A", Category = "Domain", IsRegion = true },
        new() { Id = "region-b", Name = "B", Category = "Domain", IsRegion = true },
        new() { Id = "a1", Name = "A1", Category = "Package", ParentRegionId = "region-a" },
        new() { Id = "a2", Name = "A2", Category = "Package", ParentRegionId = "region-a" },
        new() { Id = "b1", Name = "B1", Category = "Package", ParentRegionId = "region-b" },
        new() { Id = "b2", Name = "B2", Category = "Package", ParentRegionId = "region-b" }
    ];

    private static SystemLandscapeTopologyEdgeViewModel[] CreateConnectedEdges() =>
    [
        new() { Id = "a1-b2", SourceNodeId = "a1", TargetNodeId = "b2", Domain = "NativeSemantic", Scope = "Production" },
        new() { Id = "a2-b1", SourceNodeId = "a2", TargetNodeId = "b1", Domain = "NativeSemantic", Scope = "Production" }
    ];

    private static SystemLandscapeTopologyEdgeViewModel[] CreateParallelEdges() =>
    [
        new()
        {
            Id = "edge-a",
            SourceNodeId = "region-a",
            TargetNodeId = "region-b",
            Domain = "Build",
            Scope = "Production"
        },
        new()
        {
            Id = "edge-b",
            SourceNodeId = "region-a",
            TargetNodeId = "region-b",
            Domain = "Messaging",
            Scope = "Production"
        },
        new()
        {
            Id = "edge-c",
            SourceNodeId = "region-a",
            TargetNodeId = "region-b",
            Domain = "DataAccess",
            Scope = "Test"
        }
    ];

    private static List<SystemLandscapeTopologyNodeViewModel> CreateNodes() =>
    [
        new() { Id = "region-a", Name = "A", Category = "Domain", IsRegion = true },
        new() { Id = "region-b", Name = "B", Category = "Domain", IsRegion = true }
    ];
}