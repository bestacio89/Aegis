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

    public static ClusteredLayout CreateClusteredLayout(
        IReadOnlyList<string> clusterOrder,
        IReadOnlyDictionary<string, IReadOnlyList<string>> orderedNodesByCluster,
        IReadOnlyList<(string SourceId, string TargetId)> relationships,
        double nodeWidth,
        double nodeHeight)
    {
        ArgumentNullException.ThrowIfNull(clusterOrder);
        ArgumentNullException.ThrowIfNull(orderedNodesByCluster);
        ArgumentNullException.ThrowIfNull(relationships);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(nodeWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(nodeHeight);

        const double clusterPadding = 20;
        const double clusterHeaderHeight = 42;
        const double clusterBottomPadding = 18;
        const double nodeGapX = 20;
        const double nodeGapY = 18;
        const double clusterGapY = 76;
        const double rankGapX = 208;
        const double originX = 32;
        const double originY = 88;

        var groups = clusterOrder
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var groupOrder = groups
            .Select((group, index) => (group, index))
            .ToDictionary(item => item.group, item => item.index, StringComparer.Ordinal);
        var groupByNode = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var group in groups)
        {
            if (!orderedNodesByCluster.TryGetValue(group, out var members))
                continue;
            foreach (var member in members)
                groupByNode[member] = group;
        }

        var adjacency = groups.ToDictionary(
            group => group,
            _ => new SortedSet<string>(StringComparer.Ordinal),
            StringComparer.Ordinal);
        foreach (var relationship in relationships
            .Distinct()
            .OrderBy(item => item.SourceId, StringComparer.Ordinal)
            .ThenBy(item => item.TargetId, StringComparer.Ordinal))
        {
            if (!groupByNode.TryGetValue(relationship.SourceId, out var sourceGroup)
                || !groupByNode.TryGetValue(relationship.TargetId, out var targetGroup)
                || string.Equals(sourceGroup, targetGroup, StringComparison.Ordinal))
                continue;
            adjacency[sourceGroup].Add(targetGroup);
        }

        var componentIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        var lowLink = new Dictionary<string, int>(StringComparer.Ordinal);
        var stack = new Stack<string>();
        var onStack = new HashSet<string>(StringComparer.Ordinal);
        var components = new List<string[]>();
        var nextIndex = 0;

        void Visit(string node)
        {
            componentIndex[node] = nextIndex;
            lowLink[node] = nextIndex;
            nextIndex++;
            stack.Push(node);
            onStack.Add(node);

            foreach (var neighbour in adjacency[node])
            {
                if (!componentIndex.ContainsKey(neighbour))
                {
                    Visit(neighbour);
                    lowLink[node] = Math.Min(lowLink[node], lowLink[neighbour]);
                }
                else if (onStack.Contains(neighbour))
                {
                    lowLink[node] = Math.Min(lowLink[node], componentIndex[neighbour]);
                }
            }

            if (lowLink[node] != componentIndex[node])
                return;

            var members = new List<string>();
            string member;
            do
            {
                member = stack.Pop();
                onStack.Remove(member);
                members.Add(member);
            }
            while (!string.Equals(member, node, StringComparison.Ordinal));

            components.Add(members.OrderBy(value => value, StringComparer.Ordinal).ToArray());
        }

        foreach (var group in groups)
        {
            if (!componentIndex.ContainsKey(group))
                Visit(group);
        }

        var componentByGroup = new Dictionary<string, string>(StringComparer.Ordinal);
        var componentKeys = new List<string>(components.Count);
        foreach (var component in components)
        {
            var key = $"component:{componentKeys.Count:D4}";
            componentKeys.Add(key);
            foreach (var group in component)
                componentByGroup[group] = key;
        }

        var componentEdges = componentKeys.ToDictionary(
            key => key,
            _ => new SortedSet<string>(StringComparer.Ordinal),
            StringComparer.Ordinal);
        var inDegree = componentKeys.ToDictionary(key => key, _ => 0, StringComparer.Ordinal);
        foreach (var group in groups)
        {
            var sourceComponent = componentByGroup[group];
            foreach (var targetGroup in adjacency[group])
            {
                var targetComponent = componentByGroup[targetGroup];
                if (string.Equals(sourceComponent, targetComponent, StringComparison.Ordinal)
                    || !componentEdges[sourceComponent].Add(targetComponent))
                    continue;
                inDegree[targetComponent]++;
            }
        }

        var rankByComponent = componentKeys.ToDictionary(key => key, _ => 0, StringComparer.Ordinal);
        var ready = new SortedSet<string>(
            componentKeys.Where(key => inDegree[key] == 0),
            StringComparer.Ordinal);
        while (ready.Count > 0)
        {
            var current = ready.Min!;
            ready.Remove(current);
            foreach (var target in componentEdges[current])
            {
                rankByComponent[target] = Math.Max(
                    rankByComponent[target],
                    rankByComponent[current] + 1);
                inDegree[target]--;
                if (inDegree[target] == 0)
                    ready.Add(target);
            }
        }

        var rankByGroup = groups.ToDictionary(
            group => group,
            group => rankByComponent[componentByGroup[group]],
            StringComparer.Ordinal);
        var clustersByRank = groups
            .GroupBy(group => rankByGroup[group])
            .OrderBy(group => group.Key)
            .ToArray();

        var clusterDimensions = new Dictionary<string, (int Columns, int Rows, double Width, double Height)>(
            StringComparer.Ordinal);
        foreach (var group in groups)
        {
            var count = orderedNodesByCluster.TryGetValue(group, out var members)
                ? members.Count
                : 0;
            var columns = Math.Min(2, Math.Max(1, count));
            var rows = count == 0 ? 1 : (int)Math.Ceiling(count / (double)columns);
            var width = clusterPadding * 2
                + columns * nodeWidth
                + Math.Max(0, columns - 1) * nodeGapX;
            var height = clusterHeaderHeight
                + rows * nodeHeight
                + Math.Max(0, rows - 1) * nodeGapY
                + clusterBottomPadding;
            clusterDimensions[group] = (columns, rows, width, height);
        }

        var rankHeights = clustersByRank.ToDictionary(
            rank => rank.Key,
            rank => rank.Sum(group => clusterDimensions[group].Height)
                + Math.Max(0, rank.Count() - 1) * clusterGapY);
        var maximumRankHeight = rankHeights.Values.DefaultIfEmpty(0).Max();
        var rankWidths = clustersByRank.ToDictionary(
            rank => rank.Key,
            rank => rank.Max(group => clusterDimensions[group].Width));
        var rankLefts = new Dictionary<int, double>();
        var nextLeft = originX;
        foreach (var rank in clustersByRank)
        {
            rankLefts[rank.Key] = nextLeft;
            nextLeft += rankWidths[rank.Key] + rankGapX;
        }

        var nodePositions = new Dictionary<string, Point>(StringComparer.Ordinal);
        var clusterLayouts = new List<ClusterLayout>(groups.Length);
        foreach (var rank in clustersByRank)
        {
            var cursorTop = originY + (maximumRankHeight - rankHeights[rank.Key]) / 2;
            foreach (var group in rank.OrderBy(value => groupOrder[value]))
            {
                var dimensions = clusterDimensions[group];
                var left = rankLefts[rank.Key]
                    + (rankWidths[rank.Key] - dimensions.Width) / 2;
                var top = cursorTop;
                var members = orderedNodesByCluster.GetValueOrDefault(group, []);
                for (var index = 0; index < members.Count; index++)
                {
                    var column = index % dimensions.Columns;
                    var row = index / dimensions.Columns;
                    nodePositions[members[index]] = new Point(
                        left + clusterPadding + column * (nodeWidth + nodeGapX),
                        top + clusterHeaderHeight + row * (nodeHeight + nodeGapY));
                }

                clusterLayouts.Add(new ClusterLayout(
                    group,
                    left,
                    top,
                    dimensions.Width,
                    dimensions.Height,
                    members.Count,
                    rank.Key));
                cursorTop += dimensions.Height + clusterGapY;
            }
        }

        return new ClusteredLayout(
            nodePositions,
            clusterLayouts.AsReadOnly(),
            Math.Max(960, nextLeft - rankGapX + 32),
            Math.Max(520, originY + maximumRankHeight + 32));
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
        if (sourceToRight)
        {
            var horizontalDistance = end.X - start.X;
            if (horizontalDistance >= Clearance * 4)
            {
                var controlDistance = Math.Max(36, horizontalDistance * 0.42);
                var curveOffset = trackOffset - Math.Min(28, horizontalDistance * 0.08);
                var control1 = new Point(
                    start.X + controlDistance,
                    start.Y + curveOffset);
                var control2 = new Point(
                    end.X - controlDistance,
                    end.Y + curveOffset);
                if (IsBezierClear(start, control1, control2, end, relevantObstacles))
                {
                    var curvedRoute = CreateBezier(start, control1, control2, end);
                    var curvedArrow = CreateArrowHead(control2, end);
                    return new RoutedGeometry(curvedRoute, curvedArrow);
                }
            }
        }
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

        var route = CreateRoundedPolyline(selected);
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

        var route = CreateRoundedPolyline(points);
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

    private static bool IsBezierClear(
        Point start,
        Point control1,
        Point control2,
        Point end,
        IReadOnlyList<Rect> obstacles)
    {
        if (obstacles.Count == 0)
            return true;

        var approximateLength = Math.Abs(end.X - start.X) + Math.Abs(end.Y - start.Y)
            + Math.Abs(control1.Y - start.Y) + Math.Abs(control2.Y - end.Y);
        var sampleCount = Math.Max(64, (int)Math.Ceiling(approximateLength / 4));
        for (var index = 1; index < sampleCount; index++)
        {
            var t = index / (double)sampleCount;
            var inverse = 1 - t;
            var point = new Point(
                inverse * inverse * inverse * start.X
                    + 3 * inverse * inverse * t * control1.X
                    + 3 * inverse * t * t * control2.X
                    + t * t * t * end.X,
                inverse * inverse * inverse * start.Y
                    + 3 * inverse * inverse * t * control1.Y
                    + 3 * inverse * t * t * control2.Y
                    + t * t * t * end.Y);

            foreach (var obstacle in obstacles)
            {
                var clearanceBounds = obstacle;
                clearanceBounds.Inflate(2, 2);
                if (clearanceBounds.Contains(point))
                    return false;
            }
        }

        return true;
    }

    private static Geometry CreateBezier(
        Point start,
        Point control1,
        Point control2,
        Point end)
    {
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(start, false, false);
            context.BezierTo(control1, control2, end, true, false);
        }

        geometry.Freeze();
        return geometry;
    }

    private static Geometry CreateRoundedPolyline(IReadOnlyList<Point> points)
    {
        if (points.Count < 2)
            throw new ArgumentException("A route requires at least two points.", nameof(points));

        const double maximumCornerRadius = 8;
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(points[0], false, false);
            for (var index = 1; index < points.Count - 1; index++)
            {
                var previous = points[index - 1];
                var corner = points[index];
                var next = points[index + 1];
                var incomingX = corner.X - previous.X;
                var incomingY = corner.Y - previous.Y;
                var outgoingX = next.X - corner.X;
                var outgoingY = next.Y - corner.Y;
                var incomingLength = Math.Sqrt(incomingX * incomingX + incomingY * incomingY);
                var outgoingLength = Math.Sqrt(outgoingX * outgoingX + outgoingY * outgoingY);
                if (incomingLength <= double.Epsilon || outgoingLength <= double.Epsilon)
                    continue;

                var radius = Math.Min(
                    maximumCornerRadius,
                    Math.Min(incomingLength / 2, outgoingLength / 2));
                var entry = new Point(
                    corner.X - incomingX / incomingLength * radius,
                    corner.Y - incomingY / incomingLength * radius);
                var exit = new Point(
                    corner.X + outgoingX / outgoingLength * radius,
                    corner.Y + outgoingY / outgoingLength * radius);

                context.LineTo(entry, true, false);
                context.QuadraticBezierTo(corner, exit, true, false);
            }

            context.LineTo(points[^1], true, false);
        }

        geometry.Freeze();
        return geometry;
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

    internal sealed record ClusterLayout(
        string Name,
        double Left,
        double Top,
        double Width,
        double Height,
        int NodeCount,
        int DependencyRank);

    internal sealed record ClusteredLayout(
        IReadOnlyDictionary<string, Point> NodePositions,
        IReadOnlyList<ClusterLayout> Clusters,
        double Width,
        double Height);

    internal sealed record RoutedGeometry(Geometry Route, Geometry ArrowHead);
    internal sealed record NormalizedGeometry(
        double Left,
        double Top,
        Geometry Route,
        Geometry Arrow,
        Rect Bounds);
}
