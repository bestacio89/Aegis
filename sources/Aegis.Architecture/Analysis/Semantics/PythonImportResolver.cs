using Aegis.Shared.Architecture.Enums;

namespace Aegis.Architecture.Analysis.Semantics;

/// <summary>
/// Resolves Python import syntax against the Aegis-owned module index and
/// source-located declaration/export facts. It never imports or executes code,
/// consults the host interpreter, or guesses sys.path precedence.
/// </summary>
internal sealed class PythonImportResolver
{
    public IReadOnlyList<PythonImportResolution> Resolve(
        PythonModuleIndex moduleIndex,
        IEnumerable<PythonImportFact> imports,
        IEnumerable<PythonDeclarationFact> declarations,
        IEnumerable<PythonModuleExportFact>? exports = null,
        bool factsComplete = true)
    {
        ArgumentNullException.ThrowIfNull(moduleIndex);
        ArgumentNullException.ThrowIfNull(imports);
        ArgumentNullException.ThrowIfNull(declarations);

        var importFacts = imports.ToArray();
        var declarationFacts = declarations.ToArray();
        var exportFacts = exports?.ToArray() ?? [];

        if (importFacts.Any(item => item is null)
            || declarationFacts.Any(item => item is null)
            || exportFacts.Any(item => item is null))
        {
            throw new ArgumentException("Python semantic facts cannot contain null entries.");
        }

        var declarationsByModule = new Dictionary<string, List<PythonDeclarationFact>>(StringComparer.Ordinal);
        foreach (var declaration in declarationFacts.Where(item => item.IsModuleLevel && string.IsNullOrEmpty(item.Scope)))
        {
            foreach (var moduleName in moduleIndex.FindModuleNamesForSourceFile(declaration.SourceFilePath))
            {
                if (!declarationsByModule.TryGetValue(moduleName, out var moduleDeclarations))
                {
                    moduleDeclarations = [];
                    declarationsByModule.Add(moduleName, moduleDeclarations);
                }

                moduleDeclarations.Add(declaration);
            }
        }

        var exportsByModule = new Dictionary<string, PythonModuleExportFact>(StringComparer.Ordinal);
        foreach (var export in exportFacts)
        {
            foreach (var moduleName in moduleIndex.FindModuleNamesForSourceFile(export.SourceFilePath))
                exportsByModule[moduleName] = export;
        }

        var importsByModule = new Dictionary<string, List<PythonImportFact>>(StringComparer.Ordinal);
        foreach (var import in importFacts.Where(item =>
            item.Kind == PythonImportKind.From && item.IsModuleLevel && string.IsNullOrEmpty(item.Scope)))
        {
            foreach (var moduleName in moduleIndex.FindModuleNamesForSourceFile(import.SourceFilePath))
            {
                if (!importsByModule.TryGetValue(moduleName, out var moduleImports))
                {
                    moduleImports = [];
                    importsByModule.Add(moduleName, moduleImports);
                }

                moduleImports.Add(import);
            }
        }

        var results = new List<PythonImportResolution>(importFacts.Length);
        foreach (var import in importFacts)
        {
            var sourceModules = moduleIndex.FindModuleNamesForSourceFile(import.SourceFilePath);
            if (sourceModules.Count != 1)
            {
                results.Add(CreateUnavailable(import, sourceModules.Count == 0 ? null : sourceModules[0]));
                continue;
            }

            var sourceModule = sourceModules[0];
            results.Add(ResolveImport(
                import,
                sourceModule,
                moduleIndex,
                declarationsByModule,
                exportsByModule,
                importsByModule,
                factsComplete,
                new HashSet<string>(StringComparer.Ordinal)));
        }

        return results;
    }

