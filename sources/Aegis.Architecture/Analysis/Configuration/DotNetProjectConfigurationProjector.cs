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
