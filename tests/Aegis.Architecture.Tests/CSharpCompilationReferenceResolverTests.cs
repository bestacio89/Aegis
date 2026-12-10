using System.Collections.Immutable;
using System.Text.Json;
using Aegis.Shared.Architecture.Enums;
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
        workspace.CreateReferencePack("net8.0", "8.0.0");
        workspace.CreateReferencePack("net10.0", "10.0.0");

        var results = Resolve(workspace, "net8.0", "net10.0");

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
        workspace.CreateReferencePack("net10.0", "10.0.0");

        var results = Resolve(workspace, "net10.0");

        results.Should().ContainSingle();
        results[0].IsComplete.Should().BeFalse();
        results[0].UnresolvedDependencies.Should().Contain("project.assets.json");
        results[0].Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == "CSharpNuGetAssetsMissing" && diagnostic.AffectsCoverage);
        File.Exists(Path.Combine(workspace.Root, "obj", "project.assets.json")).Should().BeFalse();
    }

    [Fact]
    public void Resolve_keeps_project_reference_outputs_unresolved_even_when_an_output_file_exists()
    {
        using var workspace = new TemporaryWorkspace();
        var projectOutput = workspace.PathFor("Referenced.Project/bin/Debug/net10.0/Referenced.Project.dll");
        workspace.Write(projectOutput, "unverified project output");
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
        workspace.CreateReferencePack("net10.0", "10.0.0");

        var results = Resolve(workspace, "net10.0");

        results.Should().ContainSingle();
        results[0].IsComplete.Should().BeFalse();
        results[0].ReferencePaths.Should().NotContain(Path.GetFullPath(projectOutput));
        results[0].UnresolvedDependencies.Should().Contain("ProjectReference:Referenced.Project/1.0.0");
        results[0].Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == "CSharpProjectReferenceOutputUnavailable");
    }

    [Fact]
    public void Resolve_prefers_neutral_target_when_neutral_and_rid_specific_targets_coexist()
    {
        using var workspace = new TemporaryWorkspace();
        var packageRoot = workspace.PathFor("packages");
        var neutralAsset = Path.Combine(packageRoot, "sample.package", "1.0.0", "lib", "neutral", "Sample.Package.dll");
        var ridAsset = Path.Combine(packageRoot, "sample.package", "1.0.0", "runtimes", "win-x64", "lib", "Sample.Package.dll");
        workspace.Write(neutralAsset, "neutral compile asset");
        workspace.Write(ridAsset, "RID compile asset");
        workspace.Write(Path.Combine(workspace.Root, "obj", "project.assets.json"), CreateAssetsJson(
            """
            {
              "net10.0": {
                "Sample.Package/1.0.0": {
                  "type": "package",
                  "compile": { "lib/neutral/Sample.Package.dll": {} }
                }
              },
              "net10.0/win-x64": {
                "Sample.Package/1.0.0": {
                  "type": "package",
                  "compile": { "runtimes/win-x64/lib/Sample.Package.dll": {} }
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
        workspace.CreateReferencePack("net10.0", "10.0.0");

        var result = Resolve(workspace, "net10.0").Should().ContainSingle().Which;

        result.ReferencePaths.Should().Contain(Path.GetFullPath(neutralAsset));
        result.ReferencePaths.Should().NotContain(Path.GetFullPath(ridAsset));
        result.IsComplete.Should().BeTrue();
    }

    [Fact]
    public void Resolve_does_not_select_rid_specific_target_when_neutral_target_is_missing()
    {
        using var workspace = new TemporaryWorkspace();
        var packageRoot = workspace.PathFor("packages");
        var ridAsset = Path.Combine(packageRoot, "sample.package", "1.0.0", "runtimes", "win-x64", "lib", "Sample.Package.dll");
        workspace.Write(ridAsset, "RID compile asset");
        workspace.Write(Path.Combine(workspace.Root, "obj", "project.assets.json"), CreateAssetsJson(
            """
            {
              "net10.0/win-x64": {
                "Sample.Package/1.0.0": {
                  "type": "package",
                  "compile": { "runtimes/win-x64/lib/Sample.Package.dll": {} }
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
        workspace.CreateReferencePack("net10.0", "10.0.0");

        var result = Resolve(workspace).Should().ContainSingle().Which;

        result.TargetFramework.Should().Be("net10.0");
        result.ReferencePaths.Should().NotContain(Path.GetFullPath(ridAsset));
        result.IsComplete.Should().BeFalse();
        result.UnresolvedDependencies.Should().Contain("NuGet target net10.0");
        result.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == "CSharpNuGetRidTargetAssetsUnavailable" && diagnostic.AffectsCoverage);
    }

    [Fact]
    public void Resolve_rejects_reference_packs_from_an_incompatible_framework_band()
    {
        using var workspace = new TemporaryWorkspace();
        workspace.Write(Path.Combine(workspace.Root, "obj", "project.assets.json"), CreateAssetsJson(
            """{ "net10.0": {} }""",
            "{}",
            workspace.PathFor("packages")));
        workspace.CreateReferencePack("net10.0", "11.0.0");

        var result = Resolve(workspace, "net10.0").Should().ContainSingle().Which;

        result.ReferencePaths.Should().BeEmpty();
        result.IsComplete.Should().BeFalse();
        result.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == "CSharpFrameworkReferencePackUnavailable" && diagnostic.AffectsCoverage);
    }

    [Fact]
    public void Resolve_selects_highest_compatible_servicing_reference_pack()
    {
        using var workspace = new TemporaryWorkspace();
        workspace.Write(Path.Combine(workspace.Root, "obj", "project.assets.json"), CreateAssetsJson(
            """{ "net10.0": {} }""",
            "{}",
            workspace.PathFor("packages")));
        workspace.CreateReferencePack("net10.0", "10.0.2");
        workspace.CreateReferencePack("net10.0", "10.0.5");

        var result = Resolve(workspace, "net10.0").Should().ContainSingle().Which;

        result.ReferencePaths.Should().Contain(Path.GetFullPath(workspace.PathFor(
            "dotnet/packs/Microsoft.NETCore.App.Ref/10.0.5/ref/net10.0/System.Runtime.dll")));
        result.ReferencePaths.Should().NotContain(Path.GetFullPath(workspace.PathFor(
            "dotnet/packs/Microsoft.NETCore.App.Ref/10.0.2/ref/net10.0/System.Runtime.dll")));
        result.IsComplete.Should().BeTrue();
    }

    [Fact]
    public void Resolve_uses_canonical_project_snapshot_instead_of_reparsing_project_xml()
    {
        using var workspace = new TemporaryWorkspace();
        var packageRoot = workspace.PathFor("packages");
        var net8Asset = Path.Combine(packageRoot, "sample.package", "1.0.0", "lib", "net8.0", "Sample.Package.dll");
        var net10Asset = Path.Combine(packageRoot, "sample.package", "1.0.0", "lib", "net10.0", "Sample.Package.dll");
        workspace.Write(net8Asset, "net8 compile asset");
        workspace.Write(net10Asset, "net10 compile asset");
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
        workspace.CreateReferencePack("net8.0", "8.0.0");
        workspace.CreateReferencePack("net10.0", "10.0.0");

        var results = Resolve(workspace, "net10.0");

        results.Should().ContainSingle();
        results[0].TargetFramework.Should().Be("net10.0");
        results[0].ReferencePaths.Should().Contain(Path.GetFullPath(net10Asset));
        results[0].ReferencePaths.Should().NotContain(Path.GetFullPath(net8Asset));
    }

    [Fact]
    public void Resolve_refuses_to_combine_multiple_project_identities_in_one_module_directory()
    {
        using var workspace = new TemporaryWorkspace();
        var firstProject = workspace.PathFor("First.csproj");
        var secondProject = workspace.PathFor("Second.csproj");
        workspace.Write(firstProject, "<Project />");
        workspace.Write(secondProject, "<Project />");

        var registry = new DotNetProjectConfigurationRegistry(ImmutableArray.Create(
            CreateProjectSnapshot(firstProject, "net8.0"),
            CreateProjectSnapshot(secondProject, "net10.0")));
        var module = new ProjectModuleContext
        {
            ProjectFile = firstProject,
            ProjectFiles = [firstProject, secondProject]
        };

        var results = new CSharpCompilationReferenceResolver().Resolve(
            module,
            workspace.Root,
            module.ProjectFiles,
            registry,
            workspace.DotNetRoot);

        results.Should().ContainSingle();
        results[0].TargetFramework.Should().Be("static-inferred");
        results[0].ReferencePaths.Should().BeEmpty();
        results[0].IsComplete.Should().BeFalse();
        results[0].Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == "CSharpProjectOwnershipAmbiguous" && diagnostic.AffectsCoverage);
    }

    private static DotNetProjectConfigurationSnapshot CreateProjectSnapshot(
        string projectFile,
        string targetFramework) =>
        new(
            projectFile,
            sdk: null,
            DotNetConfigurationEvidenceStatus.Declared,
            properties:
            [
                new DotNetProjectPropertyDeclaration(
                    "TargetFramework",
                    targetFramework,
                    condition: null,
                    projectFile)
            ]);

    private static IReadOnlyList<CSharpCompilationReferenceResolver.TargetReferences> Resolve(
        TemporaryWorkspace workspace,
        params string[] targetFrameworks)
    {
        var module = new ProjectModuleContext();
        var registry = DotNetProjectConfigurationRegistry.Empty;

        if (targetFrameworks.Length > 0)
        {
            var projectFile = workspace.PathFor("App.csproj");
            workspace.Write(projectFile, """
                <Project>
                  <PropertyGroup>
                    <TargetFramework>net8.0</TargetFramework>
                  </PropertyGroup>
                </Project>
                """);

            var propertyName = targetFrameworks.Length == 1
                ? "TargetFramework"
                : "TargetFrameworks";
            var snapshot = new DotNetProjectConfigurationSnapshot(
                projectFile,
                sdk: null,
                DotNetConfigurationEvidenceStatus.Declared,
                properties:
                [
                    new DotNetProjectPropertyDeclaration(
                        propertyName,
                        string.Join(';', targetFrameworks),
                        condition: null,
                        projectFile)
                ]);
            registry = new DotNetProjectConfigurationRegistry(ImmutableArray.Create(snapshot));
            module.ProjectFile = projectFile;
            module.ProjectFiles = [projectFile];
        }

        return new CSharpCompilationReferenceResolver().Resolve(
            module,
            workspace.Root,
            module.ProjectFiles,
            registry,
            workspace.DotNetRoot);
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

        public void CreateReferencePack(string framework, string version)
        {
            var directory = Path.Combine(DotNetRoot, "packs", "Microsoft.NETCore.App.Ref", version, "ref", framework);
            Directory.CreateDirectory(directory);
            Write(Path.Combine(directory, "System.Runtime.dll"), $"reference marker {version}");
        }

        public void Dispose()
        {
            if (Directory.Exists(Root))
                Directory.Delete(Root, recursive: true);
        }
    }
}
