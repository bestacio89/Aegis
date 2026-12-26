using System.Diagnostics;
using System.Text;
using Aegis.Shared.Repositories;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Aegis.Infrastructure.Repositories.Git;

/// <summary>Discovers local repositories by invoking bounded, read-only Git CLI commands.</summary>
public sealed class GitCliLocalRepositoryDiscovery : ILocalRepositoryDiscovery
{
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly LocalRepositoryDiscoveryOptions _options;
    private readonly ILogger<GitCliLocalRepositoryDiscovery> _logger;

    public GitCliLocalRepositoryDiscovery(
        IOptions<LocalRepositoryDiscoveryOptions> options,
        ILogger<GitCliLocalRepositoryDiscovery> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        _options = options.Value;
        _logger = logger;

        if (string.IsNullOrWhiteSpace(_options.GitExecutablePath))
            throw new ArgumentException("A Git executable path is required.", nameof(options));
        if (_options.CommandTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(options), "Git command timeout must be positive.");
        if (_options.MaximumOutputCharacters <= 0)
            throw new ArgumentOutOfRangeException(nameof(options), "Maximum output size must be positive.");
        if (_options.MaximumDepth < 0)
            throw new ArgumentOutOfRangeException(nameof(options), "Maximum discovery depth cannot be negative.");
    }

    public async ValueTask<RepositoryDiscoveryResult> DiscoverAsync(
        IEnumerable<string> roots,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(roots);
        cancellationToken.ThrowIfCancellationRequested();

        var repositories = new Dictionary<string, DiscoveredRepository>(PathComparer);
        var diagnostics = new List<RepositoryDiscoveryDiagnostic>();
        var normalizedRoots = new HashSet<string>(PathComparer);

        foreach (var root in roots)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(root))
            {
                diagnostics.Add(new RepositoryDiscoveryDiagnostic(
                    "repository.root-invalid",
                    "A configured discovery root was empty or whitespace.",
                    root ?? string.Empty));
                continue;
            }

            string normalizedRoot;
            try
            {
                normalizedRoot = Path.GetFullPath(root);
            }
            catch (Exception exception) when (exception is ArgumentException or IOException or
                                               NotSupportedException or PathTooLongException)
            {
                diagnostics.Add(new RepositoryDiscoveryDiagnostic(
                    "repository.root-invalid",
                    $"The configured root could not be normalized: {exception.Message}",
                    root));
                continue;
            }

            if (!normalizedRoots.Add(normalizedRoot))
                continue;

            if (!Directory.Exists(normalizedRoot))
            {
                diagnostics.Add(new RepositoryDiscoveryDiagnostic(
                    "repository.root-unavailable",
                    "The configured discovery root does not exist or is not accessible.",
                    normalizedRoot));
                continue;
            }

            var diagnosticCountBeforeRoot = diagnostics.Count;
            var repositoryFound = await ResolveAndAddAsync(
                normalizedRoot, includeLinkedWorktrees: true,
                repositories, diagnostics, cancellationToken).ConfigureAwait(false);

            repositoryFound |= await TraverseForNestedRepositoriesAsync(
                normalizedRoot, repositories, diagnostics, cancellationToken).ConfigureAwait(false);

