using System.Diagnostics;
using Aegis.Infrastructure.Repositories.Git;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Aegis.Infrastructure.Tests.Repositories.Git;

public sealed class GitCliLocalRepositoryDiscoveryTests
{
    [Fact]
    public async Task DiscoverAsync_returns_normal_repository_metadata()
    {
        using var repository = await GitTestRepository.CreateAsync();
        var sut = CreateDiscovery();

        var result = await sut.DiscoverAsync([repository.Path], CancellationToken.None);

        var discovered = result.Repositories.Should().ContainSingle().Subject;
        Path.GetFullPath(discovered.WorkingTreePath!).Should().Be(Path.GetFullPath(repository.Path));
        Directory.Exists(discovered.GitDirectoryPath).Should().BeTrue();
        Path.GetFullPath(discovered.CommonGitDirectoryPath)
            .Should().Be(Path.GetFullPath(discovered.GitDirectoryPath));
        discovered.IsBare.Should().BeFalse();
        discovered.IsLinkedWorktree.Should().BeFalse();
        result.Diagnostics.Should().BeEmpty();
    }

    [Fact]
    public async Task DiscoverAsync_finds_nested_repositories_without_collapsing_them_into_the_parent()
    {
        using var parent = await GitTestRepository.CreateAsync();
        using var nested = await GitTestRepository.CreateAsync(Path.Combine(parent.Path, "modules", "nested"));
        var sut = CreateDiscovery();

        var result = await sut.DiscoverAsync([parent.Path], CancellationToken.None);

        result.Repositories.Should().HaveCount(2);
        result.Repositories.Select(repository => Path.GetFullPath(repository.WorkingTreePath!))
            .Should().Contain(Path.GetFullPath(parent.Path))
            .And.Contain(Path.GetFullPath(nested.Path));
    }

    [Fact]
    public async Task DiscoverAsync_includes_linked_worktrees_and_preserves_common_repository_identity()
    {
        using var repository = await GitTestRepository.CreateAsync();
        var linkedPath = Path.Combine(
            Path.GetDirectoryName(repository.Path)!,
            $"linked-worktree-{Guid.NewGuid():N}");
        await GitTestRepository.RunGitAsync(repository.Path, "worktree", "add", linkedPath, "-b", "linked");
        var sut = CreateDiscovery();

        try
        {
            var result = await sut.DiscoverAsync([repository.Path], CancellationToken.None);

            result.Repositories.Should().HaveCount(2);
            var main = result.Repositories.Single(item =>
                Path.GetFullPath(item.WorkingTreePath!) == Path.GetFullPath(repository.Path));
            var linked = result.Repositories.Single(item =>
                Path.GetFullPath(item.WorkingTreePath!) == Path.GetFullPath(linkedPath));
            main.IsLinkedWorktree.Should().BeFalse();
            linked.IsLinkedWorktree.Should().BeTrue();
            Path.GetFullPath(main.CommonGitDirectoryPath)
                .Should().Be(Path.GetFullPath(linked.CommonGitDirectoryPath));
        }
        finally
        {
            await GitTestRepository.RunGitAsync(repository.Path, "worktree", "remove", "--force", linkedPath);
        }
    }

    [Fact]
    public async Task DiscoverAsync_recognizes_bare_repositories_without_fabricating_a_working_tree()
    {
        using var parent = new TemporaryDirectory();
        var barePath = Path.Combine(parent.Path, "bare.git");
        await GitTestRepository.RunGitAsync(parent.Path, "init", "--bare", barePath);
        var sut = CreateDiscovery();

        var result = await sut.DiscoverAsync([barePath], CancellationToken.None);

        var discovered = result.Repositories.Should().ContainSingle().Subject;
        discovered.IsBare.Should().BeTrue();
        discovered.WorkingTreePath.Should().BeNull();
        Path.GetFullPath(discovered.GitDirectoryPath).Should().Be(Path.GetFullPath(barePath));
        Path.GetFullPath(discovered.CommonGitDirectoryPath).Should().Be(Path.GetFullPath(barePath));
    }


    [Fact]
    public async Task DiscoverAsync_deduplicates_overlapping_roots_without_reporting_a_false_not_found()
    {
        using var repository = await GitTestRepository.CreateAsync();
        var nestedRoot = Directory.CreateDirectory(Path.Combine(repository.Path, "src")).FullName;
        var sut = CreateDiscovery();

        var result = await sut.DiscoverAsync([repository.Path, nestedRoot], CancellationToken.None);

        result.Repositories.Should().ContainSingle();
        result.Diagnostics.Should().BeEmpty();
    }

