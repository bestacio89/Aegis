using System.Collections.Immutable;
using Aegis.Architecture.Analysis.Configuration;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class DotNetProjectConfigurationProjectorTests
{
    [Fact]
    public void Create_projects_only_unconditional_literal_properties()
    {
        var path = Path.Combine(Path.GetTempPath(), "Aegis", "Sample.csproj");
        var snapshot = CreateSnapshot(path, properties:
        [
            new("TargetFramework", "net10.0", null, path),
            new("UseWPF", "true", "'$(Configuration)' == 'Debug'", path),
            new("OutputType", "Exe", null, path),
            new("OutputType", "WinExe", null, path),
            new("AssemblyName", "$(MSBuildProjectName)", null, path)
        ]);
        var projection = DotNetProjectConfigurationProjector.Create(snapshot);
        Assert.Equal(new[] { "net10.0" }, projection.TargetFrameworks);
        Assert.False(projection.Properties.ContainsKey("UseWPF"));
        Assert.False(projection.Properties.ContainsKey("OutputType"));
        Assert.False(projection.Properties.ContainsKey("AssemblyName"));
    }

    [Fact]
    public void Create_projects_only_literal_package_includes()
    {
        var path = Path.Combine(Path.GetTempPath(), "Aegis", "Sample.csproj");
        var snapshot = CreateSnapshot(path, items:
        [
            new("PackageReference", "Serilog", null, null, null, path),
            new("PackageReference", null, "Newtonsoft.Json", null, null, path),
            new("PackageReference", null, null, "Removed.Package", null, path),
            new("PackageReference", "Microsoft.Extensions.*", null, null, null, path),
            new("PackageReference", "Conditional.Package", null, null, "'$(TargetFramework)' == 'net10.0'", path),
            new("PackageReference", "Microsoft.EntityFrameworkCore;Microsoft.Extensions.Logging", null, null, null, path)
        ]);
        var projection = DotNetProjectConfigurationProjector.Create(snapshot);
        Assert.Equal(
            new[] { "Microsoft.EntityFrameworkCore", "Microsoft.Extensions.Logging", "Serilog" },
            projection.PackageReferences.OrderBy(value => value, StringComparer.Ordinal));
    }

    [Fact]
    public void ResolveProjectReferences_requires_exact_registered_project_identity()
    {
        var root = Path.Combine(Path.GetTempPath(), "Aegis", Guid.NewGuid().ToString("N"));
        var sourcePath = Path.Combine(root, "Application", "Application.csproj");
        var targetPath = Path.Combine(root, "Domain", "Domain.csproj");
        var source = CreateSnapshot(sourcePath, items:
        [
            new("ProjectReference", @"..\Domain\Domain.csproj", null, null, null, sourcePath),
            new("ProjectReference", @"..\Missing\Missing.csproj", null, null, null, sourcePath)
        ]);
        var target = CreateSnapshot(targetPath);
        var registry = new DotNetProjectConfigurationRegistry([source, target]);
        var projection = DotNetProjectConfigurationProjector.Create(source);
        Assert.Equal(new[] { Path.GetFullPath(targetPath) }, projection.ResolveProjectReferences(registry));
    }

    [Fact]
    public void Create_marks_unavailable_snapshot_incomplete_but_retains_known_declarations()
    {
        var path = Path.Combine(Path.GetTempPath(), "Aegis", "Partial.csproj");
        var snapshot = CreateSnapshot(path, DotNetConfigurationEvidenceStatus.Unavailable,
            [new("TargetFramework", "net10.0", null, path)]);
        var projection = DotNetProjectConfigurationProjector.Create(snapshot);
        Assert.False(projection.IsComplete);
        Assert.Equal(new[] { "net10.0" }, projection.TargetFrameworks);
    }

    private static DotNetProjectConfigurationSnapshot CreateSnapshot(
        string path,
        DotNetConfigurationEvidenceStatus status = DotNetConfigurationEvidenceStatus.Declared,
        ImmutableArray<DotNetProjectPropertyDeclaration> properties = default,
        ImmutableArray<DotNetProjectItemDeclaration> items = default) =>
        new(path, "Microsoft.NET.Sdk", status, properties, items);
}
