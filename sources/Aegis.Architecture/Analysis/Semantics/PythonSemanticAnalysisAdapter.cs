using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Analysis.Semantics;

/// <summary>
/// Converts isolated CPython syntax facts into Aegis semantic evidence. All
/// Python protocol, AST and module-resolution details remain inside this adapter.
/// </summary>
internal sealed class PythonSemanticAnalysisAdapter : ISemanticAnalysisExecutionAdapter
{
    private const string ScopeOption = "python.moduleScopes";
    private const string DependencyOption = "python.dependencyEvidence";
    private const string SyntaxEvidenceArtifactPrefix = "python.syntax-facts|";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly IReadOnlyCollection<string> Capabilities =
        Array.AsReadOnly(new[] { "symbols", "relationships", "declarations", "imports", "syntax-facts", "constructor-parameter-annotations" });

    private readonly IPythonWorkerClient _workerClient;
    private readonly PythonImportResolver _importResolver = new();

    public PythonSemanticAnalysisAdapter(IPythonWorkerClient workerClient)
    {
        ArgumentNullException.ThrowIfNull(workerClient);
        _workerClient = workerClient;
    }

    public string AdapterId => "cpython-ast-symtable-tokenize";

    public string Language => "Python";

    public IReadOnlyCollection<string> SupportedCapabilities => Capabilities;

    public bool CanAnalyze(SemanticAnalysisRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Language.Equals(Language, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(request.ProjectPath)
            && request.SourceFiles.Count > 0
            && request.ProviderOptions.ContainsKey(ScopeOption);
    }

    public ValueTask<SemanticAnalysisRun> AnalyzeAsync(
        SemanticAnalysisRequest request,
        CancellationToken cancellationToken = default) =>
        AnalyzeCoreAsync(request, null, cancellationToken);

    public ValueTask<SemanticAnalysisRun> AnalyzeAsync(
        SemanticAnalysisRequest request,
        SemanticAnalysisExecutionContext executionContext,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(executionContext);
        return AnalyzeCoreAsync(request, executionContext, cancellationToken);
    }

    internal static string GetSyntaxEvidenceArtifactKey(string projectPath) =>
        SyntaxEvidenceArtifactPrefix + Path.GetFullPath(projectPath);

    private async ValueTask<SemanticAnalysisRun> AnalyzeCoreAsync(
        SemanticAnalysisRequest request,
        SemanticAnalysisExecutionContext? executionContext,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!CanAnalyze(request))
            throw new ArgumentException("The request does not describe an analyzable Python module.", nameof(request));

        if (!_workerClient.IsConfigured)
            return CreateUnavailableRun(request, SemanticAnalysisStatus.Unsupported,
                "PythonWorkerNotConfigured",
                "CPython is not configured. Set PythonWorkerOptions.InterpreterPath to a trusted absolute interpreter path and deploy the worker script.");

        var startedAt = DateTimeOffset.UtcNow;
        try
        {
            var scopes = JsonSerializer.Deserialize<PythonModuleScope[]>(
                request.ProviderOptions[ScopeOption], JsonOptions);
            if (scopes is null || scopes.Length == 0)
                throw new InvalidOperationException("The Python request contains no valid module ownership metadata.");

            var workerResult = await _workerClient.AnalyzeAsync(
                request.SourceFiles, request.ProjectPath, cancellationToken).ConfigureAwait(false);

            var run = MapResult(request, scopes, workerResult, startedAt);
            executionContext?.RegisterArtifact(
                GetSyntaxEvidenceArtifactKey(request.ProjectPath),
                workerResult);

            return run;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return CreateUnavailableRun(
                request,
                SemanticAnalysisStatus.Failed,
                "PythonSemanticAnalysisFailed",
                "The isolated CPython analysis failed. No semantic facts were inferred from the failed worker request.",
                exception.GetType().Name);
        }
    }

