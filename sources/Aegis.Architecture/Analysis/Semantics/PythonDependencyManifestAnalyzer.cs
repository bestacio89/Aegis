using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Analysis.Semantics;

/// <summary>
/// Extracts direct PyPI dependency declarations from bounded, module-owned
/// requirements files and PEP 621 project metadata. It never resolves or installs packages.
/// </summary>
internal static partial class PythonDependencyManifestAnalyzer
{
    private const int MaximumManifestCount = 32;
    private const int MaximumManifestBytes = 256 * 1024;
    private const int MaximumManifestLines = 20_000;

    [GeneratedRegex(@"^\s*(?<name>[A-Za-z0-9][A-Za-z0-9._-]*)(?:\[[^\]]+\])?\s*(?<version>(?:(?:===|==|~=|!=|<=|>=|<|>)\s*[^;,\s]+(?:\s*,\s*(?:===|==|~=|!=|<=|>=|<|>)\s*[^;,\s]+)*))?(?:\s*;[^\r\n]*)?\s*(?:#.*)?$", RegexOptions.CultureInvariant)]
    private static partial Regex RequirementPattern();

    [GeneratedRegex(@"^\s*([A-Za-z0-9_-]+)\s*=\s*\[", RegexOptions.CultureInvariant)]
    private static partial Regex TomlArrayPattern();

    public static void Analyze(ProjectArchitectureContext context, ProjectModuleContext module)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(module);

