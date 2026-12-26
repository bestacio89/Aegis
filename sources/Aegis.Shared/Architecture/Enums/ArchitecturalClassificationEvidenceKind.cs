namespace Aegis.Shared.Architecture.Enums;

/// <summary>
/// Identifies the registry or evidence source that owns a classification
/// evidence identifier. Identifiers are meaningful only within their source
/// and the current architecture snapshot.
/// </summary>
public enum ArchitecturalClassificationEvidenceKind
{
    Declaration = 0,
    Relationship = 1,
    ProjectConfiguration = 2,
    ApiEndpoint = 3,
    ApiClientRequest = 4,
    Registration = 5,
    MessageIntegration = 6,
    DataAccess = 7
}
