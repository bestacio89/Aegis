using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Analysis.Classification;

/// <summary>
/// Applies deterministic, evidence-backed primary-responsibility rules to one
/// canonically owned C# project. It never infers responsibility from names,
/// package presence, or unresolved observations.
/// </summary>
public static class CSharpPrimaryResponsibilityClassifier
{
    private const double ApiConfidence = 0.90;
    private const double ClientConfidence = 0.90;
    private const double InfrastructureConfidence = 0.85;

    public static ArchitecturalClassificationClaim? Infer(CSharpArchitecturalEvidenceSet evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);

        if (evidence.ProjectOwnershipStatus != CSharpProjectOwnershipStatus.Resolved
            || string.IsNullOrWhiteSpace(evidence.ProjectPath)
            || !evidence.SemanticCoverageComplete)
        {
            return null;
        }

        var eligible = evidence.EvidenceReferences
            .Where(reference => !string.IsNullOrWhiteSpace(reference.EvidenceId))
            .Where(reference => reference.Kind is
                ArchitecturalClassificationEvidenceKind.ApiEndpoint
                or ArchitecturalClassificationEvidenceKind.ApiClientRequest
                or ArchitecturalClassificationEvidenceKind.DataAccess)
            .Distinct()
            .OrderBy(reference => reference.Kind)
            .ThenBy(reference => reference.EvidenceId, StringComparer.Ordinal)
            .ToArray();

        var responsibilityGroups = eligible
            .GroupBy(reference => reference.Kind)
            .ToArray();

        if (responsibilityGroups.Length != 1)
            return null;

        var group = responsibilityGroups[0];
        var (value, ruleId, confidence, explanation) = group.Key switch
        {
            ArchitecturalClassificationEvidenceKind.ApiEndpoint =>
                ("Api", "csharp.primary.api-endpoint", ApiConfidence,
                    "Resolved server endpoint declarations establish an API-facing project responsibility."),
            ArchitecturalClassificationEvidenceKind.ApiClientRequest =>
                ("Client", "csharp.primary.api-client-request", ClientConfidence,
                    "Resolved outbound HTTP request declarations establish a client-facing project responsibility."),
            ArchitecturalClassificationEvidenceKind.DataAccess =>
                ("Infrastructure", "csharp.primary.data-access", InfrastructureConfidence,
                    "Resolved data-access observations establish an infrastructure responsibility."),
            _ => (string.Empty, string.Empty, 0d, string.Empty)
        };

        if (string.IsNullOrEmpty(value))
            return null;

        return new ArchitecturalClassificationClaim
        {
            Value = value,
            RuleId = ruleId,
            Confidence = confidence,
            Explanation = explanation,
            EvidenceReferences = group.ToList()
        };
    }

    public static bool HasConflictingPrimaryEvidence(CSharpArchitecturalEvidenceSet evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);

        return evidence.EvidenceReferences
            .Where(reference => reference.Kind is
                ArchitecturalClassificationEvidenceKind.ApiEndpoint
                or ArchitecturalClassificationEvidenceKind.ApiClientRequest
                or ArchitecturalClassificationEvidenceKind.DataAccess)
            .Select(reference => reference.Kind)
            .Distinct()
            .Skip(1)
            .Any();
    }
}
