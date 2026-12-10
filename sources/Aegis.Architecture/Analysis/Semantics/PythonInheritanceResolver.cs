using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Analysis.Semantics;

/// <summary>
/// Binds Python class-base syntax against declarations and import resolutions
/// already established by the Python adapter. It never imports or executes code.
/// </summary>
internal static class PythonInheritanceResolver
{
    private const string AnalyzerId = "cpython-ast-symtable-tokenize";

    public static void AddRelationships(
        IReadOnlyList<PythonWorkerFileResult> files,
        IReadOnlyList<PythonDeclarationFact> declarations,
        IReadOnlyList<PythonImportFact> imports,
        IReadOnlyList<PythonImportResolution> importResolutions,
        IReadOnlyDictionary<string, bool> ownershipByPath,
        IReadOnlyDictionary<string, string> moduleSymbolByFile,
        IReadOnlyDictionary<(string Module, string Identity), string> moduleSymbolIds,
        IReadOnlyDictionary<PythonDeclarationFact, string> declarationSymbolIds,
        IReadOnlyList<ArchitectureDependencyEvidence> dependencies,
        ICollection<SemanticSymbol> symbols,
        ICollection<SemanticRelationship> relationships,
        ICollection<AnalysisDiagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(declarations);
        ArgumentNullException.ThrowIfNull(imports);
        ArgumentNullException.ThrowIfNull(importResolutions);
        ArgumentNullException.ThrowIfNull(ownershipByPath);
        ArgumentNullException.ThrowIfNull(moduleSymbolByFile);
        ArgumentNullException.ThrowIfNull(moduleSymbolIds);
        ArgumentNullException.ThrowIfNull(declarationSymbolIds);
        ArgumentNullException.ThrowIfNull(dependencies);
        ArgumentNullException.ThrowIfNull(symbols);
        ArgumentNullException.ThrowIfNull(relationships);
        ArgumentNullException.ThrowIfNull(diagnostics);

        var filesByPath = files.ToDictionary(file => Path.GetFullPath(file.Path), PathComparer);
        var resolutionsByImport = importResolutions
            .GroupBy(item => item.Import)
            .ToDictionary(group => group.Key, group => group.ToArray());
        var importsByFile = imports.GroupBy(item => item.SourceFilePath, PathComparer)
            .ToDictionary(group => group.Key, group => group.ToArray(), PathComparer);
        var declarationsByFile = declarations.GroupBy(item => item.SourceFilePath, PathComparer)
            .ToDictionary(group => group.Key, group => group.ToArray(), PathComparer);

        foreach (var file in files.Where(item => item.Status == "parsed"))
        {
            var path = Path.GetFullPath(file.Path);
            if (!moduleSymbolByFile.ContainsKey(path))
                continue;
            if (!filesByPath.TryGetValue(path, out var source))
                continue;

            var fileDeclarations = declarationsByFile.TryGetValue(path, out var declared)
                ? declared
                : Array.Empty<PythonDeclarationFact>();
            var fileImports = importsByFile.TryGetValue(path, out var imported)
                ? imported
                : Array.Empty<PythonImportFact>();

            foreach (var fact in file.SyntaxFacts.Where(item =>
                         StringComparer.Ordinal.Equals(item.Kind, "classBase")))
            {
                // Protocol v3 class-base observations have no owning declaration identity.
                // Preserve their syntax-only compatibility without promoting a binding.
                if (string.IsNullOrWhiteSpace(fact.DeclarationIdentity))
                    continue;

                var owningDeclaration = fileDeclarations
                    .Where(item => StringComparer.Ordinal.Equals(item.Kind, "class")
                        && StringComparer.Ordinal.Equals(QualifiedIdentity(item), fact.DeclarationIdentity))
                    .Take(2)
                    .ToArray();
                if (owningDeclaration.Length != 1
                    || !declarationSymbolIds.TryGetValue(owningDeclaration[0], out var sourceId))
                {
                    diagnostics.Add(new AnalysisDiagnostic
                    {
                        Code = "PythonInheritanceOwnerUnavailable",
                        Component = nameof(PythonInheritanceResolver),
                        Source = "semantic-analysis",
                        Language = "Python",
                        Message = "A class-base observation could not be correlated to exactly one owning class declaration.",
                        Target = path,
                        Line = fact.Line,
                        AffectsCoverage = true
                    });
                    continue;
                }

                var parsed = PythonTypeExpressionParser.TryParse(fact.Expression, out var expression);
                var provenance = new SemanticEvidenceProvenance
                {
                    AnalyzerId = AnalyzerId,
                    Source = SemanticEvidenceSource.Parser,
                    FilePath = path,
                    StartLine = fact.Line,
                    StartColumn = fact.Column is int column ? column + 1 : null,
                    Confidence = 1.0
                };

                if (!parsed || expression is null)
                {
                    relationships.Add(CreateUnresolved(
                        sourceId, fact.Expression, fact, path, ownershipByPath, provenance,
                        SemanticResolutionStatus.Unresolved, "PythonBaseExpressionUnsupported"));
                    continue;
                }

                var resolution = ResolveType(
                    expression,
                    path,
                    owningDeclaration[0],
                    fileDeclarations,
                    fileImports,
                    file.SyntaxFacts,
                    resolutionsByImport,
                    filesByPath,
                    declarations,
                    declarationSymbolIds,
                    moduleSymbolIds,
                    moduleSymbolByFile,
                    dependencies,
                    ownershipByPath.TryGetValue(path, out var isTestSource) && isTestSource,
                    symbols);

                if (resolution.Status == SemanticResolutionStatus.Resolved
                    && resolution.Symbol is not null
                    && resolution.Identity is not null)
                {
                    relationships.Add(new SemanticRelationship
                    {
                        Id = StableId("inherits", sourceId, resolution.Symbol.Id, fact.Expression, fact.Line?.ToString(CultureInfo.InvariantCulture) ?? ""),
                        SourceSymbolId = sourceId,
                        TargetSymbolId = resolution.Symbol.Id,
                        TargetTypeIdentity = resolution.Identity,
                        Kind = SemanticRelationshipKind.Inherits,
                        ResolutionStatus = SemanticResolutionStatus.Resolved,
                        IsTestCode = ownershipByPath.TryGetValue(path, out var isTest) && isTest,
                        Provenance = [provenance]
                    });
                }
                else
                {
                    relationships.Add(CreateUnresolved(
                        sourceId,
                        fact.Expression,
                        fact,
                        path,
                        ownershipByPath,
                        provenance,
                        resolution.Status,
                        resolution.Reason));
                }
            }
        }
    }


