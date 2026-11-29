using System.Text.Json;
using Aegis.Architecture.Analysis.Semantics;
using Aegis.Shared.Architecture.Models;
using FluentAssertions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class CSharpCompilationReferenceResolverTests
{
    [Fact]
    public void Resolve_separates_package_compile_assets_by_target_framework()
    {
        using var workspace = new TemporaryWorkspace();
        var packageRoot = workspace.PathFor("packages");
        var packageDirectory = Path.Combine(packageRoot, "sample.package", "1.0.0");
        var net8Asset = Path.Combine(packageDirectory, "lib", "net8.0", "Sample.Package.dll");
        var net10Asset = Path.Combine(packageDirectory, "lib", "net10.0", "Sample.Package.dll");
        workspace.Write(net8Asset, "not loaded by resolver");
        workspace.Write(net10Asset, "not loaded by resolver");
        workspace.Write(Path.Combine(workspace.Root, "obj", "project.assets.json"), CreateAssetsJson(
            """
            {
              "net8.0": {
                "Sample.Package/1.0.0": {
                  "type": "package",
                  "compile": { "lib/net8.0/Sample.Package.dll": {} }
                }
              },
              "net10.0": {
                "Sample.Package/1.0.0": {
                  "type": "package",
                  "compile": { "lib/net10.0/Sample.Package.dll": {} }
                }
              }
            }
            """,
            """
            {
              "Sample.Package/1.0.0": {
                "type": "package",
                "path": "sample.package/1.0.0"
              }
            }
            """,
            packageRoot));
        workspace.CreateReferencePack("net8.0");
        workspace.CreateReferencePack("net10.0");

        var results = new CSharpCompilationReferenceResolver().Resolve(
            new ProjectModuleContext { TargetFrameworks = ["net8.0", "net10.0"] },
            workspace.Root,
            [],
            workspace.DotNetRoot);

        results.Should().HaveCount(2);
        var net8 = results.Single(result => result.TargetFramework == "net8.0");
        var net10 = results.Single(result => result.TargetFramework == "net10.0");
        net8.ReferencePaths.Should().Contain(Path.GetFullPath(net8Asset));
        net8.ReferencePaths.Should().NotContain(Path.GetFullPath(net10Asset));
        net10.ReferencePaths.Should().Contain(Path.GetFullPath(net10Asset));
        net10.ReferencePaths.Should().NotContain(Path.GetFullPath(net8Asset));
        net8.IsComplete.Should().BeTrue();
        net10.IsComplete.Should().BeTrue();
    }

    [Fact]
    public void Resolve_marks_missing_assets_partial_without_invoking_restore()
    {
        using var workspace = new TemporaryWorkspace();
        workspace.CreateReferencePack("net10.0");

        var results = new CSharpCompilationReferenceResolver().Resolve(
            new ProjectModuleContext { TargetFrameworks = ["net10.0"] },
            workspace.Root,
            [],
            workspace.DotNetRoot);

        results.Should().ContainSingle();
        results[0].IsComplete.Should().BeFalse();
        results[0].UnresolvedDependencies.Should().Contain("project.assets.json");
        results[0].Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == "CSharpNuGetAssetsMissing" && diagnostic.AffectsCoverage);
        File.Exists(Path.Combine(workspace.Root, "obj", "project.assets.json")).Should().BeFalse();
    }

    [Fact]
    public void Resolve_keeps_project_reference_outputs_unresolved()
    {
        using var workspace = new TemporaryWorkspace();
        workspace.Write(Path.Combine(workspace.Root, "obj", "project.assets.json"), CreateAssetsJson(
            """
            {
              "net10.0": {
                "Referenced.Project/1.0.0": {
                  "type": "project",
                  "compile": { "bin/placeholder/Referenced.Project.dll": {} }
                }
              }
            }
            """,
            """
            {
              "Referenced.Project/1.0.0": {
                "type": "project",
                "path": "../Referenced.Project/Referenced.Project.csproj"
              }
            }
            """,
            workspace.PathFor("packages")));
        workspace.CreateReferencePack("net10.0");

        var results = new CSharpCompilationReferenceResolver().Resolve(
            new ProjectModuleContext { TargetFrameworks = ["net10.0"] },
            workspace.Root,
            [],
            workspace.DotNetRoot);

        results.Should().ContainSingle();
        results[0].IsComplete.Should().BeFalse();
        results[0].UnresolvedDependencies.Should().Contain("ProjectReference:Referenced.Project/1.0.0");
        results[0].Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == "CSharpProjectReferenceOutputUnavailable");
    }

    private static string CreateAssetsJson(string targets, string libraries, string packageRoot) =>
        $$"""
        {
          "targets": {{targets}},
          "libraries": {{libraries}},
          "packageFolders": {
            {{JsonSerializer.Serialize(packageRoot)}}: {}
          }
        }
        """;

    private sealed class TemporaryWorkspace : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), $"AegisCSharpResolver_{Guid.NewGuid():N}");
        public string DotNetRoot => Path.Combine(Root, "dotnet");

        public TemporaryWorkspace() => Directory.CreateDirectory(Root);

        public string PathFor(string relativePath) =>
            Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));

        public void Write(string path, string content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }

        public void CreateReferencePack(string framework)
        {
            var directory = Path.Combine(DotNetRoot, "packs", "Microsoft.NETCore.App.Ref", "10.0.0", "ref", framework);
            Directory.CreateDirectory(directory);
            Write(Path.Combine(directory, "System.Runtime.dll"), "reference marker");
        }

        public void Dispose()
        {
            if (Directory.Exists(Root))
                Directory.Delete(Root, recursive: true);
        }
    }
}
