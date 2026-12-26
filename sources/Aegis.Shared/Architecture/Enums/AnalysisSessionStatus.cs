namespace Aegis.Shared.Architecture.Enums;

/// <summary>Durable lifecycle state of a persisted analysis session.</summary>
public enum AnalysisSessionStatus
{
    /// <summary>A historical session whose outcome cannot be established.</summary>
    LegacyUnknown = 0,
    /// <summary>The analysis session has been created and is executing.</summary>
    Running = 1,
    /// <summary>The report and all rule results were committed atomically.</summary>
    Completed = 2,
    /// <summary>Execution terminated because analysis failed.</summary>
    Failed = 3,
    /// <summary>Analysis was cancelled before its completion commit.</summary>
    Cancelled = 4,
    /// <summary>A recovery process proved that a running session was abandoned.</summary>
    Interrupted = 5
}
