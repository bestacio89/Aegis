using Aegis.Architecture.Analysis.Semantics;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class PythonWorkerClientTests
{
    [Fact]
    public void Is_not_configured_without_trusted_absolute_interpreter_and_worker_paths()
    {
        var monitor = new StaticOptionsMonitor<PythonWorkerOptions>(new PythonWorkerOptions());
        var client = new PythonWorkerClient(monitor, NullLogger<PythonWorkerClient>.Instance);

        client.IsConfigured.Should().BeFalse();
    }

    [Fact]
    public async Task Rejects_use_after_dispose()
    {
        var client = new PythonWorkerClient(
            new StaticOptionsMonitor<PythonWorkerOptions>(new PythonWorkerOptions()),
            NullLogger<PythonWorkerClient>.Instance);

        await client.DisposeAsync();
        var act = () => client.AnalyzeAsync([], Path.GetTempPath()).AsTask();

        await act.Should().ThrowAsync<ObjectDisposedException>();
    }

    [Fact]
    public async Task Executes_the_packaged_worker_and_maps_protocol_v4_structured_syntax_facts_when_enabled()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("AEGIS_PYTHON_WORKER_INTEGRATION"), "1", StringComparison.Ordinal))
            return;

        using var workspace = new TemporaryWorkspace();
        var module = workspace.CreateDirectory("module");
        var source = workspace.WriteFile("module/service.py", "@router.get('/items')\nclass Service(BaseView):\n    def load(self, command: Command) -> Result:\n        self.repository = repository\n        return dispatcher.send(command, correlation_id='abc')\nif ENABLE_ROUTES:\n    @router.get('/conditional')\n    def conditional():\n        return None\n");
        var interpreter = ResolvePythonInterpreter();
        interpreter.Should().NotBeNull("the Python semantic CI job provisions CPython");
        var worker = Path.Combine(AppContext.BaseDirectory, "Python", "worker.py");
        File.Exists(worker).Should().BeTrue("the architecture project must package its trusted worker script");
        var client = new PythonWorkerClient(
            new StaticOptionsMonitor<PythonWorkerOptions>(new PythonWorkerOptions
            {
                InterpreterPath = interpreter!,
                WorkerScriptPath = worker,
                RequestTimeout = TimeSpan.FromSeconds(30)
            }),
            NullLogger<PythonWorkerClient>.Instance);

        var result = await client.AnalyzeAsync([source], module);

        result.EngineId.Should().Be("cpython-ast-symtable-tokenize");
        result.AnalyzedFileCount.Should().Be(1);
        result.IncompleteFileCount.Should().Be(0);
        result.Files.Should().ContainSingle().Which.Declarations.Should().Contain(declaration =>
            declaration.Name == "Service");
        result.Files.Single().SyntaxFacts.Should().Contain(fact =>
            fact.Kind == "decorator" && fact.Expression.Contains("/conditional", StringComparison.Ordinal)
            && fact.IsConditional);
        result.Files.Single().SyntaxFacts.Should().Contain(fact =>
            fact.Kind == "decorator" && fact.Expression.Contains("/items", StringComparison.Ordinal)
            && !fact.IsConditional);
        result.Files.Single().SyntaxFacts.Should().Contain(fact => fact.Kind == "decorator");
        result.Files.Single().SyntaxFacts.Should().Contain(fact => fact.Kind == "call");
        result.Files.Single().SyntaxFacts.Should().Contain(fact => fact.Kind == "classBase");
        result.Files.Single().SyntaxFacts.Should().Contain(fact =>
            fact.Kind == "parameter" && fact.Name == "command"
            && fact.DeclarationIdentity == "Service.load"
            && fact.AnnotationExpression == "Command");
        result.Files.Single().SyntaxFacts.Should().Contain(fact =>
            fact.Kind == "returnAnnotation" && fact.DeclarationIdentity == "Service.load"
            && fact.Expression == "Result");
        result.Files.Single().SyntaxFacts.Should().Contain(fact =>
            fact.Kind == "callArgument" && fact.ArgumentKind == "keyword"
            && fact.KeywordName == "correlation_id");
        result.Files.Single().SyntaxFacts.Should().Contain(fact =>
            fact.Kind == "assignment" && fact.TargetExpression == "self.repository"
            && fact.ValueExpression == "repository");
    }

    [Fact]
    public async Task Rejects_source_files_outside_the_owning_module_before_process_launch()
    {
        using var workspace = new TemporaryWorkspace();
        var module = workspace.CreateDirectory("module");
        var externalFile = workspace.WriteFile("outside.py", "print('not executed')\n");
        var interpreter = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(interpreter) || !File.Exists(interpreter))
            return;
        var workerScript = workspace.WriteFile("worker.py", "# trusted test fixture\n");
        var options = new PythonWorkerOptions
        {
            InterpreterPath = Path.GetFullPath(interpreter),
            WorkerScriptPath = workerScript
        };
        var client = new PythonWorkerClient(
            new StaticOptionsMonitor<PythonWorkerOptions>(options),
            NullLogger<PythonWorkerClient>.Instance);

        if (!File.Exists(options.InterpreterPath))
            return;

        var act = () => client.AnalyzeAsync([externalFile], module).AsTask();

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*outside its owning module boundary*");
    }

    private static string? ResolvePythonInterpreter()
    {
        var executableNames = OperatingSystem.IsWindows()
            ? new[] { "python.exe", "python3.exe" }
            : new[] { "python3", "python" };
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path))
            return null;

        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var executableName in executableNames)
            {
                var candidate = Path.Combine(directory, executableName);
                if (File.Exists(candidate))
                    return Path.GetFullPath(candidate);
            }
        }
        return null;
    }

    private sealed class StaticOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;
        public T Get(string? name) => value;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    private sealed class TemporaryWorkspace : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), $"aegis-python-client-{Guid.NewGuid():N}");

        public TemporaryWorkspace() => Directory.CreateDirectory(Root);

        public string CreateDirectory(string relativePath)
        {
            var path = Path.Combine(Root, relativePath);
            Directory.CreateDirectory(path);
            return path;
        }

        public string WriteFile(string relativePath, string content)
        {
            var path = Path.Combine(Root, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            System.IO.File.WriteAllText(path, content);
            return path;
        }

        public void Dispose()
        {
            if (Directory.Exists(Root))
                Directory.Delete(Root, recursive: true);
        }
    }
}
