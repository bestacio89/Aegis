using Aegis.Architecture.Analysis.Semantics;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using FluentAssertions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class PythonFlaskFrameworkAnalyzerTests
{
    [Fact]
    public void Detects_flask_from_direct_and_aliased_application_constructors()
    {
        using var workspace = new TemporaryWorkspace();
        var source = Path.GetFullPath(workspace.WriteFile(
            "src/application.py",
            "from flask import Flask as Api, Blueprint\\n"
            + "app = Api()\\nrouter = Blueprint()\\n"));
        var scope = Scope(workspace.Root, source);
        var file = ParsedFile(
            source,
            [
                Import("from", "flask", "Flask", "Api", 1),
                Import("from", "flask", "Blueprint", null, 1)
            ],
            [
                Fact("call", "Api()", null, 2),
                Fact("call", "Blueprint()", null, 3)
            ]);
        var context = Context(workspace.Root, "Python Standard");

        PythonFlaskFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.Framework.Should().Be("Flask");
        context.DetectedFrameworks.Should().Contain("Flask");
        context.FrameworkEvidence.Should().HaveCount(2);
        context.FrameworkEvidence.Should().OnlyContain(item =>
            item.Name == "Flask"
            && item.Kind == FrameworkEvidenceKind.Application
            && !item.IsTestOnly
            && item.Provenance.Single().AnalyzerId == "python-flask-framework-analyzer");
    }

    [Fact]
    public void Resolves_module_alias_and_imported_dependency_helpers()
    {
        using var workspace = new TemporaryWorkspace();
        var source = Path.GetFullPath(workspace.WriteFile(
            "src/dependencies.py",
            "import flask as fa\\n"
            + "from flask import jsonify as render, render_template\\n"
            + "app = fa.Flask()\\n"
            + "dependency = render(provider)\\n"
            + "page = render_template(default=1)\\n"));
        var scope = Scope(workspace.Root, source);
        var file = ParsedFile(
            source,
            [
                Import("import", "flask", null, "fa", 1),
                Import("from", "flask", "jsonify", "render", 2),
                Import("from", "flask", "render_template", null, 2)
            ],
            [
                Fact("call", "fa.Flask()", null, 3),
                Fact("call", "render(provider)", null, 4),
                Fact("call", "render_template(default=1)", null, 5)
            ]);
        var context = Context(workspace.Root);

        PythonFlaskFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.Framework.Should().Be("Flask");
        context.FrameworkEvidence.Should().HaveCount(3);
        context.FrameworkEvidence.Should().Contain(item => item.Kind == FrameworkEvidenceKind.Application);
        context.FrameworkEvidence.Should().Contain(item => item.Kind == FrameworkEvidenceKind.Web);
    }

    [Fact]
    public void Dependency_declaration_or_unused_import_does_not_establish_flask()
    {
        using var workspace = new TemporaryWorkspace();
        var source = Path.GetFullPath(workspace.WriteFile(
            "src/application.py",
            "from flask import Flask\\n"));
        var scope = Scope(workspace.Root, source);
        var file = ParsedFile(
            source,
            [Import("from", "flask", "Flask", null, 1)],
            []);
        var context = Context(workspace.Root, "Python Standard");

        PythonFlaskFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.Framework.Should().Be("Python Standard");
        context.FrameworkEvidence.Should().BeEmpty();
        context.DetectedFrameworks.Should().NotContain("Flask");
    }

    [Fact]
    public void Conditional_imports_and_calls_are_not_promoted()
    {
        using var workspace = new TemporaryWorkspace();
        var source = Path.GetFullPath(workspace.WriteFile("src/application.py", "if enabled:\\n    from flask import Flask\\n"));
        var scope = Scope(workspace.Root, source);
        var file = ParsedFile(
            source,
            [Import("from", "flask", "Flask", null, 2, isConditional: true)],
            [Fact("call", "Flask()", null, 3, isConditional: true)]);
        var context = Context(workspace.Root, "Python Standard");

        PythonFlaskFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.Framework.Should().Be("Python Standard");
        context.FrameworkEvidence.Should().BeEmpty();
    }

    [Fact]
    public void Rebound_and_ambiguous_import_bindings_are_not_resolved()
    {
        using var workspace = new TemporaryWorkspace();
        var source = Path.GetFullPath(workspace.WriteFile(
            "src/application.py",
            "from flask import Flask as Api\\n"
            + "Api = custom_factory\\n"
            + "app = Api()\\n"));
        var scope = Scope(workspace.Root, source);
        var file = ParsedFile(
            source,
            [Import("from", "flask", "Flask", "Api", 1)],
            [
                Fact("call", "Api()", null, 3),
                Fact("bindingMutation", "Api = custom_factory", null, 2, name: "Api")
            ]);
        var context = Context(workspace.Root);

        PythonFlaskFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.FrameworkEvidence.Should().BeEmpty();
        context.Framework.Should().BeNull();
    }

    [Fact]
    public void Incomplete_worker_facts_cannot_establish_framework_identity()
    {
        using var workspace = new TemporaryWorkspace();
        var source = Path.GetFullPath(workspace.WriteFile("src/application.py", "from flask import Flask\\napp = Flask()\\n"));
        var scope = Scope(workspace.Root, source);
        var file = ParsedFile(
            source,
            [Import("from", "flask", "Flask", null, 1)],
            [Fact("call", "Flask()", null, 2)]) with
        {
            FactsComplete = false
        };
        var context = Context(workspace.Root);

        PythonFlaskFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.FrameworkEvidence.Should().BeEmpty();
    }

    [Fact]
    public void Test_only_flask_usage_is_retained_without_promoting_production_framework()
    {
        using var workspace = new TemporaryWorkspace();
        var production = Path.GetFullPath(workspace.WriteFile("src/app.py", "def app():\\n    pass\\n"));
        var test = Path.GetFullPath(workspace.WriteFile(
            "tests/test_app.py",
            "from flask import Flask\\napp = Flask()\\n"));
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
            [Import("from", "flask", "Flask", null, 1)],
            [Fact("call", "Flask()", null, 2)]);
        var context = Context(workspace.Root, "Python Standard");

        PythonFlaskFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.FrameworkEvidence.Should().ContainSingle().Which.IsTestOnly.Should().BeTrue();
        context.Framework.Should().Be("Python Standard");
        context.DetectedFrameworks.Should().NotContain("Flask");
    }

    [Fact]
    public void Flask_with_django_and_fastapi_produces_multi_framework()
    {
        using var workspace = new TemporaryWorkspace();
        var source = Path.GetFullPath(workspace.WriteFile("src/app.py", "from flask import Flask\\napp = Flask()\\n"));
        var scope = Scope(workspace.Root, source);
        var context = Context(workspace.Root, "Python Standard");
        context.Modules.Single().Frameworks.Add("Django");
        context.Modules.Single().Frameworks.Add("FastAPI");
        context.DetectedFrameworks.Add("Django");
        context.DetectedFrameworks.Add("FastAPI");
        var file = ParsedFile(
            source,
            [Import("from", "flask", "Flask", null, 1)],
            [Fact("call", "Flask()", null, 2)]);

        PythonFlaskFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.Modules.Single().Framework.Should().Be("Multi-Framework");
        context.Framework.Should().Be("Multi-Framework");
        context.Modules.Single().Frameworks.Should()
            .Contain("Django")
            .And.Contain("FastAPI")
            .And.Contain("Flask");
    }

    [Fact]
    public void Duplicate_local_import_aliases_are_not_resolved()
    {
        using var workspace = new TemporaryWorkspace();
        var source = Path.GetFullPath(workspace.WriteFile(
            "src/application.py",
            "from flask import Flask as Api\\n"
            + "from other_package import Factory as Api\\n"
            + "app = Api()\\n"));
        var scope = Scope(workspace.Root, source);
        var file = ParsedFile(
            source,
            [
                Import("from", "flask", "Flask", "Api", 1),
                Import("from", "other_package", "Factory", "Api", 2)
            ],
            [Fact("call", "Api()", null, 3)]);
        var context = Context(workspace.Root);

        PythonFlaskFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.FrameworkEvidence.Should().BeEmpty();
        context.Framework.Should().BeNull();
    }

    [Fact]
    public void Import_declared_after_call_cannot_resolve_that_call()
    {
        using var workspace = new TemporaryWorkspace();
        var source = Path.GetFullPath(workspace.WriteFile(
            "src/application.py",
            "app = Api()\\n"
            + "from flask import Flask as Api\\n"));
        var scope = Scope(workspace.Root, source);
        var file = ParsedFile(
            source,
            [Import("from", "flask", "Flask", "Api", 2)],
            [Fact("call", "Api()", null, 1)]);
        var context = Context(workspace.Root);

        PythonFlaskFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.FrameworkEvidence.Should().BeEmpty();
        context.Framework.Should().BeNull();
    }


    [Fact]
    public void Recognizes_imported_method_view_base()
    {
        using var workspace = new TemporaryWorkspace();
        var source = Path.GetFullPath(workspace.WriteFile(
            "src/views.py",
            "from flask.views import MethodView\\n"
            + "class ItemView(MethodView):\\n"
            + "    pass\\n"));
        var scope = Scope(workspace.Root, source);
        var file = ParsedFile(
            source,
            [Import("from", "flask.views", "MethodView", null, 1)],
            [Fact("classBase", "MethodView", null, 2)]);
        var context = Context(workspace.Root, "Python Standard");

        PythonFlaskFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.Framework.Should().Be("Flask");
        context.FrameworkEvidence.Should().ContainSingle()
            .Which.Kind.Should().Be(FrameworkEvidenceKind.Web);
    }


    [Fact]
    public void Familiar_route_receivers_do_not_establish_flask_without_imported_api_evidence()
    {
        using var workspace = new TemporaryWorkspace();
        var source = Path.GetFullPath(workspace.WriteFile(
            "src/routes.py",
            "app.route('/items')\\n"
            + "blueprint.route('/items')\\n"
            + "app.add_url_rule('/items')\\n"));
        var scope = Scope(workspace.Root, source);
        var file = ParsedFile(
            source,
            [],
            [
                Fact("call", "app.route('/items')", null, 1),
                Fact("call", "blueprint.route('/items')", null, 2),
                Fact("call", "app.add_url_rule('/items')", null, 3)
            ]);
        var context = Context(workspace.Root, "Python Standard");

        PythonFlaskFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.Framework.Should().Be("Python Standard");
        context.FrameworkEvidence.Should().BeEmpty();
        context.DetectedFrameworks.Should().NotContain("Flask");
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
        string? name,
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
        bool isConditional = false,
        string? name = null) => new()
    {
        Kind = kind,
        Expression = expression,
        Scope = scope ?? string.Empty,
        Line = line,
        Column = 0,
        Callee = kind == "call" ? expression[..expression.IndexOf('(')] : null,
        IsConditional = isConditional,
        Name = name
    };

    private sealed class TemporaryWorkspace : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), $"aegis-python-flask-{Guid.NewGuid():N}");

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
