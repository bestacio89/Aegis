using Aegis.Architecture.Analysis.Semantics;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class PythonSemanticAnalysisAdapterTests
{
    [Fact]
    public async Task Production_imports_cannot_resolve_to_test_only_modules_while_test_imports_can_resolve_both_scopes()
    {
        using var workspace = new TemporaryWorkspace();
        var productionRoot = workspace.CreateDirectory("src");
        var testRoot = workspace.CreateDirectory("tests");
        var productionFile = Path.GetFullPath(workspace.WriteFile("src/prod.py", "class Service:\n    pass\n"));
        var testMainFile = Path.GetFullPath(workspace.WriteFile("tests/test_main.py", "from prod import Service\nfrom test_helpers import Fixture\n"));
        var testHelperFile = Path.GetFullPath(workspace.WriteFile("tests/test_helpers.py", "class Fixture:\n    pass\n"));

        var scope = new PythonModuleScope
        {
            ModuleName = "sample",
            ModulePath = workspace.Root,
            SourceFiles = [productionFile, testMainFile, testHelperFile],
            ProductionFiles = [productionFile],
            TestFiles = [testMainFile, testHelperFile],
            GeneratedFiles = [],
            UnclassifiedFiles = [],
            SourceRoots =
            [
                new PythonSourceRootScope { Path = productionRoot, Ownership = "Production", Origin = "Explicit" },
                new PythonSourceRootScope { Path = testRoot, Ownership = "Test", Origin = "Explicit" }
            ],
            IsComplete = true
        };

        var workerFiles = new PythonWorkerFileResult[]
        {
            File(productionFile, "class Service:\n    pass\n",
                declarations: [Declaration("Service", "class", 1)],
                imports: [Import("from", "test_helpers", "Fixture", 1)]),
            File(testMainFile, "from prod import Service\nfrom test_helpers import Fixture\n",
                imports:
                [
                    Import("from", "prod", "Service", 1),
                    Import("from", "test_helpers", "Fixture", 2)
                ]),
            File(testHelperFile, "class Fixture:\n    pass\n",
                declarations: [Declaration("Fixture", "class", 1)])
        };
        var worker = new FakePythonWorkerClient(workerFiles);

        var adapter = new PythonSemanticAnalysisAdapter(worker);
        var request = new SemanticAnalysisRequest
        {
            Language = "Python",
            ProjectPath = workspace.Root,
            WorkspaceRoot = workspace.Root,
            SourceFiles = [productionFile, testMainFile, testHelperFile],
            SourceRoots = [productionRoot, testRoot],
            SourceSetNames = ["production", "test"],
            ProviderOptions = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["python.moduleScopes"] = System.Text.Json.JsonSerializer.Serialize(new[] { scope })
            }
        };

        var run = await adapter.AnalyzeAsync(request);

        run.Status.Should().Be(SemanticAnalysisStatus.Completed);
        var productionRelationship = run.Relationships.Single(relationship =>
            relationship.Provenance.Single().FilePath == productionFile);
        productionRelationship.ResolutionStatus.Should().Be(SemanticResolutionStatus.Unresolved);
        productionRelationship.TargetSymbolId.Should().BeNull();
        productionRelationship.UnresolvedTarget.Should().Be("test_helpers");

        var testRelationships = run.Relationships.Where(relationship =>
            relationship.Provenance.Single().FilePath == testMainFile).ToArray();
        testRelationships.Should().HaveCount(2);
        testRelationships.Should().OnlyContain(relationship =>
            relationship.ResolutionStatus == SemanticResolutionStatus.Resolved
            && relationship.TargetSymbolId != null
            && relationship.IsTestCode);

        var shiftedFiles = workerFiles.Select(file => file with
        {
            SourceText = "\n" + file.SourceText,
            Declarations = file.Declarations.Select(declaration => declaration with
            {
                Line = declaration.Line + 1
            }).ToArray(),
            Imports = file.Imports.Select(import => import with
            {
                Line = import.Line + 1
            }).ToArray()
        }).ToArray();
        var shiftedRun = await new PythonSemanticAnalysisAdapter(
            new FakePythonWorkerClient(shiftedFiles)).AnalyzeAsync(request);
        run.Symbols.Select(symbol => symbol.Id).Should()
            .BeEquivalentTo(shiftedRun.Symbols.Select(symbol => symbol.Id));
        run.Relationships.Select(relationship => relationship.Id).Should()
            .BeEquivalentTo(shiftedRun.Relationships.Select(relationship => relationship.Id));

        run.Symbols.Should().Contain(symbol =>
            symbol.Name == "Fixture" && symbol.IsTestCode);
        run.Symbols.Should().Contain(symbol =>
            symbol.Name == "Service" && !symbol.IsTestCode);
    }

    [Fact]
    public async Task Retains_protocol_v3_syntax_facts_in_the_current_execution_context()
    {
        using var workspace = new TemporaryWorkspace();
        var sourceFile = Path.GetFullPath(workspace.WriteFile(
            "app.py",
            "@app.get('/items')\nclass ItemView(BaseView):\n    pass\n"));
        var scope = new PythonModuleScope
        {
            ModuleName = "sample",
            ModulePath = workspace.Root,
            SourceFiles = [sourceFile],
            ProductionFiles = [sourceFile],
            TestFiles = [],
            GeneratedFiles = [],
            UnclassifiedFiles = [],
            SourceRoots =
            [
                new PythonSourceRootScope
                {
                    Path = workspace.Root,
                    Ownership = "Production",
                    Origin = "Explicit"
                }
            ],
            IsComplete = true
        };
        var workerFile = File(sourceFile, "@app.get('/items')\nclass ItemView(BaseView):\n    pass\n") with
        {
            SyntaxFacts =
            [
                new PythonWorkerSyntaxFact
                {
                    Kind = "decorator",
                    Expression = "app.get('/items')",
                    Scope = string.Empty,
                    Line = 1,
                    Column = 1
                },
                new PythonWorkerSyntaxFact
                {
                    Kind = "classBase",
                    Expression = "BaseView",
                    Scope = string.Empty,
                    Line = 2,
                    Column = 14
                }
            ]
        };
        var adapter = new PythonSemanticAnalysisAdapter(new FakePythonWorkerClient([workerFile]));
        var request = new SemanticAnalysisRequest
        {
            Language = "Python",
            ProjectPath = workspace.Root,
            WorkspaceRoot = workspace.Root,
            SourceFiles = [sourceFile],
            SourceRoots = [workspace.Root],
            SourceSetNames = ["production"],
            ProviderOptions = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["python.moduleScopes"] = System.Text.Json.JsonSerializer.Serialize(new[] { scope })
            }
        };

        await using var executionContext = new SemanticAnalysisExecutionContext(
            NullLogger<SemanticAnalysisExecutionContext>.Instance);
        var run = await adapter.AnalyzeAsync(request, executionContext);

        run.Status.Should().Be(SemanticAnalysisStatus.Completed);
        run.Capabilities.Should().Contain("syntax-facts");
        executionContext.TryGetArtifact<PythonWorkerAnalysisResult>(
            PythonSemanticAnalysisAdapter.GetSyntaxEvidenceArtifactKey(workspace.Root),
            out var syntaxEvidence).Should().BeTrue();
        syntaxEvidence.Should().NotBeNull();
        syntaxEvidence!.Files.Should().ContainSingle().Which.SyntaxFacts.Should().HaveCount(2);
        syntaxEvidence.Files.Single().SyntaxFacts.Should().Contain(fact =>
            fact.Kind == "decorator" && fact.Expression == "app.get('/items')");
    }

    [Fact]
    public async Task Returns_unsupported_when_trusted_cpython_is_not_configured()
    {
        var adapter = new PythonSemanticAnalysisAdapter(new FakePythonWorkerClient([], isConfigured: false));
        var request = new SemanticAnalysisRequest
        {
            Language = "Python",
            ProjectPath = Path.GetTempPath(),
            SourceFiles = [Path.Combine(Path.GetTempPath(), "module.py")],
            ProviderOptions = new Dictionary<string, string>
            {
                ["python.moduleScopes"] = "[]"
            }
        };

        var run = await adapter.AnalyzeAsync(request);

        run.Status.Should().Be(SemanticAnalysisStatus.Unsupported);
        run.Diagnostics.Should().ContainSingle(diagnostic =>
            diagnostic.Code == "PythonWorkerNotConfigured" && diagnostic.AffectsCoverage);
    }

    private static PythonWorkerFileResult File(
        string path,
        string source,
        IReadOnlyList<PythonWorkerDeclaration>? declarations = null,
        IReadOnlyList<PythonWorkerImport>? imports = null) =>
        new()
        {
            Path = path,
            SourceText = source,
            Status = "parsed",
            FactsComplete = true,
            ExportsComplete = true,
            Declarations = declarations ?? [],
            Imports = imports ?? []
        };

    private static PythonWorkerDeclaration Declaration(string name, string kind, int line) =>
        new()
        {
            Kind = kind,
            Name = name,
            QualifiedName = name,
            ModuleLevel = true,
            Line = line,
            Column = 0
        };

    private static PythonWorkerImport Import(
        string kind,
        string module,
        string name,
        int line) =>
        new()
        {
            Kind = kind,
            Module = module,
            Name = name,
            ModuleLevel = true,
            Line = line,
            Column = 0
        };

    private sealed class FakePythonWorkerClient(
        IReadOnlyList<PythonWorkerFileResult> files,
        bool isConfigured = true) : IPythonWorkerClient
    {
        public bool IsConfigured => isConfigured;

        public ValueTask<PythonWorkerAnalysisResult> AnalyzeAsync(
            IReadOnlyList<string> sourceFiles,
            string projectPath,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new PythonWorkerAnalysisResult
            {
                EngineId = "cpython-ast-symtable-tokenize",
                EngineVersion = "3.14.0",
                Files = files,
                AnalyzedFileCount = files.Count,
                IncompleteFileCount = 0,
                FactLimitExceeded = false
            });
    }

    private sealed class TemporaryWorkspace : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), $"aegis-python-{Guid.NewGuid():N}");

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
