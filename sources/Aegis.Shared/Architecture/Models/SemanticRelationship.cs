using Aegis.Shared.Architecture.Enums;

namespace Aegis.Shared.Architecture.Models;

/// <summary>
/// A semantic relationship between declarations. Unresolved observations retain
/// their target description without fabricating a target symbol identity.
/// </summary>
public sealed class SemanticRelationship
{
    public string Id { get; init; } = string.Empty;

    public string SourceSymbolId { get; init; } = string.Empty;

    public string? TargetSymbolId { get; init; }

    /// <summary>
    /// Candidate target declarations reported by the compiler when no unique target
    /// can be selected. Candidate identities never imply successful resolution.
    /// </summary>
    public List<string> CandidateTargetSymbolIds { get; init; } = [];

    /// <summary>Static receiver declaration identity of an invocation, when resolved.</summary>
    public string? ReceiverTypeSymbolId { get; init; }

    /// <summary>
    /// Structural type identity of a type target, when the provider resolves it.
    /// This preserves generic construction independently of provider display syntax.
    /// </summary>
    public SemanticTypeIdentity? TargetTypeIdentity { get; init; }

    /// <summary>
    /// Structural static receiver type identity of an invocation, when resolved.
    /// </summary>
    public SemanticTypeIdentity? ReceiverTypeIdentity { get; init; }

    public string? UnresolvedTarget { get; init; }

    public SemanticRelationshipKind Kind { get; init; }

    public SemanticResolutionStatus ResolutionStatus { get; init; }

    public bool IsTestCode { get; init; }

    public List<SemanticEvidenceProvenance> Provenance { get; init; } = [];
}
