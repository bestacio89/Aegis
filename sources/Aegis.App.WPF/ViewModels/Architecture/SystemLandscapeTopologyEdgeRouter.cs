using System.Windows;
using System.Windows.Media;

namespace Aegis.Wpf.ViewModels.Architecture;

/// <summary>
/// Routes topology relationships deterministically while preserving every edge identity.
/// Reciprocal directions use opposite external corridors when a direct route is obstructed.
/// </summary>
internal static class SystemLandscapeTopologyEdgeRouter
{
    public static void Route(
        IReadOnlyList<SystemLandscapeTopologyNodeViewModel> nodes,
        IReadOnlyList<SystemLandscapeTopologyEdgeViewModel> edges)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(edges);

        var nodeById = nodes.ToDictionary(node => node.Id, StringComparer.Ordinal);
        var obstacles = nodes
            .Select(node => new Rect(node.Left, node.Top, node.Width, node.Height))
            .ToArray();

        var orderedGroups = edges
            .OrderBy(edge => edge.SourceNodeId, StringComparer.Ordinal)
            .ThenBy(edge => edge.TargetNodeId, StringComparer.Ordinal)
            .GroupBy(edge => (edge.SourceNodeId, edge.TargetNodeId))
            .ToArray();

        foreach (var group in orderedGroups)
        {
            var ordered = group
                .OrderBy(edge => edge.Domain, StringComparer.Ordinal)
                .ThenBy(edge => edge.Scope, StringComparer.Ordinal)
                .ThenBy(edge => edge.Id, StringComparer.Ordinal)
                .ToArray();

            for (var index = 0; index < ordered.Length; index++)
            {
                var edge = ordered[index];
                if (!nodeById.TryGetValue(edge.SourceNodeId, out var sourceNode)
                    || !nodeById.TryGetValue(edge.TargetNodeId, out var targetNode))
                {
                    edge.Route = Geometry.Empty;
                    edge.ArrowHead = Geometry.Empty;
                    continue;
                }

                var source = new Rect(sourceNode.Left, sourceNode.Top, sourceNode.Width, sourceNode.Height);
                var target = new Rect(targetNode.Left, targetNode.Top, targetNode.Width, targetNode.Height);
                var isSelfRelationship = string.Equals(
                    edge.SourceNodeId,
                    edge.TargetNodeId,
                    StringComparison.Ordinal);
                var routed = isSelfRelationship
                    ? DeterministicArchitectureGraphLayout.CreateSelfLoop(source, index)
                    : DeterministicArchitectureGraphLayout.CreateRoute(
                        source,
                        target,
                        obstacles,
                        index,
                        ordered.Length,
                        StringComparer.Ordinal.Compare(edge.SourceNodeId, edge.TargetNodeId) > 0);

                edge.Route = routed.Route;
                edge.ArrowHead = routed.ArrowHead;
            }
        }
    }
}