using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// Projects occurrence-level semantic calls into typed collaboration candidates.
/// It never combines call observations from different semantic runs and never
/// infers runtime execution or Mediator suitability.
/// </summary>
public static class MediatorApplicabilityCandidateProjectionBuilder
{
    public static MediatorApplicabilityCandidateProjection Build(
        ProjectArchitectureContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var runs = context.SemanticAnalysisRuns;
        var diagnostics = new List<MediatorApplicabilityProjectionDiagnostic>();

        if (runs.Count == 0)
        {
            diagnostics.Add(new MediatorApplicabilityProjectionDiagnostic(
                MediatorApplicabilityProjectionDiagnosticKind.NoSemanticRuns,
                "No semantic-analysis runs are available for Mediator applicability assessment."));
        }

        var scopeCoverage = AddRunCompletenessDiagnostics(context, diagnostics);

        var symbolIndex = context.SemanticSymbolIndex
            ?? SemanticSymbolIndex.Create(runs);
        var relationshipRegistry = context.RelationshipEvidenceRegistry
            ?? SemanticRelationshipEvidenceRegistry.Create(runs);
        var normalizedRelationships = context.SemanticRelationshipNormalizationRegistry
            ?? SemanticRelationshipNormalizationRegistry.Create(relationshipRegistry, symbolIndex);
        var ownershipProjection = MediatorApplicabilityOwnershipProjectionBuilder.Build(context);

        var ownershipByOccurrence = ownershipProjection.Symbols.ToDictionary(
            ownership => (ownership.Occurrence.RunIndex, ownership.Occurrence.SymbolIndex));

        var callEvidence = new List<ResolvedCall>();
        var observedProductionCallEdgeCount = 0;
        var resolvedProductionCallEdgeCount = 0;
        var excludedTestCallEdgeCount = 0;
        var excludedNonProjectCallEdgeCount = 0;
        foreach (var normalized in normalizedRelationships.Evidence)
        {
            var evidence = normalized.Evidence;
            var relationship = evidence.Relationship;

            if (relationship.Kind != SemanticRelationshipKind.Calls
                || !scopeCoverage.ProductionRunIndices.Contains(evidence.RunIndex))
            {
                continue;
            }

            if (relationship.IsTestCode)
            {
                excludedTestCallEdgeCount++;
                continue;
            }

            observedProductionCallEdgeCount++;

            var source = normalized.Source;
            if (source is null)
            {
                diagnostics.Add(new MediatorApplicabilityProjectionDiagnostic(
                    normalized.IsSourceAmbiguous
                        ? MediatorApplicabilityProjectionDiagnosticKind.AmbiguousSourceEndpoint
                        : MediatorApplicabilityProjectionDiagnosticKind.UnresolvedSourceEndpoint,
                    "A call occurrence has no uniquely resolved source declaration.",
                    evidence.RunIndex,
                    evidence.RelationshipIndex,
                    evidence.ProjectPath,
                    evidence.Language));
                continue;
            }

            if (source.Symbol.EvidenceResolutionStatus != SemanticEvidenceResolutionStatus.Resolved)
            {
                diagnostics.Add(new MediatorApplicabilityProjectionDiagnostic(
                    MediatorApplicabilityProjectionDiagnosticKind.UnresolvedSourceEndpoint,
                    "The call source declaration does not have compiler-resolved semantic identity.",
                    evidence.RunIndex,
                    evidence.RelationshipIndex,
                    evidence.ProjectPath,
                    evidence.Language));
                continue;
            }

            if (!ownershipByOccurrence.TryGetValue(
                    (source.RunIndex, source.SymbolIndex),
                    out var sourceOwnership))
            {
                diagnostics.Add(new MediatorApplicabilityProjectionDiagnostic(
                    MediatorApplicabilityProjectionDiagnosticKind.UnresolvedSourceOwnership,
                    "The call source declaration has no ownership projection.",
                    evidence.RunIndex,
                    evidence.RelationshipIndex,
                    evidence.ProjectPath,
                    evidence.Language));
                continue;
            }

            if (sourceOwnership.Status == MediatorApplicabilityOwnershipStatus.TestOwned)
            {
                observedProductionCallEdgeCount--;
                excludedTestCallEdgeCount++;
                continue;
            }

            if (sourceOwnership.Status == MediatorApplicabilityOwnershipStatus.NotProjectOwned)
            {
                observedProductionCallEdgeCount--;
                excludedNonProjectCallEdgeCount++;
                continue;
            }

            if (!sourceOwnership.IsResolvedProduction)
            {
                diagnostics.Add(new MediatorApplicabilityProjectionDiagnostic(
                    MediatorApplicabilityProjectionDiagnosticKind.UnresolvedSourceOwnership,
                    "The call source cannot be assigned to one production logical architectural component.",
                    evidence.RunIndex,
                    evidence.RelationshipIndex,
                    evidence.ProjectPath,
                    evidence.Language));
                continue;
            }

            if (source.Symbol.Kind != SemanticSymbolKind.Method)
                continue;

            var target = normalized.Target;
            if (relationship.ResolutionStatus != SemanticResolutionStatus.Resolved
                || target is null)
            {
                diagnostics.Add(new MediatorApplicabilityProjectionDiagnostic(
                    normalized.IsTargetAmbiguous
                        ? MediatorApplicabilityProjectionDiagnosticKind.AmbiguousTargetEndpoint
                        : MediatorApplicabilityProjectionDiagnosticKind.UnresolvedTargetEndpoint,
                    "A production method call has no uniquely resolved target declaration.",
                    evidence.RunIndex,
                    evidence.RelationshipIndex,
                    evidence.ProjectPath,
                    evidence.Language));
                continue;
            }

            if (target.Symbol.EvidenceResolutionStatus != SemanticEvidenceResolutionStatus.Resolved)
            {
                diagnostics.Add(new MediatorApplicabilityProjectionDiagnostic(
                    MediatorApplicabilityProjectionDiagnosticKind.UnresolvedTargetEndpoint,
                    "The call target declaration does not have compiler-resolved semantic identity.",
                    evidence.RunIndex,
                    evidence.RelationshipIndex,
                    evidence.ProjectPath,
                    evidence.Language));
                continue;
            }

            if (!ownershipByOccurrence.TryGetValue(
                    (target.RunIndex, target.SymbolIndex),
                    out var targetOwnership))
            {
                diagnostics.Add(new MediatorApplicabilityProjectionDiagnostic(
                    MediatorApplicabilityProjectionDiagnosticKind.UnresolvedTargetOwnership,
                    "The call target declaration has no ownership projection.",
                    evidence.RunIndex,
                    evidence.RelationshipIndex,
                    evidence.ProjectPath,
                    evidence.Language));
                continue;
            }

            if (targetOwnership.Status == MediatorApplicabilityOwnershipStatus.TestOwned)
            {
                observedProductionCallEdgeCount--;
                excludedTestCallEdgeCount++;
                continue;
            }

            if (targetOwnership.Status == MediatorApplicabilityOwnershipStatus.NotProjectOwned)
            {
                observedProductionCallEdgeCount--;
                excludedNonProjectCallEdgeCount++;
                continue;
            }

            if (!targetOwnership.IsResolvedProduction)
            {
                diagnostics.Add(new MediatorApplicabilityProjectionDiagnostic(
                    MediatorApplicabilityProjectionDiagnosticKind.UnresolvedTargetOwnership,
                    "The call target cannot be assigned to one production logical architectural component.",
                    evidence.RunIndex,
                    evidence.RelationshipIndex,
                    evidence.ProjectPath,
                    evidence.Language));
                continue;
            }

            if (target.Symbol.Kind != SemanticSymbolKind.Method)
                continue;

            if (source.Identity is null || target.Identity is null)
            {
                diagnostics.Add(new MediatorApplicabilityProjectionDiagnostic(
                    MediatorApplicabilityProjectionDiagnosticKind.MissingSemanticSymbolIdentity,
                    "A resolved call endpoint has no canonical semantic symbol identity.",
                    evidence.RunIndex,
                    evidence.RelationshipIndex,
                    evidence.ProjectPath,
                    evidence.Language));
                continue;
            }

            var provenance = relationship.Provenance
                .Where(item =>
                    !string.IsNullOrWhiteSpace(item.FilePath)
                    && item.StartLine is > 0)
                .ToArray();

            if (provenance.Length == 0)
            {
                diagnostics.Add(new MediatorApplicabilityProjectionDiagnostic(
                    MediatorApplicabilityProjectionDiagnosticKind.MissingCallSiteProvenance,
                    "A production call occurrence has no file and line provenance.",
                    evidence.RunIndex,
                    evidence.RelationshipIndex,
                    evidence.ProjectPath,
                    evidence.Language));
                continue;
            }

            resolvedProductionCallEdgeCount++;

            if (string.Equals(
                    sourceOwnership.ArchitecturalComponentId,
                    targetOwnership.ArchitecturalComponentId,
                    StringComparison.Ordinal))
            {
                continue;
            }

            callEvidence.Add(new ResolvedCall(
                sourceOwnership,
                targetOwnership,
                new MediatorApplicabilityCallEvidence(
                    evidence,
                    source.Identity,
                    target.Identity,
                    Array.AsReadOnly(provenance))));
        }

        var candidates = BuildCandidates(callEvidence);
        AddCrossRunOverlapDiagnostics(candidates, diagnostics);

        var orderedDiagnostics = diagnostics
            .Distinct()
            .OrderBy(item => item.Kind)
            .ThenBy(item => item.RunIndex)
            .ThenBy(item => item.RelationshipIndex)
            .ThenBy(item => item.ProjectPath, StringComparer.Ordinal)
            .ThenBy(item => item.Language, StringComparer.Ordinal)
            .ToArray();

        var coverage = new MediatorApplicabilityCoverageSummary(
            scopeCoverage.DeclaredScopeCount,
            scopeCoverage.CompletedScopeCount,
            observedProductionCallEdgeCount,
            resolvedProductionCallEdgeCount,
            excludedTestCallEdgeCount,
            excludedNonProjectCallEdgeCount,
            scopeCoverage.AmbiguousScopeCount,
            scopeCoverage.UnscopedProductionSourceRootCount,
            orderedDiagnostics.Any(item => item.Kind == MediatorApplicabilityProjectionDiagnosticKind.CrossRunCandidateOverlap));

        return new MediatorApplicabilityCandidateProjection(
            orderedDiagnostics.Length == 0
                ? MediatorApplicabilityProjectionStatus.Complete
                : MediatorApplicabilityProjectionStatus.Incomplete,
            Array.AsReadOnly(candidates.ToArray()),
            Array.AsReadOnly(orderedDiagnostics),
            coverage);
    }