    [Fact]
    public async Task DiscoverAsync_does_not_infer_a_repository_for_a_non_git_directory()
    {
        using var directory = new TemporaryDirectory();
        var sut = CreateDiscovery();

        var result = await sut.DiscoverAsync([directory.Path], CancellationToken.None);

        result.Repositories.Should().BeEmpty();
        result.Diagnostics.Should().ContainSingle(diagnostic =>
            diagnostic.Code == "repository.not-found");
    }

    [Fact]
    public async Task DiscoverAsync_reports_a_missing_git_executable_as_a_diagnostic()
    {
        using var directory = new TemporaryDirectory();
        var sut = CreateDiscovery("aegis-git-executable-that-does-not-exist");

        var result = await sut.DiscoverAsync([directory.Path], CancellationToken.None);

        result.Repositories.Should().BeEmpty();
        result.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == "repository.git-unavailable");
        result.Diagnostics.Should().NotContain(diagnostic =>
            diagnostic.Code == "repository.not-found");
    }

    [Fact]
    public async Task DiscoverAsync_reports_malformed_git_metadata_instead_of_guessing_a_repository()
    {
        using var directory = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(directory.Path, ".git"), "not a valid gitdir marker");
        var sut = CreateDiscovery();

        var result = await sut.DiscoverAsync([directory.Path], CancellationToken.None);

        result.Repositories.Should().BeEmpty();
        result.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == "repository.metadata-invalid");
        result.Diagnostics.Should().NotContain(diagnostic =>
            diagnostic.Code == "repository.not-found");
    }

    [Fact]
    public async Task DiscoverAsync_observes_cancellation_before_starting_discovery()
    {
        using var directory = new TemporaryDirectory();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var sut = CreateDiscovery();

        Func<Task> act = async () => await sut.DiscoverAsync([directory.Path], cancellation.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    private static GitCliLocalRepositoryDiscovery CreateDiscovery(string gitExecutablePath = "git") =>
        new(
            Options.Create(new LocalRepositoryDiscoveryOptions
            {
                GitExecutablePath = gitExecutablePath,
                CommandTimeout = TimeSpan.FromSeconds(10),
                MaximumOutputCharacters = 64 * 1024,
                MaximumDepth = 32
            }),
            NullLogger<GitCliLocalRepositoryDiscovery>.Instance);

    private sealed class GitTestRepository : IDisposable
    {
        public string Path { get; }

        private GitTestRepository(string path)
        {
            Path = path;
            Directory.CreateDirectory(path);
        }

        public static async Task<GitTestRepository> CreateAsync(string? path = null)
        {
            var repository = new GitTestRepository(path ?? System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                $"AegisGitDiscovery_{Guid.NewGuid():N}"));

            await RunGitAsync(repository.Path, "init");
            await RunGitAsync(repository.Path, "config", "user.name", "Aegis Tests");
            await RunGitAsync(repository.Path, "config", "user.email", "aegis-tests@example.invalid");
            await File.WriteAllTextAsync(System.IO.Path.Combine(repository.Path, "README.md"), "fixture");
            await RunGitAsync(repository.Path, "add", "README.md");
            await RunGitAsync(repository.Path, "commit", "-m", "Initial fixture");
            return repository;
        }

        public static async Task RunGitAsync(string workingDirectory, params string[] arguments)
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "git",
                WorkingDirectory = workingDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            foreach (var argument in arguments)
                startInfo.ArgumentList.Add(argument);

            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("Unable to start Git for the test fixture.");

            var standardOutputTask = process.StandardOutput.ReadToEndAsync();
            var standardErrorTask = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            var standardOutput = await standardOutputTask;
            var standardError = await standardErrorTask;

            if (process.ExitCode != 0)
                throw new InvalidOperationException(
                    $"Git fixture command failed ({string.Join(' ', arguments)}): {standardError}{standardOutput}");
        }

        public void Dispose()
        {
            DeleteDirectory(Path);
        }
    }

    private static void DeleteDirectory(string path)
    {
        if (!Directory.Exists(path))
            return;

        foreach (var entry in Directory.EnumerateFileSystemEntries(
                     path, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(entry, FileAttributes.Normal);
        }

        File.SetAttributes(path, FileAttributes.Normal);
        Directory.Delete(path, recursive: true);
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            $"AegisGitDiscovery_{Guid.NewGuid():N}");

        public TemporaryDirectory() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            DeleteDirectory(Path);
        }
    }
}