            // Do not claim that no repository exists when Git or filesystem errors
            // prevented a complete inspection of this root.
            if (!repositoryFound && diagnostics.Count == diagnosticCountBeforeRoot)
            {
                diagnostics.Add(new RepositoryDiscoveryDiagnostic(
                    "repository.not-found",
                    "No Git repository was found beneath the configured root.",
                    normalizedRoot));
            }
        }

        if (diagnostics.Count > 0)
        {
            _logger.LogWarning(
                "Local Git discovery completed with {DiagnosticCount} diagnostic(s).",
                diagnostics.Count);
        }

        var orderedRepositories = repositories.Values
            .OrderBy(repository => repository.WorkingTreePath ?? repository.GitDirectoryPath, PathComparer)
            .ToArray();

        return new RepositoryDiscoveryResult(orderedRepositories, diagnostics.ToArray());
    }

    private async ValueTask<bool> TraverseForNestedRepositoriesAsync(
        string root,
        Dictionary<string, DiscoveredRepository> repositories,
        List<RepositoryDiscoveryDiagnostic> diagnostics,
        CancellationToken cancellationToken)
    {
        var repositoryFound = false;
        var pending = new Stack<(string Path, int Depth)>();
        var visited = new HashSet<string>(PathComparer);
        pending.Push((root, 0));

        while (pending.TryPop(out var current))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!visited.Add(current.Path))
                continue;

            if (current.Depth > 0 && IsReparsePoint(current.Path))
                continue;

            var isBareRepository = LooksLikeBareRepository(current.Path);
            if (HasGitMetadataMarker(current.Path) &&
                !repositories.ContainsKey(Path.GetFullPath(current.Path)))
            {
                repositoryFound |= await ResolveAndAddAsync(
                    current.Path, includeLinkedWorktrees: true,
                    repositories, diagnostics, cancellationToken).ConfigureAwait(false);

                // A bare repository's objects and refs are metadata, not child source roots.
                if (isBareRepository)
                    continue;
            }

            if (current.Depth >= _options.MaximumDepth)
            {
                diagnostics.Add(new RepositoryDiscoveryDiagnostic(
                    "repository.depth-limit",
                    $"Directory traversal stopped at the configured depth limit ({_options.MaximumDepth}).",
                    current.Path));
                continue;
            }

            IEnumerable<string> children;
            try
            {
                children = Directory.EnumerateDirectories(current.Path).ToArray();
            }
            catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
            {
                diagnostics.Add(new RepositoryDiscoveryDiagnostic(
                    "repository.directory-unavailable",
                    $"A directory could not be inspected: {exception.Message}",
                    current.Path));
                continue;
            }

            foreach (var child in children)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (string.Equals(Path.GetFileName(child), ".git", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!IsReparsePoint(child))
                    pending.Push((child, current.Depth + 1));
            }
        }

        return repositoryFound;
    }

    private async ValueTask<bool> ResolveAndAddAsync(
        string candidatePath,
        bool includeLinkedWorktrees,
        Dictionary<string, DiscoveredRepository> repositories,
        List<RepositoryDiscoveryDiagnostic> diagnostics,
        CancellationToken cancellationToken)
    {
        var resolution = await ResolveRepositoryAsync(candidatePath, cancellationToken).ConfigureAwait(false);
        if (resolution.Repository is null)
        {
            if (resolution.Diagnostic is not null)
                diagnostics.Add(resolution.Diagnostic);
            return false;
        }

        AddRepository(resolution.Repository, repositories);

        if (!includeLinkedWorktrees || resolution.Repository.IsBare)
            return true;

        var worktreeResult = await RunGitAsync(
            resolution.Repository.WorkingTreePath!,
            ["worktree", "list", "--porcelain", "-z"],
            cancellationToken).ConfigureAwait(false);

        if (!worktreeResult.Succeeded)
        {
            diagnostics.Add(CreateCommandDiagnostic(
                "repository.worktree-list-failed",
                "Git could not enumerate linked worktrees.",
                candidatePath,
                worktreeResult));
            return true;
        }

        foreach (var record in worktreeResult.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!record.StartsWith("worktree ", StringComparison.Ordinal))
                continue;

            var worktreePath = record["worktree ".Length..];
            if (!Directory.Exists(worktreePath))
                continue;

            var worktreeResolution = await ResolveRepositoryAsync(worktreePath, cancellationToken)
                .ConfigureAwait(false);

            if (worktreeResolution.Repository is not null)
                AddRepository(worktreeResolution.Repository, repositories);
            else if (worktreeResolution.Diagnostic is not null)
                diagnostics.Add(worktreeResolution.Diagnostic);
        }

        return true;
    }

    private async ValueTask<RepositoryResolution> ResolveRepositoryAsync(
        string candidatePath,
        CancellationToken cancellationToken)
    {
        var bareResult = await RunGitAsync(
            candidatePath, ["rev-parse", "--is-bare-repository"], cancellationToken).ConfigureAwait(false);

        if (!bareResult.Succeeded)
        {
            if (bareResult.TimedOut || bareResult.StartFailure is not null)
            {
                return new RepositoryResolution(null, CreateCommandDiagnostic(
                    bareResult.TimedOut ? "repository.git-timeout" : "repository.git-unavailable",
                    "Git repository metadata could not be resolved.",
                    candidatePath,
                    bareResult));
            }

            if (bareResult.OutputTruncated || HasGitMetadataMarker(candidatePath))
            {
                return new RepositoryResolution(null, CreateCommandDiagnostic(
                    "repository.metadata-invalid",
                    "A Git metadata marker exists, but Git could not resolve it as a valid repository.",
                    candidatePath,
                    bareResult));
            }

            return new RepositoryResolution(null, null);
        }

        var isBare = string.Equals(bareResult.StandardOutput.Trim(), "true", StringComparison.OrdinalIgnoreCase);

        var gitDirectoryResult = await RunGitAsync(
            candidatePath, ["rev-parse", "--absolute-git-dir"], cancellationToken).ConfigureAwait(false);
        var commonDirectoryResult = await RunGitAsync(
            candidatePath, ["rev-parse", "--git-common-dir"], cancellationToken).ConfigureAwait(false);

        if (!gitDirectoryResult.Succeeded || !commonDirectoryResult.Succeeded)
        {
            var failed = !gitDirectoryResult.Succeeded ? gitDirectoryResult : commonDirectoryResult;
            return new RepositoryResolution(null, CreateCommandDiagnostic(
                "repository.metadata-invalid",
                "Git identified a repository but could not resolve its directory metadata.",
                candidatePath,
                failed));
        }

        var gitDirectory = NormalizeGitPath(candidatePath, gitDirectoryResult.StandardOutput);
        var commonDirectory = NormalizeGitPath(candidatePath, commonDirectoryResult.StandardOutput);
        string? workingTreePath = null;

        if (!isBare)
        {
            var topLevelResult = await RunGitAsync(
                candidatePath, ["rev-parse", "--show-toplevel"], cancellationToken).ConfigureAwait(false);

            if (!topLevelResult.Succeeded)
            {
                return new RepositoryResolution(null, CreateCommandDiagnostic(
                    "repository.working-tree-unresolved",
                    "Git identified a non-bare repository but could not resolve its working-tree root.",
                    candidatePath,
                    topLevelResult));
            }

            workingTreePath = Path.GetFullPath(topLevelResult.StandardOutput.Trim());
        }

        return new RepositoryResolution(
            new DiscoveredRepository(
                workingTreePath,
                gitDirectory,
                commonDirectory,
                isBare,
                !isBare && !PathComparer.Equals(gitDirectory, commonDirectory)),
            null);
    }

    private async ValueTask<GitCommandResult> RunGitAsync(
        string workingDirectory,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var startInfo = new ProcessStartInfo
        {
            FileName = _options.GitExecutablePath,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        startInfo.ArgumentList.Add("-C");
        startInfo.ArgumentList.Add(workingDirectory);
        startInfo.ArgumentList.Add("--no-optional-locks");

        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        foreach (var variable in startInfo.Environment.Keys
                     .Where(name => name.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase))
                     .ToArray())
        {
            startInfo.Environment.Remove(variable);
        }

        startInfo.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        startInfo.Environment["GIT_TERMINAL_PROMPT"] = "0";
        startInfo.Environment["GIT_CONFIG_NOSYSTEM"] = "1";

        Process process;
        try
        {
            process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("The Git process could not be started.");
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or
                                           InvalidOperationException)
        {
            return new GitCommandResult(-1, string.Empty, string.Empty, false, false, exception.Message);
        }

        using (process)
        using (var timeoutSource = new CancellationTokenSource(_options.CommandTimeout))
        using (var linkedSource = CancellationTokenSource.CreateLinkedTokenSource(
                   cancellationToken, timeoutSource.Token))
        {
            var standardOutputTask = ReadBoundedAsync(
                process.StandardOutput, _options.MaximumOutputCharacters);
            var standardErrorTask = ReadBoundedAsync(
                process.StandardError, _options.MaximumOutputCharacters);

            try
            {
                await process.WaitForExitAsync(linkedSource.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                TryKill(process);
                await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                await Task.WhenAll(standardOutputTask, standardErrorTask).ConfigureAwait(false);

                if (cancellationToken.IsCancellationRequested)
                    throw new OperationCanceledException(cancellationToken);

                var timedOutOutput = await standardOutputTask.ConfigureAwait(false);
                var timedOutError = await standardErrorTask.ConfigureAwait(false);

                return new GitCommandResult(
                    -1,
                    timedOutOutput.Content,
                    timedOutError.Content,
                    timedOutOutput.Truncated || timedOutError.Truncated,
                    true,
                    null);
            }

            var output = await standardOutputTask.ConfigureAwait(false);
            var error = await standardErrorTask.ConfigureAwait(false);

            return new GitCommandResult(
                process.ExitCode,
                output.Content,
                error.Content,
                output.Truncated || error.Truncated,
                false,
                null);
        }
    }

    private static async Task<BoundedOutput> ReadBoundedAsync(StreamReader reader, int maximumCharacters)
    {
        var builder = new StringBuilder(Math.Min(maximumCharacters, 4096));
        var buffer = new char[4096];
        var truncated = false;

        while (true)
        {
            var count = await reader.ReadAsync(buffer.AsMemory()).ConfigureAwait(false);
            if (count == 0)
                break;

            var remaining = maximumCharacters - builder.Length;
            if (remaining > 0)
                builder.Append(buffer, 0, Math.Min(remaining, count));

            if (count > remaining)
                truncated = true;
        }

        return new BoundedOutput(builder.ToString(), truncated);
    }

    private static RepositoryDiscoveryDiagnostic CreateCommandDiagnostic(
        string code,
        string description,
        string path,
        GitCommandResult result)
    {
        var detail = result.TimedOut
            ? " The Git command exceeded its configured time limit."
            : result.StartFailure is not null
                ? $" Git could not be started: {result.StartFailure}"
                : $" Git exited with code {result.ExitCode}: {result.StandardError.Trim()}";

        if (result.OutputTruncated)
            detail += " Process output was truncated.";

        return new RepositoryDiscoveryDiagnostic(code, description + detail, path);
    }

    private static void AddRepository(
        DiscoveredRepository repository,
        Dictionary<string, DiscoveredRepository> repositories)
    {
        var identityPath = repository.WorkingTreePath ?? repository.GitDirectoryPath;
        var key = Path.GetFullPath(identityPath);
        repositories.TryAdd(key, repository);
    }

    private static string NormalizeGitPath(string workingDirectory, string value)
    {
        var path = value.Trim();
        return Path.GetFullPath(path, workingDirectory);
    }

    private static bool HasGitMetadataMarker(string directory)
    {
        var marker = Path.Combine(directory, ".git");
        return File.Exists(marker) || Directory.Exists(marker) || LooksLikeBareRepository(directory);
    }

    private static bool LooksLikeBareRepository(string directory) =>
        File.Exists(Path.Combine(directory, "HEAD")) &&
        File.Exists(Path.Combine(directory, "config")) &&
        Directory.Exists(Path.Combine(directory, "objects")) &&
        Directory.Exists(Path.Combine(directory, "refs"));

    private static bool IsReparsePoint(string path)
    {
        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
    }

    private sealed record RepositoryResolution(
        DiscoveredRepository? Repository,
        RepositoryDiscoveryDiagnostic? Diagnostic);

    private sealed record GitCommandResult(
        int ExitCode,
        string StandardOutput,
        string StandardError,
        bool OutputTruncated,
        bool TimedOut,
        string? StartFailure)
    {
        public bool Succeeded => ExitCode == 0 && !TimedOut && StartFailure is null && !OutputTruncated;
    }

    private sealed record BoundedOutput(string Content, bool Truncated);
}
