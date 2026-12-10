using Aegis.Architecture.RuleEngines;
using Aegis.Shared.Architecture.Models;
using Aegis.Shared.Architecture.Models.Policies;
using Aegis.Shared.Architecture.Models.Rules;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class RuleEngineRecommendationOutcomeTests
{
    [Fact]
    public void Recommendation_is_recorded_without_creating_a_violation_or_compliance_check()
    {
        var engine = CreateEngine();

        var outcome = engine.EvaluateDetailed(
            new ProjectArchitectureContext(),
            [ProjectFact("SampleProject", 2)]);

        var evaluation = Assert.Single(outcome.Evaluations);
        Assert.Equal(RuleEvaluationStatus.Recommended, evaluation.Status);
        Assert.Equal("RecommendationAvailable", evaluation.ReasonCode);
        Assert.Empty(outcome.Results);
        Assert.Equal(1, outcome.Stats.RulesRecommended);
        Assert.Equal(1, outcome.Stats.EvaluationsRecommended);
        Assert.Equal(0, outcome.Stats.ChecksPerformed);
        Assert.Equal(0, outcome.Stats.ChecksViolated);
        Assert.Equal(1, outcome.Stats.RulesEvaluated);
        Assert.Empty(outcome.Stats.RulesNotEvaluated);
    }

    [Fact]
    public void Recommendation_rule_records_no_recommendation_without_reporting_compliance_pass()
    {
        var outcome = CreateEngine().EvaluateDetailed(
            new ProjectArchitectureContext(),
            [ProjectFact("SampleProject", 0)]);

        var evaluation = Assert.Single(outcome.Evaluations);
        Assert.Equal(RuleEvaluationStatus.NoRecommendation, evaluation.Status);
        Assert.Equal("NoRecommendationRequired", evaluation.ReasonCode);
        Assert.Empty(outcome.Results);
        Assert.Equal(0, outcome.Stats.RulesRecommended);
        Assert.Equal(1, outcome.Stats.EvaluationsWithoutRecommendation);
        Assert.Equal(0, outcome.Stats.ChecksPerformed);
        Assert.Equal(1, outcome.Stats.RulesEvaluated);
    }

    [Fact]
    public void Compliance_rule_keeps_existing_violation_and_check_accounting()
    {
        var rule = CreateRule(RuleOutcomeKind.Compliance);
        var engine = RuleEngineCore.Create(
            NullLogger<RuleEngineCore>.Instance,
            new AegisArchitecturePolicy(),
            [rule]);

        var outcome = engine.EvaluateDetailed(
            new ProjectArchitectureContext(),
            [ProjectFact("SampleProject", 2)]);

        Assert.Equal(RuleEvaluationStatus.Violated, Assert.Single(outcome.Evaluations).Status);
        Assert.Single(outcome.Results);
        Assert.Equal(1, outcome.Stats.ChecksPerformed);
        Assert.Equal(1, outcome.Stats.ChecksViolated);
        Assert.Equal(0, outcome.Stats.EvaluationsRecommended);
    }

    private static RuleEngineCore CreateEngine() => RuleEngineCore.Create(
        NullLogger<RuleEngineCore>.Instance,
        new AegisArchitecturePolicy(),
        [CreateRule(RuleOutcomeKind.Recommendation)]);

    private static ArchitectureRuleDefinition CreateRule(RuleOutcomeKind outcomeKind) => new()
    {
        Id = "AEG-ARCH-R1",
        Name = "Test advisory recommendation",
        Category = "Architecture",
        Scope = RuleEvaluationScope.Project,
        MetricKey = "CircularDependencyCount",
        Threshold = 0,
        Operator = ComparisonOperator.GreaterThan,
        Severity = Aegis.Shared.Architecture.Enums.ArchitectureRuleSeverity.Info,
        OutcomeKind = outcomeKind,
        Recommendation = "Review the candidate architecture."
    };

    private static ArchitectureEvaluatorResult ProjectFact(string projectName, double value) =>
        new("CircularDependencyEvaluator", projectName)
        {
            Category = "ArchitectureSummary",
            ProjectName = projectName,
            Metrics = new Dictionary<string, double>
            {
                ["CircularDependencyCount"] = value
            },
            Evidence = "Candidate relationship evidence is available.",
            Metadata = new Dictionary<string, string>
            {
                ["EvaluationScope"] = "Project",
                ["AnalysisComplete"] = "true",
                ["Evidence.CircularDependencyCount"] = "Candidate relationship evidence is available."
            }
        };
}
