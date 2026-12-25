using Aegis.Architecture.Analysis.Semantics;
using FluentAssertions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class TypeScriptWorkerOptionsTests
{
    [Fact]
    public void ResolveWorkerPath_never_selects_a_worker_from_the_analysed_project()
    {
        var projectPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(projectPath);
        var projectWorker = Path.Combine(projectPath, "typescript-semantic-worker.mjs");
        File.WriteAllText(projectWorker, "throw new Error('untrusted project code');");

        try
        {
            var options = new TypeScriptWorkerOptions { WorkerPath = null };

            var resolved = options.ResolveWorkerPath(projectPath);

            resolved.Should().NotBe(projectWorker);
            if (resolved is not null)
            {
                var relative = Path.GetRelativePath(AppContext.BaseDirectory, resolved);
                relative.Should().NotBe("..");
                relative.Should().NotStartWith($"..{Path.DirectorySeparatorChar}");
                relative.Should().NotStartWith($"..{Path.AltDirectorySeparatorChar}");
            }
        }
        finally
        {
            Directory.Delete(projectPath, recursive: true);
        }
    }

    [Fact]
    public void Explicit_host_worker_path_is_authoritative_when_missing()
    {
        var options = new TypeScriptWorkerOptions
        {
            WorkerPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "worker.mjs")
        };

        options.ResolveWorkerPath(Path.GetTempPath()).Should().BeNull();
    }
}
