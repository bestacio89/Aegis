using Aegis.Shared.Architecture.Enums;

namespace Aegis.Infrastructure.Persistence;

/// <summary>Central lifecycle transition rules for persisted analysis sessions.</summary>
public static class AnalysisSessionStatusRules
{
    public static bool IsTerminal(AnalysisSessionStatus status) =>
        status is AnalysisSessionStatus.Completed
            or AnalysisSessionStatus.Failed
            or AnalysisSessionStatus.Cancelled
            or AnalysisSessionStatus.Interrupted;

    public static bool CanTransition(AnalysisSessionStatus current, AnalysisSessionStatus next) =>
        current == AnalysisSessionStatus.Running && IsTerminal(next);
}
