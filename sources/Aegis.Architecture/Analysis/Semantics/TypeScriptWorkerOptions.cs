namespace Aegis.Architecture.Analysis.Semantics;

/// <summary>Host-controlled deployment and resource bounds for the TypeScript compiler worker.</summary>
public sealed class TypeScriptWorkerOptions
{
    public string NodeExecutablePath { get; set; } =
        Environment.GetEnvironmentVariable("AEGIS_NODE_EXECUTABLE") ?? "node";

    /// <summary>
    /// Optional explicit worker path controlled by the host deployment. When supplied
    /// it is authoritative; a missing file is not replaced by a project-local script.
    /// </summary>
    public string? WorkerPath { get; set; } =
        Environment.GetEnvironmentVariable("AEGIS_TYPESCRIPT_WORKER_PATH");

    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromMinutes(2);

    public int MaxRequestBytes { get; set; } = 16_777_216;

    public int MaxResponseBytes { get; set; } = 67_108_864;

    public bool IsRuntimeConfigured =>
        !string.IsNullOrWhiteSpace(NodeExecutablePath)
        && RequestTimeout > TimeSpan.Zero
        && MaxRequestBytes >= 1024
        && MaxResponseBytes >= 1024;

    public bool IsConfigured =>
        IsRuntimeConfigured && ResolveWorkerPath(AppContext.BaseDirectory) is not null;

    public string? ResolveWorkerPath(string projectPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectPath);

        if (!string.IsNullOrWhiteSpace(WorkerPath))
        {
            var configuredPath = Environment.ExpandEnvironmentVariables(WorkerPath);
            return File.Exists(configuredPath)
                ? Path.GetFullPath(configuredPath)
                : null;
        }

        // Only resolve the worker from the host application's deployed output.
        // Searching the current directory or analysed project would allow an
        // untrusted repository to supply executable worker code.
        var applicationDirectory = Path.GetFullPath(AppContext.BaseDirectory);
        var candidates = new[]
        {
            Path.Combine(applicationDirectory, "Evaluators", "FrontEnd", "typescript-semantic-worker.mjs"),
            Path.Combine(applicationDirectory, "typescript-semantic-worker.mjs")
        };

        return candidates.FirstOrDefault(File.Exists) is { } candidate
            ? Path.GetFullPath(candidate)
            : null;
    }
}
