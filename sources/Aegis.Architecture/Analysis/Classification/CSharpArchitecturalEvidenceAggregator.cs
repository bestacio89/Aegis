using System.IO;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Analysis.Classification;

/// <summary>
/// Aggregates C# semantic evidence for a code container and joins it to the
/// canonical .NET project registry. This type applies evidence eligibility
/// rules but does not infer architectural responsibilities or capabilities.
/// </summary>
public static class CSharpArchitecturalEvidenceAggregator
{
    public static CSharpArchitecturalEvidenceSet Aggregate(
        ProjectArchitectureContext context,
        ArchitectureComponentContext component)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(component);

        if (!IsCSharpProject(component)
            || !TryNormalizePath(component.BuildModulePath, out var modulePath))
        {
            return CreateUnavailable(component.Id);
        }

        var projectCandidates = context.DotNetProjectConfigurations.Projects
            .Where(project => PathComparer.Equals(project.ProjectDirectory, modulePath))
            .OrderBy(project => project.ProjectPath, PathComparer)
            .ToArray();

        var ownershipStatus = projectCandidates.Length switch
        {
            0 => CSharpProjectOwnershipStatus.Unavailable,
            1 => CSharpProjectOwnershipStatus.Resolved,
            _ => CSharpProjectOwnershipStatus.Ambiguous
        };

        var project = ownershipStatus == CSharpProjectOwnershipStatus.Resolved
            ? projectCandidates[0]
            : null;

        var symbolIndex = context.SemanticSymbolIndex
            ?? SemanticSymbolIndex.Create(context.SemanticAnalysisRuns);
        var declarationRegistry = context.ClassificationEvidenceRegistry
            ?? ArchitecturalClassificationEvidenceRegistry.Create(symbolIndex, context.ArchitectureComponents);

        var matchingRunIndexes = context.SemanticAnalysisRuns
            .Select((run, index) => (run, index))
            .Where(item => IsCSharp(item.run.Language)
                && TryNormalizePath(item.run.ProjectPath, out var runPath)
                && PathComparer.Equals(runPath, modulePath))
            .Select(item => item.index)
            .ToHashSet();

        var declarations = declarationRegistry.ForCodeComponent(component.Id)
            .Where(evidence => matchingRunIndexes.Contains(evidence.RunIndex)
                && IsCSharp(evidence.Occurrence.Language))
            .OrderBy(evidence => evidence.RunIndex)
            .ThenBy(evidence => evidence.SymbolIndex)
            .ToArray();

        ArchitecturalClassificationEvidence[] resolvedDeclarations = [];
        if (project is not null)
        {
            resolvedDeclarations = declarations
                .Where(evidence => IsEligibleDeclaration(evidence, project))
                .ToArray();
        }

        var declarationsByRun = declarations
            .GroupBy(evidence => evidence.RunIndex)
            .ToDictionary(group => group.Key, group => group.ToArray());

        var relationshipRegistry = SemanticRelationshipEvidenceRegistry.Create(context.SemanticAnalysisRuns);
        var relationships = relationshipRegistry.Evidence
            .Where(evidence => matchingRunIndexes.Contains(evidence.RunIndex)
                && declarationsByRun.TryGetValue(evidence.RunIndex, out var runDeclarations)
                && runDeclarations.Any(declaration =>
                    string.Equals(
                        declaration.Occurrence.Symbol.Id,
                        evidence.Relationship.SourceSymbolId,
                        StringComparison.Ordinal)))
            .OrderBy(evidence => evidence.RunIndex)
            .ThenBy(evidence => evidence.RelationshipIndex)
            .ToArray();

        SemanticRelationshipEvidence[] resolvedRelationships = [];
        if (project is not null)
        {
            resolvedRelationships = relationships
                .Where(evidence => IsEligibleRelationship(
                    evidence,
                    declarationsByRun,
                    symbolIndex,
                    project))
                .ToArray();
        }

        var additionalReferences = project is null
            ? Array.Empty<ArchitecturalClassificationEvidenceReference>()
            : GetResolvedProjectEvidence(context, project).ToArray();

