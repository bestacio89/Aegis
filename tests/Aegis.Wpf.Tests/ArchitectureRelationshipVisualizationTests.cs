using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Aegis.Wpf.ViewModels.Architecture;
using FluentAssertions;
using System.Threading;
using Xunit;

namespace Aegis.Wpf.Tests;

[Collection("WPF STA")]
public sealed class ArchitectureRelationshipVisualizationTests
{
    [Fact]
    public void VisualGrammar_UsesStableNonColourOnlyDomainPatterns()
    {
        ArchitectureRelationshipVisualGrammar.GetDashArray("NativeSemantic").ToArray()
            .Should().BeEmpty();
        ArchitectureRelationshipVisualGrammar.GetDashArray("DataAccess").ToArray()
            .Should().Equal(5d, 2d);
        ArchitectureRelationshipVisualGrammar.GetDashArray("Build").ToArray()
            .Should().Equal(1d, 2d);
        ArchitectureRelationshipVisualGrammar.GetDashArray("UnknownDomain").ToArray()
            .Should().Equal(3d, 2d);
    }

    [Fact]
    public void DependencyGraph_PreservesEvidenceLeafIdentityAndRelationshipBundleMembers()
    {
        RunOnStaThread(() =>
        {
            var context = CreateContext();
            var viewModel = new DependencyGraphViewModel();

            viewModel.Update(context);

            viewModel.GraphEdges.Should().HaveCount(2);
            viewModel.GraphEdges.Should().OnlyContain(edge => edge.BundleMemberCount == 2);
            viewModel.GraphEdges.Select(edge => edge.BundleKey).Distinct(StringComparer.Ordinal)
                .Should().ContainSingle();

            var production = viewModel.GraphEdges.Single(edge => edge.Scope == "Production");
            production.RelationshipCount.Should().Be(3);
            production.EvidenceCount.Should().Be(2);
            production.Evidence.Should().HaveCount(2);
            production.ContributingLeafEdgeIds.Should().ContainSingle().Which.Should().Be("production-edge");
            production.EvidenceFiles.Should().Contain("/repo/orders/OrdersRepository.cs");
            production.EvidenceFiles.Should().Contain("/repo/orders/OrdersService.cs");
            production.EvidenceDetails.Should().Contain("SemanticRelationship[4]");
            production.EvidenceDetails.Should().Contain("evidence-production");

            var test = viewModel.GraphEdges.Single(edge => edge.Scope == "Test");
            test.RelationshipCount.Should().Be(2);
            test.EvidenceCount.Should().Be(1);
            test.ContributingLeafEdgeIds.Should().ContainSingle().Which.Should().Be("test-edge");
            test.StrokeThickness.Should().BeGreaterThan(production.StrokeThickness);
            test.BundleLabel.Should().Contain("2 directed relationship members");
        });
    }

    [Fact]
    public void SystemLandscape_PreservesBundleMembersAndIndependentEvidenceCounts()
    {
        var viewModel = new SystemLandscapeViewModel();

        viewModel.Update(CreateContext());

        viewModel.TopologyEdges.Should().HaveCount(2);
        viewModel.TopologyEdges.Should().OnlyContain(edge => edge.BundleMemberCount == 2);
        viewModel.TopologyEdges.Select(edge => edge.BundleKey).Distinct(StringComparer.Ordinal)
            .Should().ContainSingle();

        var production = viewModel.TopologyEdges.Single(edge => edge.Scope == "Production");
        production.RelationshipCount.Should().Be(3);
        production.EvidenceOccurrenceCount.Should().Be(2);
        production.LeafEdgeIds.Should().ContainSingle().Which.Should().Be("production-edge");
        production.EvidenceFiles.Should().Contain("/repo/orders/OrdersRepository.cs");
        production.EvidenceFiles.Should().Contain("/repo/orders/OrdersService.cs");
        production.EvidenceLabel.Should().Contain("2 evidence occurrence(s)");

        var test = viewModel.TopologyEdges.Single(edge => edge.Scope == "Test");
        test.RelationshipCount.Should().Be(2);
        test.EvidenceOccurrenceCount.Should().Be(1);
        test.StrokeDashArray.ToArray().Should().Equal(5d, 2d);
        test.StrokeThickness.Should().BeGreaterThan(production.StrokeThickness);
    }

