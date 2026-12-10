using Aegis.Architecture.Analysis.Detectors;

using System.Text.RegularExpressions;

using Aegis.Architecture.Evaluators;
using Aegis.Architecture.Evaluators.Naming.Analysis;
using Aegis.Architecture.Evaluators.Naming.Policies;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Aegis.Shared.Architecture.Models.Policies;
using Aegis.Shared.Architecture.Models.Policies.Naming;

using Franz.Common.DependencyInjection;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Aegis.Architecture.Evaluators.Naming;

/// <summary>
/// Evaluates repository source-file naming conventions and declaration-level
/// naming consistency.
///
/// Uses NamingConventionResolver as the authoritative source of naming rules.
/// Scores use a 0-100 scale.
///
/// This evaluator uses language-aware declaration heuristics, not compiler ASTs.
/// </summary>
public sealed class NamingEvaluator : BaseArchitectureEvaluator, IScopedDependency
{
    private readonly NamingPolicy _policy;
    private readonly NamingConventionResolver _resolver;
    private readonly CSharpNamingDeclarationAnalyzer _csharpAnalyzer;

    private static readonly HashSet<string> ExcludedDirectories =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ".git",
            ".vs",
            ".idea",
            ".vscode",
            "bin",
            "obj",
            "node_modules",
            "dist",
            "build",
            "coverage",
            "vendor",
            "packages",
            "__pycache__",
            ".venv",
            "venv",
            "TestResults",
            "PackageCache",
            "Logs",
            "Generated",
            "ThirdParty",
            "Third-Party"
        };

    // Interfaces are scored separately and must not also inflate the type score.
    private static readonly Regex TypeDeclarationRx = new(
        """
        \b
        (?:
            class
            | enum
            | record
            | struct
            | trait
        )
        \s+
        (?:
            [A-Za-z_][A-Za-z0-9_]*
            \s+
        )?
        (?<name>[A-Za-z_][A-Za-z0-9_]*)
        """,
        RegexOptions.Compiled |
        RegexOptions.IgnorePatternWhitespace,
        TimeSpan.FromMilliseconds(500));

    // Lexical masking prevents declarations in comments and literals from
    // becoming findings. This is a safeguard, not a substitute for AST parsing.
    private static readonly Regex NonCodeRx = new(
        """"
        (?s)
        (?<literal>
            """.*?"""
            | '''.*?'''
            | @?"(?:""|\\.|[^"\\])*"
            | '(?:\\.|[^'\\])*'
            | \x60(?:\\.|[^\x60\\])*\x60
        )
        |
        (?<comment>
            //[^\x0D\x0A]*
            | /\*.*?\*/
            | \#[^\x0D\x0A]*
        )
        """",
        RegexOptions.Compiled |
        RegexOptions.IgnorePatternWhitespace,
        TimeSpan.FromMilliseconds(750));

    private static readonly Regex PythonClassRx = new(
        @"(?m)^\s*class\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*(?:\(|:)",
        RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(250));

    private static readonly Regex PythonFunctionRx = new(
        @"(?m)^\s*(?:async\s+)?def\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*\(",
        RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(250));

    private static readonly Regex CStyleMethodRx = new(
        """
        (?mx)
        ^\s*
        (?:(?:public|private|protected|internal|static|virtual|override|
            abstract|async|extern|final|synchronized|native|default|
            export|declare|inline|constexpr|friend|explicit|operator|
            protected|readonly|unsafe|new)\s+)*
        (?:(?:[\w.<>,?\[\]&:*]+\s+)+)?
        (?<name>[A-Za-z_$][A-Za-z0-9_$]*)
        \s*
        \(
        """,
        RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(500));

    private static readonly Regex TypeScriptFunctionRx = new(
        """
        (?mx)
        ^\s*
        (?:(?:export|default|declare|async|abstract|static|public|private|
            protected|override|readonly|private|public)\s+)*
        (?:function\s*\*?\s+|(?<name>[A-Za-z_$][A-Za-z0-9_$]*)\s*)
        (?:
            function\s*\*?\s+(?<functionName>[A-Za-z_$][A-Za-z0-9_$]*)
            |
            \(
        )
        """,
        RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(500));

    private static readonly Regex PythonVariableRx = new(
        @"(?m)^\s*(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*(?::[^=\r\n]+)?=(?!=)",
        RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(250));

    private static readonly Regex CStyleVariableRx = new(
        """
        (?mx)
        \b
        (?:
            (?:const|let|var|final|static|readonly|volatile|register|auto)
            \s+
        )*
        (?:
            (?:int|long|short|byte|float|double|decimal|bool|boolean|
                char|string|String|var|Object|object|const|final)
            |
            [A-Z][A-Za-z0-9_<>,?.\[\]]*
        )
        \s+
        (?<name>[A-Za-z_$][A-Za-z0-9_$]*)
        \s*
        (?=[=;,:)\[])
        """,
        RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(500));

    private static readonly Regex JavaScriptVariableRx = new(
        @"\b(?:const|let|var)\s+(?<name>[A-Za-z_$][A-Za-z0-9_$]*)",
        RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(250));

    private static readonly Regex ConstantDeclarationRx = new(
        """
        (?mx)
        \b
        (?:
            const
            | final
            | readonly
        )
        \s+
        (?:(?:[\w.<>,?\[\]]+)\s+)?
        (?<name>[A-Z][A-Z0-9_]{2,})
        \s*(?:=|;|,)
        """,
        RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(500));

    private static readonly Regex PythonConstantDeclarationRx = new(
        @"(?m)^\s*(?<name>[A-Z][A-Z0-9_]{2,})\s*=",
        RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(250));

    private static readonly Regex InterfaceDeclarationRx = new(
        @"\binterface\s+(?<name>[A-Za-z_$][A-Za-z0-9_$]*)",
        RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(250));

    private static readonly Regex CommentOnlyLineRx = new(
        @"(?m)^\s*(?://|#|/\*|\*|\*/)",
        RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(250));

    public override string Name => "NamingEvaluator";

    public override string[] SupportedLanguages =>
    [
        "C#",
        "Java",
        "Python",
        "TypeScript",
        "JavaScript"
    ];

    public override string[] SupportedFrameworks =>
    [
        "LanguageAgnostic"
    ];

    public NamingEvaluator(
        ILogger<NamingEvaluator> logger,
        IOptions<AegisArchitecturePolicy> options,
        NamingConventionResolver resolver,
        CSharpNamingDeclarationAnalyzer csharpAnalyzer)
        : base(logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(csharpAnalyzer);

        _policy = options.Value.Naming ?? new NamingPolicy();
        _resolver = resolver;
        _csharpAnalyzer = csharpAnalyzer;
    }

    protected override async Task<IEnumerable<ArchitectureEvaluatorResult>>
        EvaluateCoreAsync(
            string projectPath,
            CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectPath);
        token.ThrowIfCancellationRequested();

        if (!_policy.Enabled)
        {
            _logger.LogInformation(
                "{Evaluator} disabled by policy.",
                Name);

            return [];
        }

        if (Context is null)
        {
            _logger.LogWarning(
                "{Evaluator} skipped because architecture context is missing.",
                Name);

            return [];
        }

        if (!Directory.Exists(projectPath))
        {
            _logger.LogWarning(
                "{Evaluator} skipped because project directory does not exist: {Path}",
                Name,
                projectPath);

            return [];
        }

        var files = EnumerateSourceFiles(projectPath, token)
            .OrderBy(file => file, StringComparer.OrdinalIgnoreCase)
            .ThenBy(file => file, StringComparer.Ordinal)
            .ToList();

        _logger.LogInformation(
            "Running {Evaluator} on {Count} source files for language {Language}.",
            Name,
            files.Count,
            Context.Language);

        var results = new List<ArchitectureEvaluatorResult>();
        var unreadableFiles = 0;

        foreach (var file in files)
        {
            token.ThrowIfCancellationRequested();

            string content;

            try
            {
                content = await File.ReadAllTextAsync(file, token);
            }
            catch (OperationCanceledException)
                when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (IOException exception)
            {
                unreadableFiles++;

                _logger.LogDebug(
                    exception,
                    "Unable to read source file {File}.",
                    file);

                continue;
            }
            catch (UnauthorizedAccessException exception)
            {
                unreadableFiles++;

                _logger.LogDebug(
                    exception,
                    "Access denied while reading source file {File}.",
                    file);

                continue;
            }

            var language = DetectLanguage(file);
            // Resolve framework from the file's own project and path. A mixed
            // repository may contain ASP.NET, Blazor and Unity C# simultaneously.
            var fileFramework = ResolveFrameworkForFile(file, projectPath, Context);
            var fileContext = new ProjectArchitectureContext(
                language,
                fileFramework,
                Context.Confidence);

            var convention = _resolver.Resolve(fileContext);

            if (_csharpAnalyzer.CanAnalyze(file, language))
            {
                var analysis = await _csharpAnalyzer.AnalyzeAsync(
                    file,
                    content,
                    fileContext.Framework,
                    token).ConfigureAwait(false);

                results.Add(EvaluateCSharpFile(
                        file,
                        analysis,
                        convention,
                        fileContext.Framework,
                        content,
                        IsTestProjectFile(file)));
            }
            else
            {
                results.Add(EvaluateFile(file, content, convention, fileContext.Framework));
            }
        }

        var analyzedFileCount = results.Count;

        var summary = CreateSummary(
            results,
            projectPath,
            files.Count,
            unreadableFiles);

        results.Add(summary);

        _logger.LogInformation(
            "{Evaluator} completed. Source files discovered: {Discovered}; analyzed: {Analyzed}; unreadable: {Unreadable}.",
            Name,
            files.Count,
            analyzedFileCount,
            unreadableFiles);

        return results;
    }

    /// <summary>
    /// Evaluates C# declarations discovered by Roslyn. Parser diagnostics are
    /// retained as coverage metadata and are never counted as naming violations.
    /// </summary>
    private ArchitectureEvaluatorResult EvaluateCSharpFile(
        string file,
        NamingAnalysisResult analysis,
        INamingConventionPolicy convention,
        string? framework,
        string source,
        bool isTestProject)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        ArgumentNullException.ThrowIfNull(convention);

        var result = CreateResult(
            file,
            nameof(ArchitectureRuleCategory.Naming));

        result.Metadata["FileName"] = Path.GetFileName(file);
        result.Metadata["Language"] = analysis.Language;
        result.Metadata["Framework"] = framework ?? "Unknown";
        result.Metadata["AnalysisMethod"] = analysis.AnalyzerId;
        result.Metadata["AnalyzerId"] = analysis.AnalyzerId;
        result.Metadata["SourceLineCount"] = analysis.SourceLineCount.ToString();
        result.Metadata["EvaluationStatus"] = analysis.Status.ToString();
        result.Metadata["AnalysisDiagnosticCount"] = analysis.Diagnostics.Count.ToString();

        if (analysis.Diagnostics.Count > 0)
        {
            result.Metadata["AnalysisDiagnostics"] = string.Join(
                Environment.NewLine,
                analysis.Diagnostics.Take(10).Select(diagnostic =>
                    $"{diagnostic.Code}({diagnostic.Line?.ToString() ?? "?"}," +
                    $"{diagnostic.Column?.ToString() ?? "?"}): {diagnostic.Message}"));
        }

        var declarations = analysis.Declarations;

        var typeNames = declarations
            .Where(declaration => declaration.Kind is
                NamingDeclarationKind.Type
                or NamingDeclarationKind.Struct
                or NamingDeclarationKind.Record
                or NamingDeclarationKind.Enum
                or NamingDeclarationKind.Delegate)
            .Select(declaration => declaration.Name)
            .ToList();

        var interfaceNames = declarations
            .Where(declaration => declaration.Kind == NamingDeclarationKind.Interface)
            .Select(declaration => declaration.Name)
            .ToArray();

        var methodDeclarations = declarations
            .Where(declaration => declaration.Kind == NamingDeclarationKind.Method)
            .ToArray();

        var methodNames = methodDeclarations
            .Select(declaration => declaration.Name)
            .ToList();

        var variableNames = declarations
            .Where(declaration => declaration.Kind is
                NamingDeclarationKind.LocalVariable
                or NamingDeclarationKind.Parameter)
            .Select(declaration => declaration.Name)
            .ToList();

        var fieldDeclarations = declarations
            .Where(declaration => declaration.Kind == NamingDeclarationKind.Field)
            .ToArray();

        var propertyNames = declarations
            .Where(declaration => declaration.Kind == NamingDeclarationKind.Property)
            .Select(declaration => declaration.Name)
            .ToArray();

        var constantNames = declarations
            .Where(declaration => declaration.Kind == NamingDeclarationKind.Constant)
            .Select(declaration => declaration.Name)
            .ToList();

        var typeDeclarations = declarations
            .Where(declaration => declaration.Kind is
                NamingDeclarationKind.Type
                or NamingDeclarationKind.Struct
                or NamingDeclarationKind.Record
                or NamingDeclarationKind.Enum
                or NamingDeclarationKind.Delegate)
            .ToArray();
        var invalidTypeDeclarations = typeDeclarations
            .Where(declaration => !convention.IsValidTypeName(declaration.Name))
            .ToArray();
        var typeViolations = invalidTypeDeclarations.Length;

        var interfaceDeclarations = declarations
            .Where(declaration => declaration.Kind == NamingDeclarationKind.Interface)
            .ToArray();
        var invalidInterfaceDeclarations = interfaceDeclarations
            .Where(declaration => !convention.IsValidInterfaceName(declaration.Name))
            .ToArray();
        var interfaceViolations = invalidInterfaceDeclarations.Length;
        var invalidMethodDeclarations = methodDeclarations
            .Where(declaration =>
                !convention.IsValidMethodName(declaration.Name)
                && !((declaration.IsTestMethod || isTestProject)
                    && IsValidDescriptiveTestMethodName(declaration.Name)))
            .ToArray();

        var methodViolations = invalidMethodDeclarations.Length;
        var variableDeclarations = declarations
            .Where(declaration => declaration.Kind is
                NamingDeclarationKind.LocalVariable
                or NamingDeclarationKind.Parameter)
            .ToArray();
        var invalidVariableDeclarations = variableDeclarations
            .Where(declaration => !convention.IsValidVariableName(declaration.Name))
            .ToArray();
        var variableViolations = invalidVariableDeclarations.Length;
        var invalidFieldDeclarations = fieldDeclarations
            .Where(declaration => !IsValidFieldName(declaration, convention))
            .ToArray();
        var fieldViolations = invalidFieldDeclarations.Length;

        var propertyDeclarations = declarations
            .Where(declaration => declaration.Kind == NamingDeclarationKind.Property)
            .ToArray();
        var invalidPropertyDeclarations = propertyDeclarations
            .Where(declaration => !convention.IsValidTypeName(declaration.Name))
            .ToArray();
        var propertyViolations = invalidPropertyDeclarations.Length;
        var constantDeclarations = declarations
            .Where(declaration => declaration.Kind == NamingDeclarationKind.Constant)
            .ToArray();
        var invalidConstantDeclarations = constantDeclarations
            .Where(declaration => !convention.IsValidConstantName(declaration.Name))
            .ToArray();
        var constantViolations = invalidConstantDeclarations.Length;

        var typeScore = ComputeScore(typeNames.Count, typeViolations);
        var interfaceScore = ComputeScore(interfaceNames.Length, interfaceViolations);
        var methodScore = ComputeScore(methodNames.Count, methodViolations);
        var variableScore = ComputeScore(variableNames.Count, variableViolations);
        var fieldScore = ComputeScore(fieldDeclarations.Length, fieldViolations);
        var propertyScore = ComputeScore(propertyNames.Length, propertyViolations);
        var constantScore = ComputeScore(constantNames.Count, constantViolations);

        var fileScore = convention.IsValidFileName(GetNamingFileStem(file))
            ? 100
            : 0;

        var declarationCount =
            typeNames.Count +
            interfaceNames.Length +
            methodNames.Count +
            variableNames.Count +
            fieldDeclarations.Length +
            propertyNames.Length +
            constantNames.Count;

        result.Metrics["FileNamingCompliance"] = fileScore;
        result.Metrics["DeclarationsAnalyzed"] = declarationCount;

        if (fileScore < 100)
        {
            var fileName = Path.GetFileName(file);
            var fileEvidence =
                $"File name '{fileName}' does not satisfy the active naming convention.";

            result.Evidence = string.IsNullOrWhiteSpace(result.Evidence)
                ? fileEvidence
                : $"{result.Evidence}{Environment.NewLine}{fileEvidence}";
            result.Metadata["Evidence.FileNamingCompliance"] = fileEvidence;
            result.Metadata["CodeSnippet.FileNamingCompliance"] = fileName;
            result.Metadata["EvidenceScope.FileNamingCompliance"] = "FileName";
        }

        // Partial syntax analysis can discover declarations while missing or
        // misclassifying others. Never convert incomplete evidence into a score
        // that can trigger a pass/fail rule.
        if (!analysis.IsComplete)
        {
            result.Metrics["NamingEvidenceAvailable"] = 0;
            result.Metadata["EvaluationStatus"] = analysis.Status.ToString();
            result.Metadata["TypesDiscovered"] = typeNames.Count.ToString();
            result.Metadata["InterfacesDiscovered"] = interfaceNames.Length.ToString();
            result.Metadata["MethodsDiscovered"] = methodNames.Count.ToString();
            result.Metadata["VariablesDiscovered"] = variableNames.Count.ToString();
            result.Metadata["ConstantsDiscovered"] = constantNames.Count.ToString();
            return result;
        }

        var weightedScore = 0d;
        var activeWeight = 0d;

        AddDimension(typeNames.Count, typeScore, 0.25, ref weightedScore, ref activeWeight);
        AddDimension(interfaceNames.Length, interfaceScore, 0.10, ref weightedScore, ref activeWeight);
        AddDimension(methodNames.Count, methodScore, 0.20, ref weightedScore, ref activeWeight);
        AddDimension(variableNames.Count, variableScore, 0.15, ref weightedScore, ref activeWeight);
        AddDimension(fieldDeclarations.Length, fieldScore, 0.10, ref weightedScore, ref activeWeight);
        AddDimension(propertyNames.Length, propertyScore, 0.10, ref weightedScore, ref activeWeight);
        AddDimension(constantNames.Count, constantScore, 0.05, ref weightedScore, ref activeWeight);

        weightedScore += fileScore * 0.05;
        activeWeight += 0.05;

        var compliance = declarationCount == 0
            ? 0
            : Math.Round(weightedScore / activeWeight, 2);

        // Emit declaration metrics only when that dimension has evidence.
        // Zero declarations is not a zero-compliance observation.
        if (typeNames.Count > 0)
            result.Metrics["TypeNamingCompliance"] = typeScore;

        if (interfaceNames.Length > 0)
            result.Metrics["InterfaceNamingCompliance"] = interfaceScore;

        if (methodNames.Count > 0)
            result.Metrics["MethodNamingCompliance"] = methodScore;

        if (variableNames.Count > 0)
            result.Metrics["VariableNamingCompliance"] = variableScore;

        if (fieldDeclarations.Length > 0)
            result.Metrics["FieldNamingCompliance"] = fieldScore;

        if (propertyNames.Length > 0)
            result.Metrics["PropertyNamingCompliance"] = propertyScore;

        if (constantNames.Count > 0)
            result.Metrics["ConstantNamingCompliance"] = constantScore;

        result.Metrics["NamingEvidenceAvailable"] = declarationCount > 0 ? 1 : 0;

        if (declarationCount > 0)
            result.Metrics["NamingComplianceScore"] = Math.Round(compliance, 2);

        result.Metadata["EvaluationStatus"] = declarationCount == 0
            ? "NoDeclarations"
            : analysis.Status.ToString();

        AddNamingEvidence(result, "TypeNamingCompliance", invalidTypeDeclarations, source);
        AddNamingEvidence(result, "InterfaceNamingCompliance", invalidInterfaceDeclarations, source);
        AddNamingEvidence(result, "MethodNamingCompliance", invalidMethodDeclarations, source);
        AddNamingEvidence(result, "VariableNamingCompliance", invalidVariableDeclarations, source);
        AddNamingEvidence(result, "FieldNamingCompliance", invalidFieldDeclarations, source);
        AddNamingEvidence(result, "PropertyNamingCompliance", invalidPropertyDeclarations, source);
        AddNamingEvidence(result, "ConstantNamingCompliance", invalidConstantDeclarations, source);

        var allNamingViolations = invalidTypeDeclarations
            .Concat(invalidInterfaceDeclarations)
            .Concat(invalidMethodDeclarations)
            .Concat(invalidVariableDeclarations)
            .Concat(invalidFieldDeclarations)
            .Concat(invalidPropertyDeclarations)
            .Concat(invalidConstantDeclarations)
            .ToArray();
        AddNamingEvidence(result, "NamingComplianceScore", allNamingViolations, source);

        if (allNamingViolations.Length > 0)
        {
            var firstViolation = allNamingViolations
                .OrderBy(declaration => declaration.StartLine)
                .First();
            result.LineNumber = firstViolation.StartLine;
            result.Evidence = GetSourceLine(source, firstViolation.StartLine);
        }

        result.Metadata["TypesAnalyzed"] = typeNames.Count.ToString();
        result.Metadata["InterfacesAnalyzed"] = interfaceNames.Length.ToString();
        result.Metadata["MethodsAnalyzed"] = methodNames.Count.ToString();
        result.Metadata["VariablesAnalyzed"] = variableNames.Count.ToString();
        result.Metadata["FieldsAnalyzed"] = fieldDeclarations.Length.ToString();
        result.Metadata["PropertiesAnalyzed"] = propertyNames.Length.ToString();
        result.Metadata["ConstantsAnalyzed"] = constantNames.Count.ToString();

        return result;
    }

    private static bool IsValidFieldName(
        NamingDeclaration declaration,
        INamingConventionPolicy convention)
    {
        if (convention is UnityNamingConventionPolicy)
        {
            return convention.IsValidVariableName(declaration.Name)
                || convention.IsValidTypeName(declaration.Name);
        }

        if (declaration.Accessibility.Equals(
                "public",
                StringComparison.OrdinalIgnoreCase))
            return convention.IsValidTypeName(declaration.Name);

        // Private, protected and internal C# fields commonly use _camelCase.
        // The convention applies to the identifier after that prefix.
        var candidate = declaration.Name.StartsWith('_')
            ? declaration.Name[1..]
            : declaration.Name;

        return convention.IsValidVariableName(candidate);
    }

    private static bool IsValidDescriptiveTestMethodName(string name) =>
        Regex.IsMatch(
            name,
            @"^[A-Za-z][A-Za-z0-9]*(?:_[A-Za-z0-9]+)+$",
            RegexOptions.CultureInvariant,
            TimeSpan.FromMilliseconds(100));

    private static void AddNamingEvidence(
        ArchitectureEvaluatorResult result,
        string metricKey,
        IEnumerable<NamingDeclaration> declarations,
        string source)
    {
        var evidence = declarations
            .OrderBy(declaration => declaration.StartLine)
            .ThenBy(declaration => declaration.StartColumn)
            .Select(declaration =>
            {
                var snippet = GetSourceLine(source, declaration.StartLine);
                return $"Line {declaration.StartLine}: {declaration.Kind} '{declaration.Name}' — {snippet}";
            })
            .ToArray();

        if (evidence.Length == 0)
            return;

        var first = declarations
            .OrderBy(declaration => declaration.StartLine)
            .ThenBy(declaration => declaration.StartColumn)
            .First();

        result.Metadata[$"Evidence.{metricKey}"] =
            string.Join(Environment.NewLine, evidence);
        result.Metadata[$"EvidenceLine.{metricKey}"] =
            first.StartLine.ToString();
        result.Metadata[$"CodeSnippet.{metricKey}"] =
            GetSourceLine(source, first.StartLine);
    }

    private static string GetSourceLine(string source, int lineNumber)
    {
        if (lineNumber <= 0)
            return string.Empty;

        var lines = source.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n');

        return lineNumber <= lines.Length
            ? lines[lineNumber - 1].Trim()
            : string.Empty;
    }

    private ArchitectureEvaluatorResult EvaluateFile(
        string file,
        string content,
        INamingConventionPolicy convention,
        string? framework)
    {
        var result = CreateResult(
            file,
            nameof(ArchitectureRuleCategory.Naming));

        var language = DetectLanguage(file);

        result.Metadata["FileName"] = Path.GetFileName(file);
        result.Metadata["Language"] = language;
        result.Metadata["Framework"] = framework ?? "Unknown";
        result.Metadata["AnalysisMethod"] = "LanguageAwareDeclarationHeuristics";

        var analysisContent = MaskNonCode(content);
        result.Metadata["AnalysisMethod"] = "LexicallyMaskedDeclarationHeuristics";

        var typeNames = ExtractTypeNames(analysisContent, language);

        var typeViolations = typeNames.Count(
            name => !convention.IsValidTypeName(name));

        var interfaceNames = InterfaceDeclarationRx
            .Matches(analysisContent)
            .Select(match => match.Groups["name"].Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var interfaceViolations = interfaceNames.Count(
            name => !convention.IsValidInterfaceName(name));

        var methodNames = ExtractMethodNames(analysisContent, language);

        var methodViolations = methodNames.Count(
            name => !convention.IsValidMethodName(name));

        var variableNames = ExtractVariableNames(analysisContent, language);

        var variableViolations = variableNames.Count(
            name => !convention.IsValidVariableName(name));

        var constantNames = ExtractConstantNames(analysisContent, language);

        var constantViolations = constantNames.Count(
            name => !convention.IsValidConstantName(name));

        var typeScore = ComputeScore(typeNames.Count, typeViolations);
        var interfaceScore = ComputeScore(
            interfaceNames.Length,
            interfaceViolations);
        var methodScore = ComputeScore(methodNames.Count, methodViolations);
        var variableScore = ComputeScore(
            variableNames.Count,
            variableViolations);
        var constantScore = ComputeScore(
            constantNames.Count,
            constantViolations);

        var fileScore = convention.IsValidFileName(
            GetNamingFileStem(file))
            ? 100
            : 0;

        var declarationCount =
            typeNames.Count +
            interfaceNames.Length +
            methodNames.Count +
            variableNames.Count +
            constantNames.Count;

        // Only dimensions with observed declarations contribute to the score.
        // An empty file has no declaration-compliance score; file-name compliance
        // remains independently visible as its own metric.
        var weightedScore = 0d;
        var activeWeight = 0d;

        AddDimension(typeNames.Count, typeScore, 0.25, ref weightedScore, ref activeWeight);
        AddDimension(interfaceNames.Length, interfaceScore, 0.10, ref weightedScore, ref activeWeight);
        AddDimension(methodNames.Count, methodScore, 0.20, ref weightedScore, ref activeWeight);
        AddDimension(variableNames.Count, variableScore, 0.15, ref weightedScore, ref activeWeight);
        AddDimension(constantNames.Count, constantScore, 0.05, ref weightedScore, ref activeWeight);

        // Field/property dimensions are emitted by the declaration-aware C#
        // analyzer only; all languages share the same dimension weights.
        weightedScore += fileScore * 0.05;
        activeWeight += 0.05;

        var compliance = declarationCount == 0
            ? 0
            : Math.Round(weightedScore / activeWeight, 2);

        if (typeNames.Count > 0)
            result.Metrics["TypeNamingCompliance"] = typeScore;

        if (interfaceNames.Length > 0)
            result.Metrics["InterfaceNamingCompliance"] = interfaceScore;

        if (methodNames.Count > 0)
            result.Metrics["MethodNamingCompliance"] = methodScore;

        if (variableNames.Count > 0)
            result.Metrics["VariableNamingCompliance"] = variableScore;

        if (constantNames.Count > 0)
            result.Metrics["ConstantNamingCompliance"] = constantScore;

        result.Metrics["FileNamingCompliance"] = fileScore;
        result.Metrics["DeclarationsAnalyzed"] = declarationCount;
        result.Metrics["NamingEvidenceAvailable"] = declarationCount > 0 ? 1 : 0;

        result.Metadata["EvaluationStatus"] = declarationCount == 0
            ? "NoDeclarations"
            : "Evaluated";

        if (declarationCount > 0)
            result.Metrics["NamingComplianceScore"] = Math.Round(compliance, 2);

        result.Metadata["TypesAnalyzed"] = typeNames.Count.ToString();
        result.Metadata["InterfacesAnalyzed"] = interfaceNames.Length.ToString();
        result.Metadata["MethodsAnalyzed"] = methodNames.Count.ToString();
        result.Metadata["VariablesAnalyzed"] = variableNames.Count.ToString();
        result.Metadata["ConstantsAnalyzed"] = constantNames.Count.ToString();

        return result;
    }

    private ArchitectureEvaluatorResult CreateSummary(
        IReadOnlyCollection<ArchitectureEvaluatorResult> fileResults,
        string projectPath,
        int discoveredFileCount,
        int unreadableFileCount)
    {
        var totalDeclarations = fileResults.Sum(result =>
            result.Metrics.GetValueOrDefault("DeclarationsAnalyzed", 0));

        var averageScore = totalDeclarations == 0
            ? 0
            : fileResults
                .Where(result => result.Metrics.GetValueOrDefault("DeclarationsAnalyzed", 0) > 0)
                .Average(result => result.Metrics.GetValueOrDefault("NamingComplianceScore", 0));

        var totalViolations = fileResults.Sum(result =>
            result.Metrics
                .Where(metric =>
                    metric.Key.EndsWith(
                        "ViolationCount",
                        StringComparison.Ordinal))
                .Sum(metric => metric.Value));

        return new ArchitectureEvaluatorResult(Name, projectPath)
        {
            Category = "NamingSummary",

            Metrics =
            {
                ["AnalyzedFiles"] = fileResults.Count,
                ["DiscoveredFiles"] = discoveredFileCount,
                ["UnreadableFiles"] = unreadableFileCount,
                ["AverageNamingComplianceScore"] = Math.Round(averageScore, 2),
                ["TotalNamingViolations"] = totalViolations,
                ["DeclarationsAnalyzed"] = totalDeclarations,
                ["NamingHealthIndex"] = Math.Round(averageScore, 2)
            },

            Metadata =
            {
                [EvaluationScopeMetadataKey] = ProjectScope,
                ["Evaluator"] = Name,
                ["ProjectPath"] = projectPath,
                ["EvaluationStatus"] = discoveredFileCount == 0
                    ? "NoApplicableFiles"
                    : fileResults.Count == 0
                        ? "AnalysisFailed"
                        : unreadableFileCount > 0
                            ? "PartiallyEvaluated"
                            : totalDeclarations == 0
                                ? "NoDeclarations"
                                : "Evaluated"
            }
        };
    }

    private static string MaskNonCode(string content)
    {
        ArgumentNullException.ThrowIfNull(content);

        return NonCodeRx.Replace(content, match =>
            string.Create(
                match.Length,
                match.Value,
                static (span, value) =>
                {
                    for (var index = 0; index < value.Length; index++)
                    {
                        span[index] = value[index] is '\r' or '\n'
                            ? value[index]
                            : ' ';
                    }
                }));
    }

    private static List<string> ExtractTypeNames(
        string content,
        string language)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);

        foreach (Match match in TypeDeclarationRx.Matches(content))
        {
            var name = match.Groups["name"].Value;

            if (name.Length > 0)
            {
                names.Add(name);
            }
        }

        if (language == "Python")
        {
            foreach (Match match in PythonClassRx.Matches(content))
            {
                names.Add(match.Groups["name"].Value);
            }
        }

        return names.ToList();
    }

    private static List<string> ExtractMethodNames(
        string content,
        string language)
    {
        var names = new List<string>();

        if (language == "Python")
        {
            names.AddRange(
                PythonFunctionRx.Matches(content)
                    .Select(match => match.Groups["name"].Value));

            return names;
        }

        foreach (Match match in CStyleMethodRx.Matches(content))
        {
            var name = match.Groups["name"].Value;

            if (IsMethodCandidate(name))
            {
                names.Add(name);
            }
        }

        if (language is "TypeScript" or "JavaScript")
        {
            foreach (Match match in TypeScriptFunctionRx.Matches(content))
            {
                var name = match.Groups["functionName"].Success
                    ? match.Groups["functionName"].Value
                    : match.Groups["name"].Value;

                if (!string.IsNullOrWhiteSpace(name) &&
                    IsMethodCandidate(name))
                {
                    names.Add(name);
                }
            }
        }

        return names;
    }

    private static List<string> ExtractVariableNames(
        string content,
        string language)
    {
        var names = new List<string>();

        if (language is "JavaScript" or "TypeScript")
        {
            names.AddRange(
                JavaScriptVariableRx.Matches(content)
                    .Select(match => match.Groups["name"].Value));

            return names;
        }

        if (language == "Python")
        {
            names.AddRange(
                PythonVariableRx.Matches(content)
                    .Select(match => match.Groups["name"].Value));

            return names;
        }

        names.AddRange(
            CStyleVariableRx.Matches(content)
                .Select(match => match.Groups["name"].Value));

        return names;
    }

    private static List<string> ExtractConstantNames(
        string content,
        string language)
    {
        var regex = language == "Python"
            ? PythonConstantDeclarationRx
            : ConstantDeclarationRx;

        return regex.Matches(content)
            .Select(match => match.Groups["name"].Value)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    private static void AddDimension(
        int count,
        double score,
        double weight,
        ref double weightedScore,
        ref double activeWeight)
    {
        if (count <= 0)
        {
            return;
        }

        weightedScore += score * weight;
        activeWeight += weight;
    }

    private static double ComputeScore(int total, int violations)
    {
        if (total == 0)
        {
            return 0;
        }

        return Math.Round(
            Math.Max(0, 100 - violations * 100.0 / total),
            2);
    }

    private static List<string> EnumerateSourceFiles(
        string projectPath,
        CancellationToken token)
    {
        var files = new List<string>();
        var pendingDirectories = new Stack<string>();

        pendingDirectories.Push(Path.GetFullPath(projectPath));

        while (pendingDirectories.Count > 0)
        {
            token.ThrowIfCancellationRequested();

            var current = pendingDirectories.Pop();

            IEnumerable<string> directories;

            try
            {
                directories = Directory.EnumerateDirectories(current).ToArray();
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var directory in directories)
            {
                token.ThrowIfCancellationRequested();

                var name = Path.GetFileName(
                    Path.TrimEndingDirectorySeparator(directory));

                if (ExcludedDirectories.Contains(name)
                    || FileExclusions.IsExcluded(directory)
                    || IsTextMeshProExamplePath(directory)
                    || (name.Equals("Temp", StringComparison.OrdinalIgnoreCase)
                        && IsUnityTempDirectory(directory))
                    || (name.Equals("Library", StringComparison.OrdinalIgnoreCase)
                        && IsUnityLibraryDirectory(directory)))
                {
                    continue;
                }

                try
                {
                    if ((File.GetAttributes(directory) &
                         FileAttributes.ReparsePoint) != 0)
                    {
                        continue;
                    }
                }
                catch (IOException)
                {
                    continue;
                }
                catch (UnauthorizedAccessException)
                {
                    continue;
                }

                pendingDirectories.Push(directory);
            }

            try
            {
                files.AddRange(
                    Directory.EnumerateFiles(current, "*")
                        .Where(IsSupportedFile)
                        .Where(ShouldAnalyzeSourceFile));
            }
            catch (IOException)
            {
                // Preserve results from readable directories.
            }
            catch (UnauthorizedAccessException)
            {
                // Preserve results from readable directories.
            }
        }

        return files;
    }

    private static bool IsTextMeshProExamplePath(string path)
    {
        var segments = path.Replace(
                Path.AltDirectorySeparatorChar,
                Path.DirectorySeparatorChar)
            .Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);

        var hasTextMeshProDirectory = segments.Any(segment =>
            segment.Equals("TextMesh Pro", StringComparison.OrdinalIgnoreCase)
            || segment.Equals("TextMeshPro", StringComparison.OrdinalIgnoreCase));
        var hasExamplesDirectory = segments.Any(segment =>
            segment.Equals("Examples & Extras", StringComparison.OrdinalIgnoreCase));

        return hasTextMeshProDirectory && hasExamplesDirectory;
    }

    private static bool IsUnityLibraryDirectory(string directory)
    {
        var root = Directory.GetParent(directory)?.FullName;
        return root is not null
            && Directory.Exists(Path.Combine(root, "Assets"))
            && (Directory.Exists(Path.Combine(root, "ProjectSettings"))
                || Directory.Exists(Path.Combine(root, "Packages")));
    }

    private static bool IsUnityTempDirectory(string directory)
    {
        var root = Directory.GetParent(directory)?.FullName;
        return root is not null
            && Directory.Exists(Path.Combine(root, "Assets"))
            && (Directory.Exists(Path.Combine(root, "ProjectSettings"))
                || Directory.Exists(Path.Combine(root, "Packages")));
    }

    private static string GetNamingFileStem(string file)
    {
        var fileName = Path.GetFileName(file);

        // Blazor component code-behind and JavaScript isolation files follow
        // the component's name, not the artificial compound identifier
        // "Component.razor".
        if (fileName.EndsWith(".razor.cs", StringComparison.OrdinalIgnoreCase)
            || fileName.EndsWith(".razor.js", StringComparison.OrdinalIgnoreCase))
        {
            return fileName[..fileName.LastIndexOf(".razor", StringComparison.OrdinalIgnoreCase)];
        }

        return Path.GetFileNameWithoutExtension(fileName);
    }

    private static bool ShouldAnalyzeSourceFile(string file)
    {
        if (FileExclusions.IsExcluded(file))
            return false;

        var normalized = file.Replace(
            Path.AltDirectorySeparatorChar,
            Path.DirectorySeparatorChar);

        var segments = normalized.Split(
            Path.DirectorySeparatorChar,
            StringSplitOptions.RemoveEmptyEntries);

        // Generated artifacts and conventional third-party folders are not
        // first-party naming-policy subjects by default. TextMesh Pro examples
        // are excluded only when both path segments identify the vendored sample.
        if (segments.Any(segment =>
                segment.Equals("Generated", StringComparison.OrdinalIgnoreCase)
                || segment.Equals("ThirdParty", StringComparison.OrdinalIgnoreCase)
                || segment.Equals("Third-Party", StringComparison.OrdinalIgnoreCase))
            || IsTextMeshProExamplePath(file))
            return false;

        var name = Path.GetFileName(file);
        return !name.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase)
            && !name.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
            && !name.EndsWith(".generated.cs", StringComparison.OrdinalIgnoreCase)
            && !name.EndsWith(".AssemblyInfo.cs", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSupportedFile(string file)
    {
        return Path.GetExtension(file).ToLowerInvariant() switch
        {
            ".cs" => true,
            ".java" => true,
            ".py" => true,
            ".ts" => true,
            ".tsx" => true,
            ".js" => true,
            ".jsx" => true,
            _ => false
        };
    }

    private static string DetectLanguage(string file)
    {
        return Path.GetExtension(file).ToLowerInvariant() switch
        {
            ".cs" => "C#",
            ".java" => "Java",
            ".py" => "Python",
            ".ts" or ".tsx" => "TypeScript",
            ".js" or ".jsx" => "JavaScript",
            _ => "Unknown"
        };
    }

    private static bool IsMethodCandidate(string name)
    {
        return name is not (
            "if" or "for" or "foreach" or "while" or "switch" or
            "catch" or "return" or "throw" or "new" or "using" or
            "lock" or "sizeof" or "typeof" or "nameof" or "await" or
            "yield" or "super" or "this" or "base" or "function" or
            "def" or "class" or "interface" or "enum" or "record" or
            "struct" or "do" or "try" or "finally" or "else" or
            "elif" or "except" or "with" or "assert" or "del" or
            "pass" or "lambda" or "async" or "from" or "import");
    }
}
