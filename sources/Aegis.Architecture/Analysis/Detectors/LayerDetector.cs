using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Aegis.Shared.Architecture.Models.Policies.Architecture;

namespace Aegis.Architecture.Analysis.Detectors;

internal static class LayerDetector
{
    public static void Analyze(
        ProjectArchitectureContext context,
        IReadOnlyCollection<string> files,
        ArchitecturePolicy? policy = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(files);

        var layerHints = policy?.LayerHints
            ?? new ArchitecturePolicy().LayerHints;

        context.Layers.Clear();

        foreach (var module in context.Modules)
            module.Layers.Clear();

        var normalizedModules = context.Modules
            .Select(module => new
            {
                Module = module,
                Path = Path.GetFullPath(module.Path)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            })
            .OrderByDescending(item => item.Path.Length)
            .ToArray();

        var filesByModule = context.Modules.ToDictionary(
            module => module,
            _ => new List<string>());

        foreach (var file in files)
        {
            var fullPath = Path.GetFullPath(file);
            var owner = normalizedModules.FirstOrDefault(item =>
                string.Equals(fullPath, item.Path, StringComparison.OrdinalIgnoreCase)
                || fullPath.StartsWith(
                    item.Path + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase));

            if (owner is not null)
                filesByModule[owner.Module].Add(file);
        }

        var moduleLayers = new List<ProjectLayerContext>();

        foreach (var module in context.Modules)
        {
            var (layerName, confidence) = ResolveLayer(
                module,
                filesByModule[module],
                layerHints,
                context);

            var layer = new ProjectLayerContext
            {
                Name = layerName,
                Path = module.Path,
                Files = filesByModule[module],
                Confidence = confidence
            };

            module.Layers.Add(layer);
            moduleLayers.Add(layer);
        }

        // A project/module is not itself an architectural layer. The top-level
        // inventory contains production semantic roles with their owned files
        // aggregated. Test projects and test-support modules retain their own
        // path-specific Tests layer without becoming production architecture layers.
        var productionLayers = context.Modules
            .Where(module => !module.IsTestProject
                && !module.IsTestSupport
                && !module.Roles.Contains(ProjectModuleRole.Test)
                && !module.Roles.Contains(ProjectModuleRole.TestSupport))
            .SelectMany(module => module.Layers);

        foreach (var group in productionLayers.GroupBy(
                     layer => layer.Name,
                     StringComparer.OrdinalIgnoreCase))
        {
            context.Layers.Add(new ProjectLayerContext
            {
                Name = group.Key,
                Path = context.RootPath,
                Files = group.SelectMany(layer => layer.Files)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList(),
                Confidence = group.Min(layer => layer.Confidence)
            });
        }
    }