    private static ProjectArchitectureContext CreateContext() =>
        new()
        {
            ArchitectureGraphProjection = CreateProjection(),
            ArchitecturalComponents =
            [
                new ArchitecturalComponentContext { Id = "logical:orders", Name = "Orders", Role = "Service" },
                new ArchitecturalComponentContext { Id = "logical:shared", Name = "Shared", Role = "Library" }
            ],
            ArchitecturalComponentMemberships =
            [
                new ArchitecturalComponentMembership
                {
                    CodeComponentId = "code:orders",
                    ArchitecturalComponentId = "logical:orders",
                    ClassificationSource = ArchitectureClassificationSource.ExplicitMapping,
                    Confidence = 1
                },
                new ArchitecturalComponentMembership
                {
                    CodeComponentId = "code:shared",
                    ArchitecturalComponentId = "logical:shared",
                    ClassificationSource = ArchitectureClassificationSource.ExplicitMapping,
                    Confidence = 1
                }
            ]
        };

    private static ArchitectureGraphProjection CreateProjection()
    {
        var productionEvidence = new ArchitectureGraphEvidenceReference
        {
            Domain = ArchitectureGraphEvidenceDomain.SemanticRelationship,
            OccurrenceIndex = 4,
            EvidenceId = "evidence-production",
            ProviderId = "roslyn",
            FilePaths = ["/repo/orders/OrdersRepository.cs"]
        };
        var productionEvidenceSecond = new ArchitectureGraphEvidenceReference
        {
            Domain = ArchitectureGraphEvidenceDomain.SemanticRelationship,
            OccurrenceIndex = 5,
            EvidenceId = "evidence-production-2",
            ProviderId = "roslyn",
            FilePaths = ["/repo/orders/OrdersService.cs"]
        };
        var testEvidence = new ArchitectureGraphEvidenceReference
        {
            Domain = ArchitectureGraphEvidenceDomain.SemanticRelationship,
            OccurrenceIndex = 9,
            EvidenceId = "evidence-test",
            ProviderId = "roslyn",
            FilePaths = ["/repo/tests/OrdersTests.cs"]
        };

        return new ArchitectureGraphProjection(
            [
                new ArchitectureGraphNode
                {
                    Id = "logical:orders",
                    Name = "Orders",
                    Kind = ArchitectureGraphNodeKind.LogicalComponent,
                    ComponentKind = "Service"
                },
                new ArchitectureGraphNode
                {
                    Id = "logical:shared",
                    Name = "Shared",
                    Kind = ArchitectureGraphNodeKind.LogicalComponent,
                    ComponentKind = "Library"
                },
                new ArchitectureGraphNode
                {
                    Id = "code:orders",
                    Name = "Orders",
                    Kind = ArchitectureGraphNodeKind.CodeComponent,
                    ComponentKind = "Project",
                    Language = "C#",
                    ModulePath = "/repo/orders"
                },
                new ArchitectureGraphNode
                {
                    Id = "code:shared",
                    Name = "Shared",
                    Kind = ArchitectureGraphNodeKind.CodeComponent,
                    ComponentKind = "Project",
                    Language = "C#",
                    ModulePath = "/repo/shared"
                },
                new ArchitectureGraphNode
                {
                    Id = "module:orders",
                    Name = "Orders",
                    Kind = ArchitectureGraphNodeKind.BuildModule,
                    ModulePath = "/repo/orders",
                    ComponentKind = "Service"
                },
                new ArchitectureGraphNode
                {
                    Id = "module:shared",
                    Name = "Shared",
                    Kind = ArchitectureGraphNodeKind.BuildModule,
                    ModulePath = "/repo/shared",
                    ComponentKind = "Library"
                }
            ],
            [
                new ArchitectureGraphEdge
                {
                    Id = "production-edge",
                    SourceNodeId = "module:orders",
                    TargetNodeId = "module:shared",
                    Domain = ArchitectureGraphEdgeDomain.NativeSemantic,
                    Scope = "Production",
                    RelationshipCount = 3,
                    Evidence = [productionEvidence, productionEvidenceSecond],
                    RelationshipKinds = [ArchitectureRelationshipKind.Calls]
                },
                new ArchitectureGraphEdge
                {
                    Id = "test-edge",
                    SourceNodeId = "module:orders",
                    TargetNodeId = "module:shared",
                    Domain = ArchitectureGraphEdgeDomain.DataAccess,
                    Scope = "Test",
                    RelationshipCount = 2,
                    Evidence = [testEvidence],
                    RelationshipKinds = [ArchitectureRelationshipKind.Calls]
                }
            ],
            []);
    }

    private static void RunOnStaThread(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception exception) { failure = exception; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
            throw new AggregateException("The relationship visualization test failed on its STA thread.", failure);
    }
}
