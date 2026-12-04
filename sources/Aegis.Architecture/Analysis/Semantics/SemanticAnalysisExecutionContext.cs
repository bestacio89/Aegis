using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Aegis.Architecture.Analysis.Semantics;

/// <summary>
/// Owns transient compiler artifacts for one semantic pipeline invocation.
/// Filesystem paths remain execution-local and are never added to report contracts.
/// </summary>
public sealed class SemanticAnalysisExecutionContext : IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, byte> _artifactRoots = new(PathComparer);
    private readonly ConcurrentDictionary<string, object> _executionArtifacts = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, string>> _productionOutputs = new(PathComparer);
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, string>> _testOutputs = new(PathComparer);
    private readonly ILogger _logger;
    private int _disposed;

    public SemanticAnalysisExecutionContext(ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
    }

    /// <summary>Registers a typed, execution-local artifact for a later analyzer in the same pipeline run.</summary>
    internal void RegisterArtifact<TArtifact>(string key, TArtifact artifact)
        where TArtifact : class
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(artifact);

        if (!_executionArtifacts.TryAdd(key, artifact))
            throw new InvalidOperationException($"An execution artifact is already registered for key '{key}'.");
    }

    /// <summary>Retrieves a typed artifact produced earlier in the same pipeline run.</summary>
    internal bool TryGetArtifact<TArtifact>(string key, out TArtifact? artifact)
        where TArtifact : class
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        if (_executionArtifacts.TryGetValue(key, out var value) && value is TArtifact typedArtifact)
        {
            artifact = typedArtifact;
            return true;
        }

        artifact = null;
        return false;
    }

    /// <summary>Creates and tracks a unique host-owned temporary artifact root.</summary>
    public string CreateArtifactRoot()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        var root = Path.GetFullPath(Directory.CreateTempSubdirectory("aegis-semantic-").FullName);
        if (!_artifactRoots.TryAdd(root, 0))
        {
            Directory.Delete(root, recursive: true);
            throw new InvalidOperationException("A duplicate semantic artifact root was allocated.");
        }

        return root;
    }

    /// <summary>
    /// Registers a completed compiler output only when it is contained by an
    /// artifact root created and owned by this execution context.
    /// </summary>
    public void RegisterCompilationOutput(
        string modulePath,
        bool isTestCode,
        string artifactRoot,
        string outputDirectory,
        string? variantName = null)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(modulePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(artifactRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);
        if (variantName is not null && string.IsNullOrWhiteSpace(variantName))
            throw new ArgumentException("A compilation variant name cannot be empty or whitespace.", nameof(variantName));

        var normalizedRoot = Path.GetFullPath(artifactRoot);
        var normalizedOutput = Path.GetFullPath(outputDirectory);
        if (!_artifactRoots.ContainsKey(normalizedRoot))
            throw new InvalidOperationException("The compiler artifact root is not owned by this execution context.");

        var relative = Path.GetRelativePath(normalizedRoot, normalizedOutput);
        if (Path.IsPathRooted(relative)
            || relative == "."
            || relative == ".."
            || relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
            || relative.StartsWith($"..{Path.AltDirectorySeparatorChar}", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The compiler output directory is outside its host-owned artifact root.");
        }

        if (!Directory.Exists(normalizedOutput)
            || (File.GetAttributes(normalizedOutput) & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidOperationException("The compiler output directory is missing or is a reparse point.");
        }

        var key = NormalizeModulePath(modulePath);
        var variantKey = NormalizeVariantName(variantName);
        var outputsByVariant = (isTestCode ? _testOutputs : _productionOutputs)
            .GetOrAdd(key, _ => new ConcurrentDictionary<string, string>(StringComparer.Ordinal));
        outputsByVariant[variantKey] = normalizedOutput;
    }

    /// <summary>
    /// Returns successful same-module and project-dependency compiler outputs
    /// suitable for the requested production/test scope.
    /// </summary>
    public IReadOnlyList<string> GetCompilationOutputs(string modulePath, bool includeTestCode) =>
        GetCompilationOutputs(modulePath, Array.Empty<string>(), Array.Empty<string>(), includeTestCode, null);

    /// <summary>
    /// Returns outputs for one exact build variant. Unqualified outputs are not
    /// used as fallbacks because doing so could leak binaries across variants.
    /// </summary>
    public IReadOnlyList<string> GetCompilationOutputs(
        string modulePath,
        bool includeTestCode,
        string? variantName) =>
        GetCompilationOutputs(
            modulePath,
            Array.Empty<string>(),
            Array.Empty<string>(),
            includeTestCode,
            variantName);

    /// <summary>
    /// Returns this module's outputs and the outputs of its explicit project
    /// dependencies. Test outputs are included only for test-scoped dependencies.
    /// </summary>
    public IReadOnlyList<string> GetCompilationOutputs(
        string modulePath,
        IReadOnlyCollection<string> productionDependencyPaths,
        IReadOnlyCollection<string> testDependencyPaths,
        bool includeTestCode) =>
        GetCompilationOutputs(modulePath, productionDependencyPaths, testDependencyPaths, includeTestCode, null);

    /// <summary>
    /// Returns outputs for the requested variant and explicit project dependencies.
    /// Variant identity is exact; a missing variant output is never replaced by
    /// another variant's output or by an unqualified output.
    /// </summary>
    public IReadOnlyList<string> GetCompilationOutputs(
        string modulePath,
        IReadOnlyCollection<string> productionDependencyPaths,
        IReadOnlyCollection<string> testDependencyPaths,
        bool includeTestCode,
        string? variantName)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(modulePath);
        ArgumentNullException.ThrowIfNull(productionDependencyPaths);
        ArgumentNullException.ThrowIfNull(testDependencyPaths);

        var variantKey = NormalizeVariantName(variantName);

        // Classpath order is meaningful (for example, when duplicate binary
        // names exist). Preserve the explicit dependency traversal order.
        var outputs = new List<string>();
        var seenOutputs = new HashSet<string>(PathComparer);
        AddOutput(_productionOutputs, modulePath, variantKey, outputs, seenOutputs);

        foreach (var dependencyPath in productionDependencyPaths)
            AddOutput(_productionOutputs, dependencyPath, variantKey, outputs, seenOutputs);

        if (includeTestCode)
        {
            AddOutput(_testOutputs, modulePath, variantKey, outputs, seenOutputs);
            foreach (var dependencyPath in testDependencyPaths)
            {
                AddOutput(_productionOutputs, dependencyPath, variantKey, outputs, seenOutputs);
                AddOutput(_testOutputs, dependencyPath, variantKey, outputs, seenOutputs);
            }
        }

        return outputs;
    }

    private static void AddOutput(
        ConcurrentDictionary<string, ConcurrentDictionary<string, string>> outputsByModule,
        string modulePath,
        string variantKey,
        ICollection<string> outputs,
        ISet<string> seenOutputs)
    {
        if (string.IsNullOrWhiteSpace(modulePath))
            return;

        if (outputsByModule.TryGetValue(NormalizeModulePath(modulePath), out var outputsByVariant)
            && outputsByVariant.TryGetValue(variantKey, out var output)
            && seenOutputs.Add(output))
        {
            outputs.Add(output);
        }
    }

    private static string NormalizeVariantName(string? variantName) =>
        variantName?.Trim() ?? string.Empty;

    private static string NormalizeModulePath(string modulePath) =>
        Path.GetFullPath(modulePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return ValueTask.CompletedTask;

        foreach (var root in _artifactRoots.Keys.OrderByDescending(path => path.Length))
        {
            try
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, recursive: true);
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(
                    exception,
                    "Could not clean semantic compiler artifact directory {ArtifactRoot}.",
                    root);
            }
        }

        _artifactRoots.Clear();
        _executionArtifacts.Clear();
        _productionOutputs.Clear();
        _testOutputs.Clear();
        return ValueTask.CompletedTask;
    }

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
}
