using Aegis.Shared.Architecture.Enums;

namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// File-scoped projection of resolved mediator call-site observations.
/// Null counts mean that the category has no observed call sites or that
/// attribution was not reliable enough to publish a numeric observation count;
/// zero is never synthesized for absent evidence.
/// </summary>
public sealed record MediatorFileEvidenceProjection(
    string FilePath,
    ProjectSourceRootOwnership Ownership,
    int? ObservedDispatchCallCount,
    int? ObservedDirectHandlerCallCount,
    IReadOnlyList<string> DispatchEvidenceIds,
    IReadOnlyList<string> DirectHandlerEvidenceIds,
    IReadOnlyList<int> EvidenceLines,
    int DuplicateObservationsCollapsed,
    bool DispatchAttributionAmbiguous,
    bool DirectHandlerAttributionAmbiguous);