    private SemanticAnalysisRun MapResult(
        SemanticAnalysisRequest request,
        IReadOnlyList<PythonModuleScope> scopes,
        PythonWorkerAnalysisResult worker,
        DateTimeOffset startedAt)
    {
        var diagnostics = new List<AnalysisDiagnostic>();
        var dependencies = request.ProviderOptions.TryGetValue(DependencyOption, out var dependencyJson)
            ? JsonSerializer.Deserialize<ArchitectureDependencyEvidence[]>(dependencyJson, JsonOptions) ?? []
            : [];
        var ownershipByPath = new Dictionary<string, bool>(PathComparer);
        foreach (var scope in scopes)
        {
            foreach (var path in scope.ProductionFiles)
            {
                var fullPath = Path.GetFullPath(path);
                ownershipByPath[fullPath] = false;
            }
            foreach (var path in scope.TestFiles)
            {
                var fullPath = Path.GetFullPath(path);
                ownershipByPath[fullPath] = true;
            }
        }

        var parsedFiles = worker.Files.Where(file => file.Status == "parsed").ToArray();
        var declarations = parsedFiles.SelectMany(file => file.Declarations.Select(declaration =>
            new PythonDeclarationFact
            {
                SourceFilePath = Path.GetFullPath(file.Path),
                Name = declaration.Name,
                Kind = declaration.Kind,
                Scope = declaration.Scope,
                IsModuleLevel = declaration.ModuleLevel,
                Line = declaration.Line,
                Column = declaration.Column
            })).ToArray();
        var imports = parsedFiles.SelectMany(file => file.Imports.Select(import =>
            new PythonImportFact
            {
                SourceFilePath = Path.GetFullPath(file.Path),
                Kind = import.Kind == "import" ? PythonImportKind.Import : PythonImportKind.From,
                Module = import.Module,
                Name = import.Name,
                Alias = import.Alias,
                RelativeLevel = import.Level,
                Scope = import.Scope,
                IsModuleLevel = import.ModuleLevel,
                IsConditional = import.IsConditional,
                Line = import.Line,
                Column = import.Column
            })).ToArray();
        var exports = parsedFiles.Select(file => new PythonModuleExportFact
        {
            SourceFilePath = Path.GetFullPath(file.Path),
            Names = file.Exports,
            IsComplete = file.ExportsComplete
        }).ToArray();

        foreach (var file in worker.Files.Where(file => file.Status != "parsed"))
        {
            diagnostics.Add(new AnalysisDiagnostic
            {
                Code = "PythonSyntaxError",
                Component = nameof(PythonSemanticAnalysisAdapter),
                Source = "parser",
                Language = Language,
                Message = file.SyntaxErrorMessage ?? "CPython could not parse this source file.",
                Target = file.Path,
                Line = file.SyntaxErrorLine,
                Column = file.SyntaxErrorColumn,
                AffectsCoverage = true
            });
        }

        if (worker.FactLimitExceeded || worker.Files.Any(file => !file.FactsComplete))
        {
            diagnostics.Add(new AnalysisDiagnostic
            {
                Code = "PythonSemanticFactLimitExceeded",
                Component = nameof(PythonSemanticAnalysisAdapter),
                Source = "semantic-analysis",
                Language = Language,
                Message = "The CPython worker omitted one or more syntax facts because a configured fact budget was reached. Results are partial.",
                Target = request.ProjectPath,
                AffectsCoverage = true
            });
        }

        var productionScopes = scopes.Where(scope => scope.ProductionFiles.Count > 0).ToArray();
        var allScopes = scopes.Where(scope => scope.ProductionFiles.Count + scope.TestFiles.Count > 0).ToArray();
        var productionIndex = PythonModuleIndex.Create(productionScopes);
        var combinedIndex = PythonModuleIndex.Create(allScopes, includeTestCode: true);
        diagnostics.AddRange(productionIndex.Diagnostics);
        diagnostics.AddRange(combinedIndex.Diagnostics);

        var productionImports = imports.Where(import => ownershipByPath.TryGetValue(import.SourceFilePath, out var isTest) && !isTest).ToArray();
        var testImports = imports.Where(import => ownershipByPath.TryGetValue(import.SourceFilePath, out var isTest) && isTest).ToArray();
        var productionDeclarations = declarations.Where(declaration =>
            ownershipByPath.TryGetValue(declaration.SourceFilePath, out var isTest) && !isTest).ToArray();
        var testDeclarations = declarations.Where(declaration =>
            ownershipByPath.TryGetValue(declaration.SourceFilePath, out var isTest) && isTest).ToArray();
        var productionExports = exports.Where(export =>
            ownershipByPath.TryGetValue(export.SourceFilePath, out var isTest) && !isTest).ToArray();
        var testExports = exports.Where(export =>
            ownershipByPath.TryGetValue(export.SourceFilePath, out var isTest) && isTest).ToArray();

        var productionResolutions = _importResolver.Resolve(
            productionIndex, productionImports, productionDeclarations, productionExports,
            factsComplete: worker.IncompleteFileCount == 0 && !worker.FactLimitExceeded);
        var testResolutions = _importResolver.Resolve(
            combinedIndex, testImports, productionDeclarations.Concat(testDeclarations),
            productionExports.Concat(testExports), factsComplete: worker.IncompleteFileCount == 0 && !worker.FactLimitExceeded);

        var symbols = new List<SemanticSymbol>();
        var moduleSymbolIds = new Dictionary<(string Module, string Identity), string>();
        var moduleSymbolByFile = new Dictionary<string, string>(PathComparer);
        var declarationSymbolIds = new Dictionary<PythonDeclarationFact, string>();

        AddModuleSymbols(productionIndex, request.ProjectPath, symbols, moduleSymbolIds, moduleSymbolByFile);
        AddModuleSymbols(combinedIndex, request.ProjectPath, symbols, moduleSymbolIds, moduleSymbolByFile);
        AddDeclarationSymbols(declarations, worker.Files, request.ProjectPath, ownershipByPath, moduleSymbolByFile, symbols, declarationSymbolIds, diagnostics);

        var relationships = new List<SemanticRelationship>();
        AddImportRelationships(productionResolutions, false, moduleSymbolByFile, moduleSymbolIds,
            declarationSymbolIds, worker.Files, relationships, diagnostics);
        AddImportRelationships(testResolutions, true, moduleSymbolByFile, moduleSymbolIds,
            declarationSymbolIds, worker.Files, relationships, diagnostics);
        PythonInheritanceResolver.AddRelationships(
            worker.Files,
            declarations,
            imports,
            productionResolutions.Concat(testResolutions).ToArray(),
            ownershipByPath,
            moduleSymbolByFile,
            moduleSymbolIds,
            declarationSymbolIds,
            dependencies,
            symbols,
            relationships,
            diagnostics);

        PythonInheritanceResolver.AddConstructorParameterRelationships(
            worker.Files,
            declarations,
            imports,
            productionResolutions.Concat(testResolutions).ToArray(),
            ownershipByPath,
            moduleSymbolByFile,
            moduleSymbolIds,
            declarationSymbolIds,
            dependencies,
            symbols,
            relationships,
            diagnostics);

        var incompleteScopes = scopes.Any(scope => !scope.IsComplete);
        var incompleteWorkerFiles = worker.IncompleteFileCount > 0;
        var incomplete = incompleteScopes || incompleteWorkerFiles || worker.FactLimitExceeded
            || diagnostics.Any(diagnostic => diagnostic.AffectsCoverage);
        return new SemanticAnalysisRun
        {
            RunId = Guid.NewGuid().ToString("N"),
            Language = Language,
            EngineId = AdapterId,
            EngineVersion = worker.EngineVersion,
            ProjectPath = request.ProjectPath,
            TargetName = request.TargetName,
            SourceSetNames = request.SourceSetNames.ToList(),
            Status = incomplete ? SemanticAnalysisStatus.PartiallyCompleted : SemanticAnalysisStatus.Completed,
            StartedAtUtc = startedAt,
            CompletedAtUtc = DateTimeOffset.UtcNow,
            AnalyzedFileCount = worker.AnalyzedFileCount,
            SkippedFileCount = worker.IncompleteFileCount,
            Capabilities = Capabilities.ToList(),
            Symbols = symbols
                .DistinctBy(symbol => symbol.Id, StringComparer.Ordinal)
                .OrderBy(symbol => symbol.Id, StringComparer.Ordinal)
                .ToList(),
            Relationships = relationships
                .DistinctBy(relationship => relationship.Id, StringComparer.Ordinal)
                .OrderBy(relationship => relationship.Id, StringComparer.Ordinal)
                .ToList(),
            Diagnostics = diagnostics
        };
    }

