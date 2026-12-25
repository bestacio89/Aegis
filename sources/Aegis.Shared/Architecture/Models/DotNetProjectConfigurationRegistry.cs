using System.Collections.Immutable;

namespace Aegis.Shared.Architecture.Models;

/// <summary>
/// The canonical immutable index of discovered .NET project configurations.
/// Project identity is the normalized project-file path, not its containing
/// directory or display name.
/// </summary>
public sealed class DotNetProjectConfigurationRegistry
{
    private static readonly StringComparer ProjectPathComparer =
        OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

    private readonly ImmutableDictionary<string, DotNetProjectConfigurationSnapshot> _projects;

    public static DotNetProjectConfigurationRegistry Empty { get; } =
        new(ImmutableArray<DotNetProjectConfigurationSnapshot>.Empty);

    public DotNetProjectConfigurationRegistry(
        ImmutableArray<DotNetProjectConfigurationSnapshot> projects)
    {
        if (projects.IsDefault)
            throw new ArgumentException("The project collection must be initialized.", nameof(projects));

        var builder = ImmutableDictionary.CreateBuilder<string, DotNetProjectConfigurationSnapshot>(
            ProjectPathComparer);

        foreach (var project in projects)
        {
            ArgumentNullException.ThrowIfNull(project);

            if (!builder.TryAdd(project.ProjectPath, project))
            {
                throw new ArgumentException(
                    $"A .NET project configuration already exists for '{project.ProjectPath}'.",
                    nameof(projects));
            }
        }

        _projects = builder.ToImmutable();
        Projects = _projects.Values
            .OrderBy(project => project.ProjectPath, ProjectPathComparer)
            .ToImmutableArray();
    }

    public ImmutableArray<DotNetProjectConfigurationSnapshot> Projects { get; }

    public int Count => _projects.Count;

    public bool TryGetProject(
        string projectPath,
        out DotNetProjectConfigurationSnapshot? project)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectPath);
        return _projects.TryGetValue(Path.GetFullPath(projectPath), out project);
    }

    public DotNetProjectConfigurationSnapshot GetRequiredProject(string projectPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectPath);

        var normalizedPath = Path.GetFullPath(projectPath);
        return _projects.TryGetValue(normalizedPath, out var project)
            ? project
            : throw new KeyNotFoundException(
                $"No canonical .NET project configuration exists for '{normalizedPath}'.");
    }
}
