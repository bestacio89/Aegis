namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// Separates declared production analysis scope from observed and resolved
/// production call relationships. Unavailable denominators remain null.
/// </summary>
public sealed record MediatorApplicabilityCoverageSummary(
    int DeclaredProductionScopeCount,
    int CompletedProductionScopeCount,
    int ObservedProductionCallEdgeCount,
    int ResolvedProductionCallEdgeCount,
    int ExcludedTestCallEdgeCount,
    int ExcludedNonProjectCallEdgeCount,
    int AmbiguousProductionScopeCount,
    int UnscopedProductionSourceRootCount,
    bool HasCrossRunCandidateOverlap)
{
    public int UnresolvedProductionCallEdgeCount =>
        Math.Max(0, ObservedProductionCallEdgeCount - ResolvedProductionCallEdgeCount);

    public double? SemanticScopeCoverageRatio => DeclaredProductionScopeCount > 0
        ? (double)CompletedProductionScopeCount / DeclaredProductionScopeCount
        : null;

    public double? ProductionCallEdgeCoverageRatio => ObservedProductionCallEdgeCount > 0
        ? (double)ResolvedProductionCallEdgeCount / ObservedProductionCallEdgeCount
        : null;

    public bool MeetsMinimumCoverage(double minimumSemanticScopeCoverage, double minimumCallEdgeCoverage)
    {
        if (AmbiguousProductionScopeCount > 0
            || UnscopedProductionSourceRootCount > 0
            || HasCrossRunCandidateOverlap
            || !IsValidThreshold(minimumSemanticScopeCoverage)
            || !IsValidThreshold(minimumCallEdgeCoverage)
            || SemanticScopeCoverageRatio is not double scopeCoverage
            || ProductionCallEdgeCoverageRatio is not double edgeCoverage)
        {
            return false;
        }

        return scopeCoverage >= minimumSemanticScopeCoverage
            && edgeCoverage >= minimumCallEdgeCoverage;
    }

    private static bool IsValidThreshold(double value) =>
        double.IsFinite(value) && value is >= 0 and <= 1;
}
