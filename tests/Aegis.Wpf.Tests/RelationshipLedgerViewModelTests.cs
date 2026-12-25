using System;
using System.IO;
using System.Threading;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Aegis.Wpf.ViewModels.Architecture;
using Xunit;

namespace Aegis.Wpf.Tests;

[Collection("WPF STA")]
public sealed class RelationshipLedgerViewModelTests
{
    [Fact]
    public void Update_UsesUnifiedGraphAsTheOnlySourceOfDetectedRelationships()
    {
        RunOnStaThread(() =>
        {
            var sourcePath = Path.Combine(Path.GetTempPath(), "aegis", "api");
            var targetPath = Path.Combine(Path.GetTempPath(), "aegis", "orders");
            var context = new ProjectArchitectureContext
            {
                ProjectName = "Ledger fixture",
                Dependencies =
                [
                    new ArchitectureDependencyContext
                    {
                        Source = "Legacy source",
                        Target = "Legacy target",
                        DependencyType = "LegacyDependency"
                    }
                ],
                ArchitectureGraphProjection = new ArchitectureGraphProjection(
                    [
                        new ArchitectureGraphNode
                        {
                            Id = "module:api",
                            Name = "Api",
                            Kind = ArchitectureGraphNodeKind.BuildModule,
                            Language = "C#",
                            ComponentKind = "Project",
                            ModulePath = sourcePath
                        },
                        new ArchitectureGraphNode
                        {
                            Id = "module:orders",
                            Name = "Orders",
                            Kind = ArchitectureGraphNodeKind.BuildModule,
                            Language = "C#",
                            ComponentKind = "Project",
                            ModulePath = targetPath
                        }
                    ],
                    [
                        new ArchitectureGraphEdge
                        {
                            Id = "graph-edge-1",
                            SourceNodeId = "module:api",
                            TargetNodeId = "module:orders",
                            Domain = ArchitectureGraphEdgeDomain.Build,
                            Scope = "Production",
                            ProviderRelationshipKind = "ProjectReference",
                            RelationshipKinds = [ArchitectureRelationshipKind.BuildProjectReference],
                            Evidence =
                            [
                                new ArchitectureGraphEvidenceReference
                                {
                                    Domain = ArchitectureGraphEvidenceDomain.BuildDependency,
                                    OccurrenceIndex = 4,
                                    EvidenceId = "build-evidence-4",
                                    ProviderId = "ProjectReference"
                                }
                            ]
                        }
                    ],
                    [])
            };

            var viewModel = new RelationshipLedgerViewModel();
            viewModel.Update(context);

            var relationship = Assert.Single(viewModel.Dependencies);
            Assert.Contains("graph-edge-1", relationship.ContributingLeafEdgeIds);
            Assert.Equal("Build", relationship.GraphDomain);
            Assert.Equal("Api", relationship.Source);
            Assert.Equal("Orders", relationship.Target);
            Assert.Equal("Api → Orders", relationship.Direction);
            Assert.Equal("BuildProjectReference", relationship.DependencyType);
            Assert.Contains("BuildDependency[4]:build-evidence-4", relationship.EvidenceReferences);
            Assert.Equal(1, viewModel.TotalDependencies);
            Assert.DoesNotContain(viewModel.Dependencies, item => item.Source == "Legacy source");
        });
    }

