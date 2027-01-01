using System.Diagnostics;
using System.Text.Json;
using Aegis.Infrastructure.Repositories.Git;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Aegis.Infrastructure.Tests.Repositories.Git;

public sealed class GitCliLocalRepositoryDiscoveryHardeningTests
{
    [Fact]
    public async Task DiscoverAsync_reports_timeout_and_terminates_the_git_process()
    {
        using var directory = new TemporaryDirectory();
        var readyFile = Path.Combine(directory.Path, "ready.txt");
        var sut = CreateFixtureDiscovery("wait", readyFile, TimeSpan.FromMilliseconds(300));

        var discovery = sut.DiscoverAsync([directory.Path], CancellationToken.None).AsTask();
        using var fixtureProcess = await WaitForProcessStartAsync(readyFile);
        var result = await discovery;

        result.Repositories.Should().BeEmpty();
        result.Diagnostics.Should().Contain(diagnostic => diagnostic.Code == "repository.git-timeout");
        await WaitForProcessExitAsync(fixtureProcess);
    }

    [Fact]
    public async Task DiscoverAsync_propagates_mid_command_cancellation_and_terminates_the_git_process()
    {
        using var directory = new TemporaryDirectory();
        var readyFile = Path.Combine(directory.Path, "ready.txt");
        using var cancellation = new CancellationTokenSource();
        var sut = CreateFixtureDiscovery("wait", readyFile, TimeSpan.FromSeconds(15));

        var discovery = sut.DiscoverAsync([directory.Path], cancellation.Token).AsTask();
        using var fixtureProcess = await WaitForProcessStartAsync(readyFile);
        await cancellation.CancelAsync();

        Func<Task> act = async () => await discovery;

        await act.Should().ThrowAsync<OperationCanceledException>();
        await WaitForProcessExitAsync(fixtureProcess);
    }

    [Fact]
    public async Task DiscoverAsync_bounds_retained_output_and_reports_truncation()
    {
        using var directory = new TemporaryDirectory();
        var sut = CreateFixtureDiscovery("output", null, TimeSpan.FromSeconds(5), maximumOutputCharacters: 512);

        var result = await sut.DiscoverAsync([directory.Path], CancellationToken.None);

        result.Repositories.Should().BeEmpty();
        result.Diagnostics.Should().ContainSingle(diagnostic =>
            diagnostic.Code == "repository.metadata-invalid" &&
            diagnostic.Message.Contains("output was truncated", StringComparison.OrdinalIgnoreCase));
        result.Diagnostics.Single().Message.Length.Should().BeLessThan(2_000);
    }

    [Fact]
    public async Task DiscoverAsync_removes_hostile_inherited_git_environment_variables()
    {
        using var directory = new TemporaryDirectory();
        var resultFile = Path.Combine(directory.Path, "environment.json");
        var previousGitDir = Environment.GetEnvironmentVariable("GIT_DIR");
        var previousGitWorkTree = Environment.GetEnvironmentVariable("GIT_WORK_TREE");
        var previousGitIndexFile = Environment.GetEnvironmentVariable("GIT_INDEX_FILE");

        try
        {
            Environment.SetEnvironmentVariable("GIT_DIR", Path.Combine(directory.Path, "attacker.git"));
            Environment.SetEnvironmentVariable("GIT_WORK_TREE", Path.Combine(directory.Path, "attacker-worktree"));
            Environment.SetEnvironmentVariable("GIT_INDEX_FILE", Path.Combine(directory.Path, "attacker.index"));

            var sut = CreateFixtureDiscovery(
                "environment", null, TimeSpan.FromSeconds(5), resultFile: resultFile);

            await sut.DiscoverAsync([directory.Path], CancellationToken.None);

            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(resultFile));
            var inheritedVariables = document.RootElement;

            inheritedVariables.TryGetProperty("GIT_DIR", out _).Should().BeFalse();
            inheritedVariables.TryGetProperty("GIT_WORK_TREE", out _).Should().BeFalse();
            inheritedVariables.TryGetProperty("GIT_INDEX_FILE", out _).Should().BeFalse();

            inheritedVariables.GetProperty("GIT_OPTIONAL_LOCKS").GetString().Should().Be("0");
            inheritedVariables.GetProperty("GIT_TERMINAL_PROMPT").GetString().Should().Be("0");
            inheritedVariables.GetProperty("GIT_CONFIG_NOSYSTEM").GetString().Should().Be("1");
        }
        finally
        {
            Environment.SetEnvironmentVariable("GIT_DIR", previousGitDir);
            Environment.SetEnvironmentVariable("GIT_WORK_TREE", previousGitWorkTree);
            Environment.SetEnvironmentVariable("GIT_INDEX_FILE", previousGitIndexFile);
        }
    }

    private static GitCliLocalRepositoryDiscovery CreateFixtureDiscovery(
        string mode,
        string? readyFile,
        TimeSpan timeout,
        int maximumOutputCharacters = 64 * 1024,
        string? resultFile = null)
    {
        var executableName = OperatingSystem.IsWindows()
            ? "Aegis.GitProcessFixture.exe"
            : "Aegis.GitProcessFixture";
        var executablePath = Path.Combine(AppContext.BaseDirectory, executableName);

        Environment.SetEnvironmentVariable("AEGIS_GIT_FIXTURE_MODE", mode);
        Environment.SetEnvironmentVariable("AEGIS_GIT_FIXTURE_READY_FILE", readyFile);
        Environment.SetEnvironmentVariable("AEGIS_GIT_FIXTURE_RESULT_FILE", resultFile);
        return new GitCliLocalRepositoryDiscovery(
            Options.Create(new LocalRepositoryDiscoveryOptions
            {
                GitExecutablePath = executablePath,
                CommandTimeout = timeout,
                MaximumOutputCharacters = maximumOutputCharacters,
                MaximumDepth = 1
            }),
            NullLogger<GitCliLocalRepositoryDiscovery>.Instance);
    }

    private static async Task<Process> WaitForProcessStartAsync(string readyFile)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        while (true)
        {
            timeout.Token.ThrowIfCancellationRequested();

            try
            {
                if (File.Exists(readyFile) &&
                    int.TryParse(await File.ReadAllTextAsync(readyFile, timeout.Token), out var processId))
                {
                    return Process.GetProcessById(processId);
                }
            }
            catch (ArgumentException)
            {
                // The fixture published its PID immediately before the OS process became observable.
            }
            catch (IOException)
            {
                // The fixture may still be completing the small ready-file write.
            }

            await Task.Delay(TimeSpan.FromMilliseconds(10), timeout.Token);
        }
    }

    private static async Task WaitForProcessExitAsync(Process process)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await process.WaitForExitAsync(timeout.Token);
        process.HasExited.Should().BeTrue();
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), $"AegisGitHardening_{Guid.NewGuid():N}");

        public TemporaryDirectory() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            if (!Directory.Exists(Path))
                return;

            foreach (var entry in Directory.EnumerateFileSystemEntries(
                         Path, "*", SearchOption.AllDirectories))
                File.SetAttributes(entry, FileAttributes.Normal);

            Directory.Delete(Path, recursive: true);
        }
    }
}
