using Aegis.Architecture.Evaluators;
using Aegis.Shared.Architecture.Enums;
using Aegis.Architecture.Evaluators.DesignPatterns.Mediator;
using Aegis.Shared.Architecture.Models;
using Aegis.Shared.Architecture.Models.Policies;
using Aegis.Shared.Architecture.Models.Policies.Architecture;
using Franz.Common.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Aegis.Architecture.Evaluators.DesignPatterns;

/// <summary>
/// Projects provider-neutral, resolved mediator dispatch and direct-handler call
/// observations into file-scoped evaluator facts. It does not infer runtime execution
/// and does not participate in legacy mediator scoring or rule interpretation.
/// </summary>
public sealed class MediatorSemanticEvidenceEvaluator
    : BaseArchitectureEvaluator, IScopedDependency
{
    private readonly MediatorContractRegistry _registry;

    public MediatorSemanticEvidenceEvaluator(
        ILogger<MediatorSemanticEvidenceEvaluator> logger,
        IOptions<AegisArchitecturePolicy> options)
        : base(logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        _registry = MediatorContractRegistryLoader.Load(
            options.Value.Architecture.DesignPatterns ?? new DesignPatternPolicy());
    }

    public override string Name => "MediatorSemanticEvidenceEvaluator";

    public override string[] SupportedLanguages => ["C#", "Python"];

    public override string[] SupportedFrameworks => ["LanguageAgnostic"];

    protected override async Task<IEnumerable<ArchitectureEvaluatorResult>> EvaluateCoreAsync(
        string projectPath,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        await Task.CompletedTask.ConfigureAwait(false);

        if (Context is null)
            return [];

        if (Context.SemanticSymbolIndex is null)
        {
            return
            [
                CreateProjectionStatusFact(
                    projectPath,
                    "Incomplete",
                    "The semantic symbol index is unavailable; no numeric measurements were produced.",
                    indexStatus: "Unavailable")
            ];
        }

        var index = BuildIndex(Context);
        var projection = MediatorEvidenceProjectionBuilder.Build(Context, index);
        var results = new List<ArchitectureEvaluatorResult>();

        foreach (var file in projection.Files)
        {
            token.ThrowIfCancellationRequested();

            var result = CreateResult(file.FilePath, "MediatorSemanticEvidence");
            result.RelatedPattern = "Mediator";
            result.Summary =
                "Resolved mediator source call-site observations. Runtime dispatch, handler resolution, and execution are not established.";
            result.Metadata["SemanticEvidenceLevel"] = "Observed";
            result.Metadata["ProjectionStatus"] = projection.Status.ToString();
            result.Metadata["SemanticIndexStatus"] = projection.IndexStatus.ToString();
            result.Metadata["MediatorSourceOwnership"] = file.Ownership.ToString();
            result.Metadata["RuntimeExecutionEstablished"] = bool.FalseString;
            result.Metadata["DispatchEvidenceIds"] = string.Join(",", file.DispatchEvidenceIds);
            result.Metadata["DirectHandlerEvidenceIds"] = string.Join(",", file.DirectHandlerEvidenceIds);
            result.Metadata["EvidenceLines"] = string.Join(",", file.EvidenceLines);
            result.Metadata["DuplicateObservationsCollapsed"] =
                file.DuplicateObservationsCollapsed.ToString(System.Globalization.CultureInfo.InvariantCulture);
            result.Metadata["CorrelationUnavailableCount"] =
                index.SemanticCallCorrelationUnavailableCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
            result.Metadata["CorrelationAmbiguousCount"] =
                index.SemanticCallCorrelationAmbiguousCount.ToString(System.Globalization.CultureInfo.InvariantCulture);

            if (file.DispatchAttributionAmbiguous)
                result.Metadata["DispatchMeasurementStatus"] = "AmbiguousAttribution";

            if (file.DirectHandlerAttributionAmbiguous)
                result.Metadata["DirectHandlerMeasurementStatus"] = "AmbiguousAttribution";

            if (file.ObservedDispatchCallCount is int dispatchCount && dispatchCount > 0)
            {
                result.Metrics["ObservedMediatorDispatchCallCount"] = dispatchCount;
            }

            if (file.ObservedDirectHandlerCallCount is int directHandlerCount
                && directHandlerCount > 0)
            {
                result.Metrics["ObservedDirectHandlerCallCount"] = directHandlerCount;
            }

            if (projection.Status == MediatorEvidenceProjectionStatus.Complete
                && file.Ownership == ProjectSourceRootOwnership.Production
                && !file.DirectHandlerAttributionAmbiguous
                && file.ObservedDirectHandlerCallCount is int productionDirectHandlerCount
                && productionDirectHandlerCount > 0)
            {
                result.Metrics["MediatorDirectCallCount"] = productionDirectHandlerCount;
                result.Metadata["MetricUnit.MediatorDirectCallCount"] =
                    "ResolvedProductionSourceCallSiteCount";
            }

            results.Add(result);
        }

        results.Add(CreateProjectionStatusFact(
            projectPath,
            projection.Status.ToString(),
            CreateProjectionSummary(projection, index),
            projection.IndexStatus.ToString(),
            projection.UnattributedEvidenceCount,
            projection.AmbiguousFileCount,
            projection.DuplicateObservationsCollapsed,
            index));

        return results;
    }

    private ArchitectureEvaluatorResult CreateProjectionStatusFact(
        string projectPath,
        string status,
        string reason,
        string indexStatus,
        int unattributedEvidenceCount = 0,
        int ambiguousFileCount = 0,
        int duplicateObservationsCollapsed = 0,
        MediatorContractIndex? index = null)
    {
        var result = new ArchitectureEvaluatorResult(
            Name,
            Path.GetFullPath(projectPath))
        {
            Category = "MediatorSemanticEvidenceProjection",
            RelatedPattern = "Mediator",
            Summary = reason,
            Metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [EvaluationScopeMetadataKey] = ProjectScope,
                ["ProjectionStatus"] = status,
                ["SemanticIndexStatus"] = indexStatus,
                ["SemanticEvidenceLevel"] = "Observed",
                ["RuntimeExecutionEstablished"] = bool.FalseString,
                ["UnattributedEvidenceCount"] = unattributedEvidenceCount.ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                ["AmbiguousFileCount"] = ambiguousFileCount.ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                ["DuplicateObservationsCollapsed"] = duplicateObservationsCollapsed.ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
                ["MediatorMessageContractCount"] = (index?.Messages.Count ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["MediatorHandlerContractCount"] = (index?.Handlers.Count ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["MediatorDispatcherContractCount"] = (index?.Dispatchers.Count ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["MediatorPipelineContractCount"] = (index?.PipelineStages.Count ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture)
            }
        };

        return result;
    }

    private MediatorContractIndex BuildIndex(ProjectArchitectureContext context)
    {
        var hasCSharp = context.SemanticAnalysisRuns.Any(run => StringComparer.OrdinalIgnoreCase.Equals(run.Language, "C#"));
        var hasPython = context.SemanticAnalysisRuns.Any(run => StringComparer.OrdinalIgnoreCase.Equals(run.Language, "Python"));
        if (hasCSharp && hasPython)
        {
            var csharp = MediatorSemanticCallCorrelationIndexBuilder.Build(context, _registry);
            var python = PythonMediatorContractIndexBuilder.Build(context, _registry);
            var status = csharp.Status == MediatorContractIndexStatus.Incomplete || python.Status == MediatorContractIndexStatus.Incomplete
                ? MediatorContractIndexStatus.Incomplete
                : csharp.Status == MediatorContractIndexStatus.Complete || python.Status == MediatorContractIndexStatus.Complete
                    ? MediatorContractIndexStatus.Complete : MediatorContractIndexStatus.NotApplicable;
            return new MediatorContractIndex(csharp.Messages.Concat(python.Messages).ToArray(),
                csharp.Handlers.Concat(python.Handlers).ToArray(), csharp.Dispatchers.Concat(python.Dispatchers).ToArray(),
                csharp.PipelineStages.Concat(python.PipelineStages).ToArray(),
                csharp.AmbiguousContracts.Concat(python.AmbiguousContracts).ToArray(),
                csharp.RegistrationMatches, csharp.DispatchCalls, csharp.DirectHandlerCalls, status,
                csharp.SemanticCallCorrelationUnavailableCount, csharp.SemanticCallCorrelationAmbiguousCount);
        }
        return hasPython ? PythonMediatorContractIndexBuilder.Build(context, _registry)
            : MediatorSemanticCallCorrelationIndexBuilder.Build(context, _registry);
    }

    private static string CreateProjectionSummary(MediatorEvidenceProjection projection, MediatorContractIndex index)
    {
        var count = index.Messages.Count + index.Handlers.Count + index.Dispatchers.Count + index.PipelineStages.Count;
        if (!projection.HasCallEvidence)
        {
            return projection.Status switch
            {
                MediatorEvidenceProjectionStatus.Incomplete =>
                    $"Semantic mediator evidence is incomplete; {count} contract roles were correlated and absence of call observations is not evidence of absence.",
                MediatorEvidenceProjectionStatus.NotApplicable =>
                    "The completed semantic indexes contain no registered mediator contract or call observations.",
                _ =>
                    $"The semantic index correlated {count} mediator contract roles but contains no resolved dispatch or direct-handler call observations."
            };
        }
        return $"Projected {projection.Files.Count} source files and correlated {count} mediator contract roles; "
            + $"{projection.UnattributedEvidenceCount} call observations could not be attributed; "
            + $"{projection.AmbiguousFileCount} files have ambiguous source-site attribution; "
            + $"{projection.DuplicateObservationsCollapsed} repeated build observations were collapsed.";
    }
}