        var moduleRoot = Path.GetFullPath(module.Path);
        foreach (var manifest in EnumerateManifests(context, module, moduleRoot))
        {
            if (!TryReadManifest(manifest, out var lines))
            {
                context.DiscoveryDiagnostics.Add(new AnalysisDiagnostic
                {
                    Code = "PythonDependencyManifestUnreadable",
                    Component = nameof(PythonDependencyManifestAnalyzer),
                    Source = "build-model",
                    Language = "Python",
                    Message = "A Python dependency manifest could not be read within the configured size and path limits.",
                    Target = manifest,
                    AffectsCoverage = true
                });
                continue;
            }

            if (Path.GetFileName(manifest).Equals("pyproject.toml", StringComparison.OrdinalIgnoreCase))
                AnalyzePyProject(context, module, manifest, lines);
            else
                AnalyzeRequirements(context, module, manifest, lines);
        }
    }

    private static IReadOnlyList<string> EnumerateManifests(ProjectArchitectureContext context, ProjectModuleContext module, string moduleRoot)
    {
        var candidates = new HashSet<string>(PathComparer);
        var manifestLimitExceeded = false;

        void AddCandidate(string candidate)
        {
            var fullPath = Path.GetFullPath(candidate);
            if (candidates.Contains(fullPath))
                return;

            if (candidates.Count >= MaximumManifestCount)
            {
                manifestLimitExceeded = true;
                return;
            }

            candidates.Add(fullPath);
        }

        var pyProject = Path.Combine(moduleRoot, "pyproject.toml");
        if (File.Exists(pyProject))
            AddCandidate(pyProject);

        try
        {
            foreach (var path in Directory.EnumerateFiles(moduleRoot, "requirements*.txt", SearchOption.TopDirectoryOnly))
            {
                AddCandidate(path);
                if (manifestLimitExceeded)
                    break;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            context.DiscoveryDiagnostics.Add(new AnalysisDiagnostic
            {
                Code = "PythonDependencyManifestEnumerationFailed",
                Component = nameof(PythonDependencyManifestAnalyzer),
                Source = "build-model",
                Language = "Python",
                Message = "Python dependency manifests could not be enumerated for this module.",
                Target = moduleRoot,
                ExceptionType = exception.GetType().FullName,
                AffectsCoverage = true
            });
        }

        foreach (var path in module.ProjectFiles.Append(module.ProjectFile ?? string.Empty))
        {
            if (manifestLimitExceeded)
                break;
            if (string.IsNullOrWhiteSpace(path))
                continue;
            var fullPath = Path.GetFullPath(path);
            if (IsWithin(fullPath, moduleRoot)
                && (Path.GetFileName(fullPath).Equals("pyproject.toml", StringComparison.OrdinalIgnoreCase)
                    || Path.GetFileName(fullPath).StartsWith("requirements", StringComparison.OrdinalIgnoreCase)
                    && Path.GetExtension(fullPath).Equals(".txt", StringComparison.OrdinalIgnoreCase))
                && File.Exists(fullPath))
            {
                AddCandidate(fullPath);
            }
        }

        if (manifestLimitExceeded)
        {
            context.DiscoveryDiagnostics.Add(new AnalysisDiagnostic
            {
                Code = "PythonDependencyManifestLimitExceeded",
                Component = nameof(PythonDependencyManifestAnalyzer),
                Source = "build-model",
                Language = "Python",
                Message = $"Python dependency manifest discovery exceeded the limit of {MaximumManifestCount} files. Remaining manifests were not inspected.",
                Target = moduleRoot,
                AffectsCoverage = true
            });
        }

        return candidates.OrderBy(path => path, PathComparer).ToArray();
    }

    private static bool TryReadManifest(string path, out string[] lines)
    {
        lines = [];
        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                return false;

            using var stream = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192,
                FileOptions.SequentialScan);
            if (stream.Length > MaximumManifestBytes)
                return false;

            using var buffer = new MemoryStream(
                (int)Math.Min(stream.Length, MaximumManifestBytes));
            var chunk = new byte[8192];
            while (true)
            {
                var read = stream.Read(chunk, 0, chunk.Length);
                if (read == 0)
                    break;
                if (buffer.Length + read > MaximumManifestBytes)
                    return false;
                buffer.Write(chunk, 0, read);
            }

            var content = new UTF8Encoding(false, true).GetString(buffer.ToArray());
            lines = content.Split('\n');
            return lines.Length <= MaximumManifestLines;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            return false;
        }
    }

    private static void AnalyzeRequirements(
        ProjectArchitectureContext context,
        ProjectModuleContext module,
        string manifest,
        IReadOnlyList<string> lines)
    {
        var testOnly = IsTestManifest(Path.GetFileNameWithoutExtension(manifest));
        foreach (var line in lines)
        {
            var value = line.Trim();
            if (value.Length == 0 || value.StartsWith('#') || value.StartsWith('-')
                || value.Contains("://", StringComparison.Ordinal))
                continue;

            var match = RequirementPattern().Match(value);
            if (!match.Success)
                continue;

            AddDependency(
                context,
                module,
                manifest,
                match.Groups["name"].Value,
                match.Groups["version"].Success ? match.Groups["version"].Value.Trim() : null,
                testOnly ? "Test" : "Production",
                testOnly,
                "requirements.txt");
        }
    }

    private static void AnalyzePyProject(
        ProjectArchitectureContext context,
        ProjectModuleContext module,
        string manifest,
        IReadOnlyList<string> lines)
    {
        var section = string.Empty;
        var pendingArray = false;
        var pendingTestOnly = false;
        var pendingScope = "Production";
        foreach (var line in lines)
        {
            var value = StripTomlComment(line).Trim();
            if (value.StartsWith('[') && value.EndsWith(']'))
            {
                section = value;
                pendingArray = false;
                continue;
            }

            if (pendingArray)
            {
                if (value.Contains(']'))
                    pendingArray = false;
                AddTomlRequirement(context, module, manifest, value, pendingScope, pendingTestOnly);
                continue;
            }

            var match = TomlArrayPattern().Match(value);
            if (!match.Success)
                continue;

            var key = match.Groups[1].Value;
            if (section.Equals("[project]", StringComparison.OrdinalIgnoreCase)
                && key.Equals("dependencies", StringComparison.OrdinalIgnoreCase))
            {
                pendingTestOnly = false;
                pendingScope = "Production";
            }
            else if (section.Equals("[project.optional-dependencies]", StringComparison.OrdinalIgnoreCase))
            {
                pendingTestOnly = IsTestManifest(key);
                pendingScope = pendingTestOnly ? "Test" : $"Optional:{key}";
            }
            else
            {
                continue;
            }

            var arrayStart = value.IndexOf('[');
            var arrayContent = value[(arrayStart + 1)..];
            pendingArray = !arrayContent.Contains(']');
            AddTomlRequirement(context, module, manifest, arrayContent, pendingScope, pendingTestOnly);
        }
    }

    private static string StripTomlComment(string line)
    {
        var quote = '\0';
        var escaped = false;
        for (var index = 0; index < line.Length; index++)
        {
            var character = line[index];
            if (quote == '"')
            {
                if (escaped)
                {
                    escaped = false;
                    continue;
                }

                if (character == '\\')
                {
                    escaped = true;
                    continue;
                }

                if (character == '"')
                    quote = '\0';
                continue;
            }

            if (quote == '\'')
            {
                if (character == '\'')
                    quote = '\0';
                continue;
            }

            if (character is '"' or '\'')
            {
                quote = character;
                continue;
            }

            if (character == '#')
                return line[..index];
        }

        return line;
    }

    private static void AddTomlRequirement(
        ProjectArchitectureContext context,
        ProjectModuleContext module,
        string manifest,
        string line,
        string scope,
        bool testOnly)
    {
        foreach (Match match in Regex.Matches(line, @"""([^""]*)""|'([^']*)'", RegexOptions.CultureInvariant))
        {
            var requirement = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
            var dependency = RequirementPattern().Match(requirement);
            if (!dependency.Success)
                continue;

            AddDependency(
                context,
                module,
                manifest,
                dependency.Groups["name"].Value,
                dependency.Groups["version"].Success ? dependency.Groups["version"].Value.Trim() : null,
                scope,
                testOnly,
                "pyproject.toml");
        }
    }

    private static void AddDependency(
        ProjectArchitectureContext context,
        ProjectModuleContext module,
        string manifest,
        string name,
        string? version,
        string scope,
        bool testOnly,
        string analyzerId)
    {
        var normalizedName = NormalizePackageName(name);
        var projectPath = Path.GetFullPath(module.Path);
        var key = string.Join("|", projectPath, normalizedName, version, scope, manifest, testOnly);
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();
        if (context.DependencyEvidence.Any(item => item.Id.Equals(id, StringComparison.Ordinal)))
            return;

        context.DependencyEvidence.Add(new ArchitectureDependencyEvidence
        {
            Id = id,
            Name = normalizedName,
            Ecosystem = "PyPI",
            Kind = DependencyEvidenceKind.Package,
            DeclaredVersion = version,
            Scope = scope,
            SourceProjectPath = projectPath,
            IsDirect = true,
            IsTestOnly = testOnly,
            ResolutionStatus = DependencyResolutionStatus.Declared,
            Provenance =
            [
                new SemanticEvidenceProvenance
                {
                    AnalyzerId = analyzerId,
                    Source = SemanticEvidenceSource.BuildModel,
                    FilePath = manifest,
                    Confidence = 1.0
                }
            ]
        });
    }

    private static string NormalizePackageName(string name) =>
        Regex.Replace(name, "[-_.]+", "-", RegexOptions.CultureInvariant).ToLowerInvariant();

    private static bool IsTestManifest(string name) =>
        name.Split(['-', '_', '.', ':'], StringSplitOptions.RemoveEmptyEntries)
            .Any(token =>
                token.Equals("test", StringComparison.OrdinalIgnoreCase)
                || token.Equals("tests", StringComparison.OrdinalIgnoreCase)
                || token.Equals("testing", StringComparison.OrdinalIgnoreCase)
                || token.Equals("dev", StringComparison.OrdinalIgnoreCase)
                || token.Equals("development", StringComparison.OrdinalIgnoreCase)
                || token.Equals("lint", StringComparison.OrdinalIgnoreCase)
                || token.Equals("linting", StringComparison.OrdinalIgnoreCase));

    private static bool IsWithin(string candidate, string parent)
    {
        var relative = Path.GetRelativePath(parent, candidate);
        return relative == "."
            || (!Path.IsPathRooted(relative)
                && relative != ".."
                && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !relative.StartsWith($"..{Path.AltDirectorySeparatorChar}", StringComparison.Ordinal));
    }

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
}
