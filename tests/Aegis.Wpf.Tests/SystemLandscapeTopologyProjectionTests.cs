using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Aegis.Wpf.ViewModels.Architecture;
using FluentAssertions;
using Xunit;

namespace Aegis.Wpf.Tests;

public sealed class SystemLandscapeTopologyProjectionTests
{
    [Fact]
    public void DomainAndScopeFilters_RestrictInspectionListWithoutRemovingSystemElements()
    {
        var first = new ArchitectureGraphEdge
        {
            Id = "data-access-edge",
            SourceNodeId = "code-component",
            TargetNodeId = "code-component",
            Domain = ArchitectureGraphEdgeDomain.DataAccess,
            Scope = "Production",
            RelationshipCount = 1
        };
        var second = new ArchitectureGraphEdge
        {
            Id = "native-edge",
            SourceNodeId = "code-component",
            TargetNodeId = "code-component",
            Domain = ArchitectureGraphEdgeDomain.NativeSemantic,
            Scope = "Test",
            RelationshipCount = 1
        };
        var context = CreateSystemContext(
            [
                Logical("logical-component", "Orders"),
                Code("code-component", "Orders.Repository", "/repo/orders")
            ],
            [first, second]);

        AddMembership(context, "code-component", "logical-component");

        var viewModel = new SystemLandscapeViewModel();
        viewModel.Update(context);
        viewModel.VisibleRelationships.Should().HaveCount(2);
        var nodeCount = viewModel.TopologyNodes.Count;

        viewModel.SelectedDomain = ArchitectureGraphEdgeDomain.DataAccess.ToString();
        viewModel.SelectedScope = "Production";

        viewModel.VisibleRelationships.Should().ContainSingle().Which.EdgeId.Should().Contain("data-access-edge");
        viewModel.TopologyNodes.Should().HaveCount(nodeCount);
        viewModel.Relationships.Should().HaveCount(2);
        viewModel.ClearInteractionCommand.Execute(null);
        viewModel.VisibleRelationships.Should().HaveCount(2);
        viewModel.SelectedDomain.Should().Be("All");
        viewModel.SelectedScope.Should().Be("All");
    }

    [Fact]
    public void SelectingInternalRelationship_SelectsItsOwningLogicalComponentAndPreservesEvidence()
    {
        var edge = new ArchitectureGraphEdge
        {
            Id = "internal-edge",
            SourceNodeId = "code-component",
            TargetNodeId = "code-component",
            Domain = ArchitectureGraphEdgeDomain.DataAccess,
            Scope = "Production",
            RelationshipCount = 1
        };
        var context = CreateSystemContext(
            [
                Logical("logical-component", "Orders"),
                Code("code-component", "Orders.Repository", "/repo/orders")
            ],
            [edge]);
        AddMembership(context, "code-component", "logical-component");

        var viewModel = new SystemLandscapeViewModel();
        viewModel.Update(context);
        var relationship = viewModel.Relationships.Should().ContainSingle().Subject;

        viewModel.SelectRelationshipCommand.Execute(relationship);

        viewModel.SelectedRelationship.Should().BeSameAs(relationship);
        viewModel.SelectedTopologyNode.Should().BeSameAs(
            viewModel.TopologyNodes.Should().ContainSingle().Subject);
        viewModel.SelectedTopologyNode!.Name.Should().Be("Orders");
        viewModel.SelectedTopologyNode.IsSelected.Should().BeTrue();
        viewModel.SelectionStatus.Should().Contain("DataAccess");
    }

