using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Analysis.Classification;

/// <summary>
/// Classifies language-level code containers into logical architectural
/// components using explicit mappings first and conservative conventions second.
/// </summary>
public static class ArchitecturalComponentClassifier
{
    private const double ExplicitMappingConfidence = 1.0;
    private const double ConventionConfidence = 0.85;

    private static readonly string[] ConventionalRoles =
    [
        "api",
        "application",
        "business",
        "services",
        "client",
        "consumer",
        "contracts",
        "domain",
        "infrastructure",
        "library",
        "presentation",
        "shared",
        "tests"
    ];

    public static void Classify(
        ProjectArchitectureContext context,
        ArchitectureMapConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(context);

        configuration ??= new ArchitectureMapConfiguration();

        context.ArchitecturalComponents.Clear();
        context.ArchitecturalComponentMemberships.Clear();

        var symbolIndex = context.SemanticSymbolIndex
            ?? SemanticSymbolIndex.Create(context.SemanticAnalysisRuns);
        context.SemanticSymbolIndex = symbolIndex;
        context.ClassificationEvidenceRegistry = ArchitecturalClassificationEvidenceRegistry.Create(
            symbolIndex,
            context.ArchitectureComponents);

        var diagnostics = context.ArchitectureClassificationDiagnostics
            .Where(diagnostic => diagnostic.Code.StartsWith("ModuleLayer", StringComparison.Ordinal))
            .ToList();
        context.ArchitectureClassificationDiagnostics.Clear();
        var mappings = ValidateConfiguration(configuration, diagnostics);
        var matchedMappingIds = new HashSet<string>(StringComparer.Ordinal);
        var componentMembers = new Dictionary<string, List<ArchitectureComponentContext>>(StringComparer.Ordinal);
        var componentMetadata = new Dictionary<string, (string Name, string? Role, string? Description)>(StringComparer.Ordinal);

        foreach (var codeComponent in context.ArchitectureComponents
                     .OrderBy(component => component.BuildModulePath, PathComparer)
                     .ThenBy(component => component.Language, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(component => component.QualifiedName, StringComparer.Ordinal))
        {
            var explicitMatch = FindExplicitMatch(codeComponent, context.RootPath, mappings);

            if (explicitMatch.IsAmbiguous)
            {
                foreach (var mapping in explicitMatch.Candidates)
                    matchedMappingIds.Add(mapping.Id);

                diagnostics.Add(new ArchitectureClassificationDiagnostic
                {
                    Code = "ArchitectureMapAmbiguousMatch",
                    Severity = "Warning",
                    Message = $"Code container '{codeComponent.QualifiedName}' matches multiple equally specific mappings with conflicting logical component targets.",
                    CodeComponentId = codeComponent.Id,
                    Language = codeComponent.Language,
                    ModulePath = codeComponent.BuildModulePath,
                    AffectsCoverage = true
                });

                context.ArchitecturalComponentMemberships.Add(CreateUnclassifiedMembership(
                    context,
                    codeComponent,
                    "Conflicting explicit mappings prevent a deterministic classification."));
                continue;
            }

            if (explicitMatch.Mapping is not null)
            {
                var mapping = explicitMatch.Mapping;
                matchedMappingIds.Add(mapping.Id);
                AddMembership(
                    context,
                    componentMembers,
                    componentMetadata,
                    codeComponent,
                    mapping.ComponentId,
                    mapping.ComponentName,
                    mapping.ComponentRole,
                    mapping.Description,
                    ArchitectureClassificationSource.ExplicitMapping,
                    ExplicitMappingConfidence,
                    mapping.Id,
                    mapping.Value,
                    $"Explicit {mapping.MatchKind} mapping '{mapping.Id}' matched '{mapping.Value}'.");
                continue;
            }

            var declaredModuleResponsibility = ResolveDeclaredModuleResponsibility(codeComponent, context);
            if (declaredModuleResponsibility.IsAmbiguous)
            {
                diagnostics.Add(new ArchitectureClassificationDiagnostic
                {
                    Code = "ArchitectureClassificationConflictingModuleRoles",
                    Severity = "Warning",
                    Message = $"Code container '{codeComponent.QualifiedName}' belongs to a build module with conflicting test responsibilities.",
                    CodeComponentId = codeComponent.Id,
                    Language = codeComponent.Language,
                    ModulePath = codeComponent.BuildModulePath,
                    AffectsCoverage = true
                });

                context.ArchitecturalComponentMemberships.Add(CreateUnclassifiedMembership(
                    context,
                    codeComponent,
                    "Conflicting Test and TestSupport module metadata prevents a deterministic classification."));
                continue;
            }

            if (declaredModuleResponsibility.Role is not null)
            {
                var moduleRole = declaredModuleResponsibility.Role;
                var moduleRoleId = CreateConventionComponentId(
                    codeComponent,
                    context.RootPath,
                    moduleRole.ToLowerInvariant());
                var moduleRoleName = moduleRole == "Tests" ? "Tests" : "Test Support";
                AddMembership(
                    context,
                    componentMembers,
                    componentMetadata,
                    codeComponent,
                    moduleRoleId,
                    moduleRoleName,
                    moduleRole,
                    null,
                    ArchitectureClassificationSource.ModuleMetadata,
                    ConventionConfidence,
                    $"module-role:{moduleRole.ToLowerInvariant()}",
                    declaredModuleResponsibility.MatchedIdentity,
                    $"The owning build module declares the language-neutral '{moduleRole}' responsibility.");
                continue;
            }


            if (IsCSharpProject(codeComponent))
            {
                var csharpEvidence = CSharpArchitecturalEvidenceAggregator.Aggregate(context, codeComponent);
                var primaryResponsibility = CSharpPrimaryResponsibilityClassifier.Infer(csharpEvidence);

                if (primaryResponsibility is not null)
                {
                    var responsibility = primaryResponsibility.Value;
                    var componentId = CreateConventionComponentId(
                        codeComponent,
                        context.RootPath,
                        responsibility.ToLowerInvariant());

                    AddMembership(
                        context,
                        componentMembers,
                        componentMetadata,
                        codeComponent,
                        componentId,
                        responsibility,
                        responsibility,
                        null,
                        ArchitectureClassificationSource.Evidence,
                        primaryResponsibility.Confidence,
                        primaryResponsibility.RuleId,
                        csharpEvidence.ProjectPath,
                        primaryResponsibility.Explanation,
                        primaryResponsibility);
                    continue;
                }

                if (CSharpPrimaryResponsibilityClassifier.HasConflictingPrimaryEvidence(csharpEvidence))
                {
                    diagnostics.Add(new ArchitectureClassificationDiagnostic
                    {
                        Code = "ArchitectureClassificationConflictingPrimaryResponsibilities",
                        Severity = "Warning",
                        Message = $"C# project '{codeComponent.QualifiedName}' has resolved evidence for conflicting primary responsibilities.",
                        CodeComponentId = codeComponent.Id,
                        Language = codeComponent.Language,
                        ModulePath = codeComponent.BuildModulePath,
                        AffectsCoverage = true
                    });
                }
                else if (csharpEvidence.ProjectOwnershipStatus != CSharpProjectOwnershipStatus.Resolved)
                {
                    diagnostics.Add(new ArchitectureClassificationDiagnostic
                    {
                        Code = "ArchitectureClassificationProjectOwnershipUnavailable",
                        Severity = "Warning",
                        Message = $"C# project '{codeComponent.QualifiedName}' cannot be joined to exactly one canonical .NET project configuration.",
                        CodeComponentId = codeComponent.Id,
                        Language = codeComponent.Language,
                        ModulePath = codeComponent.BuildModulePath,
                        AffectsCoverage = true
                    });
                }
                else if (!csharpEvidence.SemanticCoverageComplete)
                {
                    diagnostics.Add(new ArchitectureClassificationDiagnostic
                    {
                        Code = "ArchitectureClassificationSemanticCoverageIncomplete",
                        Severity = "Warning",
                        Message = $"C# project '{codeComponent.QualifiedName}' has incomplete semantic coverage; observed evidence cannot establish a primary responsibility.",
                        CodeComponentId = codeComponent.Id,
                        Language = codeComponent.Language,
                        ModulePath = codeComponent.BuildModulePath,
                        AffectsCoverage = true
                    });
                }

                context.ArchitecturalComponentMemberships.Add(CreateUnclassifiedMembership(
                    context,
                    codeComponent,
                    "No authoritative C# primary-responsibility evidence was established."));
                continue;
            }

            var isCSharp = codeComponent.Language.Equals("C#", StringComparison.OrdinalIgnoreCase);
            var taxonomyIdentities = isCSharp
                ? new[] { codeComponent.QualifiedName, codeComponent.Name }
                : new[] { codeComponent.QualifiedName, codeComponent.Name, codeComponent.BuildModuleName };
            var taxonomyInference = ArchitecturalRoleTaxonomy.Infer(
                codeComponent.Language,
                taxonomyIdentities);

            if (taxonomyInference.IsApplicable)
            {
                if (taxonomyInference.IsAmbiguous)
                {
                    diagnostics.Add(new ArchitectureClassificationDiagnostic
                    {
                        Code = "ArchitectureClassificationConflictingConventions",
                        Severity = "Warning",
                        Message = $"Code container '{codeComponent.QualifiedName}' contains conflicting canonical taxonomy signals that cannot be resolved by heuristic module-layer evidence.",
                        CodeComponentId = codeComponent.Id,
                        Language = codeComponent.Language,
                        ModulePath = codeComponent.BuildModulePath,
                        AffectsCoverage = true
                    });

                    context.ArchitecturalComponentMemberships.Add(CreateUnclassifiedMembership(
                        context,
                        codeComponent,
                        "Conflicting taxonomy signals remain unresolved; an explicit architecture mapping or stronger semantic evidence is required."));
                    continue;
                }

                var taxonomyRole = taxonomyInference.Role!;
                var taxonomyComponentId = CreateConventionComponentId(
                    codeComponent,
                    context.RootPath,
                    taxonomyRole.ToLowerInvariant());
                AddMembership(
                    context,
                    componentMembers,
                    componentMetadata,
                    codeComponent,
                    taxonomyComponentId,
                    taxonomyRole,
                    taxonomyRole,
                    null,
                    ArchitectureClassificationSource.Convention,
                    ConventionConfidence,
                    $"taxonomy:{codeComponent.Language.ToLowerInvariant()}:{taxonomyRole.ToLowerInvariant()}",
                    codeComponent.QualifiedName,
                    $"The {codeComponent.Language} code-container identity maps to canonical role '{taxonomyRole}'.");
                continue;
            }

            if (IsJavaPackage(codeComponent))
            {
                var packageInference = InferJavaPackageResponsibility(codeComponent);
                if (packageInference.IsAmbiguous)
                {
                    diagnostics.Add(new ArchitectureClassificationDiagnostic
                    {
                        Code = "ArchitectureClassificationConflictingConventions",
                        Severity = "Warning",
                        Message = $"Java package '{codeComponent.QualifiedName}' contains conflicting responsibility signals.",
                        CodeComponentId = codeComponent.Id,
                        Language = codeComponent.Language,
                        ModulePath = codeComponent.BuildModulePath,
                        AffectsCoverage = true
                    });

                    context.ArchitecturalComponentMemberships.Add(CreateUnclassifiedMembership(
                        context,
                        codeComponent,
                        "Conflicting Java package responsibility signals require an explicit architecture mapping."));
                    continue;
                }

                if (packageInference.Role is not null)
                {
                    var componentId = CreateJavaPackageConventionComponentId(codeComponent, context.RootPath);
                    AddMembership(
                        context,
                        componentMembers,
                        componentMetadata,
                        codeComponent,
                        componentId,
                        codeComponent.QualifiedName,
                        packageInference.Role,
                        null,
                        ArchitectureClassificationSource.Convention,
                        ConventionConfidence,
                        $"java-package-responsibility:{packageInference.Role.ToLowerInvariant()}",
                        codeComponent.QualifiedName,
                        $"Java package '{codeComponent.QualifiedName}' was classified as {packageInference.Role} from exact package segments.");
                    continue;
                }

                context.ArchitecturalComponentMemberships.Add(CreateUnclassifiedMembership(
                    context,
                    codeComponent,
                    "No reliable responsibility convention was found in the Java package identity."));

                diagnostics.Add(new ArchitectureClassificationDiagnostic
                {
                    Code = "ArchitectureCodeContainerUnclassified",
                    Severity = "Information",
                    Message = $"Java package '{codeComponent.QualifiedName}' has no reliable responsibility classification.",
                    CodeComponentId = codeComponent.Id,
                    Language = codeComponent.Language,
                    ModulePath = codeComponent.BuildModulePath,
                    AffectsCoverage = true
                });
                continue;
            }

            var inference = InferConvention(codeComponent, context);
            if (inference.Ambiguous)
            {
                diagnostics.Add(new ArchitectureClassificationDiagnostic
                {
                    Code = "ArchitectureClassificationConflictingConventions",
                    Severity = "Warning",
                    Message = $"Code container '{codeComponent.QualifiedName}' contains conflicting architectural convention signals.",
                    CodeComponentId = codeComponent.Id,
                    Language = codeComponent.Language,
                    ModulePath = codeComponent.BuildModulePath,
                    AffectsCoverage = true
                });

                context.ArchitecturalComponentMemberships.Add(CreateUnclassifiedMembership(
                    context,
                    codeComponent,
                    "Conflicting convention signals require an explicit architecture mapping."));
                continue;
            }

            if (inference.Role is not null)
            {
                var componentId = CreateConventionComponentId(
                    codeComponent,
                    context.RootPath,
                    inference.Role);
                var componentName = ToDisplayName(inference.Role);
                AddMembership(
                    context,
                    componentMembers,
                    componentMetadata,
                    codeComponent,
                    componentId,
                    componentName,
                    componentName,
                    null,
                    ArchitectureClassificationSource.Convention,
                    ConventionConfidence,
                    null,
                    inference.Role,
                    $"The code-container identity contains the exact architectural segment '{inference.Role}'.");
                continue;
            }

            context.ArchitecturalComponentMemberships.Add(CreateUnclassifiedMembership(
                context,
                codeComponent,
                "No explicit mapping or sufficiently strong architectural convention was found."));

            diagnostics.Add(new ArchitectureClassificationDiagnostic
            {
                Code = "ArchitectureCodeContainerUnclassified",
                Severity = "Information",
                Message = $"Code container '{codeComponent.QualifiedName}' has no reliable logical architectural classification.",
                CodeComponentId = codeComponent.Id,
                Language = codeComponent.Language,
                ModulePath = codeComponent.BuildModulePath,
                AffectsCoverage = true
            });
        }

        foreach (var mapping in mappings.Where(mapping => !matchedMappingIds.Contains(mapping.Id)))
        {
            diagnostics.Add(new ArchitectureClassificationDiagnostic
            {
                Code = "ArchitectureMapMappingUnmatched",
                Severity = "Warning",
                Message = $"Architecture mapping '{mapping.Id}' did not match any discovered code container.",
                MappingId = mapping.Id,
                Language = mapping.Language,
                ModulePath = mapping.ModulePath,
                AffectsCoverage = true
            });
        }

        foreach (var pair in componentMembers.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var members = pair.Value;
            var metadata = componentMetadata[pair.Key];

            context.ArchitecturalComponents.Add(new ArchitecturalComponentContext
            {
                Id = pair.Key,
                Name = metadata.Name,
                Role = metadata.Role,
                Description = metadata.Description,
                CodeContainerCount = members.Count,
                ClassificationConfidence = ArchitecturalComponentConfidenceSummary.Create(
                    context.ArchitecturalComponentMemberships.Where(
                        membership => string.Equals(
                            membership.ArchitecturalComponentId,
                            pair.Key,
                            StringComparison.Ordinal))),
                ProductionSymbolCount = members.Sum(component => component.ProductionSymbolCount),
                TestSymbolCount = members.Sum(component => component.TestSymbolCount)
            });
        }

        context.ArchitecturalComponentMemberships = context.ArchitecturalComponentMemberships
            .OrderBy(membership => membership.CodeComponentId, StringComparer.Ordinal)
            .ToList();
        context.ArchitectureClassificationDiagnostics = diagnostics
            .OrderBy(diagnostic => diagnostic.Code, StringComparer.Ordinal)
            .ThenBy(diagnostic => diagnostic.CodeComponentId, StringComparer.Ordinal)
            .ThenBy(diagnostic => diagnostic.MappingId, StringComparer.Ordinal)
            .ToList();
    }

    private static List<ArchitectureComponentMapping> ValidateConfiguration(
        ArchitectureMapConfiguration configuration,
        ICollection<ArchitectureClassificationDiagnostic> diagnostics)
    {
        if (configuration.SchemaVersion != ArchitectureMapConfiguration.CurrentSchemaVersion)
        {
            diagnostics.Add(new ArchitectureClassificationDiagnostic
            {
                Code = "ArchitectureMapUnsupportedSchema",
                Severity = "Warning",
                Message = $"Architecture map schema version {configuration.SchemaVersion} is not supported.",
                AffectsCoverage = true
            });
            return [];
        }

        var validMappings = new List<ArchitectureComponentMapping>();
        var seenIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var mapping in configuration.Mappings ?? [])
        {
            if (string.IsNullOrWhiteSpace(mapping.Id)
                || string.IsNullOrWhiteSpace(mapping.ComponentId)
                || string.IsNullOrWhiteSpace(mapping.ComponentName)
                || string.IsNullOrWhiteSpace(mapping.Value)
                || !Enum.IsDefined(mapping.MatchKind))
            {
                diagnostics.Add(new ArchitectureClassificationDiagnostic
                {
                    Code = "ArchitectureMapInvalidMapping",
                    Severity = "Warning",
                    Message = "An architecture mapping is missing a required field or uses an unsupported match kind.",
                    MappingId = mapping.Id,
                    AffectsCoverage = true
                });
                continue;
            }

            if (!seenIds.Add(mapping.Id))
            {
                diagnostics.Add(new ArchitectureClassificationDiagnostic
                {
                    Code = "ArchitectureMapDuplicateMappingId",
                    Severity = "Warning",
                    Message = $"Architecture mapping identifier '{mapping.Id}' is duplicated.",
                    MappingId = mapping.Id,
                    AffectsCoverage = true
                });
                continue;
            }

            validMappings.Add(mapping);
        }

        var conflictingComponentIds = validMappings
            .GroupBy(mapping => mapping.ComponentId, StringComparer.Ordinal)
            .Where(group => group
                .Select(mapping => $"{mapping.ComponentName}\u001f{mapping.ComponentRole}")
                .Distinct(StringComparer.Ordinal)
                .Count() > 1)
            .Select(group => group.Key)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var componentId in conflictingComponentIds.OrderBy(value => value, StringComparer.Ordinal))
        {
            diagnostics.Add(new ArchitectureClassificationDiagnostic
            {
                Code = "ArchitectureMapComponentMetadataConflict",
                Severity = "Warning",
                Message = $"Mappings for logical component '{componentId}' disagree on component name or role. All mappings for this component were ignored.",
                MappingId = componentId,
                AffectsCoverage = true
            });
        }

