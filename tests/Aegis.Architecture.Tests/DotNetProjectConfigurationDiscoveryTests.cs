using Aegis.Architecture.Analysis.Configuration;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using FluentAssertions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class DotNetProjectConfigurationDiscoveryTests
{
    [Fact]
    public void Discovery_keeps_multiple_projects_in_the_same_directory_distinct()
    {
        using var workspace = new TemporaryWorkspace();
        var first = workspace.Write("src/Shared/Shared.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
            </Project>
            """);
        var second = workspace.Write("src/Shared/Shared.Tests.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework><IsTestProject>true</IsTestProject></PropertyGroup>
            </Project>
            """);

        var diagnostics = new List<AnalysisDiagnostic>();
        var registry = new DotNetProjectConfigurationDiscoverer().Discover(
            workspace.Root,
            [second, first],
            diagnostics);

        registry.Count.Should().Be(2);
        registry.Projects.Select(project => project.ProjectPath)
            .Should().BeInAscendingOrder(
                OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        registry.GetRequiredProject(first).Sdk.Should().Be("Microsoft.NET.Sdk");
        registry.GetRequiredProject(second).Properties.Should().Contain(
            property => property.Name == "IsTestProject" && property.Value == "true");
    }

    [Fact]
    public void Discovery_preserves_directory_props_and_nested_import_provenance_and_conditions()
    {
        using var workspace = new TemporaryWorkspace();
        var props = workspace.Write("Directory.Build.props", """
            <Project>
              <PropertyGroup Condition="'$(Configuration)' == 'Release'">
                <Nullable>enable</Nullable>
              </PropertyGroup>
              <Import Project="build/Shared.props" />
            </Project>
            """);
        var nested = workspace.Write("build/Shared.props", """
            <Project>
              <PropertyGroup><ImplicitUsings>enable</ImplicitUsings></PropertyGroup>
            </Project>
            """);
        var project = workspace.Write("src/Api/Api.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFrameworks>net9.0;net10.0</TargetFrameworks></PropertyGroup>
              <ItemGroup><PackageReference Include="Example.Package" Version="1.2.3" /></ItemGroup>
            </Project>
            """);
        var targets = workspace.Write("Directory.Build.targets", """
            <Project><PropertyGroup><TreatWarningsAsErrors>true</TreatWarningsAsErrors></PropertyGroup></Project>
            """);

        var registry = new DotNetProjectConfigurationDiscoverer().Discover(
            workspace.Root,
            [project, props, nested, targets],
            []);

        var snapshot = registry.GetRequiredProject(project);
        snapshot.Properties.Should().Contain(property =>
            property.Name == "Nullable"
            && property.SourceFile == Path.GetFullPath(props)
            && property.Condition == "'$(Configuration)' == 'Release'");
        snapshot.Properties.Should().Contain(property =>
            property.Name == "ImplicitUsings"
            && property.SourceFile == Path.GetFullPath(nested));
        snapshot.Properties.Should().Contain(property =>
            property.Name == "TreatWarningsAsErrors"
            && property.SourceFile == Path.GetFullPath(targets));
        snapshot.Targets.Select(target => target.TargetFramework)
            .Should().BeEquivalentTo(["net9.0", "net10.0"]);
        snapshot.Targets.Should().OnlyContain(target =>
            target.Properties.Any(property =>
                property.Name == "Nullable"
                && property.SourceFile == Path.GetFullPath(props)
                && property.Condition == "'$(Configuration)' == 'Release'"));
        snapshot.Targets.Should().OnlyContain(target =>
            target.Items.Any(item =>
                item.ItemType == "PackageReference"
                && item.Include == "Example.Package"
                && item.SourceFile == Path.GetFullPath(project)));
        snapshot.Imports.Should().Contain(import =>
            import.ProjectExpression == "Directory.Build.props (nearest)"
            && import.ResolvedProjectPath == Path.GetFullPath(props));
        snapshot.Imports.Should().Contain(import =>
            import.ProjectExpression == "Directory.Build.targets (nearest)"
            && import.ResolvedProjectPath == Path.GetFullPath(targets));
        snapshot.Imports.Should().Contain(import =>
            import.ProjectExpression == "build/Shared.props"
            && import.ResolvedProjectPath == Path.GetFullPath(nested));
    }

    [Fact]
    public void Discovery_resolves_only_the_known_this_file_directory_token()
    {
        using var workspace = new TemporaryWorkspace();
        var imported = workspace.Write("config/Build.props", """
            <Project><PropertyGroup><LangVersion>preview</LangVersion></PropertyGroup></Project>
            """);
        var project = workspace.Write("src/Api/Api.csproj", """
            <Project>
              <Import Project="$(MSBuildThisFileDirectory)../../config/Build.props" />
              <Import Project="$(UnknownProperty)/Other.props" />
              <Import Project="config/*.props" />
            </Project>
            """);

        var registry = new DotNetProjectConfigurationDiscoverer().Discover(
            workspace.Root,
            [project],
            []);

        var snapshot = registry.GetRequiredProject(project);
        snapshot.Properties.Should().Contain(property =>
            property.Name == "LangVersion" && property.SourceFile == Path.GetFullPath(imported));
        snapshot.Imports.Should().Contain(import =>
            import.ProjectExpression == "$(UnknownProperty)/Other.props"
            && import.Status == DotNetConfigurationEvidenceStatus.Unavailable);
        snapshot.Imports.Should().Contain(import =>
            import.ProjectExpression == "config/*.props"
            && import.Status == DotNetConfigurationEvidenceStatus.Unavailable);
    }

    [Fact]
    public void Discovery_stops_import_cycles_and_records_coverage_diagnostic()
    {
        using var workspace = new TemporaryWorkspace();
        var first = workspace.Write("src/Api/Api.csproj", """
            <Project><Import Project="Cycle.props" /></Project>
            """);
        workspace.Write("src/Api/Cycle.props", """
            <Project><Import Project="Api.csproj" /></Project>
            """);

        var diagnostics = new List<AnalysisDiagnostic>();
        var registry = new DotNetProjectConfigurationDiscoverer().Discover(
            workspace.Root,
            [first],
            diagnostics);

        registry.Count.Should().Be(1);
        diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == "DotNetImportCycleDetected"
            && diagnostic.AffectsCoverage);
    }

    [Fact]
    public void Discovery_rejects_imports_that_escape_the_governed_workspace()
    {
        using var workspace = new TemporaryWorkspace();
        var outside = Path.Combine(Path.GetDirectoryName(workspace.Root)!, "outside.props");
        File.WriteAllText(outside, "<Project />");
        try
        {
            var project = workspace.Write("src/Api/Api.csproj", """
                <Project><Import Project="../../../outside.props" /></Project>
                """);

            var registry = new DotNetProjectConfigurationDiscoverer().Discover(
                workspace.Root,
                [project],
                []);

            registry.GetRequiredProject(project).Imports.Should().Contain(import =>
                import.Status == DotNetConfigurationEvidenceStatus.Unavailable);
        }
        finally
        {
            if (File.Exists(outside))
                File.Delete(outside);
        }
    }

    [Fact]
    public void Discovery_is_deterministic_for_identical_workspace_inputs()
    {
        using var workspace = new TemporaryWorkspace();
        var project = workspace.Write("src/Api/Api.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
              <ItemGroup><PackageReference Include="Example.Package" Version="1.2.3" /></ItemGroup>
            </Project>
            """);

        var discoverer = new DotNetProjectConfigurationDiscoverer();
        var first = discoverer.Discover(workspace.Root, [project], []);
        var second = discoverer.Discover(workspace.Root, [project], []);

        first.Projects.Should().BeEquivalentTo(second.Projects);
    }

    private sealed class TemporaryWorkspace : IDisposable
    {
        public string Root { get; } = Path.Combine(
            Path.GetTempPath(),
            $"AegisDotNetDiscovery_{Guid.NewGuid():N}");

        public TemporaryWorkspace() => Directory.CreateDirectory(Root);

        public string Write(string relativePath, string content)
        {
            var path = Path.Combine(
                Root,
                relativePath.Replace('/', Path.DirectorySeparatorChar));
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