    private static PythonImportResolution ResolveImport(
        PythonImportFact import,
        string sourceModule,
        PythonModuleIndex index,
        IReadOnlyDictionary<string, List<PythonDeclarationFact>> declarations,
        IReadOnlyDictionary<string, PythonModuleExportFact> exports,
        IReadOnlyDictionary<string, List<PythonImportFact>> reExports,
        bool factsComplete,
        HashSet<string> resolutionStack)
    {
        if (import.Kind == PythonImportKind.Import)
        {
            if (string.IsNullOrWhiteSpace(import.Module))
                return CreateUnavailable(import, sourceModule);

            return ResolveModuleTarget(import, sourceModule, import.Module, index);
        }

        var baseModuleName = ResolveFromModuleName(import, sourceModule, index);
        if (baseModuleName is null)
            return CreateUnresolved(import, sourceModule, null, index.IsComplete && factsComplete);

        var baseResolution = ResolveModuleTarget(import, sourceModule, baseModuleName, index);
        if (baseResolution.Status != SemanticResolutionStatus.Resolved)
            return baseResolution;

        if (import.Name == "*")
        {
            if (!exports.TryGetValue(baseModuleName, out var exportFact)
                || exportFact.Names is null)
            {
                return exportFact is not null && !exportFact.IsComplete
                    ? CreateUnavailable(import, sourceModule, baseModuleName)
                    : CreateUnresolved(import, sourceModule, baseModuleName, false);
            }

            if (!exportFact.IsComplete)
                return CreateUnavailable(import, sourceModule, baseModuleName);

            var resolvedDeclarations = new List<PythonDeclarationFact>();
            var resolvedModules = new List<PythonModuleCandidate>();
            foreach (var exportedName in exportFact.Names.Distinct(StringComparer.Ordinal))
            {
                var exported = ResolveExport(
                    baseModuleName,
                    exportedName,
                    import,
                    sourceModule,
                    index,
                    declarations,
                    exports,
                    reExports,
                    factsComplete,
                    resolutionStack);

                if (exported.Status != SemanticResolutionStatus.Resolved)
                    return exported;

                resolvedDeclarations.AddRange(exported.TargetDeclarations);
                resolvedModules.AddRange(exported.TargetModules);
            }

            return CreateResolved(
                import,
                sourceModule,
                baseModuleName,
                resolvedModules,
                resolvedDeclarations);
        }

        if (string.IsNullOrWhiteSpace(import.Name))
            return CreateUnavailable(import, sourceModule, baseModuleName);

        return ResolveExport(
            baseModuleName,
            import.Name,
            import,
            sourceModule,
            index,
            declarations,
            exports,
            reExports,
            factsComplete,
            resolutionStack);
    }

