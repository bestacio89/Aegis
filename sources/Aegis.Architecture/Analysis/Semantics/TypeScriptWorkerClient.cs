using System.Diagnostics;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Text;
using System.Text.Json;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Aegis.Architecture.Analysis.Semantics;

/// <summary>
/// Supervises a bounded one-shot Node.js compiler worker. Project-controlled
/// scripts are never invoked; only the host-deployed worker entry point runs.
/// </summary>
public sealed class TypeScriptWorkerClient : ITypeScriptWorkerClient, IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IOptionsMonitor<TypeScriptWorkerOptions> _options;
    private readonly ILogger<TypeScriptWorkerClient> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile bool _disposed;

    public TypeScriptWorkerClient(
        IOptionsMonitor<TypeScriptWorkerOptions> options,
        ILogger<TypeScriptWorkerClient> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        _options = options;
        _logger = logger;
    }

    public bool IsConfigured => _options.CurrentValue.IsConfigured;

    public async ValueTask<SemanticAnalysisRun> AnalyzeAsync(
        SemanticAnalysisRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        var options = _options.CurrentValue;
        var workerPath = options.ResolveWorkerPath(request.ProjectPath);
        if (!options.IsRuntimeConfigured || workerPath is null)
            return CreateUnavailableRun(request, SemanticAnalysisStatus.Unsupported,
                "TypeScriptWorkerNotConfigured",
                "The host TypeScript compiler worker or Node.js runtime is unavailable.");

        var payload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            language = request.Language,
            projectPath = request.ProjectPath,
            workspaceRoot = request.WorkspaceRoot,
            moduleName = request.ModuleName,
            targetName = request.TargetName,
            sourceSetNames = request.SourceSetNames,
            sourceFiles = request.SourceFiles,
            sourceRoots = request.SourceRoots,
            providerOptions = request.ProviderOptions,
            includeGeneratedCode = request.IncludeGeneratedCode,
            includeTestCode = request.IncludeTestCode
        }, JsonOptions);

        if (payload.Length > options.MaxRequestBytes)
            return CreateUnavailableRun(request, SemanticAnalysisStatus.Failed,
                "TypeScriptRequestLimitExceeded",
                $"The semantic request exceeds the configured {options.MaxRequestBytes}-byte limit.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(options.RequestTimeout);

        var startInfo = new ProcessStartInfo
        {
            FileName = options.NodeExecutablePath,
            WorkingDirectory = Path.GetDirectoryName(workerPath)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        startInfo.Environment.Remove("NODE_OPTIONS");
        startInfo.Environment.Remove("NODE_PATH");
        startInfo.ArgumentList.Add("--max-old-space-size=1024");
        startInfo.ArgumentList.Add(workerPath);

        using var process = new Process { StartInfo = startInfo };
        Task<string>? outputTask = null;
        var stderr = new ConcurrentQueue<string>();
        var stderrLength = 0;
        process.ErrorDataReceived += (_, args) =>
        {
            if (!string.IsNullOrWhiteSpace(args.Data)
                && Interlocked.Add(ref stderrLength, args.Data.Length) <= 16_384)
                stderr.Enqueue(args.Data);
        };

        try
        {
            if (!process.Start())
                throw new InvalidOperationException("The TypeScript semantic worker process did not start.");

            process.BeginErrorReadLine();
            await process.StandardInput.BaseStream.WriteAsync(payload, timeout.Token).ConfigureAwait(false);
            await process.StandardInput.FlushAsync(timeout.Token).ConfigureAwait(false);
            process.StandardInput.Close();

            outputTask = ReadBoundedOutputAsync(
                process.StandardOutput.BaseStream,
                options.MaxResponseBytes,
                timeout.Token);
            var exitTask = process.WaitForExitAsync(timeout.Token);
            await Task.WhenAny(outputTask, exitTask).ConfigureAwait(false);
            var output = await outputTask.ConfigureAwait(false);
            await exitTask.ConfigureAwait(false);

            if (process.ExitCode != 0)
                throw new InvalidOperationException(
                    $"TypeScript worker exited with code {process.ExitCode}: {Limit(string.Join(Environment.NewLine, stderr))}");

            var run = JsonSerializer.Deserialize<SemanticAnalysisRun>(output, JsonOptions);
            if (run is null)
                throw new InvalidDataException("The TypeScript worker returned an empty semantic result.");

            ValidateRun(run, request);
            return run;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            Terminate(process);
            await DrainOutputAfterTerminationAsync(outputTask).ConfigureAwait(false);
            return CreateUnavailableRun(request, SemanticAnalysisStatus.Failed,
                "TypeScriptWorkerTimeout",
                $"TypeScript semantic analysis exceeded the configured timeout of {options.RequestTimeout}.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Terminate(process);
            await DrainOutputAfterTerminationAsync(outputTask).ConfigureAwait(false);
            throw;
        }
        catch (Exception exception) when (
            exception is IOException or InvalidDataException or JsonException
                or InvalidOperationException or Win32Exception or UnauthorizedAccessException)
        {
            Terminate(process);
            await DrainOutputAfterTerminationAsync(outputTask).ConfigureAwait(false);
            _logger.LogWarning(exception,
                "TypeScript semantic worker failed for module {ModulePath}.", request.ProjectPath);
            return CreateUnavailableRun(request, SemanticAnalysisStatus.Failed,
                "TypeScriptWorkerFailed",
                "The TypeScript compiler worker failed; semantic coverage is incomplete.",
                exception.GetType().Name);
        }
        }
        finally
        {
            _gate.Release();
        }
    }

    private static async ValueTask DrainOutputAfterTerminationAsync(Task<string>? outputTask)
    {
        if (outputTask is null)
            return;

        try { await outputTask.ConfigureAwait(false); }
        catch (Exception exception) when (
            exception is IOException or OperationCanceledException or InvalidDataException)
        {
            // The process has already been terminated; the primary failure is reported by the caller.
        }
    }

    private static async Task<string> ReadBoundedOutputAsync(
        Stream stream,
        int maximumBytes,
        CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        var buffer = new byte[16_384];
        while (true)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
                break;
            if (output.Length + read > maximumBytes)
                throw new InvalidDataException("The TypeScript worker response exceeded the configured byte limit.");
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        return Encoding.UTF8.GetString(output.GetBuffer(), 0, checked((int)output.Length));
    }

    private static void ValidateRun(SemanticAnalysisRun run, SemanticAnalysisRequest request)
    {
        if (!string.Equals(run.Language, request.Language, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(Path.GetFullPath(run.ProjectPath), Path.GetFullPath(request.ProjectPath),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new InvalidDataException("The TypeScript worker response does not match the requested language and module.");

        if (!Enum.IsDefined(run.Status))
            throw new InvalidDataException("The TypeScript worker returned an unknown analysis status.");

        var symbolIds = run.Symbols.Select(symbol => symbol.Id)
            .ToHashSet(StringComparer.Ordinal);
        if (run.Symbols.Any(symbol => string.IsNullOrWhiteSpace(symbol.Id)
                || !(symbol.Language.Equals("TypeScript", StringComparison.OrdinalIgnoreCase)
                    || symbol.Language.Equals("JavaScript", StringComparison.OrdinalIgnoreCase))
                || !Enum.IsDefined(symbol.Kind)
                || !Enum.IsDefined(symbol.Origin)
                || (symbol.ContainingSymbolId is not null && !symbolIds.Contains(symbol.ContainingSymbolId))
                || symbol.Provenance.Any(provenance => !Enum.IsDefined(provenance.Source)))
            || run.Relationships.Any(relationship => string.IsNullOrWhiteSpace(relationship.Id)
                || !symbolIds.Contains(relationship.SourceSymbolId)
                || (relationship.TargetSymbolId is not null && !symbolIds.Contains(relationship.TargetSymbolId))
                || !Enum.IsDefined(relationship.Kind)
                || !Enum.IsDefined(relationship.ResolutionStatus)))
            throw new InvalidDataException("The TypeScript worker returned invalid semantic evidence identities or references.");

        var modulePath = Path.GetFullPath(request.ProjectPath);
        if (run.Symbols.Any(symbol => symbol.FilePath is not null
                && !IsSameOrDescendantPath(Path.GetFullPath(symbol.FilePath), modulePath))
            || run.ServerApiEndpoints.Any(evidence =>
                !IsSameOrDescendantPath(Path.GetFullPath(evidence.SourceFile), modulePath))
            || run.ApiClientRequests.Any(evidence =>
                !IsSameOrDescendantPath(Path.GetFullPath(evidence.SourceFile), modulePath))
            || run.MessageIntegrations.Any(evidence =>
                !IsSameOrDescendantPath(Path.GetFullPath(evidence.SourceFile), modulePath))
            || run.ServerApiEndpoints.Any(evidence => string.IsNullOrWhiteSpace(evidence.EvidenceId)
                || !Enum.IsDefined(evidence.ResolutionStatus))
            || run.ApiClientRequests.Any(evidence => string.IsNullOrWhiteSpace(evidence.EvidenceId)
                || !Enum.IsDefined(evidence.ResolutionStatus))
            || run.MessageIntegrations.Any(evidence =>
                string.IsNullOrWhiteSpace(evidence.EvidenceId)
                || !Enum.IsDefined(evidence.Operation)
                || !Enum.IsDefined(evidence.DestinationKind)
                || !Enum.IsDefined(evidence.ResolutionStatus)))
            throw new InvalidDataException("The TypeScript worker returned evidence outside the requested module boundary.");
    }

    private static bool IsSameOrDescendantPath(string candidate, string parent)
    {
        var relative = Path.GetRelativePath(parent, candidate);
        return relative == "."
            || (!Path.IsPathRooted(relative)
                && relative != ".."
                && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !relative.StartsWith($"..{Path.AltDirectorySeparatorChar}", StringComparison.Ordinal));
    }

    private static void Terminate(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) { }
        catch (Win32Exception) { }
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try { _disposed = true; }
        finally { _gate.Release(); }
    }

    private static string Limit(string value) =>
        value.Length <= 4_000 ? value : value[..4_000];

    private static SemanticAnalysisRun CreateUnavailableRun(
        SemanticAnalysisRequest request,
        SemanticAnalysisStatus status,
        string code,
        string message,
        string? exceptionType = null)
    {
        var now = DateTimeOffset.UtcNow;
        return new SemanticAnalysisRun
        {
            RunId = Guid.NewGuid().ToString("N"),
            Language = request.Language,
            EngineId = "typescript-compiler-api",
            EngineVersion = "5.9.3",
            ProjectPath = request.ProjectPath,
            TargetName = request.TargetName,
            SourceSetNames = request.SourceSetNames.ToList(),
            Status = status,
            StartedAtUtc = now,
            CompletedAtUtc = now,
            Diagnostics =
            [
                new AnalysisDiagnostic
                {
                    Code = code,
                    Component = nameof(TypeScriptWorkerClient),
                    Message = message,
                    Target = request.ProjectPath,
                    ExceptionType = exceptionType,
                    AffectsCoverage = true
                }
            ]
        };
    }
}
