using Aegis.Architecture.Analysis.Semantics;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class JavaSemanticAnalysisEndToEndTests
{
    [RequiresJavaWorkerPackage]
    [Trait("Category", "Integration")]
    public async Task Packaged_jdt_worker_produces_semantic_evidence_through_the_production_orchestrator()
    {
        var packageRoot = Path.GetFullPath(
            Environment.GetEnvironmentVariable("AEGIS_JAVA_WORKER_PACKAGE")!);
        var javaExecutable = Path.Combine(
            packageRoot,
            "runtime",
            "bin",
            OperatingSystem.IsWindows() ? "java.exe" : "java");
        var workerClasses = Path.Combine(packageRoot, "worker", "classes");
        var workerLibraries = Path.Combine(packageRoot, "worker", "lib");

        Assert.True(File.Exists(javaExecutable), $"Private Java runtime not found: {javaExecutable}");
        Assert.True(
            File.Exists(Path.Combine(workerClasses, "org", "aegis", "worker", "WorkerMain.class")),
            "Packaged Java worker classes were not found.");
        Assert.True(
            File.Exists(Path.Combine(workerLibraries, "org.eclipse.jdt.core-3.47.0.jar")),
            "Packaged Eclipse JDT dependency was not found.");

        var workspace = Path.Combine(Path.GetTempPath(), $"aegis-jdt-e2e-{Guid.NewGuid():N}");
        var sourceRoot = Path.Combine(workspace, "src", "main", "java");
        var domainRoot = Path.Combine(sourceRoot, "sample", "domain");
        var applicationRoot = Path.Combine(sourceRoot, "sample", "application");
        var isolatedPackageRoot = Path.Combine(applicationRoot, "internal");
        Directory.CreateDirectory(domainRoot);
        Directory.CreateDirectory(applicationRoot);
        Directory.CreateDirectory(isolatedPackageRoot);

        await File.WriteAllTextAsync(
            Path.Combine(domainRoot, "Order.java"),
            """
            package sample.domain;

            public record Order(String id) {}
            """);
        await File.WriteAllTextAsync(
            Path.Combine(domainRoot, "OrderRepository.java"),
            """
            package sample.domain;

            public interface OrderRepository<T>
            {
                Order findById(String id);
            }
            """);
        await File.WriteAllTextAsync(
            Path.Combine(isolatedPackageRoot, "package-info.java"),
            "package sample.application.internal;");

        await File.WriteAllTextAsync(
            Path.Combine(applicationRoot, "OrderService.java"),
            """
            package sample.application;

            import java.util.Map;
            import sample.domain.Order;
            import sample.domain.OrderRepository;

            public final class OrderService
            {
                private final OrderRepository<Order> repository;
                private Map<?, Order> unresolvedMap;

                public OrderService(OrderRepository<Order> repository)
                {
                    this.repository = repository;
                }

                public Order find(String id)
                {
                    repository.findById(id);
                    return repository.findById(id);
                }
            }
            """);

        try
        {
            var module = new ProjectModuleContext
            {
                Name = "sample",
                Path = workspace,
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
                ProjectName = "jdt-end-to-end",
                RootPath = workspace,
                Language = "Java",
                Modules = [module]
            };

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddJavaSemanticAnalysis();
            services.Configure<JavaWorkerOptions>(options =>
            {
                options.JavaExecutablePath = javaExecutable;
                options.WorkerClassesDirectory = workerClasses;
                options.WorkerLibrariesDirectory = workerLibraries;
                options.SourceLevel = "21";
            });

            await using (var provider = services.BuildServiceProvider())
            {
                // Exercise the same provider-neutral semantic pipeline used by
                // AegisArchitectureAnalyzer. The Java orchestrator produces raw
                // JDT evidence; the pipeline projects that evidence into the
                // language-native architectural component graph.
                var pipeline = provider.GetRequiredService<SemanticAnalysisPipeline>();
                await pipeline.AnalyzeAsync(context);

                var run = Assert.Single(context.SemanticAnalysisRuns);
                Assert.Equal("eclipse-jdt", run.EngineId);
                Assert.Equal("3.47.0", run.EngineVersion);
                Assert.Equal(SemanticAnalysisStatus.Completed, run.Status);
                Assert.Equal(4, run.AnalyzedFileCount);
                Assert.NotEmpty(run.Symbols);
                Assert.NotEmpty(run.Relationships);
                Assert.DoesNotContain(run.Diagnostics, diagnostic => diagnostic.AffectsCoverage);

                var orderRepository = Assert.Single(run.Symbols, symbol =>
                    symbol.Name == "OrderRepository");
                var orderServiceFind = Assert.Single(run.Symbols, symbol =>
                    symbol.Name == "find" && symbol.ContainingSymbolId != null);
                var repositoryFindById = Assert.Single(run.Symbols, symbol =>
                    symbol.Name == "findById");
                var repositoryCalls = run.Relationships
                    .Where(relationship =>
                        relationship.Kind == SemanticRelationshipKind.Calls
                        && relationship.SourceSymbolId == orderServiceFind.Id
                        && relationship.TargetSymbolId == repositoryFindById.Id)
                    .ToArray();
                Assert.Equal(2, repositoryCalls.Length);
                Assert.All(repositoryCalls, relationship =>
                    Assert.Equal(orderRepository.Id, relationship.ReceiverTypeSymbolId));
                Assert.All(repositoryCalls, relationship =>
                {
                    Assert.NotNull(relationship.ReceiverTypeIdentity);
                    Assert.Equal(SemanticTypeIdentityKind.NamedType, relationship.ReceiverTypeIdentity!.Kind);
                    Assert.Equal("sample.domain.OrderRepository", relationship.ReceiverTypeIdentity.DefinitionName);
                    Assert.Equal(1, relationship.ReceiverTypeIdentity.GenericArity);
                    var argument = Assert.Single(relationship.ReceiverTypeIdentity.TypeArguments);
                    Assert.Equal(SemanticTypeIdentityKind.NamedType, argument.Kind);
                    Assert.Equal("sample.domain.Order", argument.DefinitionName);
                    Assert.Equal(SemanticEvidenceResolutionStatus.Resolved, argument.ResolutionStatus);
                    Assert.Equal(SemanticEvidenceResolutionStatus.Resolved, relationship.ReceiverTypeIdentity.ResolutionStatus);
                });

                var mapIdentity = Assert.Single(run.Relationships, relationship =>
                    relationship.TargetTypeIdentity?.DefinitionName == "java.util.Map").TargetTypeIdentity!;
                Assert.Equal(SemanticEvidenceResolutionStatus.Unavailable, mapIdentity.ResolutionStatus);
                var mapArguments = mapIdentity.TypeArguments.ToArray();
                Assert.Equal(2, mapArguments.Length);
                Assert.Equal(SemanticTypeIdentityKind.Unknown, mapArguments[0].Kind);
                Assert.Equal(SemanticEvidenceResolutionStatus.Unavailable, mapArguments[0].ResolutionStatus);
                Assert.Equal(SemanticTypeIdentityKind.NamedType, mapArguments[1].Kind);
                Assert.Equal("sample.domain.Order", mapArguments[1].DefinitionName);
                Assert.Equal(SemanticEvidenceResolutionStatus.Resolved, mapArguments[1].ResolutionStatus);

                Assert.Equal(2, repositoryCalls.SelectMany(relationship => relationship.Provenance)
                    .Select(provenance => (provenance.StartLine, provenance.StartColumn))
                    .Distinct()
                    .Count());

                Assert.Equal(3, context.ArchitectureComponents.Count);
                Assert.Contains(context.ArchitectureComponents, component =>
                    component.QualifiedName == "sample.application.internal"
                    && component.ComponentKind == "Package"
                    && component.ProductionSymbolCount == 1);

                var applicationMembership = context.ArchitecturalComponentMemberships
                    .Single(membership => membership.CodeComponentId == context.ArchitectureComponents
                        .Single(component => component.QualifiedName == "sample.application").Id);
                var domainMembership = context.ArchitecturalComponentMemberships
                    .Single(membership => membership.CodeComponentId == context.ArchitectureComponents
                        .Single(component => component.QualifiedName == "sample.domain").Id);
                Assert.Equal("Business", context.ArchitecturalComponents
                    .Single(component => component.Id == applicationMembership.ArchitecturalComponentId).Role);
                Assert.Equal("Domain", context.ArchitecturalComponents
                    .Single(component => component.Id == domainMembership.ArchitecturalComponentId).Role);
                Assert.NotEqual(applicationMembership.ArchitecturalComponentId, domainMembership.ArchitecturalComponentId);
                var internalPackageMembership = context.ArchitecturalComponentMemberships
                    .Single(membership => membership.CodeComponentId == context.ArchitectureComponents
                        .Single(component => component.QualifiedName == "sample.application.internal").Id);
                Assert.Equal("Business", context.ArchitecturalComponents
                    .Single(component => component.Id == internalPackageMembership.ArchitecturalComponentId).Role);
                var packageDependency = Assert.Single(context.ProductionComponentDependencies);
                Assert.Equal("sample.application", context.ArchitectureComponents
                    .Single(component => component.Id == packageDependency.SourceComponentId).QualifiedName);
                Assert.Equal("sample.domain", context.ArchitectureComponents
                    .Single(component => component.Id == packageDependency.TargetComponentId).QualifiedName);
                Assert.True(packageDependency.RelationshipCount > 0);
                Assert.Empty(context.TestComponentDependencies);

                var graphNodes = context.ArchitectureGraphProjection!.Nodes
                    .ToDictionary(node => node.Id, StringComparer.Ordinal);
                var applicationPackageNode = Assert.Single(
                    graphNodes.Values,
                    node => node.Kind == ArchitectureGraphNodeKind.CodeComponent
                        && node.Name == "sample.application"
                        && node.ComponentKind == "Package");
                var domainPackageNode = Assert.Single(
                    graphNodes.Values,
                    node => node.Kind == ArchitectureGraphNodeKind.CodeComponent
                        && node.Name == "sample.domain"
                        && node.ComponentKind == "Package");
                var semanticGraphEdge = Assert.Single(
                    context.ArchitectureGraphProjection.Edges,
                    edge => edge.Domain == ArchitectureGraphEdgeDomain.NativeSemantic
                        && edge.SourceNodeId == applicationPackageNode.Id
                        && edge.TargetNodeId == domainPackageNode.Id);
                Assert.Equal("sample.application", graphNodes[semanticGraphEdge.SourceNodeId].Name);
                Assert.Equal("sample.domain", graphNodes[semanticGraphEdge.TargetNodeId].Name);
                Assert.Equal("Package", graphNodes[semanticGraphEdge.SourceNodeId].ComponentKind);
                Assert.Equal("Package", graphNodes[semanticGraphEdge.TargetNodeId].ComponentKind);
                Assert.NotEmpty(semanticGraphEdge.Evidence);
                Assert.False(string.IsNullOrWhiteSpace(semanticGraphEdge.ProviderRelationshipKind));
                Assert.NotEqual("SemanticComponentDependency", semanticGraphEdge.ProviderRelationshipKind);
                Assert.DoesNotContain(
                    context.ArchitectureGraphProjection.Edges,
                    edge => edge.Domain == ArchitectureGraphEdgeDomain.NativeSemantic
                        && edge.SourceNodeId == edge.TargetNodeId
                        && graphNodes[edge.SourceNodeId].Kind == ArchitectureGraphNodeKind.CodeComponent
                        && graphNodes[edge.SourceNodeId].ComponentKind == "Package");
            }
        }
        finally
        {
            Directory.Delete(workspace, recursive: true);
        }
    }
}
