namespace Aegis.Shared.Repositories;

/// <summary>Lifecycle state of a durably registered local repository.</summary>
public enum RepositoryRegistryStatus
{
    Active = 0,
    Stale = 1
}
