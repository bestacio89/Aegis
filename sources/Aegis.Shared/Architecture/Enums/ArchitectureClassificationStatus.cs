namespace Aegis.Shared.Architecture.Enums;

/// <summary>
/// Describes the semantic outcome of classifying a code container or an aggregate
/// of code containers. Provenance remains represented by ArchitectureClassificationSource.
/// </summary>
public enum ArchitectureClassificationStatus
{
    Unknown,
    Classified,
    Mixed,
    Conflicting
}
