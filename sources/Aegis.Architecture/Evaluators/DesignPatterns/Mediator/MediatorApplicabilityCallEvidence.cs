using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// One compiler/provider-resolved call-site occurrence connecting a source
/// method to a method owned by another logical architectural component.
/// </summary>
public sealed record MediatorApplicabilityCallEvidence(
    SemanticRelationshipEvidence Evidence,
    SemanticSymbolIdentity SourceIdentity,
    SemanticSymbolIdentity TargetIdentity,
    IReadOnlyList<SemanticEvidenceProvenance> Provenance);
