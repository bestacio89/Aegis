using System.Text.Json;
using Aegis.Architecture.Analysis.Configuration;
using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Analysis.Semantics;

/// <summary>
/// Resolves only already-restored, target-specific C# compiler inputs.
/// This component reads project metadata and NuGet assets as data; it never
/// evaluates MSBuild, invokes restore/build, or executes project-controlled code.
/// </summary>
internal sealed class CSharpCompilationReferenceResolver
{
    private const int MaximumReferences = 4_096;
    private const int MaximumAssetFileBytes = 32 * 1024 * 1024;

    internal sealed record TargetReferences(
        string TargetFramework,
        IReadOnlyList<string> ReferencePaths,
        IReadOnlyList<string> UnresolvedDependencies,
        IReadOnlyList<AnalysisDiagnostic> Diagnostics,
        bool IsComplete);

    public IReadOnlyList<TargetReferences> Resolve(
        ProjectModuleContext module,
        string modulePath,
        IReadOnlyList<string> projectFiles,
        DotNetProjectConfigurationRegistry projectConfigurations,
        string? dotnetRootOverride = null)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentException.ThrowIfNullOrWhiteSpace(modulePath);
        ArgumentNullException.ThrowIfNull(projectFiles);
        ArgumentNullException.ThrowIfNull(projectConfigurations);

        var root = Path.GetFullPath(modulePath);
        var assetsPath = Path.Combine(root, "obj", "project.assets.json");
        var dotNetProjectFiles = projectFiles
            .Append(module.ProjectFile ?? string.Empty)
            .Where(file => !string.IsNullOrWhiteSpace(file)
                && Path.GetExtension(file).Equals(".csproj", StringComparison.OrdinalIgnoreCase))
            .Select(file => Path.IsPathRooted(file)
                ? Path.GetFullPath(file)
                : Path.GetFullPath(Path.Combine(root, file)))
            .Distinct(PathComparer)
            .OrderBy(file => file, PathComparer)
            .ToArray();

        if (dotNetProjectFiles.Length > 1)
        {
            var diagnostic = CreateDiagnostic(
                "CSharpProjectOwnershipAmbiguous",
                "Multiple C# project files share this module directory. Source-file ownership and the shared obj/project.assets.json target graph cannot be attributed safely to one project, so their references were not combined.",
                root);
            return
            [
                new TargetReferences(
                    "static-inferred",
                    Array.Empty<string>(),
                    dotNetProjectFiles,
                    [diagnostic],
                    false)
            ];
        }

        var declaredFrameworks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var configurationDiagnostics = new List<AnalysisDiagnostic>();
        var configurationComplete = true;

        if (dotNetProjectFiles.Length == 1)
        {
            var projectFile = dotNetProjectFiles[0];
            if (!projectConfigurations.TryGetProject(projectFile, out var snapshot) || snapshot is null)
            {
                configurationDiagnostics.Add(CreateDiagnostic(
                    "CSharpProjectConfigurationUnavailable",
                    "The C# project file has no matching entry in the canonical .NET project configuration registry. The semantic resolver will not reparse project XML.",
                    projectFile));
                configurationComplete = false;
            }
            else
            {
                var projection = DotNetProjectConfigurationProjector.Create(snapshot);
                foreach (var framework in projection.TargetFrameworks.Where(IsLiteralFrameworkMoniker))
                    declaredFrameworks.Add(framework);

                configurationDiagnostics.AddRange(snapshot.Diagnostics);
                configurationComplete = projection.IsComplete;
            }
        }

        using var assets = TryReadAssets(assetsPath, out var assetsDiagnostic);
        if (declaredFrameworks.Count == 0 && assets is not null)
        {
            foreach (var target in GetTargetNames(assets.RootElement))
            {
                var framework = GetFrameworkMoniker(target);
                if (framework is not null)
                    declaredFrameworks.Add(framework);
            }

            if (declaredFrameworks.Count > 0)
            {
                configurationDiagnostics.Add(CreateDiagnostic(
                    "CSharpTargetFrameworkInferredFromAssets",
                    "No unambiguous literal target framework was available from the canonical project snapshot. Target frameworks were observed in the existing NuGet assets file and are not asserted to be the effective current project configuration.",
                    assetsPath));
                configurationComplete = false;
            }
        }

        if (declaredFrameworks.Count == 0)
        {
            var diagnostics = configurationDiagnostics.ToList();
            diagnostics.Add(CreateDiagnostic(
                "CSharpTargetFrameworkUnknown",
                "No literal target framework from the canonical project registry or restored target graph was available. Host runtime references are not treated as target-framework references.",
                root));
            return
            [
                new TargetReferences(
                    "static-inferred",
                    Array.Empty<string>(),
                    ["TargetFramework"],
                    diagnostics,
                    false)
            ];
        }

