using Aegis.Architecture.Evaluators.DesignPatterns;
using Aegis.Architecture.RuleEngines;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Aegis.Shared.Architecture.Models.Policies;
using Aegis.Shared.Architecture.Models.Rules;
using Aegis.Shared.Architecture.Models.Rules.Sets;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class MediatorApplicabilityRuleActivationTests
{
    private const string RuleId = "AEG-DES-MEDI001";
    private const string MetricKey = "MediatorApplicabilityCandidateCount";

    [Fact]
    public void Design_pattern_ruleset_declares_project_scoped_advisory_candidate_count()
    {
        var rule = DesignPatternRuleset.Get().Should().ContainSingle(
            candidate => candidate.Id == RuleId).Which;

        rule.Scope.Should().Be(RuleEvaluationScope.Project);
        rule.MetricKey.Should().Be(MetricKey);
        rule.Operator.Should().Be(ComparisonOperator.GreaterThan);
        rule.Threshold.Should().Be(0);
        rule.Severity.Should().Be(ArchitectureRuleSeverity.Info);
        rule.OutcomeKind.Should().Be(RuleOutcomeKind.Recommendation);
    }

    [Theory]
    [InlineData(2, RuleEvaluationStatus.Recommended)]
    [InlineData(0, RuleEvaluationStatus.NoRecommendation)]
    public void Complete_candidate_projection_maps_to_advisory_outcome(
        double candidateCount,
        RuleEvaluationStatus expectedStatus)
    {
        var outcome = CreateEngine().EvaluateDetailed(
            new ProjectArchitectureContext { ProjectName = "Orders" },
            [CompleteFact(candidateCount)]);

        var evaluation = outcome.Evaluations.Should().ContainSingle().Which;
        evaluation.Status.Should().Be(expectedStatus);
        evaluation.ObservedValue.Should().Be(candidateCount);
        evaluation.MetricKey.Should().Be(MetricKey);
        outcome.Results.Should().BeEmpty();
        outcome.Stats.ChecksPerformed.Should().Be(0);
        outcome.Stats.RulesNotEvaluated.Should().BeEmpty();
    }

    [Fact]
    public void Explicit_incomplete_candidate_projection_is_insufficient_evidence_without_zero_metric()
    {
        var outcome = CreateEngine().EvaluateDetailed(
            new ProjectArchitectureContext { ProjectName = "Orders" },
            [IncompleteFact()]);

        var evaluation = outcome.Evaluations.Should().ContainSingle().Which;
        evaluation.Status.Should().Be(RuleEvaluationStatus.InsufficientEvidence);
        evaluation.ObservedValue.Should().BeNull();
        evaluation.MetricKey.Should().Be(MetricKey);
        outcome.Stats.EvaluationsInsufficientEvidence.Should().Be(1);
        outcome.Stats.RulesEvaluated.Should().Be(0);
        outcome.Stats.RulesNotEvaluated.Should().ContainSingle().Which.Should().Be(RuleId);
        outcome.Results.Should().BeEmpty();
    }

    [Fact]
    public void Coverage_accepted_partial_projection_can_activate_advisory_candidate_rule()
    {
        var fact = new ArchitectureEvaluatorResult(
            "MediatorApplicabilityEvidenceEvaluator",
            "Orders")
        {
            ProjectName = "Orders",
            Category = "MediatorApplicabilityEvidence",
            Metrics = new Dictionary<string, double> { [MetricKey] = 2 },
            Metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["EvaluationScope"] = "Project",
                ["ProjectionStatus"] = "Incomplete",
                ["AnalysisComplete"] = "false",
                ["AnalysisStatus"] = "CoverageAccepted",
                [$"MetricUnit.{MetricKey}"] = "DistinctProductionSourceMethodCoordinationCandidateCount",
                [$"Evidence.{MetricKey}"] = "Projection met both configured coverage minimums.",
                [$"EvidenceScope.{MetricKey}"] = "Project"
            }
        };

        var outcome = CreateEngine().EvaluateDetailed(
            new ProjectArchitectureContext { ProjectName = "Orders" },
            [fact]);

        var evaluation = outcome.Evaluations.Should().ContainSingle().Which;
        evaluation.Status.Should().Be(RuleEvaluationStatus.Recommended);
        evaluation.ObservedValue.Should().Be(2);
        outcome.Stats.EvaluationsInsufficientEvidence.Should().Be(0);
    }

    [Fact]
    public void Coverage_accepted_metadata_from_wrong_category_does_not_bypass_incomplete_evidence_gate()
    {
        var fact = new ArchitectureEvaluatorResult("MediatorApplicabilityEvidenceEvaluator", "Orders")
        {
            ProjectName = "Orders",
            Category = "LegacyCategory",
            Metrics = new Dictionary<string, double> { [MetricKey] = 2 },
            Metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["EvaluationScope"] = "Project",
                ["AnalysisComplete"] = "false",
                ["AnalysisStatus"] = "CoverageAccepted",
                [$"MetricUnit.{MetricKey}"] = "DistinctProductionSourceMethodCoordinationCandidateCount",
                [$"Evidence.{MetricKey}"] = "Untrusted producer metadata.",
                [$"EvidenceScope.{MetricKey}"] = "Project"
            }
        };

        var outcome = CreateEngine().EvaluateDetailed(
            new ProjectArchitectureContext { ProjectName = "Orders" },
            [fact]);

        var evaluation = outcome.Evaluations.Should().ContainSingle().Which;
        evaluation.Status.Should().Be(RuleEvaluationStatus.InsufficientEvidence);
        evaluation.ObservedValue.Should().Be(2, "the diagnostic retains the measured value while the incomplete-evidence status prevents rule activation");
    }

    [Fact]
    public void Incomplete_fact_from_undeclared_legacy_producer_does_not_activate_medi001()
    {
        var fact = IncompleteFact();
        fact.Source = "MediatorPatternEvaluator";

        var outcome = CreateEngine().EvaluateDetailed(
            new ProjectArchitectureContext { ProjectName = "Orders" },
            [fact]);

        outcome.Evaluations.Should().BeEmpty();
        outcome.Stats.RulesNotEvaluated.Should().ContainSingle().Which.Should().Be(RuleId);
        outcome.Stats.EvaluationsInsufficientEvidence.Should().Be(0);
    }

    [Fact]
    public async Task Evaluator_withholds_candidate_metric_when_projection_is_incomplete()
    {
        var evaluator = new MediatorApplicabilityEvidenceEvaluator(
            NullLogger<MediatorApplicabilityEvidenceEvaluator>.Instance);
        var context = new ProjectArchitectureContext { ProjectName = "Orders" };

        var facts = (await evaluator.EvaluateAsync("/repo", context)).ToArray();

        var fact = facts.Should().ContainSingle().Which;
        fact.Source.Should().Be(nameof(MediatorApplicabilityEvidenceEvaluator));
        fact.Metadata["EvaluationScope"].Should().Be("Project");
        fact.Metadata["ProjectionStatus"].Should().Be("Incomplete");
        fact.Metadata["AnalysisComplete"].Should().Be("false");
        fact.Metadata["MetricStatus.MediatorApplicabilityCandidateCount"]
            .Should().Be("InsufficientEvidence");
        fact.Metadata["RuntimeExecutionEstablished"].Should().Be(bool.FalseString);
        fact.Metrics.Should().NotContainKey(MetricKey);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(-0.01)]
    [InlineData(1.01)]
    public void Evaluator_rejects_invalid_semantic_scope_coverage_policy(double threshold)
    {
        var policy = new AegisArchitecturePolicy();
        policy.Architecture.DesignPatterns.MinimumMediatorSemanticScopeCoverage = threshold;

        var createEvaluator = () => new MediatorApplicabilityEvidenceEvaluator(
            NullLogger<MediatorApplicabilityEvidenceEvaluator>.Instance,
            Options.Create(policy));

        createEvaluator.Should().Throw<ArgumentOutOfRangeException>();
    }

    private static RuleEngineCore CreateEngine()
    {
        var rule = DesignPatternRuleset.Get().Single(candidate => candidate.Id == RuleId);
        var policy = new AegisArchitecturePolicy();
        policy.Architecture.DesignPatterns.EnforceMediatorPattern = true;

        return RuleEngineCore.Create(
            NullLogger<RuleEngineCore>.Instance,
            policy,
            [rule]);
    }

    private static ArchitectureEvaluatorResult CompleteFact(double candidateCount) =>
        new("MediatorApplicabilityEvidenceEvaluator", "Orders")
        {
            ProjectName = "Orders",
            Category = "MediatorApplicabilityEvidence",
            Metrics = new Dictionary<string, double>
            {
                [MetricKey] = candidateCount
            },
            Metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["EvaluationScope"] = "Project",
                ["ProjectionStatus"] = "Complete",
                ["AnalysisComplete"] = "true",
                ["AnalysisStatus"] = "Complete",
                ["MetricUnit.MediatorApplicabilityCandidateCount"] =
                    "DistinctProductionSourceMethodCoordinationCandidateCount",
                ["Evidence.MediatorApplicabilityCandidateCount"] =
                    "Complete production semantic candidate projection.",
                ["RuntimeExecutionEstablished"] = bool.FalseString
            }
        };

    private static ArchitectureEvaluatorResult IncompleteFact() =>
        new("MediatorApplicabilityEvidenceEvaluator", "Orders")
        {
            ProjectName = "Orders",
            Category = "MediatorApplicabilityEvidence",
            Metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["EvaluationScope"] = "Project",
                ["ProjectionStatus"] = "Incomplete",
                ["AnalysisComplete"] = "false",
                ["AnalysisStatus"] = "Incomplete",
                ["MetricStatus.MediatorApplicabilityCandidateCount"] =
                    "InsufficientEvidence",
                ["CandidateProjectionReason"] =
                    "A declared production semantic scope has no completed semantic run.",
                ["RuntimeExecutionEstablished"] = bool.FalseString
            }
        };
}
