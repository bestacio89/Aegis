namespace Aegis.Shared.Repositories;

/// <summary>Git-independent snapshot of a repository stored in the local registry.</summary>
public sealed record RegisteredRepository(
    int Id,
    string IdentityPath,
    string? WorkingTreePath,
    string GitDirectoryPath,
    string CommonGitDirectoryPath,
    bool IsBare,
    bool IsLinkedWorktree,
    RepositoryRegistryStatus Status,
    DateTimeOffset FirstDiscoveredAt,
    DateTimeOffset LastDiscoveredAt);
