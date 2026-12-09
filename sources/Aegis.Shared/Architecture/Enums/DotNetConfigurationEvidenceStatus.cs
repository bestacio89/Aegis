namespace Aegis.Shared.Architecture.Enums;

/// <summary>
/// Describes how a .NET project configuration value is supported by evidence.
/// These states are intentionally not interchangeable.
/// </summary>
public enum DotNetConfigurationEvidenceStatus
{
    Declared,
    Resolved,
    Observed,
    Unavailable
}