    [Fact]
    public void SelectingResolvedIntegrationRelationship_HighlightsItsSystemTopologyEdge()
    {
        var context = CreateSystemContext(
            [
                Logical("orders", "Orders"),
                Code("orders-code", "Orders.Repository", "/repo/orders"),
                new ArchitectureGraphNode
                {
                    Id = "orders-module",
                    Name = "Orders",
                    Kind = ArchitectureGraphNodeKind.BuildModule,
                    ModulePath = "/repo/orders",
                    ComponentKind = "Service"
                },
                new ArchitectureGraphNode
                {
                    Id = "orders-database",
                    Name = "Orders database",
                    Kind = ArchitectureGraphNodeKind.ExternalResource,
                    ResourceKind = "DataStore",
                    ResourceProvider = "PostgreSQL",
                    ResourceIdentity = "orders"
                }
            ],
            [
                new ArchitectureGraphEdge
                {
                    Id = "data-access-integration",
                    SourceNodeId = "orders-module",
                    TargetNodeId = "orders-database",
                    Domain = ArchitectureGraphEdgeDomain.DataAccess,
                    Scope = "Production",
                    RelationshipCount = 1,
                    RelationshipKinds = [ArchitectureRelationshipKind.DataRead]
                }
            ]);
        AddMembership(context, "orders-code", "orders");

        var viewModel = new SystemLandscapeViewModel();
        viewModel.Update(context);
        var relationship = viewModel.Relationships.Should().ContainSingle().Subject;
        var topologyEdge = viewModel.TopologyEdges.Should().ContainSingle().Subject;

        viewModel.SelectRelationshipCommand.Execute(relationship);

        topologyEdge.IsSelected.Should().BeTrue();
        topologyEdge.IsHighlighted.Should().BeTrue();
        topologyEdge.StrokeThickness.Should().BeGreaterThan(1.4);
        viewModel.TopologyNodes.Should().ContainSingle(node => node.IsRegion);
        viewModel.TopologyNodes.Should().ContainSingle(node => node.Id == "orders-database");
    }

    [Fact]
    public void Update_RetainsInternalLeafRelationshipIdentityAndEvidence()
    {
        var evidence = new ArchitectureGraphEvidenceReference
        {
            Domain = ArchitectureGraphEvidenceDomain.DataAccess,
            OccurrenceIndex = 7,
            EvidenceId = "evidence-7",
            ProviderId = "ef-core"
        };
        var edge = new ArchitectureGraphEdge
        {
            Id = "leaf-edge-7",
            SourceNodeId = "code-component",
            TargetNodeId = "code-component",
            Domain = ArchitectureGraphEdgeDomain.DataAccess,
            Scope = "Production",
            RelationshipCount = 1,
            Evidence = [evidence]
        };
        var context = CreateSystemContext(
            [
                Logical("logical-component", "Orders"),
                Code("code-component", "Orders.Repository", "/repo/orders")
            ],
            [edge]);
        AddMembership(context, "code-component", "logical-component");

        var viewModel = new SystemLandscapeViewModel();
        viewModel.Update(context);

        var internalRelationship = viewModel.Relationships.Should().ContainSingle().Subject;
        internalRelationship.IsInternalToGroup.Should().BeTrue();
        internalRelationship.EdgeId.Should().NotBe("leaf-edge-7");
        internalRelationship.Evidence.Should().ContainSingle().Which.Should().BeSameAs(evidence);
        internalRelationship.ContributingLeafEdgeIds.Should().ContainSingle().Which.Should().Be("leaf-edge-7");
        viewModel.TopologyNodes.Should().ContainSingle(node => node.InternalRelationships.Count == 1);
    }

    private static ProjectArchitectureContext CreateSystemContext(
        IEnumerable<ArchitectureGraphNode> nodes,
        IEnumerable<ArchitectureGraphEdge> edges) =>
        new()
        {
            ProjectName = "Topology test",
            ArchitectureGraphProjection = new ArchitectureGraphProjection(nodes, edges, [])
        };

    private static void AddMembership(
        ProjectArchitectureContext context,
        string codeComponentId,
        string logicalComponentId)
    {
        context.ArchitecturalComponents =
        [
            new ArchitecturalComponentContext
            {
                Id = logicalComponentId,
                Name = logicalComponentId == "orders" ? "Orders" : "Orders",
                Role = "Service"
            }
        ];
        context.ArchitecturalComponentMemberships =
        [
            new ArchitecturalComponentMembership
            {
                CodeComponentId = codeComponentId,
                ArchitecturalComponentId = logicalComponentId,
                ClassificationSource = ArchitectureClassificationSource.ExplicitMapping,
                Confidence = 1
            }
        ];
    }

    private static ArchitectureGraphNode Logical(string id, string name) =>
        new()
        {
            Id = id,
            Name = name,
            Kind = ArchitectureGraphNodeKind.LogicalComponent,
            ComponentKind = "Service"
        };

    private static ArchitectureGraphNode Code(string id, string name, string modulePath) =>
        new()
        {
            Id = id,
            Name = name,
            Kind = ArchitectureGraphNodeKind.CodeComponent,
            ComponentKind = "Project",
            Language = "C#",
            ModulePath = modulePath
        };
}
