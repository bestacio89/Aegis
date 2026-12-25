using Aegis.Architecture.Analysis.Semantics;
using Aegis.Shared.Architecture.Models;
using Aegis.Shared.Architecture.Enums;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class CSharpSemanticAnalysisOrchestratorTests
{
    [Fact]
    public async Task AnalyzeAsync_builds_separate_production_and_test_requests_and_excludes_nested_modules()
    {
        using var project = new TemporaryProject();
        var productionFile = project.Write("src/Orders.cs", "public sealed class Orders { }");
        var testFile = project.Write("tests/Orders.Tests.cs", "public sealed class OrdersTests { }");
        var nestedRoot = project.PathFor("packages/Nested");
        Directory.CreateDirectory(nestedRoot);
        var nestedFile = project.Write("packages/Nested/src/Nested.cs", "public sealed class Nested { }");
        var unrelatedFile = project.Write("misc/NotOwned.cs", "public sealed class NotOwned { }");
        var projectFile = project.Write("Orders.csproj", "<Project />");
        var productionRoot = project.PathFor("src");
        var testRoot = project.PathFor("tests");

        var adapter = new RecordingSemanticAdapter();
        var orchestrator = new CSharpSemanticAnalysisOrchestrator(
            [adapter],
            NullLogger<CSharpSemanticAnalysisOrchestrator>.Instance);
        var context = new ProjectArchitectureContext
        {
            ProjectName = "Orders",
            RootPath = project.Root,
            Language = "C#",
            DotNetProjectConfigurations = CreateRegistry(projectFile, "net10.0"),
            Modules =
            [
                new ProjectModuleContext
                {
                    Name = "Orders",
                    Path = project.Root,
                    ProjectFile = projectFile,
                    ProjectFiles = [projectFile],
                    Languages = ["C#"],
                    SourceRoots =
                    [
                        new ProjectSourceRoot
                        {
                            Directory = productionRoot,
                            Ownership = ProjectSourceRootOwnership.Production,
                            Languages = ["C#"]
                        },
                        new ProjectSourceRoot
                        {
                            Directory = testRoot,
                            Ownership = ProjectSourceRootOwnership.Test,
                            Languages = ["C#"]
                        }
                    ],
                    BuildSystem = ArchitectureBuildSystem.DotNet
                },
                new ProjectModuleContext
                {
                    Name = "Nested",
                    Path = nestedRoot,
                    Languages = ["C#"]
                }
            ]
        };

        await orchestrator.AnalyzeAsync(context);

        adapter.Requests.Should().HaveCount(3);
        var rootRequests = adapter.Requests.Where(request =>
            Path.GetFullPath(request.ProjectPath) == Path.GetFullPath(project.Root)).ToArray();
        var production = rootRequests.Single(request => request.SourceSetNames.Contains("production"));
        var tests = rootRequests.Single(request => request.SourceSetNames.Contains("test"));

        production.SourceFiles.Should().ContainSingle().Which.Should().Be(productionFile);
        production.IncludeTestCode.Should().BeFalse();
        production.BuildFiles.Should().ContainSingle().Which.Should().Be(projectFile);
        production.SourceRoots.Should().ContainSingle().Which.Should().Be(productionRoot);
        production.InputDiagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == "CSharpCompilerOptionsNotFullyEvaluated" && diagnostic.AffectsCoverage);
        production.InputDiagnostics.Should().ContainSingle(diagnostic =>
            diagnostic.Code == "CSharpCompilerOptionsNotFullyEvaluated");

        tests.SourceFiles.Should().ContainSingle().Which.Should().Be(testFile);
        tests.IncludeTestCode.Should().BeTrue();
        tests.SourceRoots.Should().ContainSingle().Which.Should().Be(testRoot);
        var nestedRequest = adapter.Requests.Single(request =>
            Path.GetFullPath(request.ProjectPath) == Path.GetFullPath(nestedRoot));
        nestedRequest.SourceFiles.Should().ContainSingle().Which.Should().Be(nestedFile);
        adapter.Requests.Where(request =>
                Path.GetFullPath(request.ProjectPath) == Path.GetFullPath(project.Root))
            .SelectMany(request => request.SourceFiles).Should().NotContain(nestedFile)
            .And.NotContain(unrelatedFile);
        context.SemanticAnalysisRuns.Should().HaveCount(3);
    }

    [Fact]
    public async Task AnalyzeAsync_infers_root_module_when_CSharp_is_the_detected_project_language()
    {
        using var project = new TemporaryProject();
        var sourceFile = project.Write("src/Program.cs", "public static class Program { }");
        var uppercaseSourceFile = project.Write("src/Uppercase.CS", "public static class Uppercase { }");
        var adapter = new RecordingSemanticAdapter();
        var orchestrator = new CSharpSemanticAnalysisOrchestrator(
            [adapter],
            NullLogger<CSharpSemanticAnalysisOrchestrator>.Instance);
        var context = new ProjectArchitectureContext
        {
            ProjectName = "ConsoleApp",
            RootPath = project.Root,
            Language = "C#"
        };

        await orchestrator.AnalyzeAsync(context);

        adapter.Requests.Should().ContainSingle();
        adapter.Requests[0].SourceFiles.Should().BeEquivalentTo([sourceFile, uppercaseSourceFile]);
        context.Modules.Should().ContainSingle(module =>
            Path.GetFullPath(module.Path) == Path.GetFullPath(project.Root)
            && module.Languages.Contains("C#", StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task AnalyzeAsync_preserves_incomplete_discovery_as_coverage_diagnostics()
    {
        using var project = new TemporaryProject();
        project.Write("App.csproj", "<Project />");
        project.Write("App.cs", "public sealed class App { }");

        var adapter = new RecordingSemanticAdapter();
        var orchestrator = new CSharpSemanticAnalysisOrchestrator(
            [adapter],
            NullLogger<CSharpSemanticAnalysisOrchestrator>.Instance);
        var context = new ProjectArchitectureContext
        {
            ProjectName = "App",
            RootPath = project.Root,
            Language = "C#",
            Modules =
            [
                new ProjectModuleContext
                {
                    Name = "App",
                    Path = project.Root,
                    ProjectFile = Path.Combine(project.Root, "App.csproj"),
                    Languages = ["C#"]
                }
            ]
        };

        await orchestrator.AnalyzeAsync(context);

        var request = adapter.Requests.Should().ContainSingle().Which;
        request.ClasspathResolutionComplete.Should().BeFalse();
        request.HasDeclaredDependencies.Should().BeFalse();
        request.InputDiagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == "CSharpBuildConfigurationNotEvaluated" && diagnostic.AffectsCoverage);
    }


    [Fact]
    public async Task AnalyzeAsync_classifies_test_support_modules_as_test_code()
    {
        using var project = new TemporaryProject();
        var supportRoot = project.PathFor("shared/TestSupport");
        var sourceFile = project.Write("shared/TestSupport/Fixtures.cs", "public sealed class Fixtures { }");
        var adapter = new RecordingSemanticAdapter();
        var orchestrator = new CSharpSemanticAnalysisOrchestrator(
            [adapter],
            NullLogger<CSharpSemanticAnalysisOrchestrator>.Instance);
        var context = new ProjectArchitectureContext
        {
            ProjectName = "Shared",
            RootPath = project.Root,
            Language = "C#",
            Modules =
            [
                new ProjectModuleContext
                {
                    Name = "TestSupport",
                    Path = supportRoot,
                    Languages = ["C#"],
                    IsTestSupport = true
                }
            ]
        };

        await orchestrator.AnalyzeAsync(context);

        var request = adapter.Requests.Should().ContainSingle().Which;
        request.SourceSetNames.Should().ContainSingle().Which.Should().Be("test");
        request.IncludeTestCode.Should().BeTrue();
        request.SourceFiles.Should().ContainSingle().Which.Should().Be(sourceFile);
    }

    [Fact]
    public async Task AnalyzeAsync_projects_target_specific_compiler_options_from_the_canonical_registry()
    {
        using var project = new TemporaryProject();
        var projectFile = project.Write("App.csproj", "<Project />");
        project.Write("App.cs", "public sealed class App { }");

        static DotNetProjectPropertyDeclaration Property(
            string name,
            string value,
            string? condition,
            string sourceFile) =>
            new(name, value, condition, sourceFile);

        var snapshot = new DotNetProjectConfigurationSnapshot(
            projectFile,
            sdk: "Microsoft.NET.Sdk",
            DotNetConfigurationEvidenceStatus.Declared,
            properties:
            [
                Property("TargetFramework", "net10.0", null, projectFile),
                Property("LangVersion", "10.0", null, projectFile),
                Property("DefineConstants", "TARGET_FLAG", null, projectFile),
                Property("Nullable", "enable", null, projectFile),
                Property("OutputType", "Library", null, projectFile),
                Property("ImplicitUsings", "enable", null, projectFile)
            ],
            targets:
            [
                new DotNetTargetConfigurationSnapshot(
                    "net10.0",
                    DotNetConfigurationEvidenceStatus.Declared,
                    properties:
                    [
                        Property("LangVersion", "10.0", null, projectFile),
                        Property("DefineConstants", "TARGET_FLAG", null, projectFile),
                        Property("Nullable", "enable", null, projectFile),
                        Property("OutputType", "Library", null, projectFile),
                        Property("ImplicitUsings", "enable", null, projectFile)
                    ])
            ]);
        var adapter = new RecordingSemanticAdapter();
        var orchestrator = new CSharpSemanticAnalysisOrchestrator(
            [adapter],
            NullLogger<CSharpSemanticAnalysisOrchestrator>.Instance);
        var context = new ProjectArchitectureContext
        {
            ProjectName = "App",
            RootPath = project.Root,
            Language = "C#",
            DotNetProjectConfigurations = new DotNetProjectConfigurationRegistry(
                System.Collections.Immutable.ImmutableArray.Create(snapshot)),
            Modules =
            [
                new ProjectModuleContext
                {
                    Name = "App",
                    Path = project.Root,
                    ProjectFile = projectFile,
                    ProjectFiles = [projectFile],
                    Languages = ["C#"]
                }
            ]
        };

        await orchestrator.AnalyzeAsync(context);

        var request = adapter.Requests.Should().ContainSingle().Which;
        request.ProviderOptions["csharp.languageVersion"].Should().Be("10.0");
        request.ProviderOptions["csharp.defineConstants"].Should().Be("TARGET_FLAG");
        request.ProviderOptions["csharp.nullable"].Should().Be("enable");
        request.ProviderOptions["csharp.outputType"].Should().Be("Library");
        request.ProviderOptions["csharp.implicitUsings"].Should().Be("enable");
    }

    [Fact]
    public async Task AnalyzeAsync_keeps_compiler_options_isolated_between_target_frameworks()
    {
        using var project = new TemporaryProject();
        var projectFile = project.Write("App.csproj", "<Project />");
        project.Write("App.cs", "public sealed class App { }");

        static DotNetProjectPropertyDeclaration Property(string name, string value, string sourceFile) =>
            new(name, value, condition: null, sourceFile);

        var snapshot = new DotNetProjectConfigurationSnapshot(
            projectFile,
            sdk: "Microsoft.NET.Sdk",
            DotNetConfigurationEvidenceStatus.Declared,
            properties:
            [
                Property("TargetFrameworks", "net8.0;net10.0", projectFile),
                Property("LangVersion", "9.0", projectFile)
            ],
            targets:
            [
                new DotNetTargetConfigurationSnapshot(
                    "net8.0",
                    DotNetConfigurationEvidenceStatus.Declared,
                    properties:
                    [
                        Property("TargetFrameworks", "net8.0;net10.0", projectFile),
                        Property("LangVersion", "9.0", projectFile)
                    ]),
                new DotNetTargetConfigurationSnapshot(
                    "net10.0",
                    DotNetConfigurationEvidenceStatus.Declared,
                    properties:
                    [
                        Property("TargetFrameworks", "net8.0;net10.0", projectFile),
                        Property("LangVersion", "10.0", projectFile)
                    ])
            ]);
        var adapter = new RecordingSemanticAdapter();
        var orchestrator = new CSharpSemanticAnalysisOrchestrator(
            [adapter],
            NullLogger<CSharpSemanticAnalysisOrchestrator>.Instance);
        var context = new ProjectArchitectureContext
        {
            ProjectName = "App",
            RootPath = project.Root,
            Language = "C#",
            DotNetProjectConfigurations = new DotNetProjectConfigurationRegistry(
                System.Collections.Immutable.ImmutableArray.Create(snapshot)),
            Modules =
            [
                new ProjectModuleContext
                {
                    Name = "App",
                    Path = project.Root,
                    ProjectFile = projectFile,
                    ProjectFiles = [projectFile],
                    Languages = ["C#"]
                }
            ]
        };

        await orchestrator.AnalyzeAsync(context);

        adapter.Requests.Should().HaveCount(2);
        adapter.Requests.Single(request => request.TargetName == "net8.0")
            .ProviderOptions["csharp.languageVersion"].Should().Be("9.0");
        adapter.Requests.Single(request => request.TargetName == "net10.0")
            .ProviderOptions.Should().NotContainKey("csharp.languageVersion");
    }

    [Fact]
    public async Task AnalyzeAsync_does_not_project_conflicting_or_conditional_compiler_properties()
    {
        using var project = new TemporaryProject();
        var projectFile = project.Write("App.csproj", "<Project />");
        project.Write("App.cs", "public sealed class App { }");

        var snapshot = new DotNetProjectConfigurationSnapshot(
            projectFile,
            sdk: "Microsoft.NET.Sdk",
            DotNetConfigurationEvidenceStatus.Declared,
            properties:
            [
                new DotNetProjectPropertyDeclaration("TargetFramework", "net10.0", null, projectFile),
                new DotNetProjectPropertyDeclaration("LangVersion", "9.0", null, projectFile),
                new DotNetProjectPropertyDeclaration("LangVersion", "10.0", null, projectFile),
                new DotNetProjectPropertyDeclaration("DefineConstants", "RELEASE_ONLY", " '$(Configuration)' == 'Release' ", projectFile)
            ]);
        var adapter = new RecordingSemanticAdapter();
        var orchestrator = new CSharpSemanticAnalysisOrchestrator(
            [adapter],
            NullLogger<CSharpSemanticAnalysisOrchestrator>.Instance);
        var context = new ProjectArchitectureContext
        {
            ProjectName = "App",
            RootPath = project.Root,
            Language = "C#",
            DotNetProjectConfigurations = new DotNetProjectConfigurationRegistry(
                System.Collections.Immutable.ImmutableArray.Create(snapshot)),
            Modules =
            [
                new ProjectModuleContext
                {
                    Name = "App",
                    Path = project.Root,
                    ProjectFile = projectFile,
                    ProjectFiles = [projectFile],
                    Languages = ["C#"]
                }
            ]
        };

        await orchestrator.AnalyzeAsync(context);

        var request = adapter.Requests.Should().ContainSingle().Which;
        request.ProviderOptions.Should().NotContainKey("csharp.languageVersion");
        request.ProviderOptions.Should().NotContainKey("csharp.defineConstants");
    }

    private static DotNetProjectConfigurationRegistry CreateRegistry(
        string projectFile,
        string targetFramework)
    {
        var snapshot = new DotNetProjectConfigurationSnapshot(
            projectFile,
            sdk: null,
            DotNetConfigurationEvidenceStatus.Declared,
            properties:
            [
                new DotNetProjectPropertyDeclaration(
                    "TargetFramework",
                    targetFramework,
                    condition: null,
                    projectFile)
            ]);
        return new DotNetProjectConfigurationRegistry(
            System.Collections.Immutable.ImmutableArray.Create(snapshot));
    }

    private sealed class RecordingSemanticAdapter : ISemanticAnalysisAdapter
    {
        public List<SemanticAnalysisRequest> Requests { get; } = [];

        public string AdapterId => "recording-csharp";
        public string Language => "C#";
        public IReadOnlyCollection<string> SupportedCapabilities =>
            ["symbols", "relationships", "compiler-diagnostics"];

        public bool CanAnalyze(SemanticAnalysisRequest request) =>
            request.Language.Equals(Language, StringComparison.OrdinalIgnoreCase);

        public ValueTask<SemanticAnalysisRun> AnalyzeAsync(
            SemanticAnalysisRequest request,
            CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            var now = DateTimeOffset.UtcNow;
            return ValueTask.FromResult(new SemanticAnalysisRun
            {
                RunId = Guid.NewGuid().ToString("N"),
                Language = Language,
                EngineId = AdapterId,
                ProjectPath = request.ProjectPath,
                TargetName = request.TargetName,
                SourceSetNames = request.SourceSetNames.ToList(),
                Status = SemanticAnalysisStatus.Completed,
                StartedAtUtc = now,
                CompletedAtUtc = now,
                AnalyzedFileCount = request.SourceFiles.Count,
                Capabilities = ["symbols", "relationships", "compiler-diagnostics"]
            });
        }
    }

    private sealed class TemporaryProject : IDisposable
    {
        public string Root { get; } = Path.Combine(
            Path.GetTempPath(),
            $"AegisCSharpSemantic_{Guid.NewGuid():N}");

        public TemporaryProject() => Directory.CreateDirectory(Root);

        public string PathFor(string relativePath) =>
            Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));

        public string Write(string relativePath, string content)
        {
            var path = PathFor(relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
            return path;
        }

        public void Dispose()
        {
            if (Directory.Exists(Root))
                Directory.Delete(Root, recursive: true);
        }
    }
}