    private static void AddModuleSymbols(
        PythonModuleIndex index,
        string projectPath,
        ICollection<SemanticSymbol> symbols,
        IDictionary<(string Module, string Identity), string> moduleSymbolIds,
        IDictionary<string, string> moduleSymbolByFile)
    {
        foreach (var moduleName in index.ModuleNames)
        {
            foreach (var candidate in index.FindCandidates(moduleName))
            {
                var identity = string.Join("|", candidate.Locations
                    .Select(location => Path.GetFullPath(location.Path))
                    .OrderBy(path => path, PathComparer));
                var symbolId = StableId("module", moduleName, candidate.Kind.ToString(), identity);
                var firstLocation = candidate.Locations
                    .OrderBy(location => location.Path, PathComparer)
                    .FirstOrDefault();
                var isPackage = candidate.Kind != PythonModuleCandidate.CandidateKind.Module;
                var parent = moduleName.Contains('.')
                    ? moduleName[..moduleName.LastIndexOf('.')]
                    : null;
                symbols.Add(new SemanticSymbol
                {
                    Id = symbolId,
                    Kind = isPackage ? SemanticSymbolKind.Package : SemanticSymbolKind.Module,
                    Name = moduleName.Split('.').Last(),
                    QualifiedName = moduleName,
                    ContainerName = parent,
                    ContainerKind = isPackage ? "Package" : "Module",
                    Language = "Python",
                    ProjectPath = projectPath,
                    OwningProjectPath = projectPath,
                    FilePath = firstLocation?.SourceFilePath ?? firstLocation?.Path,
                    Origin = SemanticSymbolOrigin.Source,
                    IsTestCode = candidate.Locations.All(location => location.Ownership == "Test"),
                    IsPublic = !moduleName.Split('.').Last().StartsWith('_'),
                    DeclarationKind = candidate.Kind.ToString(),
                    DeclarationRole = isPackage ? SemanticDeclarationRole.Package : SemanticDeclarationRole.Module,
                    EvidenceResolutionStatus = SemanticEvidenceResolutionStatus.Declared,
                    Provenance = firstLocation?.SourceFilePath is null ? [] :
                    [
                        new SemanticEvidenceProvenance
                        {
                            AnalyzerId = "cpython-ast-symtable-tokenize",
                            Source = SemanticEvidenceSource.Parser,
                            FilePath = firstLocation.SourceFilePath,
                            Confidence = 1.0
                        }
                    ]
                });
                moduleSymbolIds[(moduleName, identity)] = symbolId;
                foreach (var location in candidate.Locations.Where(location => location.SourceFilePath is not null))
                    moduleSymbolByFile.TryAdd(Path.GetFullPath(location.SourceFilePath!), symbolId);
            }
        }
    }

