using Aegis.Architecture.Analysis.Semantics;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using FluentAssertions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class PythonDjangoFrameworkAnalyzerTests
{
    [Fact]
    public void Detects_django_from_aliased_route_import_and_model_base_with_provenance()
    {
        using var workspace = new TemporaryWorkspace();
        var source = Path.GetFullPath(workspace.WriteFile(
            "src/application.py",
            "from django.urls import path as route\n"
            + "from django.db import models as db_models\n"
            + "urlpatterns = [route('', handler)]\n"
            + "class Invoice(db_models.Model):\n    pass\n"));

        var scope = Scope(workspace.Root, source);
        var file = ParsedFile(
            source,
            [
                Import("from", "django.urls", "path", "route", 1),
                Import("from", "django.db", "models", "db_models", 2)
            ],
            [
                Fact("call", "route('', handler)", null, 3, "route"),
                Fact("classBase", "db_models.Model", null, 4)
            ]);
        var context = Context(workspace.Root, moduleFramework: "Python Standard");

        PythonDjangoFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.Framework.Should().Be("Django");
        context.DetectedFrameworks.Should().Contain("Django");
        context.FrameworkEvidence.Should().HaveCount(2);
        var evidence = context.FrameworkEvidence;
        evidence.Should().Contain(item => item.Kind == FrameworkEvidenceKind.Web);
        evidence.Should().Contain(item => item.Kind == FrameworkEvidenceKind.Persistence);
        evidence.Should().OnlyContain(item => !item.IsTestOnly);
        evidence.Should().OnlyContain(item =>
            item.Provenance.Single().AnalyzerId == "python-django-framework-analyzer"
            && item.Provenance.Single().Source == SemanticEvidenceSource.Parser
            && item.Provenance.Single().FilePath == source);
    }

    [Fact]
    public void Dependency_or_import_declaration_without_matching_construct_does_not_detect_django()
    {
        using var workspace = new TemporaryWorkspace();
        var source = Path.GetFullPath(workspace.WriteFile("src/application.py", "from django.urls import path\n"));
        var scope = Scope(workspace.Root, source);
        var context = Context(workspace.Root, moduleFramework: "Python Standard");
        var file = ParsedFile(source, [Import("from", "django.urls", "path", null, 1)], []);

        PythonDjangoFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.Framework.Should().Be("Python Standard");
        context.FrameworkEvidence.Should().BeEmpty();
        context.DetectedFrameworks.Should().NotContain("Django");
    }

    [Fact]
    public void Rebound_import_alias_is_not_resolved_as_a_django_api()
    {
        using var workspace = new TemporaryWorkspace();
        var source = Path.GetFullPath(workspace.WriteFile(
            "src/urls.py",
            "from django.urls import path as route\nroute = custom_route\nroute('', handler)\n"));
        var scope = Scope(workspace.Root, source);
        var file = ParsedFile(
            source,
            [Import("from", "django.urls", "path", "route", 1)],
            [
                Fact("call", "route('', handler)", null, 3, "route"),
                Fact("bindingMutation", "route = custom_route", null, 2, name: "route")
            ]);
        var context = Context(workspace.Root);

        PythonDjangoFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.FrameworkEvidence.Should().BeEmpty();
        context.Framework.Should().BeNull();
    }

    [Fact]
    public void Conditional_import_and_conditional_construct_do_not_establish_production_framework()
    {
        using var workspace = new TemporaryWorkspace();
        var source = Path.GetFullPath(workspace.WriteFile("src/urls.py", "if enabled:\n    from django.urls import path\n"));
        var scope = Scope(workspace.Root, source);
        var file = ParsedFile(
            source,
            [Import("from", "django.urls", "path", null, 2, isConditional: true)],
            [Fact("call", "path('', handler)", null, 3, "path", isConditional: true)]);
        var context = Context(workspace.Root, moduleFramework: "Python Standard");

        PythonDjangoFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.FrameworkEvidence.Should().BeEmpty();
        context.Framework.Should().Be("Python Standard");
    }

    [Fact]
    public void Test_only_django_usage_is_retained_without_promoting_production_framework()
    {
        using var workspace = new TemporaryWorkspace();
        var production = Path.GetFullPath(workspace.WriteFile("src/app.py", "def app():\n    pass\n"));
        var test = Path.GetFullPath(workspace.WriteFile(
            "tests/test_urls.py",
            "from django.urls import path\nurlpatterns = [path('', handler)]\n"));
        var scope = new PythonModuleScope
        {
            ModuleName = "sample",
            ModulePath = workspace.Root,
            SourceFiles = [production, test],
            ProductionFiles = [production],
            TestFiles = [test],
            GeneratedFiles = [],
            UnclassifiedFiles = [],
            IsComplete = true
        };
        var file = ParsedFile(
            test,
            [Import("from", "django.urls", "path", null, 1)],
            [Fact("call", "path('', handler)", null, 2, "path")]);
        var context = Context(workspace.Root, moduleFramework: "Python Standard");

        PythonDjangoFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.FrameworkEvidence.Should().ContainSingle().Which.IsTestOnly.Should().BeTrue();
        context.Framework.Should().Be("Python Standard");
        context.DetectedFrameworks.Should().NotContain("Django");
    }

    [Fact]
    public void Django_evidence_preserves_existing_frameworks_as_multi_framework()
    {
        using var workspace = new TemporaryWorkspace();
        var source = Path.GetFullPath(workspace.WriteFile(
            "src/urls.py",
            "from django.urls import path\\nurlpatterns = [path('', handler)]\\n"));
        var scope = Scope(workspace.Root, source);
        var context = Context(workspace.Root, moduleFramework: "Python Standard");
        context.Modules.Single().Frameworks.Add("FastAPI");
        context.DetectedFrameworks.Add("FastAPI");
        var file = ParsedFile(
            source,
            [Import("from", "django.urls", "path", null, 1)],
            [Fact("call", "path('', handler)", null, 2, "path")]);

        PythonDjangoFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.Modules.Single().Framework.Should().Be("Multi-Framework");
        context.Framework.Should().Be("Multi-Framework");
        context.Modules.Single().Frameworks.Should().Contain("FastAPI").And.Contain("Django");
    }

    [Fact]
    public void Incomplete_worker_facts_cannot_establish_framework_identity()
    {
        using var workspace = new TemporaryWorkspace();
        var source = Path.GetFullPath(workspace.WriteFile("src/urls.py", "from django.urls import path\npath('', handler)\n"));
        var scope = Scope(workspace.Root, source);
        var file = ParsedFile(
            source,
            [Import("from", "django.urls", "path", null, 1)],
            [Fact("call", "path('', handler)", null, 2, "path")]) with
        {
            FactsComplete = false
        };
        var context = Context(workspace.Root);

        PythonDjangoFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.FrameworkEvidence.Should().BeEmpty();
    }

    private static ProjectArchitectureContext Context(string root, string? moduleFramework = null)
    {
        var module = new ProjectModuleContext
        {
            Name = "sample",
            Path = root,
            Languages = ["Python"],
            Framework = moduleFramework
        };
        return new ProjectArchitectureContext
        {
            ProjectName = "sample",
            RootPath = root,
            Language = "Python",
            Framework = moduleFramework,
            Modules = [module]
        };
    }

    private static PythonModuleScope Scope(string root, string productionFile) => new()
    {
        ModuleName = "sample",
        ModulePath = root,
        SourceFiles = [productionFile],
        ProductionFiles = [productionFile],
        TestFiles = [],
        GeneratedFiles = [],
        UnclassifiedFiles = [],
        IsComplete = true
    };

    private static PythonWorkerAnalysisResult Result(PythonWorkerFileResult file) => new()
    {
        EngineId = "cpython-ast-symtable-tokenize",
        EngineVersion = "3.14.0",
        Files = [file],
        AnalyzedFileCount = 1,
        IncompleteFileCount = 0,
        FactLimitExceeded = false
    };

    private static PythonWorkerFileResult ParsedFile(
        string path,
        IReadOnlyList<PythonWorkerImport> imports,
        IReadOnlyList<PythonWorkerSyntaxFact> facts) => new()
    {
        Path = path,
        SourceText = string.Empty,
        Status = "parsed",
        FactsComplete = true,
        Imports = imports,
        SyntaxFacts = facts
    };

    private static PythonWorkerImport Import(
        string kind,
        string module,
        string name,
        string? alias,
        int line,
        bool isConditional = false) => new()
    {
        Kind = kind,
        Module = module,
        Name = name,
        Alias = alias,
        Level = 0,
        Scope = string.Empty,
        ModuleLevel = !isConditional,
        IsConditional = isConditional,
        Line = line,
        Column = 0
    };

    private static PythonWorkerSyntaxFact Fact(
        string kind,
        string expression,
        string? scope,
        int line,
        string? callee = null,
        bool isConditional = false,
        string? name = null) => new()
    {
        Kind = kind,
        Expression = expression,
        Scope = scope ?? string.Empty,
        Line = line,
        Column = 0,
        Callee = callee,
        IsConditional = isConditional,
        Name = name
    };

    private sealed class TemporaryWorkspace : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), $"aegis-python-django-{Guid.NewGuid():N}");

        public TemporaryWorkspace() => Directory.CreateDirectory(Root);

        public string WriteFile(string relativePath, string content)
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
