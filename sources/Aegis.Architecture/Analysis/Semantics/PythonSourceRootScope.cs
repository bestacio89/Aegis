namespace Aegis.Architecture.Analysis.Semantics;

/// <summary>
/// Internal source-root evidence retained for Python import identity derivation.
/// Paths are normalized absolute paths validated by host-side discovery.
/// </summary>
public sealed record PythonSourceRootScope
{
    public required string Path { get; init; }

    /// <summary>Production, Test, Generated, or Unknown; kept provider-internal.</summary>
    public required string Ownership { get; init; }

    /// <summary>Declared source-root origin or the explicit Convention fallback.</summary>
    public required string Origin { get; init; }
}