    private static void AddDeclarationSymbols(
        IReadOnlyList<PythonDeclarationFact> declarations,
        IReadOnlyList<PythonWorkerFileResult> workerFiles,
        string projectPath,
        IReadOnlyDictionary<string, bool> ownershipByPath,
        IReadOnlyDictionary<string, string> moduleSymbolByFile,
        ICollection<SemanticSymbol> symbols,
        IDictionary<PythonDeclarationFact, string> declarationSymbolIds,
        ICollection<AnalysisDiagnostic> diagnostics)
    {
        var sourceByPath = workerFiles.ToDictionary(file => Path.GetFullPath(file.Path), PathComparer);
        var duplicateGroups = declarations.GroupBy(declaration =>
            (declaration.SourceFilePath, QualifiedIdentity(declaration)), new DeclarationIdentityComparer())
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToHashSet(new DeclarationIdentityComparer());

        foreach (var declaration in declarations)
        {
            var identity = (declaration.SourceFilePath, QualifiedIdentity(declaration));
            if (duplicateGroups.Contains(identity))
            {
                diagnostics.Add(new AnalysisDiagnostic
                {
                    Code = "PythonDuplicateDeclarationIdentity",
                    Component = nameof(PythonSemanticAnalysisAdapter),
                    Source = "semantic-analysis",
                    Language = "Python",
                    Message = "Multiple declarations share the same source identity. No declaration identity was selected.",
                    Target = declaration.SourceFilePath,
                    Line = declaration.Line,
                    AffectsCoverage = true
                });
                continue;
            }

            var kind = declaration.Kind == "class" ? SemanticSymbolKind.Class : SemanticSymbolKind.Method;
            var role = declaration.Kind == "class" ? SemanticDeclarationRole.Class : SemanticDeclarationRole.Function;
            var source = sourceByPath[declaration.SourceFilePath];
            var moduleName = moduleSymbolByFile.TryGetValue(declaration.SourceFilePath, out var parentId)
                ? symbols.FirstOrDefault(symbol => symbol.Id == parentId)?.QualifiedName
                : null;
            var qualifiedName = string.IsNullOrEmpty(declaration.Scope)
                ? declaration.Name
                : $"{declaration.Scope}.{declaration.Name}";
            var id = StableId("declaration", declaration.SourceFilePath, qualifiedName, declaration.Kind);
            var isTest = ownershipByPath.TryGetValue(declaration.SourceFilePath, out var testOwnership)
                && testOwnership;
            var containingSymbolId = string.IsNullOrEmpty(declaration.Scope)
                ? parentId
                : declarationSymbolIds.FirstOrDefault(pair =>
                    PathComparer.Equals(pair.Key.SourceFilePath, declaration.SourceFilePath)
                    && QualifiedIdentity(pair.Key) == declaration.Scope).Value ?? parentId;
            var column = ToOneBasedColumn(source.SourceText, declaration.Line, declaration.Column);
            symbols.Add(new SemanticSymbol
            {
                Id = id,
                Kind = kind,
                Name = declaration.Name,
                QualifiedName = qualifiedName,
                ContainerName = moduleName,
                ContainerKind = "Module",
                Language = "Python",
                ProjectPath = projectPath,
                OwningProjectPath = projectPath,
                FilePath = source.Path,
                StartLine = declaration.Line,
                StartColumn = column,
                ContainingSymbolId = containingSymbolId,
                Origin = SemanticSymbolOrigin.Source,
                IsTestCode = isTest,
                IsPublic = !declaration.Name.StartsWith('_'),
                DeclarationKind = declaration.Kind,
                DeclarationRole = role,
                EvidenceResolutionStatus = SemanticEvidenceResolutionStatus.Declared,
                Provenance =
                [
                    new SemanticEvidenceProvenance
                    {
                        AnalyzerId = "cpython-ast-symtable-tokenize",
                        Source = SemanticEvidenceSource.Parser,
                        FilePath = source.Path,
                        StartLine = declaration.Line,
                        StartColumn = column,
                        Confidence = 1.0
                    }
                ]
            });
            declarationSymbolIds[declaration] = id;
        }
    }

