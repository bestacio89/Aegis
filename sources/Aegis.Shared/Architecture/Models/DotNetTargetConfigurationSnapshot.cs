using System.Collections.Immutable;
using Aegis.Shared.Architecture.Enums;

namespace Aegis.Shared.Architecture.Models;

/// <summary>
/// Immutable configuration declarations associated with one target framework.
/// It does not imply that conditional MSBuild evaluation has occurred.
/// </summary>
public sealed record DotNetTargetConfigurationSnapshot
{
    public DotNetTargetConfigurationSnapshot(
        string targetFramework,
        DotNetConfigurationEvidenceStatus targetFrameworkStatus,
        ImmutableArray<DotNetProjectPropertyDeclaration> properties = default,
        ImmutableArray<DotNetProjectItemDeclaration> items = default,
        ImmutableArray<AnalysisDiagnostic> diagnostics = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetFramework);

        TargetFramework = targetFramework.Trim();
        TargetFrameworkStatus = targetFrameworkStatus;
        Properties = properties.IsDefault
            ? ImmutableArray<DotNetProjectPropertyDeclaration>.Empty
            : properties;
        Items = items.IsDefault
            ? ImmutableArray<DotNetProjectItemDeclaration>.Empty
            : items;
        Diagnostics = diagnostics.IsDefault
            ? ImmutableArray<AnalysisDiagnostic>.Empty
            : diagnostics;
    }

    public string TargetFramework { get; }

    public DotNetConfigurationEvidenceStatus TargetFrameworkStatus { get; }

    public ImmutableArray<DotNetProjectPropertyDeclaration> Properties { get; }

    public ImmutableArray<DotNetProjectItemDeclaration> Items { get; }

    public ImmutableArray<AnalysisDiagnostic> Diagnostics { get; }
}
