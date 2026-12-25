using System.Collections.Immutable;
using System.Text.Json;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using FluentAssertions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class DotNetProjectConfigurationRegistryTests
{
    [Fact]
    public void Registry_indexes_projects_by_project_file_identity()
    {
        using var workspace = new TemporaryWorkspace();
        var firstProjectPath = workspace.Write("src/Api/Api.csproj", "<Project />");
        var secondProjectPath = workspace.Write("src/Domain/Domain.csproj", "<Project />");

        var first = CreateSnapshot(firstProjectPath);
        var second = CreateSnapshot(secondProjectPath);
        var registry = new DotNetProjectConfigurationRegistry([second, first]);

        registry.Count.Should().Be(2);
        registry.Projects.Select(project => project.ProjectPath)
            .Should().BeInAscendingOrder(StringComparer.Ordinal);
        registry.GetRequiredProject(firstProjectPath).Should().BeSameAs(first);
        registry.GetRequiredProject(secondProjectPath).Should().BeSameAs(second);
    }

    [Fact]
    public void Registry_rejects_duplicate_project_file_identity()
    {
        using var workspace = new TemporaryWorkspace();
        var projectPath = workspace.Write("src/Api/Api.csproj", "<Project />");
        var first = CreateSnapshot(projectPath);
        var duplicate = CreateSnapshot(projectPath);

        var action = () => new DotNetProjectConfigurationRegistry([first, duplicate]);

        action.Should().Throw<ArgumentException>()
            .WithMessage("*already exists*");
    }

    [Fact]
    public void Snapshot_copies_declaration_collections_and_preserves_conditions_and_provenance()
    {
        using var workspace = new TemporaryWorkspace();
        var projectPath = workspace.Write("src/Api/Api.csproj", "<Project />");
        var propertyFile = workspace.Write("Directory.Build.props", "<Project />");
        var properties = new List<DotNetProjectPropertyDeclaration>
        {
            new("TargetFramework", "net10.0", "'$(Configuration)' == 'Release'", propertyFile)
        };

        var snapshot = new DotNetProjectConfigurationSnapshot(
            projectPath,
            "Microsoft.NET.Sdk",
            DotNetConfigurationEvidenceStatus.Declared,
            properties: properties.ToImmutableArray());

        properties.Clear();

        snapshot.Properties.Should().ContainSingle();
        snapshot.Properties[0].Name.Should().Be("TargetFramework");
        snapshot.Properties[0].Value.Should().Be("net10.0");
        snapshot.Properties[0].Condition.Should().Be("'$(Configuration)' == 'Release'");
        snapshot.Properties[0].SourceFile.Should().Be(Path.GetFullPath(propertyFile));
    }

    [Fact]
    public void Snapshot_rejects_duplicate_target_framework_entries()
    {
        using var workspace = new TemporaryWorkspace();
        var projectPath = workspace.Write("Api.csproj", "<Project />");
        var targets = ImmutableArray.Create(
            new DotNetTargetConfigurationSnapshot("net10.0", DotNetConfigurationEvidenceStatus.Declared),
            new DotNetTargetConfigurationSnapshot("NET10.0", DotNetConfigurationEvidenceStatus.Resolved));

        var action = () => new DotNetProjectConfigurationSnapshot(
            projectPath,
            "Microsoft.NET.Sdk",
            DotNetConfigurationEvidenceStatus.Declared,
            targets: targets);

        action.Should().Throw<ArgumentException>()
            .WithMessage("*occurs more than once*");
    }

    [Fact]
    public void Import_cannot_claim_resolution_without_a_resolved_project_path()
    {
        using var workspace = new TemporaryWorkspace();
        var projectPath = workspace.Write("Api.csproj", "<Project />");

        var action = () => new DotNetProjectImportDeclaration(
            "../Directory.Build.props",
            null,
            projectPath,
            DotNetConfigurationEvidenceStatus.Resolved);

        action.Should().Throw<ArgumentException>()
            .WithMessage("*must identify its resolved project path*");
    }

    [Fact]
    public void Architecture_context_starts_with_an_empty_canonical_registry()
    {
        var context = new ProjectArchitectureContext();

        context.DotNetProjectConfigurations.Should().BeSameAs(
            DotNetProjectConfigurationRegistry.Empty);
    }

    [Fact]
    public void Registry_round_trips_populated_project_and_target_snapshots()
    {
        using var workspace = new TemporaryWorkspace();
        var projectPath = workspace.Write("src/Api/Api.csproj", "<Project />");
        var propsPath = workspace.Write("Directory.Build.props", "<Project />");
        var itemPath = workspace.Write("src/Api/Api.csproj", "<Project />");
        var item = new DotNetProjectItemDeclaration(
            "PackageReference",
            "Example.Package",
            null,
            null,
            null,
            itemPath,
            ImmutableDictionary<string, string>.Empty.Add("Version", "1.2.3"));
        var property = new DotNetProjectPropertyDeclaration(
            "TargetFramework",
            "net10.0",
            null,
            propsPath);
        var target = new DotNetTargetConfigurationSnapshot(
            "net10.0",
            DotNetConfigurationEvidenceStatus.Declared,
            [property],
            [item]);
        var snapshot = new DotNetProjectConfigurationSnapshot(
            projectPath,
            "Microsoft.NET.Sdk",
            DotNetConfigurationEvidenceStatus.Declared,
            [property],
            [item],
            targets: [target]);
        var registry = new DotNetProjectConfigurationRegistry([snapshot]);

        var json = JsonSerializer.Serialize(registry);
        var restored = JsonSerializer.Deserialize<DotNetProjectConfigurationRegistry>(json);

        restored.Should().NotBeNull();
        restored!.Count.Should().Be(1);
        var restoredSnapshot = restored.GetRequiredProject(projectPath);
        restoredSnapshot.Targets.Should().ContainSingle();
        restoredSnapshot.Targets[0].Properties.Should().ContainSingle();
        restoredSnapshot.Items.Should().ContainSingle();
        restoredSnapshot.Items[0].Metadata.Should().ContainKey("Version")
            .WhoseValue.Should().Be("1.2.3");
    }

    private static DotNetProjectConfigurationSnapshot CreateSnapshot(string projectPath) =>
        new(
            projectPath,
            "Microsoft.NET.Sdk",
            DotNetConfigurationEvidenceStatus.Declared);

    private sealed class TemporaryWorkspace : IDisposable
    {
        public string Root { get; } = Path.Combine(
            Path.GetTempPath(),
            $"AegisDotNetConfiguration_{Guid.NewGuid():N}");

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
