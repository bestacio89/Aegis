using Aegis.Shared.Architecture.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using System.Windows;
using System.Windows.Media;

namespace Aegis.Wpf.ViewModels.Architecture;

public sealed partial class ArchitectureGraphEdgeViewModel : ObservableObject
{
    public ArchitectureGraphEdgeViewModel(
        string graphEdgeId,
        string domain,
        string scope,
        string relationshipKind,
        string sourceNodeId,
        string targetNodeId,
        string source,
        string target,
        int relationshipCount,
        IReadOnlyList<string> contributingLeafEdgeIds,
        IReadOnlyList<ArchitectureGraphEvidenceReference> evidence,
        IReadOnlyList<string> evidenceFiles,
        int bundleMemberCount,
        double left,
        double top,
        Geometry lineGeometry,
        Geometry arrowGeometry)
    {
        GraphEdgeId = graphEdgeId;
        Domain = domain;
        Scope = scope;
        RelationshipKind = relationshipKind;
        SourceNodeId = sourceNodeId;
        TargetNodeId = targetNodeId;
        Source = source;
        Target = target;
        RelationshipCount = relationshipCount;
        ContributingLeafEdgeIds = contributingLeafEdgeIds;
        Evidence = evidence;
        EvidenceFiles = evidenceFiles;
        BundleMemberCount = bundleMemberCount;
        Left = left;
        Top = top;
        LineGeometry = lineGeometry;
        ArrowGeometry = arrowGeometry;
        RouteGeometry = CreateRouteGeometry(lineGeometry, arrowGeometry);
        var routeBounds = RouteGeometry.Bounds;
        SourcePoint = new Point(left + routeBounds.Left, top + routeBounds.Top);
        TargetPoint = new Point(left + routeBounds.Right, top + routeBounds.Bottom);
    }

    public string GraphEdgeId { get; }
    public string Domain { get; }
    public string Scope { get; }
    public string RelationshipKind { get; }
    public string SourceNodeId { get; }
    public string TargetNodeId { get; }
    public string Source { get; }
    public string Target { get; }
    public int RelationshipCount { get; }
    public IReadOnlyList<string> ContributingLeafEdgeIds { get; }
    public IReadOnlyList<ArchitectureGraphEvidenceReference> Evidence { get; }
    public IReadOnlyList<string> EvidenceFiles { get; }
    public int EvidenceCount => Evidence.Count;
    public int BundleMemberCount { get; }
    public string BundleKey => $"{SourceNodeId}→{TargetNodeId}";
    public string BundleLabel => BundleMemberCount > 1
        ? $"{BundleMemberCount:N0} directed relationship members; each member retains its own domain, scope, leaf IDs, and evidence."
        : "Single directed relationship member.";
    public double Left { get; }
    public double Top { get; }
    public Geometry LineGeometry { get; }
    public Geometry ArrowGeometry { get; }

    /// <summary>
    /// Absolute graph-space geometry consumed by the Nodify connection adapter.
    /// The original Aegis route and arrowhead are retained without recomputing endpoints.
    /// </summary>
    public Geometry RouteGeometry { get; }

    /// <summary>
    /// Stable graph-space focus points used by Nodify's connection selection layer.
    /// They do not participate in Aegis layout or route generation.
    /// </summary>
    public Point SourcePoint { get; }
    public Point TargetPoint { get; }

    public DoubleCollection StrokeDashArray => ArchitectureRelationshipVisualGrammar.GetDashArray(Domain);
    public double StrokeThickness => string.Equals(Scope, "Test", StringComparison.OrdinalIgnoreCase) ? 2.2 : 1.5;
    public string EvidenceDetails => string.Join("; ", Evidence.Select(item =>
        $"{item.Domain}[{item.OccurrenceIndex}] {item.EvidenceId} ({item.ProviderId})"
        + (item.FilePaths.Count == 0 ? string.Empty : $" [{string.Join(", ", item.FilePaths)}]")));
    public string EvidenceDetailsLabel => Evidence.Count == 0
        ? "No evidence occurrences were supplied."
        : EvidenceDetails;
    public string ContributingLeafEdgeIdsLabel => ContributingLeafEdgeIds.Count == 0
        ? "No contributing leaf edge IDs were supplied."
        : string.Join(", ", ContributingLeafEdgeIds);
    public string EvidenceFilesLabel => EvidenceFiles.Count == 0
        ? "No evidence files were supplied."
        : string.Join(", ", EvidenceFiles);
    public string EvidenceLabel =>
        $"{Domain} · {Scope} · {RelationshipKind} · {RelationshipCount:N0} relationship(s) · {EvidenceCount:N0} evidence occurrence(s) · {ContributingLeafEdgeIds.Count:N0} leaf edge(s) [{string.Join(", ", ContributingLeafEdgeIds)}]. {BundleLabel} {EvidenceDetails} Files: {string.Join(", ", EvidenceFiles)}";

    public string AutomationName =>
        $"{Source} to {Target}, {Domain}, {Scope}, {RelationshipCount:N0} relationship(s)";

    public string AutomationHelpText =>
        $"Directed architecture relationship. Kind: {RelationshipKind}. Domain: {Domain}. Scope: {Scope}. "
        + $"Evidence occurrences: {EvidenceCount:N0}. Contributing leaf edge IDs: {ContributingLeafEdgeIds.Count:N0}. "
        + $"Stable graph edge identity: {GraphEdgeId}. {BundleLabel}";

    [ObservableProperty]
    private bool isHighlighted;

    [ObservableProperty]
    private bool isSelected;

    private static Geometry CreateRouteGeometry(
        Geometry lineGeometry,
        Geometry arrowGeometry)
    {
        ArgumentNullException.ThrowIfNull(lineGeometry);
        ArgumentNullException.ThrowIfNull(arrowGeometry);

        // Nodify positions each connection from graph-space anchors; the Shape geometry stays local.
        var route = new GeometryGroup();
        route.Children.Add(lineGeometry);
        route.Children.Add(arrowGeometry);

        if (route.CanFreeze)
            route.Freeze();

        return route;
    }
}
