using Aegis.Architecture.Analysis.Semantics;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class PythonSemanticAnalysisOrchestratorTests
{
    [Fact]
    public async Task Builds_one_combined_worker_request_without_promoting_unknown_ownership()
    {
        using var workspace = new TemporaryWorkspace();
        var productionRoot = workspace.CreateDirectory("src");
        var testRoot = workspace.CreateDirectory("tests");
        var unknownRoot = workspace.CreateDirectory("scripts");
        var productionFile = Path.GetFullPath(workspace.WriteFile("src/application.py", "class Application:\n    pass\n"));
        var testFile = Path.GetFullPath(workspace.WriteFile("tests/test_application.py", "def test_application():\n    pass\n"));
        var unknownFile = Path.GetFullPath(workspace.WriteFile("scripts/release.py", "def release():\n    pass\n"));
        workspace.WriteFile("requirements.txt", "fastapi>=0.110\n");

        var module = new ProjectModuleContext
        {
            Name = "sample",
            Path = workspace.Root,
            Languages = ["Python"],
            SourceRoots =
            [
                SourceRoot(productionRoot, ProjectSourceRootOwnership.Production),
                SourceRoot(testRoot, ProjectSourceRootOwnership.Test),
                SourceRoot(unknownRoot, ProjectSourceRootOwnership.Unknown)
            ]
        };
        var context = new ProjectArchitectureContext
        {
            ProjectName = "sample",
            RootPath = workspace.Root,
            Language = "Python",
            Modules = [module]
        };
        var adapter = new CapturingAdapter();
        var coordinator = new SemanticAnalysisCoordinator([adapter]);
        var orchestrator = new PythonSemanticAnalysisOrchestrator(
            coordinator,
            new PythonModuleDiscovery(),
            NullLogger<PythonSemanticAnalysisOrchestrator>.Instance);

        await orchestrator.AnalyzeAsync(context);

        adapter.Request.Should().NotBeNull();
        adapter.Request!.SourceFiles.Should().BeEquivalentTo([productionFile, testFile]);
        adapter.Request.SourceSetNames.Should().BeEquivalentTo(["production", "test"]);
        adapter.Request.IncludeTestCode.Should().BeTrue();
        adapter.Request.ProviderOptions.Should().ContainKey("python.moduleScopes");
        context.DependencyEvidence.Should().ContainSingle(dependency =>
            dependency.Name == "fastapi"
            && dependency.Ecosystem == "PyPI"
            && dependency.Scope == "Production"
            && dependency.ResolutionStatus == DependencyResolutionStatus.Declared);

        var scope = System.Text.Json.JsonSerializer.Deserialize<PythonModuleScope[]>(
            adapter.Request.ProviderOptions["python.moduleScopes"],
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!.Should().ContainSingle().Subject;
        scope.ProductionFiles.Should().ContainSingle().Which.Should().Be(productionFile);
        scope.TestFiles.Should().ContainSingle().Which.Should().Be(testFile);
        scope.UnclassifiedFiles.Should().ContainSingle().Which.Should().Be(unknownFile);
        scope.IsComplete.Should().BeFalse();
    }

    private static ProjectSourceRoot SourceRoot(
        string path,
        ProjectSourceRootOwnership ownership) =>
        new()
        {
            Directory = path,
            Ownership = ownership,
            Origin = ProjectSourceRootOrigin.Explicit,
            Languages = ["Python"]
        };

    private sealed class CapturingAdapter : ISemanticAnalysisAdapter
    {
        public SemanticAnalysisRequest? Request { get; private set; }

        public string AdapterId => "python-test-adapter";
        public string Language => "Python";
        public IReadOnlyCollection<string> SupportedCapabilities => [];

        public bool CanAnalyze(SemanticAnalysisRequest request) =>
            request.Language.Equals("Python", StringComparison.OrdinalIgnoreCase)
            && request.SourceFiles.Count > 0;

        public ValueTask<SemanticAnalysisRun> AnalyzeAsync(
            SemanticAnalysisRequest request,
            CancellationToken cancellationToken = default)
        {
            Request = request;
            var now = DateTimeOffset.UtcNow;
            return ValueTask.FromResult(new SemanticAnalysisRun
            {
                RunId = "python-orchestrator-test",
                Language = "Python",
                EngineId = AdapterId,
                ProjectPath = request.ProjectPath,
                SourceSetNames = request.SourceSetNames.ToList(),
                Status = SemanticAnalysisStatus.Completed,
                StartedAtUtc = now,
                CompletedAtUtc = now
            });
        }
    }

    private sealed class TemporaryWorkspace : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), $"aegis-python-orchestrator-{Guid.NewGuid():N}");

        public TemporaryWorkspace() => Directory.CreateDirectory(Root);

        public string CreateDirectory(string relativePath)
        {
            var path = Path.Combine(Root, relativePath);
            Directory.CreateDirectory(path);
            return path;
        }

        public string WriteFile(string relativePath, string content)
        {
            var path = Path.Combine(Root, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            System.IO.File.WriteAllText(path, content);
            return path;
        }

        public void Dispose()
        {
            if (Directory.Exists(Root))
                Directory.Delete(Root, recursive: true);
        }
    }
}
