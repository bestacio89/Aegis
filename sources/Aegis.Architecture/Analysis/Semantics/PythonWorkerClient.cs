using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Aegis.Architecture.Analysis.Semantics;

/// <summary>
/// Executes one trusted CPython worker process per request. Repository source is
/// transmitted as JSON data; the interpreter runs isolated with site initialization disabled.
/// </summary>
internal sealed class PythonWorkerClient : IPythonWorkerClient, IAsyncDisposable
{
    private const int ProtocolVersion = 4;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IOptionsMonitor<PythonWorkerOptions> _options;
    private readonly ILogger<PythonWorkerClient> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _disposed;

    public PythonWorkerClient(
        IOptionsMonitor<PythonWorkerOptions> options,
        ILogger<PythonWorkerClient> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        _options = options;
        _logger = logger;
    }

    public bool IsConfigured => _options.CurrentValue.IsConfigured;

    public async ValueTask<PythonWorkerAnalysisResult> AnalyzeAsync(
        IReadOnlyList<string> sourceFiles,
        string projectPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sourceFiles);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectPath);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            var options = _options.CurrentValue;
            if (!options.IsConfigured)
                throw new InvalidOperationException(
                    "CPython is not configured. Set PythonWorkerOptions.InterpreterPath to a trusted absolute interpreter path and deploy the worker script.");

            if (sourceFiles.Count == 0 || sourceFiles.Count > options.MaximumFiles)
                throw new InvalidOperationException("The Python source file count is outside the configured worker budget.");

            var normalizedProjectPath = Path.GetFullPath(projectPath);
            var files = new List<object>(sourceFiles.Count);
            var sourceByPath = new Dictionary<string, string>(PathComparer);
            var aggregateBytes = 0;

            foreach (var sourceFile in sourceFiles.Distinct(PathComparer).OrderBy(path => path, PathComparer))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var fullPath = Path.GetFullPath(sourceFile);
                if (!IsSameOrDescendantPath(fullPath, normalizedProjectPath))
                    throw new InvalidOperationException("A Python source file falls outside its owning module boundary.");

                var attributes = File.GetAttributes(fullPath);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("Symbolic-link and reparse-point Python source files are not accepted by the worker client.");

                var source = await ReadSourceTextAsync(
                    fullPath, options.MaximumSourceFileBytes, cancellationToken).ConfigureAwait(false);
                var sourceBytes = Encoding.UTF8.GetByteCount(source);
                aggregateBytes = checked(aggregateBytes + sourceBytes);
                if (aggregateBytes > options.MaximumAggregateSourceBytes)
                    throw new InvalidOperationException("Python source input exceeds the configured aggregate byte budget.");

                sourceByPath.Add(fullPath, source);
                files.Add(new { path = fullPath, source });
            }

            var requestId = Guid.NewGuid().ToString("N");
            var request = JsonSerializer.SerializeToUtf8Bytes(new
            {
                protocolVersion = ProtocolVersion,
                requestId,
                operation = "analyze",
                payload = new { files }
            }, JsonOptions);
            if (request.Length + 1 > options.MaximumRequestBytes)
                throw new InvalidOperationException("The serialized Python worker request exceeds its byte limit.");

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(options.RequestTimeout);
            using var process = new Process { StartInfo = CreateStartInfo(options) };
            var started = DateTimeOffset.UtcNow;

            try
            {
                if (!process.Start())
                    throw new InvalidOperationException("The CPython worker process could not be started.");

                await process.StandardInput.BaseStream.WriteAsync(request, timeout.Token).ConfigureAwait(false);
                await process.StandardInput.BaseStream.WriteAsync("\n"u8.ToArray(), timeout.Token).ConfigureAwait(false);
                process.StandardInput.Close();

                var stdoutTask = ReadBoundedAsync(
                    process.StandardOutput.BaseStream,
                    options.MaximumResponseBytes,
                    timeout.Token);
                var stderrTask = ReadBoundedAsync(
                    process.StandardError.BaseStream,
                    options.MaximumStandardErrorBytes,
                    timeout.Token);
                var exitTask = process.WaitForExitAsync(timeout.Token);

                await Task.WhenAll(stdoutTask, stderrTask, exitTask).ConfigureAwait(false);
                var stdout = stdoutTask.Result;
                var stderr = Encoding.UTF8.GetString(stderrTask.Result);
                if (process.ExitCode != 0)
                    throw new InvalidOperationException(
                        $"The CPython worker exited with code {process.ExitCode}. {Truncate(stderr, 2048)}");

                return MapResponse(stdout, requestId, sourceByPath);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                TryKill(process);
                throw new TimeoutException($"CPython semantic analysis exceeded the configured timeout of {options.RequestTimeout}.");
            }
            catch
            {
                TryKill(process);
                throw;
            }
            finally
            {
                _logger.LogDebug(
                    "CPython worker request {RequestId} completed in {ElapsedMilliseconds} ms.",
                    requestId,
                    (DateTimeOffset.UtcNow - started).TotalMilliseconds);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private static ProcessStartInfo CreateStartInfo(PythonWorkerOptions options)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = Path.GetFullPath(options.InterpreterPath),
            WorkingDirectory = AppContext.BaseDirectory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false)
        };
        startInfo.ArgumentList.Add("-I");
        startInfo.ArgumentList.Add("-S");
        startInfo.ArgumentList.Add(Path.GetFullPath(options.WorkerScriptPath));

        startInfo.Environment.Clear();
        startInfo.Environment["PATH"] = Path.GetDirectoryName(Path.GetFullPath(options.InterpreterPath))!;
        CopyAllowedEnvironmentVariable(startInfo, "SYSTEMROOT");
        CopyAllowedEnvironmentVariable(startInfo, "WINDIR");
        CopyAllowedEnvironmentVariable(startInfo, "TEMP");
        CopyAllowedEnvironmentVariable(startInfo, "TMP");
        return startInfo;
    }

    private static void CopyAllowedEnvironmentVariable(ProcessStartInfo startInfo, string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        if (!string.IsNullOrWhiteSpace(value))
            startInfo.Environment[name] = value;
    }

    private static async Task<string> ReadSourceTextAsync(
        string path,
        int maximumBytes,
        CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (stream.Length > maximumBytes)
            throw new InvalidOperationException($"Python source file '{path}' exceeds the configured per-file byte limit.");

        using var buffer = new MemoryStream((int)Math.Min(stream.Length, maximumBytes));
        var chunk = new byte[8192];
        while (true)
        {
            var read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
            if (read == 0)
                break;
            if (buffer.Length + read > maximumBytes)
                throw new InvalidOperationException($"Python source file '{path}' exceeded the configured per-file byte limit while being read.");
            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        return new UTF8Encoding(false, true).GetString(buffer.ToArray());
    }

    private static async Task<byte[]> ReadBoundedAsync(
        Stream stream,
        int maximumBytes,
        CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream(Math.Min(maximumBytes, 64 * 1024));
        var chunk = new byte[8192];
        var exceededLimit = false;
        while (true)
        {
            var read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                if (exceededLimit)
                    throw new InvalidOperationException("The CPython worker exceeded a configured output stream limit.");
                return buffer.ToArray();
            }
            if (buffer.Length + read > maximumBytes)
            {
                exceededLimit = true;
                continue;
            }
            if (!exceededLimit)
                await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }
    }

    private static PythonWorkerAnalysisResult MapResponse(
        byte[] responseBytes,
        string expectedRequestId,
        IReadOnlyDictionary<string, string> sourceByPath)
    {
        using var document = JsonDocument.Parse(responseBytes);
        var root = document.RootElement;
        if (root.GetProperty("protocolVersion").GetInt32() != ProtocolVersion
            || !string.Equals(root.GetProperty("requestId").GetString(), expectedRequestId, StringComparison.Ordinal))
            throw new InvalidOperationException("The CPython worker response protocol version or request identifier is invalid.");

        if (!string.Equals(root.GetProperty("status").GetString(), "ok", StringComparison.Ordinal))
        {
            var error = root.TryGetProperty("error", out var errorElement)
                ? errorElement.TryGetProperty("message", out var message) ? message.GetString() : null
                : null;
            throw new InvalidOperationException($"The CPython worker rejected the request: {error ?? "unspecified worker error"}");
        }

        var result = root.GetProperty("result");
        if (result.GetProperty("protocolVersion").GetInt32() != ProtocolVersion)
            throw new InvalidOperationException("The CPython worker returned an incompatible result protocol version.");
        var engineId = result.GetProperty("engineId").GetString()
            ?? throw new InvalidOperationException("The CPython worker omitted its engine identity.");
        if (!string.Equals(engineId, "cpython-ast-symtable-tokenize", StringComparison.Ordinal))
            throw new InvalidOperationException("The CPython worker returned an unrecognized engine identity.");

        var files = new List<PythonWorkerFileResult>();
        var returnedPaths = new HashSet<string>(PathComparer);
        foreach (var file in result.GetProperty("files").EnumerateArray())
        {
            var path = Path.GetFullPath(file.GetProperty("path").GetString()
                ?? throw new InvalidOperationException("A worker result omitted its source path."));
            if (!returnedPaths.Add(path))
                throw new InvalidOperationException("The CPython worker returned a duplicate source path.");
            if (!sourceByPath.TryGetValue(path, out var sourceText))
                throw new InvalidOperationException("The CPython worker returned a path that was not present in the request.");

            var syntaxError = file.TryGetProperty("syntaxError", out var syntax) ? syntax : default;
            var declarations = DeserializeArray<PythonWorkerDeclaration>(file, "declarations");
            var imports = DeserializeArray<PythonWorkerImport>(file, "imports");
            var syntaxFacts = DeserializeArray<PythonWorkerSyntaxFact>(file, "syntaxFacts");
            files.Add(new PythonWorkerFileResult
            {
                Path = path,
                SourceText = sourceText,
                Status = file.GetProperty("status").GetString() ?? "incomplete",
                NodeCount = file.TryGetProperty("nodeCount", out var nodes) ? nodes.GetInt32() : 0,
                ScopeCount = file.TryGetProperty("scopeCount", out var scopes) ? scopes.GetInt32() : 0,
                TokenCount = file.TryGetProperty("tokenCount", out var tokens) ? tokens.GetInt32() : 0,
                SyntaxErrorType = syntaxError.ValueKind == JsonValueKind.Object
                    && syntax.TryGetProperty("type", out var type) ? type.GetString() : null,
                SyntaxErrorMessage = syntaxError.ValueKind == JsonValueKind.Object
                    && syntax.TryGetProperty("message", out var message) ? message.GetString() : null,
                SyntaxErrorLine = syntaxError.ValueKind == JsonValueKind.Object
                    && syntax.TryGetProperty("line", out var line) && line.ValueKind == JsonValueKind.Number
                        ? line.GetInt32() : null,
                SyntaxErrorColumn = syntaxError.ValueKind == JsonValueKind.Object
                    && syntax.TryGetProperty("column", out var column) && column.ValueKind == JsonValueKind.Number
                        ? column.GetInt32() : null,
                FactsComplete = file.TryGetProperty("factsComplete", out var complete) && complete.GetBoolean(),
                OmittedFactCount = file.TryGetProperty("omittedFactCount", out var omitted) ? omitted.GetInt32() : 0,
                Declarations = declarations,
                Imports = imports,
                SyntaxFacts = syntaxFacts,
                Exports = file.TryGetProperty("exports", out var exports) && exports.ValueKind == JsonValueKind.Array
                    ? exports.EnumerateArray().Select(item => item.GetString() ?? string.Empty).ToArray()
                    : null,
                ExportsComplete = file.TryGetProperty("exportsComplete", out var exportsComplete)
                    && exportsComplete.GetBoolean()
            });
        }

        if (files.Count != sourceByPath.Count || returnedPaths.Count != sourceByPath.Count)
            throw new InvalidOperationException("The CPython worker omitted one or more requested source files.");

        var analyzedFileCount = result.GetProperty("analyzedFileCount").GetInt32();
        var incompleteFileCount = result.GetProperty("incompleteFileCount").GetInt32();
        var actualAnalyzedFileCount = files.Count(file => file.Status == "parsed");
        if (analyzedFileCount != actualAnalyzedFileCount
            || incompleteFileCount != files.Count - actualAnalyzedFileCount)
            throw new InvalidOperationException("The CPython worker returned inconsistent file outcome counts.");

        return new PythonWorkerAnalysisResult
        {
            EngineId = engineId,
            EngineVersion = result.GetProperty("engineVersion").GetString() ?? "unknown",
            Files = files,
            AnalyzedFileCount = analyzedFileCount,
            IncompleteFileCount = incompleteFileCount,
            FactLimitExceeded = result.TryGetProperty("factLimitExceeded", out var exceeded) && exceeded.GetBoolean()
        };
    }

    private static IReadOnlyList<T> DeserializeArray<T>(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value)
            ? JsonSerializer.Deserialize<List<T>>(value.GetRawText(), JsonOptions) ?? []
            : [];

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }

    private static string Truncate(string value, int maximumLength) =>
        value.Length <= maximumLength ? value : value[..maximumLength];

    private static bool IsSameOrDescendantPath(string candidate, string parent)
    {
        var relative = Path.GetRelativePath(parent, candidate);
        return PathComparer.Equals(Path.TrimEndingDirectorySeparator(candidate), Path.TrimEndingDirectorySeparator(parent))
            || (!Path.IsPathRooted(relative)
                && relative != ".."
                && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !relative.StartsWith($"..{Path.AltDirectorySeparatorChar}", StringComparison.Ordinal));
    }

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        await _gate.WaitAsync().ConfigureAwait(false);
        _gate.Release();
        _gate.Dispose();
    }
}
