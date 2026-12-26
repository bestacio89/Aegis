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
        using var repository = GitTestRepository.Create();
        var sut = CreateDiscovery();

        var result = await sut.DiscoverAsync([repository.Path], CancellationToken.None);

        var discovered = result.Repositories.Should().ContainSingle().Subject;
        Path.GetFullPath(discovered.WorkingTreePath).Should().Be(Path.GetFullPath(repository.Path));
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
        using var parent = GitTestRepository.Create();
        using var nested = GitTestRepository.Create(Path.Combine(parent.Path, "modules", "nested"));
        var sut = CreateDiscovery();

        var result = await sut.DiscoverAsync([parent.Path], CancellationToken.None);

        result.Repositories.Should().HaveCount(2);
        result.Repositories.Select(repository => Path.GetFullPath(repository.WorkingTreePath))
            .Should().Contain(Path.GetFullPath(parent.Path))
            .And.Contain(Path.GetFullPath(nested.Path));
    }

    [Fact]
    public async Task DiscoverAsync_includes_linked_worktrees_and_preserves_common_repository_identity()
    {
        using var repository = GitTestRepository.Create();
        var linkedPath = Path.Combine(Path.GetDirectoryName(repository.Path)!, "linked-worktree");
        GitTestRepository.RunGit(repository.Path, "worktree", "add", linkedPath, "-b", "linked");
        var sut = CreateDiscovery();

        var result = await sut.DiscoverAsync([repository.Path], CancellationToken.None);

        result.Repositories.Should().HaveCount(2);
        var main = result.Repositories.Single(item => Path.GetFullPath(item.WorkingTreePath) == Path.GetFullPath(repository.Path));
        var linked = result.Repositories.Single(item => Path.GetFullPath(item.WorkingTreePath) == Path.GetFullPath(linkedPath));
        main.IsLinkedWorktree.Should().BeFalse();
        linked.IsLinkedWorktree.Should().BeTrue();
        Path.GetFullPath(main.CommonGitDirectoryPath)
            .Should().Be(Path.GetFullPath(linked.CommonGitDirectoryPath));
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
    public async Task DiscoverAsync_observes_cancellation_before_starting_discovery()
    {
        using var directory = new TemporaryDirectory();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var sut = CreateDiscovery();

        var act = () => sut.DiscoverAsync([directory.Path], cancellation.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    private static GitCliLocalRepositoryDiscovery CreateDiscovery() =>
        new(
            Options.Create(new LocalRepositoryDiscoveryOptions
            {
                GitExecutablePath = "git",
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
            RunGit(path, "init");
            RunGit(path, "config", "user.name", "Aegis Tests");
            RunGit(path, "config", "user.email", "aegis-tests@example.invalid");
            File.WriteAllText(System.IO.Path.Combine(path, "README.md"), "fixture");
            RunGit(path, "add", "README.md");
            RunGit(path, "commit", "-m", "Initial fixture");
        }

        public static GitTestRepository Create(string? path = null) =>
            new(path ?? System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                $"AegisGitDiscovery_{Guid.NewGuid():N}"));

        public static void RunGit(string workingDirectory, params string[] arguments)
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

            var standardOutput = process.StandardOutput.ReadToEnd();
            var standardError = process.StandardError.ReadToEnd();
            process.WaitForExit();

            if (process.ExitCode != 0)
                throw new InvalidOperationException(
                    $"Git fixture command failed ({string.Join(' ', arguments)}): {standardError}{standardOutput}");
        }

        public void Dispose()
        {
            if (Directory.Exists(Path))
                Directory.Delete(Path, recursive: true);
        }
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            $"AegisGitDiscovery_{Guid.NewGuid():N}");

        public TemporaryDirectory() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            if (Directory.Exists(Path))
                Directory.Delete(Path, recursive: true);
        }
    }
}
