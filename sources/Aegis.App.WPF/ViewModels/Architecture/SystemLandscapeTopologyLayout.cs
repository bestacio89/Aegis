using System.Windows;
using System.Windows.Media;

namespace Aegis.Wpf.ViewModels.Architecture;

/// <summary>
/// Deterministic hierarchy-first placement and orthogonal routing for the system landscape.
/// Node placement uses graph connectivity only for stable sibling ordering, never relationship multiplicity.
/// </summary>
public static class SystemLandscapeTopologyLayout
{
    private const double Margin = 36;
    private const double NodeWidth = 220;
    private const double NodeHeight = 76;
    private const double NodeGap = 22;
    private const double RowGap = 32;
    private const double RegionGap = 44;
    private const double RegionHeaderHeight = 42;

    public static Size Arrange(
        IReadOnlyList<SystemLandscapeTopologyNodeViewModel> nodes,
        IReadOnlyList<SystemLandscapeTopologyEdgeViewModel> edges)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(edges);

        var regions = nodes.Where(node => node.IsRegion)
            .OrderBy(node => node.Id, StringComparer.Ordinal)
            .ToDictionary(node => node.Id, StringComparer.Ordinal);

        var parentById = regions.Values.ToDictionary(
            region => region.Id,
            region => region.ParentRegionId is not null && regions.ContainsKey(region.ParentRegionId)
                ? region.ParentRegionId
                : null,
            StringComparer.Ordinal);

        foreach (var id in FindCyclicRegions(parentById, regions))
            parentById[id] = null;

        var childrenByParent = parentById
            .Where(pair => pair.Value is not null)
            .GroupBy(pair => pair.Value!, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group.Select(pair => regions[pair.Key]).ToArray(),
                StringComparer.Ordinal);

        var codeByParent = nodes.Where(node => !node.IsRegion
                && node.ParentRegionId is not null
                && regions.ContainsKey(node.ParentRegionId))
            .GroupBy(node => node.ParentRegionId!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);

