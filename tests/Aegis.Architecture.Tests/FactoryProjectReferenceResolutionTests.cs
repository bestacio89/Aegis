using Aegis.Architecture.Evaluators.DesignPatterns;
using Aegis.Shared.Architecture.Models;
using Aegis.Shared.Architecture.Models.Policies;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class FactoryProjectReferenceResolutionTests
{
    [Fact]
    public async Task FactoryEvaluator_resolves_abstraction_through_transitive_production_project_references()
    {
        using var project = new TemporaryProject();
        var contractsPath = project.CreateModule("Contracts");
        var applicationPath = project.CreateModule("Application");
        var factoriesPath = project.CreateModule("Factories");

        project.Write("Contracts/IOrderFactory.cs", """
            namespace Sample.Contracts;

            public partial interface IOrderFactory
            {
                Order Create();
            }
            """);
        project.Write("Contracts/IOrderFactory.Partial.cs", """
            namespace Sample.Contracts;

            public partial interface IOrderFactory
            {
                string GetCategory();
            }
            """);
        project.Write("Factories/OrderFactory.cs", """
            namespace Sample.Factories;

            public sealed class OrderFactory : Sample.Contracts.IOrderFactory
            {
                public Order Create() => new Order();
            }
            """);

        var context = project.CreateContext(
            ("Factories", factoriesPath, false),
            ("Application", applicationPath, false),
            ("Contracts", contractsPath, false));
        context.Dependencies =
        [
            project.ProjectReference("Factories", factoriesPath, "Application", applicationPath),
            project.ProjectReference("Application", applicationPath, "Contracts", contractsPath)
        ];

        var results = await Evaluate(project, context);
        var factory = Assert.Single(results, result =>
            result.Metadata.GetValueOrDefault("FactoryName") == "OrderFactory");

        Assert.Equal("Resolved", factory.Metadata["AbstractionResolutionStatus"]);
        Assert.Equal("true", factory.Metadata["ExpectedInterfaceFound"]);
        Assert.Equal(1, factory.Metrics["AbstractionScore"]);
        Assert.Contains("IOrderFactory", factory.Metadata["Evidence.AbstractionScore"]);
    }

    [Fact]
    public async Task FactoryEvaluator_withholds_abstraction_metrics_for_unreachable_contracts()
    {
        using var project = new TemporaryProject();
        var contractsPath = project.CreateModule("Contracts");
        var factoriesPath = project.CreateModule("Factories");

        project.Write("Contracts/IOrderFactory.cs", """
            namespace Sample.Contracts;
            public interface IOrderFactory { Order Create(); }
            """);
        project.Write("Factories/OrderFactory.cs", """
            public sealed class OrderFactory : IOrderFactory
            {
                public Order Create() => new Order();
            }
            """);

        var context = project.CreateContext(
            ("Contracts", contractsPath, false),
            ("Factories", factoriesPath, false));

        var results = await Evaluate(project, context);
        var factory = Assert.Single(results, result =>
            result.Metadata.GetValueOrDefault("FactoryName") == "OrderFactory");

        Assert.Equal(
            "DeclaredInUnreachableProject",
            factory.Metadata["AbstractionResolutionStatus"]);
        Assert.False(factory.Metrics.ContainsKey("AbstractionScore"));
        Assert.False(factory.Metrics.ContainsKey("FactoryComplianceScore"));
        Assert.Equal("false", factory.Metadata["AnalysisComplete"]);
    }

    [Fact]
    public async Task FactoryEvaluator_keeps_explicit_external_abstraction_references_unresolved()
    {
        using var project = new TemporaryProject();
        var factoriesPath = project.CreateModule("Factories");

        project.Write("Factories/OrderFactory.cs", """
            public sealed class OrderFactory : External.Contracts.IOrderFactory
            {
                public Order Create() => new Order();
            }
            """);

        var context = project.CreateContext(
            ("Factories", factoriesPath, false));

        var results = await Evaluate(project, context);
        var factory = Assert.Single(results, result =>
            result.Metadata.GetValueOrDefault("FactoryName") == "OrderFactory");

        Assert.Equal("Unresolved", factory.Metadata["AbstractionResolutionStatus"]);
        Assert.False(factory.Metrics.ContainsKey("AbstractionScore"));
        Assert.False(factory.Metrics.ContainsKey("FactoryComplianceScore"));
        Assert.Equal("Unknown", factory.Metadata["ExpectedInterfaceDeclarationStatus"]);
    }

    [Fact]
    public async Task FactoryEvaluator_withholds_abstraction_metrics_when_reachable_declarations_are_ambiguous()
    {
        using var project = new TemporaryProject();
        var contractsAPath = project.CreateModule("ContractsA");
        var contractsBPath = project.CreateModule("ContractsB");
        var applicationPath = project.CreateModule("Application");
        var factoriesPath = project.CreateModule("Factories");

        project.Write("ContractsA/IOrderFactory.cs", """
            namespace Sample.ContractsA;
            public interface IOrderFactory { }
            """);
        project.Write("ContractsB/IOrderFactory.cs", """
            namespace Sample.ContractsB;
            public interface IOrderFactory { }
            """);
        project.Write("Factories/OrderFactory.cs", """
            public sealed class OrderFactory : IOrderFactory
            {
                public Order Create() => new Order();
            }
            """);

        var context = project.CreateContext(
            ("ContractsA", contractsAPath, false),
            ("ContractsB", contractsBPath, false),
            ("Application", applicationPath, false),
            ("Factories", factoriesPath, false));
        context.Dependencies =
        [
            project.ProjectReference("Factories", factoriesPath, "Application", applicationPath),
            project.ProjectReference("Application", applicationPath, "ContractsA", contractsAPath),
            project.ProjectReference("Application", applicationPath, "ContractsB", contractsBPath)
        ];

        var results = await Evaluate(project, context);
        var factory = Assert.Single(results, result =>
            result.Metadata.GetValueOrDefault("FactoryName") == "OrderFactory");

        Assert.Equal("Ambiguous", factory.Metadata["AbstractionResolutionStatus"]);
        Assert.False(factory.Metrics.ContainsKey("AbstractionScore"));
        Assert.False(factory.Metrics.ContainsKey("FactoryComplianceScore"));
    }

    [Fact]
    public async Task FactoryEvaluator_does_not_treat_generic_constraints_as_interface_implementation()
    {
        using var project = new TemporaryProject();
        var contractsPath = project.CreateModule("Contracts");
        var factoriesPath = project.CreateModule("Factories");

        project.Write("Contracts/IOrderFactory.cs", """
            public interface IOrderFactory { }
            """);
        project.Write("Contracts/IInvoiceFactory.cs", """
            public interface IInvoiceFactory { }
            public class FactoryWrapper<T> { }
            """);
        project.Write("Factories/OrderFactory.cs", """
            public sealed class OrderFactory<T> where T : IOrderFactory
            {
                public Order Create() => new Order();
            }
            """);
        project.Write("Factories/InvoiceFactory.cs", """
            public sealed class InvoiceFactory : FactoryWrapper<IInvoiceFactory>
            {
                public Invoice Create() => new Invoice();
            }
            """);

        var context = project.CreateContext(
            ("Contracts", contractsPath, false),
            ("Factories", factoriesPath, false));
        context.Dependencies =
        [
            project.ProjectReference("Factories", factoriesPath, "Contracts", contractsPath)
        ];

        var results = await Evaluate(project, context);
        var factory = Assert.Single(results, result =>
            result.Metadata.GetValueOrDefault("FactoryName") == "OrderFactory");
        var invoiceFactory = Assert.Single(results, result =>
            result.Metadata.GetValueOrDefault("FactoryName") == "InvoiceFactory");

        Assert.Equal("NoImplementationRelationship", factory.Metadata["AbstractionResolutionStatus"]);
        Assert.Equal(0, factory.Metrics["AbstractionScore"]);
        Assert.Equal("NoImplementationRelationship", invoiceFactory.Metadata["AbstractionResolutionStatus"]);
        Assert.Equal(0, invoiceFactory.Metrics["AbstractionScore"]);
    }

    [Fact]
    public async Task FactoryEvaluator_does_not_resolve_contracts_through_test_only_project_references()
    {
        using var project = new TemporaryProject();
        var contractsPath = project.CreateModule("Contracts");
        var factoriesPath = project.CreateModule("Factories");

        project.Write("Contracts/IOrderFactory.cs", """
            public interface IOrderFactory { Order Create(); }
            """);
        project.Write("Factories/OrderFactory.cs", """
            public sealed class OrderFactory : IOrderFactory
            {
                public Order Create() => new Order();
            }
            """);

        var context = project.CreateContext(
            ("Contracts", contractsPath, false),
            ("Factories", factoriesPath, false));
        context.Dependencies =
        [
            project.ProjectReference(
                "Factories",
                factoriesPath,
                "Contracts",
                contractsPath,
                "Test")
        ];

        var results = await Evaluate(project, context);
        var factory = Assert.Single(results, result =>
            result.Metadata.GetValueOrDefault("FactoryName") == "OrderFactory");

        Assert.Equal(
            "DeclaredInUnreachableProject",
            factory.Metadata["AbstractionResolutionStatus"]);
        Assert.False(factory.Metrics.ContainsKey("AbstractionScore"));
    }

    [Fact]
    public async Task FactoryEvaluator_preserves_java_typescript_and_python_protocol_abstraction_resolution()
    {
        using var project = new TemporaryProject();
        var contractsPath = project.CreateModule("Contracts");
        var factoriesPath = project.CreateModule("Factories");

        project.Write("Contracts/IJavaFactory.java", """
            package sample;
            public interface IJavaFactory { Object create(); }
            """);
        project.Write("Contracts/ITsFactory.ts", """
            export interface ITsFactory { create(): object; }
            """);
        project.Write("Contracts/IWrappedTsFactory.ts", """
            export interface IWrappedTsFactory { create(): object; }
            """);
        project.Write("Contracts/FactoryWrapper.ts", """
            export interface FactoryWrapper<T> { }
            """);
        project.Write("Contracts/IPythonFactory.py", """
            from typing import Protocol

            class IPythonFactory(Protocol):
                def create(self) -> object:
                    ...
            """);
        project.Write("Contracts/IConstrainedPythonFactory.py", """
            from typing import Protocol

            class IConstrainedPythonFactory(Protocol):
                def create(self) -> object:
                    ...
            """);
        project.Write("Factories/JavaFactory.java", """
            package sample;
            public final class JavaFactory implements IJavaFactory {
                public Object create() { return new Object(); }
            }
            """);
        project.Write("Factories/TsFactory.ts", """
            import { ITsFactory } from "../Contracts/ITsFactory";

            export class TsFactory implements ITsFactory {
                public create(): object { return {}; }
            }
            """);
        project.Write("Factories/WrappedTsFactory.ts", """
            import { IWrappedTsFactory } from "../Contracts/IWrappedTsFactory";
            import { FactoryWrapper } from "../Contracts/FactoryWrapper";

            export class WrappedTsFactory implements FactoryWrapper<IWrappedTsFactory> {
                public create(): object { return {}; }
            }
            """);
        project.Write("Factories/PythonFactory.py", """
            from Contracts.IPythonFactory import IPythonFactory

            class PythonFactory(IPythonFactory):
                def create(self) -> object:
                    return object()
            """);
        project.Write("Factories/ConstrainedPythonFactory.py", """
            class ConstrainedPythonFactory[T: IConstrainedPythonFactory]:
                def create(self) -> object:
                    return object()
            """);

        var context = project.CreateContext(
            ("Contracts", contractsPath, false),
            ("Factories", factoriesPath, false));
        context.Dependencies =
        [
            project.ProjectReference("Factories", factoriesPath, "Contracts", contractsPath)
        ];

        var results = await Evaluate(project, context);

        Assert.DoesNotContain(results, result =>
            result.Metadata.GetValueOrDefault("FactoryName") == "IPythonFactory");

        var constrainedPythonFactory = Assert.Single(results, result =>
            result.Metadata.GetValueOrDefault("FactoryName") == "ConstrainedPythonFactory");
        Assert.Equal(
            "NoImplementationRelationship",
            constrainedPythonFactory.Metadata["AbstractionResolutionStatus"]);
        Assert.Equal(0, constrainedPythonFactory.Metrics["AbstractionScore"]);

        var wrappedTsFactory = Assert.Single(results, result =>
            result.Metadata.GetValueOrDefault("FactoryName") == "WrappedTsFactory");
        Assert.Equal("NoImplementationRelationship", wrappedTsFactory.Metadata["AbstractionResolutionStatus"]);
        Assert.Equal(0, wrappedTsFactory.Metrics["AbstractionScore"]);

        foreach (var factoryName in new[] { "JavaFactory", "TsFactory", "PythonFactory" })
        {
            var factory = Assert.Single(results, result =>
                result.Metadata.GetValueOrDefault("FactoryName") == factoryName);

            Assert.Equal("Resolved", factory.Metadata["AbstractionResolutionStatus"]);
            Assert.Equal(1, factory.Metrics["AbstractionScore"]);
        }
    }

    private static async Task<ArchitectureEvaluatorResult[]> Evaluate(
        TemporaryProject project,
        ProjectArchitectureContext context)
    {
        var policy = new AegisArchitecturePolicy();
        policy.Architecture.DesignPatterns.EnforceFactoryPattern = true;
        var evaluator = new FactoryPatternEvaluator(
            NullLogger<FactoryPatternEvaluator>.Instance,
            Options.Create(policy));

        var results = (await evaluator.EvaluateAsync(
            project.Root,
            context,
            CancellationToken.None)).ToArray();

        Assert.All(results.SelectMany(result => result.Metrics), metric =>
            Assert.True(double.IsFinite(metric.Value), $"Metric '{metric.Key}' was not finite."));
        return results;
    }

    private sealed class TemporaryProject : IDisposable
    {
        public string Root { get; } = Path.Combine(
            Path.GetTempPath(),
            $"AegisFactoryResolution_{Guid.NewGuid():N}");

        public TemporaryProject()
        {
            Directory.CreateDirectory(Root);
            Write("Fixture.csproj", """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net10.0</TargetFramework>
                  </PropertyGroup>
                </Project>
                """);
        }

        public string CreateModule(string name)
        {
            var projectFile = Write(
                $"{name}/{name}.csproj",
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net10.0</TargetFramework>
                  </PropertyGroup>
                </Project>
                """);
            return Path.GetDirectoryName(projectFile)!;
        }

        public string Write(string relativePath, string content)
        {
            var fullPath = Path.Combine(
                Root,
                relativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            File.WriteAllText(fullPath, content);
            return fullPath;
        }

        public ProjectArchitectureContext CreateContext(
            params (string Name, string Path, bool IsTest)[] modules)
        {
            var context = new ProjectArchitectureContext
            {
                ProjectName = "FactoryResolutionFixture",
                RootPath = Root,
                Language = "C#",
                Confidence = 1,
                Modules = modules.Select(module => new ProjectModuleContext
                {
                    Name = module.Name,
                    Path = module.Path,
                    ProjectFile = Path.Combine(module.Path, $"{module.Name}.csproj"),
                    IsTestProject = module.IsTest,
                    ProjectKind = module.IsTest ? "Test" : "Production"
                }).ToList()
            };

            return context;
        }

        public ArchitectureDependencyContext ProjectReference(
            string sourceName,
            string sourcePath,
            string targetName,
            string targetPath,
            string scope = "Production") =>
            new()
            {
                Source = sourceName,
                SourceProjectPath = sourcePath,
                Target = targetName,
                TargetProjectPath = targetPath,
                DependencyType = "ProjectReference",
                Scope = scope
            };

        public void Dispose()
        {
            if (Directory.Exists(Root))
                Directory.Delete(Root, recursive: true);
        }
    }
}