    [Fact]
    public void Update_PreservesOriginalEdgesCollapsedIntoOnePackageGroup()
    {
        RunOnStaThread(() =>
        {
            var evidence = new ArchitectureGraphEvidenceReference
            {
                Domain = ArchitectureGraphEvidenceDomain.SemanticRelationship,
                OccurrenceIndex = 12,
                EvidenceId = "csharp-module-edge-12",
                ProviderId = "roslyn"
            };
            var context = new ProjectArchitectureContext
            {
                ProjectName = "Collapsed package relationships",
                SemanticAnalysisRuns =
                [
                    new SemanticAnalysisRun
                    {
                        Language = "Java",
                        ProjectPath = "/repo",
                        Symbols =
                        [
                            new SemanticSymbol
                            {
                                Id = "application",
                                Name = "Application",
                                ContainerName = "sample"
                            },
                            new SemanticSymbol
                            {
                                Id = "spring-boot-application",
                                Name = "SpringBootApplication",
                                QualifiedName = "org.springframework.boot.autoconfigure.SpringBootApplication"
                            }
                        ],
                        Relationships =
                        [
                            new SemanticRelationship
                            {
                                Id = "application-annotation",
                                SourceSymbolId = "application",
                                TargetSymbolId = "spring-boot-application",
                                Kind = SemanticRelationshipKind.UsesAnnotation
                            }
                        ]
                    }
                ],
                ArchitectureGraphProjection = new ArchitectureGraphProjection(
                    [
                        new ArchitectureGraphNode
                        {
                            Id = "code:service",
                            Name = "sample.application.services",
                            Kind = ArchitectureGraphNodeKind.CodeComponent,
                            Language = "Java",
                            ComponentKind = "Package",
                            ModulePath = "/repo"
                        },
                        new ArchitectureGraphNode
                        {
                            Id = "code:handler",
                            Name = "sample.application.handlers",
                            Kind = ArchitectureGraphNodeKind.CodeComponent,
                            Language = "Java",
                            ComponentKind = "Package",
                            ModulePath = "/repo"
                        }
                    ],
                    [
                        new ArchitectureGraphEdge
                        {
                            Id = "original-internal-edge",
                            SourceNodeId = "code:service",
                            TargetNodeId = "code:handler",
                            Domain = ArchitectureGraphEdgeDomain.NativeSemantic,
                            Scope = "Production",
                            RelationshipCount = 3,
                            ProviderRelationshipKind = "Calls",
                            RelationshipKinds = [ArchitectureRelationshipKind.Calls],
                            Evidence = [evidence]
                        }
                    ],
                    [])
            };

            var viewModel = new RelationshipLedgerViewModel();
            viewModel.Update(context);

            Assert.Empty(viewModel.Dependencies);
            var originalEdge = Assert.Single(context.ArchitectureGraphProjection.Edges);
            Assert.Equal("original-internal-edge", originalEdge.Id);
            Assert.Equal(3, originalEdge.RelationshipCount);
            Assert.Contains(originalEdge.Evidence, item =>
                item.EvidenceId == "csharp-module-edge-12" && item.OccurrenceIndex == 12);
        });
    }


    [Fact]
    public void Update_ShowsOnlyCodeContainerRelationshipsAcrossDistinctOwningModules()
    {
        RunOnStaThread(() =>
        {
            var context = new ProjectArchitectureContext
            {
                ArchitectureGraphProjection = new ArchitectureGraphProjection(
                    [
                        new ArchitectureGraphNode
                        {
                            Id = "package:orders-api", Name = "orders.web",
                            Kind = ArchitectureGraphNodeKind.CodeComponent, Language = "Java",
                            ComponentKind = "Package", ModulePath = "/repo/orders"
                        },
                        new ArchitectureGraphNode
                        {
                            Id = "package:orders-domain", Name = "orders.domain",
                            Kind = ArchitectureGraphNodeKind.CodeComponent, Language = "Java",
                            ComponentKind = "Package", ModulePath = "/repo/orders"
                        },
                        new ArchitectureGraphNode
                        {
                            Id = "package:billing-api", Name = "billing.api",
                            Kind = ArchitectureGraphNodeKind.CodeComponent, Language = "Java",
                            ComponentKind = "Package", ModulePath = "/repo/billing"
                        }
                    ],
                    [
                        new ArchitectureGraphEdge
                        {
                            Id = "intra-module", SourceNodeId = "package:orders-api",
                            TargetNodeId = "package:orders-domain",
                            Domain = ArchitectureGraphEdgeDomain.NativeSemantic,
                            Scope = "Production",
                            RelationshipKinds = [ArchitectureRelationshipKind.Calls]
                        },
                        new ArchitectureGraphEdge
                        {
                            Id = "inter-module", SourceNodeId = "package:orders-api",
                            TargetNodeId = "package:billing-api",
                            Domain = ArchitectureGraphEdgeDomain.NativeSemantic,
                            Scope = "Production",
                            RelationshipKinds = [ArchitectureRelationshipKind.Calls]
                        }
                    ],
                    [])
            };

            var viewModel = new RelationshipLedgerViewModel();
            viewModel.Update(context);

            var relationship = Assert.Single(viewModel.Dependencies);
            Assert.Equal("inter-module", Assert.Single(relationship.ContributingLeafEdgeIds));
            Assert.Equal("web", relationship.Source);
            Assert.Equal("billing.api", relationship.Target);
            Assert.False(relationship.IsInternal);
        });
    }

