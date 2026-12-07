using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Aegis.Wpf.ViewModels.Architecture;
using Xunit;

namespace Aegis.Wpf.Tests;

public sealed class SystemLandscapeViewModelTests
{
    [Fact]
    public void Update_BuildsNestedRegionsAndAttachesOnlyUnambiguousMemberships()
    {
        var context = CreateContext(
            [Logical("system", "System"), Logical("domain", "Domain"), Code("code-domain", "Example.Domain", "C#")],
            [],
            []);
        context.ArchitecturalComponents =
        [
            new ArchitecturalComponentContext { Id = "system", Name = "System" },
            new ArchitecturalComponentContext { Id = "domain", Name = "Domain", ParentId = "system", Role = "Domain" }
        ];
        context.ArchitecturalComponentMemberships =
        [
            new ArchitecturalComponentMembership
            {
                CodeComponentId = "code-domain",
                ArchitecturalComponentId = "domain",
                ClassificationSource = ArchitectureClassificationSource.ExplicitMapping,
                Confidence = 1,
                Explanation = "Explicit architecture map"
            }
        ];

        var viewModel = new SystemLandscapeViewModel();
        viewModel.Update(context);

        var root = Assert.Single(viewModel.RootRegions);
        Assert.Equal("system", root.Id);
        var child = Assert.Single(root.Children);
        Assert.Equal("domain", child.Id);
        Assert.Equal("code-domain", Assert.Single(child.CodeContainers).Id);
        Assert.Equal(2, viewModel.LogicalRegionCount);
        Assert.Equal(1, viewModel.CodeContainerCount);
    }

    [Fact]
    public void Update_DoesNotChooseBetweenAmbiguousMemberships()
    {
        var context = CreateContext(
            [Logical("domain-a", "A"), Logical("domain-b", "B"), Code("code", "Example", "Java")],
            [],
            []);
        context.ArchitecturalComponents =
        [
            new ArchitecturalComponentContext { Id = "domain-a", Name = "A" },
            new ArchitecturalComponentContext { Id = "domain-b", Name = "B" }
        ];
        context.ArchitecturalComponentMemberships =
        [
            new ArchitecturalComponentMembership { CodeComponentId = "code", ArchitecturalComponentId = "domain-a", ClassificationSource = ArchitectureClassificationSource.Evidence, Confidence = 0.8 },
            new ArchitecturalComponentMembership { CodeComponentId = "code", ArchitecturalComponentId = "domain-b", ClassificationSource = ArchitectureClassificationSource.Evidence, Confidence = 0.9 }
        ];

        var viewModel = new SystemLandscapeViewModel();
        viewModel.Update(context);

        Assert.Empty(viewModel.RootRegions.Single(region => region.Id == "domain-a").CodeContainers);
        Assert.Equal("Ambiguous", Assert.Single(viewModel.UnresolvedResponsibilityContainers).ClassificationSource);
        Assert.Contains(viewModel.ProjectionDiagnostics, message => message.Contains("multiple membership records", StringComparison.Ordinal));
    }

    [Fact]
    public void Update_PreservesGraphDomainsDirectionAndEvidenceOccurrenceCounts()
    {
        var context = CreateContext(
            [Logical("service", "Service"), Resource("store", "Orders DB")],
            [
                new ArchitectureGraphEdge
                {
                    Id = "edge-data",
                    SourceNodeId = "service",
                    TargetNodeId = "store",
                    Domain = ArchitectureGraphEdgeDomain.DataAccess,
                    Scope = "Production",
                    ProviderRelationshipKind = "Write",
                    Evidence = [new ArchitectureGraphEvidenceReference { Domain = ArchitectureGraphEvidenceDomain.DataAccess, OccurrenceIndex = 4, EvidenceId = "evidence-1", ProviderId = "ef-core" }]
                }
            ],
            []);
        context.ArchitecturalComponents = [new ArchitecturalComponentContext { Id = "service", Name = "Service" }];

        var viewModel = new SystemLandscapeViewModel();
        viewModel.Update(context);

        var relationship = Assert.Single(viewModel.Relationships);
        Assert.Equal("DataAccess", relationship.Domain);
        Assert.Equal("Service → Orders DB", relationship.Connection);
        Assert.Equal(1, relationship.EvidenceOccurrenceCount);
        Assert.Equal("Write", relationship.RelationshipKind);
    }

