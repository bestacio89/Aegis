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
        IEnumerable<DotNetProjectPropertyDeclaration>? properties = null,
        IEnumerable<DotNetProjectItemDeclaration>? items = null,
        IEnumerable<AnalysisDiagnostic>? diagnostics = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetFramework);

        TargetFramework = targetFramework.Trim();
        TargetFrameworkStatus = targetFrameworkStatus;
        Properties = properties?.ToImmutableArray()
            ?? ImmutableArray<DotNetProjectPropertyDeclaration>.Empty;
        Items = items?.ToImmutableArray()
            ?? ImmutableArray<DotNetProjectItemDeclaration>.Empty;
        Diagnostics = diagnostics?.ToImmutableArray()
            ?? ImmutableArray<AnalysisDiagnostic>.Empty;
    }

    public string TargetFramework { get; }

    public DotNetConfigurationEvidenceStatus TargetFrameworkStatus { get; }

    public ImmutableArray<DotNetProjectPropertyDeclaration> Properties { get; }

    public ImmutableArray<DotNetProjectItemDeclaration> Items { get; }

    public ImmutableArray<AnalysisDiagnostic> Diagnostics { get; }
}