    [Fact]
    public void Update_ExcludesCodeContainerRelationshipsWhenModuleOwnershipIsUnresolved()
    {
        RunOnStaThread(() =>
        {
            var edge = new ArchitectureGraphEdge
            {
                Id = "unresolved-ownership-edge",
                SourceNodeId = "package:source",
                TargetNodeId = "package:target",
                Domain = ArchitectureGraphEdgeDomain.NativeSemantic,
                Scope = "Production",
                RelationshipKinds = [ArchitectureRelationshipKind.Calls],
                Evidence =
                [
                    new ArchitectureGraphEvidenceReference
                    {
                        Domain = ArchitectureGraphEvidenceDomain.SemanticRelationship,
                        OccurrenceIndex = 7,
                        EvidenceId = "unresolved-ownership-evidence"
                    }
                ]
            };
            var context = new ProjectArchitectureContext
            {
                ArchitectureGraphProjection = new ArchitectureGraphProjection(
                    [
                        new ArchitectureGraphNode
                        {
                            Id = "package:source",
                            Name = "sample.source",
                            Kind = ArchitectureGraphNodeKind.CodeComponent,
                            Language = "Java",
                            ComponentKind = "Package"
                        },
                        new ArchitectureGraphNode
                        {
                            Id = "package:target",
                            Name = "sample.target",
                            Kind = ArchitectureGraphNodeKind.CodeComponent,
                            Language = "Java",
                            ComponentKind = "Package"
                        }
                    ],
                    [edge],
                    [])
            };

            var viewModel = new RelationshipLedgerViewModel();
            viewModel.Update(context);

            Assert.Empty(viewModel.Dependencies);
            Assert.Same(edge, Assert.Single(context.ArchitectureGraphProjection.Edges));
            Assert.Equal(
                "unresolved-ownership-evidence",
                Assert.Single(context.ArchitectureGraphProjection.Edges[0].Evidence).EvidenceId);
        });
    }

    [Fact]
    public void Update_PresentsProviderKindWhenNormalizedRelationshipKindIsUnknown()
    {
        RunOnStaThread(() =>
        {
            var context = new ProjectArchitectureContext
            {
                ArchitectureGraphProjection = new ArchitectureGraphProjection(
                    [
                        new ArchitectureGraphNode
                        {
                            Id = "code:java-package:client",
                            Name = "sample.application",
                            Kind = ArchitectureGraphNodeKind.CodeComponent,
                            Language = "Java",
                            ComponentKind = "Package",
                            ModulePath = "/repo/application"
                        },
                        new ArchitectureGraphNode
                        {
                            Id = "code:java-package:domain",
                            Name = "sample.domain",
                            Kind = ArchitectureGraphNodeKind.CodeComponent,
                            Language = "Java",
                            ComponentKind = "Package",
                            ModulePath = "/repo/domain"
                        }
                    ],
                    [
                        new ArchitectureGraphEdge
                        {
                            Id = "java-package-dependency",
                            SourceNodeId = "code:java-package:client",
                            TargetNodeId = "code:java-package:domain",
                            Domain = ArchitectureGraphEdgeDomain.NativeSemantic,
                            Scope = "Production",
                            ProviderRelationshipKind = "DependsOn",
                            RelationshipKinds = [ArchitectureRelationshipKind.Unknown],
                            Evidence =
                            [
                                new ArchitectureGraphEvidenceReference
                                {
                                    Domain = ArchitectureGraphEvidenceDomain.SemanticRelationship,
                                    OccurrenceIndex = 0,
                                    EvidenceId = "run-1:relationship-1",
                                    ProviderId = "relationship-1"
                                }
                            ]
                        }
                    ],
                    [])
            };

            var viewModel = new RelationshipLedgerViewModel();
            viewModel.Update(context);

            var relationship = Assert.Single(viewModel.Dependencies);
            Assert.Equal("DependsOn", relationship.DependencyType);
            Assert.Equal("DependsOn", relationship.ProviderRelationshipKind);
            Assert.Equal("Package", relationship.SourceLayer);
            Assert.Equal("Package", relationship.TargetLayer);
        });
    }


