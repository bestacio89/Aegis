using System.Text.Json;

var mode = Environment.GetEnvironmentVariable("AEGIS_GIT_FIXTURE_MODE")
    ?? throw new InvalidOperationException("Fixture mode was not provided.");
var readyFile = Environment.GetEnvironmentVariable("AEGIS_GIT_FIXTURE_READY_FILE");
var resultFile = Environment.GetEnvironmentVariable("AEGIS_GIT_FIXTURE_RESULT_FILE");

if (!string.IsNullOrWhiteSpace(readyFile))
    await File.WriteAllTextAsync(readyFile, Environment.ProcessId.ToString());

switch (mode)
{
    case "wait":
        await Task.Delay(Timeout.InfiniteTimeSpan);
        break;
    case "output":
        Console.Out.Write(new string('O', 32_768));
        Console.Error.Write(new string('E', 32_768));
        Environment.ExitCode = 2;
        break;
    case "environment":
        var inheritedGitVariables = Environment.GetEnvironmentVariables()
            .Cast<System.Collections.DictionaryEntry>()
            .Where(entry => entry.Key is string key &&
                key.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(entry => (string)entry.Key, entry => entry.Value?.ToString());
        if (!string.IsNullOrWhiteSpace(resultFile))
            await File.WriteAllTextAsync(resultFile, JsonSerializer.Serialize(inheritedGitVariables));
        Console.Out.Write("false");
        break;
    default:
        throw new InvalidOperationException($"Unsupported fixture mode '{mode}'.");
}
