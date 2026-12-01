using System.Text.Json;
using Aegis.Architecture.Evaluators;
using Aegis.Architecture.Evaluators.DesignPatterns.Mediator;
using Aegis.Shared.Architecture.Models;
using Franz.Common.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aegis.Architecture.Evaluators.DesignPatterns;

/// <summary>
/// Produces the project-scoped MEDI001 candidate measurement from the
/// provider-neutral semantic applicability projection.
/// </summary>
public sealed class MediatorApplicabilityEvidenceEvaluator
    : BaseArchitectureEvaluator, IScopedDependency
{
    public MediatorApplicabilityEvidenceEvaluator(
        ILogger<MediatorApplicabilityEvidenceEvaluator> logger)
        : base(logger)
    {
    }

    public override string Name => "MediatorApplicabilityEvidenceEvaluator";

    public override string[] SupportedLanguages =>
    [
        "C#",
        "Java",
        "Kotlin",
        "Python",
        "TypeScript",
        "JavaScript"
    ];

    public override string[] SupportedFrameworks => ["LanguageAgnostic"];

    protected override async Task<IEnumerable<ArchitectureEvaluatorResult>> EvaluateCoreAsync(
        string projectPath,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        await Task.CompletedTask.ConfigureAwait(false);

        if (Context is null)
            return [];

        var projection = MediatorApplicabilityCandidateProjectionBuilder.Build(Context);
        var isComplete = projection.IsComplete;
        var result = new ArchitectureEvaluatorResult(
            Name,
            string.IsNullOrWhiteSpace(Context.ProjectName)
                ? Path.GetFullPath(projectPath)
                : Context.ProjectName)
        {
            ProjectName = Context.ProjectName,
            Category = "MediatorApplicabilityEvidence",
            RelatedPattern = "Mediator",
            Summary = isComplete
                ? $"Projected {projection.Candidates.Count} evidence-backed source-level coordination candidate(s). These are advisory review candidates, not proof that Mediator is the correct remedy."
                : "MEDI001 candidate projection is incomplete. Candidate evidence is retained for diagnosis, but no project-wide candidate count is emitted.",
            Metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [EvaluationScopeMetadataKey] = ProjectScope,
                ["ProjectionStatus"] = projection.Status.ToString(),
                ["AnalysisComplete"] = isComplete.ToString().ToLowerInvariant(),
                ["AnalysisStatus"] = isComplete ? "Complete" : "Incomplete",
                ["SemanticEvidenceLevel"] = "Resolved",
                ["RuntimeExecutionEstablished"] = bool.FalseString,
                ["CandidateProjectionReason"] = CreateProjectionReason(projection),
                ["CandidateEvidence"] = JsonSerializer.Serialize(projection.Candidates),
                ["CandidateProjectionDiagnostics"] = JsonSerializer.Serialize(projection.Diagnostics)
            }
        };

        if (isComplete && projection.CandidateCount is int candidateCount)
        {
            result.Metrics["MediatorApplicabilityCandidateCount"] = candidateCount;
            result.Metadata["MetricUnit.MediatorApplicabilityCandidateCount"] =
                "DistinctProductionSourceMethodCoordinationCandidateCount";
            result.Metadata["Evidence.MediatorApplicabilityCandidateCount"] =
                "Completed production semantic projection of compiler-resolved source-method coordination candidates.";
            result.Metadata["EvidenceScope.MediatorApplicabilityCandidateCount"] = ProjectScope;
            result.Metadata["MetricStatus.MediatorApplicabilityCandidateCount"] = "Complete";
        }
        else
        {
            result.Metadata["MetricStatus.MediatorApplicabilityCandidateCount"] =
                "InsufficientEvidence";
        }

        return [result];
    }

    private static string CreateProjectionReason(
        MediatorApplicabilityCandidateProjection projection)
    {
        if (projection.IsComplete)
        {
            return projection.CandidateCount == 0
                ? "The declared production semantic scopes were completely analyzed and no qualifying coordination candidates were observed."
                : $"The complete projection contains {projection.CandidateCount} qualifying coordination candidate(s).";
        }

        return projection.Diagnostics.Count == 0
            ? "The candidate projection is incomplete; no project-wide candidate count can be established."
            : string.Join(" ", projection.Diagnostics.Select(diagnostic => diagnostic.Message));
    }
}
