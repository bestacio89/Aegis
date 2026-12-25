namespace Aegis.Architecture.Analysis.Semantics;

/// <summary>
/// One statically discovered Python import candidate. Namespace packages retain
/// all contributing portions in one candidate; regular packages and modules
/// retain separate candidates so unresolved root precedence is never guessed.
/// </summary>
internal sealed record PythonModuleCandidate
{
    internal enum CandidateKind
    {
        Module,
        RegularPackage,
        NamespacePackage
    }

    public required string ModuleName { get; init; }

    public required CandidateKind Kind { get; init; }

    public required IReadOnlyList<Location> Locations { get; init; }

    internal sealed record Location(
        string SourceRootPath,
        string Path,
        string Ownership,
        string Origin,
        string? SourceFilePath,
        bool IsPackageInitializer);
}
