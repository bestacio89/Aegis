using Aegis.Shared.Architecture.Enums;

namespace Aegis.Shared.Architecture.Models;

/// <summary>
/// A typed reference to evidence owned by a snapshot-scoped evidence source.
/// The referenced evidence remains authoritative; this value does not copy it.
/// </summary>
public sealed record ArchitecturalClassificationEvidenceReference(
    ArchitecturalClassificationEvidenceKind Kind,
    string EvidenceId);
