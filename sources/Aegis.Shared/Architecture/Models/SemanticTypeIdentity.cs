using Aegis.Shared.Architecture.Enums;

namespace Aegis.Shared.Architecture.Models;

/// <summary>
/// Provider-neutral structural identity for a type used by a semantic relationship.
/// Definition names are language-level qualified names, not provider display strings.
/// Type parameters use an opaque, provider-generated symbol identity.
/// </summary>
public sealed record SemanticTypeIdentity
{
    public SemanticTypeIdentityKind Kind { get; init; } = SemanticTypeIdentityKind.Unknown;

    /// <summary>Qualified definition name for named types, or source name for type parameters.</summary>
    public string? DefinitionName { get; init; }

    /// <summary>Generic arity declared by the named type definition.</summary>
    public int GenericArity { get; init; }

    /// <summary>Recursively resolved generic arguments or element/pointee type.</summary>
    public IReadOnlyList<SemanticTypeIdentity> TypeArguments { get; init; } =
        Array.Empty<SemanticTypeIdentity>();

    /// <summary>Opaque identity for a type parameter, scoped by its semantic provider.</summary>
    public string? SymbolIdentity { get; init; }

    /// <summary>Array rank for array identities; zero for other kinds.</summary>
    public int ArrayRank { get; init; }

    /// <summary>
    /// Resolution state for this type identity. A resolved outer type with any
    /// unresolved argument is represented as unavailable rather than partially guessed.
    /// </summary>
    public SemanticEvidenceResolutionStatus ResolutionStatus { get; init; } =
        SemanticEvidenceResolutionStatus.Unavailable;
}
