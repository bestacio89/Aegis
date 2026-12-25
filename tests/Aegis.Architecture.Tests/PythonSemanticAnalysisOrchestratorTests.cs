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

    [Fact]
    public async Task Standalone_analysis_consumes_execution_local_django_syntax_evidence()
    {
        using var workspace = new TemporaryWorkspace();
        var productionRoot = workspace.CreateDirectory("src");
        var sourceFile = Path.GetFullPath(workspace.WriteFile(
            "src/urls.py",
            "from django.urls import path\\nurlpatterns = [path('', handler)]\\n"));
        var module = new ProjectModuleContext
        {
            Name = "sample",
            Path = workspace.Root,
            Languages = ["Python"],
            Framework = "Python Standard",
            SourceRoots =
            [
                SourceRoot(productionRoot, ProjectSourceRootOwnership.Production)
            ]
        };
        var context = new ProjectArchitectureContext
        {
            ProjectName = "sample",
            RootPath = workspace.Root,
            Language = "Python",
            Framework = "Python Standard",
            Modules = [module]
        };
        var worker = new FakePythonWorkerClient(sourceFile);
        var orchestrator = new PythonSemanticAnalysisOrchestrator(
            new SemanticAnalysisCoordinator([new PythonSemanticAnalysisAdapter(worker)]),
            new PythonModuleDiscovery(),
            NullLogger<PythonSemanticAnalysisOrchestrator>.Instance);

        await orchestrator.AnalyzeAsync(context);

        context.SemanticAnalysisRuns.Should().ContainSingle()
            .Which.Status.Should().BeOneOf(
                SemanticAnalysisStatus.Completed,
                SemanticAnalysisStatus.PartiallyCompleted);
        context.Framework.Should().Be("Django");
        module.Framework.Should().Be("Django");
        context.FrameworkEvidence.Should().ContainSingle(evidence =>
            evidence.Name == "Django"
            && evidence.Kind == FrameworkEvidenceKind.Web
            && !evidence.IsTestOnly
            && evidence.Provenance.Single().FilePath == sourceFile);
    }

    [Fact]
    public async Task Standalone_analysis_consumes_execution_local_fastapi_syntax_evidence()
    {
        using var workspace = new TemporaryWorkspace();
        var productionRoot = workspace.CreateDirectory("src");
        var sourceFile = Path.GetFullPath(workspace.WriteFile(
            "src/application.py",
            "from fastapi import FastAPI\\napp = FastAPI()\\n"));
        var module = new ProjectModuleContext
        {
            Name = "sample",
            Path = workspace.Root,
            Languages = ["Python"],
            Framework = "Python Standard",
            SourceRoots =
            [
                SourceRoot(productionRoot, ProjectSourceRootOwnership.Production)
            ]
        };
        var context = new ProjectArchitectureContext
        {
            ProjectName = "sample",
            RootPath = workspace.Root,
            Language = "Python",
            Framework = "Python Standard",
            Modules = [module]
        };
        var orchestrator = new PythonSemanticAnalysisOrchestrator(
            new SemanticAnalysisCoordinator([new PythonSemanticAnalysisAdapter(new FakeFastApiWorkerClient(sourceFile))]),
            new PythonModuleDiscovery(),
            NullLogger<PythonSemanticAnalysisOrchestrator>.Instance);

        await orchestrator.AnalyzeAsync(context);

        context.SemanticAnalysisRuns.Should().ContainSingle()
            .Which.Status.Should().BeOneOf(
                SemanticAnalysisStatus.Completed,
                SemanticAnalysisStatus.PartiallyCompleted);
        context.Framework.Should().Be("FastAPI");
        module.Framework.Should().Be("FastAPI");
        context.FrameworkEvidence.Should().ContainSingle(evidence =>
            evidence.Name == "FastAPI"
            && evidence.Kind == FrameworkEvidenceKind.Application
            && !evidence.IsTestOnly
            && evidence.Provenance.Single().FilePath == sourceFile);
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

    private sealed class FakePythonWorkerClient(string sourceFile) : IPythonWorkerClient
    {
        public bool IsConfigured => true;

        public ValueTask<PythonWorkerAnalysisResult> AnalyzeAsync(
            IReadOnlyList<string> sourceFiles,
            string projectPath,
            CancellationToken cancellationToken = default)
        {
            sourceFiles.Should().ContainSingle().Which.Should().Be(sourceFile);
            return ValueTask.FromResult(new PythonWorkerAnalysisResult
            {
                EngineId = "cpython-ast-symtable-tokenize",
                EngineVersion = "3.14.0",
                Files =
                [
                    new PythonWorkerFileResult
                    {
                        Path = sourceFile,
                        SourceText = "from django.urls import path\\nurlpatterns = [path('', handler)]\\n",
                        Status = "parsed",
                        FactsComplete = true,
                        ExportsComplete = true,
                        Imports =
                        [
                            new PythonWorkerImport
                            {
                                Kind = "from",
                                Module = "django.urls",
                                Name = "path",
                                Level = 0,
                                ModuleLevel = true,
                                Line = 1,
                                Column = 0
                            }
                        ],
                        SyntaxFacts =
                        [
                            new PythonWorkerSyntaxFact
                            {
                                Kind = "call",
                                Expression = "path('', handler)",
                                Callee = "path",
                                Line = 2,
                                Column = 15
                            }
                        ]
                    }
                ],
                AnalyzedFileCount = 1,
                IncompleteFileCount = 0,
                FactLimitExceeded = false
            });
        }
    }

    private sealed class FakeFastApiWorkerClient(string sourceFile) : IPythonWorkerClient
    {
        public bool IsConfigured => true;

        public ValueTask<PythonWorkerAnalysisResult> AnalyzeAsync(
            IReadOnlyList<string> sourceFiles,
            string projectPath,
            CancellationToken cancellationToken = default)
        {
            sourceFiles.Should().ContainSingle().Which.Should().Be(sourceFile);
            return ValueTask.FromResult(new PythonWorkerAnalysisResult
            {
                EngineId = "cpython-ast-symtable-tokenize",
                EngineVersion = "3.14.0",
                Files =
                [
                    new PythonWorkerFileResult
                    {
                        Path = sourceFile,
                        SourceText = "from fastapi import FastAPI\\napp = FastAPI()\\n",
                        Status = "parsed",
                        FactsComplete = true,
                        ExportsComplete = true,
                        Imports =
                        [
                            new PythonWorkerImport
                            {
                                Kind = "from",
                                Module = "fastapi",
                                Name = "FastAPI",
                                Level = 0,
                                ModuleLevel = true,
                                Line = 1,
                                Column = 0
                            }
                        ],
                        SyntaxFacts =
                        [
                            new PythonWorkerSyntaxFact
                            {
                                Kind = "call",
                                Expression = "FastAPI()",
                                Callee = "FastAPI",
                                Line = 2,
                                Column = 6
                            }
                        ]
                    }
                ],
                AnalyzedFileCount = 1,
                IncompleteFileCount = 0,
                FactLimitExceeded = false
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