        var laneByNodeId = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var region in regions.Values)
            laneByNodeId[region.Id] = region.ParentRegionId is not null && parentById[region.Id] is not null
                ? $"regions:{parentById[region.Id]}"
                : "$roots";

        foreach (var node in nodes.Where(node => !node.IsRegion))
        {
            var hasParent = node.ParentRegionId is not null && regions.ContainsKey(node.ParentRegionId);
            laneByNodeId[node.Id] = hasParent
                ? $"code:{node.ParentRegionId}"
                : $"unowned:{node.Category}";
        }

        var laneOrder = laneByNodeId.Values.Distinct(StringComparer.Ordinal)
            .OrderBy(lane => lane, StringComparer.Ordinal)
            .ToArray();
        var orderedLanes = DeterministicArchitectureGraphLayout.OrderWithinLanes(
            laneOrder,
            laneByNodeId,
            edges.Select(edge => (edge.SourceNodeId, edge.TargetNodeId)).ToArray());

        foreach (var parentId in childrenByParent.Keys.ToArray())
        {
            var lane = $"regions:{parentId}";
            childrenByParent[parentId] = orderedLanes.GetValueOrDefault(lane, [])
                .Select(id => regions[id])
                .ToArray();
        }

        foreach (var parentId in codeByParent.Keys.ToArray())
        {
            var lane = $"code:{parentId}";
            var nodesById = codeByParent[parentId].ToDictionary(node => node.Id, StringComparer.Ordinal);
            codeByParent[parentId] = orderedLanes.GetValueOrDefault(lane, [])
                .Select(id => nodesById[id])
                .ToArray();
        }

        var measured = MeasureRegions(regions, childrenByParent, codeByParent, parentById);
        var roots = orderedLanes.GetValueOrDefault("$roots", [])
            .Select(id => regions[id])
            .ToArray();

        var nextTop = Margin;
        var rootPlacements = new List<(string RegionId, double Left, double Top)>(roots.Length);
        foreach (var root in roots)
        {
            rootPlacements.Add((root.Id, Margin, nextTop));
            nextTop += measured[root.Id].Height + RegionGap;
        }

        var placementStack = new Stack<(string RegionId, double Left, double Top)>();
        for (var index = rootPlacements.Count - 1; index >= 0; index--)
            placementStack.Push(rootPlacements[index]);

        while (placementStack.Count > 0)
        {
            var (regionId, left, top) = placementStack.Pop();
            var region = regions[regionId];
            var size = measured[regionId];
            region.Left = left;
            region.Top = top;
            region.Width = size.Width;
            region.Height = size.Height;

            var code = codeByParent.GetValueOrDefault(regionId) ?? [];
            var columns = code.Length == 0 ? 0 : Math.Min(4, code.Length);
            var rows = columns == 0 ? 0 : (int)Math.Ceiling(code.Length / (double)columns);
            var codeHeight = rows == 0 ? 0 : rows * NodeHeight + (rows - 1) * RowGap;

            for (var index = 0; index < code.Length; index++)
            {
                var row = index / columns;
                var column = index % columns;
                code[index].Left = left + Margin + column * (NodeWidth + NodeGap);
                code[index].Top = top + RegionHeaderHeight + Margin + row * (NodeHeight + RowGap);
            }

            var children = childrenByParent.GetValueOrDefault(regionId) ?? [];
            var childTop = top + RegionHeaderHeight + Margin + codeHeight
                + (codeHeight > 0 && children.Length > 0 ? RegionGap : 0);
            var childPlacements = new List<(string RegionId, double Left, double Top)>(children.Length);
            foreach (var child in children)
            {
                childPlacements.Add((child.Id, left + Margin, childTop));
                childTop += measured[child.Id].Height + RegionGap;
            }

            for (var index = childPlacements.Count - 1; index >= 0; index--)
                placementStack.Push(childPlacements[index]);
        }

        PlaceUnowned(nodes, regions.Keys.ToHashSet(StringComparer.Ordinal), orderedLanes, ref nextTop);
        SystemLandscapeTopologyEdgeRouter.Route(nodes, edges);

        var right = nodes.Count == 0 ? Margin : nodes.Max(node => node.Left + node.Width);
        var bottom = nodes.Count == 0 ? Margin : nodes.Max(node => node.Top + node.Height);
        foreach (var edge in edges)
        {
            if (!edge.Route.Bounds.IsEmpty)
            {
                right = Math.Max(right, edge.Route.Bounds.Right);
                bottom = Math.Max(bottom, edge.Route.Bounds.Bottom);
            }
            if (!edge.ArrowHead.Bounds.IsEmpty)
            {
                right = Math.Max(right, edge.ArrowHead.Bounds.Right);
                bottom = Math.Max(bottom, edge.ArrowHead.Bounds.Bottom);
            }
        }

        return new Size(Math.Max(1, right + Margin), Math.Max(1, bottom + Margin));
    }

    private static Dictionary<string, Size> MeasureRegions(
        IReadOnlyDictionary<string, SystemLandscapeTopologyNodeViewModel> regions,
        IReadOnlyDictionary<string, SystemLandscapeTopologyNodeViewModel[]> childrenByParent,
        IReadOnlyDictionary<string, SystemLandscapeTopologyNodeViewModel[]> codeByParent,
        IReadOnlyDictionary<string, string?> parentById)
    {
        var roots = regions.Keys.Where(id => parentById[id] is null)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();
        var postOrder = new List<string>(regions.Count);
        var stack = new Stack<(string Id, bool Visited)>();
        foreach (var root in roots.Reverse())
            stack.Push((root, false));

        while (stack.Count > 0)
        {
            var (id, visited) = stack.Pop();
            if (visited)
            {
                postOrder.Add(id);
                continue;
            }

            stack.Push((id, true));
            var children = childrenByParent.GetValueOrDefault(id) ?? [];
            for (var index = children.Length - 1; index >= 0; index--)
                stack.Push((children[index].Id, false));
        }

        var measured = new Dictionary<string, Size>(StringComparer.Ordinal);
        foreach (var regionId in postOrder)
        {
            var code = codeByParent.GetValueOrDefault(regionId) ?? [];
            var childRegions = childrenByParent.GetValueOrDefault(regionId) ?? [];
            var columns = code.Length == 0 ? 0 : Math.Min(4, code.Length);
            var rows = columns == 0 ? 0 : (int)Math.Ceiling(code.Length / (double)columns);
            var codeWidth = columns == 0 ? 0 : columns * NodeWidth + (columns - 1) * NodeGap;
            var codeHeight = rows == 0 ? 0 : rows * NodeHeight + (rows - 1) * RowGap;
            var childSizes = childRegions.Select(child => measured[child.Id]).ToArray();
            var childWidth = childSizes.Length == 0 ? 0 : childSizes.Max(size => size.Width);
            var childHeight = childSizes.Sum(size => size.Height)
                + Math.Max(0, childSizes.Length - 1) * RegionGap;
            var contentWidth = Math.Max(codeWidth, childWidth);
            var contentHeight = codeHeight
                + (codeHeight > 0 && childHeight > 0 ? RegionGap : 0)
                + childHeight;
            measured.Add(regionId, new Size(
                Math.Max(NodeWidth, contentWidth) + 2 * Margin,
                RegionHeaderHeight + 2 * Margin + contentHeight));
        }

        return measured;
    }

    private static HashSet<string> FindCyclicRegions(
        IReadOnlyDictionary<string, string?> parentById,
        IReadOnlyDictionary<string, SystemLandscapeTopologyNodeViewModel> regions)
    {
        var cyclic = new HashSet<string>(StringComparer.Ordinal);
        foreach (var region in regions.Values)
        {
            var path = new List<string>();
            var positions = new Dictionary<string, int>(StringComparer.Ordinal);
            var currentId = region.Id;

            while (regions.ContainsKey(currentId))
            {
                if (positions.TryGetValue(currentId, out var cycleStart))
                {
                    foreach (var id in path.Skip(cycleStart))
                        cyclic.Add(id);
                    break;
                }

                positions[currentId] = path.Count;
                path.Add(currentId);
                if (parentById[currentId] is not { } parentId)
                    break;
                currentId = parentId;
            }
        }

        return cyclic;
    }

    private static void PlaceUnowned(
        IReadOnlyList<SystemLandscapeTopologyNodeViewModel> nodes,
        IReadOnlySet<string> regionIds,
        IReadOnlyDictionary<string, IReadOnlyList<string>> orderedLanes,
        ref double nextTop)
    {
        var unowned = nodes.Where(node => !node.IsRegion
                && (node.ParentRegionId is null || !regionIds.Contains(node.ParentRegionId)))
            .GroupBy(node => node.Category, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal);

        foreach (var category in unowned)
        {
            var lane = $"unowned:{category.Key}";
            var nodeById = category.ToDictionary(node => node.Id, StringComparer.Ordinal);
            var ordered = orderedLanes.GetValueOrDefault(lane, [])
                .Select(id => nodeById[id])
                .ToArray();

            for (var index = 0; index < ordered.Length; index++)
            {
                ordered[index].Left = Margin + index * (NodeWidth + NodeGap);
                ordered[index].Top = nextTop + RegionHeaderHeight + Margin;
            }

            nextTop += RegionHeaderHeight + Margin + NodeHeight + RegionGap;
        }
    }

    private static Geometry Translate(Geometry geometry, double x, double y)
    {
        if (geometry == Geometry.Empty || geometry.Bounds.IsEmpty)
            return Geometry.Empty;

        var translated = geometry.Clone();
        translated.Transform = new TranslateTransform(x, y);
        translated.Freeze();
        return translated;
    }
}