    private static (string Name, double Confidence) ResolveLayer(
        ProjectModuleContext module,
        IReadOnlyCollection<string> moduleFiles,
        IReadOnlyDictionary<string, string[]> layerHints,
        ProjectArchitectureContext context)
    {
        var isAmbiguousDotNetProject = module.Languages.Contains("C#", StringComparer.OrdinalIgnoreCase)
            && module.ProjectFiles.Count(path =>
                path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)) > 1;
        var projectIdentifiers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!isAmbiguousDotNetProject && !string.IsNullOrWhiteSpace(module.ProjectFile))
        {
            AddIdentifiers(projectIdentifiers, module.Name);
            AddIdentifiers(
                projectIdentifiers,
                Path.GetFileNameWithoutExtension(module.ProjectFile));
        }

        var projectMatches = FindMatchingLayers(layerHints, projectIdentifiers);
        var folderIdentifiers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        AddIdentifiers(folderIdentifiers, Path.GetFileName(module.Path));

        foreach (var file in moduleFiles)
        {
            var relativePath = Path.GetRelativePath(
                Path.GetFullPath(module.Path),
                Path.GetFullPath(file));
            var directory = Path.GetDirectoryName(relativePath);

            if (string.IsNullOrWhiteSpace(directory))
                continue;

            foreach (var segment in directory.Split(
                         [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                         StringSplitOptions.RemoveEmptyEntries))
            {
                AddIdentifiers(folderIdentifiers, segment);
            }
        }

        folderIdentifiers.ExceptWith(projectIdentifiers);
        var folderMatches = FindMatchingLayers(layerHints, folderIdentifiers);

        // A package manifest carries an explicit package identity that can
        // disambiguate a directory-derived module type (for example, client-app
        // under a directory named "ui"). Other project names remain supporting
        // evidence and must not override a more specific resolved module type.
        var hasExplicitPackageIdentity = !isAmbiguousDotNetProject
            && string.Equals(
                Path.GetFileName(module.ProjectFile),
                "package.json",
                StringComparison.OrdinalIgnoreCase);
        if (hasExplicitPackageIdentity && projectMatches.Length == 1)
            return (projectMatches[0], 0.9);

        // Explicit client application boundaries establish the architectural
        // client layer. Platform-owned folders (Unity Assets, Library, etc.) are
        // implementation structure, not competing layer claims.
        if (!isAmbiguousDotNetProject
            && (module.ProjectKind.Equals("ClientApplication", StringComparison.OrdinalIgnoreCase)
                || module.ProjectKind.Equals("UnityProject", StringComparison.OrdinalIgnoreCase)))
        {
            return ("Client", 0.95);
        }

        // A resolved, specific module type remains authoritative over generic
        // project-name tokens such as "Common". Independent source-folder evidence
        // can still block a contradictory resolved type.
        var inferredLayer = isAmbiguousDotNetProject
            ? null
            : ResolveKnownLayerName(module.Type);
        if (inferredLayer is not null)
        {
            if (folderMatches.Length == 1
                && !folderMatches[0].Equals(inferredLayer, StringComparison.OrdinalIgnoreCase))
            {
                AddFallbackDiagnostic(
                    context,
                    module,
                    "ModuleLayerHintsAmbiguous",
                    "Module identity and independent source-folder hints identify conflicting architectural layers; a conservative fallback classification was applied pending an explicit mapping.");
                return (ResolveFallbackLayer(module), 0.25);
            }

            return (inferredLayer, folderMatches.Length == 1 ? 0.85 : 0.95);
        }

        if (projectMatches.Length == 1 && folderMatches.Length == 1)
        {
            if (projectMatches[0].Equals(folderMatches[0], StringComparison.OrdinalIgnoreCase))
                return (projectMatches[0], 0.9);

            AddFallbackDiagnostic(
                context,
                module,
                "ModuleLayerHintsAmbiguous",
                "Project-name and source-folder hints identify conflicting architectural layers; a conservative fallback classification was applied pending an explicit mapping.");
            return (ResolveFallbackLayer(module), 0.25);
        }

        if (projectMatches.Length == 1 && folderMatches.Length > 1)
        {
            AddFallbackDiagnostic(
                context,
                module,
                "ModuleLayerHintsAmbiguous",
                "A unique project-name hint conflicts with multiple source-folder hints; a conservative fallback classification was applied pending an explicit mapping.");
            return (ResolveFallbackLayer(module), 0.25);
        }

        if (projectMatches.Length == 1)
            return (projectMatches[0], 0.9);

        if (folderMatches.Length == 1)
            return (folderMatches[0], 0.85);

        if (folderMatches.Length > 1)
        {
            AddFallbackDiagnostic(
                context,
                module,
                "ModuleLayerHintsAmbiguous",
                "Multiple source-folder layer hints matched with equal authority; a conservative fallback classification was applied pending an explicit mapping.");
            return (ResolveFallbackLayer(module), 0.25);
        }

        if (projectMatches.Length > 1)
        {
            AddFallbackDiagnostic(
                context,
                module,
                "ModuleLayerHintsAmbiguous",
                "Multiple project-name layer hints matched with equal authority and no unique source-folder hint resolved the conflict; a conservative fallback classification was applied.");
            return (ResolveFallbackLayer(module), 0.25);
        }

        AddFallbackDiagnostic(
            context,
            module,
            "ModuleLayerClassificationFallback",
            "No project or source-folder convention identified an architectural layer; a conservative fallback classification was applied.");
        return (ResolveFallbackLayer(module), 0.35);
    }

    private static string[] FindMatchingLayers(
        IReadOnlyDictionary<string, string[]> layerHints,
        IReadOnlySet<string> identifiers) =>
        layerHints
            .Where(pair =>
                !string.IsNullOrWhiteSpace(pair.Key)
                && pair.Value is not null
                && pair.Value.Any(hint => HintMatches(hint, identifiers)))
            .Select(pair => pair.Key.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private static bool HintMatches(
        string? hint,
        IReadOnlySet<string> identifiers)
    {
        if (string.IsNullOrWhiteSpace(hint))
            return false;

        var normalizedHint = NormalizeIdentifier(hint);
        return normalizedHint.Length > 0 && identifiers.Contains(normalizedHint);
    }

    private static void AddIdentifiers(
        ISet<string> identifiers,
        string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return;

        var normalized = NormalizeIdentifier(value);
        if (normalized.Length > 0)
            identifiers.Add(normalized);

        foreach (var token in SplitIdentifier(value))
            identifiers.Add(token);
    }

    private static IEnumerable<string> SplitIdentifier(string value)
    {
        var token = new System.Text.StringBuilder();

        for (var index = 0; index < value.Length; index++)
        {
            var current = value[index];

            if (!char.IsLetterOrDigit(current))
            {
                if (token.Length > 0)
                {
                    yield return token.ToString().ToLowerInvariant();
                    token.Clear();
                }

                continue;
            }

            if (char.IsUpper(current)
                && token.Length > 0
                && (char.IsLower(value[index - 1]) || char.IsDigit(value[index - 1])))
            {
                yield return token.ToString().ToLowerInvariant();
                token.Clear();
            }

            token.Append(current);
        }

        if (token.Length > 0)
            yield return token.ToString().ToLowerInvariant();
    }

    private static string NormalizeIdentifier(string value) =>
        new(value
            .Where(char.IsLetterOrDigit)
            .Select(char.ToLowerInvariant)
            .ToArray());

    private static string ResolveFallbackLayer(ProjectModuleContext module)
    {
        if (module.IsTestProject || module.IsTestSupport)
            return "Tests";
        if (module.Roles.Contains(ProjectModuleRole.Shared))
            return "Shared";
        if (module.Roles.Contains(ProjectModuleRole.Frontend))
            return "Presentation";
        if (module.Roles.Contains(ProjectModuleRole.Backend))
            return "Api";
        if (module.Roles.Contains(ProjectModuleRole.Desktop))
            return "Client";
        return "Library";
    }

    private static void AddFallbackDiagnostic(
        ProjectArchitectureContext context,
        ProjectModuleContext module,
        string code,
        string message)
    {
        context.ArchitectureClassificationDiagnostics.Add(new ArchitectureClassificationDiagnostic
        {
            Code = code,
            Severity = "Information",
            Message = message,
            Target = module.Name,
            Language = module.Languages.Count == 1 ? module.Languages[0] : string.Join(", ", module.Languages),
            ModulePath = module.Path,
            AffectsCoverage = true
        });
    }

    private static string? ResolveKnownLayerName(string? type) =>
        type?.Trim().ToLowerInvariant() switch
        {
            "api" => "Api",
            "application" => "Application",
            "domain" => "Domain",
            "infrastructure" => "Infrastructure",
            "contracts" => "Contracts",
            "presentation" => "Presentation",
            "consumer" => "Consumer",
            "client" => "Client",
            "shared" => "Shared",
            "library" => "Library",
            "test" => "Tests",
            "testsupport" => "Tests",
            "unity" => "Client",
            _ => null
        };
}