    /// <summary>
    /// Resolves constructor parameter annotations into declared consumer-to-contract
    /// relationships. This is static declaration evidence, not proof of DI registration
    /// or runtime selection.
    /// </summary>
    public static void AddConstructorParameterRelationships(
        IReadOnlyList<PythonWorkerFileResult> files,
        IReadOnlyList<PythonDeclarationFact> declarations,
        IReadOnlyList<PythonImportFact> imports,
        IReadOnlyList<PythonImportResolution> importResolutions,
        IReadOnlyDictionary<string, bool> ownershipByPath,
        IReadOnlyDictionary<string, string> moduleSymbolByFile,
        IReadOnlyDictionary<(string Module, string Identity), string> moduleSymbolIds,
        IReadOnlyDictionary<PythonDeclarationFact, string> declarationSymbolIds,
        IReadOnlyList<ArchitectureDependencyEvidence> dependencies,
        ICollection<SemanticSymbol> symbols,
        ICollection<SemanticRelationship> relationships,
        ICollection<AnalysisDiagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(declarations);
        ArgumentNullException.ThrowIfNull(imports);
        ArgumentNullException.ThrowIfNull(importResolutions);
        ArgumentNullException.ThrowIfNull(ownershipByPath);
        ArgumentNullException.ThrowIfNull(moduleSymbolByFile);
        ArgumentNullException.ThrowIfNull(moduleSymbolIds);
        ArgumentNullException.ThrowIfNull(declarationSymbolIds);
        ArgumentNullException.ThrowIfNull(dependencies);
        ArgumentNullException.ThrowIfNull(symbols);
        ArgumentNullException.ThrowIfNull(relationships);
        ArgumentNullException.ThrowIfNull(diagnostics);

        var filesByPath = files.ToDictionary(file => Path.GetFullPath(file.Path), PathComparer);
        var resolutionsByImport = importResolutions
            .GroupBy(item => item.Import)
            .ToDictionary(group => group.Key, group => group.ToArray());
        var importsByFile = imports.GroupBy(item => item.SourceFilePath, PathComparer)
            .ToDictionary(group => group.Key, group => group.ToArray(), PathComparer);
        var declarationsByFile = declarations.GroupBy(item => item.SourceFilePath, PathComparer)
            .ToDictionary(group => group.Key, group => group.ToArray(), PathComparer);

        foreach (var file in files.Where(item => item.Status == "parsed"))
        {
            var path = Path.GetFullPath(file.Path);
            if (!moduleSymbolByFile.ContainsKey(path) || !filesByPath.ContainsKey(path))
                continue;

            var fileDeclarations = declarationsByFile.TryGetValue(path, out var declared)
                ? declared
                : Array.Empty<PythonDeclarationFact>();
            var fileImports = importsByFile.TryGetValue(path, out var imported)
                ? imported
                : Array.Empty<PythonImportFact>();

            foreach (var fact in file.SyntaxFacts.Where(item =>
                         item.Kind == "parameter"
                         && item.HasAnnotation == true
                         && !string.IsNullOrWhiteSpace(item.AnnotationExpression)
                         && !string.IsNullOrWhiteSpace(item.DeclarationIdentity)
                         && item.Name is not ("self" or "cls")))
            {
                if (fact.IsConditional)
                {
                    diagnostics.Add(new AnalysisDiagnostic
                    {
                        Code = "PythonConditionalRepositoryConstructor",
                        Component = nameof(PythonInheritanceResolver),
                        Source = "semantic-analysis",
                        Language = "Python",
                        Message = "A conditional constructor parameter annotation cannot establish an unconditional repository consumer dependency.",
                        Target = path,
                        Line = fact.Line,
                        AffectsCoverage = true
                    });
                    continue;
                }

                if (fact.DeclarationKind is not ("function" or "asyncFunction"))
                    continue;

                var methods = fileDeclarations.Where(item =>
                        (item.Kind is "function" or "asyncFunction")
                        && StringComparer.Ordinal.Equals(
                            QualifiedIdentity(item),
                            fact.DeclarationIdentity))
                    .Take(2).ToArray();
                if (methods.Length != 1)
                {
                    diagnostics.Add(new AnalysisDiagnostic
                    {
                        Code = "PythonRepositoryConstructorUnavailable",
                        Component = nameof(PythonInheritanceResolver),
                        Source = "semantic-analysis",
                        Language = "Python",
                        Message = "A constructor parameter annotation could not be correlated to exactly one function declaration.",
                        Target = path,
                        Line = fact.Line,
                        AffectsCoverage = true
                    });
                    continue;
                }

                if (methods[0].Name != "__init__")
                    continue;

                var constructor = methods[0];
                var owners = fileDeclarations.Where(item =>
                        item.Kind == "class" && QualifiedIdentity(item) == constructor.Scope)
                    .Take(2).ToArray();
                if (owners.Length != 1
                    || !declarationSymbolIds.TryGetValue(owners[0], out var consumerId))
                {
                    diagnostics.Add(new AnalysisDiagnostic
                    {
                        Code = "PythonRepositoryConsumerOwnerUnavailable",
                        Component = nameof(PythonInheritanceResolver),
                        Source = "semantic-analysis",
                        Language = "Python",
                        Message = "A constructor parameter annotation could not be correlated to exactly one owning class symbol.",
                        Target = path,
                        Line = fact.Line,
                        AffectsCoverage = true
                    });
                    continue;
                }

                var annotation = fact.AnnotationExpression!;
                var provenance = new SemanticEvidenceProvenance
                {
                    AnalyzerId = AnalyzerId,
                    Source = SemanticEvidenceSource.Parser,
                    FilePath = path,
                    StartLine = fact.Line,
                    StartColumn = fact.Column is int column ? column + 1 : null,
                    Confidence = 1.0
                };

                var parsed = PythonTypeExpressionParser.TryParse(annotation, out var expression);
                if (!parsed || expression is null)
                {
                    relationships.Add(CreateAnnotationRelationship(
                        consumerId, annotation, null, null, fact, path, ownershipByPath, provenance,
                        SemanticResolutionStatus.Unresolved));
                    continue;
                }

                var resolution = ResolveType(
                    expression, path, constructor, fileDeclarations, fileImports, file.SyntaxFacts,
                    resolutionsByImport, filesByPath, declarations, declarationSymbolIds,
                    moduleSymbolIds, moduleSymbolByFile, dependencies,
                    ownershipByPath.TryGetValue(path, out var isTestSource) && isTestSource, symbols);

                relationships.Add(CreateAnnotationRelationship(
                    consumerId, annotation, resolution.Symbol, resolution.Identity, fact, path,
                    ownershipByPath, provenance, resolution.Status));
            }
        }
    }

