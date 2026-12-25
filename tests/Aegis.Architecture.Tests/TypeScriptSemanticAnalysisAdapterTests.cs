using Aegis.Architecture.Analysis.Semantics;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using FluentAssertions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class TypeScriptSemanticAnalysisAdapterTests
{
    [Theory]
    [InlineData("TypeScript", "typescript-compiler-api")]
    [InlineData("JavaScript", "typescript-compiler-api-javascript")]
    public async Task Adapter_preserves_the_worker_run_and_uses_language_specific_identity(
        string language, string expectedAdapterId)
    {
        var request = new SemanticAnalysisRequest
        {
            Language = language, ProjectPath = Path.GetTempPath(),
            SourceRoots = [Path.GetTempPath()],
            SourceFiles = [Path.Combine(Path.GetTempPath(), language == "TypeScript" ? "entry.ts" : "entry.js")]
        };
        var expected = new SemanticAnalysisRun
        {
            RunId = "fixture", Language = language, EngineId = "typescript-compiler-api",
            ProjectPath = request.ProjectPath, Status = SemanticAnalysisStatus.Completed
        };
        var worker = new RecordingTypeScriptWorker(expected);
        ISemanticAnalysisAdapter adapter = language == "TypeScript"
            ? new TypeScriptSemanticAnalysisAdapter(worker)
            : new JavaScriptSemanticAnalysisAdapter(worker);

        adapter.AdapterId.Should().Be(expectedAdapterId);
        adapter.CanAnalyze(request).Should().BeTrue();
        (await adapter.AnalyzeAsync(request)).Should().BeSameAs(expected);
        worker.Requests.Should().ContainSingle().Which.Should().BeSameAs(request);
    }

    [Theory]
    [InlineData("TypeScript", "entry.js")]
    [InlineData("JavaScript", "entry.ts")]
    public void Adapter_rejects_source_scopes_owned_by_another_language(string language, string fileName)
    {
        var request = new SemanticAnalysisRequest
        {
            Language = language, ProjectPath = Path.GetTempPath(),
            SourceRoots = [Path.GetTempPath()], SourceFiles = [Path.Combine(Path.GetTempPath(), fileName)]
        };
        var adapter = language == "TypeScript"
            ? (ISemanticAnalysisAdapter)new TypeScriptSemanticAnalysisAdapter(new RecordingTypeScriptWorker())
            : new JavaScriptSemanticAnalysisAdapter(new RecordingTypeScriptWorker());

        adapter.CanAnalyze(request).Should().BeFalse();
    }


    [Fact]
    public async Task Coverage_affecting_discovery_diagnostics_make_a_completed_worker_run_partial()
    {
        var request = new SemanticAnalysisRequest
        {
            Language = "TypeScript",
            ProjectPath = Path.GetTempPath(),
            SourceRoots = [Path.GetTempPath()],
            SourceFiles = [Path.Combine(Path.GetTempPath(), "entry.ts")],
            InputDiagnostics =
            [
                new AnalysisDiagnostic
                {
                    Code = "TypeScriptSourceDiscoveryFailed",
                    Component = "fixture",
                    Message = "A source directory could not be enumerated.",
                    AffectsCoverage = true
                }
            ]
        };
        var worker = new RecordingTypeScriptWorker(new SemanticAnalysisRun
        {
            RunId = "fixture",
            Language = "TypeScript",
            EngineId = "typescript-compiler-api",
            ProjectPath = request.ProjectPath,
            Status = SemanticAnalysisStatus.Completed
        });
        var adapter = new TypeScriptSemanticAnalysisAdapter(worker);

        var run = await adapter.AnalyzeAsync(request);

        run.Status.Should().Be(SemanticAnalysisStatus.PartiallyCompleted);
        run.Diagnostics.Should().ContainSingle(diagnostic =>
            diagnostic.Code == "TypeScriptSourceDiscoveryFailed" && diagnostic.AffectsCoverage);
    }

    private sealed class RecordingTypeScriptWorker(SemanticAnalysisRun? result = null) : ITypeScriptWorkerClient
    {
        public List<SemanticAnalysisRequest> Requests { get; } = [];
        public bool IsConfigured => true;

        public ValueTask<SemanticAnalysisRun> AnalyzeAsync(SemanticAnalysisRequest request,
            CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return ValueTask.FromResult(result ?? new SemanticAnalysisRun
            {
                RunId = "fixture", Language = request.Language, EngineId = "typescript-compiler-api",
                ProjectPath = request.ProjectPath, Status = SemanticAnalysisStatus.Completed
            });
        }
    }
}
