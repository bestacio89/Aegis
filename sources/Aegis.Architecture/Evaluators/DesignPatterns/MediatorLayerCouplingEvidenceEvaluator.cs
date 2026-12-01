using Aegis.Architecture.Evaluators.DesignPatterns.Mediator;
using Aegis.Shared.Architecture.Models;
using Franz.Common.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aegis.Architecture.Evaluators.DesignPatterns;

/// <summary>
/// Emits diagnostic-only project evidence for semantic dependencies crossing
/// logical architectural layers. MEDI001 remains unsupported until its metric,
/// applicability criteria, and thresholds are independently validated.
/// </summary>
public sealed class MediatorLayerCouplingEvidenceEvaluator
    : BaseArchitectureEvaluator, IScopedDependency
{
    public MediatorLayerCouplingEvidenceEvaluator(
        ILogger<MediatorLayerCouplingEvidenceEvaluator> logger)
        : base(logger)
    {
    }

    public override string Name => "MediatorLayerCouplingEvidenceEvaluator";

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

        var projection = MediatorLayerCouplingProjectionBuilder.Build(Context);
        var result = new ArchitectureEvaluatorResult(
            Name,
            Context.ProjectName.Length > 0
                ? Context.ProjectName
                : Path.GetFullPath(projectPath))
        {
            ProjectName = Context.ProjectName,
            Category = "MediatorLayerCouplingEvidence",
            RelatedPattern = "Mediator",
            Summary = projection.IsComplete
                ? "Completed projection of production semantic dependencies crossing logical architectural layers. These observations are not, by themselves, architectural violations or proof that mediator adoption is beneficial."
                : "Inter-layer dependency projection is incomplete. No aggregate measurement was emitted.",
            Metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [EvaluationScopeMetadataKey] = ProjectScope,
                ["ProjectionStatus"] = projection.Status.ToString(),
                ["AnalysisComplete"] = projection.IsComplete.ToString().ToLowerInvariant(),
                ["SemanticEvidenceLevel"] = "Observed",
                ["RuntimeExecutionEstablished"] = bool.FalseString,
                ["UnclassifiedDependencyCount"] = projection.UnclassifiedDependencyCount.ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                ["InterLayerDependencyEvidence"] = string.Join(
                    ";",
                    projection.Edges.SelectMany(edge =>
                        edge.ContributingRelationships.Select(reference =>
                            $"{reference.RunIndex}:{reference.RelationshipIndex}:{reference.RunId}:{reference.RelationshipId}")))
            }
        };

        if (projection.IsComplete)
        {
            result.Metrics["ObservedInterLayerDependencyCount"] =
                projection.InterLayerDependencyCount;
            result.Metrics["ObservedInterLayerRelationshipCount"] =
                projection.InterLayerRelationshipCount;
            result.Metadata["MetricUnit.ObservedInterLayerDependencyCount"] =
                "DistinctProductionLogicalComponentEdgeCount";
            result.Metadata["MetricUnit.ObservedInterLayerRelationshipCount"] =
                "ProductionSemanticRelationshipOccurrenceCount";
            result.Metadata["Evidence.ObservedInterLayerDependencyCount"] =
                "Completed production logical-component dependency projection.";
            result.Metadata["Evidence.ObservedInterLayerRelationshipCount"] =
                "Completed production semantic relationship projection.";
            result.Metadata["EvidenceScope.ObservedInterLayerDependencyCount"] = "Project";
            result.Metadata["EvidenceScope.ObservedInterLayerRelationshipCount"] = "Project";
        }

        return [result];
    }
}