    private static SemanticRelationship CreateAnnotationRelationship(
        string consumerId,
        string expression,
        SemanticSymbol? target,
        SemanticTypeIdentity? identity,
        PythonWorkerSyntaxFact fact,
        string path,
        IReadOnlyDictionary<string, bool> ownershipByPath,
        SemanticEvidenceProvenance provenance,
        SemanticResolutionStatus status)
    {
        var resolved = status == SemanticResolutionStatus.Resolved
            && target is not null && identity is not null;
        return new SemanticRelationship
        {
            Id = StableId(resolved ? "uses-annotation" : "uses-annotation-unresolved",
                consumerId, resolved ? target!.Id : expression,
                fact.Line?.ToString(CultureInfo.InvariantCulture) ?? string.Empty),
            SourceSymbolId = consumerId,
            TargetSymbolId = resolved ? target!.Id : null,
            TargetTypeIdentity = resolved ? identity : null,
            UnresolvedTarget = resolved ? null : expression,
            Kind = SemanticRelationshipKind.UsesAnnotation,
            ResolutionStatus = resolved ? SemanticResolutionStatus.Resolved : status,
            IsTestCode = ownershipByPath.TryGetValue(path, out var isTest) && isTest,
            Provenance = [provenance]
        };
    }

    private static TypeResolution ResolveType(
        PythonTypeExpression expression,
        string sourcePath,
        PythonDeclarationFact owningDeclaration,
        IReadOnlyList<PythonDeclarationFact> fileDeclarations,
        IReadOnlyList<PythonImportFact> fileImports,
        IReadOnlyList<PythonWorkerSyntaxFact> syntaxFacts,
        IReadOnlyDictionary<PythonImportFact, PythonImportResolution[]> resolutionsByImport,
        IReadOnlyDictionary<string, PythonWorkerFileResult> filesByPath,
        IReadOnlyList<PythonDeclarationFact> allDeclarations,
        IReadOnlyDictionary<PythonDeclarationFact, string> declarationSymbolIds,
        IReadOnlyDictionary<(string Module, string Identity), string> moduleSymbolIds,
        IReadOnlyDictionary<string, string> moduleSymbolByFile,
        IReadOnlyList<ArchitectureDependencyEvidence> dependencies,
        bool isTestSource,
        ICollection<SemanticSymbol> symbols)
    {
        var target = ResolveNamedTarget(
            expression.Name, sourcePath, owningDeclaration, fileDeclarations,
            fileImports, syntaxFacts, resolutionsByImport, filesByPath, allDeclarations,
            declarationSymbolIds, moduleSymbolIds, moduleSymbolByFile, dependencies, isTestSource, symbols);

        if (target.Status != SemanticResolutionStatus.Resolved || target.Symbol is null)
            return target;

        var arguments = new List<SemanticTypeIdentity>(expression.Arguments.Count);
        foreach (var argument in expression.Arguments)
        {
            if (argument.Arguments.Count > 0)
            {
                var nested = ResolveType(
                    argument, sourcePath, owningDeclaration, fileDeclarations,
                    fileImports, syntaxFacts, resolutionsByImport, filesByPath, allDeclarations,
                    declarationSymbolIds, moduleSymbolIds, moduleSymbolByFile, dependencies, isTestSource, symbols);
                if (nested.Status != SemanticResolutionStatus.Resolved || nested.Identity is null)
                    return TypeResolution.Unresolved(SemanticResolutionStatus.Unresolved, "PythonGenericArgumentUnresolved");
                arguments.Add(nested.Identity);
                continue;
            }

            var argumentTarget = ResolveNamedTarget(
                argument.Name, sourcePath, owningDeclaration, fileDeclarations,
                fileImports, syntaxFacts, resolutionsByImport, filesByPath, allDeclarations,
                declarationSymbolIds, moduleSymbolIds, moduleSymbolByFile, dependencies, isTestSource, symbols);
            if (argumentTarget.Status != SemanticResolutionStatus.Resolved
                || argumentTarget.Symbol is null)
                return TypeResolution.Unresolved(argumentTarget.Status, "PythonGenericArgumentUnresolved");

            arguments.Add(new SemanticTypeIdentity
            {
                Kind = SemanticTypeIdentityKind.NamedType,
                DefinitionName = GetTypeDefinitionName(argumentTarget.Symbol),
                GenericArity = 0,
                ResolutionStatus = SemanticEvidenceResolutionStatus.Resolved
            });
        }

        return target with
        {
            Identity = new SemanticTypeIdentity
            {
                Kind = SemanticTypeIdentityKind.NamedType,
                DefinitionName = GetTypeDefinitionName(target.Symbol),
                GenericArity = arguments.Count,
                TypeArguments = Array.AsReadOnly(arguments.ToArray()),
                ResolutionStatus = SemanticEvidenceResolutionStatus.Resolved
            }
        };
    }