    [Fact]
    public void Update_prefers_architectural_role_for_code_container_relationship_classification()
    {
        RunOnStaThread(() =>
        {
            var context = new ProjectArchitectureContext
            {
                ArchitectureGraphProjection = new ArchitectureGraphProjection(
                    [
                        new ArchitectureGraphNode
                        {
                            Id = "package:application",
                            Name = "sample.application",
                            Kind = ArchitectureGraphNodeKind.CodeComponent,
                            ComponentKind = "Package",
                            ModulePath = "/repo/application",
                            ArchitecturalRole = "Business"
                        },
                        new ArchitectureGraphNode
                        {
                            Id = "package:domain",
                            Name = "sample.domain",
                            Kind = ArchitectureGraphNodeKind.CodeComponent,
                            ComponentKind = "Package",
                            ModulePath = "/repo/domain",
                            ArchitecturalRole = "Domain"
                        }
                    ],
                    [
                        new ArchitectureGraphEdge
                        {
                            Id = "package-edge",
                            SourceNodeId = "package:application",
                            TargetNodeId = "package:domain",
                            Domain = ArchitectureGraphEdgeDomain.NativeSemantic,
                            Scope = "Production",
                            ProviderRelationshipKind = "Calls",
                            RelationshipKinds = [ArchitectureRelationshipKind.Calls]
                        }
                    ],
                    [])
            };

            var viewModel = new RelationshipLedgerViewModel();
            viewModel.Update(context);

            var relationship = Assert.Single(viewModel.Dependencies);
            Assert.Equal("Business", relationship.SourceLayer);
            Assert.Equal("Domain", relationship.TargetLayer);
        });
    }

    [Fact]
    public void Update_KeepsUserDeclaredIntegrationsSeparateFromGraphEdges()
    {
        RunOnStaThread(() =>
        {
            var declaration = new ArchitectureIntegrationContext
            {
                SourceModuleName = "Client",
                SourceModulePath = Path.Combine(Path.GetTempPath(), "aegis", "client"),
                TargetModuleName = "Server",
                TargetModulePath = Path.Combine(Path.GetTempPath(), "aegis", "server"),
                InteractionPattern = "RequestResponse",
                Protocol = "HTTP",
                EvidenceOrigin = "UserDefined",
                Notes = "Declared by an architect."
            };
            var context = new ProjectArchitectureContext
            {
                ApplicationIntegrations = [declaration],
                ArchitectureGraphProjection = new ArchitectureGraphProjection([], [], [])
            };

            var viewModel = new RelationshipLedgerViewModel();
            viewModel.Update(context);

            Assert.Empty(viewModel.Dependencies);
            Assert.Same(declaration, Assert.Single(viewModel.ApplicationIntegrations));
        });
    }

    [Fact]
    public void Update_PreservesGraphScopeAndRelationshipDomainForFiltering()
    {
        RunOnStaThread(() =>
        {
            var context = new ProjectArchitectureContext
            {
                ArchitectureGraphProjection = new ArchitectureGraphProjection(
                    [
                        Node("module:production", "Production", ArchitectureGraphNodeKind.BuildModule),
                        Node("resource:broker", "Broker", ArchitectureGraphNodeKind.ExternalResource, "MessageDestination")
                    ],
                    [
                        new ArchitectureGraphEdge
                        {
                            Id = "test-message-edge",
                            SourceNodeId = "module:production",
                            TargetNodeId = "resource:broker",
                            Domain = ArchitectureGraphEdgeDomain.Messaging,
                            Scope = "Test",
                            RelationshipKinds = [ArchitectureRelationshipKind.MessagePublish]
                        }
                    ],
                    [])
            };

            var viewModel = new RelationshipLedgerViewModel();
            viewModel.Update(context);

            var relationship = Assert.Single(viewModel.Dependencies);
            Assert.Equal("Messaging", relationship.GraphDomain);
            Assert.Equal("Test", relationship.Scope);
            Assert.Equal("MessagePublish", relationship.DependencyType);

            viewModel.SelectedScope = "Production";

            Assert.Equal(0, viewModel.FilteredDependencies);
            Assert.Null(viewModel.SelectedDependency);
        });
    }

    private static ArchitectureGraphNode Node(
        string id,
        string name,
        ArchitectureGraphNodeKind kind,
        string? resourceKind = null) =>
        new()
        {
            Id = id,
            Name = name,
            Kind = kind,
            ResourceKind = resourceKind
        };

    private static void RunOnStaThread(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
            throw new AggregateException("The WPF ViewModel test failed on its STA thread.", failure);
    }
}
