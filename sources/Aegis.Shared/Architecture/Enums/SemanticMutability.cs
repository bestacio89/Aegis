namespace Aegis.Shared.Architecture.Enums;

/// <summary>
/// Describes the mutability semantics of a declaration. Read-only binding,
/// immutable values, and constants are distinct states.
/// </summary>
public enum SemanticMutability
{
    /// <summary>The declaration's value or state can be mutated.</summary>
    Mutable = 0,

    /// <summary>The declared value is immutable, not merely non-reassignable.</summary>
    Immutable = 1,

    /// <summary>The binding cannot be reassigned, but the referenced value may remain mutable.</summary>
    ReadOnly = 2,

    /// <summary>The declaration denotes a language-level constant.</summary>
    Constant = 3,

    /// <summary>The provider cannot establish mutability semantics.</summary>
    Unknown = 4,

    /// <summary>Mutability does not apply to this declaration role.</summary>
    NotApplicable = 5
}
