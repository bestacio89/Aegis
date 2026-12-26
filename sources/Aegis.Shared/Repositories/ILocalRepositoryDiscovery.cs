namespace Aegis.Shared.Repositories;

/// <summary>Discovers local Git repositories beneath explicitly supplied roots.</summary>
public interface ILocalRepositoryDiscovery
{
    /// <summary>Discovers repositories and returns diagnostics for roots that could not be resolved.</summary>
    ValueTask<RepositoryDiscoveryResult> DiscoverAsync(
        IEnumerable<string> roots,
        CancellationToken cancellationToken = default);
}
