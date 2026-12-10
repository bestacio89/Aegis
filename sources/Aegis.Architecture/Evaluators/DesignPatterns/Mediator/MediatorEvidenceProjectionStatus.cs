namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// Describes the completeness of projecting resolved mediator call observations
/// onto source files. It does not describe runtime dispatch or execution.
/// </summary>
public enum MediatorEvidenceProjectionStatus
{
    Complete = 0,
    NoCallEvidence = 1,
    NotApplicable = 2,
    Incomplete = 3,
    Ambiguous = 4
}
