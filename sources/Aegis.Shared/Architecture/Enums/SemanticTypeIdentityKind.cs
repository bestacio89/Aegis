namespace Aegis.Shared.Architecture.Enums;

/// <summary>Structural category of a provider-neutral semantic type identity.</summary>
public enum SemanticTypeIdentityKind
{
    Unknown = 0,
    NamedType = 1,
    TypeParameter = 2,
    Array = 3,
    Pointer = 4,
    Dynamic = 5
}
