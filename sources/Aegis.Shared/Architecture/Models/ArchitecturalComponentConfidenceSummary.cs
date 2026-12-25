using System.Text.Json.Serialization;
using Aegis.Shared.Architecture.Enums;

namespace Aegis.Shared.Architecture.Models;

/// <summary>
/// Describes the distribution of valid, classified membership confidence values.
/// The mean is descriptive only and is not a calibrated probability.
/// </summary>
public sealed class ArchitecturalComponentConfidenceSummary
{
    [JsonConstructor]
    private ArchitecturalComponentConfidenceSummary(
        int classifiedMembershipCount,
        double? minimumConfidence,
        double? maximumConfidence,
        double? meanConfidence,
        IReadOnlyDictionary<ArchitectureClassificationSource, int> membershipsBySource)
    {
        ClassifiedMembershipCount = classifiedMembershipCount;
        MinimumConfidence = minimumConfidence;
        MaximumConfidence = maximumConfidence;
        MeanConfidence = meanConfidence;
        MembershipsBySource = membershipsBySource;
    }

    public static ArchitecturalComponentConfidenceSummary Empty { get; } =
        new(0, null, null, null,
            new System.Collections.ObjectModel.ReadOnlyDictionary<ArchitectureClassificationSource, int>(
                new Dictionary<ArchitectureClassificationSource, int>()));

    public int ClassifiedMembershipCount { get; }

    public double? MinimumConfidence { get; }

    public double? MaximumConfidence { get; }

    /// <summary>Arithmetic mean of membership confidence values; not a probability.</summary>
    public double? MeanConfidence { get; }

    public IReadOnlyDictionary<ArchitectureClassificationSource, int> MembershipsBySource { get; }

    public static ArchitecturalComponentConfidenceSummary Create(
        IEnumerable<ArchitecturalComponentMembership> memberships)
    {
        ArgumentNullException.ThrowIfNull(memberships);

        var classified = memberships
            .Where(membership =>
                !string.IsNullOrWhiteSpace(membership.ArchitecturalComponentId)
                && Enum.IsDefined(membership.ClassificationSource)
                && membership.ClassificationSource != ArchitectureClassificationSource.Unclassified
                && double.IsFinite(membership.Confidence)
                && membership.Confidence is >= 0 and <= 1)
            .ToArray();

        if (classified.Length == 0)
            return Empty;

        var sourceCounts = classified
            .GroupBy(membership => membership.ClassificationSource)
            .OrderBy(group => group.Key)
            .ToDictionary(group => group.Key, group => group.Count());

        return new ArchitecturalComponentConfidenceSummary(
            classified.Length,
            classified.Min(membership => membership.Confidence),
            classified.Max(membership => membership.Confidence),
            classified.Average(membership => membership.Confidence),
            new System.Collections.ObjectModel.ReadOnlyDictionary<ArchitectureClassificationSource, int>(sourceCounts));
    }
}
