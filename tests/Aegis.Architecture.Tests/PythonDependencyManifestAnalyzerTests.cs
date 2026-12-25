using Aegis.Architecture.Analysis.Semantics;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using FluentAssertions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class PythonDependencyManifestAnalyzerTests
{
    [Fact]
    public void Reads_requirements_and_pep621_dependencies_with_explicit_test_scope()
    {
        using var workspace = new TemporaryWorkspace();
        workspace.WriteFile("requirements.txt", """
            fastapi>=0.110,<1.0; python_version >= '3.10'
            SQLAlchemy~=2.0
            # pytest is intentionally only a comment
            -r requirements-extra.txt
            """);
        workspace.WriteFile("requirements-dev.txt", """
            pytest>=8
            ruff
            """);
        workspace.WriteFile("pyproject.toml", """
            [project]
            dependencies = ["httpx>=0.27", # "commented-ghost>=9"
                "pydantic~=2.0"]

            [project.optional-dependencies]
            test = [
                "coverage>=7",
                "pytest-asyncio>=0.23",
            ]
            docs = ["mkdocs>=1.5"]
            contest = ["contestlib>=1.0"]
            """);

        var module = new ProjectModuleContext
        {
            Name = "sample",
            Path = workspace.Root,
            Languages = ["Python"]
        };
        var context = new ProjectArchitectureContext
        {
            ProjectName = "sample",
            RootPath = workspace.Root,
            Language = "Python",
            Modules = [module]
        };

        PythonDependencyManifestAnalyzer.Analyze(context, module);

        context.DependencyEvidence.Should().HaveCount(10);
        context.DependencyEvidence.Should().ContainSingle(item =>
            item.Name == "fastapi" && item.DeclaredVersion == ">=0.110,<1.0"
            && item.Scope == "Production" && !item.IsTestOnly);
        context.DependencyEvidence.Should().ContainSingle(item =>
            item.Name == "sqlalchemy" && item.DeclaredVersion == "~=2.0");
        context.DependencyEvidence.Single(item => item.Name == "fastapi")
            .Provenance.Single().FilePath.Should().Be(Path.Combine(workspace.Root, "requirements.txt"));
        context.DependencyEvidence.Single(item => item.Name == "pydantic")
            .Provenance.Single().FilePath.Should().Be(Path.Combine(workspace.Root, "pyproject.toml"));
        context.DependencyEvidence.Should().ContainSingle(item =>
            item.Name == "httpx" && item.Scope == "Production");
        context.DependencyEvidence.Should().ContainSingle(item =>
            item.Name == "pydantic" && item.Scope == "Production");
        context.DependencyEvidence.Should().ContainSingle(item =>
            item.Name == "pytest" && item.Scope == "Test" && item.IsTestOnly);
        context.DependencyEvidence.Should().ContainSingle(item =>
            item.Name == "coverage" && item.Scope == "Test");
        context.DependencyEvidence.Should().ContainSingle(item =>
            item.Name == "ruff" && item.Scope == "Test" && item.IsTestOnly);
        context.DependencyEvidence.Should().ContainSingle(item =>
            item.Name == "pytest-asyncio" && item.Scope == "Test");
        context.DependencyEvidence.Should().ContainSingle(item =>
            item.Name == "mkdocs" && item.Scope == "Optional:docs" && !item.IsTestOnly);
        context.DependencyEvidence.Should().ContainSingle(item =>
            item.Name == "contestlib" && item.Scope == "Optional:contest" && !item.IsTestOnly);
        context.DependencyEvidence.Should().NotContain(item => item.Name == "commented-ghost");
        context.DependencyEvidence.Should().OnlyContain(item =>
            item.Ecosystem == "PyPI"
            && item.Kind == DependencyEvidenceKind.Package
            && item.ResolutionStatus == DependencyResolutionStatus.Declared
            && item.IsDirect
            && item.Provenance.Count == 1
            && item.Provenance[0].Source == SemanticEvidenceSource.BuildModel
            && item.Provenance[0].AnalyzerId == nameof(PythonDependencyManifestAnalyzer));
    }

    [Fact]
    public void Keeps_dependency_identity_deterministic_and_does_not_duplicate_evidence()
    {
        using var workspace = new TemporaryWorkspace();
        workspace.WriteFile("requirements.txt", "Fast_API>=1.0\nfast-api>=1.0\n");
        var module = new ProjectModuleContext { Name = "sample", Path = workspace.Root };
        var context = new ProjectArchitectureContext
        {
            ProjectName = "sample",
            RootPath = workspace.Root,
            Language = "Python",
            Modules = [module]
        };

        PythonDependencyManifestAnalyzer.Analyze(context, module);
        var firstIds = context.DependencyEvidence.Select(item => item.Id).ToArray();
        PythonDependencyManifestAnalyzer.Analyze(context, module);

        context.DependencyEvidence.Should().ContainSingle();
        context.DependencyEvidence.Single().Name.Should().Be("fast-api");
        context.DependencyEvidence.Single().Id.Should().Be(firstIds.Single());
    }

    [Fact]
    public void Rejects_symlinked_dependency_manifests_and_reports_coverage_gap()
    {
        using var workspace = new TemporaryWorkspace();
        var external = workspace.WriteFileOutside("external.txt", "fastapi>=1.0\n");
        var manifest = Path.Combine(workspace.Root, "requirements.txt");
        try
        {
            File.CreateSymbolicLink(manifest, external);
        }
        catch (Exception exception) when (
            exception is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            return;
        }

        var module = new ProjectModuleContext { Name = "sample", Path = workspace.Root };
        var context = new ProjectArchitectureContext
        {
            ProjectName = "sample",
            RootPath = workspace.Root,
            Language = "Python",
            Modules = [module]
        };

        PythonDependencyManifestAnalyzer.Analyze(context, module);

        context.DependencyEvidence.Should().BeEmpty();
        context.DiscoveryDiagnostics.Should().ContainSingle(diagnostic =>
            diagnostic.Code == "PythonDependencyManifestUnreadable" && diagnostic.AffectsCoverage);
    }

    [Fact]
    public void Bounds_manifest_count_and_reports_uninspected_remainder()
    {
        using var workspace = new TemporaryWorkspace();
        for (var index = 0; index < 40; index++)
            workspace.WriteFile($"requirements-{index}.txt", $"package-{index}==1.0\n");

        var module = new ProjectModuleContext { Name = "sample", Path = workspace.Root };
        var context = new ProjectArchitectureContext
        {
            ProjectName = "sample",
            RootPath = workspace.Root,
            Language = "Python",
            Modules = [module]
        };

        PythonDependencyManifestAnalyzer.Analyze(context, module);

        context.DependencyEvidence.Should().HaveCount(32);
        context.DiscoveryDiagnostics.Should().ContainSingle(diagnostic =>
            diagnostic.Code == "PythonDependencyManifestLimitExceeded" && diagnostic.AffectsCoverage);
    }

    [Fact]
    public void Rejects_oversized_manifest_with_coverage_diagnostic()
    {
        using var workspace = new TemporaryWorkspace();
        workspace.WriteFile("requirements.txt", new string('x', 256 * 1024 + 1));
        var module = new ProjectModuleContext { Name = "sample", Path = workspace.Root };
        var context = new ProjectArchitectureContext
        {
            ProjectName = "sample",
            RootPath = workspace.Root,
            Language = "Python",
            Modules = [module]
        };

        PythonDependencyManifestAnalyzer.Analyze(context, module);

        context.DependencyEvidence.Should().BeEmpty();
        context.DiscoveryDiagnostics.Should().ContainSingle(diagnostic =>
            diagnostic.Code == "PythonDependencyManifestUnreadable" && diagnostic.AffectsCoverage);
    }
    private sealed class TemporaryWorkspace : IDisposable
    {
        private readonly List<string> _externalFiles = [];

        public string Root { get; } = Path.Combine(Path.GetTempPath(), $"aegis-python-dependencies-{Guid.NewGuid():N}");

        public TemporaryWorkspace() => Directory.CreateDirectory(Root);

        public string WriteFile(string relativePath, string content)
        {
            var path = Path.Combine(Root, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
            return path;
        }

        public string WriteFileOutside(string relativePath, string content)
        {
            var path = Path.Combine(Path.GetTempPath(), $"aegis-python-external-{Guid.NewGuid():N}-{relativePath}");
            File.WriteAllText(path, content);
            _externalFiles.Add(path);
            return path;
        }

        public void Dispose()
        {
            if (Directory.Exists(Root))
                Directory.Delete(Root, recursive: true);
            foreach (var path in _externalFiles)
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }
    }
}
