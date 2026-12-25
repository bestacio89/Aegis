using System.Collections.Immutable;
using Aegis.Shared.Architecture.Enums;

namespace Aegis.Shared.Architecture.Models;

/// <summary>
/// Immutable, project-scoped record of statically discovered .NET configuration.
/// Raw declarations and their provenance are retained; this snapshot is not an
/// evaluated MSBuild project.
/// </summary>
public sealed record DotNetProjectConfigurationSnapshot
{
    public DotNetProjectConfigurationSnapshot(
        string projectPath,
        string? sdk,
        DotNetConfigurationEvidenceStatus status,
        ImmutableArray<DotNetProjectPropertyDeclaration> properties = default,
        ImmutableArray<DotNetProjectItemDeclaration> items = default,
        ImmutableArray<DotNetProjectImportDeclaration> imports = default,
        ImmutableArray<DotNetTargetConfigurationSnapshot> targets = default,
        ImmutableArray<AnalysisDiagnostic> diagnostics = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectPath);

        ProjectPath = Path.GetFullPath(projectPath);
        ProjectDirectory = Path.GetDirectoryName(ProjectPath)
            ?? throw new ArgumentException("The project path must have a parent directory.", nameof(projectPath));
        Sdk = string.IsNullOrWhiteSpace(sdk) ? null : sdk.Trim();
        Status = status;
        Properties = properties.IsDefault
            ? ImmutableArray<DotNetProjectPropertyDeclaration>.Empty
            : properties;
        Items = items.IsDefault
            ? ImmutableArray<DotNetProjectItemDeclaration>.Empty
            : items;
        Imports = imports.IsDefault
            ? ImmutableArray<DotNetProjectImportDeclaration>.Empty
            : imports;
        Targets = targets.IsDefault
            ? ImmutableArray<DotNetTargetConfigurationSnapshot>.Empty
            : targets;
        Diagnostics = diagnostics.IsDefault
            ? ImmutableArray<AnalysisDiagnostic>.Empty
            : diagnostics;

        var duplicateTarget = Targets
            .GroupBy(target => target.TargetFramework, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => group.Count() > 1);

        if (duplicateTarget is not null)
        {
            throw new ArgumentException(
                $"Target framework '{duplicateTarget.Key}' occurs more than once in the project snapshot.",
                nameof(targets));
        }
    }

    public string ProjectPath { get; }

    public string ProjectDirectory { get; }

    public string? Sdk { get; }

    public DotNetConfigurationEvidenceStatus Status { get; }

    public ImmutableArray<DotNetProjectPropertyDeclaration> Properties { get; }

    public ImmutableArray<DotNetProjectItemDeclaration> Items { get; }

    public ImmutableArray<DotNetProjectImportDeclaration> Imports { get; }

    public ImmutableArray<DotNetTargetConfigurationSnapshot> Targets { get; }

    public ImmutableArray<AnalysisDiagnostic> Diagnostics { get; }
}
