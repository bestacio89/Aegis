using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// Projects the existing logical architectural component graph into
/// production inter-layer dependency evidence. It does not rediscover
/// dependencies, infer mediator applicability, or classify violations.
/// </summary>
public static class MediatorLayerCouplingProjectionBuilder
{
    public static MediatorLayerCouplingProjection Build(
        ProjectArchitectureContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var componentGroups = context.ArchitecturalComponents
            .Where(component => !string.IsNullOrWhiteSpace(component.Id))
            .GroupBy(component => component.Id, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group.ToArray(),
                StringComparer.Ordinal);

        var edges = new List<MediatorLayerCouplingEdgeProjection>();
        var unclassifiedDependencyCount = 0;

        foreach (var dependency in context.ProductionArchitecturalComponentDependencies
                     .OrderBy(item => item.SourceComponentId, StringComparer.Ordinal)
                     .ThenBy(item => item.TargetComponentId, StringComparer.Ordinal))
        {
            if (dependency.IsInternal
                || string.Equals(
                    dependency.SourceComponentId,
                    dependency.TargetComponentId,
                    StringComparison.Ordinal))
            {
                continue;
            }

            if (dependency.RelationshipCount <= 0
                || !TryResolveComponent(
                    componentGroups,
                    dependency.SourceComponentId,
                    out var source)
                || !TryResolveComponent(
                    componentGroups,
                    dependency.TargetComponentId,
                    out var target)
                || string.IsNullOrWhiteSpace(source.Role)
                || string.IsNullOrWhiteSpace(target.Role))
            {
                unclassifiedDependencyCount++;
                continue;
            }

            var sourceLayer = source.Role.Trim();
            var targetLayer = target.Role.Trim();

            if (string.Equals(
                    sourceLayer,
                    targetLayer,
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var relationships = dependency.ContributingRelationships
                .OrderBy(reference => reference.RunIndex)
                .ThenBy(reference => reference.RelationshipIndex)
                .ThenBy(reference => reference.RunId, StringComparer.Ordinal)
                .ThenBy(reference => reference.RelationshipId, StringComparer.Ordinal)
                .ToArray();

            var evidenceFiles = dependency.EvidenceFiles
                .Where(file => !string.IsNullOrWhiteSpace(file))
                .Distinct(PathComparer)
                .Order(PathComparer)
                .ToArray();

            edges.Add(new MediatorLayerCouplingEdgeProjection(
                source.Id,
                source.Name,
                sourceLayer,
                target.Id,
                target.Name,
                targetLayer,
                dependency.RelationshipCount,
                dependency.ResolvedRelationshipCount,
                dependency.PartiallyResolvedRelationshipCount,
                dependency.UnreferencedRelationshipCount,
                Array.AsReadOnly(relationships),
                Array.AsReadOnly(evidenceFiles)));
        }

        var hasCoverageDiagnostics =
            context.ArchitecturalDependencyProjectionDiagnostics.Any(
                diagnostic =>
                    diagnostic.AffectsCoverage
                    && string.Equals(
                        diagnostic.Scope,
                        "Production",
                        StringComparison.OrdinalIgnoreCase))
            || context.ArchitectureClassificationDiagnostics.Any(
                diagnostic => diagnostic.AffectsCoverage);

        var allSemanticRunsComplete = context.SemanticAnalysisRuns.Count > 0
            && context.SemanticAnalysisRuns.All(run => run.IsComplete);

        var status = allSemanticRunsComplete
            && !hasCoverageDiagnostics
            && unclassifiedDependencyCount == 0
                ? MediatorLayerCouplingProjectionStatus.Complete
                : MediatorLayerCouplingProjectionStatus.Incomplete;

        return new MediatorLayerCouplingProjection(
            status,
            Array.AsReadOnly(edges.ToArray()),
            unclassifiedDependencyCount);
    }

    private static bool TryResolveComponent(
        IReadOnlyDictionary<string, ArchitecturalComponentContext[]> components,
        string componentId,
        out ArchitecturalComponentContext component)
    {
        component = null!;

        if (string.IsNullOrWhiteSpace(componentId)
            || !components.TryGetValue(componentId, out var matches)
            || matches.Length != 1)
        {
            return false;
        }

        component = matches[0];
        return true;
    }

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;
}
