using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Analysis.Classification;

/// <summary>
/// Snapshot-scoped C# evidence aggregated for one language-level code container.
/// Raw observations are retained separately from evidence eligible for positive
/// architectural claims.
/// </summary>
public sealed record CSharpArchitecturalEvidenceSet
{
    public string CodeComponentId { get; init; } = string.Empty;

    public CSharpProjectOwnershipStatus ProjectOwnershipStatus { get; init; }

    /// <summary>Canonical .csproj path, populated only for unique ownership.</summary>
    public string? ProjectPath { get; init; }

    /// <summary>Whether the canonical project snapshot has complete declaration coverage.</summary>
    public bool ProjectConfigurationComplete { get; init; }

    /// <summary>All declaration occurrences associated with this code container.</summary>
    public IReadOnlyList<ArchitecturalClassificationEvidence> Declarations { get; init; } =
        Array.Empty<ArchitecturalClassificationEvidence>();

    /// <summary>Declarations eligible to support positive claims.</summary>
    public IReadOnlyList<ArchitecturalClassificationEvidence> ResolvedDeclarations { get; init; } =
        Array.Empty<ArchitecturalClassificationEvidence>();

    /// <summary>All relationship observations originating in this code container.</summary>
    public IReadOnlyList<SemanticRelationshipEvidence> Relationships { get; init; } =
        Array.Empty<SemanticRelationshipEvidence>();

    /// <summary>Relationships with completed runs and uniquely resolved endpoints.</summary>
    public IReadOnlyList<SemanticRelationshipEvidence> ResolvedRelationships { get; init; } =
        Array.Empty<SemanticRelationshipEvidence>();

    /// <summary>Typed references to eligible evidence, without copying evidence payloads.</summary>
    public IReadOnlyList<ArchitecturalClassificationEvidenceReference> EvidenceReferences { get; init; } =
        Array.Empty<ArchitecturalClassificationEvidenceReference>();

    /// <summary>True only when every semantic run for the uniquely owned project completed without skipped files.</summary>
    public bool SemanticCoverageComplete { get; init; }
}