    private static TypeResolution ResolveNamedTarget(
        string name,
        string sourcePath,
        PythonDeclarationFact owningDeclaration,
        IReadOnlyList<PythonDeclarationFact> fileDeclarations,
        IReadOnlyList<PythonImportFact> fileImports,
        IReadOnlyList<PythonWorkerSyntaxFact> syntaxFacts,
        IReadOnlyDictionary<PythonImportFact, PythonImportResolution[]> resolutionsByImport,
        IReadOnlyDictionary<string, PythonWorkerFileResult> filesByPath,
        IReadOnlyList<PythonDeclarationFact> allDeclarations,
        IReadOnlyDictionary<PythonDeclarationFact, string> declarationSymbolIds,
        IReadOnlyDictionary<(string Module, string Identity), string> moduleSymbolIds,
        IReadOnlyDictionary<string, string> moduleSymbolByFile,
        IReadOnlyList<ArchitectureDependencyEvidence> dependencies,
        bool isTestSource,
        ICollection<SemanticSymbol> symbols)
    {
        var segments = name.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (segments.Length == 0)
            return TypeResolution.Unresolved(SemanticResolutionStatus.Unresolved, "PythonBaseNameMissing");

        var firstName = segments[0];
        var lexicalScopes = GetLexicalScopes(owningDeclaration.Scope);
        foreach (var scope in lexicalScopes)
        {
            var local = fileDeclarations.Where(item =>
                    StringComparer.Ordinal.Equals(item.Name, firstName)
                    && StringComparer.Ordinal.Equals(item.Scope, scope)
                    && StringComparer.Ordinal.Equals(item.Kind, "class")
                    && item.Line is int candidateLine
                    && owningDeclaration.Line is int declarationLine
                    && candidateLine < declarationLine)
                .ToArray();
            if (local.Length > 1)
                return TypeResolution.Unresolved(SemanticResolutionStatus.Ambiguous, "PythonBaseNameAmbiguous");
            if (local.Length == 1)
            {
                if (HasShadowingBinding(
                        syntaxFacts, fileImports, firstName, scope, owningDeclaration.Scope,
                        local[0].Line, owningDeclaration.Line, fileDeclarations))
                    return TypeResolution.Unresolved(SemanticResolutionStatus.Unresolved, "PythonLocalBaseRebound");
                if (segments.Length != 1)
                    return TypeResolution.Unresolved(SemanticResolutionStatus.Unresolved, "PythonQualifiedLocalBaseUnsupported");
                if (!declarationSymbolIds.TryGetValue(local[0], out var localId))
                    return TypeResolution.Unresolved(SemanticResolutionStatus.Unresolved, "PythonBaseSymbolUnavailable");
                var localSymbol = new SemanticSymbol
                {
                    Id = localId,
                    Name = local[0].Name,
                    QualifiedName = QualifiedIdentity(local[0]),
                    ContainerName = GetModuleName(local[0].SourceFilePath, moduleSymbolByFile, symbols),
                    ContainerKind = "Module",
                    Language = "Python",
                    Kind = SemanticSymbolKind.Class,
                    DeclarationRole = SemanticDeclarationRole.Class,
                    Origin = SemanticSymbolOrigin.Source
                };
                return TypeResolution.Resolved(localSymbol);
            }
        }

        var applicableScopes = GetLexicalScopes(owningDeclaration.Scope)
            .ToHashSet(StringComparer.Ordinal);
        var importMatches = fileImports.Where(item =>
                applicableScopes.Contains(item.Scope)
                && !item.IsConditional
                && item.Line is int importLine
                && owningDeclaration.Line is int declarationLine
                && importLine < declarationLine
                && StringComparer.Ordinal.Equals(item.Alias ?? item.Name ?? item.Module?.Split('.')[0], firstName)
                && !HasShadowingBinding(
                    syntaxFacts, fileImports, firstName, item.Scope, owningDeclaration.Scope,
                    item.Line, owningDeclaration.Line, fileDeclarations))
            .ToArray();
        if (importMatches.Length > 1)
            return TypeResolution.Unresolved(SemanticResolutionStatus.Ambiguous, "PythonBaseImportAmbiguous");
        if (importMatches.Length == 0)
            return TypeResolution.Unresolved(SemanticResolutionStatus.Unresolved, "PythonBaseNotBound");

        var import = importMatches[0];
        if (!resolutionsByImport.TryGetValue(import, out var resolutions) || resolutions.Length != 1)
            return TypeResolution.Unresolved(SemanticResolutionStatus.Unresolved, "PythonImportResolutionUnavailable");
        var importResolution = resolutions[0];
        if (importResolution.Status != SemanticResolutionStatus.Resolved)
        {
            if (import.Kind != PythonImportKind.From
                || import.RelativeLevel != 0
                || segments.Length != 1
                || !StringComparer.Ordinal.Equals(import.Alias ?? import.Name, segments[0])
                || importResolution.EvidenceStatus != SemanticEvidenceResolutionStatus.Observed
                || string.IsNullOrWhiteSpace(import.Module)
                || !HasDirectPackageEvidence(import.Module, dependencies, isTestSource))
                return TypeResolution.Unresolved(importResolution.Status, "PythonImportNotResolved");

            var externalName = $"{import.Module}.{import.Name}";
            var externalSymbol = new SemanticSymbol
            {
                Id = StableId("external-type", externalName),
                Kind = SemanticSymbolKind.Class,
                Name = import.Name!,
                QualifiedName = externalName,
                Language = "Python",
                Origin = SemanticSymbolOrigin.External,
                IsPublic = true,
                DeclarationKind = "ExternalClass",
                DeclarationRole = SemanticDeclarationRole.Class,
                EvidenceResolutionStatus = SemanticEvidenceResolutionStatus.Resolved,
                Provenance =
                [
                    new SemanticEvidenceProvenance
                    {
                        AnalyzerId = AnalyzerId,
                        Source = SemanticEvidenceSource.Parser,
                        FilePath = sourcePath,
                        StartLine = import.Line,
                        StartColumn = import.Column is int importColumn ? importColumn + 1 : null,
                        Confidence = 1.0
                    }
                ]
            };
            symbols.Add(externalSymbol);
            return TypeResolution.Resolved(externalSymbol);
        }

        if (import.Kind == PythonImportKind.From)
        {
            if (segments.Length != 1 || importResolution.TargetDeclarations.Count != 1)
                return TypeResolution.Unresolved(
                    importResolution.TargetDeclarations.Count > 1 ? SemanticResolutionStatus.Ambiguous : SemanticResolutionStatus.Unresolved,
                    "PythonImportedBaseNotUnique");
            var declaration = importResolution.TargetDeclarations[0];
            if (!StringComparer.Ordinal.Equals(declaration.Kind, "class")
                || !declarationSymbolIds.TryGetValue(declaration, out var targetId))
                return TypeResolution.Unresolved(SemanticResolutionStatus.Unresolved, "PythonImportedBaseNotAClass");
            return TypeResolution.Resolved(new SemanticSymbol
            {
                Id = targetId,
                Name = declaration.Name,
                QualifiedName = QualifiedIdentity(declaration),
                ContainerName = GetModuleName(declaration.SourceFilePath, moduleSymbolByFile, symbols),
                ContainerKind = "Module",
                Language = "Python",
                Kind = SemanticSymbolKind.Class,
                DeclarationRole = SemanticDeclarationRole.Class,
                Origin = SemanticSymbolOrigin.Source
            });
        }

        if (importResolution.TargetModules.Count != 1)
            return TypeResolution.Unresolved(
                importResolution.TargetModules.Count > 1 ? SemanticResolutionStatus.Ambiguous : SemanticResolutionStatus.Unresolved,
                "PythonModuleAliasNotUnique");

        var module = importResolution.TargetModules[0];
        if (segments.Length < 2)
            return TypeResolution.Unresolved(SemanticResolutionStatus.Unresolved, "PythonModuleAliasRequiresMember");
        var memberPath = string.Join('.', segments.Skip(1));
        var candidateFiles = module.Locations
            .Where(location => location.SourceFilePath is not null)
            .Select(location => Path.GetFullPath(location.SourceFilePath!))
            .ToHashSet(PathComparer);
        var memberCandidates = allDeclarations.Where(item =>
                candidateFiles.Contains(item.SourceFilePath)
                && StringComparer.Ordinal.Equals(item.Kind, "class")
                && StringComparer.Ordinal.Equals(item.Name, segments[^1])
                && (segments.Length == 2
                    ? string.IsNullOrEmpty(item.Scope)
                    : StringComparer.Ordinal.Equals(QualifiedIdentity(item), memberPath)))
            .ToArray();
        if (memberCandidates.Length != 1)
            return TypeResolution.Unresolved(
                memberCandidates.Length > 1 ? SemanticResolutionStatus.Ambiguous : SemanticResolutionStatus.Unresolved,
                "PythonModuleMemberNotUnique");
        if (!declarationSymbolIds.TryGetValue(memberCandidates[0], out var memberId))
            return TypeResolution.Unresolved(SemanticResolutionStatus.Unresolved, "PythonModuleMemberSymbolUnavailable");
        return TypeResolution.Resolved(new SemanticSymbol
        {
            Id = memberId,
            Name = memberCandidates[0].Name,
            QualifiedName = QualifiedIdentity(memberCandidates[0]),
            ContainerName = GetModuleName(memberCandidates[0].SourceFilePath, moduleSymbolByFile, symbols),
            ContainerKind = "Module",
            Language = "Python",
            Kind = SemanticSymbolKind.Class,
            DeclarationRole = SemanticDeclarationRole.Class,
            Origin = SemanticSymbolOrigin.Source
        });
    }

