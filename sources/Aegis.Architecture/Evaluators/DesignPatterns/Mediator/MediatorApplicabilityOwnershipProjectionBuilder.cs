using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// Projects semantic declaration occurrences through existing language-level
/// code containers, logical architecture memberships, and module source roots.
/// It does not rediscover architecture classifications or infer missing roles.
/// </summary>
public static class MediatorApplicabilityOwnershipProjectionBuilder
{
    public static MediatorApplicabilityOwnershipProjection Build(
        ProjectArchitectureContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var symbolIndex = context.SemanticSymbolIndex
            ?? SemanticSymbolIndex.Create(context.SemanticAnalysisRuns);

        var codeComponents = context.ArchitectureComponents
            .Where(component => !string.IsNullOrWhiteSpace(component.Id))
            .ToArray();

        var memberships = context.ArchitecturalComponentMemberships
            .Where(membership => !string.IsNullOrWhiteSpace(membership.CodeComponentId))
            .GroupBy(membership => membership.CodeComponentId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);

        var architecturalComponents = context.ArchitecturalComponents
            .Where(component => !string.IsNullOrWhiteSpace(component.Id))
            .GroupBy(component => component.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);

        var modules = context.Modules
            .Where(module => !string.IsNullOrWhiteSpace(module.Path))
            .Select(module => new ModuleEntry(module, TryNormalizePath(module.Path)))
            .Where(entry => entry.Path is not null)
            .GroupBy(entry => entry.Path!, PathComparer)
            .ToDictionary(group => group.Key, group => group.Select(entry => entry.Module).ToArray(), PathComparer);

        var projected = new List<MediatorApplicabilitySymbolOwnership>();

        foreach (var occurrence in symbolIndex.Occurrences
                     .OrderBy(item => item.RunIndex)
                     .ThenBy(item => item.SymbolIndex))
        {
            var symbol = occurrence.Symbol;
            if (symbol.Origin is not (SemanticSymbolOrigin.Source or SemanticSymbolOrigin.Generated))
            {
                projected.Add(CreateUnresolved(
                    occurrence,
                    MediatorApplicabilityOwnershipStatus.NotProjectOwned));
                continue;
            }

            var language = occurrence.Language;
            var modulePath = TryNormalizePath(occurrence.Run.ProjectPath);
            if (modulePath is null)
            {
                projected.Add(CreateUnresolved(
                    occurrence,
                    MediatorApplicabilityOwnershipStatus.MissingCodeContainer));
                continue;
            }

            var moduleName = ResolveModuleName(modulePath, modules);
            var componentKind = InferComponentKind(language, symbol.ContainerKind);
            var componentName = componentKind.Equals("Project", StringComparison.OrdinalIgnoreCase)
                ? moduleName
                : string.IsNullOrWhiteSpace(symbol.ContainerName)
                    ? "<default>"
                    : symbol.ContainerName.Trim();

            var codeMatches = codeComponents
                .Where(component =>
                    PathEquals(component.BuildModulePath, modulePath)
                    && string.Equals(component.Language, language, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(component.ComponentKind, componentKind, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(component.QualifiedName, componentName, StringComparison.Ordinal))
                .ToArray();

            if (codeMatches.Length == 0)
            {
                projected.Add(CreateUnresolved(
                    occurrence,
                    MediatorApplicabilityOwnershipStatus.MissingCodeContainer));
                continue;
            }

            if (codeMatches.Length != 1)
            {
                projected.Add(CreateUnresolved(
                    occurrence,
                    MediatorApplicabilityOwnershipStatus.AmbiguousCodeContainer));
                continue;
            }

            var codeComponent = codeMatches[0];
            if (!memberships.TryGetValue(codeComponent.Id, out var membershipMatches))
            {
                projected.Add(CreateUnresolved(
                    occurrence,
                    MediatorApplicabilityOwnershipStatus.MissingMembership,
                    codeComponent.Id));
                continue;
            }

            if (membershipMatches.Length != 1)
            {
                projected.Add(CreateUnresolved(
                    occurrence,
                    MediatorApplicabilityOwnershipStatus.AmbiguousMembership,
                    codeComponent.Id));
                continue;
            }

            var membership = membershipMatches[0];
            if (membership.ClassificationSource == ArchitectureClassificationSource.Unclassified
                || string.IsNullOrWhiteSpace(membership.ArchitecturalComponentId)
                || membership.Confidence <= 0
                || string.IsNullOrWhiteSpace(membership.Explanation))
            {
                projected.Add(CreateUnresolved(
                    occurrence,
                    MediatorApplicabilityOwnershipStatus.UnclassifiedMembership,
                    codeComponent.Id,
                    membership));
                continue;
            }

            if (!architecturalComponents.TryGetValue(
                    membership.ArchitecturalComponentId,
                    out var architecturalMatches))
            {
                projected.Add(CreateUnresolved(
                    occurrence,
                    MediatorApplicabilityOwnershipStatus.MissingArchitecturalComponent,
                    codeComponent.Id,
                    membership));
                continue;
            }

            if (architecturalMatches.Length != 1)
            {
                projected.Add(CreateUnresolved(
                    occurrence,
                    MediatorApplicabilityOwnershipStatus.AmbiguousArchitecturalComponent,
                    codeComponent.Id,
                    membership));
                continue;
            }

            var architecturalComponent = architecturalMatches[0];
            if (string.IsNullOrWhiteSpace(architecturalComponent.Role))
            {
                projected.Add(CreateUnresolved(
                    occurrence,
                    MediatorApplicabilityOwnershipStatus.MissingArchitecturalRole,
                    codeComponent.Id,
                    membership,
                    architecturalComponent));
                continue;
            }

            var sourceOwnership = ResolveSourceOwnership(
                occurrence,
                modulePath,
                modules);

            if (sourceOwnership == ProjectSourceRootOwnership.Unknown)
            {
                projected.Add(CreateUnresolved(
                    occurrence,
                    MediatorApplicabilityOwnershipStatus.UnknownSourceOwnership,
                    codeComponent.Id,
                    membership,
                    architecturalComponent,
                    sourceOwnership));
                continue;
            }

            if (sourceOwnership == ProjectSourceRootOwnership.Test)
            {
                projected.Add(CreateUnresolved(
                    occurrence,
                    MediatorApplicabilityOwnershipStatus.TestOwned,
                    codeComponent.Id,
                    membership,
                    architecturalComponent,
                    sourceOwnership));
                continue;
            }

            projected.Add(new MediatorApplicabilitySymbolOwnership(
                occurrence,
                MediatorApplicabilityOwnershipStatus.Resolved,
                codeComponent.Id,
                architecturalComponent.Id,
                architecturalComponent.Name,
                architecturalComponent.Role.Trim(),
                membership.ClassificationSource,
                membership.Confidence,
                membership.ClassificationRuleId,
                membership.Explanation,
                sourceOwnership));
        }

        return new MediatorApplicabilityOwnershipProjection(
            Array.AsReadOnly(projected.ToArray()));
    }

    private static MediatorApplicabilitySymbolOwnership CreateUnresolved(
        SemanticSymbolOccurrence occurrence,
        MediatorApplicabilityOwnershipStatus status,
        string? codeComponentId = null,
        ArchitecturalComponentMembership? membership = null,
        ArchitecturalComponentContext? architecturalComponent = null,
        ProjectSourceRootOwnership sourceOwnership = ProjectSourceRootOwnership.Unknown) =>
        new(
            occurrence,
            status,
            codeComponentId,
            architecturalComponent?.Id ?? membership?.ArchitecturalComponentId,
            architecturalComponent?.Name,
            architecturalComponent?.Role,
            membership?.ClassificationSource,
            membership?.Confidence,
            membership?.ClassificationRuleId,
            membership?.Explanation,
            sourceOwnership);

    private static ProjectSourceRootOwnership ResolveSourceOwnership(
        SemanticSymbolOccurrence occurrence,
        string modulePath,
        IReadOnlyDictionary<string, ProjectModuleContext[]> modules)
    {
        if (occurrence.Symbol.IsTestCode)
            return ProjectSourceRootOwnership.Test;

        if (!modules.TryGetValue(modulePath, out var moduleMatches)
            || moduleMatches.Length != 1)
        {
            return ProjectSourceRootOwnership.Unknown;
        }

        var module = moduleMatches[0];
        if (module.IsTestProject
            || module.IsTestSupport
            || string.Equals(module.Type, "Test", StringComparison.OrdinalIgnoreCase)
            || string.Equals(module.Type, "TestSupport", StringComparison.OrdinalIgnoreCase)
            || string.Equals(module.ProjectKind, "Test", StringComparison.OrdinalIgnoreCase)
            || string.Equals(module.ProjectKind, "TestSupport", StringComparison.OrdinalIgnoreCase))
        {
            return ProjectSourceRootOwnership.Test;
        }

        if (string.IsNullOrWhiteSpace(occurrence.Symbol.FilePath))
            return ProjectSourceRootOwnership.Unknown;

        var filePath = TryNormalizePath(occurrence.Symbol.FilePath);
        if (filePath is null)
            return ProjectSourceRootOwnership.Unknown;

        var matchingRoots = module.SourceRoots
            .Where(root => root.ContainsLanguage(occurrence.Language))
            .Select(root => new
            {
                Root = root,
                Directory = TryNormalizePath(root.Directory)
            })
            .Where(item => item.Directory is not null
                && IsPathWithin(filePath, item.Directory))
            .OrderByDescending(item => item.Directory!.Length)
            .ToArray();

        if (matchingRoots.Length == 0)
            return ProjectSourceRootOwnership.Unknown;

        if (matchingRoots.Length > 1
            && matchingRoots[0].Directory!.Length == matchingRoots[1].Directory!.Length)
        {
            return ProjectSourceRootOwnership.Unknown;
        }

        return matchingRoots[0].Root.Ownership;
    }

    private static bool IsPathWithin(string filePath, string directory)
    {
        var relativePath = Path.GetRelativePath(directory, filePath);
        return !Path.IsPathRooted(relativePath)
            && !string.Equals(relativePath, ".", PathComparison)
            && !string.Equals(relativePath, "..", PathComparison)
            && !relativePath.StartsWith($"..{Path.DirectorySeparatorChar}", PathComparison)
            && !relativePath.StartsWith($"..{Path.AltDirectorySeparatorChar}", PathComparison);
    }

    private static string ResolveModuleName(
        string modulePath,
        IReadOnlyDictionary<string, ProjectModuleContext[]> modules)
    {
        if (modules.TryGetValue(modulePath, out var matches) && matches.Length == 1)
            return matches[0].Name;

        return Path.GetFileName(modulePath);
    }

    private static string InferComponentKind(string language, string? providerKind)
    {
        if (language.Equals("C#", StringComparison.OrdinalIgnoreCase)
            || language.Equals("CSharp", StringComparison.OrdinalIgnoreCase))
        {
            return "Project";
        }

        if (!string.IsNullOrWhiteSpace(providerKind))
            return providerKind.Trim();

        return language.ToLowerInvariant() switch
        {
            "java" or "kotlin" or "python" => "Package",
            "typescript" or "javascript" => "Module",
            _ => "Module"
        };
    }

    private static bool PathEquals(string left, string right)
    {
        var leftPath = TryNormalizePath(left);
        var rightPath = TryNormalizePath(right);
        return leftPath is not null && rightPath is not null
            && PathComparer.Equals(leftPath, rightPath);
    }

    private static string? TryNormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch (Exception exception) when (
            exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private sealed record ModuleEntry(ProjectModuleContext Module, string? Path);
}
