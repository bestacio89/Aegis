
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using Aegis.Architecture.Diagnostics;
using Aegis.Architecture.Evaluators;
using Aegis.Architecture.Evaluators.Analysis;
using Aegis.Architecture.Evaluators.DesignPatterns.Abstractions;
using Aegis.Shared.Architecture.Models;
using Aegis.Shared.Architecture.Models.Policies;
using Aegis.Shared.Architecture.Models.Policies.Architecture;
using Aegis.Shared.Diagnostics;

using Franz.Common.DependencyInjection;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Aegis.Architecture.Evaluators.DesignPatterns;

/// <summary>
/// Collects heuristic structural evidence for the Factory pattern.
///
/// Metrics are scoped to individual factory candidates where possible.
/// These measurements do not establish semantic pattern compliance.
/// Rule interpretation belongs to the RuleEngine.
/// </summary>
public sealed class FactoryPatternEvaluator
    : BaseArchitectureEvaluator, IScopedDependency
{
    private readonly DesignPatternPolicy _policy;

    private static readonly string[] Extensions =
    [
        ".cs",
        ".java",
        ".ts",
        ".py"
    ];

    private static readonly Regex FactoryClassRegex = new(
        @"\bclass\s+(?<name>[A-Za-z_$][A-Za-z0-9_$]*Factory)\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex PythonFactoryClassRegex = new(
        @"^[ \t]*class[ \t]+(?<name>(?!I[A-Za-z_][A-Za-z0-9_]*Factory\b)[A-Za-z_][A-Za-z0-9_]*Factory)\b",
        RegexOptions.Compiled |
        RegexOptions.CultureInvariant |
        RegexOptions.Multiline);

    private static readonly Regex NewObjectRegex = new(
        @"\bnew\s+[A-Za-z_$][A-Za-z0-9_$.<>?,\[\]]*\s*\(",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex PythonConstructionRegex = new(
        @"\b[A-Z][A-Za-z0-9_]*\s*\(",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex ConcreteReturnRegex = new(
        @"\breturn\s+new\s+[A-Za-z_$][A-Za-z0-9_$.<>?,\[\]]*\s*\(",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex PythonReturnRegex = new(
        @"\breturn\s+[A-Z][A-Za-z0-9_]*\s*\(",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex InfrastructureTypeRegex = new(
        @"\b(?:HttpClient|FileStream|SqlConnection|DbContext|Repository)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase |
        RegexOptions.CultureInvariant);


    public FactoryPatternEvaluator(
        ILogger<FactoryPatternEvaluator> logger,
        IOptions<AegisArchitecturePolicy> options)
        : base(logger)
    {
        _policy = options.Value.Architecture.DesignPatterns
            ?? new DesignPatternPolicy();
    }

    public override string Name => "FactoryPatternEvaluator";

    public override string[] SupportedLanguages =>
    [
        "C#",
        "Java",
        "TypeScript",
        "Python"
    ];

    public override string[] SupportedFrameworks =>
    [
        "LanguageAgnostic"
    ];

    protected override async Task<IEnumerable<ArchitectureEvaluatorResult>>
        EvaluateCoreAsync(
            string projectPath,
            CancellationToken token)
    {
        var results = new List<ArchitectureEvaluatorResult>();

        if (Context is null)
            return results;

        if (!_policy.EnforceFactoryPattern)
        {
            AegisDiagnostics.Report(
                Name,
                DiagnosticLevel.Trace,
                "Factory pattern evaluation disabled.");

            return results;
        }

        var files = ResolveSourceFiles(projectPath, Extensions);
        var pathComparer = OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;
        var readableFiles = new Dictionary<string, SourceFile>(pathComparer);
        var unreadableFiles = 0;

        foreach (var file in files)
        {
            token.ThrowIfCancellationRequested();

            try
            {
                var source = await File.ReadAllTextAsync(file, token);
                var language = ResolveLanguage(file);
                readableFiles[file] = new SourceFile(
                    source,
                    SourceCodeMasker.Mask(source),
                    language,
                    ResolveProjectScopePath(file, projectPath));
            }
            catch (OperationCanceledException)
                when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (IOException exception)
            {
                unreadableFiles++;
                _logger.LogWarning(
                    exception,
                    "Unable to read {FilePath} during factory evaluation.",
                    file);
            }
            catch (UnauthorizedAccessException exception)
            {
                unreadableFiles++;
                _logger.LogWarning(
                    exception,
                    "Access denied to {FilePath} during factory evaluation.",
                    file);
            }
        }

        var resolverDocuments = readableFiles.ToDictionary(
            entry => entry.Key,
            entry => (
                entry.Value.Source,
                entry.Value.Sanitized,
                entry.Value.Language,
                ProjectPath: entry.Value.ProjectScopePath),
            pathComparer);
        var abstractionResolver = new ProjectFactoryAbstractionResolver(
            Context!,
            resolverDocuments,
            unreadableFiles == 0
                && readableFiles.Count == files.Count
                && !Context.DiscoveryDiagnostics.Any(diagnostic => diagnostic.AffectsCoverage),
            token);
        var candidateMetrics = new List<Dictionary<string, double>>();

        foreach (var entry in readableFiles)
        {
            token.ThrowIfCancellationRequested();

            var file = entry.Key;
            var sourceFile = entry.Value;
            var classRegex = sourceFile.Language == "Python"
                ? PythonFactoryClassRegex
                : FactoryClassRegex;

            foreach (Match match in classRegex.Matches(sourceFile.Sanitized))
            {
                token.ThrowIfCancellationRequested();

                var factoryName = match.Groups["name"].Value;

                if (!TryExtractClassBody(
                        sourceFile.Sanitized,
                        match,
                        sourceFile.Language,
                        out var classBody,
                        out var classBodyStart))
                {
                    _logger.LogDebug(
                        "Could not isolate class body for {ClassName} in {FilePath}.",
                        factoryName,
                        file);

                    continue;
                }

                var classHeader = sourceFile.Sanitized.Substring(
                    match.Index,
                    Math.Max(0, classBodyStart - match.Index));
                var expectedInterface = $"I{factoryName}";
                var hasImplementationRelationship = HasMatchingAbstraction(
                    expectedInterface,
                    classHeader,
                    sourceFile.Language);
                var abstractionResolution = abstractionResolver.Resolve(
                    sourceFile.ProjectScopePath,
                    expectedInterface,
                    sourceFile.Language,
                    hasImplementationRelationship,
                    token);

                var instantiationMatches = sourceFile.Language == "Python"
                    ? PythonConstructionRegex.Matches(classBody).Cast<Match>().ToArray()
                    : NewObjectRegex.Matches(classBody).Cast<Match>().ToArray();

                var concreteReturnMatches = sourceFile.Language == "Python"
                    ? PythonReturnRegex.Matches(classBody).Cast<Match>().ToArray()
                    : ConcreteReturnRegex.Matches(classBody).Cast<Match>().ToArray();

                var infrastructureMatches = InfrastructureTypeRegex
                    .Matches(classBody)
                    .Cast<Match>()
                    .ToArray();

                var instantiations = instantiationMatches.Length;
                var returnsConcrete = concreteReturnMatches.Length > 0;
                var infrastructureLeaks = infrastructureMatches.Length;

                var instantiationRatio =
                    instantiations /
                    (double)Math.Max(
                        1,
                        _policy.MaxFactoryInstantiations);

                var metrics = new Dictionary<string, double>
                {
                    ["InstantiationCount"] = instantiations,
                    ["InstantiationRatio"] = instantiationRatio,
                    ["InfrastructureLeakCount"] = infrastructureLeaks,
                    ["ReturnsConcrete"] = returnsConcrete ? 1 : 0
                };

                if (abstractionResolution.IsComplete)
                {
                    var hasInterface =
                        abstractionResolution.Status
                        == ProjectFactoryAbstractionResolver.ResolutionStatus.Resolved;
                    var compliance = ComputeCompliance(
                        hasInterface ? 1 : 0,
                        instantiationRatio,
                        infrastructureLeaks > 0 ? 1 : 0,
                        returnsConcrete ? 1 : 0);

                    metrics["AbstractionScore"] = hasInterface ? 1 : 0;
                    metrics["FactoryComplianceScore"] = compliance;
                }

                candidateMetrics.Add(metrics);

                results.Add(CreateResult(
                    projectPath,
                    file,
                    sourceFile,
                    factoryName,
                    expectedInterface,
                    match,
                    classBody,
                    classBodyStart,
                    abstractionResolution,
                    instantiationMatches,
                    concreteReturnMatches,
                    infrastructureMatches,
                    metrics));
            }
        }

        results.Add(CreateSummary(
            projectPath,
            files.Count,
            readableFiles.Count,
            unreadableFiles,
            candidateMetrics));

        AegisDiagnostics.Report(
            Name,
            DiagnosticLevel.Info,
            $"Factory evaluation completed: {candidateMetrics.Count} candidates, " +
            $"{readableFiles.Count}/{files.Count} readable files, " +
            $"{unreadableFiles} unreadable files.");

        return results;
    }

    private ArchitectureEvaluatorResult CreateResult(
        string projectPath,
        string file,
        SourceFile sourceFile,
        string factoryName,
        string expectedInterface,
        Match classMatch,
        string classBody,
        int classBodyStart,
        ProjectFactoryAbstractionResolver.Resolution abstractionResolution,
        IReadOnlyCollection<Match> instantiationMatches,
        IReadOnlyCollection<Match> concreteReturnMatches,
        IReadOnlyCollection<Match> infrastructureMatches,
        Dictionary<string, double> metrics)
    {
        var classLine = GetLineNumber(sourceFile.Sanitized, classMatch.Index);
        var classSnippet = GetSourceLine(sourceFile.Source, classLine);
        var framework = ResolveFrameworkForFile(file, projectPath, Context!);
        var result = base.CreateResult(file, "DesignPattern");

        result.Target = factoryName;
        result.Language = sourceFile.Language;
        result.Framework = framework;
        result.Layer = ResolveLayer(file);
        result.DetectionConfidence = Context?.Confidence ?? 0;
        result.Metrics = metrics;

        result.Metadata[FilePathMetadataKey] = file;
        result.Metadata[EvaluationScopeMetadataKey] = FileScope;
        result.Metadata["FactoryName"] = factoryName;
        result.Metadata["ExpectedInterface"] = expectedInterface;
        var hasInterface = abstractionResolution.Status
            == ProjectFactoryAbstractionResolver.ResolutionStatus.Resolved;
        result.Metadata["ExpectedInterfaceFound"] =
            hasInterface.ToString().ToLowerInvariant();
        result.Metadata["ExpectedInterfaceDeclarationStatus"] =
            abstractionResolution.Status switch
            {
                ProjectFactoryAbstractionResolver.ResolutionStatus.Resolved
                    or ProjectFactoryAbstractionResolver.ResolutionStatus.NoImplementationRelationship
                    or ProjectFactoryAbstractionResolver.ResolutionStatus.Ambiguous
                    or ProjectFactoryAbstractionResolver.ResolutionStatus.DeclaredInUnreachableProject
                    => "Found",
                ProjectFactoryAbstractionResolver.ResolutionStatus.NoDeclaration
                    => "NotFound",
                _ when abstractionResolution.Declaration is not null
                    => "Found",
                _ => "Unknown"
            };
        result.Metadata["AbstractionResolutionStatus"] =
            abstractionResolution.Status.ToString();
        result.Metadata["AbstractionResolutionReason"] = abstractionResolution.Reason;
        result.Metadata["AbstractionEvidenceComplete"] =
            abstractionResolution.IsComplete.ToString().ToLowerInvariant();
        result.Metadata["Language"] = sourceFile.Language;
        result.Metadata["Framework"] = framework ?? "Unknown";
        result.Metadata["ProjectPath"] = sourceFile.ProjectScopePath;
        result.Metadata["SemanticAnalysisPerformed"] = "false";
        result.Metadata["StructuralAnalysisHeuristic"] = "true";
        result.Metadata["AnalysisComplete"] =
            abstractionResolution.IsComplete.ToString().ToLowerInvariant();
        result.Metadata["AnalysisStatus"] = abstractionResolution.IsComplete
            ? "Completed"
            : "InsufficientEvidence";
        result.Metadata["FactoryScoreInterpretation"] =
            "Diagnostic heuristic only. Object construction and concrete return expressions are expected inside factory implementations and are not proof of a pattern violation.";

        var interfaceEvidenceText = abstractionResolution.Declaration is { } declaration
            ? $"Matching abstraction '{expectedInterface}' declared at " +
              $"{Path.GetRelativePath(sourceFile.ProjectScopePath, declaration.FilePath)}:{declaration.LineNumber} — {declaration.SourceLine}. " +
              $"Factory declaration: {Path.GetRelativePath(sourceFile.ProjectScopePath, file)}:{classLine} — {classSnippet}. " +
              abstractionResolution.Reason
            : $"{abstractionResolution.Reason} Factory declaration: " +
              $"{Path.GetRelativePath(sourceFile.ProjectScopePath, file)}:{classLine} — {classSnippet}.";

        if (metrics.ContainsKey("AbstractionScore"))
        {
            AddMetricEvidence(
                result,
                "AbstractionScore",
                interfaceEvidenceText,
                classLine,
                classSnippet);
        }
        else
        {
            result.Metadata["Evidence.AbstractionScore"] = interfaceEvidenceText;
            result.Metadata["EvidenceSummary.AbstractionScore"] = interfaceEvidenceText;
            result.Metadata["EvidenceScope.AbstractionScore"] = "InsufficientEvidence";
            result.Metadata["EvidenceLine.AbstractionScore"] =
                classLine.ToString(System.Globalization.CultureInfo.InvariantCulture);
            result.Metadata["CodeSnippet.AbstractionScore"] = classSnippet;
        }

        AddMatchEvidence(
            result,
            "InstantiationCount",
            instantiationMatches,
            sourceFile,
            classBodyStart,
            classLine,
            classSnippet,
            "No object construction calls were detected inside this factory.");
        AddMatchEvidence(
            result,
            "InstantiationRatio",
            instantiationMatches,
            sourceFile,
            classBodyStart,
            classLine,
            classSnippet,
            "No object construction calls were detected inside this factory.");
        AddMatchEvidence(
            result,
            "InfrastructureLeakCount",
            infrastructureMatches,
            sourceFile,
            classBodyStart,
            classLine,
            classSnippet,
            "No configured infrastructure type indicators were detected inside this factory.");
        AddMatchEvidence(
            result,
            "ReturnsConcrete",
            concreteReturnMatches,
            sourceFile,
            classBodyStart,
            classLine,
            classSnippet,
            "No concrete construction return expressions were detected inside this factory.");

        if (metrics.TryGetValue("FactoryComplianceScore", out var complianceScore))
        {
            var compositeEvidence =
                $"Factory '{factoryName}' diagnostic score {complianceScore:0.##}; " +
                $"abstraction resolved: {hasInterface}; instantiations: {instantiationMatches.Count}; " +
                $"infrastructure indicators: {infrastructureMatches.Count}; concrete return expressions: {concreteReturnMatches.Count}.";
            AddMetricEvidence(
                result,
                "FactoryComplianceScore",
                $"{compositeEvidence}{Environment.NewLine}{interfaceEvidenceText}",
                classLine,
                classSnippet);
        }

        var evidenceItems = new List<string>
        {
            interfaceEvidenceText
        };
        if (result.Metadata.TryGetValue("Evidence.FactoryComplianceScore", out var complianceEvidence))
            evidenceItems.Add(complianceEvidence);
        evidenceItems.Add(result.Metadata["Evidence.InstantiationCount"]);
        evidenceItems.Add(result.Metadata["Evidence.InfrastructureLeakCount"]);
        evidenceItems.Add(result.Metadata["Evidence.ReturnsConcrete"]);
        result.Evidence = string.Join(Environment.NewLine, evidenceItems);
        result.LineNumber = classLine;

        return result;
    }

    private static void AddMatchEvidence(
        ArchitectureEvaluatorResult result,
        string metricKey,
        IReadOnlyCollection<Match> matches,
        SourceFile sourceFile,
        int bodyStart,
        int classLine,
        string classSnippet,
        string emptyDescription)
    {
        var evidence = matches.Count == 0
            ? emptyDescription
            : string.Join(
                Environment.NewLine,
                matches.Take(50).Select(match =>
                {
                    var line = GetLineNumber(
                        sourceFile.Sanitized,
                        bodyStart + match.Index);
                    return $"Line {line}: {GetSourceLine(sourceFile.Source, line)}";
                }));

        var first = matches.FirstOrDefault();
        var lineNumber = first is null
            ? classLine
            : GetLineNumber(sourceFile.Sanitized, bodyStart + first.Index);
        var snippet = first is null
            ? classSnippet
            : GetSourceLine(sourceFile.Source, lineNumber);

        AddMetricEvidence(result, metricKey, evidence, lineNumber, snippet);
    }

    private static void AddMetricEvidence(
        ArchitectureEvaluatorResult result,
        string metricKey,
        string evidence,
        int lineNumber,
        string codeSnippet)
    {
        result.Metadata[$"Evidence.{metricKey}"] = evidence;
        result.Metadata[$"EvidenceSummary.{metricKey}"] = evidence;
        result.Metadata[$"EvidenceScope.{metricKey}"] = "FileMetrics";
        result.Metadata[$"EvidenceLine.{metricKey}"] =
            lineNumber.ToString(System.Globalization.CultureInfo.InvariantCulture);
        result.Metadata[$"CodeSnippet.{metricKey}"] = codeSnippet;
    }

    private string ResolveProjectScopePath(string file, string projectPath)
    {
        var normalizedFile = Path.GetFullPath(file);
        var owningModule = Context?.Modules
            .Where(module => !string.IsNullOrWhiteSpace(module.Path))
            .OrderByDescending(module => module.Path.Length)
            .FirstOrDefault(module =>
                IsSameOrDescendantPathForFactory(normalizedFile, module.Path));

        return owningModule?.Path ?? Path.GetFullPath(projectPath);
    }
    private static bool IsSameOrDescendantPathForFactory(
        string candidate,
        string parent)
    {
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        var normalizedCandidate = Path.GetFullPath(candidate)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var normalizedParent = Path.GetFullPath(parent)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        return string.Equals(normalizedCandidate, normalizedParent, comparison)
            || normalizedCandidate.StartsWith(
                normalizedParent + Path.DirectorySeparatorChar,
                comparison);
    }

    private static bool HasMatchingAbstraction(
        string expectedInterface,
        string classHeader,
        string language)
    {
        var openingBrace = classHeader.IndexOf('{');
        if (openingBrace >= 0)
            classHeader = classHeader[..openingBrace];

        if (language == "Python")
            return ContainsPythonBaseType(classHeader, expectedInterface);

        if (language == "C#")
        {
            var whereConstraint = Regex.Match(
                classHeader,
                @"\bwhere\b",
                RegexOptions.CultureInvariant);
            var whereIndex = whereConstraint.Success
                ? whereConstraint.Index
                : -1;
            var inheritanceSeparator = classHeader.IndexOf(':');

            if (inheritanceSeparator < 0
                || (whereIndex >= 0 && inheritanceSeparator > whereIndex))
            {
                return false;
            }

            var baseListEnd = whereIndex >= 0
                ? whereIndex
                : classHeader.Length;
            var baseList = classHeader[
                (inheritanceSeparator + 1)..baseListEnd];

            return ContainsTopLevelType(baseList, expectedInterface);
        }

        if (language is not ("Java" or "TypeScript"))
            return false;

        var implementsClause = Regex.Match(
            classHeader,
            @"\bimplements\b",
            RegexOptions.CultureInvariant);
        if (!implementsClause.Success)
            return false;

        var implementedTypes = classHeader[
            (implementsClause.Index + implementsClause.Length)..];
        return ContainsTopLevelType(implementedTypes, expectedInterface);
    }

    private static bool ContainsPythonBaseType(
        string classHeader,
        string expectedInterface)
    {
        var classDeclaration = Regex.Match(
            classHeader,
            @"\bclass\s+[A-Za-z_][A-Za-z0-9_]*",
            RegexOptions.CultureInvariant);
        if (!classDeclaration.Success)
            return false;

        var cursor = classDeclaration.Index + classDeclaration.Length;
        while (cursor < classHeader.Length
            && char.IsWhiteSpace(classHeader[cursor]))
        {
            cursor++;
        }

        if (cursor < classHeader.Length && classHeader[cursor] == '[')
        {
            var genericParameterEnd = FindMatchingDelimiter(
                classHeader,
                cursor,
                '[',
                ']');
            if (genericParameterEnd < 0)
                return false;

            cursor = genericParameterEnd + 1;
            while (cursor < classHeader.Length
                && char.IsWhiteSpace(classHeader[cursor]))
            {
                cursor++;
            }
        }

        if (cursor >= classHeader.Length || classHeader[cursor] != '(')
            return false;

        var baseListEnd = FindMatchingDelimiter(
            classHeader,
            cursor,
            '(',
            ')');
        if (baseListEnd < 0)
            return false;

        var baseList = classHeader[(cursor + 1)..baseListEnd];
        var roundDepth = 0;
        var squareDepth = 0;
        var curlyDepth = 0;
        var angleDepth = 0;
        var segmentStart = 0;

        for (var index = 0; index <= baseList.Length; index++)
        {
            if (index < baseList.Length)
            {
                switch (baseList[index])
                {
                    case '(':
                        roundDepth++;
                        break;
                    case ')':
                        roundDepth = Math.Max(0, roundDepth - 1);
                        break;
                    case '[':
                        squareDepth++;
                        break;
                    case ']':
                        squareDepth = Math.Max(0, squareDepth - 1);
                        break;
                    case '{':
                        curlyDepth++;
                        break;
                    case '}':
                        curlyDepth = Math.Max(0, curlyDepth - 1);
                        break;
                    case '<':
                        angleDepth++;
                        break;
                    case '>':
                        angleDepth = Math.Max(0, angleDepth - 1);
                        break;
                }
            }

            var atEnd = index == baseList.Length;
            var atTopLevelComma = !atEnd
                && baseList[index] == ','
                && roundDepth == 0
                && squareDepth == 0
                && curlyDepth == 0
                && angleDepth == 0;

            if (!atEnd && !atTopLevelComma)
                continue;

            var baseType = baseList[segmentStart..index].Trim();
            var genericArgumentStart = baseType.IndexOf('[');
            var outerType = genericArgumentStart >= 0
                ? baseType[..genericArgumentStart].Trim()
                : baseType;
            var lastQualifier = outerType.LastIndexOf('.');
            var simpleName = lastQualifier >= 0
                ? outerType[(lastQualifier + 1)..]
                : outerType;

            if (string.Equals(
                    simpleName,
                    expectedInterface,
                    StringComparison.Ordinal))
            {
                return true;
            }

            segmentStart = index + 1;
        }

        return false;
    }

    private static int FindMatchingDelimiter(
        string source,
        int openingIndex,
        char opening,
        char closing)
    {
        var depth = 0;

        for (var index = openingIndex; index < source.Length; index++)
        {
            if (source[index] == opening)
            {
                depth++;
            }
            else if (source[index] == closing)
            {
                depth--;
                if (depth == 0)
                    return index;
            }
        }

        return -1;
    }

    private static bool ContainsTopLevelType(
        string baseList,
        string expectedInterface)
    {
        var genericDepth = 0;
        var segmentStart = 0;

        for (var index = 0; index <= baseList.Length; index++)
        {
            if (index < baseList.Length)
            {
                if (baseList[index] == '<')
                    genericDepth++;
                else if (baseList[index] == '>')
                    genericDepth = Math.Max(0, genericDepth - 1);
            }

            if (index != baseList.Length
                && (baseList[index] != ',' || genericDepth != 0))
            {
                continue;
            }

            var baseType = baseList[segmentStart..index].Trim();
            var genericArgumentStart = baseType.IndexOf('<');
            var outerType = genericArgumentStart >= 0
                ? baseType[..genericArgumentStart].Trim()
                : baseType;
            if (Regex.IsMatch(
                    outerType,
                    $@"(?:^|[.:]){Regex.Escape(expectedInterface)}$",
                    RegexOptions.CultureInvariant))
            {
                return true;
            }

            segmentStart = index + 1;
        }

        return false;
    }

    private static int GetLineNumber(string content, int position)
    {
        var lineNumber = 1;
        for (var index = 0; index < position && index < content.Length; index++)
        {
            if (content[index] == '\n')
                lineNumber++;
        }

        return lineNumber;
    }

    private static string GetSourceLine(string content, int lineNumber)
    {
        var lines = content.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n');

        return lineNumber > 0 && lineNumber <= lines.Length
            ? lines[lineNumber - 1].Trim()
            : string.Empty;
    }

    private ArchitectureEvaluatorResult CreateSummary(
        string projectPath,
        int discoveredFiles,
        int analyzedFiles,
        int unreadableFiles,
        IReadOnlyCollection<Dictionary<string, double>> candidates)
    {
        var assessedCandidates = candidates
            .Where(candidate => candidate.ContainsKey("FactoryComplianceScore"))
            .ToArray();
        var averageCompliance = assessedCandidates.Length == 0
            ? 0
            : assessedCandidates.Average(candidate =>
                candidate["FactoryComplianceScore"]);

        var summary = new ArchitectureEvaluatorResult(
            Name,
            "FactoryPatternSummary")
        {
            ProjectName = Context?.ProjectName ?? string.Empty,
            Category = "DesignPatternSummary",
            Metrics =
            {
                ["DiscoveredFiles"] = discoveredFiles,
                ["AnalyzedFiles"] = analyzedFiles,
                ["UnreadableFiles"] = unreadableFiles,
                ["FactoryCount"] = candidates.Count,
                ["AverageComplianceScore"] = averageCompliance
            }
        };

        summary.Metadata[EvaluationScopeMetadataKey] = ProjectScope;
        summary.Metadata["Evaluator"] = Name;
        summary.Metadata["SemanticAnalysisPerformed"] = "false";
        summary.Metadata["StructuralAnalysisHeuristic"] = "true";
        var analysisComplete = unreadableFiles == 0
            && analyzedFiles == discoveredFiles
            && candidates.All(candidate =>
                candidate.ContainsKey("FactoryComplianceScore"));
        summary.Metadata["AnalysisComplete"] = analysisComplete.ToString().ToLowerInvariant();
        summary.Metadata["AnalysisStatus"] = analysisComplete
            ? "Completed"
            : "CompletedWithDiagnostics";

        return summary;
    }

    private string ResolveLayer(string file)
    {
        return Context?
            .Layers
            .FirstOrDefault(layer =>
                layer.Files.Contains(
                    file,
                    StringComparer.OrdinalIgnoreCase))
            ?.Name
            ?? "Unknown";
    }

    private static string ResolveLanguage(string file)
    {
        return Path.GetExtension(file).ToLowerInvariant() switch
        {
            ".cs" => "C#",
            ".java" => "Java",
            ".ts" => "TypeScript",
            ".py" => "Python",
            _ => "Unknown"
        };
    }

    private static bool TryExtractClassBody(
        string source,
        Match classMatch,
        string language,
        out string classBody,
        out int bodyStart)
    {
        classBody = string.Empty;
        bodyStart = 0;

        if (language == "Python")
        {
            var headerEnd = source.IndexOf('\n', classMatch.Index);
            if (headerEnd < 0)
                return false;

            bodyStart = headerEnd + 1;
            var classIndentation = CountIndentation(source, classMatch.Index);
            var cursor = bodyStart;

            while (cursor < source.Length)
            {
                var lineEnd = source.IndexOf('\n', cursor);
                if (lineEnd < 0)
                    lineEnd = source.Length;

                var firstNonWhitespace = cursor;
                while (firstNonWhitespace < lineEnd
                    && char.IsWhiteSpace(source[firstNonWhitespace]))
                {
                    firstNonWhitespace++;
                }

                if (firstNonWhitespace < lineEnd
                    && CountIndentation(source, firstNonWhitespace) <= classIndentation)
                {
                    break;
                }

                if (lineEnd == source.Length)
                {
                    cursor = lineEnd;
                    break;
                }

                cursor = lineEnd + 1;
            }

            classBody = source[bodyStart..Math.Min(cursor, source.Length)];
            return !string.IsNullOrWhiteSpace(classBody);
        }

        var openingBrace = source.IndexOf(
            '{',
            classMatch.Index + classMatch.Length);
        if (openingBrace < 0)
            return false;

        var closingBrace = FindMatchingBrace(source, openingBrace);
        if (closingBrace < 0)
            return false;

        bodyStart = openingBrace + 1;
        classBody = source.Substring(
            bodyStart,
            closingBrace - bodyStart);

        return true;
    }

    private static int FindMatchingBrace(string source, int openingBrace)
    {
        var depth = 0;
        for (var index = openingBrace; index < source.Length; index++)
        {
            if (source[index] == '{')
                depth++;
            else if (source[index] == '}' && --depth == 0)
                return index;

        }

        return -1;
    }

    private static int CountIndentation(
        string source,
        int position)
    {
        var lineStart = source.LastIndexOf('\\n', Math.Max(0, position - 1));

        lineStart = lineStart < 0 ? 0 : lineStart + 1;

        var indentation = 0;

        for (var index = lineStart; index < source.Length && index < position; index++)
        {
            if (source[index] == ' ')
            {
                indentation++;
            }
            else if (source[index] == '\\t')
            {
                indentation += 4;
            }
            else
            {
                break;
            }
        }

        return indentation;
    }

    private static double ComputeCompliance(
        double abstraction,
        double instantiationRatio,
        double leakRatio,
        double concretePenalty)
    {
        var score =
            abstraction * 0.4 +
            (1 - Math.Min(instantiationRatio, 1)) * 0.25 +
            (1 - leakRatio) * 0.15 +
            (1 - concretePenalty) * 0.2;

        return Math.Round(score * 100, 2);
    }

    private sealed record SourceFile(
        string Source,
        string Sanitized,
        string Language,
        string ProjectScopePath);
}
