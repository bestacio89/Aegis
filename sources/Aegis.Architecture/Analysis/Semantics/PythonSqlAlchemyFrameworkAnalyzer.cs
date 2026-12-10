using System.Security.Cryptography;
using System.Text;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Analysis.Semantics;

/// <summary>
/// Classifies SQLAlchemy from exact imported APIs correlated with complete,
/// unconditional calls or declarative base expressions. Import bindings are
/// followed only through their lexical scope and are invalidated by observed
/// rebinding in an applicable scope.
/// </summary>
internal static class PythonSqlAlchemyFrameworkAnalyzer
{
    private const string AnalyzerId = "python-sqlalchemy-framework-analyzer";
    private const string FrameworkName = "SQLAlchemy";

    private static readonly IReadOnlyDictionary<string, FrameworkEvidenceKind> ApiKinds =
        new Dictionary<string, FrameworkEvidenceKind>(StringComparer.Ordinal)
        {
            ["sqlalchemy.create_engine"] = FrameworkEvidenceKind.Persistence,
            ["sqlalchemy.select"] = FrameworkEvidenceKind.Persistence,
            ["sqlalchemy.text"] = FrameworkEvidenceKind.Persistence,
            ["sqlalchemy.Table"] = FrameworkEvidenceKind.Persistence,
            ["sqlalchemy.Column"] = FrameworkEvidenceKind.Persistence,
            ["sqlalchemy.ForeignKey"] = FrameworkEvidenceKind.Persistence,
            ["sqlalchemy.orm.declarative_base"] = FrameworkEvidenceKind.Persistence,
            ["sqlalchemy.orm.DeclarativeBase"] = FrameworkEvidenceKind.Persistence,
            ["sqlalchemy.orm.mapped_column"] = FrameworkEvidenceKind.Persistence,
            ["sqlalchemy.orm.relationship"] = FrameworkEvidenceKind.Persistence,
            ["sqlalchemy.orm.sessionmaker"] = FrameworkEvidenceKind.Persistence,
            ["sqlalchemy.orm.Session"] = FrameworkEvidenceKind.Persistence,
            ["sqlalchemy.orm.scoped_session"] = FrameworkEvidenceKind.Persistence,
            ["sqlalchemy.orm.registry"] = FrameworkEvidenceKind.Persistence,
            ["sqlalchemy.orm.column_property"] = FrameworkEvidenceKind.Persistence,
            ["sqlalchemy.orm.synonym"] = FrameworkEvidenceKind.Persistence,
            ["sqlalchemy.orm.selectinload"] = FrameworkEvidenceKind.Persistence,
            ["sqlalchemy.orm.joinedload"] = FrameworkEvidenceKind.Persistence,
            ["sqlalchemy.orm.subqueryload"] = FrameworkEvidenceKind.Persistence
        };

    public static void Analyze(
        ProjectArchitectureContext context,
        ProjectModuleContext module,
        PythonModuleScope scope,
        PythonWorkerAnalysisResult workerResult)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(workerResult);

        var productionFiles = scope.ProductionFiles.ToHashSet(PathComparer);
        var testFiles = scope.TestFiles.ToHashSet(PathComparer);
        var productionEvidenceFound = false;

        foreach (var file in workerResult.Files)
        {
            if (!string.Equals(file.Status, "parsed", StringComparison.Ordinal)
                || !file.FactsComplete)
            {
                continue;
            }

            var sourcePath = Path.GetFullPath(file.Path);
            var isProductionFile = productionFiles.Contains(sourcePath);
            var isTestFile = testFiles.Contains(sourcePath);
            if (!isProductionFile && !isTestFile)
                continue;

            foreach (var fact in file.SyntaxFacts)
            {
                if (fact.IsConditional || fact.Line is null)
                    continue;

                var expression = fact.Kind switch
                {
                    "call" => fact.Callee,
                    "classBase" => fact.Expression,
                    _ => null
                };
                if (string.IsNullOrWhiteSpace(expression))
                    continue;

                var canonicalApi = ResolveImportedApi(file, fact, expression);
                if (canonicalApi is null
                    || !ApiKinds.TryGetValue(canonicalApi, out var evidenceKind))
                {
                    continue;
                }

                var isTestOnly = isTestFile || module.IsTestProject || module.IsTestSupport;
                var evidence = CreateEvidence(
                    module,
                    sourcePath,
                    fact,
                    canonicalApi,
                    evidenceKind,
                    isTestOnly);

                if (module.FrameworkEvidence.All(existing =>
                        !existing.Id.Equals(evidence.Id, StringComparison.Ordinal)))
                {
                    module.FrameworkEvidence.Add(evidence);
                }

                if (context.FrameworkEvidence.All(existing =>
                        !existing.Id.Equals(evidence.Id, StringComparison.Ordinal)))
                {
                    context.FrameworkEvidence.Add(evidence);
                }

                if (!isTestOnly)
                    productionEvidenceFound = true;
            }
        }

        if (!productionEvidenceFound)
            return;

        module.Frameworks.RemoveAll(framework =>
            framework.Equals("Python Standard", StringComparison.OrdinalIgnoreCase));
        context.DetectedFrameworks.RemoveAll(framework =>
            framework.Equals("Python Standard", StringComparison.OrdinalIgnoreCase));
        AddDistinct(module.Frameworks, FrameworkName);
        AddDistinct(context.DetectedFrameworks, FrameworkName);

