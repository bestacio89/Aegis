using Aegis.Architecture.Evaluators.DesignPatterns.Mediator;
using FluentAssertions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class MediatorApplicabilityCoverageSummaryTests
{
    [Fact]
    public void MeetsMinimumCoverage_accepts_exact_ninety_percent_boundaries()
    {
        var summary = new MediatorApplicabilityCoverageSummary(10, 9, 10, 9, 2, 1, 0, 0, false);

        summary.MeetsMinimumCoverage(0.90, 0.90).Should().BeTrue();
        summary.SemanticScopeCoverageRatio.Should().Be(0.90);
        summary.ProductionCallEdgeCoverageRatio.Should().Be(0.90);
        summary.UnresolvedProductionCallEdgeCount.Should().Be(1);
    }

    [Fact]
    public void MeetsMinimumCoverage_rejects_scope_coverage_below_policy_minimum()
    {
        var summary = new MediatorApplicabilityCoverageSummary(10, 8, 10, 10, 0, 0, 0, 0, false);

        summary.MeetsMinimumCoverage(0.90, 0.90).Should().BeFalse();
    }

    [Fact]
    public void MeetsMinimumCoverage_rejects_call_edge_coverage_below_policy_minimum()
    {
        var summary = new MediatorApplicabilityCoverageSummary(10, 10, 10, 8, 0, 0, 0, 0, false);

        summary.MeetsMinimumCoverage(0.90, 0.90).Should().BeFalse();
    }

    [Fact]
    public void Empty_populations_have_unavailable_coverage_and_never_pass_automatically()
    {
        var summary = new MediatorApplicabilityCoverageSummary(0, 0, 0, 0, 0, 0, 0, 0, false);

        summary.SemanticScopeCoverageRatio.Should().BeNull();
        summary.ProductionCallEdgeCoverageRatio.Should().BeNull();
        summary.MeetsMinimumCoverage(0.90, 0.90).Should().BeFalse();
    }

    [Theory]
    [InlineData(1, 0, false)]
    [InlineData(0, 1, false)]
    [InlineData(0, 0, true)]
    public void MeetsMinimumCoverage_rejects_ambiguous_or_unscoped_evidence(
        int ambiguousScopes,
        int unscopedRoots,
        bool crossRunOverlap)
    {
        var summary = new MediatorApplicabilityCoverageSummary(
            10, 10, 10, 10, 0, 0, ambiguousScopes, unscopedRoots, crossRunOverlap);

        summary.MeetsMinimumCoverage(0.90, 0.90).Should().BeFalse();
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(-0.01)]
    [InlineData(1.01)]
    public void MeetsMinimumCoverage_rejects_invalid_policy_thresholds(double threshold)
    {
        var summary = new MediatorApplicabilityCoverageSummary(1, 1, 1, 1, 0, 0, 0, 0, false);

        summary.MeetsMinimumCoverage(threshold, 0.90).Should().BeFalse();
    }
}