    [Fact]
    public void Update_SeparatesDeclaredIntegrationsAndUnprojectedEvidenceFromResolvedRelationships()
    {
        var unresolved = new ArchitectureGraphUnprojectedEvidence
        {
            Evidence = new ArchitectureGraphEvidenceReference
            {
                Domain = ArchitectureGraphEvidenceDomain.ApiClientRequest,
                OccurrenceIndex = 2,
                EvidenceId = "request-2",
                ProviderId = "typescript-fetch"
            },
            Reason = ArchitectureGraphUnprojectedReason.AmbiguousApiMatch,
            Explanation = "Multiple endpoint candidates."
        };
        var context = CreateContext([Logical("service", "Service")], [], [unresolved]);
        context.ApplicationIntegrations =
        [
            new ArchitectureIntegrationContext
            {
                SourceModuleName = "Web",
                TargetModuleName = "Service",
                Protocol = "HTTP",
                EvidenceOrigin = "UserDefined"
            }
        ];

        var viewModel = new SystemLandscapeViewModel();
        viewModel.Update(context);

        Assert.Empty(viewModel.Relationships);
        Assert.Single(viewModel.UnprojectedEvidence);
        Assert.Single(viewModel.DeclaredIntegrations);
        Assert.Equal(1, viewModel.UnprojectedEvidenceCount);
        Assert.Equal(1, viewModel.DeclaredIntegrationCount);
    }

    [Fact]
    public void Update_RendersCyclicAndOrphanedRegionsAsRootsWithoutRecursionFailure()
    {
        var context = CreateContext([Logical("a", "A"), Logical("b", "B"), Logical("orphan", "Orphan")], [], []);
        context.ArchitecturalComponents =
        [
            new ArchitecturalComponentContext { Id = "a", Name = "A", ParentId = "b" },
            new ArchitecturalComponentContext { Id = "b", Name = "B", ParentId = "a" },
            new ArchitecturalComponentContext { Id = "orphan", Name = "Orphan", ParentId = "missing" }
        ];

        var viewModel = new SystemLandscapeViewModel();
        viewModel.Update(context);

        Assert.Equal(3, viewModel.RootRegions.Count);
        Assert.Contains(viewModel.ProjectionDiagnostics, message => message.Contains("parent cycle", StringComparison.Ordinal));
        Assert.Contains(viewModel.ProjectionDiagnostics, message => message.Contains("missing parent", StringComparison.Ordinal));
    }

    [Fact]
    public void Update_ProjectsMixedCodeOwnershipThroughIndividualResolvedMembers()
    {
        var context = CreateContext(
            [
                Logical("presentation", "Presentation"),
                Logical("infrastructure", "Infrastructure"),
                Code("web", "shop.orders.web", "Java"),
                Code("persistence", "shop.orders.persistence", "Java"),
                Code("other", "shop.billing.api", "Java")
            ],
            [],
            []);
        context.ArchitecturalComponents =
        [
            new ArchitecturalComponentContext { Id = "presentation", Name = "Presentation", Role = "Presentation" },
            new ArchitecturalComponentContext { Id = "infrastructure", Name = "Infrastructure", Role = "Infrastructure" }
        ];
        context.ArchitecturalComponentMemberships =
        [
            new ArchitecturalComponentMembership
            {
                CodeComponentId = "web", ArchitecturalComponentId = "presentation",
                ClassificationSource = ArchitectureClassificationSource.Evidence, Confidence = 0.9
            },
            new ArchitecturalComponentMembership
            {
                CodeComponentId = "persistence", ArchitecturalComponentId = "infrastructure",
                ClassificationSource = ArchitectureClassificationSource.Evidence, Confidence = 0.9
            }
        ];

        var viewModel = new SystemLandscapeViewModel();
        viewModel.Update(context);

        Assert.Contains(viewModel.RootRegions, region =>
            region.Id == "presentation"
            && region.CodeContainers.Select(container => container.Id).SequenceEqual(["web"]));
        Assert.Contains(viewModel.RootRegions, region =>
            region.Id == "infrastructure"
            && region.CodeContainers.Select(container => container.Id).SequenceEqual(["persistence"]));
        Assert.All(viewModel.TopologyNodes, node =>
            Assert.True(node.IsRegion || node.Category == "External resource"));
        Assert.DoesNotContain(viewModel.TopologyNodes, node =>
            node.LeafComponentIds.Count > 1 && !node.IsRegion);
    }