        var hasOtherModuleFramework = module.Frameworks.Any(IsOtherFramework)
            || (!string.IsNullOrWhiteSpace(module.Framework)
                && IsOtherFramework(module.Framework));
        module.Framework = hasOtherModuleFramework ? "Multi-Framework" : FrameworkName;

        if (context.Language.Equals("Python", StringComparison.OrdinalIgnoreCase))
        {
            var hasOtherProjectFramework = context.DetectedFrameworks.Any(IsOtherFramework)
                || context.ProductionModules
                    .SelectMany(candidate => candidate.Frameworks)
                    .Any(IsOtherFramework)
                || (!string.IsNullOrWhiteSpace(context.Framework)
                    && IsOtherFramework(context.Framework));
            context.Framework = hasOtherProjectFramework ? "Multi-Framework" : FrameworkName;
        }
    }

    private static string? ResolveImportedApi(
        PythonWorkerFileResult file,
        PythonWorkerSyntaxFact fact,
        string expression)
    {
        var applicableImports = file.Imports
            .Where(item => item.Level == 0
                && !item.IsConditional
                && item.Line is not null
                && item.Line.Value <= fact.Line!.Value
                && IsAncestorScope(item.Scope, fact.Scope))
            .Select(item => new
            {
                Import = item,
                LocalName = GetLocalName(item),
                CanonicalPrefix = GetCanonicalPrefix(item)
            })
            .Where(item => !string.IsNullOrWhiteSpace(item.LocalName)
                && !string.IsNullOrWhiteSpace(item.CanonicalPrefix))
            .ToArray();

        foreach (var binding in applicableImports)
        {
            if (applicableImports.Count(candidate =>
                    candidate.LocalName.Equals(binding.LocalName, StringComparison.Ordinal)) != 1)
            {
                continue;
            }

            var wasRebound = file.SyntaxFacts.Any(candidate =>
                candidate.Kind == "bindingMutation"
                && candidate.Name is not null
                && candidate.Name.Equals(binding.LocalName, StringComparison.Ordinal)
                && IsBetweenScopes(binding.Import.Scope, candidate.Scope, fact.Scope));
            if (wasRebound)
                continue;

            if (expression.Equals(binding.LocalName, StringComparison.Ordinal))
                return binding.CanonicalPrefix;

            var prefix = binding.LocalName + ".";
            if (expression.StartsWith(prefix, StringComparison.Ordinal))
                return binding.CanonicalPrefix + expression[binding.LocalName.Length..];
        }

        return null;
    }

    private static bool IsAncestorScope(string candidate, string target) =>
        candidate.Length == 0
        || target.Equals(candidate, StringComparison.Ordinal)
        || target.StartsWith(candidate + ".", StringComparison.Ordinal);

    private static bool IsBetweenScopes(string ancestor, string candidate, string descendant) =>
        IsAncestorScope(ancestor, candidate)
        && IsAncestorScope(candidate, descendant);

    private static string GetLocalName(PythonWorkerImport import)
    {
        if (import.Kind.Equals("import", StringComparison.Ordinal))
        {
            if (!string.IsNullOrWhiteSpace(import.Alias))
                return import.Alias;

            var separator = import.Module?.IndexOf('.') ?? -1;
            return separator < 0 ? import.Module ?? string.Empty : import.Module![..separator];
        }

        return import.Alias ?? import.Name ?? string.Empty;
    }

    private static string GetCanonicalPrefix(PythonWorkerImport import)
    {
        if (import.Kind.Equals("import", StringComparison.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(import.Module))
                return string.Empty;

            return import.Alias is null
                ? import.Module.Split('.')[0]
                : import.Module;
        }

        if (string.IsNullOrWhiteSpace(import.Module)
            || string.IsNullOrWhiteSpace(import.Name)
            || import.Name == "*")
        {
            return string.Empty;
        }

        return import.Module + "." + import.Name;
    }

    private static FrameworkEvidence CreateEvidence(
        ProjectModuleContext module,
        string sourcePath,
        PythonWorkerSyntaxFact fact,
        string canonicalApi,
        FrameworkEvidenceKind kind,
        bool isTestOnly)
    {
        var identity = string.Join(
            "|",
            Path.GetFullPath(module.Path),
            FrameworkName,
            canonicalApi,
            kind,
            fact.Kind,
            sourcePath,
            fact.Line,
            fact.Column,
            isTestOnly);
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))
            .ToLowerInvariant();

        return new FrameworkEvidence
        {
            Id = id,
            Name = FrameworkName,
            Kind = kind,
            ProjectPath = Path.GetFullPath(module.Path),
            IsTestOnly = isTestOnly,
            Provenance =
            [
                new SemanticEvidenceProvenance
                {
                    AnalyzerId = AnalyzerId,
                    Source = SemanticEvidenceSource.Parser,
                    FilePath = sourcePath,
                    StartLine = fact.Line,
                    StartColumn = fact.Column,
                    Confidence = 1.0
                }
            ]
        };
    }

    private static bool IsOtherFramework(string framework) =>
        !framework.Equals(FrameworkName, StringComparison.OrdinalIgnoreCase)
        && !framework.Equals("Python Standard", StringComparison.OrdinalIgnoreCase);

    private static void AddDistinct(ICollection<string> values, string value)
    {
        if (!values.Contains(value, StringComparer.OrdinalIgnoreCase))
            values.Add(value);
    }

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
}