    private static bool HasShadowingBinding(
        IReadOnlyList<PythonWorkerSyntaxFact> syntaxFacts,
        IReadOnlyList<PythonImportFact> imports,
        string name,
        string bindingScope,
        string owningScope,
        int? bindingLine,
        int? declarationLine,
        IReadOnlyList<PythonDeclarationFact> declarations)
    {
        if (bindingLine is null || declarationLine is null)
            return true;

        var applicableScopes = GetLexicalScopes(owningScope);
        var intermediateScopes = applicableScopes
            .TakeWhile(scope => !StringComparer.Ordinal.Equals(scope, bindingScope))
            .ToHashSet(StringComparer.Ordinal);

        foreach (var scope in intermediateScopes)
        {
            var isFunctionScope = declarations.Any(declaration =>
                (declaration.Kind is "function" or "asyncFunction")
                && StringComparer.Ordinal.Equals(QualifiedIdentity(declaration), scope));
            if (isFunctionScope && imports.Any(import =>
                    StringComparer.Ordinal.Equals(import.Scope, scope)
                    && StringComparer.Ordinal.Equals(GetImportBindingName(import), name)))
                return true;
        }

        foreach (var fact in syntaxFacts)
        {
            if (!StringComparer.Ordinal.Equals(fact.Kind, "bindingMutation")
                || !StringComparer.Ordinal.Equals(fact.Name, name))
                continue;

            if (StringComparer.Ordinal.Equals(fact.Scope, bindingScope))
            {
                if (fact.Line is int mutationLine
                    && mutationLine > bindingLine
                    && mutationLine < declarationLine)
                    return true;
                continue;
            }

            if (!intermediateScopes.Contains(fact.Scope))
                continue;

            var isFunctionScope = declarations.Any(declaration =>
                (declaration.Kind is "function" or "asyncFunction")
                && StringComparer.Ordinal.Equals(QualifiedIdentity(declaration), fact.Scope));
            if (isFunctionScope || fact.Line is int intermediateMutationLine
                && intermediateMutationLine < declarationLine)
                return true;
        }

        return false;
    }