    private static void AddImportRelationships(
        IReadOnlyList<PythonImportResolution> resolutions,
        bool isTest,
        IReadOnlyDictionary<string, string> moduleSymbolByFile,
        IReadOnlyDictionary<(string Module, string Identity), string> moduleSymbolIds,
        IReadOnlyDictionary<PythonDeclarationFact, string> declarationSymbolIds,
        IReadOnlyList<PythonWorkerFileResult> workerFiles,
        ICollection<SemanticRelationship> relationships,
        ICollection<AnalysisDiagnostic> diagnostics)
    {
        var sourceByPath = workerFiles.ToDictionary(file => Path.GetFullPath(file.Path), PathComparer);
        var occurrenceCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var resolution in resolutions)
        {
            var import = resolution.Import;
            if (!moduleSymbolByFile.TryGetValue(import.SourceFilePath, out var moduleSourceId))
            {
                diagnostics.Add(new AnalysisDiagnostic
                {
                    Code = "PythonImportSourceIdentityUnavailable",
                    Component = nameof(PythonSemanticAnalysisAdapter),
                    Source = "semantic-analysis",
                    Language = "Python",
                    Message = "The importing source file did not map to exactly one module identity.",
                    Target = import.SourceFilePath,
                    Line = import.Line,
                    AffectsCoverage = true
                });
                continue;
            }

            var sourceId = moduleSourceId;
            if (!string.IsNullOrEmpty(import.Scope))
            {
                var scoped = symbolsForScope(declarationSymbolIds, import.SourceFilePath, import.Scope);
                if (scoped is not null)
                    sourceId = scoped;
            }

            var occurrenceKey = StableId(
                "import-occurrence", sourceId, import.SourceFilePath, import.Kind.ToString(),
                import.Module ?? string.Empty, import.Name ?? string.Empty, import.Alias ?? string.Empty,
                import.RelativeLevel.ToString(CultureInfo.InvariantCulture), import.Scope);
            var occurrenceIndex = occurrenceCounts.TryGetValue(occurrenceKey, out var currentOccurrence)
                ? currentOccurrence
                : 0;
            occurrenceCounts[occurrenceKey] = occurrenceIndex + 1;
            var occurrence = occurrenceIndex.ToString(CultureInfo.InvariantCulture);

            var targets = new List<string>();
            foreach (var targetModule in resolution.TargetModules)
            {
                var identity = string.Join("|", targetModule.Locations
                    .Select(location => Path.GetFullPath(location.Path))
                    .OrderBy(path => path, PathComparer));
                if (moduleSymbolIds.TryGetValue((targetModule.ModuleName, identity), out var targetId))
                    targets.Add(targetId);
            }
            foreach (var declaration in resolution.TargetDeclarations)
            {
                if (declarationSymbolIds.TryGetValue(declaration, out var targetId))
                    targets.Add(targetId);
            }

            var uniqueTargets = targets.Distinct(StringComparer.Ordinal).ToArray();
            if (resolution.Status == SemanticResolutionStatus.Resolved && uniqueTargets.Length == 0)
            {
                diagnostics.Add(new AnalysisDiagnostic
                {
                    Code = "PythonResolvedTargetIdentityUnavailable",
                    Component = nameof(PythonSemanticAnalysisAdapter),
                    Source = "semantic-analysis",
                    Language = "Python",
                    Message = "The resolver reported a unique target but the adapter could not map it to a semantic symbol identity.",
                    Target = import.SourceFilePath,
                    Line = import.Line,
                    AffectsCoverage = true
                });
            }

            var source = sourceByPath[import.SourceFilePath];
            var column = ToOneBasedColumn(source.SourceText, import.Line, import.Column);
            var provenance = new SemanticEvidenceProvenance
            {
                AnalyzerId = "cpython-ast-symtable-tokenize",
                Source = SemanticEvidenceSource.Parser,
                FilePath = import.SourceFilePath,
                StartLine = import.Line,
                StartColumn = column,
                Confidence = 1.0
            };

            if (resolution.Status == SemanticResolutionStatus.Resolved && uniqueTargets.Length > 0)
            {
                foreach (var targetId in uniqueTargets)
                {
                    relationships.Add(new SemanticRelationship
                    {
                        Id = StableId("import", occurrenceKey, occurrence, targetId),
                        SourceSymbolId = sourceId,
                        TargetSymbolId = targetId,
                        Kind = SemanticRelationshipKind.Imports,
                        ResolutionStatus = SemanticResolutionStatus.Resolved,
                        IsTestCode = isTest,
                        Provenance = [provenance]
                    });
                }
            }
            else
            {
                relationships.Add(new SemanticRelationship
                {
                    Id = StableId("import", occurrenceKey, occurrence,
                        resolution.UnresolvedTarget ?? resolution.TargetModuleName ?? "unknown"),
                    SourceSymbolId = sourceId,
                    UnresolvedTarget = resolution.UnresolvedTarget ?? resolution.TargetModuleName,
                    Kind = SemanticRelationshipKind.Imports,
                    ResolutionStatus = resolution.Status,
                    IsTestCode = isTest,
                    Provenance = [provenance]
                });
            }
        }

