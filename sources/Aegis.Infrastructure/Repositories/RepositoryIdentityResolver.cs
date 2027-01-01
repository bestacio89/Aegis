using System.Security.Cryptography;
using System.Text;
using Aegis.Shared.Repositories;

namespace Aegis.Infrastructure.Repositories;

/// <summary>Creates stable, platform-aware identity values from discovered repository paths.</summary>
internal static class RepositoryIdentityResolver
{
    public static (
        string IdentityPath,
        string IdentityKey,
        string? WorkingTreePath,
        string GitDirectoryPath,
        string CommonGitDirectoryPath) Resolve(DiscoveredRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);

        var gitDirectoryPath = NormalizePath(repository.GitDirectoryPath);
        var commonGitDirectoryPath = NormalizePath(repository.CommonGitDirectoryPath);
        var workingTreePath = repository.WorkingTreePath is null
            ? null
            : NormalizePath(repository.WorkingTreePath);

        if (!repository.IsBare && workingTreePath is null)
        {
            throw new ArgumentException(
                "A non-bare repository must have a resolved working-tree path.",
                nameof(repository));
        }

        if (repository.IsBare && workingTreePath is not null)
        {
            throw new ArgumentException(
                "A bare repository cannot have a working-tree path.",
                nameof(repository));
        }

        var identityPath = repository.IsBare
            ? gitDirectoryPath
            : workingTreePath!;

        var identityMaterial = OperatingSystem.IsWindows()
            ? identityPath.ToUpperInvariant()
            : identityPath;

        var identityKey = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(identityMaterial)));

        return (
            identityPath,
            identityKey,
            workingTreePath,
            gitDirectoryPath,
            commonGitDirectoryPath);
    }

    private static string NormalizePath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var fullPath = Path.GetFullPath(path);
        return Path.TrimEndingDirectorySeparator(fullPath);
    }
}
