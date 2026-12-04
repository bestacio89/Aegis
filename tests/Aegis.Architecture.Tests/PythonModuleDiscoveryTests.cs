using Aegis.Architecture.Analysis.Semantics;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using FluentAssertions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class PythonModuleDiscoveryTests
{
    [Fact]
    public void Discover_separates_production_test_and_generated_sources()
    {
        var root = CreateTemporaryDirectory();
        try
        {
            var production = WriteSource(root, "src/app.py");
            var test = WriteSource(root, "tests/test_app.py");
            var conftest = WriteSource(root, "conftest.py");
            var generated = WriteSource(root, "generated/client.py");

            var context = CreateContext(root,
                new ProjectModuleContext { Name = "sample", Path = root, Languages = ["Python"] });

            var scope = new PythonModuleDiscovery().Discover(context).Should().ContainSingle().Which;

            scope.SourceFiles.Should().BeEquivalentTo([production, test, conftest, generated]);
            scope.ProductionFiles.Should().ContainSingle().Which.Should().Be(production);
            scope.TestFiles.Should().BeEquivalentTo([test, conftest]);
            scope.GeneratedFiles.Should().ContainSingle().Which.Should().Be(generated);
            scope.SourceRoots.Should().Contain(rootScope =>
                rootScope.Path == Path.GetFullPath(Path.Combine(root, "src"))
                && rootScope.Ownership == "Production"
                && rootScope.Origin == "Convention");
            scope.IsComplete.Should().BeTrue();
            context.DiscoveryDiagnostics.Should().BeEmpty();
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Discover_does_not_absorb_nested_non_python_module_sources()
    {
        var root = CreateTemporaryDirectory();
        try
        {
            var rootSource = WriteSource(root, "src/root.py");
            var nestedModule = Path.Combine(root, "packages", "nested");
            var nestedSource = WriteSource(nestedModule, "nested.py");

            var context = CreateContext(root,
                new ProjectModuleContext { Name = "workspace", Path = root, Languages = ["Python"] },
                new ProjectModuleContext { Name = "nested", Path = nestedModule, Languages = ["C#"] });

            var scope = new PythonModuleDiscovery().Discover(context).Should().ContainSingle().Which;

            scope.SourceFiles.Should().ContainSingle().Which.Should().Be(rootSource);
            scope.SourceFiles.Should().NotContain(nestedSource);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Discover_infers_root_scope_when_python_is_detected_without_build_modules()
    {
        var root = CreateTemporaryDirectory();
        try
        {
            var source = WriteSource(root, "app.py");
            var context = CreateContext(root);
            context.Language = "Python";
            context.ProjectName = "inferred";

            var scope = new PythonModuleDiscovery().Discover(context).Should().ContainSingle().Which;

            scope.ModuleName.Should().Be("inferred");
            scope.ModulePath.Should().Be(Path.GetFullPath(root));
            scope.SourceFiles.Should().ContainSingle().Which.Should().Be(source);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Discover_rejects_module_paths_outside_workspace()
    {
        var root = CreateTemporaryDirectory();
        var outside = CreateTemporaryDirectory();
        try
        {
            WriteSource(outside, "outside.py");
            var context = CreateContext(root,
                new ProjectModuleContext { Name = "escape", Path = outside, Languages = ["Python"] });

            var scopes = new PythonModuleDiscovery().Discover(context);

            scopes.Should().BeEmpty();
            context.DiscoveryDiagnostics.Should().ContainSingle()
                .Which.Code.Should().Be("PythonModuleOutsideWorkspace");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(outside, recursive: true);
        }
    }

    [Fact]
    public void Discover_does_not_follow_symbolic_link_directories()
    {
        var root = CreateTemporaryDirectory();
        var outside = CreateTemporaryDirectory();
        try
        {
            var outsideSource = WriteSource(outside, "outside.py");
            var link = Path.Combine(root, "linked");
            try
            {
                Directory.CreateSymbolicLink(link, outside);
            }
            catch (Exception exception) when (exception is UnauthorizedAccessException or PlatformNotSupportedException or IOException)
            {
                return;
            }

            var context = CreateContext(root,
                new ProjectModuleContext { Name = "sample", Path = root, Languages = ["Python"] });

            var scope = new PythonModuleDiscovery().Discover(context).Should().ContainSingle().Which;

            scope.SourceFiles.Should().NotContain(outsideSource);
            context.DiscoveryDiagnostics.Should().Contain(diagnostic =>
                diagnostic.Code == "PythonSourceDirectoryLinkSkipped" && diagnostic.AffectsCoverage);
            scope.IsComplete.Should().BeFalse();
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(outside, recursive: true);
        }
    }

    [Fact]
    public void Discover_uses_declared_python_root_ownership_and_reports_unknown_sources()
    {
        var root = CreateTemporaryDirectory();
        try
        {
            var production = WriteSource(root, "application/app.py");
            var test = WriteSource(root, "verification/test_app.py");
            var generated = WriteSource(root, "artifacts/client.py");
            var unknown = WriteSource(root, "miscellaneous/tool.py");

            var module = new ProjectModuleContext
            {
                Name = "sample",
                Path = root,
                Languages = ["Python"],
                SourceRoots =
                [
                    new ProjectSourceRoot
                    {
                        Directory = "application",
                        Ownership = ProjectSourceRootOwnership.Production,
                        Languages = ["Python"]
                    },
                    new ProjectSourceRoot
                    {
                        Directory = "verification",
                        Ownership = ProjectSourceRootOwnership.Test,
                        Languages = ["Python"]
                    },
                    new ProjectSourceRoot
                    {
                        Directory = "artifacts",
                        IsGenerated = true,
                        Languages = ["Python"]
                    }
                ]
            };

            var context = CreateContext(root, module);
            var scope = new PythonModuleDiscovery().Discover(context).Should().ContainSingle().Which;

            scope.SourceFiles.Should().BeEquivalentTo([production, test, generated, unknown]);
            scope.ProductionFiles.Should().ContainSingle().Which.Should().Be(production);
            scope.TestFiles.Should().ContainSingle().Which.Should().Be(test);
            scope.GeneratedFiles.Should().ContainSingle().Which.Should().Be(generated);
            scope.UnclassifiedFiles.Should().ContainSingle().Which.Should().Be(unknown);
            scope.IsComplete.Should().BeFalse();
            context.DiscoveryDiagnostics.Should().ContainSingle(diagnostic =>
                diagnostic.Code == "PythonSourceOwnershipUnknown"
                && diagnostic.AffectsCoverage
                && diagnostic.Target == Path.GetFullPath(root));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Discover_does_not_apply_roots_declared_for_another_language()
    {
        var root = CreateTemporaryDirectory();
        try
        {
            var source = WriteSource(root, "application/app.py");
            var module = new ProjectModuleContext
            {
                Name = "sample",
                Path = root,
                Languages = ["Python"],
                SourceRoots =
                [
                    new ProjectSourceRoot
                    {
                        Directory = "application",
                        Ownership = ProjectSourceRootOwnership.Production,
                        Languages = ["Java"]
                    }
                ]
            };

            var context = CreateContext(root, module);
            var scope = new PythonModuleDiscovery().Discover(context).Should().ContainSingle().Which;

            scope.SourceFiles.Should().ContainSingle().Which.Should().Be(source);
            scope.ProductionFiles.Should().BeEmpty();
            scope.UnclassifiedFiles.Should().ContainSingle().Which.Should().Be(source);
            context.DiscoveryDiagnostics.Should().Contain(diagnostic =>
                diagnostic.Code == "PythonSourceOwnershipUnknown" && diagnostic.AffectsCoverage);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Discover_prefers_the_most_specific_overlapping_source_root()
    {
        var root = CreateTemporaryDirectory();
        try
        {
            var production = WriteSource(root, "src/app.py");
            var test = WriteSource(root, "src/tests/test_app.py");
            var module = new ProjectModuleContext
            {
                Name = "sample",
                Path = root,
                Languages = ["Python"],
                SourceRoots =
                [
                    new ProjectSourceRoot
                    {
                        Directory = "src",
                        Ownership = ProjectSourceRootOwnership.Production,
                        Languages = ["Python"]
                    },
                    new ProjectSourceRoot
                    {
                        Directory = "src/tests",
                        Ownership = ProjectSourceRootOwnership.Test,
                        Languages = ["Python"]
                    }
                ]
            };

            var context = CreateContext(root, module);
            var scope = new PythonModuleDiscovery().Discover(context).Should().ContainSingle().Which;

            scope.ProductionFiles.Should().ContainSingle().Which.Should().Be(production);
            scope.TestFiles.Should().ContainSingle().Which.Should().Be(test);
            scope.UnclassifiedFiles.Should().BeEmpty();
            scope.IsComplete.Should().BeTrue();
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Discover_rejects_declared_source_roots_outside_the_module()
    {
        var root = CreateTemporaryDirectory();
        var outside = CreateTemporaryDirectory();
        try
        {
            var module = new ProjectModuleContext
            {
                Name = "sample",
                Path = root,
                Languages = ["Python"],
                SourceRoots =
                [
                    new ProjectSourceRoot
                    {
                        Directory = outside,
                        Ownership = ProjectSourceRootOwnership.Production,
                        Languages = ["Python"]
                    }
                ]
            };

            var context = CreateContext(root, module);
            var scope = new PythonModuleDiscovery().Discover(context).Should().ContainSingle().Which;

            scope.ProductionFiles.Should().BeEmpty();
            scope.IsComplete.Should().BeFalse();
            context.DiscoveryDiagnostics.Should().Contain(diagnostic =>
                diagnostic.Code == "PythonSourceRootOutsideBoundary"
                && diagnostic.AffectsCoverage
                && Path.GetFullPath(outside).Equals(diagnostic.Target,
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(outside, recursive: true);
        }
    }

    [Fact]
    public void Discover_reports_the_specific_root_when_declared_ownership_is_unknown()
    {
        var root = CreateTemporaryDirectory();
        try
        {
            var source = WriteSource(root, "unclassified/tool.py");
            var unknownRoot = Path.Combine(root, "unclassified");
            var module = new ProjectModuleContext
            {
                Name = "sample",
                Path = root,
                Languages = ["Python"],
                SourceRoots =
                [
                    new ProjectSourceRoot
                    {
                        Directory = "unclassified",
                        Ownership = ProjectSourceRootOwnership.Unknown,
                        Languages = ["Python"]
                    }
                ]
            };

            var context = CreateContext(root, module);
            var scope = new PythonModuleDiscovery().Discover(context).Should().ContainSingle().Which;

            scope.SourceFiles.Should().ContainSingle().Which.Should().Be(source);
            scope.UnclassifiedFiles.Should().ContainSingle().Which.Should().Be(source);
            scope.ProductionFiles.Should().BeEmpty();
            scope.TestFiles.Should().BeEmpty();
            scope.IsComplete.Should().BeFalse();
            context.DiscoveryDiagnostics.Should().ContainSingle(diagnostic =>
                diagnostic.Code == "PythonSourceOwnershipUnknown"
                && diagnostic.AffectsCoverage
                && diagnostic.Target == Path.GetFullPath(unknownRoot));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static ProjectArchitectureContext CreateContext(
        string root,
        params ProjectModuleContext[] modules) =>
        new()
        {
            RootPath = root,
            ProjectName = "sample",
            Language = "Multi-Language",
            Modules = [.. modules]
        };

    private static string CreateTemporaryDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static string WriteSource(string root, string relativePath)
    {
        var path = Path.GetFullPath(Path.Combine(root, relativePath));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "value = 1\n");
        return path;
    }
}
