namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// Describes whether all declared production semantic scopes and candidate
/// attribution evidence are sufficient for a project-wide candidate count.
/// </summary>
public enum MediatorApplicabilityProjectionStatus
{
    Complete,
    Incomplete
}
