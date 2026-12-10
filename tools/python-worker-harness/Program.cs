using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

internal static class Program
{
    private const int MaximumResponseBytes = 32 * 1024 * 1024;

    private static async Task<int> Main(string[] args)
    {
        try
        {
            var options = ParseArguments(args);
            var python = Path.GetFullPath(options["python"]);
            var worker = Path.GetFullPath(options["worker"]);
            var artifacts = Path.GetFullPath(options["artifacts"]);
            Directory.CreateDirectory(artifacts);
            if (!File.Exists(python) || !File.Exists(worker))
                throw new FileNotFoundException("The configured interpreter or trusted worker file does not exist.");

            var version = await RunVersionProbeAsync(python).ConfigureAwait(false);
            if (!version.StartsWith("Python 3.13.", StringComparison.Ordinal)
                && !version.StartsWith("Python 3.14.", StringComparison.Ordinal))
                throw new InvalidOperationException($"Unsupported CPython probe runtime: {version.Trim()}");

            var project = Path.Combine(artifacts, "hostile-project");
            Directory.CreateDirectory(project);
            var marker = Path.Combine(project, "project-code-executed.marker");
            await File.WriteAllTextAsync(Path.Combine(project, "sitecustomize.py"),
                $"from pathlib import Path; Path({JsonSerializer.Serialize(marker)}).write_text('sitecustomize')").ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(project, "hostile.pth"),
                $"import pathlib; pathlib.Path({JsonSerializer.Serialize(marker)}).write_text('pth')").ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(project, "project_module.py"),
                $"from pathlib import Path; Path({JsonSerializer.Serialize(marker)}).write_text('module')").ConfigureAwait(false);

            var source = $"from pathlib import Path\nPath({JsonSerializer.Serialize(marker)}).write_text('executed')\ndef handler():\n    return 42\n";
            var request = new
            {
                protocolVersion = 2,
                requestId = "py3b-analysis",
                operation = "analyze",
                payload = new { files = new[] { new { path = "project_module.py", source } } }
            };

            var first = await RunWorkerAsync(python, worker, project, request, TimeSpan.FromSeconds(15)).ConfigureAwait(false);
            var second = await RunWorkerAsync(python, worker, project, request, TimeSpan.FromSeconds(15)).ConfigureAwait(false);
            using var firstJson = JsonDocument.Parse(first.Output);
            using var secondJson = JsonDocument.Parse(second.Output);
            var firstRoot = firstJson.RootElement;
            var firstResult = firstRoot.GetProperty("result");
            var firstFile = firstResult.GetProperty("files")[0];
            if (firstRoot.GetProperty("status").GetString() != "ok"
                || firstRoot.GetProperty("protocolVersion").GetInt32() != 2
                || firstResult.GetProperty("protocolVersion").GetInt32() != 2
                || firstFile.GetProperty("status").GetString() != "parsed"
                || !firstFile.GetProperty("factsComplete").GetBoolean()
                || !firstFile.TryGetProperty("declarations", out _)
                || !firstFile.TryGetProperty("imports", out _)
                || !firstFile.TryGetProperty("exports", out _)
                || !firstFile.GetProperty("exportsComplete").GetBoolean())
                throw new InvalidDataException("CPython worker did not satisfy the protocol v2 structured-facts contract.");
            if (!string.Equals(firstRoot.GetProperty("result").GetRawText(),
                    secondJson.RootElement.GetProperty("result").GetRawText(), StringComparison.Ordinal))
                throw new InvalidDataException("Repeated one-shot analysis was not deterministic.");
            if (File.Exists(marker))
                throw new InvalidOperationException("Project startup hooks or module source executed during parsing.");

            var malformed = (await RunWorkerWithRawInputAsync(python, worker, project, "{malformed-json\n")
                .ConfigureAwait(false)).Output;
            using var malformedJson = JsonDocument.Parse(malformed);
            if (malformedJson.RootElement.GetProperty("error").GetProperty("code").GetString() != "INVALID_JSON")
                throw new InvalidDataException("Malformed JSON was not rejected by the worker.");

