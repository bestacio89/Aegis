namespace Aegis.Shared.Repositories;

/// <summary>Repositories and non-fatal diagnostics produced by one discovery operation.</summary>
public sealed record RepositoryDiscoveryResult(
    IReadOnlyList<DiscoveredRepository> Repositories,
    IReadOnlyList<RepositoryDiscoveryDiagnostic> Diagnostics);
