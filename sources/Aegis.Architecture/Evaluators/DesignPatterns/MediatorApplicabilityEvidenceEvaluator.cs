using System.Globalization;
using System.Text.Json;
using Aegis.Architecture.Evaluators;
using Aegis.Architecture.Evaluators.DesignPatterns.Mediator;
using Aegis.Shared.Architecture.Models;
using Aegis.Shared.Architecture.Models.Policies;
using Aegis.Shared.Architecture.Models.Policies.Architecture;
using Franz.Common.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Aegis.Architecture.Evaluators.DesignPatterns;

/// <summary>
/// Produces the project-scoped MEDI001 candidate measurement from the
/// provider-neutral semantic applicability projection.
/// </summary>
public sealed class MediatorApplicabilityEvidenceEvaluator
    : BaseArchitectureEvaluator, IScopedDependency
{
    private double _minimumSemanticScopeCoverage = 0.90;
    private double _minimumCallEdgeCoverage = 0.90;
    public MediatorApplicabilityEvidenceEvaluator(
        ILogger<MediatorApplicabilityEvidenceEvaluator> logger)
        : this(logger, Options.Create(new AegisArchitecturePolicy()))
    {
    }

    public MediatorApplicabilityEvidenceEvaluator(
        ILogger<MediatorApplicabilityEvidenceEvaluator> logger,
        IOptions<AegisArchitecturePolicy> policyOptions)
        : base(logger)
    {
        ArgumentNullException.ThrowIfNull(policyOptions);
        ConfigureCoverageThresholds(policyOptions.Value.Architecture.DesignPatterns);
    }

    public override string Name => "MediatorApplicabilityEvidenceEvaluator";

    public override void ApplyPolicy(AegisArchitecturePolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        base.ApplyPolicy(policy);

        ConfigureCoverageThresholds(policy.Architecture.DesignPatterns);
    }

    private void ConfigureCoverageThresholds(DesignPatternPolicy designPatterns)
    {
        ArgumentNullException.ThrowIfNull(designPatterns);
        ValidateCoverageThreshold(
            designPatterns.MinimumMediatorSemanticScopeCoverage,
            nameof(designPatterns.MinimumMediatorSemanticScopeCoverage));
        ValidateCoverageThreshold(
            designPatterns.MinimumMediatorCallEdgeCoverage,
            nameof(designPatterns.MinimumMediatorCallEdgeCoverage));

        _minimumSemanticScopeCoverage = designPatterns.MinimumMediatorSemanticScopeCoverage;
        _minimumCallEdgeCoverage = designPatterns.MinimumMediatorCallEdgeCoverage;
    }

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
        var coverage = projection.Coverage;
        var isCoverageSufficient = coverage.MeetsMinimumCoverage(
            _minimumSemanticScopeCoverage,
            _minimumCallEdgeCoverage);
        var isComplete = projection.IsComplete;
        var candidateCount = projection.ObservedCandidateCount;
        var result = new ArchitectureEvaluatorResult(
            Name,
            string.IsNullOrWhiteSpace(Context.ProjectName)
                ? Path.GetFullPath(projectPath)
                : Context.ProjectName)
        {
            ProjectName = Context.ProjectName,
            Category = "MediatorApplicabilityEvidence",
            RelatedPattern = "Mediator",
            Summary = isCoverageSufficient
                ? $"Projected {candidateCount} evidence-backed source-level coordination candidate(s) with accepted coverage. These are advisory review candidates, not proof that Mediator is the correct remedy."
                : "MEDI001 candidate projection did not meet the configured semantic coverage minimums. Candidate evidence is retained for diagnosis, but no project-wide candidate count is emitted.",
            Metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [EvaluationScopeMetadataKey] = ProjectScope,
                ["ProjectionStatus"] = projection.Status.ToString(),
                ["AnalysisComplete"] = isCoverageSufficient.ToString().ToLowerInvariant(),
                ["AnalysisStatus"] = isCoverageSufficient
                    ? isComplete ? "Complete" : "CoverageAccepted"
                    : "Incomplete",
                ["SemanticEvidenceLevel"] = "Resolved",
                ["RuntimeExecutionEstablished"] = bool.FalseString,
                ["CandidateProjectionReason"] = CreateProjectionReason(projection, isCoverageSufficient),
                ["CandidateEvidence"] = JsonSerializer.Serialize(projection.Candidates),
                ["CandidateProjectionDiagnostics"] = JsonSerializer.Serialize(projection.Diagnostics),
                ["Coverage.DeclaredProductionScopeCount"] = coverage.DeclaredProductionScopeCount.ToString(CultureInfo.InvariantCulture),
                ["Coverage.CompletedProductionScopeCount"] = coverage.CompletedProductionScopeCount.ToString(CultureInfo.InvariantCulture),
                ["Coverage.ObservedProductionCallEdgeCount"] = coverage.ObservedProductionCallEdgeCount.ToString(CultureInfo.InvariantCulture),
                ["Coverage.ResolvedProductionCallEdgeCount"] = coverage.ResolvedProductionCallEdgeCount.ToString(CultureInfo.InvariantCulture),
                ["Coverage.UnresolvedProductionCallEdgeCount"] = coverage.UnresolvedProductionCallEdgeCount.ToString(CultureInfo.InvariantCulture),
                ["Coverage.ExcludedTestCallEdgeCount"] = coverage.ExcludedTestCallEdgeCount.ToString(CultureInfo.InvariantCulture),
                ["Coverage.ExcludedNonProjectCallEdgeCount"] = coverage.ExcludedNonProjectCallEdgeCount.ToString(CultureInfo.InvariantCulture),
                ["Coverage.SemanticScopeRatio"] = FormatCoverage(coverage.SemanticScopeCoverageRatio),
                ["Coverage.ProductionCallEdgeRatio"] = FormatCoverage(coverage.ProductionCallEdgeCoverageRatio),
                ["Coverage.MinimumSemanticScopeRatio"] = FormatCoverage(_minimumSemanticScopeCoverage),
                ["Coverage.MinimumProductionCallEdgeRatio"] = FormatCoverage(_minimumCallEdgeCoverage),
                ["Coverage.Sufficient"] = isCoverageSufficient.ToString().ToLowerInvariant()
            }
        };

        if (isCoverageSufficient)
        {
            result.Metrics["MediatorApplicabilityCandidateCount"] = candidateCount;
            result.Metadata["MetricUnit.MediatorApplicabilityCandidateCount"] =
                "DistinctProductionSourceMethodCoordinationCandidateCount";
            result.Metadata["Evidence.MediatorApplicabilityCandidateCount"] =
                "Production semantic projection meeting configured scope and call-edge coverage minimums; candidates retain compiler-resolved ownership evidence.";
            result.Metadata["EvidenceScope.MediatorApplicabilityCandidateCount"] = ProjectScope;
            result.Metadata["MetricStatus.MediatorApplicabilityCandidateCount"] = isComplete
                ? "Complete"
                : "CoverageAccepted";
        }
        else
        {
            result.Metadata["MetricStatus.MediatorApplicabilityCandidateCount"] =
                "InsufficientEvidence";
        }

        return [result];
    }

    private static void ValidateCoverageThreshold(double value, string parameterName)
    {
        if (!double.IsFinite(value) || value is < 0 or > 1)
            throw new ArgumentOutOfRangeException(parameterName, value, "Coverage thresholds must be finite values in [0, 1].");
    }

    private static string FormatCoverage(double? value) =>
        value?.ToString("P2", CultureInfo.InvariantCulture) ?? "Unavailable";

    private static string CreateProjectionReason(
        MediatorApplicabilityCandidateProjection projection,
        bool isCoverageSufficient)
    {
        if (projection.IsComplete && isCoverageSufficient)
        {
            return projection.CandidateCount == 0
                ? "The declared production semantic scopes were completely analyzed and no qualifying coordination candidates were observed."
                : $"The complete projection contains {projection.CandidateCount} qualifying coordination candidate(s).";
        }

        return $"Coverage: semantic scopes {FormatCoverage(projection.Coverage.SemanticScopeCoverageRatio)}, " +
            $"production call edges {FormatCoverage(projection.Coverage.ProductionCallEdgeCoverageRatio)}. " +
            (projection.Diagnostics.Count == 0
                ? "The candidate projection is incomplete."
                : string.Join(" ", projection.Diagnostics.Select(diagnostic => diagnostic.Message)));
    }
}
