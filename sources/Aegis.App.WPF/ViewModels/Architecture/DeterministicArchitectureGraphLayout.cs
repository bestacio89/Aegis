using System.Windows;
using System.Windows.Media;

namespace Aegis.Wpf.ViewModels.Architecture;

/// <summary>
/// Provides deterministic ordering and orthogonal routing for architecture graph projections.
/// All inputs are resolved presentation data; this class does not infer graph semantics.
/// </summary>
internal static class DeterministicArchitectureGraphLayout
{
    private const double TrackSpacing = 18;
    private const double Clearance = 14;
    private const double ArrowLength = 10;
    private const double ArrowHalfWidth = 4.5;
    private const int OrderingPasses = 4;

    public static IReadOnlyDictionary<string, IReadOnlyList<string>> OrderWithinLanes(
        IReadOnlyList<string> laneOrder,
        IReadOnlyDictionary<string, string> laneByNodeId,
        IReadOnlyList<(string SourceId, string TargetId)> relationships)
    {
        ArgumentNullException.ThrowIfNull(laneOrder);
        ArgumentNullException.ThrowIfNull(laneByNodeId);
        ArgumentNullException.ThrowIfNull(relationships);

        var lanes = laneOrder.Distinct(StringComparer.Ordinal)
            .ToDictionary(
                lane => lane,
                lane => laneByNodeId
                    .Where(pair => string.Equals(pair.Value, lane, StringComparison.Ordinal))
                    .Select(pair => pair.Key)
                    .OrderBy(id => id, StringComparer.Ordinal)
                    .ToList(),
                StringComparer.Ordinal);

        var lanePositions = laneOrder
            .Select((value, index) => (value, index))
            .ToDictionary(item => item.value, item => item.index, StringComparer.Ordinal);
        var uniqueRelationships = relationships
            .Distinct()
            .OrderBy(item => item.SourceId, StringComparer.Ordinal)
            .ThenBy(item => item.TargetId, StringComparer.Ordinal)
            .ToArray();
        var positions = BuildPositions(lanes, laneOrder);
        for (var pass = 0; pass < OrderingPasses; pass++)
        {
            var forward = pass % 2 == 0;
            IEnumerable<string> orderedLanes = forward ? laneOrder : laneOrder.Reverse();
            foreach (var lane in orderedLanes)
            {
                if (!lanes.TryGetValue(lane, out var members) || members.Count < 2)
                    continue;

                var currentPositions = members
                    .Select((id, index) => (id, index))
                    .ToDictionary(item => item.id, item => item.index, StringComparer.Ordinal);

                members.Sort((left, right) =>
                {
                    var leftRank = GetNeighbourMedian(left, lane, forward, laneByNodeId, uniqueRelationships, positions, lanePositions);
                    var rightRank = GetNeighbourMedian(right, lane, forward, laneByNodeId, uniqueRelationships, positions, lanePositions);
                    var comparison = leftRank.CompareTo(rightRank);
                    if (comparison != 0)
                        return comparison;

                    comparison = currentPositions[left].CompareTo(currentPositions[right]);
                    return comparison != 0 ? comparison : StringComparer.Ordinal.Compare(left, right);
                });

                RebuildPositions(positions, lanes, laneOrder);
            }
        }

        return lanes.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<string>)Array.AsReadOnly(pair.Value.ToArray()),
            StringComparer.Ordinal);
    }

    public static RoutedGeometry CreateRoute(
        Rect source,
        Rect target,
        IReadOnlyList<Rect> obstacles,
        int parallelIndex,
        int parallelCount,
        bool preferBottomCorridor = false)
    {
        ArgumentNullException.ThrowIfNull(obstacles);

        var sourceToRight = target.Left >= source.Right;
        var start = sourceToRight
            ? new Point(source.Right, source.Top + source.Height / 2)
            : new Point(source.Left, source.Top + source.Height / 2);
        var end = sourceToRight
            ? new Point(target.Left, target.Top + target.Height / 2)
            : new Point(target.Right, target.Top + target.Height / 2);

        var relevantObstacles = obstacles
            .Where(rectangle => !rectangle.IsEmpty
                && !Contains(rectangle, source)
                && !Contains(rectangle, target))
            .ToArray();

        var trackOffset = (parallelIndex - (parallelCount - 1) / 2d) * TrackSpacing;
        var candidates = new List<Point[]>();

        if (sourceToRight)
        {
            var midpoint = (start.X + end.X) / 2;
            var firstTrack = midpoint + trackOffset;
            var secondTrack = midpoint - trackOffset - TrackSpacing;
            if (firstTrack > start.X + Clearance && firstTrack < end.X - Clearance)
                candidates.Add([start, new Point(firstTrack, start.Y), new Point(firstTrack, end.Y), end]);
            if (secondTrack > start.X + Clearance && secondTrack < end.X - Clearance)
                candidates.Add([start, new Point(secondTrack, start.Y), new Point(secondTrack, end.Y), end]);
        }

        var allBounds = source;
        allBounds.Union(target);
        foreach (var obstacle in relevantObstacles)
            allBounds.Union(obstacle);

        var maximumTrackOffset = (parallelCount - 1) / 2d * TrackSpacing;
        var topTrack = allBounds.Top - Clearance - maximumTrackOffset + trackOffset;
        var bottomTrack = allBounds.Bottom + Clearance + maximumTrackOffset + trackOffset;
        var firstOuterTrack = preferBottomCorridor ? bottomTrack : topTrack;
        var secondOuterTrack = preferBottomCorridor ? topTrack : bottomTrack;
        candidates.Add([start, new Point(start.X, firstOuterTrack), new Point(end.X, firstOuterTrack), end]);
        candidates.Add([start, new Point(start.X, secondOuterTrack), new Point(end.X, secondOuterTrack), end]);

        var rightCorridor = allBounds.Right + Clearance + maximumTrackOffset + trackOffset;
        var leftCorridor = allBounds.Left - Clearance - maximumTrackOffset + trackOffset;
        candidates.Add([start, new Point(rightCorridor, start.Y), new Point(rightCorridor, end.Y), end]);
        candidates.Add([start, new Point(leftCorridor, start.Y), new Point(leftCorridor, end.Y), end]);

        var selected = candidates.FirstOrDefault(candidate => IsClear(candidate, relevantObstacles));
        if (selected is null)
        {
            var outerX = sourceToRight ? rightCorridor + Clearance : leftCorridor - Clearance;
            var preferredTrack = preferBottomCorridor ? bottomTrack : topTrack;
            var alternateTrack = preferBottomCorridor ? topTrack : bottomTrack;
            var outerY = (parallelIndex % 2 == 0 ? preferredTrack : alternateTrack)
                + (parallelIndex / 2) * TrackSpacing * (parallelIndex % 2 == 0 ? -1 : 1);
            selected =
            [
                start,
                new Point(start.X, outerY),
                new Point(outerX, outerY),
                new Point(outerX, end.Y),
                end
            ];
        }

        var route = CreatePolyline(selected);
        var arrow = CreateArrowHead(selected[^2], selected[^1]);
        return new RoutedGeometry(route, arrow);
    }

    public static RoutedGeometry CreateSelfLoop(Rect node, int parallelIndex)
    {
        if (node.IsEmpty)
            throw new ArgumentException("A self-loop requires a non-empty node rectangle.", nameof(node));
        if (parallelIndex < 0)
            throw new ArgumentOutOfRangeException(nameof(parallelIndex));

        var offset = Clearance + parallelIndex * TrackSpacing;
        var start = new Point(node.Right, node.Top + node.Height / 2);
        var end = new Point(node.Left + node.Width / 2, node.Top);
        var outerRight = node.Right + offset;
        var outerTop = node.Top - offset;
        Point[] points =
        [
            start,
            new Point(outerRight, start.Y),
            new Point(outerRight, outerTop),
            new Point(end.X, outerTop),
            end
        ];

        var route = CreatePolyline(points);
        var arrow = CreateArrowHead(points[^2], points[^1]);
        return new RoutedGeometry(route, arrow);
    }

    public static NormalizedGeometry Normalize(Geometry route, Geometry arrow)
    {
        var bounds = route.Bounds;
        bounds.Union(arrow.Bounds);
        var normalizedRoute = route.Clone();
        var normalizedArrow = arrow.Clone();
        var transform = new TranslateTransform(-bounds.Left, -bounds.Top);
        normalizedRoute.Transform = transform;
        normalizedArrow.Transform = transform;
        normalizedRoute.Freeze();
        normalizedArrow.Freeze();
        return new NormalizedGeometry(bounds.Left, bounds.Top, normalizedRoute, normalizedArrow, bounds);
    }

    private static double GetNeighbourMedian(
        string nodeId,
        string lane,
        bool forward,
        IReadOnlyDictionary<string, string> laneByNodeId,
        IReadOnlyList<(string SourceId, string TargetId)> relationships,
        IReadOnlyDictionary<string, int> positions,
        IReadOnlyDictionary<string, int> lanePositions)
    {
        var currentLaneIndex = lanePositions[lane];
        var neighbourPositions = new List<int>();

        foreach (var relationship in relationships)
        {
            string? neighbour = null;
            if (string.Equals(relationship.SourceId, nodeId, StringComparison.Ordinal))
                neighbour = relationship.TargetId;
            else if (string.Equals(relationship.TargetId, nodeId, StringComparison.Ordinal))
                neighbour = relationship.SourceId;

            if (neighbour is null
                || !positions.TryGetValue(neighbour, out var position)
                || !laneByNodeId.TryGetValue(neighbour, out var neighbourLane)
                || !lanePositions.TryGetValue(neighbourLane, out var neighbourLaneIndex))
                continue;

            if (forward && neighbourLaneIndex >= currentLaneIndex)
                continue;
            if (!forward && neighbourLaneIndex <= currentLaneIndex)
                continue;

            neighbourPositions.Add(position);
        }

        if (neighbourPositions.Count == 0)
            return double.PositiveInfinity;

        neighbourPositions.Sort();
        var middle = neighbourPositions.Count / 2;
        return neighbourPositions.Count % 2 == 0
            ? (neighbourPositions[middle - 1] + neighbourPositions[middle]) / 2d
            : neighbourPositions[middle];
    }

    private static Dictionary<string, int> BuildPositions(
        IReadOnlyDictionary<string, List<string>> lanes,
        IReadOnlyList<string> laneOrder)
    {
        var positions = new Dictionary<string, int>(StringComparer.Ordinal);
        RebuildPositions(positions, lanes, laneOrder);
        return positions;
    }

    private static void RebuildPositions(
        IDictionary<string, int> positions,
        IReadOnlyDictionary<string, List<string>> lanes,
        IReadOnlyList<string> laneOrder)
    {
        positions.Clear();
        var position = 0;
        foreach (var lane in laneOrder)
        {
            if (!lanes.TryGetValue(lane, out var members))
                continue;
            foreach (var id in members)
                positions[id] = position++;
        }
    }

    private static bool Contains(Rect container, Rect contained) =>
        container.Left <= contained.Left
        && container.Top <= contained.Top
        && container.Right >= contained.Right
        && container.Bottom >= contained.Bottom;

    private static bool IsClear(IReadOnlyList<Point> points, IReadOnlyList<Rect> obstacles)
    {
        for (var index = 1; index < points.Count; index++)
        {
            var start = points[index - 1];
            var end = points[index];
            foreach (var obstacle in obstacles)
            {
                var left = obstacle.Left + 0.5;
                var right = obstacle.Right - 0.5;
                var top = obstacle.Top + 0.5;
                var bottom = obstacle.Bottom - 0.5;
                var horizontal = Math.Abs(start.Y - end.Y) < 0.001;
                var vertical = Math.Abs(start.X - end.X) < 0.001;

                if (horizontal
                    && start.Y > top && start.Y < bottom
                    && Math.Max(Math.Min(start.X, end.X), left) < Math.Min(Math.Max(start.X, end.X), right))
                    return false;

                if (vertical
                    && start.X > left && start.X < right
                    && Math.Max(Math.Min(start.Y, end.Y), top) < Math.Min(Math.Max(start.Y, end.Y), bottom))
                    return false;
            }
        }

        return true;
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
            context.LineTo(new Point(
                baseX + perpendicularX * ArrowHalfWidth,
                baseY + perpendicularY * ArrowHalfWidth), true, false);
            context.LineTo(new Point(
                baseX - perpendicularX * ArrowHalfWidth,
                baseY - perpendicularY * ArrowHalfWidth), true, false);
        }

        geometry.Freeze();
        return geometry;
    }

    internal sealed record RoutedGeometry(Geometry Route, Geometry ArrowHead);
    internal sealed record NormalizedGeometry(
        double Left,
        double Top,
        Geometry Route,
        Geometry Arrow,
        Rect Bounds);
}
