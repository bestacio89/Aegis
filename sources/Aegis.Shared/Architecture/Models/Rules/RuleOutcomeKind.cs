namespace Aegis.Shared.Architecture.Models.Rules;

/// <summary>Defines how a rule result participates in governance and compliance scoring.</summary>
public enum RuleOutcomeKind
{
    /// <summary>A threshold comparison that can pass or produce a compliance violation.</summary>
    Compliance,

    /// <summary>An advisory assessment that may recommend action but cannot create a compliance violation.</summary>
    Recommendation
}
