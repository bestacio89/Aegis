namespace Aegis.Wpf.ViewModels.Architecture;

/// <summary>
/// Projects the existing system landscape hierarchy into an immutable,
/// presentation-only tree. It does not infer ownership or C4 abstractions.
/// </summary>
public sealed class ArchitectureExplorerProjectionBuilder
{
    public ArchitectureExplorerNodeViewModel Build(SystemLandscapeViewModel landscape)
    {
        ArgumentNullException.ThrowIfNull(landscape);

        var orderedRegions = BuildRegionPostOrder(landscape.RootRegions);
        var projectedRegions = new Dictionary<string, ArchitectureExplorerNodeViewModel>(
            StringComparer.Ordinal);

        foreach (var region in orderedRegions)
        {
            var children = new List<ArchitectureExplorerNodeViewModel>();

            foreach (var child in region.Children)
            {
                if (projectedRegions.TryGetValue(child.Id, out var projectedChild))
                    children.Add(projectedChild);
            }

            foreach (var codeContainer in region.CodeContainers
                .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Id, StringComparer.Ordinal))
            {
                children.Add(CreateCodeContainerNode(codeContainer));
            }

            var orderedChildren = OrderNodes(children);
            var contributingIds = new SortedSet<string>(StringComparer.Ordinal)
            {
                region.Id
            };

            foreach (var child in orderedChildren)
            {
                foreach (var id in child.ContributingElementIds)
                    contributingIds.Add(id);
            }

            var detail = string.IsNullOrWhiteSpace(region.Description)
                ? region.Role
                : $"{region.Role}. {region.Description}";

            if (region.HasMissingParent)
                detail = $"{detail} Parent ownership is unresolved.";

            projectedRegions.TryAdd(
                region.Id,
                new ArchitectureExplorerNodeViewModel(
                    region.Id,
                    region.Name,
                    region.Role,
                    detail,
                    orderedChildren,
                    Array.AsReadOnly(contributingIds.ToArray()))
                {
                    NodeKind = ArchitectureExplorerNodeKind.LogicalComponent
                });
        }

        var rootChildren = new List<ArchitectureExplorerNodeViewModel>();

