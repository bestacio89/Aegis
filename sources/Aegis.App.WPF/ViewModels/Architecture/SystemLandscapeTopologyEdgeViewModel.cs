using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Aegis.Shared.Architecture.Models;

namespace Aegis.Wpf.ViewModels.Architecture;

/// <summary>A directed, evidence-preserving topology connection.</summary>
public sealed partial class SystemLandscapeTopologyEdgeViewModel : ObservableObject
{
    public string Id { get; init; } = string.Empty;
    public string SourceNodeId { get; init; } = string.Empty;
    public string TargetNodeId { get; init; } = string.Empty;
    public string Domain { get; init; } = string.Empty;
    public string Scope { get; init; } = string.Empty;
    public int RelationshipCount { get; init; }
    public int BundleMemberCount { get; internal set; } = 1;
    public string BundleKey => $"{SourceNodeId}→{TargetNodeId}";
    public string BundleLabel => BundleMemberCount > 1
        ? $"{BundleMemberCount:N0} directed relationship members; each retains its domain, scope, leaf IDs, and evidence."
        : "Single directed relationship member.";
    public int EvidenceOccurrenceCount => Evidence.Count;
    public IReadOnlyList<string> LeafEdgeIds { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> EvidenceFiles { get; init; } = Array.Empty<string>();
    public IReadOnlyList<ArchitectureGraphEvidenceReference> Evidence { get; init; } =
        Array.Empty<ArchitectureGraphEvidenceReference>();
    [ObservableProperty] private bool isSelected;
    [ObservableProperty] private bool isHighlighted;
    [ObservableProperty] private bool isDimmed;

    public double StrokeOpacity => IsSelected ? 1 : IsHighlighted ? 0.9 : IsDimmed ? 0.12 : 0.55;
    public double ArrowOpacity => IsSelected || IsHighlighted ? 1 : IsDimmed ? 0.12 : 0.75;
    public double StrokeThickness => IsSelected ? 2.8 : IsHighlighted ? 2.1
        : string.Equals(Scope, "Test", StringComparison.OrdinalIgnoreCase) ? 2.0 : 1.4;
    public DoubleCollection StrokeDashArray => ArchitectureRelationshipVisualGrammar.GetDashArray(Domain);
    public string EvidenceDetails => string.Join("; ", Evidence.Select(item =>
        $"{item.Domain}[{item.OccurrenceIndex}] {item.EvidenceId} ({item.ProviderId})"
        + (item.FilePaths.Count == 0 ? string.Empty : $" [{string.Join(", ", item.FilePaths)}]")));
    public string EvidenceLabel =>
        $"{Domain} · {Scope} · {RelationshipCount:N0} relationship(s) · {EvidenceOccurrenceCount:N0} evidence occurrence(s) · {LeafEdgeIds.Count:N0} leaf edge(s) [{string.Join(", ", LeafEdgeIds)}]. {BundleLabel} {EvidenceDetails} Files: {string.Join(", ", EvidenceFiles)}";

    partial void OnIsSelectedChanged(bool value)
    {
        OnPropertyChanged(nameof(StrokeOpacity));
        OnPropertyChanged(nameof(StrokeThickness));
    }
    partial void OnIsHighlightedChanged(bool value)
    {
        OnPropertyChanged(nameof(StrokeOpacity));
        OnPropertyChanged(nameof(ArrowOpacity));
        OnPropertyChanged(nameof(StrokeThickness));
    }
    partial void OnIsDimmedChanged(bool value)
    {
        OnPropertyChanged(nameof(StrokeOpacity));
        OnPropertyChanged(nameof(ArrowOpacity));
    }

    public Geometry Route { get; internal set; } = Geometry.Empty;
    public Geometry ArrowHead { get; internal set; } = Geometry.Empty;
    public string AutomationName => $"{Domain} relationship from {SourceNodeId} to {TargetNodeId}";
    public string AutomationHelpText =>
        $"{Scope}; {RelationshipCount} relationship(s); {Evidence.Count} evidence occurrence(s).";
}
