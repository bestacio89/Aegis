namespace Aegis.Shared.Architecture.Enums;

/// <summary>
/// Describes the language-native association between documentation syntax and
/// one semantic declaration. Absence of evidence is not equivalent to undocumented.
/// </summary>
public enum SemanticDocumentationAssociationStatus
{
    Unavailable = 0,
    Documented = 1,
    Undocumented = 2,
    Ambiguous = 3
}
