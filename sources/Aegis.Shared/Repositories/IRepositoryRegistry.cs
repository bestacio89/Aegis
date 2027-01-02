namespace Aegis.Shared.Repositories;

/// <summary>Durable registry for locally discovered repositories.</summary>
public interface IRepositoryRegistry
{
    /// <summary>Registers a repository or updates the existing record for its canonical identity.</summary>
    ValueTask<RegisteredRepository> RegisterOrUpdateAsync(
        DiscoveredRepository repository,
        CancellationToken cancellationToken = default);

    /// <summary>Returns all registered repositories ordered by their identity path.</summary>
    ValueTask<IReadOnlyList<RegisteredRepository>> GetAllAsync(
        CancellationToken cancellationToken = default);

    /// <summary>Marks an existing registration stale without deleting its history.</summary>
    ValueTask<bool> MarkStaleAsync(
        int repositoryId,
        CancellationToken cancellationToken = default);
}