    private static PythonImportResolution ResolveExport(
        string moduleName,
        string exportName,
        PythonImportFact importingFact,
        string sourceModule,
        PythonModuleIndex index,
        IReadOnlyDictionary<string, List<PythonDeclarationFact>> declarations,
        IReadOnlyDictionary<string, PythonModuleExportFact> exports,
        IReadOnlyDictionary<string, List<PythonImportFact>> reExports,
        bool factsComplete,
        HashSet<string> resolutionStack)
    {
        var key = $"{moduleName}:{exportName}";
        if (!resolutionStack.Add(key))
            return CreateUnresolved(importingFact, sourceModule, $"{moduleName}.{exportName}", false);

        try
        {
            var localDeclarations = declarations.TryGetValue(moduleName, out var moduleDeclarations)
                ? moduleDeclarations.Where(item => item.Name.Equals(exportName, StringComparison.Ordinal)).ToArray()
                : [];

            var childModuleName = $"{moduleName}.{exportName}";
            var parentCandidates = index.FindCandidates(moduleName);
            var parentCanContainSubmodules = parentCandidates.Count == 1
                && parentCandidates[0].Kind is PythonModuleCandidate.CandidateKind.RegularPackage
                    or PythonModuleCandidate.CandidateKind.NamespacePackage;
            var childModules = parentCanContainSubmodules
                ? index.FindCandidates(childModuleName)
                : Array.Empty<PythonModuleCandidate>();
            var reExportFacts = reExports.TryGetValue(moduleName, out var moduleImports)
                ? moduleImports.Where(item =>
                    string.Equals(item.Alias ?? item.Name, exportName, StringComparison.Ordinal)).ToArray()
                : [];

            var viableKinds = (localDeclarations.Length > 0 ? 1 : 0)
                + (childModules.Count > 0 ? 1 : 0)
                + (reExportFacts.Length > 0 ? 1 : 0);

            if (viableKinds > 1 || localDeclarations.Length > 1
                || childModules.Count > 1 || reExportFacts.Length > 1)
            {
                return CreateAmbiguous(
                    importingFact,
                    sourceModule,
                    childModuleName,
                    childModules,
                    localDeclarations);
            }

            if (!index.IsComplete || !factsComplete)
                return CreateUnavailable(importingFact, sourceModule, childModuleName);

            if (localDeclarations.Length == 1)
            {
                return CreateResolved(importingFact, sourceModule, moduleName, [], localDeclarations);
            }

            if (childModules.Count == 1)
            {
                return index.IsComplete
                    ? CreateResolved(importingFact, sourceModule, childModuleName, childModules, [])
                    : CreateUnavailable(importingFact, sourceModule, childModuleName);
            }

            if (reExportFacts.Length == 1)
            {
                var reExport = reExportFacts[0];
                var reExportSourceModules = index.FindModuleNamesForSourceFile(reExport.SourceFilePath);
                if (reExportSourceModules.Count != 1)
                    return CreateUnavailable(importingFact, sourceModule, childModuleName);

                var resolvedReExport = ResolveImport(
                    reExport,
                    reExportSourceModules[0],
                    index,
                    declarations,
                    exports,
                    reExports,
                    factsComplete,
                    resolutionStack);
                return resolvedReExport with
                {
                    Import = importingFact,
                    SourceModuleName = sourceModule
                };
            }

            // The worker does not claim exhaustive module-level variable or dynamic
            // attribute evidence. A missing named attribute is therefore unavailable,
            // not a proven missing import. __all__ only constrains wildcard imports.
            return CreateUnavailable(importingFact, sourceModule, $"{moduleName}.{exportName}");
        }
        finally
        {
            resolutionStack.Remove(key);
        }
    }

    private static PythonImportResolution ResolveModuleTarget(
        PythonImportFact import,
        string sourceModule,
        string targetModuleName,
        PythonModuleIndex index)
    {
        var parentValidation = ValidateParentPackages(import, sourceModule, targetModuleName, index);
        if (parentValidation is not null)
            return parentValidation;

        var candidates = index.FindCandidates(targetModuleName);
        if (candidates.Count > 1)
            return CreateAmbiguous(import, sourceModule, targetModuleName, candidates, []);

        if (candidates.Count == 1)
        {
            return index.IsComplete
                ? CreateResolved(import, sourceModule, targetModuleName, candidates, [])
                : CreateUnavailable(import, sourceModule, targetModuleName);
        }

        return CreateUnresolved(
            import,
            sourceModule,
            targetModuleName,
            index.IsComplete);
    }

    private static PythonImportResolution? ValidateParentPackages(
        PythonImportFact import,
        string sourceModule,
        string targetModuleName,
        PythonModuleIndex index)
    {
        var segments = targetModuleName.Split('.', StringSplitOptions.RemoveEmptyEntries);
        for (var depth = 1; depth < segments.Length; depth++)
        {
            var parentName = string.Join('.', segments[..depth]);
            var parentCandidates = index.FindCandidates(parentName);

            if (parentCandidates.Count > 1)
                return CreateAmbiguous(import, sourceModule, parentName, parentCandidates, []);

            if (parentCandidates.Count == 0)
                return CreateUnresolved(import, sourceModule, parentName, index.IsComplete);

            if (parentCandidates[0].Kind == PythonModuleCandidate.CandidateKind.Module)
                return CreateUnavailable(import, sourceModule, parentName);

            if (!index.IsComplete)
                return CreateUnavailable(import, sourceModule, parentName);
        }

        return null;
    }

