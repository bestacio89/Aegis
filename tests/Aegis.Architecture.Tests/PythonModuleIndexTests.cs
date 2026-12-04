using Aegis.Architecture.Analysis.Semantics;
using FluentAssertions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class PythonModuleIndexTests
{
    [Fact]
    public void Create_indexes_modules_and_regular_packages_relative_to_each_source_root()
    {
        var root = CreateTemporaryDirectory();
        try
        {
            var sourceRoot = CreateDirectory(root, "src");
            var packageDirectory = CreateDirectory(sourceRoot, "billing");
            var packageInitializer = WriteSource(packageDirectory, "__init__.py");
            var moduleFile = WriteSource(packageDirectory, "invoices.py");
            var nestedDirectory = CreateDirectory(packageDirectory, "internal");
            var nestedInitializer = WriteSource(nestedDirectory, "__init__.py");
            var nestedModule = WriteSource(nestedDirectory, "ledger.py");

            var index = PythonModuleIndex.Create([CreateScope(root, sourceRoot,
                [packageInitializer, moduleFile, nestedInitializer, nestedModule])]);

            index.IsComplete.Should().BeTrue();
            index.Diagnostics.Should().BeEmpty();

            index.FindCandidates("billing").Should().ContainSingle().Which.Kind
                .Should().Be(PythonModuleCandidate.CandidateKind.RegularPackage);
            index.FindCandidates("billing.invoices").Should().ContainSingle().Which.Kind
                .Should().Be(PythonModuleCandidate.CandidateKind.Module);
            index.FindCandidates("billing.internal").Should().ContainSingle().Which.Kind
                .Should().Be(PythonModuleCandidate.CandidateKind.RegularPackage);
            index.FindCandidates("billing.internal.ledger").Should().ContainSingle().Which.Kind
                .Should().Be(PythonModuleCandidate.CandidateKind.Module);
            index.FindCandidates("billing.invoices").Single().Locations.Single().Path.Should().Be(moduleFile);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Create_combines_namespace_package_portions_across_source_roots()
    {
        var root = CreateTemporaryDirectory();
        try
        {
            var firstRoot = CreateDirectory(root, "first");
            var secondRoot = CreateDirectory(root, "second");
            var firstPortion = CreateDirectory(firstRoot, "acme");
            var secondPortion = CreateDirectory(secondRoot, "acme");
            var firstModule = WriteSource(firstPortion, "orders.py");
            var secondModule = WriteSource(secondPortion, "customers.py");

            var index = PythonModuleIndex.Create(
            [
                CreateScope(root, firstRoot, [firstModule]),
                CreateScope(root, secondRoot, [secondModule])
            ]);

            var candidate = index.FindCandidates("acme").Should().ContainSingle().Which;
            candidate.Kind.Should().Be(PythonModuleCandidate.CandidateKind.NamespacePackage);
            candidate.Locations.Should().HaveCount(2);
            candidate.Locations.Select(location => location.SourceRootPath)
                .Should().BeEquivalentTo([firstRoot, secondRoot]);
            index.FindCandidates("acme.orders").Should().ContainSingle();
            index.FindCandidates("acme.customers").Should().ContainSingle();
            index.IsComplete.Should().BeTrue();
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Create_preserves_duplicate_module_candidates_without_selecting_a_winner()
    {
        var root = CreateTemporaryDirectory();
        try
        {
            var firstRoot = CreateDirectory(root, "first");
            var secondRoot = CreateDirectory(root, "second");
            var firstModule = WriteSource(firstRoot, "shared.py");
            var secondModule = WriteSource(secondRoot, "shared.py");

            var index = PythonModuleIndex.Create(
            [
                CreateScope(root, firstRoot, [firstModule]),
                CreateScope(root, secondRoot, [secondModule])
            ]);

            var candidates = index.FindCandidates("shared");

            candidates.Should().HaveCount(2);
            candidates.Should().OnlyContain(candidate =>
                candidate.Kind == PythonModuleCandidate.CandidateKind.Module);
            candidates.Select(candidate => candidate.Locations.Single().Path)
                .Should().BeEquivalentTo([firstModule, secondModule]);
            index.IsComplete.Should().BeTrue();
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Create_preserves_module_and_package_name_collisions_as_distinct_candidates()
    {
        var root = CreateTemporaryDirectory();
        try
        {
            var sourceRoot = CreateDirectory(root, "src");
            var packageDirectory = CreateDirectory(sourceRoot, "shared");
            var moduleFile = WriteSource(sourceRoot, "shared.py");
            var initializer = WriteSource(packageDirectory, "__init__.py");

            var index = PythonModuleIndex.Create(
                [CreateScope(root, sourceRoot, [moduleFile, initializer])]);

            var candidates = index.FindCandidates("shared");

            candidates.Should().HaveCount(2);
            candidates.Select(candidate => candidate.Kind).Should().BeEquivalentTo(
            [
                PythonModuleCandidate.CandidateKind.Module,
                PythonModuleCandidate.CandidateKind.RegularPackage
            ]);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Create_excludes_test_and_generated_sources_unless_explicitly_requested()
    {
        var root = CreateTemporaryDirectory();
        try
        {
            var productionRoot = CreateDirectory(root, "src");
            var testRoot = CreateDirectory(root, "tests");
            var generatedRoot = CreateDirectory(root, "generated");
            var production = WriteSource(productionRoot, "application.py");
            var test = WriteSource(testRoot, "test_application.py");
            var generated = WriteSource(generatedRoot, "client.py");
            var scope = new PythonModuleScope
            {
                ModuleName = "sample",
                ModulePath = root,
                SourceFiles = [production, test, generated],
                ProductionFiles = [production],
                TestFiles = [test],
                GeneratedFiles = [generated],
                UnclassifiedFiles = [],
                SourceRoots =
                [
                    new PythonSourceRootScope { Path = productionRoot, Ownership = "Production", Origin = "Convention" },
                    new PythonSourceRootScope { Path = testRoot, Ownership = "Test", Origin = "Convention" },
                    new PythonSourceRootScope { Path = generatedRoot, Ownership = "Generated", Origin = "Convention" }
                ],
                IsComplete = true
            };

            var productionIndex = PythonModuleIndex.Create([scope]);
            productionIndex.FindCandidates("application").Should().ContainSingle();
            productionIndex.FindCandidates("test_application").Should().BeEmpty();
            productionIndex.FindCandidates("client").Should().BeEmpty();

            var inclusiveIndex = PythonModuleIndex.Create(
                [scope],
                includeTestCode: true,
                includeGeneratedCode: true);
            inclusiveIndex.FindCandidates("test_application").Should().ContainSingle();
            inclusiveIndex.FindCandidates("client").Should().ContainSingle();
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Create_marks_index_incomplete_when_scope_or_source_root_evidence_is_incomplete()
    {
        var root = CreateTemporaryDirectory();
        try
        {
            var sourceRoot = CreateDirectory(root, "src");
            var source = WriteSource(sourceRoot, "application.py");
            var scope = CreateScope(root, sourceRoot, [source]) with { IsComplete = false };

            var index = PythonModuleIndex.Create([scope]);

            index.IsComplete.Should().BeFalse();
            index.Diagnostics.Should().ContainSingle(diagnostic =>
                diagnostic.Code == "PythonModuleScopeIncomplete"
                && diagnostic.AffectsCoverage);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Create_does_not_infer_an_import_identity_for_source_root_initializer()
    {
        var root = CreateTemporaryDirectory();
        try
        {
            var sourceRoot = CreateDirectory(root, "src");
            var initializer = WriteSource(sourceRoot, "__init__.py");

            var index = PythonModuleIndex.Create([CreateScope(root, sourceRoot, [initializer])]);

            index.FindCandidates("__init__").Should().BeEmpty();
            index.IsComplete.Should().BeFalse();
            index.Diagnostics.Should().ContainSingle(diagnostic =>
                diagnostic.Code == "PythonModuleIdentityUnavailable");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static PythonModuleScope CreateScope(
        string modulePath,
        string sourceRoot,
        IReadOnlyList<string> productionFiles) =>
        new()
        {
            ModuleName = "sample",
            ModulePath = modulePath,
            SourceFiles = productionFiles,
            ProductionFiles = productionFiles,
            TestFiles = [],
            GeneratedFiles = [],
            UnclassifiedFiles = [],
            SourceRoots =
            [
                new PythonSourceRootScope
                {
                    Path = sourceRoot,
                    Ownership = "Production",
                    Origin = "Convention"
                }
            ],
            IsComplete = true
        };

    private static string CreateTemporaryDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static string CreateDirectory(string root, string relativePath)
    {
        var path = Path.Combine(root, relativePath);
        Directory.CreateDirectory(path);
        return path;
    }

    private static string WriteSource(string root, string fileName)
    {
        var path = Path.Combine(root, fileName);
        File.WriteAllText(path, "value = 1\n");
        return path;
    }
}
