using Aegis.Shared.Repositories;
using Franz.Common.Business.Domain;

namespace Aegis.Infrastructure.Data;

/// <summary>Persistence record for one locally discovered working tree or bare repository.</summary>
public sealed class RepositoryEntity : Entity<int>
{
    public string IdentityKey { get; set; } = string.Empty;

    public string IdentityPath { get; set; } = string.Empty;

    public string? WorkingTreePath { get; set; }

    public string GitDirectoryPath { get; set; } = string.Empty;

    public string CommonGitDirectoryPath { get; set; } = string.Empty;

    public bool IsBare { get; set; }

    public bool IsLinkedWorktree { get; set; }

    public RepositoryRegistryStatus Status { get; set; } = RepositoryRegistryStatus.Active;

    public DateTimeOffset FirstDiscoveredAt { get; set; }

    public DateTimeOffset LastDiscoveredAt { get; set; }
}