    private static string? ResolveFromModuleName(
        PythonImportFact import,
        string sourceModule,
        PythonModuleIndex index)
    {
        if (import.RelativeLevel == 0)
            return string.IsNullOrWhiteSpace(import.Module) ? null : import.Module;

        if (import.RelativeLevel < 0)
            return null;

        var sourceLocations = index.FindCandidates(sourceModule)
            .SelectMany(candidate => candidate.Locations)
            .Where(location => location.SourceFilePath is not null
                && PathComparer.Equals(location.SourceFilePath, Path.GetFullPath(import.SourceFilePath)))
            .ToArray();

        var isPackageInitializer = sourceLocations.Any(location => location.IsPackageInitializer);
        var packageName = isPackageInitializer
            ? sourceModule
            : sourceModule.LastIndexOf('.') >= 0
                ? sourceModule[..sourceModule.LastIndexOf('.')]
                : string.Empty;

        if (packageName.Length == 0)
            return null;

        var segments = packageName.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var parentCount = import.RelativeLevel - 1;
        if (parentCount >= segments.Length)
            return null;

        var baseSegments = segments.Take(segments.Length - parentCount).ToList();
        if (!string.IsNullOrWhiteSpace(import.Module))
            baseSegments.AddRange(import.Module.Split('.', StringSplitOptions.RemoveEmptyEntries));

        return baseSegments.Count == 0 ? null : string.Join('.', baseSegments);
    }

    private static PythonImportResolution CreateResolved(
        PythonImportFact import,
        string sourceModule,
        string targetModuleName,
        IReadOnlyList<PythonModuleCandidate> modules,
        IReadOnlyList<PythonDeclarationFact> declarations) =>
        new()
        {
            Import = import,
            SourceModuleName = sourceModule,
            TargetModuleName = targetModuleName,
            Status = SemanticResolutionStatus.Resolved,
            EvidenceStatus = SemanticEvidenceResolutionStatus.Resolved,
            TargetModules = modules,
            TargetDeclarations = declarations
        };

    private static PythonImportResolution CreateAmbiguous(
        PythonImportFact import,
        string sourceModule,
        string? targetModuleName,
        IReadOnlyList<PythonModuleCandidate> modules,
        IReadOnlyList<PythonDeclarationFact> declarations) =>
        new()
        {
            Import = import,
            SourceModuleName = sourceModule,
            TargetModuleName = targetModuleName,
            Status = SemanticResolutionStatus.Ambiguous,
            EvidenceStatus = SemanticEvidenceResolutionStatus.Ambiguous,
            TargetModules = modules,
            TargetDeclarations = declarations,
            UnresolvedTarget = targetModuleName
        };

    private static PythonImportResolution CreateUnresolved(
        PythonImportFact import,
        string sourceModule,
        string? target,
        bool absenceIsConclusive) =>
        new()
        {
            Import = import,
            SourceModuleName = sourceModule,
            Status = SemanticResolutionStatus.Unresolved,
            EvidenceStatus = absenceIsConclusive
                ? SemanticEvidenceResolutionStatus.Observed
                : SemanticEvidenceResolutionStatus.Unavailable,
            UnresolvedTarget = target
        };

    private static PythonImportResolution CreateUnavailable(
        PythonImportFact import,
        string? sourceModule,
        string? target = null) =>
        new()
        {
            Import = import,
            SourceModuleName = sourceModule,
            Status = SemanticResolutionStatus.Unresolved,
            EvidenceStatus = SemanticEvidenceResolutionStatus.Unavailable,
            UnresolvedTarget = target
        };

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
}