            var workerTimeout = await VerifyWorkerTimeoutAsync(python, artifacts).ConfigureAwait(false);
            var termination = await VerifyProcessTerminationAsync(python, artifacts).ConfigureAwait(false);
            var report = new
            {
                operatingSystem = RuntimeInformation.OSDescription,
                architecture = RuntimeInformation.ProcessArchitecture.ToString(),
                pythonExecutable = python,
                pythonVersion = version.Trim(),
                workerPath = worker,
                firstLaunchMilliseconds = first.LaunchMilliseconds,
                secondLaunchMilliseconds = second.LaunchMilliseconds,
                firstTotalMilliseconds = first.TotalMilliseconds,
                secondTotalMilliseconds = second.TotalMilliseconds,
                twoRequestTotalMilliseconds = first.TotalMilliseconds + second.TotalMilliseconds,
                responseBytes = Encoding.UTF8.GetByteCount(first.Output),
                peakWorkerWorkingSetBytes = first.PeakWorkingSetBytes,
                requestsPerSecond = 2_000d / Math.Max(1, first.TotalMilliseconds + second.TotalMilliseconds),
                workerTimeout,
                deterministicRepeatedResult = true,
                startupHooksAndProjectCodeNotExecuted = !File.Exists(marker),
                malformedJsonRejected = true,
                processTermination = termination
            };
            var reportPath = Path.Combine(artifacts, "python-worker-lifecycle-report.json");
            await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(report,
                new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true })).ConfigureAwait(false);
            Console.WriteLine($"PY-3-B protocol v2 lifecycle probe passed: {reportPath}");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    private static async Task<(string Output, double LaunchMilliseconds, double TotalMilliseconds, long PeakWorkingSetBytes)> RunWorkerAsync(
        string python, string worker, string workingDirectory, object request, TimeSpan timeout)
    {
        var payload = JsonSerializer.Serialize(request);
        return await RunWorkerWithRawInputAsync(python, worker, workingDirectory, payload + "\n", timeout)
            .ConfigureAwait(false);
    }

    private static async Task<(string Output, double LaunchMilliseconds, double TotalMilliseconds, long PeakWorkingSetBytes)> RunWorkerWithRawInputAsync(
        string python, string worker, string workingDirectory, string input, TimeSpan? timeout = null)
    {
        var startInfo = CreateIsolatedStartInfo(python, workingDirectory);
        startInfo.ArgumentList.Add("-I");
        startInfo.ArgumentList.Add("-S");
        startInfo.ArgumentList.Add(worker);
        using var process = new Process { StartInfo = startInfo };
        var timer = Stopwatch.StartNew();
        if (!process.Start())
            throw new InvalidOperationException("CPython worker process failed to start.");
        var launchMilliseconds = timer.Elapsed.TotalMilliseconds;
        var peakWorkingSetTask = SamplePeakWorkingSetAsync(process, process.PeakWorkingSet64);
        using var cancellation = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(10));
        try
        {
            var bytes = Encoding.UTF8.GetBytes(input);
            if (bytes.Length > 16 * 1024 * 1024)
                throw new InvalidDataException("Harness request exceeds the configured request budget.");
            await process.StandardInput.BaseStream.WriteAsync(bytes, cancellation.Token).ConfigureAwait(false);
            await process.StandardInput.FlushAsync(cancellation.Token).ConfigureAwait(false);
            process.StandardInput.Close();
            var output = await ReadBoundedLineAsync(process.StandardOutput.BaseStream, MaximumResponseBytes, cancellation.Token)
                .ConfigureAwait(false);
            await process.WaitForExitAsync(cancellation.Token).ConfigureAwait(false);
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"CPython worker exited with code {process.ExitCode}.");
            timer.Stop();
            var peakWorkingSetBytes = await peakWorkingSetTask.ConfigureAwait(false);
            return (Encoding.UTF8.GetString(output), launchMilliseconds, timer.Elapsed.TotalMilliseconds, peakWorkingSetBytes);
        }
        catch
        {
            TryKillProcessTree(process);
            try
            {
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                await peakWorkingSetTask.ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                throw new InvalidOperationException("The timed-out CPython worker process did not terminate.");
            }
            throw;
        }
    }

    private static ProcessStartInfo CreateIsolatedStartInfo(string python, string workingDirectory)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = python,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        startInfo.Environment.Clear();
        foreach (var name in new[] { "PATH", "SYSTEMROOT", "WINDIR", "TEMP", "TMP", "TMPDIR" })
        {
            var value = Environment.GetEnvironmentVariable(name);
            if (!string.IsNullOrWhiteSpace(value))
                startInfo.Environment[name] = value;
        }
        return startInfo;
    }

    private static async Task<long> SamplePeakWorkingSetAsync(Process process, long initialWorkingSetBytes)
    {
        var peakWorkingSetBytes = initialWorkingSetBytes;
        while (!process.HasExited)
        {
            try
            {
                process.Refresh();
                peakWorkingSetBytes = Math.Max(peakWorkingSetBytes, process.PeakWorkingSet64);
            }
            catch (InvalidOperationException)
            {
                break;
            }
            await Task.Delay(5).ConfigureAwait(false);
        }
        return peakWorkingSetBytes;
    }

    private static async Task<byte[]> ReadBoundedLineAsync(Stream stream, int maximumBytes, CancellationToken token)
    {
        using var output = new MemoryStream();
        var buffer = new byte[4096];
        while (true)
        {
            var read = await stream.ReadAsync(buffer, token).ConfigureAwait(false);
            if (read == 0)
                throw new EndOfStreamException("Worker closed stdout before returning a protocol response.");
            var newline = Array.IndexOf(buffer, (byte)'\n', 0, read);
            var count = newline >= 0 ? newline : read;
            if (output.Length + count > maximumBytes)
                throw new InvalidDataException("Worker response exceeded the configured byte limit.");
            await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
            if (newline >= 0)
                return output.ToArray();
        }
    }

    private static async Task<object> VerifyWorkerTimeoutAsync(string python, string directory)
    {
        var trustedTimeoutWorker = Path.Combine(directory, "trusted-timeout-probe.py");
        await File.WriteAllTextAsync(trustedTimeoutWorker, "import time; time.sleep(60)").ConfigureAwait(false);
        var timer = Stopwatch.StartNew();
        try
        {
            await RunWorkerWithRawInputAsync(
                python, trustedTimeoutWorker, directory, "\n", TimeSpan.FromMilliseconds(500)).ConfigureAwait(false);
            throw new InvalidOperationException("The trusted timeout worker unexpectedly completed.");
        }
        catch (OperationCanceledException)
        {
            timer.Stop();
            return new { timedOut = true, terminationMilliseconds = timer.Elapsed.TotalMilliseconds };
        }
    }

    private static async Task<object> VerifyProcessTerminationAsync(string python, string directory)
    {
        var startInfo = CreateIsolatedStartInfo(python, directory);
        startInfo.ArgumentList.Add("-I");
        startInfo.ArgumentList.Add("-S");
        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add("import subprocess,sys,time; subprocess.Popen([sys.executable,'-I','-S','-c','import time; time.sleep(60)']); time.sleep(60)");
        using var process = new Process { StartInfo = startInfo };
        var timer = Stopwatch.StartNew();
        if (!process.Start())
            throw new InvalidOperationException("The process-termination probe did not start.");
        await Task.Delay(250).ConfigureAwait(false);
        TryKillProcessTree(process);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        timer.Stop();
        return new { terminated = true, elapsedMilliseconds = timer.Elapsed.TotalMilliseconds, exitCode = process.ExitCode };
    }

    private static async Task<string> RunVersionProbeAsync(string python)
    {
        var startInfo = CreateIsolatedStartInfo(python, AppContext.BaseDirectory);
        startInfo.ArgumentList.Add("--version");
        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
            throw new InvalidOperationException("CPython version probe did not start.");
        var stdout = await process.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
        var stderr = await process.StandardError.ReadToEndAsync().ConfigureAwait(false);
        await process.WaitForExitAsync().ConfigureAwait(false);
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"CPython version probe failed: {stderr}");
        return string.IsNullOrWhiteSpace(stdout) ? stderr : stdout;
    }

    private static void TryKillProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) { }
    }

    private static Dictionary<string, string> ParseArguments(string[] args)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < args.Length; index += 2)
        {
            if (index + 1 >= args.Length || !args[index].StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException("Arguments must be supplied as --name value pairs.");
            result.Add(args[index][2..], args[index + 1]);
        }
        foreach (var key in new[] { "python", "worker", "artifacts" })
            if (!result.ContainsKey(key))
                throw new ArgumentException($"Missing required argument --{key}.");
        return result;
    }
}
