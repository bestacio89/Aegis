namespace Aegis.Shared.Architecture.Models.Policies.Dependency;

public sealed class DependencyPolicy
{
    /// <summary>Enables dependency manifest declaration discovery.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Controls collection of package version declarations for dependency-version analysis.
    /// This does not query registries or determine whether a package is outdated.
    /// </summary>
    public bool CheckOutdatedPackages { get; set; } = true;

    /// <summary>
    /// Controls collection of declared dependency references.
    /// This does not determine whether a reference is used by source code.
    /// </summary>
    public bool CheckUnusedReferences { get; set; } = true;
}
