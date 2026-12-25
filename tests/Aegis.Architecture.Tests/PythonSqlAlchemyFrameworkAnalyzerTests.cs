using Aegis.Architecture.Analysis.Semantics;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using FluentAssertions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class PythonSqlAlchemyFrameworkAnalyzerTests
{
    [Fact]
    public void Detects_sqlalchemy_from_declarative_base_and_orm_calls()
    {
        using var workspace = new TemporaryWorkspace();
        var source = Path.GetFullPath(workspace.WriteFile(
            "src/models.py",
            "from sqlalchemy.orm import DeclarativeBase, mapped_column, relationship\n"
            + "class Base(DeclarativeBase):\n    pass\n"
            + "class Invoice(Base):\n    id = mapped_column()\n    lines = relationship('Line')\n"));
        var scope = Scope(workspace.Root, source);
        var file = ParsedFile(
            source,
            [
                Import("from", "sqlalchemy.orm", "DeclarativeBase", null, 1),
                Import("from", "sqlalchemy.orm", "mapped_column", null, 1),
                Import("from", "sqlalchemy.orm", "relationship", null, 1)
            ],
            [
                Fact("classBase", "DeclarativeBase", string.Empty, 2),
                Fact("call", "mapped_column()", "Invoice", 4),
                Fact("call", "relationship('Line')", "Invoice", 5)
            ]);
        var context = Context(workspace.Root, "Python Standard");

        PythonSqlAlchemyFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.Framework.Should().Be("SQLAlchemy");
        context.DetectedFrameworks.Should().Contain("SQLAlchemy");
        context.FrameworkEvidence.Should().HaveCount(3);
        context.FrameworkEvidence.Should().OnlyContain(item =>
            item.Name == "SQLAlchemy"
            && item.Kind == FrameworkEvidenceKind.Persistence
            && !item.IsTestOnly
            && item.Provenance.Single().AnalyzerId == "python-sqlalchemy-framework-analyzer");
    }

    [Fact]
    public void Resolves_legacy_declarative_factory_and_module_aliases()
    {
        using var workspace = new TemporaryWorkspace();
        var source = Path.GetFullPath(workspace.WriteFile(
            "src/database.py",
            "import sqlalchemy as sa\n"
            + "import sqlalchemy.orm as orm\n"
            + "Base = orm.declarative_base()\n"
            + "engine = sa.create_engine('sqlite:///app.db')\n"
            + "query = sa.select(User)\n"));
        var scope = Scope(workspace.Root, source);
        var file = ParsedFile(
            source,
            [
                Import("import", "sqlalchemy", null, "sa", 1),
                Import("import", "sqlalchemy.orm", null, "orm", 2)
            ],
            [
                Fact("call", "orm.declarative_base()", string.Empty, 3),
                Fact("call", "sa.create_engine('sqlite:///app.db')", string.Empty, 4),
                Fact("call", "sa.select(User)", string.Empty, 5)
            ]);
        var context = Context(workspace.Root);

        PythonSqlAlchemyFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.Framework.Should().Be("SQLAlchemy");
        context.FrameworkEvidence.Should().HaveCount(3);
    }

    [Fact]
    public void Resolves_imported_session_factory_and_session_constructor()
    {
        using var workspace = new TemporaryWorkspace();
        var source = Path.GetFullPath(workspace.WriteFile(
            "src/database.py",
            "from sqlalchemy.orm import sessionmaker as make_sessions, Session\n"
            + "factory = make_sessions(bind=engine)\n"
            + "with Session(engine) as session:\n    pass\n"));
        var scope = Scope(workspace.Root, source);
        var file = ParsedFile(
            source,
            [
                Import("from", "sqlalchemy.orm", "sessionmaker", "make_sessions", 1),
                Import("from", "sqlalchemy.orm", "Session", null, 1)
            ],
            [
                Fact("call", "make_sessions(bind=engine)", string.Empty, 2),
                Fact("call", "Session(engine)", string.Empty, 3)
            ]);
        var context = Context(workspace.Root);

        PythonSqlAlchemyFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.FrameworkEvidence.Should().HaveCount(2);
        context.Framework.Should().Be("SQLAlchemy");
    }

    [Fact]
    public void Dependency_or_unused_import_does_not_establish_sqlalchemy()
    {
        using var workspace = new TemporaryWorkspace();
        var source = Path.GetFullPath(workspace.WriteFile(
            "src/application.py",
            "from sqlalchemy.orm import Session\n"));
        var scope = Scope(workspace.Root, source);
        var file = ParsedFile(
            source,
            [Import("from", "sqlalchemy.orm", "Session", null, 1)],
            []);
        var context = Context(workspace.Root, "Python Standard");

        PythonSqlAlchemyFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.Framework.Should().Be("Python Standard");
        context.FrameworkEvidence.Should().BeEmpty();
        context.DetectedFrameworks.Should().NotContain("SQLAlchemy");
    }

    [Fact]
    public void Rebound_import_binding_is_not_used_as_sqlalchemy_evidence()
    {
        using var workspace = new TemporaryWorkspace();
        var source = Path.GetFullPath(workspace.WriteFile(
            "src/database.py",
            "from sqlalchemy import create_engine as connect\n"
            + "connect = custom_factory\n"
            + "engine = connect('sqlite:///app.db')\n"));
        var scope = Scope(workspace.Root, source);
        var file = ParsedFile(
            source,
            [Import("from", "sqlalchemy", "create_engine", "connect", 1)],
            [
                Fact("call", "connect('sqlite:///app.db')", string.Empty, 3),
                Fact("bindingMutation", "connect = custom_factory", string.Empty, 2, name: "connect")
            ]);
        var context = Context(workspace.Root);

        PythonSqlAlchemyFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.FrameworkEvidence.Should().BeEmpty();
        context.Framework.Should().BeNull();
    }

    [Fact]
    public void Conditional_imports_and_calls_are_not_promoted()
    {
        using var workspace = new TemporaryWorkspace();
        var source = Path.GetFullPath(workspace.WriteFile(
            "src/database.py",
            "if enabled:\n    from sqlalchemy import create_engine\n    engine = create_engine(url)\n"));
        var scope = Scope(workspace.Root, source);
        var file = ParsedFile(
            source,
            [Import("from", "sqlalchemy", "create_engine", null, 2, isConditional: true)],
            [Fact("call", "create_engine(url)", string.Empty, 3, isConditional: true)]);
        var context = Context(workspace.Root, "Python Standard");

        PythonSqlAlchemyFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.Framework.Should().Be("Python Standard");
        context.FrameworkEvidence.Should().BeEmpty();
    }

    [Fact]
    public void Test_only_sqlalchemy_usage_is_retained_without_promoting_production_framework()
    {
        using var workspace = new TemporaryWorkspace();
        var production = Path.GetFullPath(workspace.WriteFile("src/app.py", "def app():\n    pass\n"));
        var test = Path.GetFullPath(workspace.WriteFile(
            "tests/test_database.py",
            "from sqlalchemy import create_engine\nengine = create_engine(url)\n"));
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
            [Import("from", "sqlalchemy", "create_engine", null, 1)],
            [Fact("call", "create_engine(url)", string.Empty, 2)]);
        var context = Context(workspace.Root, "Python Standard");

        PythonSqlAlchemyFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.FrameworkEvidence.Should().ContainSingle().Which.IsTestOnly.Should().BeTrue();
        context.Framework.Should().Be("Python Standard");
        context.DetectedFrameworks.Should().NotContain("SQLAlchemy");
    }

    [Fact]
    public void Incomplete_worker_facts_cannot_establish_framework_identity()
    {
        using var workspace = new TemporaryWorkspace();
        var source = Path.GetFullPath(workspace.WriteFile("src/database.py", "from sqlalchemy import create_engine\nengine = create_engine(url)\n"));
        var scope = Scope(workspace.Root, source);
        var file = ParsedFile(
            source,
            [Import("from", "sqlalchemy", "create_engine", null, 1)],
            [Fact("call", "create_engine(url)", string.Empty, 2)]) with
        {
            FactsComplete = false
        };
        var context = Context(workspace.Root);

        PythonSqlAlchemyFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.FrameworkEvidence.Should().BeEmpty();
    }

    [Fact]
    public void Duplicate_import_aliases_are_ambiguous()
    {
        using var workspace = new TemporaryWorkspace();
        var source = Path.GetFullPath(workspace.WriteFile(
            "src/database.py",
            "from sqlalchemy import create_engine as connect\n"
            + "from other_package import factory as connect\n"
            + "engine = connect(url)\n"));
        var scope = Scope(workspace.Root, source);
        var file = ParsedFile(
            source,
            [
                Import("from", "sqlalchemy", "create_engine", "connect", 1),
                Import("from", "other_package", "factory", "connect", 2)
            ],
            [Fact("call", "connect(url)", string.Empty, 3)]);
        var context = Context(workspace.Root);

        PythonSqlAlchemyFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.FrameworkEvidence.Should().BeEmpty();
        context.Framework.Should().BeNull();
    }

    [Fact]
    public void Import_declared_after_call_cannot_resolve_that_call()
    {
        using var workspace = new TemporaryWorkspace();
        var source = Path.GetFullPath(workspace.WriteFile(
            "src/database.py",
            "engine = connect(url)\n"
            + "from sqlalchemy import create_engine as connect\n"));
        var scope = Scope(workspace.Root, source);
        var file = ParsedFile(
            source,
            [Import("from", "sqlalchemy", "create_engine", "connect", 2)],
            [Fact("call", "connect(url)", string.Empty, 1)]);
        var context = Context(workspace.Root);

        PythonSqlAlchemyFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.FrameworkEvidence.Should().BeEmpty();
        context.Framework.Should().BeNull();
    }

    [Fact]
    public void Module_import_binding_is_available_to_nested_class_scope()
    {
        using var workspace = new TemporaryWorkspace();
        var source = Path.GetFullPath(workspace.WriteFile(
            "src/models.py",
            "from sqlalchemy.orm import mapped_column\n"
            + "class Invoice:\n    id = mapped_column()\n"));
        var scope = Scope(workspace.Root, source);
        var file = ParsedFile(
            source,
            [Import("from", "sqlalchemy.orm", "mapped_column", null, 1)],
            [Fact("call", "mapped_column()", "Invoice", 3)]);
        var context = Context(workspace.Root);

        PythonSqlAlchemyFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.FrameworkEvidence.Should().ContainSingle();
        context.Framework.Should().Be("SQLAlchemy");
    }

    [Fact]
    public void Nested_scope_rebinding_invalidates_inherited_module_import()
    {
        using var workspace = new TemporaryWorkspace();
        var source = Path.GetFullPath(workspace.WriteFile(
            "src/models.py",
            "from sqlalchemy.orm import mapped_column\n"
            + "class Invoice:\n    mapped_column = custom_factory\n    id = mapped_column()\n"));
        var scope = Scope(workspace.Root, source);
        var file = ParsedFile(
            source,
            [Import("from", "sqlalchemy.orm", "mapped_column", null, 1)],
            [
                Fact("bindingMutation", "mapped_column = custom_factory", "Invoice", 3, name: "mapped_column"),
                Fact("call", "mapped_column()", "Invoice", 4)
            ]);
        var context = Context(workspace.Root);

        PythonSqlAlchemyFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.FrameworkEvidence.Should().BeEmpty();
        context.Framework.Should().BeNull();
    }

    [Fact]
    public void Familiar_session_receiver_names_do_not_establish_sqlalchemy()
    {
        using var workspace = new TemporaryWorkspace();
        var source = Path.GetFullPath(workspace.WriteFile(
            "src/repository.py",
            "session.add(entity)\n"
            + "session.commit()\n"
            + "db.query(Entity)\n"));
        var scope = Scope(workspace.Root, source);
        var file = ParsedFile(
            source,
            [],
            [
                Fact("call", "session.add(entity)", string.Empty, 1),
                Fact("call", "session.commit()", string.Empty, 2),
                Fact("call", "db.query(Entity)", string.Empty, 3)
            ]);
        var context = Context(workspace.Root, "Python Standard");

        PythonSqlAlchemyFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.Framework.Should().Be("Python Standard");
        context.FrameworkEvidence.Should().BeEmpty();
    }

    [Fact]
    public void Sqlalchemy_coexists_with_existing_framework_evidence()
    {
        using var workspace = new TemporaryWorkspace();
        var source = Path.GetFullPath(workspace.WriteFile(
            "src/database.py",
            "from sqlalchemy import create_engine\nengine = create_engine(url)\n"));
        var scope = Scope(workspace.Root, source);
        var context = Context(workspace.Root, "Python Standard");
        context.Modules.Single().Frameworks.Add("FastAPI");
        context.DetectedFrameworks.Add("FastAPI");
        var file = ParsedFile(
            source,
            [Import("from", "sqlalchemy", "create_engine", null, 1)],
            [Fact("call", "create_engine(url)", string.Empty, 2)]);

        PythonSqlAlchemyFrameworkAnalyzer.Analyze(context, context.Modules.Single(), scope, Result(file));

        context.Modules.Single().Framework.Should().Be("Multi-Framework");
        context.Framework.Should().Be("Multi-Framework");
        context.Modules.Single().Frameworks.Should().Contain("FastAPI").And.Contain("SQLAlchemy");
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
        string scope,
        int line,
        bool isConditional = false,
        string? name = null) => new()
    {
        Kind = kind,
        Expression = expression,
        Scope = scope,
        Line = line,
        Column = 0,
        Callee = kind == "call" ? expression[..expression.IndexOf('(')] : null,
        IsConditional = isConditional,
        Name = name
    };

    private sealed class TemporaryWorkspace : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), $"aegis-python-sqlalchemy-{Guid.NewGuid():N}");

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