    private static string? GetImportBindingName(PythonImportFact import) =>
        import.Kind == PythonImportKind.Import
            ? import.Alias ?? import.Module?.Split('.')[0]
            : import.Alias ?? import.Name;

    private static string GetTypeDefinitionName(SemanticSymbol symbol) =>
        symbol.Origin == SemanticSymbolOrigin.External || string.IsNullOrWhiteSpace(symbol.ContainerName)
            ? symbol.QualifiedName
            : $"{symbol.ContainerName}.{symbol.QualifiedName}";

    private static string? GetModuleName(
        string sourcePath,
        IReadOnlyDictionary<string, string> moduleSymbolByFile,
        ICollection<SemanticSymbol> symbols)
    {
        if (!moduleSymbolByFile.TryGetValue(sourcePath, out var moduleSymbolId))
            return null;

        return symbols.FirstOrDefault(symbol =>
            StringComparer.Ordinal.Equals(symbol.Id, moduleSymbolId))?.QualifiedName;
    }

    private static bool HasDirectPackageEvidence(
        string importedModule,
        IReadOnlyList<ArchitectureDependencyEvidence> dependencies,
        bool isTestSource)
    {
        var topLevelModule = importedModule.Split('.')[0];
        var normalizedModule = NormalizePackageName(topLevelModule);
        return dependencies.Any(dependency =>
            dependency.IsDirect
            && dependency.Kind == DependencyEvidenceKind.Package
            && dependency.Ecosystem.Equals("PyPI", StringComparison.OrdinalIgnoreCase)
            && (isTestSource
                ? dependency.Scope is "Production" or "Test"
                : dependency.Scope == "Production" && !dependency.IsTestOnly)
            && StringComparer.Ordinal.Equals(NormalizePackageName(dependency.Name), normalizedModule));
    }

