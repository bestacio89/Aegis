using Aegis.Shared.Architecture.Enums;

namespace Aegis.Shared.Architecture.Models;

/// <summary>
/// Describes one semantic-analysis attempt over a project or module. A completed
/// run means the requested analysis completed for its declared scope; partial,
/// unsupported, failed, and unrequested outcomes remain explicit.
/// </summary>
public sealed class SemanticAnalysisRun
{
    public string RunId { get; init; } = string.Empty;

    public string Language { get; init; } = string.Empty;

    public string EngineId { get; init; } = string.Empty;

    public string? EngineVersion { get; init; }

    public string ProjectPath { get; init; } = string.Empty;

    /// <summary>Build target whose compiler configuration scopes this semantic run.</summary>
    public string? TargetName { get; init; }

    /// <summary>Source sets included in this target-scoped compilation.</summary>
    public List<string> SourceSetNames { get; init; } = [];

    public SemanticAnalysisStatus Status { get; init; }

    public DateTimeOffset? StartedAtUtc { get; init; }

    public DateTimeOffset? CompletedAtUtc { get; init; }

    public int AnalyzedFileCount { get; init; }

    public int SkippedFileCount { get; init; }

    /// <summary>Stable capability identifiers actually exercised by this run.</summary>
    public List<string> Capabilities { get; init; } = [];

    public List<SemanticSymbol> Symbols { get; init; } = [];

    /// <summary>Language-native documentation association evidence for declarations in this run.</summary>
    public List<SemanticDocumentationEvidence> DocumentationEvidence { get; init; } = [];

    public List<SemanticRelationship> Relationships { get; init; } = [];

    /// <summary>
    /// Provider-neutral observations of dependency-injection or composition-root
    /// registrations. A registration mechanism observation does not prove that
    /// every type discoverable by that mechanism was individually registered.
    /// </summary>
    public List<SemanticRegistrationEvidence> Registrations { get; init; } = [];

    /// <summary>Server HTTP endpoint declarations discovered by language-native semantic providers.</summary>
    public List<ApiEndpointEvidence> ServerApiEndpoints { get; init; } = [];

    /// <summary>Outbound HTTP client request declarations discovered by language-native semantic providers.</summary>
    public List<ApiClientRequestEvidence> ApiClientRequests { get; init; } = [];

    /// <summary>Source-level message integration observations discovered by language-native semantic providers.</summary>
    public List<MessageIntegrationEvidence> MessageIntegrations { get; init; } = [];

    public List<AnalysisDiagnostic> Diagnostics { get; init; } = [];

    public bool IsComplete => Status == SemanticAnalysisStatus.Completed;
}
