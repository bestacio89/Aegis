namespace Aegis.Shared.Architecture.Enums;

/// <summary>
/// Describes the evidence state of an individual declaration. This is separate
/// from the completion status of the semantic-analysis run.
/// </summary>
public enum SemanticEvidenceResolutionStatus
{
    /// <summary>The provider did not produce enough evidence to classify the declaration.</summary>
    Unavailable = 0,

    /// <summary>A declaration was identified in source, without establishing semantic binding.</summary>
    Declared = 1,

    /// <summary>A language-native analysis observed a construct but could not establish a unique declaration identity.</summary>
    Observed = 2,

    /// <summary>The provider established a unique semantic declaration identity.</summary>
    Resolved = 3,

    /// <summary>Multiple candidate declarations remain and no unique identity can be selected.</summary>
    Ambiguous = 4
}
