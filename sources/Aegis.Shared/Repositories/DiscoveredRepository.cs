namespace Aegis.Shared.Repositories;

/// <summary>Git-independent metadata for one local repository working tree or bare repository.</summary>
public sealed record DiscoveredRepository(
    string? WorkingTreePath,
    string GitDirectoryPath,
    string CommonGitDirectoryPath,
    bool IsBare,
    bool IsLinkedWorktree);
