using Aegis.Architecture.Analysis.Projection;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using System.IO;

namespace Aegis.Wpf.ViewModels.Architecture;

/// <summary>
/// Defines which resolved graph relationships represent connections between distinct
/// architectural nodes and, for code-container pairs, distinct owning build modules.
/// </summary>
internal static class ArchitectureRelationshipProjectionPolicy
{
    public static IReadOnlyDictionary<string, string> ResolveCodeContainerModuleGroups(
        IEnumerable<ArchitectureGraphRollupNode> codeNodes,
        ArchitectureGraphProjection projection)
    {
        ArgumentNullException.ThrowIfNull(codeNodes);
        ArgumentNullException.ThrowIfNull(projection);

        var sourceNodesById = projection.Nodes
            .Where(node => !string.IsNullOrWhiteSpace(node.Id))
            .GroupBy(node => node.Id, StringComparer.Ordinal)
            .Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.Single(), StringComparer.Ordinal);

        var moduleGroupByCodeGroup = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var codeNode in codeNodes)
        {
            if (codeNode.LeafComponentIds.Count == 0)
                continue;

            var modulePaths = codeNode.LeafComponentIds
                .Select(leafId =>
                {
                    if (!sourceNodesById.TryGetValue(leafId, out var sourceNode)
                        || sourceNode.Kind != ArchitectureGraphNodeKind.CodeComponent)
                    {
                        return null;
                    }

                    return NormalizeModulePath(sourceNode.ModulePath);
                })
                .ToArray();

            if (modulePaths.Any(path => path is null))
                continue;

            var uniqueModulePaths = modulePaths
                .Distinct(ModulePathComparer)
                .ToArray();

            if (uniqueModulePaths.Length == 1)
                moduleGroupByCodeGroup.Add(codeNode.GroupKey, uniqueModulePaths[0]!);
        }

        return moduleGroupByCodeGroup;
    }

    public static bool IsInterModuleRelationship(
        string sourceGroupKey,
        string targetGroupKey,
        IReadOnlyDictionary<string, string> moduleGroupByCodeGroup,
        IReadOnlySet<string> codeContainerGroupKeys)
    {
        ArgumentNullException.ThrowIfNull(sourceGroupKey);
        ArgumentNullException.ThrowIfNull(targetGroupKey);
        ArgumentNullException.ThrowIfNull(moduleGroupByCodeGroup);
        ArgumentNullException.ThrowIfNull(codeContainerGroupKeys);

        if (string.Equals(sourceGroupKey, targetGroupKey, StringComparison.Ordinal))
            return false;

        var sourceIsCodeContainer = codeContainerGroupKeys.Contains(sourceGroupKey);
        var targetIsCodeContainer = codeContainerGroupKeys.Contains(targetGroupKey);

        if (!sourceIsCodeContainer || !targetIsCodeContainer)
            return true;

        return moduleGroupByCodeGroup.TryGetValue(sourceGroupKey, out var sourceModuleGroup)
            && moduleGroupByCodeGroup.TryGetValue(targetGroupKey, out var targetModuleGroup)
            && !ModulePathComparer.Equals(sourceModuleGroup, targetModuleGroup);
    }

    private static StringComparer ModulePathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static string? NormalizeModulePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception exception) when (
            exception is ArgumentException or NotSupportedException or IOException)
        {
            return null;
        }
    }
}