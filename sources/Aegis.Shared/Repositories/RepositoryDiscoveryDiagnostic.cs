namespace Aegis.Shared.Repositories;

/// <summary>Diagnostic produced while inspecting a configured repository root.</summary>
public sealed record RepositoryDiscoveryDiagnostic(
    string Code,
    string Message,
    string Path);