    private static IReadOnlyList<MediatorApplicabilityCandidate> BuildCandidates(
        IReadOnlyList<ResolvedCall> calls)
    {
        var candidates = new List<MediatorApplicabilityCandidate>();

        foreach (var sourceGroup in calls
                     .GroupBy(call => (
                         call.Source.Occurrence.RunIndex,
                         call.Source.Occurrence.SymbolIndex))
                     .OrderBy(group => group.Key.RunIndex)
                     .ThenBy(group => group.Key.SymbolIndex))
        {
            var source = sourceGroup.First().Source;
            var targets = sourceGroup
                .Where(call => !string.Equals(
                    call.Target.ArchitecturalComponentId,
                    source.ArchitecturalComponentId,
                    StringComparison.Ordinal))
                .GroupBy(
                    call => call.Target.ArchitecturalComponentId!,
                    StringComparer.Ordinal)
                .Select(group => new MediatorApplicabilityTarget(
                    group.First().Target,
                    Array.AsReadOnly(group
                        .Select(call => call.Evidence)
                        .OrderBy(call => call.Evidence.RelationshipIndex)
                        .ToArray())))
                .OrderBy(target => target.Ownership.ArchitecturalComponentId, StringComparer.Ordinal)
                .ToArray();

            if (targets.Length < 2)
                continue;

            var distinctRoles = targets
                .Select(target => target.Ownership.ArchitecturalRole!)
                .Append(source.ArchitecturalRole!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(2)
                .Count();

            if (distinctRoles < 2)
                continue;

            candidates.Add(new MediatorApplicabilityCandidate(
                source,
                Array.AsReadOnly(targets)));
        }

        return candidates;
    }

    private static ProductionScopeCoverage AddRunCompletenessDiagnostics(
        ProjectArchitectureContext context,
        ICollection<MediatorApplicabilityProjectionDiagnostic> diagnostics)
    {
        var productionScopes = new List<ProductionScope>();
        var unscopedProductionSourceRootCount = 0;
        foreach (var module in context.ProductionModules)
        {
            foreach (var root in module.SourceRoots.Where(
                         item => item.Ownership == ProjectSourceRootOwnership.Production))
            {
                var languages = root.Languages
                    .Concat(root.ContainsJavaSources ? ["Java"] : [])
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                if (languages.Length == 0)
                {
                    unscopedProductionSourceRootCount++;
                    diagnostics.Add(new MediatorApplicabilityProjectionDiagnostic(
                        MediatorApplicabilityProjectionDiagnosticKind.ProductionSourceRootLanguageUnknown,
                        "A production source root has no declared language inventory.",
                        ProjectPath: module.Path));
                    continue;
                }

                productionScopes.AddRange(languages.Select(
                    language => new ProductionScope(module.Path, language)));
            }
        }

        if (productionScopes.Count == 0)
        {
            diagnostics.Add(new MediatorApplicabilityProjectionDiagnostic(
                MediatorApplicabilityProjectionDiagnosticKind.NoProductionSourceRootInventory,
                "No production source-root and language inventory is available to establish semantic coverage."));
            return new ProductionScopeCoverage(0, 0, 0, unscopedProductionSourceRootCount, new HashSet<int>());
        }

        var declaredScopes = productionScopes
            .Distinct(ProductionScopeComparer.Instance)
            .ToArray();
        var completedScopeCount = 0;
        var ambiguousScopeCount = 0;
        var productionRunIndices = new HashSet<int>();

        foreach (var scope in declaredScopes)
        {
            var matchingRuns = context.SemanticAnalysisRuns
                .Select((run, index) => (run, index))
                .Where(item =>
                    PathsEqual(item.run.ProjectPath, scope.ProjectPath)
                    && string.Equals(item.run.Language, scope.Language, StringComparison.OrdinalIgnoreCase))
                .ToArray();

            if (matchingRuns.Length == 0)
            {
                diagnostics.Add(new MediatorApplicabilityProjectionDiagnostic(
                    MediatorApplicabilityProjectionDiagnosticKind.MissingProductionSemanticRun,
                    "A declared production source-root language has no corresponding semantic-analysis run.",
                    ProjectPath: scope.ProjectPath,
                    Language: scope.Language));
                continue;
            }

            foreach (var item in matchingRuns)
                productionRunIndices.Add(item.index);

            if (matchingRuns.Length == 1
                && matchingRuns[0].run.Status == SemanticAnalysisStatus.Completed
                && matchingRuns[0].run.SkippedFileCount == 0)
            {
                completedScopeCount++;
            }

            if (matchingRuns.Length > 1)
            {
                ambiguousScopeCount++;
                diagnostics.Add(new MediatorApplicabilityProjectionDiagnostic(
                    MediatorApplicabilityProjectionDiagnosticKind.MultipleProductionSemanticRuns,
                    "A production module/language has multiple semantic runs. They remain isolated because target or source-set equivalence has not been established.",
                    ProjectPath: scope.ProjectPath,
                    Language: scope.Language));
            }

            foreach (var item in matchingRuns)
            {
                if (item.run.Status != SemanticAnalysisStatus.Completed)
                {
                    diagnostics.Add(new MediatorApplicabilityProjectionDiagnostic(
                        MediatorApplicabilityProjectionDiagnosticKind.SemanticRunNotCompleted,
                        "A production semantic-analysis run did not complete successfully.",
                        item.index,
                        ProjectPath: item.run.ProjectPath,
                        Language: item.run.Language));
                }

                if (item.run.SkippedFileCount > 0)
                {
                    diagnostics.Add(new MediatorApplicabilityProjectionDiagnostic(
                        MediatorApplicabilityProjectionDiagnosticKind.SemanticRunSkippedFiles,
                        "A production semantic-analysis run skipped one or more files.",
                        item.index,
                        ProjectPath: item.run.ProjectPath,
                        Language: item.run.Language));
                }
            }
        }

        return new ProductionScopeCoverage(
            declaredScopes.Length,
            completedScopeCount,
            ambiguousScopeCount,
            unscopedProductionSourceRootCount,
            productionRunIndices);
    }

    private static void AddCrossRunOverlapDiagnostics(
        IReadOnlyList<MediatorApplicabilityCandidate> candidates,
        ICollection<MediatorApplicabilityProjectionDiagnostic> diagnostics)
    {
        var overlaps = candidates
            .Where(candidate => candidate.Source.Occurrence.Identity is not null)
            .GroupBy(
                candidate => candidate.Source.Occurrence.Identity!,
                SemanticSymbolIdentity.Comparer)
            .Where(group => group.Select(candidate => candidate.Source.Occurrence.RunIndex)
                .Distinct()
                .Skip(1)
                .Any());

        foreach (var overlap in overlaps)
        {
            foreach (var candidate in overlap)
            {
                diagnostics.Add(new MediatorApplicabilityProjectionDiagnostic(
                    MediatorApplicabilityProjectionDiagnosticKind.CrossRunCandidateOverlap,
                    "The same source method produces candidates in multiple semantic runs; run-local candidates are retained but no project-wide count is published.",
                    candidate.Source.Occurrence.RunIndex,
                    ProjectPath: candidate.Source.Occurrence.Run.ProjectPath,
                    Language: candidate.Source.Occurrence.Language));
            }
        }
    }

    private static bool PathsEqual(string left, string right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
            return false;

        try
        {
            var normalizedLeft = Path.TrimEndingDirectorySeparator(Path.GetFullPath(left));
            var normalizedRight = Path.TrimEndingDirectorySeparator(Path.GetFullPath(right));
            return (OperatingSystem.IsWindows()
                    ? StringComparer.OrdinalIgnoreCase
                    : StringComparer.Ordinal)
                .Equals(normalizedLeft, normalizedRight);
        }
        catch (Exception exception) when (
            exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private sealed record ResolvedCall(
        MediatorApplicabilitySymbolOwnership Source,
        MediatorApplicabilitySymbolOwnership Target,
        MediatorApplicabilityCallEvidence Evidence);

    private sealed record ProductionScope(string ProjectPath, string Language);

    private sealed record ProductionScopeCoverage(
        int DeclaredScopeCount,
        int CompletedScopeCount,
        int AmbiguousScopeCount,
        int UnscopedProductionSourceRootCount,
        IReadOnlySet<int> ProductionRunIndices);

    private sealed class ProductionScopeComparer : IEqualityComparer<ProductionScope>
    {
        public static ProductionScopeComparer Instance { get; } = new();

        public bool Equals(ProductionScope? left, ProductionScope? right) =>
            ReferenceEquals(left, right)
            || left is not null && right is not null
                && PathsEqual(left.ProjectPath, right.ProjectPath)
                && StringComparer.OrdinalIgnoreCase.Equals(left.Language, right.Language);

        public int GetHashCode(ProductionScope scope)
        {
            string normalizedPath;
            try
            {
                normalizedPath = Path.TrimEndingDirectorySeparator(
                    Path.GetFullPath(scope.ProjectPath));
            }
            catch (Exception exception) when (
                exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                normalizedPath = scope.ProjectPath;
            }

            var pathComparer = OperatingSystem.IsWindows()
                ? StringComparer.OrdinalIgnoreCase
                : StringComparer.Ordinal;

            return HashCode.Combine(
                pathComparer.GetHashCode(normalizedPath),
                StringComparer.OrdinalIgnoreCase.GetHashCode(scope.Language));
        }
    }
}
