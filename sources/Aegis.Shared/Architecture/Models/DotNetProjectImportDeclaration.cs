using Aegis.Shared.Architecture.Enums;

namespace Aegis.Shared.Architecture.Models;

/// <summary>
/// Preserves an MSBuild import declaration and the result of bounded,
/// read-only path resolution. The expression itself is never executed.
/// </summary>
public sealed record DotNetProjectImportDeclaration
{
    public DotNetProjectImportDeclaration(
        string projectExpression,
        string? condition,
        string sourceFile,
        DotNetConfigurationEvidenceStatus status,
        string? resolvedProjectPath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectExpression);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceFile);

        if (status == DotNetConfigurationEvidenceStatus.Resolved
            && string.IsNullOrWhiteSpace(resolvedProjectPath))
        {
            throw new ArgumentException(
                "A resolved import must identify its resolved project path.",
                nameof(resolvedProjectPath));
        }

        ProjectExpression = projectExpression;
        Condition = condition;
        SourceFile = Path.GetFullPath(sourceFile);
        Status = status;
        ResolvedProjectPath = string.IsNullOrWhiteSpace(resolvedProjectPath)
            ? null
            : Path.GetFullPath(resolvedProjectPath);
    }

    public string ProjectExpression { get; }

    public string? Condition { get; }

    public string SourceFile { get; }

    public DotNetConfigurationEvidenceStatus Status { get; }

    public string? ResolvedProjectPath { get; }
}
