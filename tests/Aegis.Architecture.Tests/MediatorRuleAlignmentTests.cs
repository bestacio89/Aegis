using Aegis.Architecture.RuleEngines;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Aegis.Shared.Architecture.Models.Policies;
using Aegis.Shared.Architecture.Models.Rules;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class MediatorRuleAlignmentTests
{
    [Fact]
    public void Mediator002_violates_only_for_complete_production_semantic_direct_handler_calls()
    {
        var engine = CreateEngine(CreatePolicy());
        var outcome = engine.EvaluateDetailed(
            new ProjectArchitectureContext(),
            [CreateSemanticFact("Production", "Complete", 2)]);

        outcome.Evaluations.Should().ContainSingle(
            item => item.RuleId == "AEG-DES-MEDI002")
            .Which.Status.Should().Be(RuleEvaluationStatus.Violated);
        outcome.Results.Should().ContainSingle(
            result => result.RuleId == "AEG-DES-MEDI002");
    }

    [Theory]
    [InlineData("Test", "Complete")]
    [InlineData("Unknown", "Complete")]
    [InlineData("Production", "Incomplete")]
    [InlineData("Production", "Ambiguous")]
    public void Mediator002_withholds_rule_eligibility_without_complete_production_attribution(
        string ownership,
        string projectionStatus)
    {
        var engine = CreateEngine(CreatePolicy());
        var outcome = engine.EvaluateDetailed(
            new ProjectArchitectureContext(),
            [CreateSemanticFact(ownership, projectionStatus, 2)]);

        outcome.Evaluations.Should().NotContain(
            item => item.RuleId == "AEG-DES-MEDI002");
        outcome.Results.Should().NotContain(
            result => result.RuleId == "AEG-DES-MEDI002");
    }

    [Fact]
    public void Mediator002_rejects_legacy_heuristic_producer_even_when_metric_key_matches()
    {
        var engine = CreateEngine(CreatePolicy());
        var legacyFact = CreateSemanticFact("Production", "Complete", 3, "MediatorPatternEvaluator");

        var outcome = engine.EvaluateDetailed(
            new ProjectArchitectureContext(),
            [legacyFact]);

        outcome.Evaluations.Should().NotContain(
            item => item.RuleId == "AEG-DES-MEDI002");
        outcome.Results.Should().NotContain(
            result => result.RuleId == "AEG-DES-MEDI002");
    }

    [Fact]
    public void Mediator001_uses_project_scoped_candidate_metric_and_ignores_legacy_candidate_summaries()
    {
        var engine = CreateEngine(CreatePolicy());
        var legacySummary = new ArchitectureEvaluatorResult(
            "MediatorPatternEvaluator",
            "MediatorSummary")
        {
            Metrics = new Dictionary<string, double>
            {
                ["MediatorImplementationCount"] = 0,
                ["AnalyzedFiles"] = 10,
                ["DiscoveredFiles"] = 10,
                ["UnreadableFiles"] = 0,
                ["MediatorCouplingIndex"] = 0
            },
            Metadata = new Dictionary<string, string>
            {
                ["EvaluationScope"] = "Project",
                ["AnalysisComplete"] = "true",
                ["AnalysisStatus"] = "Completed"
            }
        };

        var rule = ArchitectureRuleRegistry.GetById("AEG-DES-MEDI001");
        rule.Should().NotBeNull();
        rule!.Scope.Should().Be(RuleEvaluationScope.Project);
        rule.MetricKey.Should().Be("MediatorApplicabilityCandidateCount");
        rule.OutcomeKind.Should().Be(RuleOutcomeKind.Recommendation);

        var outcome = engine.EvaluateDetailed(
            new ProjectArchitectureContext(),
            [legacySummary]);

        outcome.Stats.RulesNotApplicable.Should().NotContain("AEG-DES-MEDI001");
        outcome.Stats.UnsupportedRuleReasons.Should().NotContainKey("AEG-DES-MEDI001");
        outcome.Stats.RulesNotEvaluated.Should().Contain("AEG-DES-MEDI001");
        outcome.Evaluations.Should().NotContain(
            item => item.RuleId == "AEG-DES-MEDI001");
        outcome.Results.Should().NotContain(
            item => item.RuleId == "AEG-DES-MEDI001");
    }

    private static AegisArchitecturePolicy CreatePolicy()
    {
        var policy = new AegisArchitecturePolicy();
        policy.Architecture.DesignPatterns.EnforceMediatorPattern = true;
        return policy;
    }

    private static RuleEngineCore CreateEngine(AegisArchitecturePolicy policy) =>
        new(NullLogger<RuleEngineCore>.Instance, policy);

    private static ArchitectureEvaluatorResult CreateSemanticFact(
        string ownership,
        string projectionStatus,
        int directCallCount,
        string source = "MediatorSemanticEvidenceEvaluator")
    {
        return new ArchitectureEvaluatorResult(
            source,
            "src/Handlers/OrderHandler.cs")
        {
            Category = "MediatorSemanticEvidence",
            Metrics = new Dictionary<string, double>
            {
                ["MediatorDirectCallCount"] = directCallCount
            },
            Evidence = "Compiler-resolved direct-handler invocation at source line 42.",
            LineNumber = 42,
            Metadata = new Dictionary<string, string>
            {
                ["Evidence.MediatorDirectCallCount"] = "Compiler-resolved direct-handler call-site evidence.",
                ["EvidenceScope.MediatorDirectCallCount"] = "FileMetrics",
                ["EvaluationScope"] = "File",
                ["FilePath"] = "src/Handlers/OrderHandler.cs",
                ["ProjectionStatus"] = projectionStatus,
                ["SemanticIndexStatus"] = "Complete",
                ["SemanticEvidenceLevel"] = "Observed",
                ["MediatorSourceOwnership"] = ownership,
                ["RuntimeExecutionEstablished"] = bool.FalseString,
                ["DirectHandlerEvidenceIds"] = "run-0:relationship-12",
                ["MetricUnit.MediatorDirectCallCount"] =
                    "ResolvedProductionSourceCallSiteCount"
            }
        };
    }
}
