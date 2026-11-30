using Aegis.Architecture.Evaluators.Naming.Analysis;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using FluentAssertions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class SemanticNamingDeclarationProjectorTests
{
    [Fact]
    public void Project_maps_roles_and_deduplicates_same_identity_across_runs()
    {
        using var project = new TemporaryProject();
        var file = project.Write("src/Widget.kt", "class Widget");
        var symbols = new[]
        {
            Symbol("type-1", "Widget", file, SemanticDeclarationRole.Class, "Kotlin"),
            Symbol("property-1", "displayName", file, SemanticDeclarationRole.Property, "Kotlin"),
            Symbol("function-1", "loadData", file, SemanticDeclarationRole.Function, "Kotlin"),
            Symbol("constant-1", "MAX_SIZE", file, SemanticDeclarationRole.Constant, "Kotlin"),
            Symbol("constructor-1", "Widget", file, SemanticDeclarationRole.Constructor, "Kotlin"),
            Symbol("accessor-1", "getDisplayName", file, SemanticDeclarationRole.Accessor, "Kotlin")
        };
        var first = Run(project.Root, "Kotlin", "K2", symbols);
        var second = Run(project.Root, "Kotlin", "K2", symbols);
        var projection = new SemanticNamingDeclarationProjector()
            .Project(SemanticSymbolIndex.Create([first, second]), project.Root);

        projection.Diagnostics.Should().BeEmpty();
        var declarations = projection.ForFile(file);
        declarations.Should().HaveCount(4);
        declarations.Should().Contain(item => item.Kind == NamingDeclarationKind.Type);
        declarations.Should().Contain(item => item.Kind == NamingDeclarationKind.Property);
        declarations.Should().Contain(item => item.Kind == NamingDeclarationKind.Method);
        declarations.Should().Contain(item => item.Kind == NamingDeclarationKind.Constant);
    }

    [Fact]
    public void Project_excludes_observed_ambiguous_and_unavailable_evidence()
    {
        using var project = new TemporaryProject();
        var file = project.Write("src/Widget.ts", "export class Widget {}");
        var run = Run(project.Root, "TypeScript", "ts", [
            Symbol("declared", "Widget", file, SemanticDeclarationRole.Class, "TypeScript"),
            Symbol("observed", "Observed", file, SemanticDeclarationRole.Class, "TypeScript", SemanticEvidenceResolutionStatus.Observed),
            Symbol("ambiguous", "Ambiguous", file, SemanticDeclarationRole.Class, "TypeScript", SemanticEvidenceResolutionStatus.Ambiguous),
            Symbol("unavailable", "Unavailable", file, SemanticDeclarationRole.Class, "TypeScript", SemanticEvidenceResolutionStatus.Unavailable)
        ]);
        var projection = new SemanticNamingDeclarationProjector()
            .Project(SemanticSymbolIndex.Create([run]), project.Root);

        projection.ForFile(file).Should().ContainSingle();
        projection.Diagnostics.Should().HaveCount(3);
        projection.Diagnostics.Should().Contain(item => item.Code == "SEMANTIC_EVIDENCE_OBSERVED");
        projection.Diagnostics.Should().Contain(item => item.Code == "SEMANTIC_EVIDENCE_AMBIGUOUS");
        projection.Diagnostics.Should().Contain(item => item.Code == "SEMANTIC_EVIDENCE_UNAVAILABLE");
    }

    [Fact]
    public void Project_excludes_conflicting_identity_instead_of_selecting_a_candidate()
    {
        using var project = new TemporaryProject();
        var first = project.Write("src/First.cs", "class First");
        var second = project.Write("src/Second.cs", "class Second");
        var run = Run(project.Root, "C#", "Roslyn", [
            Symbol("same", "First", first, SemanticDeclarationRole.Class, "C#"),
            Symbol("same", "Second", second, SemanticDeclarationRole.Class, "C#")
        ]);
        var projection = new SemanticNamingDeclarationProjector()
            .Project(SemanticSymbolIndex.Create([run]), project.Root);

        projection.ForFile(first).Should().BeEmpty();
        projection.ForFile(second).Should().BeEmpty();
        projection.Diagnostics.Should().Contain(item =>
            item.Code == "SEMANTIC_IDENTITY_CONFLICT" && item.FilePath == first);
        projection.Diagnostics.Should().Contain(item =>
            item.Code == "SEMANTIC_IDENTITY_CONFLICT" && item.FilePath == second);
    }

    [Fact]
    public void Project_reports_missing_language_provider_per_file_in_mixed_language_projects()
    {
        using var project = new TemporaryProject();
        var csharpFile = project.Write("src/Widget.cs", "public sealed class Widget {}");
        var pythonFile = project.Write("scripts/widget.py", "class Widget: pass");
        var run = Run(project.Root, "C#", "Roslyn", [
            Symbol("widget", "Widget", csharpFile, SemanticDeclarationRole.Class, "C#")
        ]);

        var projection = new SemanticNamingDeclarationProjector()
            .Project(
                SemanticSymbolIndex.Create([run]),
                project.Root,
                hasSemanticRuns: true,
                semanticRuns: [run],
                sourceFiles: [csharpFile, pythonFile]);

        projection.ForFile(csharpFile).Should().ContainSingle();
        projection.ForFile(pythonFile).Should().BeEmpty();
        projection.Diagnostics.Should().ContainSingle(item =>
            item.Code == "SEMANTIC_ANALYSIS_UNAVAILABLE_FOR_FILE"
            && item.FilePath == pythonFile);
    }

    [Fact]
    public void Project_does_not_use_a_production_run_as_coverage_for_test_source_files()
    {
        using var project = new TemporaryProject();
        var productionFile = project.Write("src/Widget.cs", "public sealed class Widget {}");
        var testFile = project.Write("tests/WidgetTests.cs", "public sealed class WidgetTests {}");
        var run = Run(project.Root, "C#", "Roslyn", [
            Symbol("widget", "Widget", productionFile, SemanticDeclarationRole.Class, "C#")
        ]);
        run.SourceSetNames.Add("production");

        var projection = new SemanticNamingDeclarationProjector()
            .Project(
                SemanticSymbolIndex.Create([run]),
                project.Root,
                hasSemanticRuns: true,
                semanticRuns: [run],
                sourceFiles: [productionFile, testFile]);

        projection.ForFile(productionFile).Should().ContainSingle();
        projection.ForFile(testFile).Should().BeEmpty();
        projection.Diagnostics.Should().ContainSingle(item =>
            item.Code == "SEMANTIC_ANALYSIS_UNAVAILABLE_FOR_FILE"
            && item.FilePath == testFile);
    }

    [Fact]
    public void Project_recognizes_kotlin_multiplatform_test_source_sets()
    {
        using var project = new TemporaryProject();
        var productionFile = project.Write("src/commonMain/kotlin/Widget.kt", "class Widget");
        var testFile = project.Write("src/commonTest/kotlin/WidgetTest.kt", "class WidgetTest");
        var run = Run(project.Root, "Kotlin", "K2", [
            Symbol("widget", "Widget", productionFile, SemanticDeclarationRole.Class, "Kotlin")
        ]);
        run.SourceSetNames.Add("commonMain");

        var projection = new SemanticNamingDeclarationProjector()
            .Project(
                SemanticSymbolIndex.Create([run]),
                project.Root,
                hasSemanticRuns: true,
                semanticRuns: [run],
                sourceFiles: [productionFile, testFile]);

        projection.ForFile(productionFile).Should().ContainSingle();
        projection.ForFile(testFile).Should().BeEmpty();
        projection.Diagnostics.Should().ContainSingle(item =>
            item.Code == "SEMANTIC_ANALYSIS_UNAVAILABLE_FOR_FILE"
            && item.FilePath == testFile);
    }

    [Fact]
    public void Project_reports_absent_semantic_runs_as_unavailable()
    {
        using var project = new TemporaryProject();
        var projection = new SemanticNamingDeclarationProjector()
            .Project(SemanticSymbolIndex.Create([]), project.Root, hasSemanticRuns: false);

        projection.Diagnostics.Should().ContainSingle(item => item.Code == "SEMANTIC_ANALYSIS_NOT_REQUESTED");
    }

    private static SemanticAnalysisRun Run(string root, string language, string engine, IEnumerable<SemanticSymbol> symbols) => new()
    {
        RunId = Guid.NewGuid().ToString("N"),
        Language = language,
        EngineId = engine,
        ProjectPath = root,
        Status = SemanticAnalysisStatus.Completed,
        Symbols = symbols.ToList()
    };

    private static SemanticSymbol Symbol(string id, string name, string file, SemanticDeclarationRole role,
        string language, SemanticEvidenceResolutionStatus status = SemanticEvidenceResolutionStatus.Resolved) => new()
    {
        Id = id,
        Name = name,
        QualifiedName = name,
        Language = language,
        ProjectPath = Path.GetDirectoryName(file)!,
        FilePath = file,
        StartLine = 1,
        StartColumn = 1,
        Origin = SemanticSymbolOrigin.Source,
        DeclarationRole = role,
        EffectiveAccessibility = SemanticAccessibility.Public,
        EvidenceResolutionStatus = status,
        IsPublic = true
    };

    private sealed class TemporaryProject : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), $"AegisSemanticNaming_{Guid.NewGuid():N}");
        public TemporaryProject() => Directory.CreateDirectory(Root);
        public string Write(string relativePath, string content)
        {
            var path = Path.Combine(Root, relativePath);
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
