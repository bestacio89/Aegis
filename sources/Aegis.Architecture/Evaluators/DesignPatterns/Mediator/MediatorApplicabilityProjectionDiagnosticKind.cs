namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// Typed reasons why a project-wide Mediator applicability assessment may be
/// incomplete. Diagnostics preserve the affected semantic occurrence where known.
/// </summary>
public enum MediatorApplicabilityProjectionDiagnosticKind
{
    NoSemanticRuns,
    NoProductionSourceRootInventory,
    ProductionSourceRootLanguageUnknown,
    MissingProductionSemanticRun,
    MultipleProductionSemanticRuns,
    SemanticRunNotCompleted,
    SemanticRunSkippedFiles,
    UnresolvedSourceEndpoint,
    AmbiguousSourceEndpoint,
    UnresolvedTargetEndpoint,
    AmbiguousTargetEndpoint,
    UnresolvedSourceOwnership,
    UnresolvedTargetOwnership,
    MissingCallSiteProvenance,
    MissingSemanticSymbolIdentity,
    CrossRunCandidateOverlap
}