        var dotnetRoot = dotnetRootOverride is not null ? Path.GetFullPath(dotnetRootOverride) : ResolveDotNetRoot();
        var results = new List<TargetReferences>();
        foreach (var framework in declaredFrameworks.OrderBy(value => value, StringComparer.OrdinalIgnoreCase))
        {
            var references = new HashSet<string>(PathComparer);
            var unresolved = new List<string>();
            var diagnostics = configurationDiagnostics.ToList();
            var complete = configurationComplete;

            if (assetsDiagnostic is not null)
            {
                diagnostics.Add(assetsDiagnostic);
                complete = false;
                unresolved.Add("project.assets.json");
            }

            var hasRidSpecificTargets = false;
            var target = assets is null
                ? default
                : FindNeutralTarget(assets.RootElement, framework, out hasRidSpecificTargets);

            if (target.ValueKind == JsonValueKind.Undefined)
            {
                var code = assets is not null && hasRidSpecificTargets
                    ? "CSharpNuGetRidTargetAssetsUnavailable"
                    : "CSharpNuGetTargetAssetsUnavailable";
                var message = assets is not null && hasRidSpecificTargets
                    ? $"Only RID-specific NuGet target assets were found for '{framework}'. No runtime identifier was declared for this analysis, so no RID-specific target was selected."
                    : $"No neutral restored NuGet target assets were found for '{framework}'. No package references were inferred.";
                diagnostics.Add(CreateDiagnostic(code, message, assetsPath));
                unresolved.Add($"NuGet target {framework}");
                complete = false;
            }
            else
            {
                AddPackageCompileAssets(
                    assets!.RootElement,
                    target,
                    references,
                    unresolved,
                    diagnostics,
                    ref complete);
                AddFrameworkReferencePack(
                    dotnetRoot,
                    framework,
                    assets.RootElement,
                    framework,
                    references,
                    unresolved,
                    diagnostics,
                    ref complete);
            }

            if (references.Count > MaximumReferences)
            {
                references = references.OrderBy(path => path, PathComparer)
                    .Take(MaximumReferences)
                    .ToHashSet(PathComparer);
                unresolved.Add("ReferenceLimitExceeded");
                diagnostics.Add(CreateDiagnostic(
                    "CSharpCompilationReferenceLimitExceeded",
                    $"The resolved reference set exceeded the {MaximumReferences} assembly safety limit and was truncated.",
                    root));
                complete = false;
            }

            results.Add(new TargetReferences(
                framework,
                references.OrderBy(path => path, PathComparer).ToArray(),
                unresolved.Distinct(StringComparer.Ordinal).OrderBy(value => value, StringComparer.Ordinal).ToArray(),
                diagnostics,
                complete));
        }

