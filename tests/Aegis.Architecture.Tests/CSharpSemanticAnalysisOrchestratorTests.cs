using Aegis.Architecture.Analysis.Semantics;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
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
        var projectFile = project.Write("Orders.csproj", "<Project />");

        var adapter = new RecordingSemanticAdapter();
        var orchestrator = new CSharpSemanticAnalysisOrchestrator(
            [adapter],
            NullLogger<CSharpSemanticAnalysisOrchestrator>.Instance);
        var context = new ProjectArchitectureContext
        {
            ProjectName = "Orders",
            RootPath = project.Root,
            Language = "C#",
            Modules =
            [
                new ProjectModuleContext
                {
                    Name = "Orders",
                    Path = project.Root,
                    ProjectFile = projectFile,
                    ProjectFiles = [projectFile],
                    Languages = ["C#"],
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
        production.SourceRoots.Should().ContainSingle().Which.Should().Be(project.Root);
        production.InputDiagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == "CSharpBuildConfigurationNotEvaluated" && diagnostic.AffectsCoverage);

        tests.SourceFiles.Should().ContainSingle().Which.Should().Be(testFile);
        tests.IncludeTestCode.Should().BeTrue();
        var nestedRequest = adapter.Requests.Single(request =>
            Path.GetFullPath(request.ProjectPath) == Path.GetFullPath(nestedRoot));
        nestedRequest.SourceFiles.Should().ContainSingle().Which.Should().Be(nestedFile);
        adapter.Requests.Where(request =>
                Path.GetFullPath(request.ProjectPath) == Path.GetFullPath(project.Root))
            .SelectMany(request => request.SourceFiles).Should().NotContain(nestedFile);
        context.SemanticAnalysisRuns.Should().HaveCount(3);
    }

    [Fact]
    public async Task AnalyzeAsync_infers_root_module_when_CSharp_is_the_detected_project_language()
    {
        using var project = new TemporaryProject();
        var sourceFile = project.Write("src/Program.cs", "public static class Program { }");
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
        adapter.Requests[0].SourceFiles.Should().ContainSingle().Which.Should().Be(sourceFile);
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
