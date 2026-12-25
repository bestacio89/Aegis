namespace Aegis.Architecture.Analysis.Semantics;

/// <summary>Trusted deployment paths and resource limits for isolated CPython analysis.</summary>
public sealed class PythonWorkerOptions
{
    public string InterpreterPath { get; set; } = string.Empty;

    public string WorkerScriptPath { get; set; } =
        Path.Combine(AppContext.BaseDirectory, "Python", "worker.py");

    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromMinutes(2);

    public int MaximumRequestBytes { get; set; } = 16 * 1024 * 1024;

    public int MaximumResponseBytes { get; set; } = 32 * 1024 * 1024;

    public int MaximumStandardErrorBytes { get; set; } = 64 * 1024;

    public int MaximumFiles { get; set; } = 10_000;

    public int MaximumSourceFileBytes { get; set; } = 8 * 1024 * 1024;

    public int MaximumAggregateSourceBytes { get; set; } = 16 * 1024 * 1024;

    public bool IsConfigured =>
        Path.IsPathFullyQualified(InterpreterPath)
        && File.Exists(InterpreterPath)
        && Path.IsPathFullyQualified(WorkerScriptPath)
        && File.Exists(WorkerScriptPath)
        && RequestTimeout > TimeSpan.Zero
        && MaximumRequestBytes > 0
        && MaximumResponseBytes > 0
        && MaximumStandardErrorBytes > 0
        && MaximumFiles > 0
        && MaximumSourceFileBytes > 0
        && MaximumAggregateSourceBytes > 0
        && MaximumRequestBytes <= 16 * 1024 * 1024
        && MaximumResponseBytes <= 32 * 1024 * 1024
        && MaximumFiles <= 10_000
        && MaximumSourceFileBytes <= 8 * 1024 * 1024
        && MaximumAggregateSourceBytes <= 16 * 1024 * 1024
        && MaximumStandardErrorBytes <= 1024 * 1024;
}