        return results;
    }

    private static JsonDocument? TryReadAssets(string path, out AnalysisDiagnostic? diagnostic)
    {
        diagnostic = null;
        try
        {
            if (!File.Exists(path))
            {
                diagnostic = CreateDiagnostic(
                    "CSharpNuGetAssetsMissing",
                    "The existing obj/project.assets.json file was not found. Restore was not invoked.",
                    path);
                return null;
            }

            var info = new FileInfo(path);
            if (info.Length <= 0 || info.Length > MaximumAssetFileBytes)
            {
                diagnostic = CreateDiagnostic(
                    "CSharpNuGetAssetsInvalidSize",
                    $"The NuGet assets file must be between 1 byte and {MaximumAssetFileBytes:N0} bytes.",
                    path);
                return null;
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return JsonDocument.Parse(stream, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
                MaxDepth = 64
            });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            diagnostic = CreateDiagnostic(
                "CSharpNuGetAssetsUnreadable",
                "The existing NuGet assets file could not be parsed; restore was not invoked.",
                path,
                exception.GetType().Name);
            return null;
        }
    }

    private static IEnumerable<string> GetTargetNames(JsonElement root)
    {
        if (!root.TryGetProperty("targets", out var targets) || targets.ValueKind != JsonValueKind.Object)
            return Array.Empty<string>();

        return targets.EnumerateObject().Select(property => property.Name).ToArray();
    }

    private static JsonElement FindNeutralTarget(JsonElement root, string framework, out bool hasRidSpecificTargets)
    {
        hasRidSpecificTargets = false;
        if (!root.TryGetProperty("targets", out var targets) || targets.ValueKind != JsonValueKind.Object)
            return default;

        foreach (var property in targets.EnumerateObject())
        {
            if (!StringComparer.OrdinalIgnoreCase.Equals(GetFrameworkMoniker(property.Name), framework))
                continue;

            if (property.Name.IndexOf('/') >= 0)
            {
                hasRidSpecificTargets = true;
                continue;
            }

            return property.Value;
        }

        return default;
    }

    private static string? GetFrameworkMoniker(string targetName)
    {
        var separator = targetName.IndexOf('/');
        var framework = separator < 0 ? targetName : targetName[..separator];
        return IsLiteralFrameworkMoniker(framework) ? framework : null;
    }

    private static bool IsLiteralFrameworkMoniker(string value) =>
        !string.IsNullOrWhiteSpace(value)
        && value.Length <= 128
        && value.All(character => char.IsLetterOrDigit(character) || character is '.' or '-' or '_')
        && value.Any(char.IsDigit)
        && !value.Contains("$(", StringComparison.Ordinal);

    private static void AddPackageCompileAssets(
        JsonElement root,
        JsonElement target,
        ISet<string> references,
        ICollection<string> unresolved,
        ICollection<AnalysisDiagnostic> diagnostics,
        ref bool complete)
    {
        if (!root.TryGetProperty("libraries", out var libraries)
            || libraries.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("packageFolders", out var packageFolders)
            || packageFolders.ValueKind != JsonValueKind.Object)
        {
            unresolved.Add("NuGet package library metadata");
            diagnostics.Add(CreateDiagnostic(
                "CSharpNuGetPackageMetadataMissing",
                "NuGet target assets do not contain the package library and folder maps required to resolve compile assets.",
                "project.assets.json"));
            complete = false;
            return;
        }

        foreach (var package in target.EnumerateObject())
        {
            if (!package.Value.TryGetProperty("compile", out var compile)
                || compile.ValueKind != JsonValueKind.Object
                || !libraries.TryGetProperty(package.Name, out var library)
                || !library.TryGetProperty("type", out var type))
                continue;

            if (StringComparer.OrdinalIgnoreCase.Equals(type.GetString(), "project"))
            {
                if (compile.EnumerateObject().Any(asset => !asset.Name.Equals("_._", StringComparison.Ordinal)))
                {
                    unresolved.Add($"ProjectReference:{package.Name}");
                    diagnostics.Add(CreateDiagnostic(
                        "CSharpProjectReferenceOutputUnavailable",
                        $"Project dependency '{package.Name}' has compile assets in the restore graph, but no verified existing target-compatible output was supplied. Referenced projects are never built.",
                        package.Name));
                    complete = false;
                }

                continue;
            }

            if (!StringComparer.OrdinalIgnoreCase.Equals(type.GetString(), "package")
                || !library.TryGetProperty("path", out var packagePathElement))
                continue;

            var packagePath = packagePathElement.GetString();
            if (string.IsNullOrWhiteSpace(packagePath) || Path.IsPathRooted(packagePath))
            {
                unresolved.Add(package.Name);
                complete = false;
                continue;
            }

            foreach (var asset in compile.EnumerateObject())
            {
                if (asset.Name.Equals("_._", StringComparison.Ordinal)
                    || !Path.GetExtension(asset.Name).Equals(".dll", StringComparison.OrdinalIgnoreCase))
                    continue;

                var resolved = false;
                foreach (var folder in packageFolders.EnumerateObject())
                {
                    var packageRoot = Path.GetFullPath(folder.Name);
                    var candidateRoot = Path.GetFullPath(Path.Combine(packageRoot, packagePath));
                    if (!IsWithin(candidateRoot, packageRoot))
                        continue;

                    var candidate = Path.GetFullPath(Path.Combine(
                        candidateRoot,
                        asset.Name.Replace('/', Path.DirectorySeparatorChar)));
                    if (!IsWithin(candidate, candidateRoot))
                        continue;

                    if (!File.Exists(candidate))
                        continue;

                    references.Add(candidate);
                    resolved = true;
                    break;
                }

                if (!resolved)
                {
                    unresolved.Add($"{package.Name}:{asset.Name}");
                    diagnostics.Add(CreateDiagnostic(
                        "CSharpNuGetCompileAssetUnavailable",
                        $"Compile asset '{asset.Name}' for package '{package.Name}' could not be resolved from its declared package folders.",
                        package.Name));
                    complete = false;
                }
            }
        }
    }

    private static void AddFrameworkReferencePack(
        string dotnetRoot,
        string framework,
        JsonElement assets,
        string targetFramework,
        ISet<string> references,
        ICollection<string> unresolved,
        ICollection<AnalysisDiagnostic> diagnostics,
        ref bool complete)
    {
        var frameworkNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Microsoft.NETCore.App"
        };

        if (assets.TryGetProperty("project", out var project)
            && project.TryGetProperty("frameworks", out var projectFrameworks)
            && projectFrameworks.ValueKind == JsonValueKind.Object
            && projectFrameworks.TryGetProperty(targetFramework, out var projectFramework)
            && projectFramework.TryGetProperty("frameworkReferences", out var frameworkReferences)
            && frameworkReferences.ValueKind == JsonValueKind.Object)
        {
            foreach (var frameworkReference in frameworkReferences.EnumerateObject())
                frameworkNames.Add(frameworkReference.Name);
        }

        foreach (var frameworkName in frameworkNames.OrderBy(value => value, StringComparer.Ordinal))
        {
            var packName = frameworkName.StartsWith("Microsoft.WindowsDesktop.App.", StringComparison.OrdinalIgnoreCase)
                ? "Microsoft.WindowsDesktop.App.Ref"
                : frameworkName + ".Ref";
            var referencePack = Path.Combine(dotnetRoot, "packs", packName);
            var referenceFolder = GetReferenceFolder(targetFramework);
            var expectedVersion = TryGetTargetFrameworkVersion(referenceFolder);
            var referenceDirectory = FindCompatibleReferenceDirectory(referencePack, referenceFolder, expectedVersion);

            if (referenceDirectory is null)
            {
                var compatibilityDescription = expectedVersion is null
                    ? "a compatible target-framework version"
                    : $"a {expectedVersion.Major}.{expectedVersion.Minor}.x pack version";
                unresolved.Add($"{packName}:{framework}");
                diagnostics.Add(CreateDiagnostic(
                    "CSharpFrameworkReferencePackUnavailable",
                    $"The reference pack '{packName}' for target '{framework}' is not installed with {compatibilityDescription}. Host runtime assemblies and incompatible pack versions are not substituted.",
                    referencePack));
                complete = false;
                continue;
            }

            foreach (var path in Directory.EnumerateFiles(referenceDirectory, "*.dll", SearchOption.TopDirectoryOnly))
                references.Add(Path.GetFullPath(path));
        }

        if (!references.Any())
        {
            unresolved.Add($"FrameworkReferencePacks:{framework}");
            complete = false;
        }
    }

    private static string GetReferenceFolder(string targetFramework)
    {
        var platformSeparator = targetFramework.IndexOf('-');
        return platformSeparator > 0 ? targetFramework[..platformSeparator] : targetFramework;
    }

    private static Version? TryGetTargetFrameworkVersion(string targetFramework)
    {
        var versionStart = targetFramework.StartsWith("netcoreapp", StringComparison.OrdinalIgnoreCase)
            ? "netcoreapp".Length
            : targetFramework.StartsWith("net", StringComparison.OrdinalIgnoreCase)
                ? "net".Length
                : -1;

        if (versionStart < 0)
            return null;

        var versionText = targetFramework[versionStart..];
        return versionText.IndexOf('.') >= 0
            && Version.TryParse(versionText, out var version)
                ? version
                : null;
    }

    private static string? FindCompatibleReferenceDirectory(
        string referencePack,
        string referenceFolder,
        Version? expectedVersion)
    {
        if (expectedVersion is null || !Directory.Exists(referencePack))
            return null;

        return Directory.EnumerateDirectories(referencePack)
            .Select(path => new
            {
                Path = path,
                Version = ParseVersion(Path.GetFileName(path))
            })
            .Where(candidate =>
                candidate.Version.Major == expectedVersion.Major
                && candidate.Version.Minor == expectedVersion.Minor)
            .OrderByDescending(candidate => candidate.Version)
            .Select(candidate => Path.Combine(candidate.Path, "ref", referenceFolder))
            .FirstOrDefault(Directory.Exists);
    }

    private static Version ParseVersion(string value) =>
        Version.TryParse(value.Split('-')[0], out var version) ? version : new Version(0, 0);

    private static string ResolveDotNetRoot()
    {
        var configured = Environment.GetEnvironmentVariable("DOTNET_ROOT");
        if (!string.IsNullOrWhiteSpace(configured) && Directory.Exists(configured))
            return Path.GetFullPath(configured);

        var runtimeAssembly = typeof(object).Assembly.Location;
        var directory = Path.GetDirectoryName(runtimeAssembly);
        for (var index = 0; index < 3 && directory is not null; index++)
            directory = Directory.GetParent(directory)?.FullName;

        return directory is not null && Directory.Exists(Path.Combine(directory, "packs"))
            ? directory
            : AppContext.BaseDirectory;
    }

    private static bool IsWithin(string candidate, string parent)
    {
        var relative = Path.GetRelativePath(parent, candidate);
        return !Path.IsPathRooted(relative)
            && relative != ".."
            && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
            && !relative.StartsWith($"..{Path.AltDirectorySeparatorChar}", StringComparison.Ordinal);
    }

    private static AnalysisDiagnostic CreateDiagnostic(
        string code,
        string message,
        string target,
        string? exceptionType = null) =>
        new()
        {
            Code = code,
            Component = nameof(CSharpCompilationReferenceResolver),
            Source = "SemanticAnalysis",
            Language = "C#",
            EngineId = "roslyn-csharp",
            Message = message,
            Target = target,
            ExceptionType = exceptionType,
            AffectsCoverage = true
        };

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
}
