namespace Aegis.Shared.Architecture.Enums;

/// <summary>
/// Normalized effective accessibility of a declaration. Native visibility
/// syntax remains available separately on <see cref="Models.SemanticSymbol.Visibility"/>.
/// </summary>
public enum SemanticAccessibility
{
    /// <summary>The provider established that the declaration is publicly accessible.</summary>
    Public = 0,

    /// <summary>The declaration is accessible to derived or inheriting scopes.</summary>
    Protected = 1,

    /// <summary>The declaration is restricted to the declaring compilation or assembly.</summary>
    Internal = 2,

    /// <summary>The declaration is restricted to the declaring package.</summary>
    Package = 3,

    /// <summary>The declaration is restricted to the declaring language module.</summary>
    Module = 4,

    /// <summary>The declaration is restricted to the declaring source file.</summary>
    File = 5,

    /// <summary>The declaration is accessible only within its declaring scope.</summary>
    Private = 6,

    /// <summary>The native access rule combines scopes that do not map to one normalized category.</summary>
    Restricted = 7,

    /// <summary>The provider cannot establish effective accessibility.</summary>
    Unknown = 8,

    /// <summary>Accessibility does not apply to this declaration role.</summary>
    NotApplicable = 9
}
