namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// One coverage or attribution diagnostic emitted by the candidate projection.
/// Run and relationship indexes are snapshot-scoped occurrence references.
/// </summary>
public sealed record MediatorApplicabilityProjectionDiagnostic(
    MediatorApplicabilityProjectionDiagnosticKind Kind,
    string Message,
    int? RunIndex = null,
    int? RelationshipIndex = null,
    string? ProjectPath = null,
    string? Language = null);
