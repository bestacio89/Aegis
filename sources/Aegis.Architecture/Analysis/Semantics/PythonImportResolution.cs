using Aegis.Shared.Architecture.Enums;

namespace Aegis.Architecture.Analysis.Semantics;

internal sealed record PythonImportResolution
{
    public required PythonImportFact Import { get; init; }
    public string? SourceModuleName { get; init; }
    public string? TargetModuleName { get; init; }
    public required SemanticResolutionStatus Status { get; init; }
    public required SemanticEvidenceResolutionStatus EvidenceStatus { get; init; }
    public IReadOnlyList<PythonModuleCandidate> TargetModules { get; init; } = [];
    public IReadOnlyList<PythonDeclarationFact> TargetDeclarations { get; init; } = [];
    public string? UnresolvedTarget { get; init; }
}