    [Fact]
    public void Update_ProjectsSystemRelationshipsThroughUniqueLogicalOwnershipOnly()
    {
        var context = CreateContext(
            [
                Logical("application", "Application"),
                Logical("domain", "Domain"),
                Logical("contracts", "Contracts"),
                Code("application-api", "HeroService.Api", "C#", "Project", "/repo/application-api"),
                Code("application-handler", "HeroService.Application", "C#", "Project", "/repo/application-handler"),
                Code("domain-model", "HeroService.Domain", "C#", "Project", "/repo/domain"),
                Code("contracts-model", "HeroService.Contracts", "C#", "Project", "/repo/contracts"),
                Code("unclassified", "HeroService.Unknown", "C#", "Project", "/repo/unclassified"),
                Resource("database", "Orders database"),
                new ArchitectureGraphNode
                {
                    Id = "build-module",
                    Name = "HeroService.Testing",
                    Kind = ArchitectureGraphNodeKind.BuildModule,
                    ComponentKind = "Project",
                    ModulePath = "/repo/tests"
                },
                new ArchitectureGraphNode
                {
                    Id = "domain-module",
                    Name = "HeroService.Domain",
                    Kind = ArchitectureGraphNodeKind.BuildModule,
                    ComponentKind = "Project",
                    ModulePath = "/repo/domain"
                }
            ],
            [
                new ArchitectureGraphEdge
                {
                    Id = "application-api-domain",
                    SourceNodeId = "application-api",
                    TargetNodeId = "domain-model",
                    Domain = ArchitectureGraphEdgeDomain.NativeSemantic,
                    Scope = "Production",
                    RelationshipCount = 2,
                    RelationshipKinds = [ArchitectureRelationshipKind.Calls],
                    Evidence =
                    [
                        new ArchitectureGraphEvidenceReference
                        {
                            Domain = ArchitectureGraphEvidenceDomain.SemanticRelationship,
                            OccurrenceIndex = 10,
                            EvidenceId = "application-domain-10",
                            ProviderId = "roslyn"
                        }
                    ]
                },
                new ArchitectureGraphEdge
                {
                    Id = "application-handler-domain",
                    SourceNodeId = "application-handler",
                    TargetNodeId = "domain-model",
                    Domain = ArchitectureGraphEdgeDomain.NativeSemantic,
                    Scope = "Production",
                    RelationshipCount = 3,
                    RelationshipKinds = [ArchitectureRelationshipKind.Calls],
                    Evidence =
                    [
                        new ArchitectureGraphEvidenceReference
                        {
                            Domain = ArchitectureGraphEvidenceDomain.SemanticRelationship,
                            OccurrenceIndex = 11,
                            EvidenceId = "application-domain-11",
                            ProviderId = "roslyn"
                        }
                    ]
                },
                new ArchitectureGraphEdge
                {
                    Id = "application-test-domain",
                    SourceNodeId = "application-api",
                    TargetNodeId = "domain-model",
                    Domain = ArchitectureGraphEdgeDomain.NativeSemantic,
                    Scope = "Test",
                    RelationshipCount = 1,
                    RelationshipKinds = [ArchitectureRelationshipKind.Calls]
                },
                new ArchitectureGraphEdge
                {
                    Id = "domain-database",
                    SourceNodeId = "domain-module",
                    TargetNodeId = "database",
                    Domain = ArchitectureGraphEdgeDomain.DataAccess,
                    Scope = "Production",
                    RelationshipCount = 1,
                    RelationshipKinds = [ArchitectureRelationshipKind.DataRead]
                },
                new ArchitectureGraphEdge
                {
                    Id = "application-internal",
                    SourceNodeId = "application-api",
                    TargetNodeId = "application-handler",
                    Domain = ArchitectureGraphEdgeDomain.NativeSemantic,
                    Scope = "Production",
                    RelationshipCount = 1,
                    RelationshipKinds = [ArchitectureRelationshipKind.Calls]
                },
                new ArchitectureGraphEdge
                {
                    Id = "unclassified-domain",
                    SourceNodeId = "unclassified",
                    TargetNodeId = "domain-model",
                    Domain = ArchitectureGraphEdgeDomain.NativeSemantic,
                    Scope = "Production",
                    RelationshipCount = 1
                },
                new ArchitectureGraphEdge
                {
                    Id = "build-application",
                    SourceNodeId = "build-module",
                    TargetNodeId = "application-api",
                    Domain = ArchitectureGraphEdgeDomain.Build,
                    Scope = "Build",
                    RelationshipCount = 1,
                    RelationshipKinds = [ArchitectureRelationshipKind.BuildProjectReference]
                }
            ],
            []);
        context.ArchitecturalComponents =
        [
            new ArchitecturalComponentContext { Id = "application", Name = "Application", Role = "Application" },
            new ArchitecturalComponentContext { Id = "domain", Name = "Domain", Role = "Domain" },
            new ArchitecturalComponentContext { Id = "contracts", Name = "Contracts", Role = "Contracts" }
        ];
        context.ArchitecturalComponentMemberships =
        [
            new ArchitecturalComponentMembership
            {
                CodeComponentId = "application-api",
                ArchitecturalComponentId = "application",
                ClassificationSource = ArchitectureClassificationSource.ExplicitMapping,
                Confidence = 1
            },
            new ArchitecturalComponentMembership
            {
                CodeComponentId = "application-handler",
                ArchitecturalComponentId = "application",
                ClassificationSource = ArchitectureClassificationSource.ExplicitMapping,
                Confidence = 1
            },
            new ArchitecturalComponentMembership
            {
                CodeComponentId = "domain-model",
                ArchitecturalComponentId = "domain",
                ClassificationSource = ArchitectureClassificationSource.ExplicitMapping,
                Confidence = 1
            },
            new ArchitecturalComponentMembership
            {
                CodeComponentId = "contracts-model",
                ArchitecturalComponentId = "contracts",
                ClassificationSource = ArchitectureClassificationSource.ExplicitMapping,
                Confidence = 1
            },
            new ArchitecturalComponentMembership
            {
                CodeComponentId = "unclassified",
                ClassificationSource = ArchitectureClassificationSource.Unclassified,
                Confidence = 0
            }
        ];

        var viewModel = new SystemLandscapeViewModel();
        viewModel.Update(context);

        var unresolvedBoundary = Assert.Single(viewModel.UnresolvedResponsibilityContainers);
        Assert.Equal("unclassified", unresolvedBoundary.Id);
        Assert.Equal("C# · Project", unresolvedBoundary.ImplementationKind);
        Assert.Equal("Unclassified", unresolvedBoundary.ClassificationSource);

        Assert.Equal(
            new[] { "application", "contracts", "domain" },
            viewModel.TopologyNodes.Where(node => node.IsRegion)
                .SelectMany(node => node.LeafComponentIds).OrderBy(id => id, StringComparer.Ordinal));
        Assert.Contains(viewModel.TopologyNodes, node => node.Id == "database" && !node.IsRegion);
        Assert.DoesNotContain(viewModel.TopologyNodes, node =>
            node.Id.Contains("application-api", StringComparison.Ordinal)
            || node.Id == "build-module");

        var productionApplicationDomain = Assert.Single(viewModel.Relationships.Where(relationship =>
            relationship.Domain == ArchitectureGraphEdgeDomain.NativeSemantic.ToString()
            && relationship.Scope == "Production"
            && relationship.Source == "Application"
            && relationship.Target == "Domain"));
        Assert.Equal(5, productionApplicationDomain.EvidenceEdge.RelationshipCount);
        Assert.Equal(2, productionApplicationDomain.EvidenceOccurrenceCount);
        Assert.Equal(
            new[] { "application-api-domain", "application-handler-domain" },
            productionApplicationDomain.ContributingLeafEdgeIds);

        Assert.Contains(viewModel.Relationships, relationship =>
            relationship.Source == "Application"
            && relationship.Target == "Domain"
            && relationship.Scope == "Test");
        Assert.Contains(viewModel.Relationships, relationship =>
            relationship.Source == "Domain" && relationship.Target == "Orders database");
        Assert.Contains(viewModel.Relationships, relationship =>
            relationship.IsInternalToGroup && relationship.Source == "Application");
        Assert.DoesNotContain(viewModel.Relationships, relationship =>
            relationship.ContributingLeafEdgeIds.Contains("unclassified-domain")
            || relationship.ContributingLeafEdgeIds.Contains("build-application"));
        Assert.Contains(viewModel.ProjectionDiagnostics, message =>
            message.Contains("unclassified-domain", StringComparison.Ordinal));
        Assert.Equal(1, viewModel.UnpromotedRelationshipCount);
        Assert.DoesNotContain(viewModel.ProjectionDiagnostics, message =>
            message.Contains("build-application", StringComparison.Ordinal));
    }

    private static ProjectArchitectureContext CreateContext(
        IEnumerable<ArchitectureGraphNode> nodes,
        IEnumerable<ArchitectureGraphEdge> edges,
        IEnumerable<ArchitectureGraphUnprojectedEvidence> unprojected) =>
        new()
        {
            ProjectName = "Test system",
            ArchitectureGraphProjection = new ArchitectureGraphProjection(nodes, edges, unprojected)
        };

    private static ArchitectureGraphNode Logical(string id, string name) =>
        new() { Id = id, Name = name, Kind = ArchitectureGraphNodeKind.LogicalComponent };

    private static ArchitectureGraphNode Code(
        string id,
        string name,
        string language,
        string componentKind = "Package",
        string modulePath = "/repo") =>
        new()
        {
            Id = id,
            Name = name,
            Kind = ArchitectureGraphNodeKind.CodeComponent,
            Language = language,
            ComponentKind = componentKind,
            ModulePath = modulePath
        };

    private static ArchitectureGraphNode Resource(string id, string name) =>
        new() { Id = id, Name = name, Kind = ArchitectureGraphNodeKind.ExternalResource, ResourceKind = "DataStore", ResourceProvider = "PostgreSQL", ResourceIdentity = "orders" };
}
