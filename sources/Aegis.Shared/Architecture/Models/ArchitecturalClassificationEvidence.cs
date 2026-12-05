using Aegis.Shared.Architecture.Enums;

namespace Aegis.Shared.Architecture.Models;

/// <summary>
/// One semantic declaration occurrence retained as classification evidence.
/// The occurrence remains authoritative for declaration identity, run status,
/// resolution status and provider provenance.
/// </summary>
public sealed record ArchitecturalClassificationEvidence(
    string EvidenceId,
    string? CodeComponentId,
    SemanticSymbolOccurrence Occurrence)
{
    public int RunIndex => Occurrence.RunIndex;

    public int SymbolIndex => Occurrence.SymbolIndex;

    public SemanticAnalysisStatus RunStatus => Occurrence.Run.Status;

    public SemanticEvidenceResolutionStatus ResolutionStatus =>
        Occurrence.Symbol.EvidenceResolutionStatus;
}