        foreach (var rootRegion in landscape.RootRegions
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Id, StringComparer.Ordinal))
        {
            if (projectedRegions.TryGetValue(rootRegion.Id, out var projectedRegion))
                rootChildren.Add(projectedRegion);
        }

        var unresolvedNodes = landscape.UnresolvedResponsibilityContainers
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Id, StringComparer.Ordinal)
            .Select(container => CreateCodeContainerNode(container, ArchitectureExplorerNodeKind.UnresolvedCodeContainer))
            .ToArray();

        if (unresolvedNodes.Length > 0)
        {
            rootChildren.Add(CreateCollectionNode(
                "collection:unresolved-responsibility",
                "Responsibility unresolved",
                "Unresolved ownership",
                "These code containers have no unique, evidence-backed architectural owner.",
                unresolvedNodes,
                ArchitectureExplorerNodeKind.UnresolvedResponsibilityGroup));
        }

        var buildModuleNodes = landscape.BuildModules
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Id, StringComparer.Ordinal)
            .Select(item => CreateElementNode(item, "Build module", ArchitectureExplorerNodeKind.BuildModule))
            .ToArray();

        if (buildModuleNodes.Length > 0)
        {
            rootChildren.Add(CreateCollectionNode(
                "collection:build-modules",
                "Build modules",
                "Build structure",
                "Build modules are shown as discovered build structure, not as C4 containers.",
                buildModuleNodes,
                ArchitectureExplorerNodeKind.Collection));
        }

        var externalResourceNodes = landscape.ExternalResources
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Id, StringComparer.Ordinal)
            .Select(item => CreateElementNode(item, "External resource", ArchitectureExplorerNodeKind.ExternalResource))
            .ToArray();

        if (externalResourceNodes.Length > 0)
        {
            rootChildren.Add(CreateCollectionNode(
                "collection:external-resources",
                "External resources",
                "External resources",
                "External resources are displayed without inferring deployment or runtime topology.",
                externalResourceNodes,
                ArchitectureExplorerNodeKind.Collection));
        }

        var orderedRootChildren = OrderNodes(rootChildren);
        var rootIds = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var child in orderedRootChildren)
        {
            foreach (var id in child.ContributingElementIds)
                rootIds.Add(id);
        }

        var projectName = string.IsNullOrWhiteSpace(landscape.ProjectName)
            ? "Assessed system"
            : landscape.ProjectName;

        var detailText =
            $"{landscape.LogicalRegionCount} logical components · " +
            $"{landscape.CodeContainerCount} code containers · " +
            $"{landscape.UnresolvedResponsibilityContainers.Count} unresolved responsibilities";

        return new ArchitectureExplorerNodeViewModel(
            "aegis:assessment-root",
            projectName,
            "Assessed system",
            detailText,
            orderedRootChildren,
            Array.AsReadOnly(rootIds.ToArray()))
        {
            NodeKind = ArchitectureExplorerNodeKind.SystemRoot
        };
    }

    private static IReadOnlyList<SystemLandscapeRegionViewModel> BuildRegionPostOrder(
        IReadOnlyList<SystemLandscapeRegionViewModel> roots)
    {
        var result = new List<SystemLandscapeRegionViewModel>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var stack = new Stack<(SystemLandscapeRegionViewModel Region, bool Visited)>();

        foreach (var root in roots.Reverse())
            stack.Push((root, false));

        while (stack.Count > 0)
        {
            var (region, visitedChildren) = stack.Pop();

            if (visitedChildren)
            {
                result.Add(region);
                continue;
            }

            if (!visited.Add(region.Id))
                continue;

            stack.Push((region, true));

            foreach (var child in region.Children.Reverse())
                stack.Push((child, false));
        }

        return result;
    }

    private static ArchitectureExplorerNodeViewModel CreateCodeContainerNode(
        SystemLandscapeCodeContainerViewModel container,
        ArchitectureExplorerNodeKind nodeKind = ArchitectureExplorerNodeKind.CodeContainer)
    {
        var detail = string.Join(
            Environment.NewLine,
            new[]
            {
                container.ImplementationKind,
                $"Classification: {container.ClassificationSource}",
                $"Confidence: {container.ClassificationConfidence:P1}",
                container.ClassificationExplanation
            }.Where(value => !string.IsNullOrWhiteSpace(value)));

        return new ArchitectureExplorerNodeViewModel(
            container.Id,
            container.Name,
            nodeKind == ArchitectureExplorerNodeKind.UnresolvedCodeContainer
                ? "Unresolved code container"
                : "Code container",
            nodeKind == ArchitectureExplorerNodeKind.UnresolvedCodeContainer
                ? $"Responsibility unresolved. {detail}"
                : detail,
            Array.Empty<ArchitectureExplorerNodeViewModel>(),
            Array.AsReadOnly(new[] { container.Id }))
        {
            NodeKind = nodeKind
        };
    }

    private static ArchitectureExplorerNodeViewModel CreateElementNode(
        SystemLandscapeElementViewModel element,
        string category,
        ArchitectureExplorerNodeKind nodeKind)
    {
        var detail = string.Join(
            Environment.NewLine,
            new[]
            {
                element.Kind,
                element.Detail,
                element.IsTestScoped ? "Test-scoped" : null
            }.Where(value => !string.IsNullOrWhiteSpace(value)));

        return new ArchitectureExplorerNodeViewModel(
            element.Id,
            element.Name,
            category,
            detail,
            Array.Empty<ArchitectureExplorerNodeViewModel>(),
            Array.AsReadOnly(new[] { element.Id }))
        {
            NodeKind = nodeKind
        };
    }

    private static ArchitectureExplorerNodeViewModel CreateCollectionNode(
        string id,
        string name,
        string category,
        string description,
        IReadOnlyList<ArchitectureExplorerNodeViewModel> children,
        ArchitectureExplorerNodeKind nodeKind)
    {
        var orderedChildren = OrderNodes(children);
        var ids = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var child in orderedChildren)
        {
            foreach (var componentId in child.ContributingElementIds)
                ids.Add(componentId);
        }

        return new ArchitectureExplorerNodeViewModel(
            id,
            name,
            category,
            $"{description} {orderedChildren.Count} elements.",
            orderedChildren,
            Array.AsReadOnly(ids.ToArray()))
        {
            NodeKind = nodeKind
        };
    }

    private static IReadOnlyList<ArchitectureExplorerNodeViewModel> OrderNodes(
        IEnumerable<ArchitectureExplorerNodeViewModel> nodes) =>
        Array.AsReadOnly(nodes
            .OrderBy(node => node.Category, StringComparer.Ordinal)
            .ThenBy(node => node.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(node => node.Id, StringComparer.Ordinal)
            .ToArray());
}