    private static string NormalizePackageName(string name)
    {
        var normalized = new StringBuilder(name.Length);
        var previousSeparator = false;
        foreach (var character in name)
        {
            if (character is '-' or '_' or '.')
            {
                if (!previousSeparator)
                    normalized.Append('-');
                previousSeparator = true;
                continue;
            }

            normalized.Append(char.ToLowerInvariant(character));
            previousSeparator = false;
        }

        return normalized.ToString();
    }

    private static IReadOnlyList<string> GetLexicalScopes(string scope)
    {
        var result = new List<string>();
        var current = scope;
        while (!string.IsNullOrEmpty(current))
        {
            result.Add(current);
            var separator = current.LastIndexOf('.');
            if (separator < 0)
                break;
            current = current[..separator];
        }
        result.Add(string.Empty);
        return result;
    }

    private static SemanticRelationship CreateUnresolved(
        string sourceId,
        string expression,
        PythonWorkerSyntaxFact fact,
        string path,
        IReadOnlyDictionary<string, bool> ownershipByPath,
        SemanticEvidenceProvenance provenance,
        SemanticResolutionStatus status,
        string reason) =>
        new()
        {
            Id = StableId("inherits-unresolved", sourceId, expression, fact.Line?.ToString(CultureInfo.InvariantCulture) ?? ""),
            SourceSymbolId = sourceId,
            UnresolvedTarget = expression,
            Kind = SemanticRelationshipKind.Inherits,
            ResolutionStatus = status,
            IsTestCode = ownershipByPath.TryGetValue(path, out var isTest) && isTest,
            Provenance = [provenance]
        };

