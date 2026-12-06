using System.Windows;
using System.Windows.Media;

namespace Aegis.Wpf.ViewModels.Architecture;

/// <summary>
/// Creates deterministic orthogonal routes for topology relationships.
/// Parallel relationships receive stable, separate routing tracks.
/// </summary>
internal static class SystemLandscapeTopologyEdgeRouter
{
    private const double ParallelTrackSpacing = 12;
    private const double SelfLoopOffset = 28;
    private const double ArrowLength = 10;
    private const double ArrowHalfWidth = 4.5;

    public static void Route(
        IReadOnlyList<SystemLandscapeTopologyNodeViewModel> nodes,
        IReadOnlyList<SystemLandscapeTopologyEdgeViewModel> edges)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(edges);

        var positions = nodes.ToDictionary(
            node => node.Id,
            node => new Rect(node.Left, node.Top, node.Width, node.Height),
            StringComparer.Ordinal);

        var orderedEdges = edges
            .OrderBy(edge => edge.SourceNodeId, StringComparer.Ordinal)
            .ThenBy(edge => edge.TargetNodeId, StringComparer.Ordinal)
            .ThenBy(edge => edge.Domain, StringComparer.Ordinal)
            .ThenBy(edge => edge.Scope, StringComparer.Ordinal)
            .ThenBy(edge => edge.Id, StringComparer.Ordinal)
            .ToArray();

        var trackGroups = orderedEdges
            .GroupBy(edge => (edge.SourceNodeId, edge.TargetNodeId))
            .ToDictionary(
                group => group.Key,
                group => group.OrderBy(edge => edge.Domain, StringComparer.Ordinal)
                    .ThenBy(edge => edge.Scope, StringComparer.Ordinal)
                    .ThenBy(edge => edge.Id, StringComparer.Ordinal)
                    .ToArray());

        foreach (var group in trackGroups.Values)
        {
            for (var index = 0; index < group.Length; index++)
            {
                var trackOffset = index * ParallelTrackSpacing;
                var edge = group[index];

                if (!positions.TryGetValue(edge.SourceNodeId, out var source)
                    || !positions.TryGetValue(edge.TargetNodeId, out var target))
                {
                    edge.Route = Geometry.Empty;
                    edge.ArrowHead = Geometry.Empty;
                    continue;
                }

                var points = string.Equals(edge.SourceNodeId, edge.TargetNodeId, StringComparison.Ordinal)
                    ? CreateSelfLoop(source, trackOffset)
                    : CreateConnection(source, target, trackOffset);

                edge.Route = CreatePolyline(points);
                edge.ArrowHead = CreateArrowHead(points[^2], points[^1]);
            }
        }
    }

    private static Point[] CreateConnection(Rect source, Rect target, double trackOffset)
    {
        if (source.Right <= target.Left)
        {
            var start = new Point(source.Right, source.Top + source.Height / 2);
            var end = new Point(target.Left, target.Top + target.Height / 2);
            var middleX = (start.X + end.X) / 2 + trackOffset;
            return
            [
                start,
                new Point(middleX, start.Y),
                new Point(middleX, end.Y),
                end
            ];
        }

        if (target.Right <= source.Left)
        {
            var start = new Point(source.Left, source.Top + source.Height / 2);
            var end = new Point(target.Right, target.Top + target.Height / 2);
            var middleX = (start.X + end.X) / 2 + trackOffset;
            return
            [
                start,
                new Point(middleX, start.Y),
                new Point(middleX, end.Y),
                end
            ];
        }

        var overlappingStart = new Point(source.Right, source.Top + source.Height / 2);
        var overlappingEnd = new Point(target.Right, target.Top + target.Height / 2);
        var outerTrack = Math.Max(source.Right, target.Right) + SelfLoopOffset + trackOffset;
        return
        [
            overlappingStart,
            new Point(outerTrack, overlappingStart.Y),
            new Point(outerTrack, overlappingEnd.Y),
            overlappingEnd
        ];
    }

    private static Point[] CreateSelfLoop(Rect node, double trackOffset)
    {
        var offset = SelfLoopOffset + Math.Abs(trackOffset);
        var start = new Point(node.Right, node.Top + node.Height / 2);
        var right = node.Right + offset;
        var top = node.Top - offset;

        return
        [
            start,
            new Point(right, start.Y),
            new Point(right, top),
            new Point(node.Left + node.Width / 2, top),
            new Point(node.Left + node.Width / 2, node.Top)
        ];
    }

    private static Geometry CreatePolyline(IReadOnlyList<Point> points)
    {
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(points[0], false, false);
            for (var index = 1; index < points.Count; index++)
                context.LineTo(points[index], true, false);
        }

        geometry.Freeze();
        return geometry;
    }

    private static Geometry CreateArrowHead(Point previous, Point tip)
    {
        var deltaX = tip.X - previous.X;
        var deltaY = tip.Y - previous.Y;
        var length = Math.Sqrt(deltaX * deltaX + deltaY * deltaY);
        if (length <= double.Epsilon)
            return Geometry.Empty;

        var directionX = deltaX / length;
        var directionY = deltaY / length;
        var perpendicularX = -directionY;
        var perpendicularY = directionX;
        var baseX = tip.X - directionX * ArrowLength;
        var baseY = tip.Y - directionY * ArrowLength;

        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(tip, true, true);
            context.LineTo(
                new Point(
                    baseX + perpendicularX * ArrowHalfWidth,
                    baseY + perpendicularY * ArrowHalfWidth),
                true,
                false);
            context.LineTo(
                new Point(
                    baseX - perpendicularX * ArrowHalfWidth,
                    baseY - perpendicularY * ArrowHalfWidth),
                true,
                false);
        }

        geometry.Freeze();
        return geometry;
    }
}