        static string? symbolsForScope(
            IReadOnlyDictionary<PythonDeclarationFact, string> ids,
            string file,
            string scope) =>
            ids.FirstOrDefault(pair =>
                PathComparer.Equals(pair.Key.SourceFilePath, file)
                && QualifiedIdentity(pair.Key) == scope).Value;
    }

    private static string QualifiedIdentity(PythonDeclarationFact declaration) =>
        string.IsNullOrEmpty(declaration.Scope)
            ? declaration.Name
            : $"{declaration.Scope}.{declaration.Name}";

    private static int? ToOneBasedColumn(string source, int? line, int? utf8ByteColumn)
    {
        if (line is null || utf8ByteColumn is null || line <= 0 || utf8ByteColumn < 0)
            return null;
        var lines = source.Split('\n');
        if (line > lines.Length)
            return null;
        var text = lines[line.Value - 1].TrimEnd('\r');
        var bytes = Encoding.UTF8.GetBytes(text);
        if (utf8ByteColumn > bytes.Length)
            return null;
        return Encoding.UTF8.GetCharCount(bytes, 0, utf8ByteColumn.Value) + 1;
    }

    private static string StableId(params string[] parts)
    {
        var bytes = Encoding.UTF8.GetBytes(string.Join("\u001f", parts));
        return $"python:{Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()}";
    }

    private static SemanticAnalysisRun CreateUnavailableRun(
        SemanticAnalysisRequest request,
        SemanticAnalysisStatus status,
        string code,
        string message,
        string? exceptionType = null)
    {
        var now = DateTimeOffset.UtcNow;
        return new SemanticAnalysisRun
        {
            RunId = Guid.NewGuid().ToString("N"),
            Language = "Python",
            EngineId = "cpython-ast-symtable-tokenize",
            ProjectPath = request.ProjectPath,
            TargetName = request.TargetName,
            SourceSetNames = request.SourceSetNames.ToList(),
            Status = status,
            StartedAtUtc = now,
            CompletedAtUtc = now,
            Diagnostics =
            [
                new AnalysisDiagnostic
                {
                    Code = code,
                    Component = nameof(PythonSemanticAnalysisAdapter),
                    Source = "semantic-analysis",
                    Language = "Python",
                    Message = message,
                    Target = request.ProjectPath,
                    ExceptionType = exceptionType,
                    AffectsCoverage = true
                }
            ]
        };
    }

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private sealed class DeclarationIdentityComparer :
        IEqualityComparer<(string SourceFilePath, string Identity)>
    {
        public bool Equals(
            (string SourceFilePath, string Identity) x,
            (string SourceFilePath, string Identity) y) =>
            PathComparer.Equals(x.SourceFilePath, y.SourceFilePath)
            && StringComparer.Ordinal.Equals(x.Identity, y.Identity);

        public int GetHashCode((string SourceFilePath, string Identity) value) =>
            HashCode.Combine(PathComparer.GetHashCode(value.SourceFilePath),
                StringComparer.Ordinal.GetHashCode(value.Identity));
    }
}