    private static string QualifiedIdentity(PythonDeclarationFact declaration) =>
        string.IsNullOrEmpty(declaration.Scope) ? declaration.Name : $"{declaration.Scope}.{declaration.Name}";

    private static string StableId(params string[] parts)
    {
        var bytes = Encoding.UTF8.GetBytes(string.Join("\u001f", parts));
        return $"python:{Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()}";
    }

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private sealed record TypeResolution(
        SemanticResolutionStatus Status,
        SemanticSymbol? Symbol,
        SemanticTypeIdentity? Identity,
        string Reason)
    {
        public static TypeResolution Resolved(SemanticSymbol symbol) =>
            new(SemanticResolutionStatus.Resolved, symbol, null, string.Empty);

        public static TypeResolution Unresolved(SemanticResolutionStatus status, string reason) =>
            new(status, null, null, reason);
    }
}

internal sealed record PythonTypeExpression(string Name, IReadOnlyList<PythonTypeExpression> Arguments);

internal static class PythonTypeExpressionParser
{
    public static bool TryParse(string expression, out PythonTypeExpression? result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(expression))
            return false;
        var parser = new Parser(expression);
        if (!parser.TryReadType(out result))
            return false;
        parser.SkipWhitespace();
        return parser.AtEnd;
    }

    private sealed class Parser(string text)
    {
        private int _position;

        public bool AtEnd => _position == text.Length;

        public void SkipWhitespace()
        {
            while (_position < text.Length && char.IsWhiteSpace(text[_position]))
                _position++;
        }

        public bool TryReadType(out PythonTypeExpression? type)
        {
            type = null;
            SkipWhitespace();
            var start = _position;
            while (_position < text.Length
                && (char.IsLetterOrDigit(text[_position]) || text[_position] is '_' or '.'))
                _position++;
            if (_position == start)
                return false;
            var name = text[start.._position];
            if (name.StartsWith('.') || name.EndsWith('.') || name.Contains("..", StringComparison.Ordinal))
                return false;

            var arguments = new List<PythonTypeExpression>();
            SkipWhitespace();
            if (_position < text.Length && text[_position] == '[')
            {
                _position++;
                do
                {
                    if (!TryReadType(out var argument) || argument is null)
                        return false;
                    arguments.Add(argument);
                    SkipWhitespace();
                    if (_position < text.Length && text[_position] == ',')
                    {
                        _position++;
                        continue;
                    }
                    if (_position < text.Length && text[_position] == ']')
                    {
                        _position++;
                        break;
                    }
                    return false;
                } while (_position < text.Length);
                if (_position == 0 || text[_position - 1] != ']')
                    return false;
            }

            type = new PythonTypeExpression(name, Array.AsReadOnly(arguments.ToArray()));
            return true;
        }
    }
}
