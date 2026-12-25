using System.Collections.Immutable;
using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Analysis.Configuration;

internal sealed record DotNetProjectConfigurationProjection(
    string ProjectPath,
    string? Sdk,
    ImmutableDictionary<string, string> Properties,
    ImmutableHashSet<string> PackageReferences,
    ImmutableHashSet<string> ProjectReferences,
    bool IsComplete)
{
    public bool TryGetProperty(string name, out string value) => Properties.TryGetValue(name, out value!);

    public IReadOnlyList<string> TargetFrameworks
    {
        get
        {
            var hasTargetFrameworks = TryGetProperty("TargetFrameworks", out var frameworks);
            var hasTargetFramework = TryGetProperty("TargetFramework", out var framework);
            if (hasTargetFrameworks == hasTargetFramework)
                return [];
            var value = hasTargetFrameworks ? frameworks : framework;
            return value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
    }

    public IReadOnlyList<string> ResolveProjectReferences(DotNetProjectConfigurationRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        var resolved = new List<string>();
        foreach (var reference in ProjectReferences)
        {
            var normalizedReference = reference.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
            var targetPath = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ProjectPath)!, normalizedReference));
            if (registry.TryGetProject(targetPath, out _))
                resolved.Add(targetPath);
        }
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        return resolved.Distinct(comparer).OrderBy(path => path, comparer).ToArray();
    }
}
