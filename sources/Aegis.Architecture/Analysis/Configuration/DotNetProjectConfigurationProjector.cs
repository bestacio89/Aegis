using System.Collections.Immutable;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Analysis.Configuration;

internal static class DotNetProjectConfigurationProjector
{
    public static DotNetProjectConfigurationProjection Create(DotNetProjectConfigurationSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var properties = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in snapshot.Properties
                     .Where(property => string.IsNullOrWhiteSpace(property.Condition) && IsLiteral(property.Value))
                     .GroupBy(property => property.Name, StringComparer.OrdinalIgnoreCase))
        {
            var values = group.Select(property => property.Value.Trim()).Distinct(StringComparer.Ordinal).ToArray();
            if (values.Length == 1)
                properties[group.Key] = values[0];
        }
        return new DotNetProjectConfigurationProjection(
            snapshot.ProjectPath,
            IsLiteral(snapshot.Sdk) ? snapshot.Sdk : null,
            properties.ToImmutable(),
            ProjectLiteralIncludes(snapshot, "PackageReference"),
            ProjectLiteralIncludes(snapshot, "ProjectReference"),
            snapshot.Status != DotNetConfigurationEvidenceStatus.Unavailable
                && !snapshot.Diagnostics.Any(diagnostic => diagnostic.AffectsCoverage));
    }

    public static ImmutableDictionary<string, string> CreateCompilerOptions(
        DotNetProjectConfigurationSnapshot snapshot,
        string? targetFramework)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var target = string.IsNullOrWhiteSpace(targetFramework)
            ? null
            : snapshot.Targets.FirstOrDefault(candidate =>
                candidate.TargetFrameworkStatus != DotNetConfigurationEvidenceStatus.Unavailable
                && candidate.TargetFramework.Equals(targetFramework, StringComparison.OrdinalIgnoreCase));
        var optionNames = new (string PropertyName, string OptionName)[]
        {
            ("LangVersion", "csharp.languageVersion"),
            ("DefineConstants", "csharp.defineConstants"),
            ("Nullable", "csharp.nullable"),
            ("OutputType", "csharp.outputType"),
            ("ImplicitUsings", "csharp.implicitUsings")
        };
        var options = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.Ordinal);

        foreach (var (propertyName, optionName) in optionNames)
        {
            var projectDeclarations = snapshot.Properties
                .Where(declaration => declaration.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            var propertyDeclarations = target is null
                ? projectDeclarations
                : target.Properties
                    .Where(declaration => declaration.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase))
                    .ToArray();

            if (target is not null && !DeclarationsMatch(projectDeclarations, propertyDeclarations))
                continue;

            if (propertyDeclarations.Length == 0
                || propertyDeclarations.Any(declaration =>
                    !string.IsNullOrWhiteSpace(declaration.Condition)
                    || !IsLiteral(declaration.Value)))
            {
                continue;
            }

            var values = propertyDeclarations
                .Select(declaration => declaration.Value.Trim())
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            if (values.Length == 1)
                options[optionName] = values[0];
        }

        return options.ToImmutable();
    }

    private static bool DeclarationsMatch(
        IReadOnlyCollection<DotNetProjectPropertyDeclaration> projectDeclarations,
        IReadOnlyCollection<DotNetProjectPropertyDeclaration> targetDeclarations)
    {
        if (projectDeclarations.Count != targetDeclarations.Count)
            return false;

        var projectOrdered = projectDeclarations
            .OrderBy(declaration => declaration.SourceFile, PathComparer)
            .ThenBy(declaration => declaration.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(declaration => declaration.Value, StringComparer.Ordinal)
            .ThenBy(declaration => declaration.Condition, StringComparer.Ordinal);
        var targetOrdered = targetDeclarations
            .OrderBy(declaration => declaration.SourceFile, PathComparer)
            .ThenBy(declaration => declaration.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(declaration => declaration.Value, StringComparer.Ordinal)
            .ThenBy(declaration => declaration.Condition, StringComparer.Ordinal);

        return projectOrdered.SequenceEqual(targetOrdered);
    }

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static ImmutableHashSet<string> ProjectLiteralIncludes(DotNetProjectConfigurationSnapshot snapshot, string itemType)
    {
        var builder = ImmutableHashSet.CreateBuilder<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in snapshot.Items)
        {
            if (!item.ItemType.Equals(itemType, StringComparison.OrdinalIgnoreCase)
                || !string.IsNullOrWhiteSpace(item.Condition)
                || string.IsNullOrWhiteSpace(item.Include)
                || !IsLiteral(item.Include))
                continue;
            foreach (var include in item.Include.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (IsLiteral(include))
                    builder.Add(include);
            }
        }
        return builder.ToImmutable();
    }

    private static bool IsLiteral(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && !value.Contains("$(", StringComparison.Ordinal)
        && !value.Contains("@(", StringComparison.Ordinal)
        && !value.Contains("%(", StringComparison.Ordinal)
        && !value.Contains('*')
        && !value.Contains('?');
}
