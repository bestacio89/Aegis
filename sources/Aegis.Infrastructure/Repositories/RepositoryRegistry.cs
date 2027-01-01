using System.Data.Common;
using Aegis.Infrastructure.Data;
using Aegis.Shared.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Aegis.Infrastructure.Repositories;

/// <summary>EF Core implementation of the durable local repository registry.</summary>
public sealed class RepositoryRegistry : IRepositoryRegistry
{
    private readonly AegisDbContext _db;

    public RepositoryRegistry(AegisDbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);
        _db = db;
    }

    public async ValueTask<RegisteredRepository> RegisterOrUpdateAsync(
        DiscoveredRepository repository,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);
        cancellationToken.ThrowIfCancellationRequested();

        var identity = RepositoryIdentityResolver.Resolve(repository);
        var entity = await _db.Repositories
            .SingleOrDefaultAsync(
                candidate => candidate.IdentityKey == identity.IdentityKey,
                cancellationToken);

        var now = DateTimeOffset.UtcNow;

        if (entity is null)
        {
            entity = new RepositoryEntity
            {
                IdentityKey = identity.IdentityKey,
                IdentityPath = identity.IdentityPath,
                FirstDiscoveredAt = now
            };

            ApplyDiscovery(entity, identity, repository, now);
            _db.Repositories.Add(entity);

            try
            {
                await _db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (IsUniqueConstraintViolation(exception))
            {
                _db.Entry(entity).State = EntityState.Detached;

                entity = await _db.Repositories
                    .SingleOrDefaultAsync(
                        candidate => candidate.IdentityKey == identity.IdentityKey,
                        cancellationToken);

                if (entity is null)
                    throw;

                ApplyDiscovery(entity, identity, repository, now);
                await _db.SaveChangesAsync(cancellationToken);
            }
        }
        else
        {
            ApplyDiscovery(entity, identity, repository, now);
            await _db.SaveChangesAsync(cancellationToken);
        }

        return ToSnapshot(entity);
    }

    public async ValueTask<IReadOnlyList<RegisteredRepository>> GetAllAsync(
        CancellationToken cancellationToken = default)
    {
        var entities = await _db.Repositories
            .AsNoTracking()
            .OrderBy(repository => repository.IdentityPath)
            .ToListAsync(cancellationToken);

        return entities.Select(ToSnapshot).ToArray();
    }

    public async ValueTask<bool> MarkStaleAsync(
        int repositoryId,
        CancellationToken cancellationToken = default)
    {
        var entity = await _db.Repositories
            .SingleOrDefaultAsync(repository => repository.Id == repositoryId, cancellationToken);

        if (entity is null)
            return false;

        if (entity.Status != RepositoryRegistryStatus.Stale)
        {
            entity.Status = RepositoryRegistryStatus.Stale;
            await _db.SaveChangesAsync(cancellationToken);
        }

        return true;
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is DbException { SqlState: "23505" })
                return true;
        }

        return false;
    }

    private static void ApplyDiscovery(
        RepositoryEntity entity,
        (
            string IdentityPath,
            string IdentityKey,
            string? WorkingTreePath,
            string GitDirectoryPath,
            string CommonGitDirectoryPath) identity,
        DiscoveredRepository repository,
        DateTimeOffset discoveredAt)
    {
        entity.IdentityPath = identity.IdentityPath;
        entity.WorkingTreePath = identity.WorkingTreePath;
        entity.GitDirectoryPath = identity.GitDirectoryPath;
        entity.CommonGitDirectoryPath = identity.CommonGitDirectoryPath;
        entity.IsBare = repository.IsBare;
        entity.IsLinkedWorktree = repository.IsLinkedWorktree;
        entity.Status = RepositoryRegistryStatus.Active;
        entity.LastDiscoveredAt = discoveredAt;
    }

    private static RegisteredRepository ToSnapshot(RepositoryEntity entity) =>
        new(
            entity.Id,
            entity.IdentityPath,
            entity.WorkingTreePath,
            entity.GitDirectoryPath,
            entity.CommonGitDirectoryPath,
            entity.IsBare,
            entity.IsLinkedWorktree,
            entity.Status,
            entity.FirstDiscoveredAt,
            entity.LastDiscoveredAt);
}
