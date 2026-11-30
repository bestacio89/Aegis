namespace Aegis.Shared.Architecture.Enums;

/// <summary>
/// Describes the language-native association between documentation syntax and
/// one semantic declaration. Absence of evidence is not equivalent to undocumented.
/// </summary>
public enum SemanticDocumentationAssociationStatus
{
    /// <summary>The provider could not establish documentation association.</summary>
    Unavailable = 0,

    /// <summary>Documentation syntax is associated with the declaration.</summary>
    Documented = 1,

    /// <summary>A complete syntax pass established that no documentation is associated.</summary>
    Undocumented = 2,

    /// <summary>Multiple documentation associations remain and cannot be selected uniquely.</summary>
    Ambiguous = 3
}
