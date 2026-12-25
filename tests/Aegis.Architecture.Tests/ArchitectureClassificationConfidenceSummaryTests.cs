using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using FluentAssertions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class ArchitectureClassificationConfidenceSummaryTests
{
    [Fact]
    public void Create_preserves_distribution_and_provenance_without_interpreting_mean_as_probability()
    {
        var summary = ArchitecturalComponentConfidenceSummary.Create(
        [
            Membership("explicit-a", ArchitectureClassificationSource.ExplicitMapping, 1.0),
            Membership("convention-a", ArchitectureClassificationSource.Convention, 0.8),
            Membership("evidence-a", ArchitectureClassificationSource.Evidence, 0.6)
        ]);

        summary.ClassifiedMembershipCount.Should().Be(3);
        summary.MinimumConfidence.Should().Be(0.6);
        summary.MaximumConfidence.Should().Be(1.0);
        summary.MeanConfidence.Should().BeApproximately(0.8, 0.000001);
        summary.MembershipsBySource.Should().BeEquivalentTo(
            new Dictionary<ArchitectureClassificationSource, int>
            {
                [ArchitectureClassificationSource.ExplicitMapping] = 1,
                [ArchitectureClassificationSource.Convention] = 1,
                [ArchitectureClassificationSource.Evidence] = 1
            });
    }

    [Fact]
    public void Create_excludes_unknown_conflicting_and_invalid_memberships_from_classified_distribution()
    {
        var summary = ArchitecturalComponentConfidenceSummary.Create(
        [
            Membership("valid", ArchitectureClassificationSource.ExplicitMapping, 0.9),
            Membership("unknown", ArchitectureClassificationSource.Unclassified, 0),
            Membership(null, ArchitectureClassificationSource.Convention, 0.95),
            Membership("invalid-range", ArchitectureClassificationSource.Evidence, 1.1),
            Membership("invalid-number", ArchitectureClassificationSource.Evidence, double.NaN),
            Membership("invalid-source", (ArchitectureClassificationSource)999, 0.99)
        ]);

        summary.ClassifiedMembershipCount.Should().Be(1);
        summary.MinimumConfidence.Should().Be(0.9);
        summary.MaximumConfidence.Should().Be(0.9);
        summary.MeanConfidence.Should().Be(0.9);
        summary.MembershipsBySource.Should().ContainKey(ArchitectureClassificationSource.ExplicitMapping)
            .WhoseValue.Should().Be(1);
    }

    [Fact]
    public void Create_returns_empty_summary_without_fabricating_zero_confidence_classifications()
    {
        var summary = ArchitecturalComponentConfidenceSummary.Create(
        [
            Membership(null, ArchitectureClassificationSource.Unclassified, 0)
        ]);

        summary.Should().BeSameAs(ArchitecturalComponentConfidenceSummary.Empty);
        summary.ClassifiedMembershipCount.Should().Be(0);
        summary.MinimumConfidence.Should().BeNull();
        summary.MaximumConfidence.Should().BeNull();
        summary.MeanConfidence.Should().BeNull();
        summary.MembershipsBySource.Should().BeEmpty();
    }

    private static ArchitecturalComponentMembership Membership(
        string? componentId,
        ArchitectureClassificationSource source,
        double confidence) =>
        new()
        {
            CodeComponentId = Guid.NewGuid().ToString("N"),
            ArchitecturalComponentId = componentId,
            ClassificationSource = source,
            Confidence = confidence
        };
}