        var references = resolvedDeclarations
            .Select(evidence => new ArchitecturalClassificationEvidenceReference(
                ArchitecturalClassificationEvidenceKind.Declaration,
                evidence.EvidenceId))
            .Concat(resolvedRelationships.Select(evidence =>
                new ArchitecturalClassificationEvidenceReference(
                    ArchitecturalClassificationEvidenceKind.Relationship,
                    evidence.EvidenceId)))
            .Concat(additionalReferences)
            .Distinct()
            .OrderBy(reference => reference.Kind)
            .ThenBy(reference => reference.EvidenceId, StringComparer.Ordinal)
            .ToArray();

        SemanticAnalysisRun[] projectRuns = project is null
            ? Array.Empty<SemanticAnalysisRun>()
            : context.SemanticAnalysisRuns
                .Where(run => IsCSharp(run.Language)
                    && TryNormalizePath(run.ProjectPath, out var runPath)
                    && PathComparer.Equals(runPath, project.ProjectDirectory))
                .ToArray();

        var semanticCoverageComplete = ownershipStatus == CSharpProjectOwnershipStatus.Resolved
            && projectRuns.Length > 0
            && projectRuns.All(run =>
                run.Status == SemanticAnalysisStatus.Completed
                && run.SkippedFileCount == 0);

