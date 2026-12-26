namespace Aegis.Architecture.Analysis.Classification;

/// <summary>
/// Describes whether a C# code container can be joined to exactly one
/// canonical project-file identity.
/// </summary>
public enum CSharpProjectOwnershipStatus
{
    Unavailable = 0,
    Resolved = 1,
    Ambiguous = 2
}
