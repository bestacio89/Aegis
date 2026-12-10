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
    public async Task Resolves_local_class_base_to_a_structural_inheritance_relationship()
    {
        using var workspace = new TemporaryWorkspace();
        var sourceFile = Path.GetFullPath(workspace.WriteFile("app.py", """
            class Base:
                pass
            class Child(Base):
                pass
            """));
        var scope = new PythonModuleScope
        {
            ModuleName = "sample",
            ModulePath = workspace.Root,
            SourceFiles = [sourceFile],
            ProductionFiles = [sourceFile],
            TestFiles = [],
            GeneratedFiles = [],
            UnclassifiedFiles = [],
            SourceRoots = [new PythonSourceRootScope { Path = workspace.Root, Ownership = "Production", Origin = "Explicit" }],
            IsComplete = true
        };
        var workerFile = File(sourceFile, """
            class Base:
                pass
            class Child(Base):
                pass
            """, declarations: [Declaration("Base", "class", 1), Declaration("Child", "class", 3)]) with
        {
            SyntaxFacts =
            [
                new PythonWorkerSyntaxFact
                {
                    Kind = "classBase",
                    Expression = "Base",
                    DeclarationIdentity = "Child",
                    DeclarationKind = "class",
                    Line = 3,
                    Column = 12
                }
            ]
        };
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

        var run = await new PythonSemanticAnalysisAdapter(new FakePythonWorkerClient([workerFile])).AnalyzeAsync(request);

        run.Status.Should().Be(SemanticAnalysisStatus.Completed);
        var relationship = run.Relationships.Should().ContainSingle(item =>
            item.Kind == SemanticRelationshipKind.Inherits).Subject;
        relationship.ResolutionStatus.Should().Be(SemanticResolutionStatus.Resolved);
        relationship.TargetSymbolId.Should().Be(run.Symbols.Single(item => item.Name == "Base").Id);
        relationship.TargetTypeIdentity.Should().NotBeNull();
        relationship.TargetTypeIdentity!.Kind.Should().Be(SemanticTypeIdentityKind.NamedType);
        relationship.TargetTypeIdentity.DefinitionName.Should().Be("app.Base");
        relationship.TargetTypeIdentity.TypeArguments.Should().BeEmpty();
    }


    [Fact]
    public async Task Resolves_external_imported_base_only_with_unique_binding_and_direct_production_pypi_evidence()
    {
        using var workspace = new TemporaryWorkspace();
        var source = """
            from mediator import BaseHandler as HandlerBase
            class Command:
                pass
            class Handler(HandlerBase[Command]):
                pass
            """;
        var sourceFile = Path.GetFullPath(workspace.WriteFile("app.py", source));
        var scope = new PythonModuleScope
        {
            ModuleName = "sample",
            ModulePath = workspace.Root,
            SourceFiles = [sourceFile],
            ProductionFiles = [sourceFile],
            TestFiles = [],
            GeneratedFiles = [],
            UnclassifiedFiles = [],
            SourceRoots = [new PythonSourceRootScope { Path = workspace.Root, Ownership = "Production", Origin = "Explicit" }],
            IsComplete = true
        };
        var workerFile = File(sourceFile, source,
            declarations: [Declaration("Command", "class", 2), Declaration("Handler", "class", 4)],
            imports:
            [
                new PythonWorkerImport
                {
                    Kind = "from",
                    Module = "mediator",
                    Name = "BaseHandler",
                    Alias = "HandlerBase",
                    ModuleLevel = true,
                    Line = 1,
                    Column = 0
                }
            ]) with
        {
            SyntaxFacts =
            [
                new PythonWorkerSyntaxFact
                {
                    Kind = "classBase",
                    Expression = "HandlerBase[Command]",
                    DeclarationIdentity = "Handler",
                    DeclarationKind = "class",
                    Line = 4,
                    Column = 14
                }
            ]
        };
        var providerOptions = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["python.moduleScopes"] = System.Text.Json.JsonSerializer.Serialize(new[] { scope })
        };
        var adapter = new PythonSemanticAnalysisAdapter(new FakePythonWorkerClient([workerFile]));

        var withoutDependency = await adapter.AnalyzeAsync(new SemanticAnalysisRequest
        {
            Language = "Python",
            ProjectPath = workspace.Root,
            WorkspaceRoot = workspace.Root,
            SourceFiles = [sourceFile],
            SourceRoots = [workspace.Root],
            SourceSetNames = ["production"],
            ProviderOptions = providerOptions
        });

        withoutDependency.Relationships.Should().ContainSingle(item => item.Kind == SemanticRelationshipKind.Inherits)
            .Which.ResolutionStatus.Should().Be(SemanticResolutionStatus.Unresolved);
        withoutDependency.Symbols.Should().NotContain(item => item.Origin == SemanticSymbolOrigin.External);

        var mismatchedDependency = new ArchitectureDependencyEvidence
        {
            Id = "pypi:medi-ator",
            Name = "medi-ator",
            Ecosystem = "PyPI",
            Kind = DependencyEvidenceKind.Package,
            Scope = "Production",
            SourceProjectPath = workspace.Root,
            IsDirect = true,
            IsTestOnly = false,
            ResolutionStatus = DependencyResolutionStatus.Declared
        };
        var mismatchedPackage = await adapter.AnalyzeAsync(new SemanticAnalysisRequest
        {
            Language = "Python",
            ProjectPath = workspace.Root,
            WorkspaceRoot = workspace.Root,
            SourceFiles = [sourceFile],
            SourceRoots = [workspace.Root],
            SourceSetNames = ["production"],
            ProviderOptions = new Dictionary<string, string>(providerOptions, StringComparer.Ordinal)
            {
                ["python.dependencyEvidence"] = System.Text.Json.JsonSerializer.Serialize(new[] { mismatchedDependency })
            }
        });
        mismatchedPackage.Relationships.Should().ContainSingle(item => item.Kind == SemanticRelationshipKind.Inherits)
            .Which.ResolutionStatus.Should().Be(SemanticResolutionStatus.Unresolved);

        var dependency = new ArchitectureDependencyEvidence
        {
            Id = "pypi:mediator",
            Name = "mediator",
            Ecosystem = "PyPI",
            Kind = DependencyEvidenceKind.Package,
            Scope = "Production",
            SourceProjectPath = workspace.Root,
            IsDirect = true,
            IsTestOnly = false,
            ResolutionStatus = DependencyResolutionStatus.Declared
        };
        var withDependency = await adapter.AnalyzeAsync(new SemanticAnalysisRequest
        {
            Language = "Python",
            ProjectPath = workspace.Root,
            WorkspaceRoot = workspace.Root,
            SourceFiles = [sourceFile],
            SourceRoots = [workspace.Root],
            SourceSetNames = ["production"],
            ProviderOptions = new Dictionary<string, string>(providerOptions, StringComparer.Ordinal)
            {
                ["python.dependencyEvidence"] = System.Text.Json.JsonSerializer.Serialize(new[] { dependency })
            }
        });

        var relationship = withDependency.Relationships.Should().ContainSingle(item =>
            item.Kind == SemanticRelationshipKind.Inherits).Subject;
        relationship.ResolutionStatus.Should().Be(SemanticResolutionStatus.Resolved);
        relationship.TargetTypeIdentity!.DefinitionName.Should().Be("mediator.BaseHandler");
        relationship.TargetTypeIdentity.GenericArity.Should().Be(1);
        relationship.TargetTypeIdentity.TypeArguments.Should().ContainSingle()
            .Which.DefinitionName.Should().Be("app.Command");
        withDependency.Symbols.Should().ContainSingle(item => item.Origin == SemanticSymbolOrigin.External);
    }


    [Fact]
    public async Task Resolves_project_import_aliases_and_nested_module_alias_class_bases()
    {
        using var workspace = new TemporaryWorkspace();
        var sourceRoot = workspace.CreateDirectory("src");
        var baseFile = Path.GetFullPath(workspace.WriteFile("src/base.py", """
            class Base:
                pass
            class Outer:
                class InnerBase:
                    pass
            """));
        var appSource = """
            from base import Base as ImportedBase
            import base as base_module
            class DirectChild(ImportedBase):
                pass
            class ModuleChild(base_module.Outer.InnerBase):
                pass
            """;
        var appFile = Path.GetFullPath(workspace.WriteFile("src/app.py", appSource));
        var scope = new PythonModuleScope
        {
            ModuleName = "sample",
            ModulePath = workspace.Root,
            SourceFiles = [baseFile, appFile],
            ProductionFiles = [baseFile, appFile],
            TestFiles = [],
            GeneratedFiles = [],
            UnclassifiedFiles = [],
            SourceRoots = [new PythonSourceRootScope { Path = sourceRoot, Ownership = "Production", Origin = "Explicit" }],
            IsComplete = true
        };
        var workerFiles = new PythonWorkerFileResult[]
        {
            File(baseFile, """
                class Base:
                    pass
                class Outer:
                    class InnerBase:
                        pass
                """,
                declarations:
                [
                    Declaration("Base", "class", 1),
                    Declaration("Outer", "class", 3),
                    new PythonWorkerDeclaration
                    {
                        Kind = "class",
                        Name = "InnerBase",
                        QualifiedName = "Outer.InnerBase",
                        Scope = "Outer",
                        ModuleLevel = false,
                        Line = 4,
                        Column = 4
                    }
                ]),
            File(appFile, appSource,
                declarations:
                [
                    Declaration("DirectChild", "class", 3),
                    Declaration("ModuleChild", "class", 5)
                ],
                imports:
                [
                    new PythonWorkerImport
                    {
                        Kind = "from",
                        Module = "base",
                        Name = "Base",
                        Alias = "ImportedBase",
                        ModuleLevel = true,
                        Line = 1,
                        Column = 0
                    },
                    new PythonWorkerImport
                    {
                        Kind = "import",
                        Module = "base",
                        Alias = "base_module",
                        ModuleLevel = true,
                        Line = 2,
                        Column = 0
                    }
                ]) with
            {
                SyntaxFacts =
                [
                    new PythonWorkerSyntaxFact
                    {
                        Kind = "classBase",
                        Expression = "ImportedBase",
                        DeclarationIdentity = "DirectChild",
                        DeclarationKind = "class",
                        Line = 3,
                        Column = 18
                    },
                    new PythonWorkerSyntaxFact
                    {
                        Kind = "classBase",
                        Expression = "base_module.Outer.InnerBase",
                        DeclarationIdentity = "ModuleChild",
                        DeclarationKind = "class",
                        Line = 5,
                        Column = 18
                    }
                ]
            }
        };
        var request = new SemanticAnalysisRequest
        {
            Language = "Python",
            ProjectPath = workspace.Root,
            WorkspaceRoot = workspace.Root,
            SourceFiles = [baseFile, appFile],
            SourceRoots = [sourceRoot],
            SourceSetNames = ["production"],
            ProviderOptions = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["python.moduleScopes"] = System.Text.Json.JsonSerializer.Serialize(new[] { scope })
            }
        };

        var run = await new PythonSemanticAnalysisAdapter(new FakePythonWorkerClient(workerFiles)).AnalyzeAsync(request);

        run.Status.Should().Be(SemanticAnalysisStatus.Completed);
        var inheritance = run.Relationships.Where(item => item.Kind == SemanticRelationshipKind.Inherits).ToArray();
        inheritance.Should().HaveCount(2);
        inheritance.Should().OnlyContain(item => item.ResolutionStatus == SemanticResolutionStatus.Resolved);
        inheritance.Select(item => item.TargetSymbolId).Should().BeEquivalentTo(
        [
            run.Symbols.Single(item => item.Name == "Base").Id,
            run.Symbols.Single(item => item.Name == "InnerBase").Id
        ]);
        inheritance.Select(item => item.TargetTypeIdentity!.DefinitionName)
            .Should().BeEquivalentTo(["base.Base", "base.Outer.InnerBase"]);
    }


    [Fact]
    public async Task Does_not_bind_class_bases_to_imports_outside_the_lexical_scope_or_after_the_class_header()
    {
        using var workspace = new TemporaryWorkspace();
        var sourceRoot = workspace.CreateDirectory("src");
        var baseFile = Path.GetFullPath(workspace.WriteFile("src/base.py", "class Base:\n    pass\n"));
        var appSource = """
            from base import Base as Parent
            Parent = LocalBase
            def configure():
                from base import Base as Parent
            class Child(Parent):
                pass
            from base import Base as Parent
            """;
        var appFile = Path.GetFullPath(workspace.WriteFile("src/app.py", appSource));
        var scope = new PythonModuleScope
        {
            ModuleName = "sample",
            ModulePath = workspace.Root,
            SourceFiles = [baseFile, appFile],
            ProductionFiles = [baseFile, appFile],
            TestFiles = [],
            GeneratedFiles = [],
            UnclassifiedFiles = [],
            SourceRoots = [new PythonSourceRootScope { Path = sourceRoot, Ownership = "Production", Origin = "Explicit" }],
            IsComplete = true
        };
        var workerFiles = new PythonWorkerFileResult[]
        {
            File(baseFile, "class Base:\n    pass\n",
                declarations: [Declaration("Base", "class", 1)]),
            File(appFile, appSource,
                declarations:
                [
                    Declaration("configure", "function", 3),
                    Declaration("Child", "class", 5)
                ],
                imports:
                [
                    new PythonWorkerImport
                    {
                        Kind = "from",
                        Module = "base",
                        Name = "Base",
                        Alias = "Parent",
                        ModuleLevel = true,
                        Line = 1,
                        Column = 0
                    },
                    new PythonWorkerImport
                    {
                        Kind = "from",
                        Module = "base",
                        Name = "Base",
                        Alias = "Parent",
                        Scope = "configure",
                        ModuleLevel = false,
                        Line = 4,
                        Column = 4
                    },
                    new PythonWorkerImport
                    {
                        Kind = "from",
                        Module = "base",
                        Name = "Base",
                        Alias = "Parent",
                        ModuleLevel = true,
                        Line = 7,
                        Column = 0
                    }
                ]) with
            {
                SyntaxFacts =
                [
                    new PythonWorkerSyntaxFact
                    {
                        Kind = "classBase",
                        Expression = "Parent",
                        DeclarationIdentity = "Child",
                        DeclarationKind = "class",
                        Line = 5,
                        Column = 12
                    },
                    new PythonWorkerSyntaxFact
                    {
                        Kind = "bindingMutation",
                        Expression = "Parent = LocalBase",
                        Name = "Parent",
                        Scope = string.Empty,
                        Line = 2,
                        Column = 0
                    },
                    new PythonWorkerSyntaxFact
                    {
                        Kind = "assignment",
                        Expression = "Parent = LocalBase",
                        TargetExpression = "Parent",
                        ValueExpression = "LocalBase",
                        Scope = string.Empty,
                        Line = 2,
                        Column = 0
                    }
                ]
            }
        };
        var request = new SemanticAnalysisRequest
        {
            Language = "Python",
            ProjectPath = workspace.Root,
            WorkspaceRoot = workspace.Root,
            SourceFiles = [baseFile, appFile],
            SourceRoots = [sourceRoot],
            SourceSetNames = ["production"],
            ProviderOptions = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["python.moduleScopes"] = System.Text.Json.JsonSerializer.Serialize(new[] { scope })
            }
        };

        var run = await new PythonSemanticAnalysisAdapter(new FakePythonWorkerClient(workerFiles)).AnalyzeAsync(request);

        run.Relationships.Should().ContainSingle(item => item.Kind == SemanticRelationshipKind.Inherits)
            .Which.ResolutionStatus.Should().Be(SemanticResolutionStatus.Unresolved);
    }


    [Fact]
    public async Task Resolves_constructor_parameter_annotation_as_repository_consumer_evidence()
    {
        using var workspace = new TemporaryWorkspace();
        var source = """
            class IOrderRepository:
                pass

            class OrderService:
                def __init__(self, repository: IOrderRepository):
                    self.repository = repository
            """;
        var sourceFile = Path.GetFullPath(workspace.WriteFile("app.py", source));
        var scope = new PythonModuleScope
        {
            ModuleName = "sample",
            ModulePath = workspace.Root,
            SourceFiles = [sourceFile],
            ProductionFiles = [sourceFile],
            TestFiles = [],
            GeneratedFiles = [],
            UnclassifiedFiles = [],
            SourceRoots = [new PythonSourceRootScope
            {
                Path = workspace.Root,
                Ownership = "Production",
                Origin = "Explicit"
            }],
            IsComplete = true
        };
        var workerFile = File(sourceFile, source) with
        {
            Declarations =
            [
                new PythonWorkerDeclaration
                {
                    Kind = "class", Name = "IOrderRepository",
                    QualifiedName = "IOrderRepository", ModuleLevel = true, Line = 1, Column = 0
                },
                new PythonWorkerDeclaration
                {
                    Kind = "class", Name = "OrderService",
                    QualifiedName = "OrderService", ModuleLevel = true, Line = 4, Column = 0
                },
                new PythonWorkerDeclaration
                {
                    Kind = "function", Name = "__init__",
                    QualifiedName = "OrderService.__init__", Scope = "OrderService",
                    ModuleLevel = false, Line = 5, Column = 4
                }
            ],
            SyntaxFacts =
            [
                new PythonWorkerSyntaxFact
                {
                    Kind = "parameter", Expression = "IOrderRepository",
                    Scope = "OrderService", DeclarationIdentity = "OrderService.__init__",
                    DeclarationKind = "function", Name = "repository",
                    ParameterKind = "positionalOrKeyword", HasAnnotation = true,
                    AnnotationExpression = "IOrderRepository", Line = 5, Column = 25
                }
            ]
        };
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

        var run = await new PythonSemanticAnalysisAdapter(
            new FakePythonWorkerClient([workerFile])).AnalyzeAsync(request);

        var relationship = run.Relationships.Should().ContainSingle(item =>
            item.Kind == SemanticRelationshipKind.UsesAnnotation).Subject;
        relationship.ResolutionStatus.Should().Be(SemanticResolutionStatus.Resolved);
        relationship.SourceSymbolId.Should().Be(run.Symbols.Single(item => item.Name == "OrderService").Id);
        relationship.TargetSymbolId.Should().Be(run.Symbols.Single(item => item.Name == "IOrderRepository").Id);
        relationship.TargetTypeIdentity!.DefinitionName.Should().Be("app.IOrderRepository");
        run.Capabilities.Should().Contain("constructor-parameter-annotations");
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
