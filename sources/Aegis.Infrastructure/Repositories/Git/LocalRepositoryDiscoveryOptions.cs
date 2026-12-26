namespace Aegis.Infrastructure.Repositories.Git;

/// <summary>Resource limits and executable selection for local Git discovery.</summary>
public sealed class LocalRepositoryDiscoveryOptions
{
    /// <summary>Git executable resolved through the operating system when not fully qualified.</summary>
    public string GitExecutablePath { get; set; } = "git";

    /// <summary>Maximum duration of one read-only Git command.</summary>
    public TimeSpan CommandTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Maximum number of characters retained from each process output stream.</summary>
    public int MaximumOutputCharacters { get; set; } = 64 * 1024;

    /// <summary>Maximum directory depth traversed beneath each configured root.</summary>
    public int MaximumDepth { get; set; } = 64;
}
