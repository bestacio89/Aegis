using Aegis.Architecture.Analysis.Semantics;
using Aegis.Architecture.Analysis.Detectors;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class SemanticArchitectureComponentGraphTests
{
    [Fact]
    public async Task Projects_package_graph_from_partial_jdt_runs_even_when_module_inventory_contains_duplicate_paths()
    {
        var projectPath = Path.Combine(Path.GetTempPath(), $"aegis-java-graph-{Guid.NewGuid():N}");
        var sourceRoot = Path.Combine(projectPath, "src", "main", "java");
        var applicationPackage = Path.Combine(sourceRoot, "sample", "application");
        var domainPackage = Path.Combine(sourceRoot, "sample", "domain");
        Directory.CreateDirectory(applicationPackage);
        Directory.CreateDirectory(domainPackage);

        var applicationFile = Path.Combine(applicationPackage, "OrderService.java");
        var domainFile = Path.Combine(domainPackage, "Order.java");
        await File.WriteAllTextAsync(applicationFile, "package sample.application; public class OrderService {}");
        await File.WriteAllTextAsync(domainFile, "package sample.domain; public record Order(String id) {}");

        try
        {
            var module = new ProjectModuleContext
            {
                Name = "Template",
                Path = projectPath,
                Languages = ["Java"],
                SourceRoots =
                [
                    new ProjectSourceRoot
                    {
                        Directory = sourceRoot,
                        Ownership = ProjectSourceRootOwnership.Production,
                        Origin = ProjectSourceRootOrigin.Explicit,
                        ContainsJavaSources = true
                    }
                ]
            };
            var context = new ProjectArchitectureContext
            {
                ProjectName = "Template",
                RootPath = projectPath,
                Language = "Java",
                Modules = [module, new ProjectModuleContext
                {
                    Name = "Template duplicate",
                    Path = projectPath,
                    Languages = ["Java"],
                    SourceRoots = module.SourceRoots
                }]
            };

            var orchestrator = new JavaSemanticAnalysisOrchestrator(
                [new PartialPackageGraphAdapter(applicationFile, domainFile)],
                new EmptyClasspathResolver(),
                NullLogger<JavaSemanticAnalysisOrchestrator>.Instance);

            var pipeline = new SemanticAnalysisPipeline(
                [orchestrator],
                NullLogger<SemanticAnalysisPipeline>.Instance);
            await pipeline.AnalyzeAsync(context);

            Assert.Equal(2, context.SemanticAnalysisRuns.Count);
            Assert.All(context.SemanticAnalysisRuns, run =>
                Assert.Equal(SemanticAnalysisStatus.PartiallyCompleted, run.Status));
            Assert.Equal(2, context.ProductionComponents.Count);
            var edge = Assert.Single(context.ProductionComponentDependencies);
            Assert.Equal(2, edge.RelationshipCount);
            var relationshipReferences = edge.ContributingRelationships;
            Assert.Equal(2, relationshipReferences.Count);
            Assert.All(relationshipReferences, relationshipReference =>
            {
                Assert.InRange(relationshipReference.RunIndex, 0, context.SemanticAnalysisRuns.Count - 1);
                var run = context.SemanticAnalysisRuns[relationshipReference.RunIndex];
                Assert.Equal(run.RunId, relationshipReference.RunId);
                Assert.InRange(relationshipReference.RelationshipIndex, 0, run.Relationships.Count - 1);
                Assert.Equal(
                    relationshipReference.RelationshipId,
                    run.Relationships[relationshipReference.RelationshipIndex].Id);
                Assert.Equal("application-uses-domain", relationshipReference.RelationshipId);
            });
            Assert.Equal(
                2,
                relationshipReferences.Select(reference => reference.RunIndex).Distinct().Count());
            Assert.Equal(0, edge.UnreferencedRelationshipCount);
            Assert.Contains(applicationFile, edge.EvidenceFiles);
            Assert.Equal(
                "sample.application",
                context.ProductionComponents.Single(component => component.Id == edge.SourceComponentId).QualifiedName);
            Assert.Equal(
                "sample.domain",
                context.ProductionComponents.Single(component => component.Id == edge.TargetComponentId).QualifiedName);
            Assert.Equal("sample.application", edge.SourceComponentName);
            Assert.Equal("sample.domain", edge.TargetComponentName);
            Assert.DoesNotContain("Template", edge.SourceComponentName, StringComparison.Ordinal);
            Assert.DoesNotContain("Template", edge.TargetComponentName, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(projectPath, recursive: true);
        }
    }


    [Fact]
    public void Projects_python_package_components_and_relationships_without_build_module_boundaries()
    {
        var projectPath = Path.Combine(Path.GetTempPath(), $"aegis-python-graph-{Guid.NewGuid():N}");
        var applicationFile = Path.Combine(projectPath, "application", "services.py");
        var domainFile = Path.Combine(projectPath, "domain", "order.py");
        var context = new ProjectArchitectureContext
        {
            ProjectName = "sample-python",
            RootPath = projectPath,
            Language = "Python",
            Modules =
            [
                new ProjectModuleContext
                {
                    Name = "sample-python",
                    Path = projectPath,
                    Languages = ["Python"]
                }
            ],
            SemanticAnalysisRuns =
            [
                new SemanticAnalysisRun
                {
                    RunId = "python-run",
                    Language = "Python",
                    EngineId = "python-test-provider",
                    ProjectPath = projectPath,
                    Status = SemanticAnalysisStatus.PartiallyCompleted,
                    Symbols =
                    [
                        new SemanticSymbol
                        {
                            Id = "python-service",
                            Name = "OrderService",
                            QualifiedName = "application.services.OrderService",
                            ContainerName = "application",
                            ContainerKind = "Package",
                            Language = "Python",
                            ProjectPath = projectPath,
                            FilePath = applicationFile,
                            Origin = SemanticSymbolOrigin.Source
                        },
                        new SemanticSymbol
                        {
                            Id = "python-order",
                            Name = "Order",
                            QualifiedName = "domain.order.Order",
                            ContainerName = "domain",
                            ContainerKind = "Package",
                            Language = "Python",
                            ProjectPath = projectPath,
                            FilePath = domainFile,
                            Origin = SemanticSymbolOrigin.Source
                        }
                    ],
                    Relationships =
                    [
                        new SemanticRelationship
                        {
                            Id = "python-service-uses-domain",
                            SourceSymbolId = "python-service",
                            TargetSymbolId = "python-order",
                            Kind = SemanticRelationshipKind.References,
                            ResolutionStatus = SemanticResolutionStatus.PartiallyResolved,
                            Provenance =
                            [
                                new SemanticEvidenceProvenance
                                {
                                    AnalyzerId = "python-test-provider",
                                    Source = SemanticEvidenceSource.Compiler,
                                    FilePath = applicationFile,
                                    Confidence = 1.0
                                }
                            ]
                        }
                    ]
                }
            ]
        };

        SemanticArchitectureComponentDetector.Analyze(context);

        Assert.Equal(2, context.ProductionComponents.Count);
        Assert.All(context.ProductionComponents, component =>
        {
            Assert.Equal("Python", component.Language);
            Assert.Equal("Package", component.ComponentKind);
        });

        var edge = Assert.Single(context.ProductionComponentDependencies);
        Assert.Equal(1, edge.RelationshipCount);
        Assert.Equal("python-run", Assert.Single(edge.ContributingRelationships).RunId);
        Assert.Equal("python-service-uses-domain", edge.ContributingRelationships[0].RelationshipId);
        Assert.Equal(0, edge.UnreferencedRelationshipCount);
        Assert.Equal(0, edge.ResolvedRelationshipCount);
        Assert.Equal(1, edge.PartiallyResolvedRelationshipCount);
        Assert.Equal("application", context.ProductionComponents
            .Single(component => component.Id == edge.SourceComponentId).QualifiedName);
        Assert.Equal("domain", context.ProductionComponents
            .Single(component => component.Id == edge.TargetComponentId).QualifiedName);
        Assert.Contains(applicationFile, edge.EvidenceFiles);
    }


    [Fact]
    public void Resolves_cross_module_relationships_using_external_symbol_project_identity()
    {
        var root = Path.Combine(Path.GetTempPath(), $"semantic-cross-module-{Guid.NewGuid():N}");
        var appPath = Path.Combine(root, "app");
        var firstLibraryPath = Path.Combine(root, "first-library");
        var secondLibraryPath = Path.Combine(root, "second-library");
        var context = new ProjectArchitectureContext
        {
            ProjectName = "multi-module",
            RootPath = root,
            Language = "Kotlin",
            Modules =
            [
                new ProjectModuleContext { Name = "app", Path = appPath, Languages = ["Kotlin"] },
                new ProjectModuleContext { Name = "first-library", Path = firstLibraryPath, Languages = ["Kotlin"] },
                new ProjectModuleContext { Name = "second-library", Path = secondLibraryPath, Languages = ["Kotlin"] },
                new ProjectModuleContext
                {
                    Name = "unrelated-library",
                    Path = Path.Combine(root, "unrelated-library"),
                    Languages = ["Kotlin"]
                },
                new ProjectModuleContext
                {
                    Name = "test-support",
                    Path = Path.Combine(root, "test-support"),
                    Languages = ["Kotlin"],
                    IsTestSupport = true
                }
            ],
            Dependencies =
            [
                new ArchitectureDependencyContext
                {
                    Source = "app",
                    SourceProjectPath = appPath,
                    Target = "first-library",
                    TargetProjectPath = firstLibraryPath,
                    DependencyType = "GradleProjectDependency",
                    Scope = "Production"
                },
                new ArchitectureDependencyContext
                {
                    Source = "first-library",
                    SourceProjectPath = firstLibraryPath,
                    Target = "second-library",
                    TargetProjectPath = secondLibraryPath,
                    DependencyType = "GradleProjectDependency",
                    Scope = "Production"
                },
                new ArchitectureDependencyContext
                {
                    Source = "app",
                    SourceProjectPath = appPath,
                    Target = "test-support",
                    TargetProjectPath = Path.Combine(root, "test-support"),
                    DependencyType = "GradleProjectDependency",
                    Scope = "Test"
                }
            ],
            SemanticAnalysisRuns =
            [
                new SemanticAnalysisRun
                {
                    RunId = "app-run",
                    Language = "Kotlin",
                    EngineId = "kotlin-k2-test-provider",
                    ProjectPath = appPath,
                    Status = SemanticAnalysisStatus.Completed,
                    Symbols =
                    [
                        new SemanticSymbol
                        {
                            Id = "app-service",
                            Name = "AppService",
                            QualifiedName = "sample.app.AppService",
                            ContainerName = "sample.app",
                            ContainerKind = "Package",
                            Language = "Kotlin",
                            ProjectPath = appPath,
                            FilePath = Path.Combine(appPath, "AppService.kt"),
                            Origin = SemanticSymbolOrigin.Source
                        },
                        new SemanticSymbol
                        {
                            Id = "shared-library-symbol",
                            Name = "LibraryService",
                            QualifiedName = "sample.second.LibraryService",
                            ContainerName = "sample.second",
                            ContainerKind = "Package",
                            Language = "Kotlin",
                            // The Kotlin worker currently records the consumer run path
                            // for external symbols; qualified-name attribution must
                            // identify the dependency module without trusting this path.
                            ProjectPath = appPath,
                            Origin = SemanticSymbolOrigin.External
                        },
                        new SemanticSymbol
                        {
                            Id = "explicit-owner-symbol",
                            Name = "OwnerService",
                            QualifiedName = "sample.first.OwnerService",
                            ContainerName = "sample.first",
                            ContainerKind = "Package",
                            Language = "Kotlin",
                            ProjectPath = appPath,
                            OwningProjectPath = secondLibraryPath,
                            Origin = SemanticSymbolOrigin.External
                        },
                        new SemanticSymbol
                        {
                            Id = "test-support-external-symbol",
                            Name = "TestSupport",
                            QualifiedName = "sample.test.Support",
                            ContainerName = "sample.test",
                            ContainerKind = "Package",
                            Language = "Kotlin",
                            ProjectPath = appPath,
                            Origin = SemanticSymbolOrigin.External
                        }
                    ],
                    Relationships =
                    [
                        new SemanticRelationship
                        {
                            Id = "app-uses-library",
                            SourceSymbolId = "app-service",
                            TargetSymbolId = "shared-library-symbol",
                            Kind = SemanticRelationshipKind.Calls,
                            ResolutionStatus = SemanticResolutionStatus.Resolved
                        },
                        new SemanticRelationship
                        {
                            Id = "app-uses-explicit-owner",
                            SourceSymbolId = "app-service",
                            TargetSymbolId = "explicit-owner-symbol",
                            Kind = SemanticRelationshipKind.Calls,
                            ResolutionStatus = SemanticResolutionStatus.Resolved
                        },
                        new SemanticRelationship
                        {
                            Id = "app-uses-test-support",
                            SourceSymbolId = "app-service",
                            TargetSymbolId = "test-support-external-symbol",
                            Kind = SemanticRelationshipKind.Calls,
                            ResolutionStatus = SemanticResolutionStatus.Resolved
                        }
                    ]
                },
                new SemanticAnalysisRun
                {
                    RunId = "app-test-run",
                    Language = "Kotlin",
                    EngineId = "kotlin-k2-test-provider",
                    ProjectPath = appPath,
                    Status = SemanticAnalysisStatus.Completed,
                    Symbols =
                    [
                        new SemanticSymbol
                        {
                            Id = "app-test-service",
                            Name = "AppTestService",
                            QualifiedName = "sample.app.tests.AppTestService",
                            ContainerName = "sample.app.tests",
                            ContainerKind = "Package",
                            Language = "Kotlin",
                            ProjectPath = appPath,
                            FilePath = Path.Combine(appPath, "AppTestService.kt"),
                            Origin = SemanticSymbolOrigin.Source,
                            IsTestCode = true
                        },
                        new SemanticSymbol
                        {
                            Id = "test-support-external-symbol",
                            Name = "TestSupport",
                            QualifiedName = "sample.test.Support",
                            ContainerName = "sample.test",
                            ContainerKind = "Package",
                            Language = "Kotlin",
                            ProjectPath = appPath,
                            Origin = SemanticSymbolOrigin.External
                        }
                    ],
                    Relationships =
                    [
                        new SemanticRelationship
                        {
                            Id = "app-test-uses-test-support",
                            SourceSymbolId = "app-test-service",
                            TargetSymbolId = "test-support-external-symbol",
                            Kind = SemanticRelationshipKind.Calls,
                            ResolutionStatus = SemanticResolutionStatus.Resolved,
                            IsTestCode = true
                        }
                    ]
                },
                new SemanticAnalysisRun
                {
                    RunId = "first-library-run",
                    Language = "Kotlin",
                    EngineId = "kotlin-k2-test-provider",
                    ProjectPath = firstLibraryPath,
                    Status = SemanticAnalysisStatus.Completed,
                    Symbols =
                    [
                        new SemanticSymbol
                        {
                            Id = "explicit-owner-symbol",
                            Name = "OwnerService",
                            QualifiedName = "sample.first.OwnerService",
                            ContainerName = "sample.first",
                            ContainerKind = "Package",
                            Language = "Kotlin",
                            ProjectPath = firstLibraryPath,
                            FilePath = Path.Combine(firstLibraryPath, "OwnerService.kt"),
                            Origin = SemanticSymbolOrigin.Source
                        },
                        new SemanticSymbol
                        {
                            Id = "shared-library-symbol",
                            Name = "LibraryService",
                            QualifiedName = "sample.first.LibraryService",
                            ContainerName = "sample.first",
                            ContainerKind = "Package",
                            Language = "Kotlin",
                            ProjectPath = firstLibraryPath,
                            FilePath = Path.Combine(firstLibraryPath, "LibraryService.kt"),
                            Origin = SemanticSymbolOrigin.Source
                        }
                    ]
                },
                new SemanticAnalysisRun
                {
                    RunId = "unrelated-library-run",
                    Language = "Kotlin",
                    EngineId = "kotlin-k2-test-provider",
                    ProjectPath = Path.Combine(root, "unrelated-library"),
                    Status = SemanticAnalysisStatus.Completed,
                    Symbols =
                    [
                        new SemanticSymbol
                        {
                            Id = "unrelated-library-symbol",
                            Name = "LibraryService",
                            QualifiedName = "sample.second.LibraryService",
                            ContainerName = "sample.second",
                            ContainerKind = "Package",
                            Language = "Kotlin",
                            ProjectPath = Path.Combine(root, "unrelated-library"),
                            FilePath = Path.Combine(root, "unrelated-library", "LibraryService.kt"),
                            Origin = SemanticSymbolOrigin.Source
                        }
                    ]
                },
                new SemanticAnalysisRun
                {
                    RunId = "test-support-run",
                    Language = "Kotlin",
                    EngineId = "kotlin-k2-test-provider",
                    ProjectPath = Path.Combine(root, "test-support"),
                    Status = SemanticAnalysisStatus.Completed,
                    Symbols =
                    [
                        new SemanticSymbol
                        {
                            Id = "test-support-source-symbol",
                            Name = "TestSupport",
                            QualifiedName = "sample.test.Support",
                            ContainerName = "sample.test",
                            ContainerKind = "Package",
                            Language = "Kotlin",
                            ProjectPath = Path.Combine(root, "test-support"),
                            FilePath = Path.Combine(root, "test-support", "Support.kt"),
                            Origin = SemanticSymbolOrigin.Source
                        }
                    ]
                },
                new SemanticAnalysisRun
                {
                    RunId = "second-library-run",
                    Language = "Kotlin",
                    EngineId = "kotlin-k2-test-provider",
                    ProjectPath = secondLibraryPath,
                    Status = SemanticAnalysisStatus.Completed,
                    Symbols =
                    [
                        new SemanticSymbol
                        {
                            Id = "explicit-owner-symbol",
                            Name = "OwnerService",
                            QualifiedName = "sample.second.OwnerService",
                            ContainerName = "sample.second",
                            ContainerKind = "Package",
                            Language = "Kotlin",
                            ProjectPath = secondLibraryPath,
                            FilePath = Path.Combine(secondLibraryPath, "OwnerService.kt"),
                            Origin = SemanticSymbolOrigin.Source
                        },
                        new SemanticSymbol
                        {
                            Id = "shared-library-symbol",
                            Name = "LibraryService",
                            QualifiedName = "sample.second.LibraryService",
                            ContainerName = "sample.second",
                            ContainerKind = "Package",
                            Language = "Kotlin",
                            ProjectPath = secondLibraryPath,
                            FilePath = Path.Combine(secondLibraryPath, "LibraryService.kt"),
                            Origin = SemanticSymbolOrigin.Source
                        }
                    ]
                }
            ]
        };

        SemanticArchitectureComponentDetector.Analyze(context);

        var edge = Assert.Single(context.ProductionComponentDependencies);
        Assert.Equal("app", context.ProductionComponents
            .Single(component => component.Id == edge.SourceComponentId).BuildModuleName);
        Assert.Equal("second-library", context.ProductionComponents
            .Single(component => component.Id == edge.TargetComponentId).BuildModuleName);
        Assert.Equal(2, edge.RelationshipCount);
        Assert.Contains(edge.ContributingRelationships, reference =>
            reference.RelationshipId == "app-uses-explicit-owner");
        var testEdge = Assert.Single(context.TestComponentDependencies);
        Assert.Equal("test-support", context.TestComponents
            .Single(component => component.Id == testEdge.TargetComponentId).BuildModuleName);
        Assert.Equal(3, context.Dependencies.Count);
        Assert.All(context.Dependencies, dependency =>
            Assert.Equal("GradleProjectDependency", dependency.DependencyType));
    }

    [Fact]
    public void Does_not_guess_cross_module_target_when_project_scoped_symbol_id_is_ambiguous()
    {
        var root = Path.Combine(Path.GetTempPath(), $"semantic-ambiguous-target-{Guid.NewGuid():N}");
        var appPath = Path.Combine(root, "app");
        var firstLibraryPath = Path.Combine(root, "first-library");
        var secondLibraryPath = Path.Combine(root, "second-library");
        var context = new ProjectArchitectureContext
        {
            ProjectName = "multi-module",
            RootPath = root,
            Language = "Java",
            Modules =
            [
                new ProjectModuleContext { Name = "app", Path = appPath, Languages = ["Java"] },
                new ProjectModuleContext { Name = "first-library", Path = firstLibraryPath, Languages = ["Java"] },
                new ProjectModuleContext { Name = "second-library", Path = secondLibraryPath, Languages = ["Java"] }
            ],
            SemanticAnalysisRuns =
            [
                new SemanticAnalysisRun
                {
                    RunId = "app-run",
                    Language = "Java",
                    EngineId = "jdt-test-provider",
                    ProjectPath = appPath,
                    Status = SemanticAnalysisStatus.Completed,
                    Symbols =
                    [
                        new SemanticSymbol
                        {
                            Id = "app-service",
                            Name = "AppService",
                            QualifiedName = "sample.app.AppService",
                            ContainerName = "sample.app",
                            ContainerKind = "Package",
                            Language = "Java",
                            ProjectPath = appPath,
                            FilePath = Path.Combine(appPath, "AppService.java"),
                            Origin = SemanticSymbolOrigin.Source
                        }
                    ],
                    Relationships =
                    [
                        new SemanticRelationship
                        {
                            Id = "app-uses-ambiguous-library",
                            SourceSymbolId = "app-service",
                            TargetSymbolId = "shared-library-symbol",
                            Kind = SemanticRelationshipKind.References,
                            ResolutionStatus = SemanticResolutionStatus.Resolved
                        }
                    ]
                },
                new SemanticAnalysisRun
                {
                    RunId = "first-library-run",
                    Language = "Java",
                    EngineId = "jdt-test-provider",
                    ProjectPath = firstLibraryPath,
                    Status = SemanticAnalysisStatus.Completed,
                    Symbols =
                    [
                        new SemanticSymbol
                        {
                            Id = "shared-library-symbol",
                            Name = "LibraryService",
                            QualifiedName = "sample.first.LibraryService",
                            ContainerName = "sample.first",
                            ContainerKind = "Package",
                            Language = "Java",
                            ProjectPath = firstLibraryPath,
                            FilePath = Path.Combine(firstLibraryPath, "LibraryService.java"),
                            Origin = SemanticSymbolOrigin.Source
                        }
                    ]
                },
                new SemanticAnalysisRun
                {
                    RunId = "second-library-run",
                    Language = "Java",
                    EngineId = "jdt-test-provider",
                    ProjectPath = secondLibraryPath,
                    Status = SemanticAnalysisStatus.Completed,
                    Symbols =
                    [
                        new SemanticSymbol
                        {
                            Id = "shared-library-symbol",
                            Name = "LibraryService",
                            QualifiedName = "sample.second.LibraryService",
                            ContainerName = "sample.second",
                            ContainerKind = "Package",
                            Language = "Java",
                            ProjectPath = secondLibraryPath,
                            FilePath = Path.Combine(secondLibraryPath, "LibraryService.java"),
                            Origin = SemanticSymbolOrigin.Source
                        }
                    ]
                }
            ]
        };

        SemanticArchitectureComponentDetector.Analyze(context);

        Assert.Equal(3, context.ProductionComponents.Count);
        Assert.Empty(context.ProductionComponentDependencies);
        Assert.Empty(context.TestComponentDependencies);
    }

    [Fact]
    public void Rejects_cross_module_android_relationships_when_target_variant_identity_is_ambiguous()
    {
        var root = Path.Combine(Path.GetTempPath(), $"aegis-android-variant-edges-{Guid.NewGuid():N}");
        var appPath = Path.Combine(root, "app");
        var libraryPath = Path.Combine(root, "library");

        ProjectModuleContext CreateAndroidModule(string name, string path, string pluginId)
        {
            var debugRoot = Path.Combine(path, "src", "debug", "java");
            var releaseRoot = Path.Combine(path, "src", "release", "java");
            return new ProjectModuleContext
            {
                Name = name,
                Path = path,
                Languages = ["Kotlin"],
                GradleBuildModel = new GradleBuildModel
                {
                    Android = new GradleAndroidBuildModel
                    {
                        PluginId = pluginId,
                        ModuleKind = pluginId == "com.android.application" ? "Application" : "Library",
                        Variants =
                        [
                            new GradleAndroidVariant("debug", [], "debug"),
                            new GradleAndroidVariant("release", [], "release")
                        ],
                        SourceSets =
                        [
                            new GradleAndroidSourceSet
                            {
                                Name = "debug",
                                Ownership = ProjectSourceRootOwnership.Production,
                                JavaSourceDirectories = [debugRoot],
                                AppliesToVariants = ["debug"]
                            },
                            new GradleAndroidSourceSet
                            {
                                Name = "release",
                                Ownership = ProjectSourceRootOwnership.Production,
                                JavaSourceDirectories = [releaseRoot],
                                AppliesToVariants = ["release"]
                            }
                        ]
                    }
                }
            };
        }

        var app = CreateAndroidModule("app", appPath, "com.android.application");
        var library = CreateAndroidModule("library", libraryPath, "com.android.library");
        var context = new ProjectArchitectureContext
        {
            ProjectName = "android-multi-module",
            RootPath = root,
            Language = "Kotlin",
            Modules = [app, library],
            Dependencies =
            [
                new ArchitectureDependencyContext
                {
                    Source = "app",
                    SourceProjectPath = appPath,
                    Target = "library",
                    TargetProjectPath = libraryPath,
                    DependencyType = "GradleProjectDependency",
                    Scope = "Production"
                }
            ],
            SemanticAnalysisRuns =
            [
                new SemanticAnalysisRun
                {
                    RunId = "app-run",
                    Language = "Kotlin",
                    EngineId = "kotlin-test-provider",
                    ProjectPath = appPath,
                    Status = SemanticAnalysisStatus.Completed,
                    Symbols =
                    [
                        new SemanticSymbol
                        {
                            Id = "app-debug",
                            Name = "AppService",
                            QualifiedName = "sample.app.AppService",
                            ContainerName = "sample.app",
                            ContainerKind = "Package",
                            Language = "Kotlin",
                            ProjectPath = appPath,
                            FilePath = Path.Combine(appPath, "src", "debug", "java", "AppService.kt"),
                            Origin = SemanticSymbolOrigin.Source
                        },
                        new SemanticSymbol
                        {
                            Id = "app-release",
                            Name = "AppService",
                            QualifiedName = "sample.app.AppService",
                            ContainerName = "sample.app",
                            ContainerKind = "Package",
                            Language = "Kotlin",
                            ProjectPath = appPath,
                            FilePath = Path.Combine(appPath, "src", "release", "java", "AppService.kt"),
                            Origin = SemanticSymbolOrigin.Source
                        },
                        new SemanticSymbol
                        {
                            Id = "library-debug-external",
                            Name = "LibraryService",
                            QualifiedName = "sample.library.LibraryService",
                            Language = "Kotlin",
                            ProjectPath = appPath,
                            Origin = SemanticSymbolOrigin.External
                        },
                        new SemanticSymbol
                        {
                            Id = "library-release-external",
                            Name = "LibraryService",
                            QualifiedName = "sample.library.LibraryService",
                            Language = "Kotlin",
                            ProjectPath = appPath,
                            Origin = SemanticSymbolOrigin.External
                        }
                    ],
                    Relationships =
                    [
                        new SemanticRelationship
                        {
                            Id = "debug-to-debug",
                            SourceSymbolId = "app-debug",
                            TargetSymbolId = "library-debug-external",
                            Kind = SemanticRelationshipKind.Calls,
                            ResolutionStatus = SemanticResolutionStatus.Resolved
                        },
                        new SemanticRelationship
                        {
                            Id = "debug-to-release",
                            SourceSymbolId = "app-debug",
                            TargetSymbolId = "library-release-external",
                            Kind = SemanticRelationshipKind.Calls,
                            ResolutionStatus = SemanticResolutionStatus.Resolved
                        },
                        new SemanticRelationship
                        {
                            Id = "release-to-release",
                            SourceSymbolId = "app-release",
                            TargetSymbolId = "library-release-external",
                            Kind = SemanticRelationshipKind.Calls,
                            ResolutionStatus = SemanticResolutionStatus.Resolved
                        }
                    ]
                },
                new SemanticAnalysisRun
                {
                    RunId = "library-run",
                    Language = "Kotlin",
                    EngineId = "kotlin-test-provider",
                    ProjectPath = libraryPath,
                    Status = SemanticAnalysisStatus.Completed,
                    Symbols =
                    [
                        new SemanticSymbol
                        {
                            Id = "library-debug",
                            Name = "LibraryService",
                            QualifiedName = "sample.library.LibraryService",
                            ContainerName = "sample.library",
                            ContainerKind = "Package",
                            Language = "Kotlin",
                            ProjectPath = libraryPath,
                            FilePath = Path.Combine(libraryPath, "src", "debug", "java", "LibraryService.kt"),
                            Origin = SemanticSymbolOrigin.Source
                        },
                        new SemanticSymbol
                        {
                            Id = "library-release",
                            Name = "LibraryService",
                            QualifiedName = "sample.library.LibraryService",
                            ContainerName = "sample.library",
                            ContainerKind = "Package",
                            Language = "Kotlin",
                            ProjectPath = libraryPath,
                            FilePath = Path.Combine(libraryPath, "src", "release", "java", "LibraryService.kt"),
                            Origin = SemanticSymbolOrigin.Source
                        }
                    ]
                }
            ]
        };

        SemanticArchitectureComponentDetector.Analyze(context);

        // The external symbols carry a consumer project path and a qualified
        // name shared by both library variants. The current generic semantic
        // contract therefore cannot prove which target variant the compiler bound.
        // Reject all three relationships rather than infer target identity from
        // whichever variant happens to intersect the source variant.
        Assert.Empty(context.ProductionComponentDependencies);
        Assert.Empty(context.TestComponentDependencies);
    }

    [Fact]
    public void Projects_android_variants_and_keeps_instrumentation_relationships_out_of_production_graph()
    {
        var modulePath = Path.Combine(Path.GetTempPath(), $"aegis-android-projection-{Guid.NewGuid():N}");
        var mainRoot = Path.Combine(modulePath, "src", "main", "java");
        var androidTestRoot = Path.Combine(modulePath, "src", "androidTest", "java");
        var mainFile = Path.Combine(mainRoot, "sample", "application", "MainActivity.kt");
        var testFile = Path.Combine(androidTestRoot, "sample", "tests", "MainActivityTest.kt");
        var module = new ProjectModuleContext
        {
            Name = "app",
            Path = modulePath,
            Languages = ["Kotlin"],
            GradleBuildModel = new GradleBuildModel
            {
                Android = new GradleAndroidBuildModel
                {
                    PluginId = "com.android.application",
                    ModuleKind = "Application",
                    Variants = [new GradleAndroidVariant("debug", [], "debug"), new GradleAndroidVariant("release", [], "release")],
                    SourceSets =
                    [
                        new GradleAndroidSourceSet
                        {
                            Name = "main",
                            Ownership = ProjectSourceRootOwnership.Production,
                            JavaSourceDirectories = [mainRoot],
                            AppliesToVariants = ["debug", "release"]
                        },
                        new GradleAndroidSourceSet
                        {
                            Name = "androidTest",
                            Ownership = ProjectSourceRootOwnership.Test,
                            TestKind = GradleAndroidTestKind.Instrumentation,
                            JavaSourceDirectories = [androidTestRoot],
                            AppliesToVariants = ["debug", "release"]
                        }
                    ]
                }
            }
        };
        var context = new ProjectArchitectureContext
        {
            ProjectName = "android-sample",
            RootPath = modulePath,
            Language = "Kotlin",
            Modules = [module],
            SemanticAnalysisRuns =
            [
                new SemanticAnalysisRun
                {
                    RunId = "android-run",
                    Language = "Kotlin",
                    EngineId = "kotlin-k2-ir",
                    ProjectPath = modulePath,
                    Status = SemanticAnalysisStatus.Completed,
                    Symbols =
                    [
                        new SemanticSymbol
                        {
                            Id = "android-main",
                            Name = "MainActivity",
                            QualifiedName = "sample.application.MainActivity",
                            ContainerName = "sample.application",
                            ContainerKind = "Package",
                            Language = "Kotlin",
                            ProjectPath = modulePath,
                            FilePath = mainFile,
                            Origin = SemanticSymbolOrigin.Source
                        },
                        new SemanticSymbol
                        {
                            Id = "android-test",
                            Name = "MainActivityTest",
                            QualifiedName = "sample.tests.MainActivityTest",
                            ContainerName = "sample.tests",
                            ContainerKind = "Package",
                            Language = "Kotlin",
                            ProjectPath = modulePath,
                            FilePath = testFile,
                            Origin = SemanticSymbolOrigin.Source
                        }
                    ],
                    Relationships =
                    [
                        new SemanticRelationship
                        {
                            Id = "instrumentation-uses-app",
                            SourceSymbolId = "android-test",
                            TargetSymbolId = "android-main",
                            Kind = SemanticRelationshipKind.Calls,
                            ResolutionStatus = SemanticResolutionStatus.Resolved
                        }
                    ]
                }
            ]
        };

        SemanticArchitectureComponentDetector.Analyze(context);

        var production = Assert.Single(context.ProductionComponents);
        Assert.Equal(["debug", "release"], production.AndroidVariants);
        Assert.Equal(["main"], production.AndroidSourceSets);
        Assert.Equal("Application", production.AndroidModuleKind);
        Assert.Empty(context.ProductionComponentDependencies);
        var testEdge = Assert.Single(context.TestComponentDependencies);
        Assert.Equal("Test", testEdge.Scope);
        Assert.Equal(["debug", "release"], testEdge.AndroidVariants);
        Assert.Equal(["androidTest", "main"], testEdge.AndroidSourceSets);
        Assert.Equal(["Instrumentation"], testEdge.AndroidTestKinds);
        Assert.Empty(context.ProductionComponentDependencies);
    }

    [Fact]
    public void Indexes_relationships_without_provider_ids_for_exact_traceability()
    {
        var projectPath = Path.Combine(Path.GetTempPath(), $"aegis-unreferenced-graph-{Guid.NewGuid():N}");
        var context = new ProjectArchitectureContext
        {
            ProjectName = "sample-java",
            RootPath = projectPath,
            Language = "Java",
            SemanticAnalysisRuns =
            [
                new SemanticAnalysisRun
                {
                    RunId = "java-run",
                    Language = "Java",
                    EngineId = "jdt-test-provider",
                    ProjectPath = projectPath,
                    Status = SemanticAnalysisStatus.Completed,
                    Symbols =
                    [
                        new SemanticSymbol
                        {
                            Id = "source-type",
                            Name = "OrderService",
                            QualifiedName = "sample.application.OrderService",
                            ContainerName = "sample.application",
                            ContainerKind = "Package",
                            Language = "Java",
                            ProjectPath = projectPath,
                            FilePath = Path.Combine(projectPath, "OrderService.java"),
                            Origin = SemanticSymbolOrigin.Source
                        },
                        new SemanticSymbol
                        {
                            Id = "target-type",
                            Name = "Order",
                            QualifiedName = "sample.domain.Order",
                            ContainerName = "sample.domain",
                            ContainerKind = "Package",
                            Language = "Java",
                            ProjectPath = projectPath,
                            FilePath = Path.Combine(projectPath, "Order.java"),
                            Origin = SemanticSymbolOrigin.Source
                        }
                    ],
                    Relationships =
                    [
                        new SemanticRelationship
                        {
                            SourceSymbolId = "source-type",
                            TargetSymbolId = "target-type",
                            Kind = SemanticRelationshipKind.References,
                            ResolutionStatus = SemanticResolutionStatus.Resolved
                        }
                    ]
                }
            ]
        };

        SemanticArchitectureComponentDetector.Analyze(context);

        var edge = Assert.Single(context.ProductionComponentDependencies);
        Assert.Equal(1, edge.RelationshipCount);
        var relationshipReference = Assert.Single(edge.ContributingRelationships);
        Assert.Equal("java-run", relationshipReference.RunId);
        Assert.Equal(string.Empty, relationshipReference.RelationshipId);
        Assert.Equal(0, relationshipReference.RunIndex);
        Assert.Equal(0, relationshipReference.RelationshipIndex);
        Assert.Equal(1, edge.UnreferencedRelationshipCount);
    }

    [Fact]
    public void Uses_csharp_build_projects_as_architectural_components_instead_of_namespaces()
    {
        var root = Path.Combine(Path.GetTempPath(), $"aegis-csharp-graph-{Guid.NewGuid():N}");
        var apiPath = Path.Combine(root, "src", "Api");
        var domainPath = Path.Combine(root, "src", "Domain");
        var apiFile = Path.Combine(apiPath, "OrderService.cs");
        var domainFile = Path.Combine(domainPath, "Order.cs");
        var context = new ProjectArchitectureContext
        {
            ProjectName = "Sample",
            RootPath = root,
            Language = "C#",
            Modules =
            [
                new ProjectModuleContext { Name = "Api", Path = apiPath, Languages = ["C#"] },
                new ProjectModuleContext { Name = "Domain", Path = domainPath, Languages = ["C#"] }
            ],
            SemanticAnalysisRuns =
            [
                new SemanticAnalysisRun
                {
                    RunId = "api-run",
                    Language = "C#",
                    EngineId = "roslyn-test-provider",
                    ProjectPath = apiPath,
                    Status = SemanticAnalysisStatus.Completed,
                    Symbols =
                    [
                        new SemanticSymbol
                        {
                            Id = "api-service",
                            Name = "OrderService",
                            QualifiedName = "Sample.Api.OrderService",
                            ContainerName = "Sample.Api",
                            ContainerKind = "Namespace",
                            Language = "C#",
                            ProjectPath = apiPath,
                            FilePath = apiFile,
                            Origin = SemanticSymbolOrigin.Source
                        }
                    ],
                    Relationships =
                    [
                        new SemanticRelationship
                        {
                            Id = "api-uses-domain",
                            SourceSymbolId = "api-service",
                            TargetSymbolId = "domain-order",
                            Kind = SemanticRelationshipKind.References,
                            ResolutionStatus = SemanticResolutionStatus.Resolved,
                            Provenance =
                            [
                                new SemanticEvidenceProvenance
                                {
                                    AnalyzerId = "roslyn-test-provider",
                                    Source = SemanticEvidenceSource.Compiler,
                                    FilePath = apiFile,
                                    Confidence = 1.0
                                }
                            ]
                        }
                    ]
                },
                new SemanticAnalysisRun
                {
                    RunId = "domain-run",
                    Language = "C#",
                    EngineId = "roslyn-test-provider",
                    ProjectPath = domainPath,
                    Status = SemanticAnalysisStatus.Completed,
                    Symbols =
                    [
                        new SemanticSymbol
                        {
                            Id = "domain-order",
                            Name = "Order",
                            QualifiedName = "Sample.Domain.Order",
                            ContainerName = "Sample.Domain",
                            ContainerKind = "Namespace",
                            Language = "C#",
                            ProjectPath = domainPath,
                            FilePath = domainFile,
                            Origin = SemanticSymbolOrigin.Source
                        }
                    ]
                }
            ]
        };

        SemanticArchitectureComponentDetector.Analyze(context);

        Assert.Equal(2, context.ProductionComponents.Count);
        Assert.All(context.ProductionComponents, component =>
            Assert.Equal("Project", component.ComponentKind));
        Assert.Contains(context.ProductionComponents, component =>
            component.BuildModuleName == "Api" && component.QualifiedName == "Api");
        Assert.Contains(context.ProductionComponents, component =>
            component.BuildModuleName == "Domain" && component.QualifiedName == "Domain");

        var edge = Assert.Single(context.ProductionComponentDependencies);
        Assert.Equal(1, edge.RelationshipCount);
        Assert.Equal("Api", context.ProductionComponents
            .Single(component => component.Id == edge.SourceComponentId).BuildModuleName);
        Assert.Equal("Domain", context.ProductionComponents
            .Single(component => component.Id == edge.TargetComponentId).BuildModuleName);
    }

    [Fact]
    public void Preserves_java_and_csharp_component_graphs_when_symbol_ids_overlap()
    {
        var root = Path.Combine(Path.GetTempPath(), $"aegis-polyglot-identity-{Guid.NewGuid():N}");
        var javaApplicationFile = Path.Combine(root, "java", "src", "Application.java");
        var javaDomainFile = Path.Combine(root, "java", "src", "Order.java");
        var csharpApplicationFile = Path.Combine(root, "dotnet", "Application.cs");
        var csharpDomainFile = Path.Combine(root, "dotnet", "Order.cs");

        var context = new ProjectArchitectureContext
        {
            ProjectName = "polyglot",
            RootPath = root,
            Language = "Multi-Language",
            Modules =
            [
                new ProjectModuleContext
                {
                    Name = "polyglot",
                    Path = root,
                    Languages = ["Java", "C#"]
                }
            ],
            SemanticAnalysisRuns =
            [
                CreateRun("java-run", "Java", "eclipse-jdt", javaApplicationFile, javaDomainFile,
                    "sample.application.Application", "sample.domain.Order"),
                CreateRun("csharp-run", "C#", "roslyn-test-provider", csharpApplicationFile, csharpDomainFile,
                    "Sample.Application.Application", "Sample.Domain.Order")
            ]
        };

        SemanticArchitectureComponentDetector.Analyze(context);

        Assert.Equal(3, context.ProductionComponents.Count);
        Assert.Single(context.ProductionComponentDependencies);
        Assert.Single(context.ArchitectureComponentInternalDependencies);

        var javaEdge = Assert.Single(context.ProductionComponentDependencies);
        var javaSource = context.ProductionComponents.Single(component => component.Id == javaEdge.SourceComponentId);
        var javaTarget = context.ProductionComponents.Single(component => component.Id == javaEdge.TargetComponentId);

        Assert.Equal("Java", javaSource.Language);
        Assert.Equal("Java", javaTarget.Language);
        Assert.Equal(1, javaEdge.RelationshipCount);
        Assert.Single(javaEdge.ContributingRelationships);

        var csharpInternalEdge = Assert.Single(context.ArchitectureComponentInternalDependencies);
        var csharpComponent = Assert.Single(context.ProductionComponents, component =>
            component.Id == csharpInternalEdge.SourceComponentId);

        Assert.Equal("C#", csharpComponent.Language);
        Assert.Equal(csharpComponent.Id, csharpInternalEdge.TargetComponentId);
        Assert.Equal(1, csharpInternalEdge.RelationshipCount);
        Assert.Single(csharpInternalEdge.ContributingRelationships);

        SemanticAnalysisRun CreateRun(
            string runId,
            string language,
            string engineId,
            string applicationFile,
            string domainFile,
            string applicationQualifiedName,
            string domainQualifiedName)
        {
            var applicationContainer = applicationQualifiedName[..applicationQualifiedName.LastIndexOf('.')];
            var domainContainer = domainQualifiedName[..domainQualifiedName.LastIndexOf('.')];

            return new SemanticAnalysisRun
            {
                RunId = runId,
                Language = language,
                EngineId = engineId,
                ProjectPath = root,
                Status = SemanticAnalysisStatus.Completed,
                Symbols =
                [
                    new SemanticSymbol
                    {
                        Id = "application-symbol",
                        Name = "Application",
                        QualifiedName = applicationQualifiedName,
                        ContainerName = applicationContainer,
                        ContainerKind = language == "Java" ? "Package" : "Namespace",
                        Language = language,
                        ProjectPath = root,
                        FilePath = applicationFile,
                        Origin = SemanticSymbolOrigin.Source
                    },
                    new SemanticSymbol
                    {
                        Id = "domain-symbol",
                        Name = "Order",
                        QualifiedName = domainQualifiedName,
                        ContainerName = domainContainer,
                        ContainerKind = language == "Java" ? "Package" : "Namespace",
                        Language = language,
                        ProjectPath = root,
                        FilePath = domainFile,
                        Origin = SemanticSymbolOrigin.Source
                    }
                ],
                Relationships =
                [
                    new SemanticRelationship
                    {
                        Id = $"{runId}-application-uses-domain",
                        SourceSymbolId = "application-symbol",
                        TargetSymbolId = "domain-symbol",
                        Kind = SemanticRelationshipKind.References,
                        ResolutionStatus = SemanticResolutionStatus.Resolved
                    }
                ]
            };
        }
    }

    [Fact]
    public void Csharp_project_component_uses_directory_identity_when_project_ownership_is_ambiguous()
    {
        const string modulePath = "/workspace/src/Shared";
        var context = new ProjectArchitectureContext
        {
            RootPath = "/workspace",
            Language = "C#",
            Modules =
            [
                new ProjectModuleContext
                {
                    Name = "PrimaryProject",
                    Path = modulePath,
                    ProjectFile = Path.Combine(modulePath, "PrimaryProject.csproj"),
                    ProjectFiles =
                    [
                        Path.Combine(modulePath, "PrimaryProject.csproj"),
                        Path.Combine(modulePath, "SecondaryProject.csproj")
                    ],
                    Languages = ["C#"]
                }
            ],
            SemanticAnalysisRuns =
            [
                new SemanticAnalysisRun
                {
                    RunId = "ambiguous-project-run",
                    Language = "C#",
                    EngineId = "roslyn-test-provider",
                    ProjectPath = modulePath,
                    Status = SemanticAnalysisStatus.Completed,
                    Symbols =
                    [
                        new SemanticSymbol
                        {
                            Id = "project-symbol",
                            Name = "PrimaryProject",
                            QualifiedName = "PrimaryProject",
                            ContainerName = "PrimaryProject",
                            ContainerKind = "Project",
                            Language = "C#",
                            ProjectPath = modulePath,
                            FilePath = Path.Combine(modulePath, "Shared.cs"),
                            Origin = SemanticSymbolOrigin.Source
                        }
                    ]
                }
            ]
        };

        SemanticArchitectureComponentDetector.Analyze(context);

        var component = Assert.Single(context.ArchitectureComponents);
        Assert.Equal("Shared", component.Name);
        Assert.Equal("Shared", component.QualifiedName);
        Assert.Equal("Shared", component.BuildModuleName);
    }

    private sealed class PartialPackageGraphAdapter(string applicationFile, string domainFile)
        : ISemanticAnalysisAdapter
    {
        public string AdapterId => "eclipse-jdt";

        public string Language => "Java";

        public IReadOnlyCollection<string> SupportedCapabilities => ["symbols", "relationships"];

        public bool CanAnalyze(SemanticAnalysisRequest request) => true;

        public ValueTask<SemanticAnalysisRun> AnalyzeAsync(
            SemanticAnalysisRequest request,
            CancellationToken cancellationToken = default)
        {
            var symbols = new[]
            {
                new SemanticSymbol
                {
                    Id = "application-type",
                    Name = "OrderService",
                    QualifiedName = "sample.application.OrderService",
                    ContainerName = "sample.application",
                    ContainerKind = "Package",
                    Language = "Java",
                    ProjectPath = request.ProjectPath,
                    FilePath = applicationFile,
                    Origin = SemanticSymbolOrigin.Source
                },
                new SemanticSymbol
                {
                    Id = "domain-type",
                    Name = "Order",
                    QualifiedName = "sample.domain.Order",
                    ContainerName = "sample.domain",
                    ContainerKind = "Package",
                    Language = "Java",
                    ProjectPath = request.ProjectPath,
                    FilePath = domainFile,
                    Origin = SemanticSymbolOrigin.Source
                }
            };

            return ValueTask.FromResult(new SemanticAnalysisRun
            {
                RunId = Guid.NewGuid().ToString("N"),
                Language = "Java",
                EngineId = AdapterId,
                EngineVersion = "3.47.0",
                ProjectPath = request.ProjectPath,
                Status = SemanticAnalysisStatus.PartiallyCompleted,
                AnalyzedFileCount = 2,
                Symbols = [.. symbols],
                Relationships =
                [
                    new SemanticRelationship
                    {
                        Id = "application-uses-domain",
                        SourceSymbolId = "application-type",
                        TargetSymbolId = "domain-type",
                        Kind = SemanticRelationshipKind.References,
                        ResolutionStatus = SemanticResolutionStatus.Resolved,
                        Provenance =
                        [
                            new SemanticEvidenceProvenance
                            {
                                AnalyzerId = AdapterId,
                                Source = SemanticEvidenceSource.Compiler,
                                FilePath = applicationFile,
                                Confidence = 1.0
                            }
                        ]
                    }
                ]
            });
        }
    }

    private sealed class EmptyClasspathResolver : IJvmClasspathResolver
    {
        public JvmClasspathResolution Resolve(
            ProjectModuleContext module,
            IReadOnlyCollection<ProjectModuleContext> projectModules,
            bool includeTestCode) =>
            new([], [], false, true);
    }
}
