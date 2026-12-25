using System.Text.Json;
using Aegis.Shared.Architecture.Models;
using Aegis.Architecture.Analysis.Configuration;

namespace Aegis.Architecture.Analysis.Detectors;

internal static class DependencyDetector
{
    public static void Analyze(
        ProjectArchitectureContext ctx,
        List<string> files,
        bool includeProjectReferences = true)
    {
        var dependencies = new HashSet<string>(
            ctx.DetectedDependencies,
            StringComparer.OrdinalIgnoreCase);


        // BuildSystem identifies the repository's primary build system, but a
        // repository may contain several independently buildable applications.
        // Inspect every supported manifest family rather than letting the first
        // language detected suppress dependencies from sibling projects.
        if (files.Any(file => file.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)))
            AnalyzeDotNet(ctx, dependencies);

        if (files.Any(file => Path.GetFileName(file).Equals(
                "package.json",
                StringComparison.OrdinalIgnoreCase)))
            AnalyzeNode(ctx, files, dependencies);

        if (files.Any(file => Path.GetFileName(file).Equals(
                "pom.xml",
                StringComparison.OrdinalIgnoreCase)))
            AnalyzeJava(ctx, files, dependencies);

        if (files.Any(file =>
                Path.GetFileName(file).Equals("build.gradle", StringComparison.OrdinalIgnoreCase)
                || Path.GetFileName(file).Equals("build.gradle.kts", StringComparison.OrdinalIgnoreCase)))
            AnalyzeGradle(ctx, dependencies);


        ctx.DetectedDependencies =
            dependencies.ToList();

        // Package manifests populate DetectedDependencies only. Internal
        // architecture edges come from explicit project references or build-tool
        // project dependencies, never from third-party package coordinates.
        if (includeProjectReferences && ctx.Modules.Count > 0)
        {
            AnalyzeDotNetProjectReferences(ctx);
            JavaProjectDependencyDetector.Analyze(ctx);
        }
    }



    private static void AnalyzeDotNetProjectReferences(ProjectArchitectureContext context)
    {
        context.Dependencies.RemoveAll(dependency =>
            string.Equals(dependency.DependencyType, "ProjectReference", StringComparison.OrdinalIgnoreCase));
        foreach (var snapshot in context.DotNetProjectConfigurations.Projects)
        {
            var projection = DotNetProjectConfigurationProjector.Create(snapshot);
            var sourceModule = ResolveUniqueDotNetModule(context, snapshot.ProjectPath);
            if (sourceModule is null)
                continue;
            var sourceLayer = sourceModule.Layers.FirstOrDefault()?.Name ?? "Unclassified";
            foreach (var targetPath in projection.ResolveProjectReferences(context.DotNetProjectConfigurations))
            {
                var targetModule = ResolveUniqueDotNetModule(context, targetPath);
                if (targetModule is null)
                    continue;
                var targetLayer = targetModule.Layers.FirstOrDefault()?.Name ?? "Unclassified";
                var scope = sourceModule.IsTestProject || sourceModule.IsTestSupport
                    || targetModule.IsTestProject || targetModule.IsTestSupport ? "Test" : "Production";
                context.Dependencies.Add(new ArchitectureDependencyContext
                {
                    Source = sourceModule.Name,
                    SourceLayer = sourceLayer,
                    SourceProjectPath = Path.GetFullPath(sourceModule.Path),
                    Target = targetModule.Name,
                    TargetLayer = targetLayer,
                    TargetProjectPath = Path.GetFullPath(targetModule.Path),
                    DependencyType = "ProjectReference",
                    Scope = scope,
                    File = snapshot.ProjectPath
                });
            }
        }
        var unique = context.Dependencies
            .GroupBy(dependency =>
                    $"{dependency.DependencyType}|{dependency.File}|{dependency.SourceProjectPath}|{dependency.TargetProjectPath}|{dependency.Source}|{dependency.Target}|{dependency.Scope}",
                OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
            .Select(group => group.First()).ToArray();
        context.Dependencies = unique.ToList();
    }

    private static ProjectModuleContext? ResolveUniqueDotNetModule(ProjectArchitectureContext context, string projectPath)
    {
        var normalized = Path.GetFullPath(projectPath);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var candidates = context.Modules.Where(module =>
                module.ProjectFiles.Count(file => file.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)) == 1
                && module.ProjectFiles.Any(file => string.Equals(Path.GetFullPath(file), normalized, comparison)))
            .Take(2).ToArray();
        return candidates.Length == 1 ? candidates[0] : null;
    }

    private static void AnalyzeDotNet(ProjectArchitectureContext context, HashSet<string> dependencies)
    {
        foreach (var snapshot in context.DotNetProjectConfigurations.Projects)
        {
            dependencies.UnionWith(DotNetProjectConfigurationProjector.Create(snapshot).PackageReferences);
        }
    }

    private static void AnalyzeNode(
        ProjectArchitectureContext ctx,
        List<string> files,
        HashSet<string> dependencies)
    {
        foreach (var packageFile in files.Where(file =>
                     Path.GetFileName(file).Equals(
                         "package.json",
                         StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(packageFile));

                foreach (var section in new[]
                         {
                             "dependencies",
                             "devDependencies",
                             "peerDependencies",
                             "optionalDependencies"
                         })
                {
                    if (!document.RootElement.TryGetProperty(
                            section,
                            out var dependencyNode)
                        || dependencyNode.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    foreach (var dependency in dependencyNode.EnumerateObject())
                        dependencies.Add(dependency.Name);
                }
            }
            catch (Exception exception) when (
                exception is JsonException
                    or IOException
                    or UnauthorizedAccessException)
            {
                // Invalid or unreadable manifests are not dependency evidence.
                // Continue with sibling packages in the same repository.
            }
        }
    }


    private static void AnalyzeJava(
        ProjectArchitectureContext context,
        List<string> files,
        HashSet<string> dependencies)
    {
        foreach (var evidence in context.DependencyEvidence.Where(dependency =>
                     dependency.Ecosystem.Equals("Maven", StringComparison.OrdinalIgnoreCase)))
        {
            dependencies.Add(evidence.Name);
        }
    }


    private static void AnalyzeGradle(
        ProjectArchitectureContext context,
        HashSet<string> dependencies)
    {
        foreach (var evidence in context.DependencyEvidence.Where(dependency =>
                     dependency.Ecosystem.Equals("Gradle", StringComparison.OrdinalIgnoreCase)))
        {
            dependencies.Add(evidence.Name);
        }
    }

}