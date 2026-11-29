using Aegis.Architecture.Analysis.Semantics;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class TypeScriptSemanticAnalysisOrchestratorTests
{
    [Fact]
    public async Task TypeScript_scope_uses_its_declared_configuration_and_excludes_nested_modules()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var source = Path.Combine(root, "src");
        var nested = Path.Combine(root, "packages", "nested");
        Directory.CreateDirectory(source);
        Directory.CreateDirectory(nested);
        var sourceFile = Path.Combine(source, "entry.ts");
        var testSourceFile = Path.Combine(source, "entry.test.ts");
        var nestedFile = Path.Combine(nested, "nested.ts");
        var config = Path.Combine(root, "tsconfig.json");
        await File.WriteAllTextAsync(sourceFile, "export class Entry {}");
        await File.WriteAllTextAsync(testSourceFile, "export class EntryTests {}");
        await File.WriteAllTextAsync(nestedFile, "export class Nested {}");
        await File.WriteAllTextAsync(config, """{"compilerOptions":{"strict":true},"include":["src/**/*.ts"]}""");
        await File.WriteAllTextAsync(Path.Combine(root, "package.json"), """{"name":"root"}""");
        await File.WriteAllTextAsync(Path.Combine(nested, "package.json"), """{"name":"nested"}""");

        try
        {
            var adapter = new RecordingSemanticAdapter("TypeScript");
            var orchestrator = new TypeScriptSemanticAnalysisOrchestrator(
                [adapter], NullLogger<TypeScriptSemanticAnalysisOrchestrator>.Instance);
            var context = new ProjectArchitectureContext
            {
                ProjectName = "root", RootPath = root, Language = "TypeScript",
                Modules =
                [
                    new ProjectModuleContext { Name = "root", Path = root, Languages = ["TypeScript"] },
                    new ProjectModuleContext { Name = "nested", Path = nested, Languages = ["TypeScript"] }
                ]
            };

            await orchestrator.AnalyzeAsync(context);

            adapter.Requests.Should().HaveCount(3);
            var rootProductionRequest = adapter.Requests.Single(request =>
                request.ProjectPath == root && request.SourceSetNames.Contains("production"));
            var rootTestRequest = adapter.Requests.Single(request =>
                request.ProjectPath == root && request.SourceSetNames.Contains("test"));
            rootProductionRequest.Language.Should().Be("TypeScript");
            rootProductionRequest.TargetName.Should().Be("tsconfig.json");
            rootProductionRequest.ProviderOptions["typescript.configPath"].Should().Be(config);
            rootProductionRequest.ProviderOptions["typescript.sourceScope"].Should().Be("production");
            rootProductionRequest.IncludeTestCode.Should().BeFalse();
            rootProductionRequest.SourceFiles.Should().Contain(sourceFile);
            rootProductionRequest.SourceFiles.Should().Contain(testSourceFile);
            rootTestRequest.SourceSetNames.Should().ContainSingle().Which.Should().Be("test");
            rootTestRequest.ProviderOptions["typescript.sourceScope"].Should().Be("test");
            rootTestRequest.IncludeTestCode.Should().BeTrue();
            rootTestRequest.SourceFiles.Should().Contain(sourceFile);
            rootTestRequest.SourceFiles.Should().Contain(testSourceFile);
            adapter.Requests.Single(request => request.ProjectPath == nested).SourceFiles
                .Should().ContainSingle().Which.Should().Be(nestedFile);
            context.SemanticAnalysisRuns.Should().HaveCount(3);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task JavaScript_scope_is_registered_and_uses_jsconfig()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var sourceFile = Path.Combine(root, "entry.js");
        var config = Path.Combine(root, "jsconfig.json");
        await File.WriteAllTextAsync(sourceFile, "export class Entry {}");
        await File.WriteAllTextAsync(config, """{"compilerOptions":{"checkJs":true},"include":["*.js"]}""");

        try
        {
            var adapter = new RecordingSemanticAdapter("JavaScript");
            var orchestrator = new TypeScriptSemanticAnalysisOrchestrator(
                [adapter], NullLogger<TypeScriptSemanticAnalysisOrchestrator>.Instance);
            var javascriptOrchestrator = new JavaScriptSemanticAnalysisOrchestrator(orchestrator);
            var context = new ProjectArchitectureContext
            {
                ProjectName = "javascript", RootPath = root, Language = "JavaScript",
                Modules = [new ProjectModuleContext { Name = "javascript", Path = root, Languages = ["JavaScript"] }]
            };

            await javascriptOrchestrator.AnalyzeAsync(context);

            adapter.Requests.Should().ContainSingle();
            adapter.Requests[0].Language.Should().Be("JavaScript");
            adapter.Requests[0].TargetName.Should().Be("jsconfig.json");
            adapter.Requests[0].SourceFiles.Should().ContainSingle().Which.Should().Be(sourceFile);
            adapter.Requests[0].SourceSetNames.Should().ContainSingle().Which.Should().Be("production");
            adapter.Requests[0].ProviderOptions["typescript.sourceScope"].Should().Be("production");
            adapter.Requests[0].IncludeTestCode.Should().BeFalse();
            context.SemanticAnalysisRuns.Should().ContainSingle().Which.Language.Should().Be("JavaScript");
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Missing_compiler_configuration_is_preserved_as_partial_coverage()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        await File.WriteAllTextAsync(Path.Combine(root, "entry.ts"), "export class Entry {}");

        try
        {
            var adapter = new RecordingSemanticAdapter("TypeScript");
            var orchestrator = new TypeScriptSemanticAnalysisOrchestrator(
                [adapter], NullLogger<TypeScriptSemanticAnalysisOrchestrator>.Instance);
            var context = new ProjectArchitectureContext
            {
                ProjectName = "inferred", RootPath = root, Language = "TypeScript",
                Modules = [new ProjectModuleContext { Name = "inferred", Path = root, Languages = ["TypeScript"] }]
            };

            await orchestrator.AnalyzeAsync(context);

            var run = context.SemanticAnalysisRuns.Should().ContainSingle().Which;
            run.Status.Should().Be(SemanticAnalysisStatus.PartiallyCompleted);
            run.Diagnostics.Should().Contain(diagnostic =>
                diagnostic.Code == "TypeScriptConfigurationInferred" && diagnostic.AffectsCoverage);
        }
        finally { Directory.Delete(root, recursive: true); }
    }


    [Fact]
    public async Task Root_owned_sources_are_analysed_without_absorbing_unrelated_nested_modules()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var source = Path.Combine(root, "src");
        var nested = Path.Combine(root, "packages", "dotnet-module");
        Directory.CreateDirectory(source);
        Directory.CreateDirectory(Path.Combine(nested, "src"));
        var rootSource = Path.Combine(source, "entry.ts");
        var nestedSource = Path.Combine(nested, "ignored.ts");
        await File.WriteAllTextAsync(rootSource, "export class RootEntry {}");
        await File.WriteAllTextAsync(nestedSource, "export class NestedEntry {}");
        await File.WriteAllTextAsync(Path.Combine(root, "tsconfig.json"),
            """{"compilerOptions":{"strict":true},"include":["src/**/*.ts"]}""");

        try
        {
            var adapter = new RecordingSemanticAdapter("TypeScript");
            var orchestrator = new TypeScriptSemanticAnalysisOrchestrator(
                [adapter], NullLogger<TypeScriptSemanticAnalysisOrchestrator>.Instance);
            var context = new ProjectArchitectureContext
            {
                ProjectName = "workspace",
                RootPath = root,
                Language = "Multi-Language",
                Modules =
                [
                    new ProjectModuleContext
                    {
                        Name = "dotnet-module",
                        Path = nested,
                        Languages = ["C#"]
                    }
                ]
            };

            await orchestrator.AnalyzeAsync(context);

            adapter.Requests.Should().ContainSingle();
            adapter.Requests[0].ProjectPath.Should().Be(root);
            adapter.Requests[0].SourceFiles.Should().ContainSingle().Which.Should().Be(rootSource);
            adapter.Requests[0].SourceFiles.Should().NotContain(nestedSource);
            context.SemanticAnalysisRuns.Should().ContainSingle()
                .Which.Language.Should().Be("TypeScript");
            context.Modules.Should().Contain(module =>
                Path.GetFullPath(module.Path) == Path.GetFullPath(root)
                && module.Languages.Contains("TypeScript", StringComparer.OrdinalIgnoreCase));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed class RecordingSemanticAdapter(string language) : ISemanticAnalysisAdapter
    {
        public List<SemanticAnalysisRequest> Requests { get; } = [];
        public string AdapterId => $"fixture-{language.ToLowerInvariant()}";
        public string Language => language;
        public IReadOnlyCollection<string> SupportedCapabilities => ["symbols", "relationships", "compiler-diagnostics"];
        public bool CanAnalyze(SemanticAnalysisRequest request) => request.Language == language;

        public ValueTask<SemanticAnalysisRun> AnalyzeAsync(SemanticAnalysisRequest request,
            CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return ValueTask.FromResult(new SemanticAnalysisRun
            {
                RunId = Guid.NewGuid().ToString("N"), Language = language, EngineId = AdapterId,
                ProjectPath = request.ProjectPath, TargetName = request.TargetName,
                Status = SemanticAnalysisStatus.Completed, AnalyzedFileCount = request.SourceFiles.Count,
                Capabilities = ["symbols", "relationships", "compiler-diagnostics"]
            });
        }
    }
}