        return validMappings
            .Where(mapping => !conflictingComponentIds.Contains(mapping.ComponentId))
            .OrderBy(mapping => mapping.Id, StringComparer.Ordinal)
            .ToList();
    }

    private static ExplicitMatch FindExplicitMatch(
        ArchitectureComponentContext component,
        string projectRoot,
        IReadOnlyCollection<ArchitectureComponentMapping> mappings)
    {
        var candidates = mappings
            .Where(mapping => ScopeMatches(mapping, component, projectRoot))
            .Where(mapping => MappingMatches(mapping, component, projectRoot))
            .Select(mapping => new MappingCandidate(
                mapping,
                mapping.MatchKind switch
                {
                    ArchitectureMappingMatchKind.Exact => 0,
                    ArchitectureMappingMatchKind.Prefix => 1,
                    ArchitectureMappingMatchKind.Module => 2,
                    _ => int.MaxValue
                },
                mapping.MatchKind == ArchitectureMappingMatchKind.Prefix
                    ? mapping.Value.Length
                    : 0))
            .OrderBy(candidate => candidate.Precedence)
            .ThenByDescending(candidate => candidate.Specificity)
            .ThenBy(candidate => candidate.Mapping.Id, StringComparer.Ordinal)
            .ToArray();

        if (candidates.Length == 0)
            return ExplicitMatch.None;

        var best = candidates[0];
        var equallySpecific = candidates
            .Where(candidate => candidate.Precedence == best.Precedence
                && candidate.Specificity == best.Specificity)
            .Select(candidate => candidate.Mapping)
            .ToArray();

        var conflictingTargets = equallySpecific
            .Select(mapping => $"{mapping.ComponentId}\u001f{mapping.ComponentName}\u001f{mapping.ComponentRole}")
            .Distinct(StringComparer.Ordinal)
            .Count() > 1;

        return conflictingTargets
            ? new ExplicitMatch(null, true, equallySpecific)
            : new ExplicitMatch(equallySpecific[0], false, equallySpecific);
    }

    private static bool ScopeMatches(
        ArchitectureComponentMapping mapping,
        ArchitectureComponentContext component,
        string projectRoot)
    {
        if (!string.IsNullOrWhiteSpace(mapping.Language)
            && !mapping.Language.Equals(component.Language, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(mapping.ModuleName)
            && !mapping.ModuleName.Equals(component.BuildModuleName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return string.IsNullOrWhiteSpace(mapping.ModulePath)
            || PathsEqual(mapping.ModulePath, component.BuildModulePath, projectRoot);
    }

    private static bool MappingMatches(
        ArchitectureComponentMapping mapping,
        ArchitectureComponentContext component,
        string projectRoot) =>
        mapping.MatchKind switch
        {
            ArchitectureMappingMatchKind.Exact =>
                mapping.Value.Equals(component.QualifiedName, StringComparison.OrdinalIgnoreCase),

            ArchitectureMappingMatchKind.Prefix =>
                IsSegmentPrefix(mapping.Value, component.QualifiedName),

            ArchitectureMappingMatchKind.Module =>
                mapping.Value.Equals(component.BuildModuleName, StringComparison.OrdinalIgnoreCase)
                || PathsEqual(mapping.Value, component.BuildModulePath, projectRoot),

            _ => false
        };

    private static bool IsSegmentPrefix(string prefix, string value)
    {
        if (prefix.Equals(value, StringComparison.OrdinalIgnoreCase))
            return true;

        if (!value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            || value.Length <= prefix.Length)
        {
            return false;
        }

        return value[prefix.Length] is '.' or '/' or '\\';
    }

    private static bool PathsEqual(string left, string right, string projectRoot)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
            return false;

        try
        {
            var root = Path.GetFullPath(projectRoot);
            var leftPath = Path.GetFullPath(left, root);
            var rightPath = Path.GetFullPath(right, root);
            return string.Equals(
                Path.TrimEndingDirectorySeparator(leftPath),
                Path.TrimEndingDirectorySeparator(rightPath),
                PathComparison);
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (NotSupportedException)
        {
            return false;
        }
    }

    private static bool IsJavaPackage(ArchitectureComponentContext component) =>
        component.Language.Equals("Java", StringComparison.OrdinalIgnoreCase)
        && component.ComponentKind.Equals("Package", StringComparison.OrdinalIgnoreCase);

    private static JavaPackageInference InferJavaPackageResponsibility(
        ArchitectureComponentContext component)
    {
        var segments = component.QualifiedName
            .Split('.', StringSplitOptions.RemoveEmptyEntries)
            .Select(segment => segment.Trim().ToLowerInvariant())
            .Where(segment => segment.Length > 0)
            .ToHashSet(StringComparer.Ordinal);

        if (segments.Count == 0)
            return JavaPackageInference.Unclassified;

        var hasDomainContext = ContainsAny(
            segments, "domain", "aggregates", "valueobjects", "rules", "specifications", "events");
        var hasInfrastructureContext = ContainsAny(
            segments, "infrastructure", "persistence", "database", "repositories",
            "repository", "orm", "messaging", "clients", "client", "integrations", "integration");
        var hasContractsSignal = ContainsAny(
            segments, "contracts", "contract", "dto", "dtos", "requests", "request",
            "responses", "response", "commands", "command", "queries", "query");
        var hasApiClientContext = ContainsAny(segments, "clients", "client");
        var hasPresentationContext = ContainsAny(
            segments, "presentation", "rest", "graphql", "controllers",
            "controller", "frontend", "ui", "views", "view", "endpoints", "endpoint")
            || (segments.Contains("api") && !hasContractsSignal && !hasApiClientContext);
        var hasBusinessSignal = ContainsAny(
            segments, "business", "application", "usecases", "usecase",
            "handlers", "handler", "workflows", "workflow");
        var hasServiceSignal = ContainsAny(
            segments, "services", "service", "processors", "processor",
            "workers", "worker", "jobs", "job");
        if (hasDomainContext
            && (hasInfrastructureContext || hasPresentationContext || hasBusinessSignal))
        {
            return JavaPackageInference.Ambiguous;
        }

        if (hasInfrastructureContext && hasPresentationContext)
            return JavaPackageInference.Ambiguous;

        if (hasInfrastructureContext)
            return new JavaPackageInference("Infrastructure", false);

        if (hasPresentationContext)
            return new JavaPackageInference("Presentation", false);

        if (hasDomainContext)
            return new JavaPackageInference("Domain", false);

        if (hasContractsSignal)
            return new JavaPackageInference("Contracts", false);

        if (hasBusinessSignal)
            return new JavaPackageInference("Business", false);

        if (hasServiceSignal)
            return new JavaPackageInference("Services", false);

        return JavaPackageInference.Unclassified;
    }

    private static bool ContainsAny(IReadOnlySet<string> segments, params string[] candidates) =>
        candidates.Any(segments.Contains);

    private static string CreateJavaPackageConventionComponentId(
        ArchitectureComponentContext component,
        string projectRoot)
    {
        var moduleIdentity = ResolveModuleIdentity(component, projectRoot);
        var normalizedModulePath = moduleIdentity.Replace('\\', '/');
        var normalizedModuleIdentity = Uri.EscapeDataString(
            OperatingSystem.IsWindows()
                ? normalizedModulePath.ToLowerInvariant()
                : normalizedModulePath);
        var packageIdentity = Uri.EscapeDataString(component.QualifiedName);

        return $"convention:{normalizedModuleIdentity}:java-package:{packageIdentity}";
    }

    private static string ResolveModuleIdentity(
        ArchitectureComponentContext component,
        string projectRoot)
    {
        var moduleIdentity = component.BuildModuleName;

        if (!string.IsNullOrWhiteSpace(component.BuildModulePath)
            && !string.IsNullOrWhiteSpace(projectRoot))
        {
            try
            {
                var rootPath = Path.GetFullPath(projectRoot);
                var modulePath = Path.GetFullPath(component.BuildModulePath, rootPath);
                var relativePath = Path.GetRelativePath(rootPath, modulePath);
                var parentPrefix = $"..{Path.DirectorySeparatorChar}";

                if (!relativePath.Equals(".", StringComparison.Ordinal)
                    && !relativePath.Equals("..", StringComparison.Ordinal)
                    && !relativePath.StartsWith(parentPrefix, PathComparison))
                {
                    moduleIdentity = relativePath;
                }
            }
            catch (ArgumentException)
            {
                // Fall back to the stable discovered module name.
            }
            catch (NotSupportedException)
            {
                // Fall back to the stable discovered module name.
            }
        }

        return string.IsNullOrWhiteSpace(moduleIdentity) ? "root" : moduleIdentity;
    }

    private static ConventionInference InferConvention(
        ArchitectureComponentContext component,
        ProjectArchitectureContext context)
    {
        var isCSharp = component.Language.Equals("C#", StringComparison.OrdinalIgnoreCase);
        var identities = isCSharp
            ? new[] { component.QualifiedName, component.Name }
            : new[] { component.QualifiedName, component.Name, component.BuildModuleName };
        var tokens = identities
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .SelectMany(value => value.Split(
                ['.', '/', '\\', '-', '_'],
                StringSplitOptions.RemoveEmptyEntries))
            .Select(value => value.Trim().ToLowerInvariant())
            .Where(value => ConventionalRoles.Contains(value, StringComparer.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(value => value, StringComparer.Ordinal)
            .ToArray();

        // C# project layers are heuristic projections of project names and
        // source folders. They are contextual observations, not responsibility
        // authority; C# classification is derived from semantic identity only.
        var moduleLayer = isCSharp ? null : ResolveModuleLayer(component, context).Role;

        if (tokens.Length > 1 && moduleLayer is not null && tokens.Contains(moduleLayer, StringComparer.Ordinal))
            return new ConventionInference(moduleLayer, false);

        if (tokens.Length > 0)
            return tokens.Length == 1
                ? new ConventionInference(tokens[0], false)
                : new ConventionInference(null, true);

        return moduleLayer is null
            ? new ConventionInference(null, false)
            : new ConventionInference(moduleLayer, false);
    }

    private static ModuleResponsibilityInference ResolveDeclaredModuleResponsibility(
        ArchitectureComponentContext component,
        ProjectArchitectureContext context)
    {
        if (string.IsNullOrWhiteSpace(component.BuildModulePath))
            return ModuleResponsibilityInference.None;

        var matchingModules = context.Modules
            .Where(module => !string.IsNullOrWhiteSpace(module.Path)
                && PathsEqual(module.Path, component.BuildModulePath, context.RootPath))
            .OrderBy(module => module.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (component.Language.Equals("C#", StringComparison.OrdinalIgnoreCase)
            || component.Language.Equals("CSharp", StringComparison.OrdinalIgnoreCase))
        {
            // Directory ownership is insufficient for C#: project metadata must
            // identify the exact canonical project-file identity.
            if (matchingModules.Length != 1)
                return ModuleResponsibilityInference.None;

            var canonicalProjects = context.DotNetProjectConfigurations.Projects
                .Where(project => PathsEqual(
                    project.ProjectDirectory,
                    component.BuildModulePath,
                    context.RootPath))
                .Take(2)
                .ToArray();

            if (canonicalProjects.Length != 1)
                return ModuleResponsibilityInference.None;

            var canonicalProjectPath = canonicalProjects[0].ProjectPath;
            var declaredProjectFile = matchingModules[0].ProjectFile;
            var moduleProjectPaths = matchingModules[0].ProjectFiles
                .Concat(string.IsNullOrWhiteSpace(declaredProjectFile)
                    ? Array.Empty<string>()
                    : [declaredProjectFile])
                .Where(path => !string.IsNullOrWhiteSpace(path));

            if (!moduleProjectPaths.Any(path => PathsEqual(
                    path,
                    canonicalProjectPath,
                    context.RootPath)))
            {
                return ModuleResponsibilityInference.None;
            }
        }

        var responsibilities = new HashSet<string>(StringComparer.Ordinal);
        var matchedIdentities = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var module in matchingModules)
        {
            var moduleResponsibilities = new HashSet<string>(StringComparer.Ordinal);

            if (module.Roles.Contains(ProjectModuleRole.Test)
                || module.IsTestProject
                || module.ProjectKind.Equals("Test", StringComparison.OrdinalIgnoreCase))
            {
                moduleResponsibilities.Add("Tests");
            }

            if (module.Roles.Contains(ProjectModuleRole.TestSupport)
                || module.IsTestSupport
                || module.ProjectKind.Equals("TestSupport", StringComparison.OrdinalIgnoreCase))
            {
                moduleResponsibilities.Add("TestSupport");
            }

            if (moduleResponsibilities.Count > 1)
                return ModuleResponsibilityInference.Ambiguous;

            if (moduleResponsibilities.Count == 0)
                continue;

            responsibilities.Add(moduleResponsibilities.Single());
            matchedIdentities.Add(string.IsNullOrWhiteSpace(module.Name)
                ? module.Path
                : module.Name);
        }

        if (responsibilities.Count > 1)
            return ModuleResponsibilityInference.Ambiguous;

        return responsibilities.Count == 0
            ? ModuleResponsibilityInference.None
            : new ModuleResponsibilityInference(
                responsibilities.Single(),
                false,
                string.Join(", ", matchedIdentities));
    }

    private static (string? Role, double Confidence) ResolveModuleLayer(
        ArchitectureComponentContext component,
        ProjectArchitectureContext context)
    {
        if (string.IsNullOrWhiteSpace(component.BuildModulePath))
            return (null, 0);

        var module = context.Modules.FirstOrDefault(candidate =>
            !string.IsNullOrWhiteSpace(candidate.Path)
            && PathComparer.Equals(
                Path.GetFullPath(candidate.Path),
                Path.GetFullPath(component.BuildModulePath)));
        var layer = module?.Layers.FirstOrDefault();

        if (layer is null)
            return (null, 0);

        var role = layer.Name?.Trim().ToLowerInvariant();
        return role is not null && ConventionalRoles.Contains(role, StringComparer.Ordinal)
            ? (role, layer.Confidence)
            : (null, layer.Confidence);
    }

    private static bool IsCSharpProject(ArchitectureComponentContext component) =>
        (component.Language.Equals("C#", StringComparison.OrdinalIgnoreCase)
            || component.Language.Equals("CSharp", StringComparison.OrdinalIgnoreCase))
        && component.ComponentKind.Equals("Project", StringComparison.OrdinalIgnoreCase);

    private static void AddMembership(
        ProjectArchitectureContext context,
        IDictionary<string, List<ArchitectureComponentContext>> componentMembers,
        IDictionary<string, (string Name, string? Role, string? Description)> componentMetadata,
        ArchitectureComponentContext codeComponent,
        string componentId,
        string componentName,
        string? componentRole,
        string? description,
        ArchitectureClassificationSource source,
        double confidence,
        string? ruleId,
        string? matchedIdentity,
        string explanation,
        ArchitecturalClassificationClaim? primaryResponsibility = null)
    {
        if (!componentMembers.TryGetValue(componentId, out var members))
        {
            members = [];
            componentMembers.Add(componentId, members);
            componentMetadata.Add(componentId, (componentName, componentRole, description));
        }

        members.Add(codeComponent);
        context.ArchitecturalComponentMemberships.Add(new ArchitecturalComponentMembership
        {
            CodeComponentId = codeComponent.Id,
            ArchitecturalComponentId = componentId,
            ClassificationSource = source,
            Confidence = confidence,
            ClassificationRuleId = ruleId,
            MatchedIdentity = matchedIdentity,
            EvidenceIds = GetEvidenceIds(context, codeComponent.Id),
            Explanation = explanation,
            PrimaryResponsibility = primaryResponsibility
        });
    }

    private static ArchitecturalComponentMembership CreateUnclassifiedMembership(
        ProjectArchitectureContext context,
        ArchitectureComponentContext component,
        string explanation) =>
        new()
        {
            CodeComponentId = component.Id,
            ArchitecturalComponentId = null,
            ClassificationSource = ArchitectureClassificationSource.Unclassified,
            Confidence = 0,
            MatchedIdentity = component.QualifiedName,
            EvidenceIds = GetEvidenceIds(context, component.Id),
            Explanation = explanation
        };

    private static List<string> GetEvidenceIds(
        ProjectArchitectureContext context,
        string codeComponentId) =>
        context.ClassificationEvidenceRegistry?.ForCodeComponent(codeComponentId)
            .Select(evidence => evidence.EvidenceId)
            .ToList() ?? [];

    private static string CreateConventionComponentId(
        ArchitectureComponentContext component,
        string projectRoot,
        string role)
    {
        var identity = role is "tests" or "testsupport"
            ? Path.GetFullPath(projectRoot)
            : ResolveModuleIdentity(component, projectRoot);

        var normalizedIdentity = Uri.EscapeDataString(
            identity.Replace('\\', '/').ToLowerInvariant());

        return $"convention:{normalizedIdentity}:{role}";
    }

    private static string ToDisplayName(string role) =>
        role.Length == 0 ? role : char.ToUpperInvariant(role[0]) + role[1..];

    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

    private sealed record MappingCandidate(
        ArchitectureComponentMapping Mapping,
        int Precedence,
        int Specificity);

    private sealed record ExplicitMatch(
        ArchitectureComponentMapping? Mapping,
        bool IsAmbiguous,
        IReadOnlyCollection<ArchitectureComponentMapping> Candidates)
    {
        public static ExplicitMatch None { get; } = new(null, false, []);
    }

    private sealed record ModuleResponsibilityInference(
        string? Role,
        bool IsAmbiguous,
        string? MatchedIdentity)
    {
        public static ModuleResponsibilityInference None { get; } = new(null, false, null);

        public static ModuleResponsibilityInference Ambiguous { get; } = new(null, true, null);
    }

    private sealed record ConventionInference(string? Role, bool Ambiguous);

    private sealed record JavaPackageInference(string? Role, bool IsAmbiguous)
    {
        public static JavaPackageInference Unclassified { get; } = new(null, false);

        public static JavaPackageInference Ambiguous { get; } = new(null, true);
    }
}
