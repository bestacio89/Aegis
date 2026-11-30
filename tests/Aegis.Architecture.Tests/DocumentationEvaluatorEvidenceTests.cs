using Aegis.Architecture.Evaluators.Architecture;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class DocumentationEvaluatorEvidenceTests
{
    [Fact]
    public async Task Unknown_accessibility_produces_incomplete_status_without_coverage_metric()
    {
        var path = CreateProjectPath();
        try
        {
            var run = CreateRun(path,
                [
                    CreateSymbol(path, "service", "Service", SemanticDeclarationRole.Class, SemanticAccessibility.Public),
                    CreateSymbol(path, "operation", "Execute", SemanticDeclarationRole.Method, SemanticAccessibility.Unknown, "service")
                ]);
            var result = await EvaluateAsync(path, run);

            Assert.Equal("Incomplete", result.Metadata["EvaluatorExecutionStatus"]);
            Assert.Equal("false", result.Metadata["AnalysisComplete"]);
            Assert.DoesNotContain("DocumentationCoverage", result.Metrics.Keys);
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [Fact]
    public async Task Missing_documentation_capability_produces_incomplete_status()
    {
        var path = CreateProjectPath();
        try
        {
            var run = CreateRun(
                path,
                [CreateSymbol(path, "service", "Service", SemanticDeclarationRole.Class, SemanticAccessibility.Public)],
                ["symbols"]);
            var result = await EvaluateAsync(path, run);

            Assert.Equal("Incomplete", result.Metadata["EvaluatorExecutionStatus"]);
            Assert.DoesNotContain("DocumentationCoverage", result.Metrics.Keys);
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [Fact]
    public async Task Complete_scope_with_only_internal_declarations_is_not_applicable()
    {
        var path = CreateProjectPath();
        try
        {
            var run = CreateRun(path,
                [CreateSymbol(path, "internal-service", "InternalService", SemanticDeclarationRole.Class, SemanticAccessibility.Internal)]);
            var result = await EvaluateAsync(path, run);

            Assert.Equal("NoApplicableDeclarations", result.Metadata["EvaluatorExecutionStatus"]);
            Assert.Equal("true", result.Metadata["AnalysisComplete"]);
            Assert.DoesNotContain("DocumentationCoverage", result.Metrics.Keys);
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [Fact]
    public async Task Local_functions_are_excluded_from_public_api_even_without_applicable_accessibility()
    {
        var path = CreateProjectPath();
        try
        {
            var run = CreateRun(path,
                [
                    CreateSymbol(path, "service", "Service", SemanticDeclarationRole.Class, SemanticAccessibility.Public),
                    CreateSymbol(path, "factory", "Create", SemanticDeclarationRole.Method, SemanticAccessibility.Public, "service"),
                    CreateSymbol(path, "local-function", "LocalFunction", SemanticDeclarationRole.Function, SemanticAccessibility.NotApplicable, "factory")
                ]);
            var result = await EvaluateAsync(path, run);

            Assert.Equal(2, result.Metrics["TotalDeclarations"]);
            Assert.Equal(0, result.Metrics["DocumentedDeclarations"]);
            Assert.Equal("Completed", result.Metadata["AnalysisStatus"]);
            Assert.Equal("true", result.Metadata["AnalysisComplete"]);
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [Fact]
    public async Task Unknown_declaration_role_with_not_applicable_accessibility_is_incomplete()
    {
        var path = CreateProjectPath();
        try
        {
            var run = CreateRun(path,
                [CreateSymbol(path, "unknown", "UnknownDeclaration", SemanticDeclarationRole.Unknown, SemanticAccessibility.NotApplicable)]);
            var result = await EvaluateAsync(path, run);

            Assert.Equal("Incomplete", result.Metadata["EvaluatorExecutionStatus"]);
            Assert.DoesNotContain("DocumentationCoverage", result.Metrics.Keys);
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [Fact]
    public async Task Missing_source_location_produces_incomplete_status_without_coverage()
    {
        var path = CreateProjectPath();
        try
        {
            var run = CreateRun(path,
                [CreateSymbol(path, "service", "Service", SemanticDeclarationRole.Class,
                    SemanticAccessibility.Public, filePath: string.Empty)]);
            var result = await EvaluateAsync(path, run);

            Assert.Equal("Incomplete", result.Metadata["EvaluatorExecutionStatus"]);
            Assert.DoesNotContain("DocumentationCoverage", result.Metrics.Keys);
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [Fact]
    public async Task Unexported_typescript_namespaces_do_not_expose_nested_public_members()
    {
        var path = CreateProjectPath();
        try
        {
            var run = CreateRun(path,
                [
                    CreateSymbol(path, "internal-namespace", "InternalNamespace", SemanticDeclarationRole.Module,
                        SemanticAccessibility.Module, language: "TypeScript"),
                    CreateSymbol(path, "hidden-api", "HiddenApi", SemanticDeclarationRole.Function,
                        SemanticAccessibility.Public, "internal-namespace", language: "TypeScript"),
                    CreateSymbol(path, "public-namespace", "PublicNamespace", SemanticDeclarationRole.Module,
                        SemanticAccessibility.Public, language: "TypeScript"),
                    CreateSymbol(path, "public-api", "PublicApi", SemanticDeclarationRole.Function,
                        SemanticAccessibility.Public, "public-namespace", language: "TypeScript")
                ],
                ["symbols", "documentation-evidence"],
                "TypeScript");
            var result = await EvaluateAsync(path, run, "TypeScript");

            Assert.Equal(1, result.Metrics["TotalDeclarations"]);
            Assert.Equal(1, result.Metrics["MissingDocumentation"]);
            Assert.Equal("true", result.Metadata["AnalysisComplete"]);
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [Fact]
    public async Task Public_accessors_are_counted_when_no_property_symbol_represents_them()
    {
        var path = CreateProjectPath();
        try
        {
            var run = CreateRun(path,
                [
                    CreateSymbol(path, "service", "Service", SemanticDeclarationRole.Class, SemanticAccessibility.Public),
                    CreateSymbol(path, "value-accessor", "Value", SemanticDeclarationRole.Accessor,
                        SemanticAccessibility.Public, "service")
                ]);
            var result = await EvaluateAsync(path, run);

            Assert.Equal(2, result.Metrics["TotalDeclarations"]);
            Assert.Equal(2, result.Metrics["MissingDocumentation"]);
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [Fact]
    public async Task Property_accessors_are_not_double_counted_when_property_symbol_exists()
    {
        var path = CreateProjectPath();
        try
        {
            var run = CreateRun(path,
                [
                    CreateSymbol(path, "service", "Service", SemanticDeclarationRole.Class, SemanticAccessibility.Public),
                    CreateSymbol(path, "value-property", "Value", SemanticDeclarationRole.Property,
                        SemanticAccessibility.Public, "service"),
                    CreateSymbol(path, "value-getter", "get_Value", SemanticDeclarationRole.Accessor,
                        SemanticAccessibility.Public, "service")
                ]);
            var result = await EvaluateAsync(path, run);

            Assert.Equal(2, result.Metrics["TotalDeclarations"]);
            Assert.Equal(2, result.Metrics["MissingDocumentation"]);
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [Fact]
    public async Task Gradle_kotlin_dsl_manifest_does_not_create_a_kotlin_source_requirement()
    {
        var path = CreateProjectPath();
        try
        {
            File.WriteAllText(Path.Combine(path, "pom.xml"), "<project />");
            File.WriteAllText(Path.Combine(path, "build.gradle.kts"), "plugins { }");
            var serviceFile = Path.Combine(path, "Service.java");
            File.WriteAllText(serviceFile, "public class Service { }");

            var symbol = CreateSymbol(
                path,
                "service",
                "Service",
                SemanticDeclarationRole.Class,
                SemanticAccessibility.Public,
                filePath: serviceFile,
                language: "Java");
            var run = CreateRun(
                path,
                [symbol],
                ["symbols", "documentation-evidence"],
                "Java");

            var result = await EvaluateAsync(
                path,
                run,
                language: "Java",
                includeModule: false);

            Assert.Equal("Completed", result.Metadata["EvaluatorExecutionStatus"]);
            Assert.Equal("true", result.Metadata["AnalysisComplete"]);
            Assert.Contains("DocumentationCoverage", result.Metrics.Keys);
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [Fact]
    public async Task Mixed_language_root_without_modules_requires_a_run_for_each_supported_language()
    {
        var path = CreateProjectPath();
        try
        {
            File.WriteAllText(Path.Combine(path, "Fixture.csproj"), "<Project />");
            var serviceFile = Path.Combine(path, "Service.cs");
            File.WriteAllText(serviceFile, "public class Service { }");
            File.WriteAllText(Path.Combine(path, "tool.py"), "class Tool: pass");

            var run = CreateRun(path,
                CreateSymbol(
                    path,
                    "service",
                    "Service",
                    SemanticDeclarationRole.Class,
                    SemanticAccessibility.Public,
                    filePath: serviceFile));

            var result = await EvaluateAsync(
                path,
                run,
                language: "Multi-Language",
                includeModule: false);

            Assert.Equal("Incomplete", result.Metadata["EvaluatorExecutionStatus"]);
            Assert.Equal("false", result.Metadata["AnalysisComplete"]);
            Assert.DoesNotContain("DocumentationCoverage", result.Metrics.Keys);
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    private static async Task<ArchitectureEvaluatorResult> EvaluateAsync(
        string path,
        SemanticAnalysisRun run,
        string language = "C#",
        bool includeModule = true)
    {
        var context = new ProjectArchitectureContext
        {
            ProjectName = "DocumentationFixture",
            RootPath = path,
            Language = language,
            Modules = includeModule
                ?
                [
                    new ProjectModuleContext
                    {
                        Name = "DocumentationFixture",
                        Path = path,
                        Languages = [language]
                    }
                ]
                : [],
            SemanticAnalysisRuns = [run]
        };
        context.SemanticSymbolIndex = SemanticSymbolIndex.Create(context.SemanticAnalysisRuns);
        var evaluator = new DocumentationEvaluator(NullLogger<DocumentationEvaluator>.Instance);
        return Assert.Single(await evaluator.EvaluateAsync(path, context));
    }

    private static SemanticAnalysisRun CreateRun(
        string projectPath,
        params SemanticSymbol[] symbols) =>
        CreateRun(projectPath, symbols, ["symbols", "documentation-evidence"]);

    private static SemanticAnalysisRun CreateRun(
        string projectPath,
        SemanticSymbol[] symbols,
        List<string> capabilities,
        string language = "C#") =>
        new()
        {
            RunId = Guid.NewGuid().ToString("N"),
            Language = language,
            EngineId = language == "TypeScript" ? "typescript-compiler-api" : "roslyn-csharp",
            ProjectPath = projectPath,
            Status = SemanticAnalysisStatus.Completed,
            AnalyzedFileCount = 1,
            Capabilities = capabilities,
            Symbols = symbols.ToList(),
            DocumentationEvidence = symbols.Select(symbol => new SemanticDocumentationEvidence
            {
                SymbolId = symbol.Id,
                FilePath = symbol.FilePath,
                StartLine = symbol.StartLine,
                StartColumn = symbol.StartColumn,
                AssociationStatus = SemanticDocumentationAssociationStatus.Undocumented,
                SyntaxKind = language == "TypeScript" ? "JSDoc" : "XmlDocumentation"
            }).ToList()
        };

    private static SemanticSymbol CreateSymbol(
        string projectPath,
        string id,
        string name,
        SemanticDeclarationRole role,
        SemanticAccessibility accessibility,
        string? containingSymbolId = null,
        string? filePath = null,
        string language = "C#") =>
        new()
        {
            Id = id,
            Kind = role == SemanticDeclarationRole.Class
                ? SemanticSymbolKind.Class
                : SemanticSymbolKind.Method,
            Name = name,
            QualifiedName = name,
            Language = language,
            FilePath = filePath ?? Path.Combine(projectPath, "DocumentationFixture.cs"),
            StartLine = 1,
            StartColumn = 1,
            ContainingSymbolId = containingSymbolId,
            Origin = SemanticSymbolOrigin.Source,
            DeclarationRole = role,
            EffectiveAccessibility = accessibility,
            EvidenceResolutionStatus = SemanticEvidenceResolutionStatus.Resolved
        };

    private static string CreateProjectPath()
    {
        var path = Path.Combine(Path.GetTempPath(), $"AegisDocumentation_{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }
}
