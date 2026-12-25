using Aegis.Architecture.Bootstrap;
using Aegis.Architecture.Evaluators.Persistence;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Aegis.Shared.Architecture.Models.Policies;
using Aegis.Shared.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class ArchitectureEvaluatorBehaviorTests
{
    [Fact]
    public async Task DocumentationEvaluator_distinguishes_documented_from_undocumented_declarations()
    {
        using var project = new TemporaryProject();
        var file = project.Write("back/DocumentationFixture.cs", """
            /// <summary>Documented service.</summary>
            public class DocumentationFixture
            {
                // public void CommentedOutOperation() { }
                private string _example = "public void StringLiteralOperation() { }";

                /// <summary>Documented operation.</summary>
                [System.Obsolete]
                public void DocumentedOperation() { }

                public void UndocumentedOperation() { }
            }
            """);

        var context = CreateContext(project);
        context.SemanticAnalysisRuns.Add(CreateDocumentationRun(
            project.Root,
            new DocumentationDeclaration("type", "DocumentationFixture", file, 2, SemanticDeclarationRole.Class, true),
            new DocumentationDeclaration("documented-method", "DocumentedOperation", file, 8, SemanticDeclarationRole.Method, true, "type"),
            new DocumentationDeclaration("undocumented-method", "UndocumentedOperation", file, 10, SemanticDeclarationRole.Method, false, "type")));
        context.SemanticSymbolIndex = SemanticSymbolIndex.Create(context.SemanticAnalysisRuns);

        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var evaluator = GetEvaluator(scope.ServiceProvider, "DocumentationEvaluator");
        var results = (await evaluator.EvaluateAsync(project.Root, context)).ToArray();
        var summary = Assert.Single(results, result =>
            result.Metadata.GetValueOrDefault("EvaluationScope") == "Project");

        Assert.Equal(3, summary.Metrics["TotalDeclarations"]);
        Assert.Equal(2, summary.Metrics["DocumentedDeclarations"]);
        Assert.Equal(1, summary.Metrics["MissingDocumentation"]);
        Assert.Equal(Math.Round(200d / 3d, 2), summary.Metrics["DocumentationCoverage"]);
        Assert.Equal("Completed", summary.Metadata["AnalysisStatus"]);
        Assert.Contains("DocumentationFixture.cs", summary.Evidence);
        Assert.Contains("UndocumentedOperation", summary.Evidence);
        Assert.Contains("DocumentedOperation", summary.Evidence);
        Assert.Equal("true", summary.Metadata["AnalysisComplete"]);
    }

    [Fact]
    public async Task DocumentationEvaluator_emits_project_scoped_evidence_and_excludes_test_projects()
    {
        using var project = new TemporaryProject();
        project.Write("Library/Library.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
            </Project>
            """);
        var productionFile = project.Write("Library/Production.cs", """
            public sealed class Production
            {
                public void Execute() { }
            }
            """);
        project.Write("Library.Tests/Library.Tests.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <IsTestProject>true</IsTestProject>
              </PropertyGroup>
              <ItemGroup><PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.0.0" /></ItemGroup>
            </Project>
            """);
        var testFile = project.Write("Library.Tests/ProductionTests.cs", """
            public sealed class ProductionTests
            {
                public void TestOperation() { }
            }
            """);

        var context = Aegis.Architecture.Analysis.ProjectArchitectureContextDetector.Detect(project.Root);
        var productionProjectPath = Path.Combine(project.Root, "Library");
        context.SemanticAnalysisRuns.Add(CreateDocumentationRun(
            productionProjectPath,
            new DocumentationDeclaration("production-type", "Production", productionFile, 1, SemanticDeclarationRole.Class, false),
            new DocumentationDeclaration("production-method", "Execute", productionFile, 3, SemanticDeclarationRole.Method, false, "production-type")));
        context.SemanticAnalysisRuns.Add(CreateDocumentationRun(
            Path.Combine(project.Root, "Library.Tests"),
            new DocumentationDeclaration("test-type", "ProductionTests", testFile, 1, SemanticDeclarationRole.Class, true),
            new DocumentationDeclaration("test-method", "TestOperation", testFile, 3, SemanticDeclarationRole.Method, true, "test-type")));
        context.SemanticSymbolIndex = SemanticSymbolIndex.Create(context.SemanticAnalysisRuns);

        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var evaluator = GetEvaluator(scope.ServiceProvider, "DocumentationEvaluator");
        var results = (await evaluator.EvaluateAsync(project.Root, context)).ToArray();
        var summary = Assert.Single(results, result =>
            result.Metadata.GetValueOrDefault("EvaluationScope") == "Project");

        Assert.Equal("Library", summary.ProjectName);
        Assert.Equal(2, summary.Metrics["TotalDeclarations"]);
        Assert.Contains("Production.cs", summary.Evidence);
        Assert.DoesNotContain("ProductionTests.cs", summary.Evidence);
        Assert.Equal("true", summary.Metadata["AnalysisComplete"]);
    }

    [Fact]
    public async Task ComplexityEvaluator_reports_a_method_exceeding_the_complexity_threshold()
    {
        using var project = new TemporaryProject();

        const int decisionCount = 16;
        var parameters = string.Join(
            ", ",
            Enumerable.Range(0, decisionCount).Select(index => $"bool condition{index}"));
        var decisions = string.Join(
            Environment.NewLine,
            Enumerable.Range(0, decisionCount)
                .Select(index => $"        if (condition{index}) {{ count++; }}"));

        var source = $@"public sealed class ComplexityFixture
{{
    public int HighComplexity({parameters})
    {{
        var count = 0;
{decisions}
        return count;
    }}
}}";

        project.Write("back/ComplexityFixture.cs", source);
        project.Write("back/Noise.cs", """
            public sealed class Noise
            {
                // public int CommentedMethod(bool value) { if (value) return 1; }
                private const string Example =
                    "public int FakeMethod(bool value) { if (value) return 1; }";
            }
            """);

        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var evaluator = GetEvaluator(scope.ServiceProvider, "ComplexityEvaluator");

        var results = (await evaluator.EvaluateAsync(project.Root, CreateContext(project))).ToArray();
        var finding = Assert.Single(
            results,
            result => result.Metadata.GetValueOrDefault("MethodName") == "HighComplexity");

        Assert.True(finding.Metrics["CyclomaticComplexity"] > 10);
        Assert.Equal(1, finding.Metrics["ComplexityFinding"]);
        Assert.Equal("SourcePatternHeuristic", finding.Metadata["MeasurementMethod"]);
        Assert.False(string.IsNullOrWhiteSpace(finding.File));
        Assert.True(finding.LineNumber is > 0);
        Assert.Contains("HighComplexity", finding.Evidence);
        Assert.Contains("HighComplexity", finding.Metadata["CodeSnippet.EstimatedCyclomaticComplexity"]);
    }

    [Fact]
    public async Task ComplexityEvaluator_uses_project_boundaries_and_excludes_test_projects()
    {
        using var project = new TemporaryProject();
        project.Write("Library/Library.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
            </Project>
            """);
        project.Write("Library/Production.cs", """
            public sealed class Production
            {
                public void Execute() { }
            }
            """);
        project.Write("Library.Tests/Library.Tests.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <IsTestProject>true</IsTestProject>
              </PropertyGroup>
              <ItemGroup><PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.0.0" /></ItemGroup>
            </Project>
            """);
        project.Write("Library.Tests/ProductionTests.cs", """
            public sealed class ProductionTests
            {
                public void TestOperation() { }
            }
            """);

        var context = Aegis.Architecture.Analysis.ProjectArchitectureContextDetector.Detect(project.Root);

        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var evaluator = GetEvaluator(scope.ServiceProvider, "ComplexityEvaluator");

        var results = (await evaluator.EvaluateAsync(project.Root, context)).ToArray();

        Assert.Contains(results, result =>
            result.Metadata.GetValueOrDefault("MethodName") == "Execute");
        Assert.DoesNotContain(results, result =>
            result.Metadata.GetValueOrDefault("MethodName") == "TestOperation");
    }

    [Fact]
    public async Task ComplexityEvaluator_emits_compliant_methods_for_complete_coverage()
    {
        using var project = new TemporaryProject();
        project.Write("back/SimpleFixture.cs", """
            public sealed class SimpleFixture
            {
                public void Execute()
                {
                    var value = 1;
                    _ = value;
                }
            }
            """);

        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var evaluator = GetEvaluator(scope.ServiceProvider, "ComplexityEvaluator");

        var results = (await evaluator.EvaluateAsync(
            project.Root,
            CreateContext(project))).ToArray();

        var measurement = Assert.Single(
            results,
            result => result.Metadata.GetValueOrDefault("MethodName") == "Execute");

        Assert.Equal(0, measurement.Metrics["ComplexityFinding"]);
        Assert.True(measurement.Metrics.ContainsKey("EstimatedCyclomaticComplexity"));
        Assert.Equal("true", measurement.Metadata["AnalysisComplete"]);
        Assert.Equal("Completed", measurement.Metadata["AnalysisStatus"]);
    }

    [Fact]
    public async Task ErrorHandlingEvaluator_reports_empty_catches_and_a_project_summary()
    {
        using var project = new TemporaryProject();
        project.Write("back/ErrorHandlingFixture.cs", """
            public sealed class ErrorHandlingFixture
            {
                public void Execute()
                {
                    try
                    {
                        throw new System.InvalidOperationException();
                    }
                    catch (System.Exception)
                    {
                    }
                }
            }
            """);

        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var evaluator = GetEvaluator(scope.ServiceProvider, "ErrorHandlingEvaluator");

        var results = (await evaluator.EvaluateAsync(project.Root, CreateContext(project))).ToArray();
        var fileResult = Assert.Single(
            results,
            result => result.Metadata.GetValueOrDefault("EvaluationScope") == "File");
        var summary = Assert.Single(
            results,
            result => result.Metadata.GetValueOrDefault("EvaluationScope") == "Project");

        Assert.Equal(1, fileResult.Metrics["TotalCatchBlocks"]);
        Assert.Equal(1, fileResult.Metrics["EmptyCatchBlocks"]);
        Assert.Equal(1, fileResult.Metrics["SwallowedExceptions"]);
        Assert.Equal(1, summary.Metrics["FilesAnalyzed"]);
        Assert.Equal(1, summary.Metrics["TotalCatchBlocks"]);
        Assert.Equal(0, summary.Metrics["ErrorHandlingCoverage"]);
        Assert.Contains("catch", fileResult.Evidence, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Evidence.SwallowedExceptions", fileResult.Metadata.Keys);
        Assert.Contains("ErrorHandlingFixture.cs", summary.Evidence);
        Assert.Contains("Evidence.ErrorHandlingCoverage", summary.Metadata.Keys);
    }

    [Fact]
    public async Task ArchitecturalEvaluator_measures_infrastructure_inversion_separately_from_layer_isolation()
    {
        using var project = new TemporaryProject();
        var context = CreateContext(project);
        context.Dependencies.AddRange(
        [
            new ArchitectureDependencyContext
            {
                File = "back/Domain/Order.cs",
                Source = "Order",
                Target = "OrderRepository",
                SourceLayer = "Domain",
                TargetLayer = "Infrastructure",
                DependencyType = "Project"
            },
            new ArchitectureDependencyContext
            {
                File = "back/Domain/Order.cs",
                Source = "Order",
                Target = "OrderService",
                SourceLayer = "Domain",
                TargetLayer = "Application",
                DependencyType = "Project"
            },
            new ArchitectureDependencyContext
            {
                File = "tests/Domain/OrderTests.cs",
                Source = "OrderTests",
                Target = "PresentationAdapter",
                SourceLayer = "Domain",
                TargetLayer = "Presentation",
                DependencyType = "Project",
                Scope = "Test"
            }
        ]);

        using var provider = CreateProvider(policy =>
        {
            policy.Architecture.AllowedDependencies["Domain"] =
                ["Infrastructure", "Application"];
        });
        using var scope = provider.CreateScope();
        var evaluator = GetEvaluator(scope.ServiceProvider, "ArchitecturalEvaluator");

        var results = (await evaluator.EvaluateAsync(
            project.Root,
            context)).ToArray();
        var summary = Assert.Single(
            results,
            result => result.Metadata.GetValueOrDefault("EvaluationScope") == "Project");

        Assert.Equal(100, summary.Metrics["LayerIsolationCompliance"]);
        Assert.Equal(50, summary.Metrics["InfrastructureInversionCompliance"]);
        Assert.Equal(2, summary.Metrics["DomainDependencyCount"]);
        Assert.Equal(1, summary.Metrics["DomainToInfrastructureDependencyCount"]);
        Assert.Contains("separate from generic layer isolation",
            summary.Metadata["InfrastructureInversionMeasurement"]);
    }

    [Fact]
    public async Task SecurityEvaluator_detects_a_hardcoded_password_and_preserves_evidence()
    {
        using var project = new TemporaryProject();
        project.Write("back/SecurityFixture.cs", """
            public sealed class SecurityFixture
            {
                private const string password = "SuperSecret123";
            }
            """);

        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var evaluator = GetEvaluator(scope.ServiceProvider, "SecurityEvaluator");

        var results = (await evaluator.EvaluateAsync(project.Root, CreateContext(project))).ToArray();
        var finding = Assert.Single(
            results,
            result => result.Target == "SecurityFixture.cs"
                && result.Metrics.ContainsKey("SecretsDetected"));

        Assert.True(finding.Metrics["SecretsDetected"] >= 1);
        Assert.False(string.IsNullOrWhiteSpace(finding.Target));
        Assert.Contains(results, result =>
            result.Metadata.GetValueOrDefault("EvaluationScope") == "Project");
        AssertAllMetricsAreFinite(results);
    }


    [Fact]
    public async Task NamingEvaluator_applies_test_method_naming_only_to_test_project_scope()
    {
        using var project = new TemporaryProject();
        project.Write("back/Library.Tests/Library.Tests.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
            </Project>
            """);
        project.Write("back/Library.Tests/LibraryTests.cs", """
            public sealed class LibraryTests
            {
                public void Given_InventoryIsAvailable_When_OrderIsCreated_Then_ReturnsCreatedOrder() { }
                public void Create_Order() { }
                public void Run_When_Ready() { }
            }
            """);
        project.Write("back/Library/Library.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
            </Project>
            """);
        project.Write("back/Library/LibraryService.cs", """
            public sealed class LibraryService
            {
                public void Create_Order() { }
            }
            """);

        var context = Aegis.Architecture.Analysis.ProjectArchitectureContextDetector.Detect(project.Root);
        var testProjectPath = Path.Combine(project.Root, "back", "Library.Tests");
        var productionProjectPath = Path.Combine(project.Root, "back", "Library");
        context.SemanticAnalysisRuns.Add(CreateNamingRun(
            testProjectPath,
            [
                CreateNamingSymbol("test-type", "LibraryTests", Path.Combine(testProjectPath, "LibraryTests.cs"),
                    SemanticDeclarationRole.Class, SemanticAccessibility.Public),
                CreateNamingSymbol("test-method", "Given_InventoryIsAvailable_When_OrderIsCreated_Then_ReturnsCreatedOrder",
                    Path.Combine(testProjectPath, "LibraryTests.cs"), SemanticDeclarationRole.Method,
                    SemanticAccessibility.Public, isTestMethod: true),
                CreateNamingSymbol("unannotated-test-project-method", "Create_Order",
                    Path.Combine(testProjectPath, "LibraryTests.cs"), SemanticDeclarationRole.Method,
                    SemanticAccessibility.Public),
                CreateNamingSymbolWithAnnotation("noncanonical-test-annotation", "Run_When_Ready",
                    Path.Combine(testProjectPath, "LibraryTests.cs"), SemanticDeclarationRole.Method,
                    SemanticAccessibility.Public, "custom.testing.marker", "true")
            ]));
        context.SemanticAnalysisRuns.Add(CreateNamingRun(
            productionProjectPath,
            [
                CreateNamingSymbol("production-type", "LibraryService", Path.Combine(productionProjectPath, "LibraryService.cs"),
                    SemanticDeclarationRole.Class, SemanticAccessibility.Public),
                CreateNamingSymbol("production-method", "Create_Order", Path.Combine(productionProjectPath, "LibraryService.cs"),
                    SemanticDeclarationRole.Method, SemanticAccessibility.Public)
            ]));
        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var evaluator = GetEvaluator(scope.ServiceProvider, "NamingEvaluator");

        var results = (await evaluator.EvaluateAsync(project.Root, context)).ToArray();
        var testResult = Assert.Single(results, result =>
            result.Target.Contains("LibraryTests.cs", StringComparison.OrdinalIgnoreCase));
        var productionResult = Assert.Single(results, result =>
            result.Target.Contains("LibraryService.cs", StringComparison.OrdinalIgnoreCase));

        Assert.Equal(100.0 / 3.0, testResult.Metrics["MethodNamingCompliance"], 2);
        Assert.Equal(0, productionResult.Metrics["MethodNamingCompliance"]);
        Assert.Contains("Create_Order", testResult.Metadata["Evidence.MethodNamingCompliance"]);
        Assert.Contains("Run_When_Ready", testResult.Metadata["Evidence.MethodNamingCompliance"]);
        Assert.Contains("Create_Order", productionResult.Metadata["Evidence.MethodNamingCompliance"]);
    }

    [Fact]
    public async Task NamingEvaluator_accepts_descriptive_test_methods_and_private_field_conventions()
    {
        using var project = new TemporaryProject();
        project.Write("back/NamingFixture.cs", """
            public sealed class NamingFixture
            {
                private readonly object _clock = new();
                internal readonly object _logger = new();
                public string invalidField = string.Empty;

                [Xunit.Fact]
                public void CreateOrder_WhenInventoryIsAvailable_ReturnsCreatedOrder() { }

                public void CreateFixture() { }
            }
            """);

        var context = CreateContext(project);
        context.SemanticAnalysisRuns.Add(CreateNamingRun(project.Root,
            [
                CreateNamingSymbol("fixture-type", "NamingFixture", Path.Combine(project.Root, "back", "NamingFixture.cs"),
                    SemanticDeclarationRole.Class, SemanticAccessibility.Public),
                CreateNamingSymbol("clock-field", "_clock", Path.Combine(project.Root, "back", "NamingFixture.cs"),
                    SemanticDeclarationRole.Field, SemanticAccessibility.Private),
                CreateNamingSymbol("logger-field", "_logger", Path.Combine(project.Root, "back", "NamingFixture.cs"),
                    SemanticDeclarationRole.Field, SemanticAccessibility.Internal),
                CreateNamingSymbol("invalid-field", "invalidField", Path.Combine(project.Root, "back", "NamingFixture.cs"),
                    SemanticDeclarationRole.Field, SemanticAccessibility.Public),
                CreateNamingSymbol("test-method", "CreateOrder_WhenInventoryIsAvailable_ReturnsCreatedOrder",
                    Path.Combine(project.Root, "back", "NamingFixture.cs"), SemanticDeclarationRole.Method,
                    SemanticAccessibility.Public, isTestMethod: true),
                CreateNamingSymbol("fixture-method", "CreateFixture", Path.Combine(project.Root, "back", "NamingFixture.cs"),
                    SemanticDeclarationRole.Method, SemanticAccessibility.Public)
            ]));
        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var evaluator = GetEvaluator(scope.ServiceProvider, "NamingEvaluator");

        var results = (await evaluator.EvaluateAsync(
            project.Root,
            context)).ToArray();

        var finding = Assert.Single(
            results,
            result => result.Target.Contains("NamingFixture.cs", StringComparison.OrdinalIgnoreCase));

        Assert.Equal(100, finding.Metrics["MethodNamingCompliance"]);
        Assert.Equal(100, finding.Metrics["FileNamingCompliance"]);
        Assert.Equal(100.0 / 3.0 * 2.0, finding.Metrics["FieldNamingCompliance"], 2);
        Assert.Contains("invalidField", finding.Metadata["Evidence.FieldNamingCompliance"]);
        Assert.DoesNotContain("_clock", finding.Metadata["Evidence.FieldNamingCompliance"]);
        Assert.DoesNotContain("_logger", finding.Metadata["Evidence.FieldNamingCompliance"]);
    }

    [Fact]
    public async Task NamingEvaluator_keeps_application_source_in_a_directory_named_temp()
    {
        using var project = new TemporaryProject();
        project.Write("back/Temp/TempFixture.cs", """
            public sealed class TempFixture
            {
                public void Execute() { }
            }
            """);

        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var evaluator = GetEvaluator(scope.ServiceProvider, "NamingEvaluator");

        var results = (await evaluator.EvaluateAsync(
            project.Root,
            CreateContext(project))).ToArray();

        Assert.Contains(results, result =>
            result.Target.Contains("TempFixture.cs", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task LoggingEvaluator_measures_logging_calls_and_emits_summary()
    {
        using var project = new TemporaryProject();
        project.Write("back/LoggingFixture.cs", """
            public sealed class LoggingFixture
            {
                public void Execute(Microsoft.Extensions.Logging.ILogger logger, string orderId)
                {
                    // logger.LogCritical("commented {OrderId}", orderId);
                    var example = "logger.LogCritical(string literal)";
                    logger.LogInformation("Processing order {OrderId}", orderId);
                    System.Console.WriteLine($"Order {orderId}");
                }
            }
            """);
        // A third-party/library tree must not inflate application logging metrics.
        project.Write("Library/External.cs", """
            public sealed class ExternalFixture
            {
                public void Execute()
                {
                    System.Console.WriteLine("external logging");
                }
            }
            """);
        project.Write(
            "appsettings.json",
            """{"Logging":{"LogLevel":{"Default":"Information"}}}""");

        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var evaluator = GetEvaluator(scope.ServiceProvider, "LoggingEvaluator");

        var results = (await evaluator.EvaluateAsync(project.Root, CreateContext(project))).ToArray();
        var fileResult = Assert.Single(
            results,
            result => result.Metrics.ContainsKey("LoggingCallCount"));

        Assert.Equal(2, fileResult.Metrics["LoggingCallCount"]);
        Assert.True(fileResult.LineNumber is > 0);
        Assert.Contains("LogInformation", fileResult.Evidence);
        Assert.DoesNotContain(results, result =>
            result.Target.Contains("External.cs", StringComparison.OrdinalIgnoreCase));
        var summary = Assert.Single(results, result =>
            result.Metrics.ContainsKey("SourceFilesScanned"));
        Assert.Equal(1, summary.Metrics["SourceFilesScanned"]);
        Assert.Contains("LoggingFixture.cs", summary.Evidence);
        Assert.Equal("true", summary.Metadata["AnalysisComplete"]);
        Assert.True(fileResult.Metrics.ContainsKey("StructuredLoggingScore"));
        Assert.Contains(results, result =>
            result.Metrics.ContainsKey("ObservabilityHealthIndex"));
        AssertAllMetricsAreFinite(results);
    }

    [Fact]
    public async Task PerformanceEvaluator_detects_nested_loops_blocking_calls_and_synchronous_io()
    {
        using var project = new TemporaryProject();
        project.Write("back/PerformanceFixture.cs", """
            public sealed class PerformanceFixture
            {
                public string Execute()
                {
                    for (var outer = 0; outer < 10; outer++)
                    {
                        for (var inner = 0; inner < 10; inner++)
                        {
                            for (var nested = 0; nested < 10; nested++)
                            {
                                for (var deepest = 0; deepest < 10; deepest++)
                                {
                                    System.Threading.Thread.Sleep(1);
                                    System.IO.File.ReadAllText("fixture.txt");
                                }
                            }
                        }
                    }

                    return string.Empty;
                }
            }
            """);

        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var evaluator = GetEvaluator(scope.ServiceProvider, "PerformanceEvaluator");

        var results = (await evaluator.EvaluateAsync(project.Root, CreateContext(project))).ToArray();
        var fileResult = Assert.Single(
            results,
            result => result.Metrics.ContainsKey("PerformanceHealthIndex")
                && result.Metadata.GetValueOrDefault("FilePath")?.EndsWith(
                    "PerformanceFixture.cs",
                    StringComparison.OrdinalIgnoreCase) == true);

        Assert.True(fileResult.Metrics["AlgorithmicEfficiencyScore"] < 100);
        Assert.True(fileResult.Metrics["ConcurrencyScore"] < 100);
        Assert.True(fileResult.Metrics["IOMaturityScore"] < 100);
        Assert.Equal(2, fileResult.Metrics["BlockingIOCount"]);
        Assert.Equal("File", fileResult.Metadata["EvaluationScope"]);
        AssertAllMetricsAreFinite(results);
    }

    [Fact]
    public async Task PerformanceEvaluator_ignores_async_result_status_and_non_code_text()
    {
        using var project = new TemporaryProject();
        project.Write("back/PerformanceFalsePositive.cs", """
            public sealed class PerformanceFalsePositive
            {
                public async System.Threading.Tasks.Task Execute(Dialog dialog, Request req)
                {
                    var result = await dialog.Result;
                    if (req.result != UnityWebRequest.Result.Success)
                    {
                        System.Console.WriteLine("Thread.Sleep(100); File.ReadAllText(path);");
                    }

                    _ = await System.IO.File.ReadAllTextAsync("fixture.txt");

                    // Thread.Sleep(100); File.ReadAllText(path); Task.Wait();
                }
            }
            """);

        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var evaluator = GetEvaluator(scope.ServiceProvider, "PerformanceEvaluator");

        var results = (await evaluator.EvaluateAsync(project.Root, CreateContext(project))).ToArray();
        var fileResult = Assert.Single(
            results,
            result => result.Metadata.GetValueOrDefault("FilePath")?.EndsWith(
                "PerformanceFalsePositive.cs",
                StringComparison.OrdinalIgnoreCase) == true);

        Assert.Equal(0, fileResult.Metrics["BlockingIOCount"]);
        Assert.Equal(100, fileResult.Metrics["ConcurrencyScore"]);
        Assert.Equal(100, fileResult.Metrics["IOMaturityScore"]);
    }

    [Fact]
    public async Task PerformanceEvaluator_flags_only_typed_task_waits_and_preserves_call_evidence()
    {
        using var project = new TemporaryProject();
        project.Write("back/TypedTaskFixture.cs", """
            public sealed class TypedTaskFixture
            {
                public void Execute(System.Threading.Tasks.Task<int> operation, Request request)
                {
                    operation.Wait();
                    var value = operation.Result;
                    var status = request.Result;
                }
            }
            """);

        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var evaluator = GetEvaluator(scope.ServiceProvider, "PerformanceEvaluator");

        var results = (await evaluator.EvaluateAsync(
            project.Root,
            CreateContext(project))).ToArray();

        var finding = Assert.Single(
            results,
            result => result.Metadata.GetValueOrDefault("FilePath")?.EndsWith(
                "TypedTaskFixture.cs",
                StringComparison.OrdinalIgnoreCase) == true);

        Assert.Equal(2, finding.Metrics["BlockingIOCount"]);
        Assert.True(finding.LineNumber is > 0);
        Assert.Contains("operation.Wait()", finding.Evidence);
        Assert.Contains("operation.Result", finding.Evidence);
        Assert.Contains("operation.Wait()", finding.Metadata["CodeSnippet.BlockingIOCount"]);
    }

    [Fact]
    public async Task PerformanceEvaluator_emits_independent_project_summaries_for_multi_project_repositories()
    {
        using var project = new TemporaryProject();
        project.Write("back/LibraryA/LibraryA.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
            </Project>
            """);
        project.Write("back/LibraryA/OrderService.cs", """
            public sealed class OrderService
            {
                public void Execute() { }
            }
            """);
        project.Write("back/LibraryB/LibraryB.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
            </Project>
            """);
        project.Write("back/LibraryB/CustomerService.cs", """
            public sealed class CustomerService
            {
                public void Execute() { }
            }
            """);

        var context = Aegis.Architecture.Analysis.ProjectArchitectureContextDetector.Detect(project.Root);
        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var evaluator = GetEvaluator(scope.ServiceProvider, "PerformanceEvaluator");

        var results = (await evaluator.EvaluateAsync(project.Root, context)).ToArray();
        var summaries = results
            .Where(result => result.Category == "PerformanceSummary")
            .ToArray();

        Assert.Equal(2, summaries.Length);
        Assert.Contains(summaries, summary =>
            summary.ProjectName == "LibraryA"
            && summary.Metrics["AnalyzedFiles"] == 1
            && summary.Metadata["ProjectPath"].EndsWith(
                Path.Combine("back", "LibraryA"),
                StringComparison.OrdinalIgnoreCase));
        Assert.Contains(summaries, summary =>
            summary.ProjectName == "LibraryB"
            && summary.Metrics["AnalyzedFiles"] == 1
            && summary.Metadata["ProjectPath"].EndsWith(
                Path.Combine("back", "LibraryB"),
                StringComparison.OrdinalIgnoreCase));
        Assert.All(summaries, summary =>
            Assert.Equal("true", summary.Metadata["AnalysisComplete"]));
    }

    [Fact]
    public async Task PerformanceEvaluator_resolves_concrete_frameworks_within_multi_framework_projects()
    {
        using var project = new TemporaryProject();
        project.Write("back/Web/Web.csproj", """
            <Project Sdk="Microsoft.NET.Sdk.Web">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
            </Project>
            """);
        project.Write("back/Web/Pages/Counter.razor", """
            @page "/counter"
            <h1>Counter</h1>
            """);
        project.Write("back/Web/Pages/Counter.razor.cs", """
            public sealed class Counter
            {
                public void Increment() { }
            }
            """);
        project.Write("back/Web/OrderService.cs", """
            public sealed class OrderService
            {
                public void Execute() { }
            }
            """);

        var context = Aegis.Architecture.Analysis.ProjectArchitectureContextDetector.Detect(project.Root);
        var module = Assert.Single(context.Modules, candidate => candidate.Name == "Web");
        Assert.Equal("Multi-Framework", module.Framework);
        Assert.Contains("ASP.NET Core", module.Frameworks);
        Assert.Contains("Blazor", module.Frameworks);

        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var evaluator = GetEvaluator(scope.ServiceProvider, "PerformanceEvaluator");

        var results = (await evaluator.EvaluateAsync(project.Root, context)).ToArray();
        var razorCode = Assert.Single(results, result =>
            result.Metadata.GetValueOrDefault("FilePath")?.EndsWith(
                "Counter.razor.cs",
                StringComparison.OrdinalIgnoreCase) == true);
        var serverCode = Assert.Single(results, result =>
            result.Metadata.GetValueOrDefault("FilePath")?.EndsWith(
                "OrderService.cs",
                StringComparison.OrdinalIgnoreCase) == true);

        Assert.Equal("Blazor", razorCode.Framework);
        Assert.Equal("ASP.NET Core", serverCode.Framework);
        Assert.DoesNotContain(results, result => result.Framework == "Multi-Framework");
    }

    [Fact]
    public async Task PerformanceEvaluator_does_not_require_async_for_loops_without_io()
    {
        using var project = new TemporaryProject();
        project.Write("back/Calculation.cs", """
            public sealed class Calculation
            {
                public int Calculate(int count)
                {
                    var total = 0;
                    for (var index = 0; index < count; index++)
                        total += index;

                    return total;
                }
            }
            """);

        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var evaluator = GetEvaluator(scope.ServiceProvider, "PerformanceEvaluator");

        var results = (await evaluator.EvaluateAsync(
            project.Root,
            CreateContext(project))).ToArray();
        var finding = Assert.Single(
            results,
            result => result.Metadata.GetValueOrDefault("FilePath")?.EndsWith(
                "Calculation.cs",
                StringComparison.OrdinalIgnoreCase) == true);

        Assert.Equal(100, finding.Metrics["AsyncMaturityScore"]);
        Assert.Equal(100, finding.Metrics["PerformanceHealthIndex"]);
        Assert.Equal("FileMetrics", finding.Metadata["EvidenceScope.AsyncMaturityScore"]);
        Assert.Contains("does not imply an async requirement", finding.Metadata["AsyncMaturityInterpretation"]);
    }

    [Fact]
    public async Task PerformanceEvaluator_distinguishes_sequential_loops_from_nested_loops()
    {
        using var project = new TemporaryProject();
        project.Write("back/LoopFixture.cs", """
            public sealed class LoopFixture
            {
                public void Execute(int count)
                {
                    for (var first = 0; first < count; first++)
                    {
                        Consume(first);
                    }

                    for (var second = 0; second < count; second++)
                    {
                        Consume(second);
                    }

                    for (var outer = 0; outer < count; outer++)
                    {
                        for (var inner = 0; inner < count; inner++)
                        {
                            Consume(outer + inner);
                        }
                    }
                }

                private void Consume(int value) { }
            }
            """);

        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var evaluator = GetEvaluator(scope.ServiceProvider, "PerformanceEvaluator");

        var results = (await evaluator.EvaluateAsync(
            project.Root,
            CreateContext(project))).ToArray();
        var finding = Assert.Single(
            results,
            result => result.Metadata.GetValueOrDefault("FilePath")?.EndsWith(
                "LoopFixture.cs",
                StringComparison.OrdinalIgnoreCase) == true);

        Assert.Equal(2, finding.Metrics["MaximumLoopNestingDepth"]);
        Assert.Equal(100, finding.Metrics["AlgorithmicEfficiencyScore"]);
        Assert.Equal(0, finding.Metrics["LoopBodyLengthSignalCount"]);
    }

    [Fact]
    public async Task PerformanceEvaluator_preserves_async_and_health_evidence_for_blocking_io()
    {
        using var project = new TemporaryProject();
        project.Write("back/BlockingIoFixture.cs", """
            public sealed class BlockingIoFixture
            {
                public void Load(string path)
                {
                    var contents = System.IO.File.ReadAllText(path);
                    Thread.Sleep(100);
                }
            }
            """);

        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var evaluator = GetEvaluator(scope.ServiceProvider, "PerformanceEvaluator");

        var results = (await evaluator.EvaluateAsync(
            project.Root,
            CreateContext(project))).ToArray();
        var finding = Assert.Single(
            results,
            result => result.Metadata.GetValueOrDefault("FilePath")?.EndsWith(
                "BlockingIoFixture.cs",
                StringComparison.OrdinalIgnoreCase) == true);

        Assert.Equal(2, finding.Metrics["BlockingIOCount"]);
        Assert.True(finding.Metrics["AsyncMaturityScore"] < 85);
        Assert.Equal("FileMetrics", finding.Metadata["EvidenceScope.AsyncMaturityScore"]);
        Assert.Contains("ReadAllText", finding.Metadata["Evidence.AsyncMaturityScore"]);
        Assert.Contains("Thread.Sleep", finding.Metadata["Evidence.AsyncMaturityScore"]);
        Assert.Contains("ReadAllText", finding.Metadata["Evidence.PerformanceHealthIndex"]);
    }

    [Fact]
    public async Task TransactionEvaluator_flags_transaction_scopes_without_explicit_commit_or_rollback()
    {
        using var project = new TemporaryProject();
        project.Write("back/TransactionFixture.cs", """
            using System.Transactions;

            public sealed class TransactionFixture
            {
                public void Execute()
                {
                    using var scope = new TransactionScope();
                    SaveChanges();
                }

                private void SaveChanges() { }
            }
            """);

        var policy = new AegisArchitecturePolicy();
        policy.Transaction.RequireExplicitCommit = true;
        policy.Transaction.RequireRollbackOnFailure = true;

        var evaluator = new ArchitecturalTransactionEvaluator(
            NullLogger<ArchitecturalTransactionEvaluator>.Instance,
            Options.Create(policy));

        var results = (await evaluator.EvaluateAsync(project.Root, CreateContext(project))).ToArray();
        var fileResult = Assert.Single(
            results,
            result => result.Metrics.ContainsKey("TransactionIntegrityScore")
                && result.Metadata.GetValueOrDefault("FileName") == "TransactionFixture.cs");

        Assert.Equal("True", fileResult.Metadata["ContainsTransactionScope"]);
        Assert.Equal("File", fileResult.Metadata["EvaluationScope"]);
        Assert.Equal(60, fileResult.Metrics["CommitScore"]);
        Assert.Equal(60, fileResult.Metrics["RollbackScore"]);

        var summary = Assert.Single(
            results,
            result => result.Metadata.GetValueOrDefault("EvaluationScope") == "Project");

        Assert.Equal("true", summary.Metadata["AnalysisComplete"]);
        Assert.Equal("Completed", summary.Metadata["AnalysisStatus"]);
        Assert.Equal(1, summary.Metrics["DiscoveredFiles"]);
        Assert.Equal(1, summary.Metrics["AnalyzedFiles"]);
        Assert.Equal(0, summary.Metrics["UnreadableFiles"]);
        Assert.Equal(
            fileResult.Metrics["TransactionIntegrityScore"],
            summary.Metrics["TransactionIntegrityIndex"]);
        Assert.Contains(
            "Arithmetic mean",
            summary.Metadata["Evidence.TransactionIntegrityIndex"]);

        AssertAllMetricsAreFinite(results);
    }

    [Fact]
    public async Task ConfigurationEvaluator_analyzes_configuration_files_and_reports_a_summary()
    {
        using var project = new TemporaryProject();
        project.Write(
            "appsettings.json",
            """
            {
              "ConnectionStrings": {
                "Default": "Server=localhost;Password=SuperSecret123"
              },
              "Logging": {
                "LogLevel": {
                  "Default": "Information"
                }
              }
            }
            """);
        project.Write(
            "Dockerfile",
            """
            FROM example/service:latest
            RUN chmod 777 /app
            """);
        project.Write(
            "package.json",
            """
            {
              "name": "configuration-fixture",
              "dependencies": {
                "example-package": "latest"
              }
            }
            """);

        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var evaluator = GetEvaluator(scope.ServiceProvider, "ConfigurationEvaluator");

        var results = (await evaluator.EvaluateAsync(project.Root, CreateContext(project))).ToArray();
        var fileResult = Assert.Single(
            results,
            result => result.Metadata.GetValueOrDefault("FileName") == "appsettings.json"
                && result.Metrics.ContainsKey("ConfigurationIntegrityScore"));
        var summary = Assert.Single(
            results,
            result => result.Metrics.ContainsKey("ConfigurationFileCount"));

        Assert.True(fileResult.Metrics.ContainsKey("InfrastructureSafetyScore"));
        Assert.True(fileResult.Metrics.ContainsKey("SyntaxComplianceScore"));
        Assert.True(fileResult.Metrics.ContainsKey("ConfigurationIntegrityScore"));
        Assert.False(fileResult.Metrics.ContainsKey("SecretExposureScore"));
        Assert.False(fileResult.Metrics.ContainsKey("DependencyPinningScore"));
        Assert.False(fileResult.Metrics.ContainsKey("DependencyCount"));

        Assert.True(summary.Metrics["ConfigurationFileCount"] >= 2);
        Assert.False(summary.Metrics.ContainsKey("AverageSecretProtection"));
        Assert.False(summary.Metrics.ContainsKey("AverageDependencyDiscipline"));

        Assert.DoesNotContain(results, result =>
            result.Metadata.Keys.Any(key =>
                key.StartsWith("Finding.CFG-SECRET-", StringComparison.Ordinal)
                || key.StartsWith("Finding.CFG-DEPENDENCY-", StringComparison.Ordinal)));
        AssertAllMetricsAreFinite(results);
    }

    [Fact]
    public async Task ConfigurationEvaluator_counts_malformed_json_as_a_diagnostic()
    {
        using var project = new TemporaryProject();
        project.Write("appsettings.json", """{"Logging": {"LogLevel": }""");

        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var evaluator = GetEvaluator(scope.ServiceProvider, "ConfigurationEvaluator");

        var results = (await evaluator.EvaluateAsync(
            project.Root,
            CreateContext(project))).ToArray();

        var fileResult = Assert.Single(
            results,
            result => result.Metadata.GetValueOrDefault("FileName") == "appsettings.json"
                && result.Metrics.ContainsKey("SyntaxComplianceScore"));
        var summary = Assert.Single(
            results,
            result => result.Metrics.ContainsKey("ConfigurationFileCount"));

        Assert.Equal("Invalid", fileResult.Metadata["SyntaxValidation"]);
        Assert.Contains(
            fileResult.Metadata.Keys,
            key => key.StartsWith("Finding.CFG-SYNTAX-001", StringComparison.Ordinal));
        Assert.Equal(1, summary.Metrics["DiagnosticCount"]);
        Assert.Equal("CompletedWithDiagnostics", summary.Metadata["AnalysisStatus"]);
        Assert.Contains("appsettings.json", summary.Metadata["Diagnostics"]);
    }

    private static SemanticAnalysisRun CreateNamingRun(
        string projectPath,
        IEnumerable<SemanticSymbol> symbols) => new()
    {
        RunId = Guid.NewGuid().ToString("N"),
        Language = "C#",
        EngineId = "Roslyn",
        ProjectPath = projectPath,
        Status = SemanticAnalysisStatus.Completed,
        Symbols = symbols.ToList()
    };

    private static SemanticSymbol CreateNamingSymbolWithAnnotation(
        string id,
        string name,
        string filePath,
        SemanticDeclarationRole role,
        SemanticAccessibility accessibility,
        string annotationKey,
        string annotationValue) => new()
    {
        Id = id,
        Name = name,
        QualifiedName = name,
        Language = "C#",
        ProjectPath = Path.GetDirectoryName(filePath)!,
        FilePath = filePath,
        StartLine = 1,
        StartColumn = 1,
        Origin = SemanticSymbolOrigin.Source,
        DeclarationRole = role,
        EffectiveAccessibility = accessibility,
        EvidenceResolutionStatus = SemanticEvidenceResolutionStatus.Resolved,
        IsPublic = accessibility == SemanticAccessibility.Public,
        SemanticAnnotations = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [annotationKey] = annotationValue
        }
    };

    private static SemanticSymbol CreateNamingSymbol(
        string id,
        string name,
        string filePath,
        SemanticDeclarationRole role,
        SemanticAccessibility accessibility,
        bool isTestMethod = false) => new()
    {
        Id = id,
        Name = name,
        QualifiedName = name,
        Language = "C#",
        ProjectPath = Path.GetDirectoryName(filePath)!,
        FilePath = filePath,
        StartLine = 1,
        StartColumn = 1,
        Origin = SemanticSymbolOrigin.Source,
        DeclarationRole = role,
        EffectiveAccessibility = accessibility,
        EvidenceResolutionStatus = SemanticEvidenceResolutionStatus.Resolved,
        IsPublic = accessibility == SemanticAccessibility.Public,
        SemanticAnnotations = isTestMethod
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["testing.is-test-method"] = "true"
            }
            : new Dictionary<string, string>(StringComparer.Ordinal)
    };

    private static SemanticAnalysisRun CreateDocumentationRun(
        string projectPath,
        params DocumentationDeclaration[] declarations) =>
        new()
        {
            RunId = Guid.NewGuid().ToString("N"),
            Language = "C#",
            EngineId = "roslyn-csharp",
            ProjectPath = projectPath,
            Status = SemanticAnalysisStatus.Completed,
            AnalyzedFileCount = declarations.Select(declaration => declaration.FilePath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count(),
            Capabilities = ["symbols", "documentation-evidence"],
            Symbols = declarations.Select(declaration => new SemanticSymbol
            {
                Id = declaration.Id,
                Kind = declaration.Role == SemanticDeclarationRole.Class
                    ? SemanticSymbolKind.Class
                    : SemanticSymbolKind.Method,
                Name = declaration.Name,
                QualifiedName = declaration.Name,
                Language = "C#",
                ProjectPath = projectPath,
                OwningProjectPath = projectPath,
                FilePath = declaration.FilePath,
                StartLine = declaration.Line,
                StartColumn = 1,
                ContainingSymbolId = declaration.ContainingSymbolId,
                Origin = SemanticSymbolOrigin.Source,
                DeclarationRole = declaration.Role,
                EffectiveAccessibility = SemanticAccessibility.Public,
                EvidenceResolutionStatus = SemanticEvidenceResolutionStatus.Resolved,
                IsPublic = true
            }).ToList(),
            DocumentationEvidence = declarations.Select(declaration => new SemanticDocumentationEvidence
            {
                SymbolId = declaration.Id,
                FilePath = declaration.FilePath,
                StartLine = declaration.Line,
                StartColumn = 1,
                AssociationStatus = declaration.Documented
                    ? SemanticDocumentationAssociationStatus.Documented
                    : SemanticDocumentationAssociationStatus.Undocumented,
                SyntaxKind = "XmlDocumentation"
            }).ToList()
        };

    private sealed record DocumentationDeclaration(
        string Id,
        string Name,
        string FilePath,
        int Line,
        SemanticDeclarationRole Role,
        bool Documented,
        string? ContainingSymbolId = null);

    private static ServiceProvider CreateProvider(
        Action<AegisArchitecturePolicy>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOptions();
        services.AddAegisCore();

        if (configure is not null)
            services.Configure(configure);

        return services.BuildServiceProvider(validateScopes: true);
    }

    private static IEvaluator GetEvaluator(
        IServiceProvider services,
        string name) =>
        Assert.Single(
            services.GetServices<IEvaluator>(),
            evaluator => evaluator.Name == name);

    private static ProjectArchitectureContext CreateContext(TemporaryProject project) =>
        new()
        {
            ProjectName = "ArchitectureEvaluatorFixture",
            RootPath = project.Root,
            Language = "C#",
            Framework = "ASP.NET Core",
            Confidence = 0.95
        };

    private static void AssertAllMetricsAreFinite(
        IEnumerable<ArchitectureEvaluatorResult> results)
    {
        foreach (var result in results)
        {
            Assert.All(result.Metrics, metric =>
                Assert.True(
                    double.IsFinite(metric.Value),
                    $"Metric '{metric.Key}' was not finite: {metric.Value}."));
        }
    }

    private sealed class TemporaryProject : IDisposable
    {
        public string Root { get; } = Path.Combine(
            FindRepositoryRoot(),
            $"AegisEvaluatorBehavior_{Guid.NewGuid():N}");

        public TemporaryProject() => Directory.CreateDirectory(Root);

        private static string FindRepositoryRoot()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);

            while (directory is not null)
            {
                if (Directory.Exists(Path.Combine(directory.FullName, "sources"))
                    && Directory.Exists(Path.Combine(directory.FullName, "tests")))
                {
                    return directory.FullName;
                }

                directory = directory.Parent;
            }

            throw new DirectoryNotFoundException(
                "Could not locate the Aegis repository root for evaluator fixtures.");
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

        public void Dispose()
        {
            if (Directory.Exists(Root))
                Directory.Delete(Root, recursive: true);
        }
    }
}