        return new CSharpArchitecturalEvidenceSet
        {
            CodeComponentId = component.Id,
            ProjectOwnershipStatus = ownershipStatus,
            ProjectPath = project?.ProjectPath,
            ProjectConfigurationComplete = project is not null
                && project.Status == DotNetConfigurationEvidenceStatus.Resolved
                && !project.Diagnostics.Any(diagnostic => diagnostic.AffectsCoverage),
            Declarations = declarations,
            ResolvedDeclarations = resolvedDeclarations,
            Relationships = relationships,
            ResolvedRelationships = resolvedRelationships,
            EvidenceReferences = references,
            SemanticCoverageComplete = semanticCoverageComplete
        };
    }


    private static IEnumerable<ArchitecturalClassificationEvidenceReference> GetResolvedProjectEvidence(
        ProjectArchitectureContext context,
        DotNetProjectConfigurationSnapshot project)
    {
        if (context.ServerApiEndpointDiscoveryRegistry is not null)
        {
            foreach (var endpoint in context.ServerApiEndpointDiscoveryRegistry.Evidence.Where(evidence =>
                         evidence.ResolutionStatus == ApiEndpointResolutionStatus.Resolved
                         && IsOwnedEvidence(evidence.ModulePath, evidence.SourceFile, project)
                         && IsCSharp(evidence.Language)))
            {
                yield return new ArchitecturalClassificationEvidenceReference(
                    ArchitecturalClassificationEvidenceKind.ApiEndpoint,
                    endpoint.EvidenceId);
            }
        }

        if (context.ApiClientRequestDiscoveryRegistry is not null)
        {
            foreach (var request in context.ApiClientRequestDiscoveryRegistry.Evidence.Where(evidence =>
                         evidence.ResolutionStatus == ApiClientRequestResolutionStatus.Resolved
                         && IsOwnedEvidence(evidence.ModulePath, evidence.SourceFile, project)
                         && IsCSharp(evidence.Language)))
            {
                yield return new ArchitecturalClassificationEvidenceReference(
                    ArchitecturalClassificationEvidenceKind.ApiClientRequest,
                    request.EvidenceId);
            }
        }

        if (context.DataAccessEvidenceRegistry is not null)
        {
            foreach (var access in context.DataAccessEvidenceRegistry.Evidence.Where(evidence =>
                         evidence.ResolutionStatus == IntegrationEvidenceResolutionStatus.Resolved
                         && IsOwnedEvidence(evidence.ModulePath, evidence.SourceFile, project)
                         && IsCSharp(evidence.Language)))
            {
                yield return new ArchitecturalClassificationEvidenceReference(
                    ArchitecturalClassificationEvidenceKind.DataAccess,
                    access.EvidenceId);
            }
        }
    }

    private static bool IsOwnedEvidence(
        string modulePath,
        string sourceFile,
        DotNetProjectConfigurationSnapshot project)
    {
        if (!TryNormalizePath(modulePath, out var normalizedModule)
            || !PathComparer.Equals(normalizedModule, project.ProjectDirectory)
            || !TryNormalizePath(sourceFile, out var normalizedSource))
        {
            return false;
        }

        var relativePath = Path.GetRelativePath(project.ProjectDirectory, normalizedSource);
        return !Path.IsPathRooted(relativePath)
            && !string.Equals(relativePath, "..", StringComparison.Ordinal)
            && !relativePath.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
            && !relativePath.StartsWith($"..{Path.AltDirectorySeparatorChar}", StringComparison.Ordinal);
    }

    private static bool IsEligibleDeclaration(
        ArchitecturalClassificationEvidence evidence,
        DotNetProjectConfigurationSnapshot project) =>
        evidence.RunStatus == SemanticAnalysisStatus.Completed
        && evidence.ResolutionStatus == SemanticEvidenceResolutionStatus.Resolved
        && evidence.Occurrence.Symbol.Origin is SemanticSymbolOrigin.Source or SemanticSymbolOrigin.Generated
        && !string.IsNullOrWhiteSpace(evidence.Occurrence.Symbol.Id)
        && evidence.Occurrence.OwnerProjectPath is not null
        && PathComparer.Equals(evidence.Occurrence.OwnerProjectPath, project.ProjectDirectory);

    private static bool IsEligibleRelationship(
        SemanticRelationshipEvidence evidence,
        IReadOnlyDictionary<int, ArchitecturalClassificationEvidence[]> declarationsByRun,
        SemanticSymbolIndex symbolIndex,
        DotNetProjectConfigurationSnapshot project)
    {
        var relationship = evidence.Relationship;
        if (evidence.RunStatus != SemanticAnalysisStatus.Completed
            || relationship.ResolutionStatus != SemanticResolutionStatus.Resolved
            || string.IsNullOrWhiteSpace(relationship.SourceSymbolId)
            || string.IsNullOrWhiteSpace(relationship.TargetSymbolId)
            || !declarationsByRun.TryGetValue(evidence.RunIndex, out var sourceDeclarations))
        {
            return false;
        }

        var sourceCandidates = sourceDeclarations
            .Where(declaration =>
                string.Equals(
                    declaration.Occurrence.Symbol.Id,
                    relationship.SourceSymbolId,
                    StringComparison.Ordinal)
                && IsEligibleDeclaration(declaration, project))
            .ToArray();

        if (sourceCandidates.Length != 1)
            return false;

        var targetCandidates = symbolIndex.ForRun(evidence.RunIndex)
            .Where(occurrence => string.Equals(
                occurrence.Symbol.Id,
                relationship.TargetSymbolId,
                StringComparison.Ordinal))
            .ToArray();

        return targetCandidates.Length == 1
            && targetCandidates[0].Symbol.EvidenceResolutionStatus == SemanticEvidenceResolutionStatus.Resolved;
    }

    private static bool IsCSharpProject(ArchitectureComponentContext component) =>
        IsCSharp(component.Language)
        && string.Equals(component.ComponentKind, "Project", StringComparison.OrdinalIgnoreCase);

    private static bool IsCSharp(string language) =>
        string.Equals(language, "C#", StringComparison.OrdinalIgnoreCase)
        || string.Equals(language, "CSharp", StringComparison.OrdinalIgnoreCase);

    private static CSharpArchitecturalEvidenceSet CreateUnavailable(string componentId) =>
        new()
        {
            CodeComponentId = componentId,
            ProjectOwnershipStatus = CSharpProjectOwnershipStatus.Unavailable
        };

    private static bool TryNormalizePath(string? path, out string normalizedPath)
    {
        normalizedPath = string.Empty;
        if (string.IsNullOrWhiteSpace(path))
            return false;

        try
        {
            normalizedPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            return true;
        }
        catch (Exception exception) when (
            exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
}
