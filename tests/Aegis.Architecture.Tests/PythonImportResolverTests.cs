using Aegis.Architecture.Analysis.Semantics;
using Aegis.Shared.Architecture.Enums;
using FluentAssertions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class PythonImportResolverTests
{
    private readonly PythonImportResolver _resolver = new();

    [Fact]
    public void Resolve_resolves_absolute_module_imports_without_selecting_parent_module()
    {
        using var workspace = new PythonTestWorkspace();
        var app = workspace.Write("src/app.py");
        var target = workspace.Write("src/package/module.py");
        var index = workspace.CreateIndex();

        var results = _resolver.Resolve(index,
            [Import(app, PythonImportKind.Import, "package.module")],
            []);

        results.Should().ContainSingle().Which.Status.Should().Be(SemanticResolutionStatus.Resolved);
        results[0].TargetModuleName.Should().Be("package.module");
        results[0].TargetModules.Single().Locations.Single().SourceFilePath.Should().Be(target);
    }

    [Fact]
    public void Resolve_resolves_relative_imports_from_regular_package_context()
    {
        using var workspace = new PythonTestWorkspace();
        var packageInitializer = workspace.Write("src/billing/__init__.py");
        var handler = workspace.Write("src/billing/api/handler.py");
        workspace.Write("src/billing/shared/types.py");
        var index = workspace.CreateIndex();

        var results = _resolver.Resolve(index,
            [Import(handler, PythonImportKind.From, "shared.types", name: "Invoice", level: 2)],
            [Declaration(workspace.PathOf("src/billing/shared/types.py"), "Invoice")]);

        results.Should().ContainSingle().Which.Status.Should().Be(SemanticResolutionStatus.Resolved);
        results[0].SourceModuleName.Should().Be("billing.api.handler");
        results[0].TargetModuleName.Should().Be("billing.shared.types");
        results[0].TargetDeclarations.Should().ContainSingle();
        packageInitializer.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Resolve_resolves_imported_module_level_declarations()
    {
        using var workspace = new PythonTestWorkspace();
        var source = workspace.Write("src/app.py");
        var target = workspace.Write("src/services/billing.py");
        var index = workspace.CreateIndex();

        var results = _resolver.Resolve(index,
            [Import(source, PythonImportKind.From, "services.billing", "BillingService")],
            [Declaration(target, "BillingService")]);

        results.Should().ContainSingle().Which.Status.Should().Be(SemanticResolutionStatus.Resolved);
        results[0].TargetDeclarations.Should().ContainSingle().Which.Name.Should().Be("BillingService");
    }

    [Fact]
    public void Resolve_follows_explicit_module_level_re_exports()
    {
        using var workspace = new PythonTestWorkspace();
        var app = workspace.Write("src/app.py");
        var facade = workspace.Write("src/api.py");
        var implementation = workspace.Write("src/internal.py");
        var index = workspace.CreateIndex();

        var imports = new[]
        {
            Import(facade, PythonImportKind.From, "internal", "InternalService", alias: "PublicService"),
            Import(app, PythonImportKind.From, "api", "PublicService")
        };

        var results = _resolver.Resolve(index, imports,
            [Declaration(implementation, "InternalService")]);

        results.Should().HaveCount(2);
        results[1].Status.Should().Be(SemanticResolutionStatus.Resolved);
        results[1].TargetDeclarations.Should().ContainSingle().Which.Name.Should().Be("InternalService");
    }

    [Fact]
    public void Resolve_expands_wildcard_import_only_from_complete_literal_exports()
    {
        using var workspace = new PythonTestWorkspace();
        var app = workspace.Write("src/app.py");
        var module = workspace.Write("src/contracts.py");
        var index = workspace.CreateIndex();

        var results = _resolver.Resolve(index,
            [Import(app, PythonImportKind.From, "contracts", "*")],
            [Declaration(module, "Invoice"), Declaration(module, "Customer")],
            [new PythonModuleExportFact
            {
                SourceFilePath = module,
                Names = ["Invoice", "Customer"],
                IsComplete = true
            }]);

        results.Should().ContainSingle().Which.Status.Should().Be(SemanticResolutionStatus.Resolved);
        results[0].TargetDeclarations.Should().HaveCount(2);
    }

    [Fact]
    public void Resolve_does_not_infer_wildcard_exports_when_all_is_dynamic_or_absent()
    {
        using var workspace = new PythonTestWorkspace();
        var app = workspace.Write("src/app.py");
        var module = workspace.Write("src/contracts.py");
        var index = workspace.CreateIndex();

        var results = _resolver.Resolve(index,
            [Import(app, PythonImportKind.From, "contracts", "*")],
            [Declaration(module, "Invoice")],
            [new PythonModuleExportFact
            {
                SourceFilePath = module,
                Names = null,
                IsComplete = false
            }]);

        results.Should().ContainSingle().Which.EvidenceStatus
            .Should().Be(SemanticEvidenceResolutionStatus.Unavailable);
    }

    [Fact]
    public void Resolve_preserves_duplicate_targets_as_ambiguous_without_a_selected_target()
    {
        using var workspace = new PythonTestWorkspace();
        var app = workspace.Write("src/app.py");
        workspace.Write("first/shared.py");
        workspace.Write("second/shared.py");
        var index = workspace.CreateIndex();

        var results = _resolver.Resolve(index,
            [Import(app, PythonImportKind.Import, "shared")],
            []);

        results.Should().ContainSingle().Which.Status.Should().Be(SemanticResolutionStatus.Ambiguous);
        results[0].TargetModules.Should().HaveCount(2);
        results[0].TargetModuleName.Should().Be("shared");
    }

    [Fact]
    public void Resolve_reports_missing_target_as_observed_only_when_index_is_complete()
    {
        using var workspace = new PythonTestWorkspace();
        var app = workspace.Write("src/app.py");
        var index = workspace.CreateIndex();

        var complete = _resolver.Resolve(index,
            [Import(app, PythonImportKind.Import, "missing")], []);
        var incompleteIndex = workspace.CreateIndex(isComplete: false);
        var incomplete = _resolver.Resolve(incompleteIndex,
            [Import(app, PythonImportKind.Import, "missing")], []);

        complete[0].Status.Should().Be(SemanticResolutionStatus.Unresolved);
        complete[0].EvidenceStatus.Should().Be(SemanticEvidenceResolutionStatus.Observed);
        incomplete[0].EvidenceStatus.Should().Be(SemanticEvidenceResolutionStatus.Unavailable);
    }

    [Fact]
    public void Resolve_does_not_resolve_a_unique_module_candidate_from_an_incomplete_index()
    {
        using var workspace = new PythonTestWorkspace();
        var app = workspace.Write("src/app.py");
        workspace.Write("src/dependency.py");
        var index = workspace.CreateIndex(isComplete: false);

        var results = _resolver.Resolve(index,
            [Import(app, PythonImportKind.Import, "dependency")], []);

        results.Should().ContainSingle().Which.EvidenceStatus
            .Should().Be(SemanticEvidenceResolutionStatus.Unavailable);
    }

    [Fact]
    public void Resolve_does_not_resolve_a_declaration_when_worker_facts_are_incomplete()
    {
        using var workspace = new PythonTestWorkspace();
        var app = workspace.Write("src/app.py");
        var target = workspace.Write("src/contracts.py");
        var index = workspace.CreateIndex();

        var results = _resolver.Resolve(index,
            [Import(app, PythonImportKind.From, "contracts", "Invoice")],
            [Declaration(target, "Invoice")],
            factsComplete: false);

        results.Should().ContainSingle().Which.EvidenceStatus
            .Should().Be(SemanticEvidenceResolutionStatus.Unavailable);
    }

    [Fact]
    public void Resolve_does_not_use_child_modules_when_the_parent_candidate_is_a_module()
    {
        using var workspace = new PythonTestWorkspace();
        var app = workspace.Write("src/app.py");
        workspace.Write("src/package.py");
        workspace.Write("src/package/child.py");
        var index = workspace.CreateIndex();

        var results = _resolver.Resolve(index,
            [Import(app, PythonImportKind.From, "package", "child")], []);

        results.Should().ContainSingle().Which.EvidenceStatus
            .Should().Be(SemanticEvidenceResolutionStatus.Unavailable);
    }

    [Fact]
    public void Resolve_rejects_dotted_imports_when_a_parent_is_a_module_not_a_package()
    {
        using var workspace = new PythonTestWorkspace();
        var app = workspace.Write("src/app.py");
        workspace.Write("src/package.py");
        workspace.Write("src/package/child.py");
        var index = workspace.CreateIndex();

        var results = _resolver.Resolve(index,
            [Import(app, PythonImportKind.Import, "package.child")], []);

        results.Should().ContainSingle().Which.EvidenceStatus
            .Should().Be(SemanticEvidenceResolutionStatus.Unavailable);
    }

    [Fact]
    public void Resolve_does_not_use_all_to_restrict_explicit_named_imports()
    {
        using var workspace = new PythonTestWorkspace();
        var app = workspace.Write("src/app.py");
        var module = workspace.Write("src/contracts.py");
        var index = workspace.CreateIndex();

        var results = _resolver.Resolve(index,
            [Import(app, PythonImportKind.From, "contracts", "InternalType")],
            [Declaration(module, "InternalType")],
            [new PythonModuleExportFact
            {
                SourceFilePath = module,
                Names = ["PublicType"],
                IsComplete = true
            }]);

        results.Should().ContainSingle().Which.Status.Should().Be(SemanticResolutionStatus.Resolved);
    }

    [Fact]
    public void Resolve_keeps_missing_named_attributes_unavailable_without_exhaustive_binding_facts()
    {
        using var workspace = new PythonTestWorkspace();
        var app = workspace.Write("src/app.py");
        workspace.Write("src/contracts.py");
        var index = workspace.CreateIndex();

        var results = _resolver.Resolve(index,
            [Import(app, PythonImportKind.From, "contracts", "MissingName")], []);

        results.Should().ContainSingle().Which.EvidenceStatus
            .Should().Be(SemanticEvidenceResolutionStatus.Unavailable);
    }

    [Fact]
    public void Resolve_keeps_circular_imports_as_resolved_graph_edges()
    {
        using var workspace = new PythonTestWorkspace();
        var first = workspace.Write("src/first.py");
        var second = workspace.Write("src/second.py");
        var index = workspace.CreateIndex();

        var results = _resolver.Resolve(index,
        [
            Import(first, PythonImportKind.Import, "second"),
            Import(second, PythonImportKind.Import, "first")
        ], []);

        results.Should().OnlyContain(result => result.Status == SemanticResolutionStatus.Resolved);
    }

    [Fact]
    public void Resolve_does_not_treat_nested_imports_as_module_re_exports()
    {
        using var workspace = new PythonTestWorkspace();
        var app = workspace.Write("src/app.py");
        var facade = workspace.Write("src/facade.py");
        var implementation = workspace.Write("src/internal.py");
        var index = workspace.CreateIndex();

        var results = _resolver.Resolve(index,
        [
            Import(facade, PythonImportKind.From, "internal", "Thing", scope: "factory"),
            Import(app, PythonImportKind.From, "facade", "Thing")
        ], [Declaration(implementation, "Thing")]);

        results[1].Status.Should().Be(SemanticResolutionStatus.Unresolved);
    }

    [Fact]
    public void Resolve_marks_relative_import_beyond_package_root_unresolved()
    {
        using var workspace = new PythonTestWorkspace();
        var source = workspace.Write("src/package/module.py");
        workspace.Write("src/package/__init__.py");
        var index = workspace.CreateIndex();

        var results = _resolver.Resolve(index,
            [Import(source, PythonImportKind.From, "outside", "Thing", level: 3)],
            []);

        results.Should().ContainSingle().Which.Status.Should().Be(SemanticResolutionStatus.Unresolved);
    }

    private static PythonImportFact Import(
        string path,
        PythonImportKind kind,
        string? module,
        string? name = null,
        string? alias = null,
        int level = 0,
        string scope = "") =>
        new()
        {
            SourceFilePath = path,
            Kind = kind,
            Module = module,
            Name = name,
            Alias = alias,
            RelativeLevel = level,
            Scope = scope
        };

    private static PythonDeclarationFact Declaration(string path, string name) =>
        new()
        {
            SourceFilePath = path,
            Name = name,
            Kind = "class"
        };

    private sealed class PythonTestWorkspace : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        private readonly List<string> _sourceRoots = [];

        public PythonTestWorkspace()
        {
            Directory.CreateDirectory(_root);
        }

        public string Write(string relativePath)
        {
            var path = Path.Combine(_root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var directory = Path.GetDirectoryName(path)!;
            Directory.CreateDirectory(directory);
            File.WriteAllText(path, "value = 1\n");
            var sourceRoot = Path.Combine(_root, "src");
            if (path.StartsWith(sourceRoot, PathComparison))
            {
                if (!_sourceRoots.Contains(sourceRoot, PathComparer))
                    _sourceRoots.Add(sourceRoot);
            }
            else
            {
                if (!_sourceRoots.Contains(directory, PathComparer))
                    _sourceRoots.Add(directory);
            }

            return path;
        }

        public string PathOf(string relativePath) =>
            Path.Combine(_root, relativePath.Replace('/', Path.DirectorySeparatorChar));

        public PythonModuleIndex CreateIndex(bool isComplete = true)
        {
            var roots = _sourceRoots
                .Select((path, index) => new PythonSourceRootScope
                {
                    Path = path,
                    Ownership = "Production",
                    Origin = "Convention"
                })
                .ToArray();

            var files = Directory.EnumerateFiles(_root, "*.py", SearchOption.AllDirectories)
                .OrderBy(path => path, PathComparer)
                .ToArray();

            var scope = new PythonModuleScope
            {
                ModuleName = "sample",
                ModulePath = _root,
                SourceFiles = files,
                ProductionFiles = files,
                TestFiles = [],
                GeneratedFiles = [],
                UnclassifiedFiles = [],
                SourceRoots = roots,
                IsComplete = isComplete
            };

            return PythonModuleIndex.Create([scope]);
        }

        public void Dispose()
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }

        private static StringComparer PathComparer =>
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

        private static StringComparison PathComparison =>
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    }
}
