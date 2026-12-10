using Aegis.Shared.Architecture.Enums;

namespace Aegis.Shared.Architecture.Models;

/// <summary>
/// 🧭 Describes the inferred architectural, technological, and structural profile
/// of a project. Generated deterministically by Aegis before evaluation.
/// 
/// This context acts as the single source of truth for evaluators:
/// language rules, framework rules, architecture rules, and layer analysis.
/// </summary>
public sealed class ProjectArchitectureContext
{
    // ===============================================================
    // 🔖 Identity
    // ===============================================================

    public string ProjectName { get; set; } = string.Empty;

    public string RootPath { get; set; } = string.Empty;


    // ===============================================================
    // 🧩 Technology Detection
    // ===============================================================

    /// <summary>
    /// Primary detected language.
    /// Examples: C#, Java, Python, TypeScript.
    /// </summary>
    public string Language { get; set; } = "Unknown";


    /// <summary>
    /// Detected primary framework.
    /// Examples:
    /// .NET 9, Spring Boot, Angular, Django
    /// </summary>
    public string? Framework { get; set; }


    public string? TargetRuntime { get; set; }


    public ArchitectureBuildSystem BuildSystem { get; set; }
        = ArchitectureBuildSystem.Unknown;


    public List<string> DetectedFrameworks { get; set; } = new();

    /// <summary>
    /// Indicates whether frontend framework discovery completed without
    /// unreadable or malformed package manifests. A negative result means
    /// absence of frontend signals cannot establish rule inapplicability.
    /// </summary>
    public bool FrontendFrameworkDiscoveryComplete { get; set; }

    public List<string> DetectedDependencies { get; set; } = new();



    // ===============================================================
    // 🏗️ Structural Discovery
    // ===============================================================

    /// <summary>
    /// Build-system units discovered in the repository (for example .csproj,
    /// Maven modules, Gradle projects, npm workspaces, or Python distributions).
    /// These are build/deployment boundaries and are not assumed to be the
    /// primary architectural organisation unit for every language.
    /// </summary>
    public List<ProjectModuleContext> Modules { get; set; } = new();

    /// <summary>
    /// Canonical immutable .NET project configuration discovered for this
    /// architecture snapshot. Language-specific consumers must use this registry
    /// instead of independently interpreting project files.
    /// </summary>
    public DotNetProjectConfigurationRegistry DotNetProjectConfigurations { get; set; }
        = DotNetProjectConfigurationRegistry.Empty;

    /// <summary>Modules that belong to the production architecture.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<ProjectModuleContext> ProductionModules =>
        Modules.Where(module =>
            !module.IsTestProject
            && !module.IsTestSupport
            && !string.Equals(module.Type, "Test", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(module.Type, "TestSupport", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(module.ProjectKind, "Test", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(module.ProjectKind, "TestSupport", StringComparison.OrdinalIgnoreCase))
        .ToArray();

    /// <summary>Test projects retained for source analysis and evidence.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<ProjectModuleContext> TestModules =>
        Modules.Where(module =>
            module.IsTestProject
            || string.Equals(module.Type, "Test", StringComparison.OrdinalIgnoreCase)
            || string.Equals(module.ProjectKind, "Test", StringComparison.OrdinalIgnoreCase))
        .ToArray();

    /// <summary>Reusable test-support packages, distinct from test projects.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<ProjectModuleContext> TestSupportModules =>
        Modules.Where(module =>
            module.IsTestSupport
            || string.Equals(module.Type, "TestSupport", StringComparison.OrdinalIgnoreCase)
            || string.Equals(module.ProjectKind, "TestSupport", StringComparison.OrdinalIgnoreCase))
        .ToArray();


    /// <summary>
    /// Logical layers in the production architecture. Test projects and
    /// test-support modules retain their own Tests layer on ProjectModuleContext.
    /// </summary>
    public List<ProjectLayerContext> Layers { get; set; } = new();


    public string? EntryPointFile { get; set; }


    public bool IsMultiModule =>
        ProductionModules.Count > 1;



    // ===============================================================
    // 🧱 Architecture Detection
    // ===============================================================

    public string? ArchitectureStyle { get; set; }

    public string? DomainType { get; set; }

    public string? Nature { get; set; }


    /// <summary>
    /// Detected architectural patterns.
    /// Examples:
    /// CQRS
    /// Repository
    /// Mediator
    /// Clean Architecture
    /// MVC
    /// </summary>
    public List<string> PatternsDetected { get; set; } = new();



    /// <summary>
    /// Detected architecture boundaries.
    /// Generated by BoundaryDetector.
    /// Used by evaluators to validate allowed architectural relations.
    /// </summary>
    public List<ArchitectureBoundaryContext> Boundaries { get; set; } = new();



    /// <summary>
    /// Detected dependency relationships between components.
    /// Generated by DependencyDetector.
    /// Evaluators consume this graph instead of discovering dependencies.
    /// </summary>
    public List<ArchitectureDependencyContext> Dependencies { get; set; } = new();

    /// <summary>
    /// Language-level architectural components projected from semantic declarations.
    /// These are intentionally distinct from independently buildable project modules.
    /// </summary>
    public List<ArchitectureComponentContext> ArchitectureComponents { get; set; } = [];

    /// <summary>Components with production declarations; includes isolated packages.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<ArchitectureComponentContext> ProductionComponents =>
        ArchitectureComponents.Where(component => component.ProductionSymbolCount > 0).ToArray();

    /// <summary>Components containing test declarations.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<ArchitectureComponentContext> TestComponents =>
        ArchitectureComponents.Where(component => component.TestSymbolCount > 0).ToArray();

    /// <summary>
    /// Semantic dependencies between language-level architectural components.
    /// Build-module dependency edges remain in <see cref="Dependencies"/>.
    /// </summary>
    public List<ArchitectureComponentDependencyContext> ArchitectureComponentDependencies { get; set; } = [];

    /// <summary>
    /// Semantic relationships whose source and target are within the same
    /// language-level code container. Kept separate from the inter-container
    /// graph so existing graph consumers do not gain self-loop edges.
    /// </summary>
    public List<ArchitectureComponentDependencyContext> ArchitectureComponentInternalDependencies { get; set; } = [];

    /// <summary>
    /// Logical architectural components classified from language-level code containers.
    /// This projection is additive and does not replace the existing code-container model.
    /// </summary>
    public List<ArchitecturalComponentContext> ArchitecturalComponents { get; set; } = [];

    /// <summary>
    /// Classification decisions linking code containers to logical architecture.
    /// </summary>
    public List<ArchitecturalComponentMembership> ArchitecturalComponentMemberships { get; set; } = [];

    /// <summary>
    /// Semantic dependencies projected from language-level code containers onto
    /// logical architectural components. These are not build-module dependencies.
    /// </summary>
    public List<ArchitecturalComponentDependencyContext> ArchitecturalComponentDependencies { get; set; } = [];

    /// <summary>
    /// Diagnostics for semantic dependencies that could not be assigned to both
    /// ends of the logical architecture graph.
    /// </summary>
    public List<ArchitecturalDependencyProjectionDiagnostic> ArchitecturalDependencyProjectionDiagnostics { get; set; } = [];

    /// <summary>Strongly connected clusters in the language-level code-container graph.</summary>
    public List<ArchitectureDependencyCycleContext> ArchitectureComponentCycles { get; set; } = [];

    /// <summary>Strongly connected clusters in the logical architectural component graph.</summary>
    public List<ArchitectureDependencyCycleContext> ArchitecturalComponentCycles { get; set; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<ArchitecturalComponentDependencyContext> ProductionArchitecturalComponentDependencies =>
        ArchitecturalComponentDependencies
            .Where(dependency => dependency.Scope.Equals("Production", StringComparison.OrdinalIgnoreCase))
            .ToArray();

    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<ArchitecturalComponentDependencyContext> TestArchitecturalComponentDependencies =>
        ArchitecturalComponentDependencies
            .Where(dependency => dependency.Scope.Equals("Test", StringComparison.OrdinalIgnoreCase))
            .ToArray();

    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<ArchitecturalComponentDependencyContext> InternalArchitecturalComponentDependencies =>
        ArchitecturalComponentDependencies.Where(dependency => dependency.IsInternal).ToArray();


    /// <summary>
    /// Diagnostics describing missing, ambiguous, stale, or uncertain classifications.
    /// </summary>
    public List<ArchitectureClassificationDiagnostic> ArchitectureClassificationDiagnostics { get; set; } = [];

    /// <summary>Production-only semantic component dependencies.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<ArchitectureComponentDependencyContext> ProductionComponentDependencies =>
        ArchitectureComponentDependencies
            .Where(dependency => dependency.Scope.Equals("Production", StringComparison.OrdinalIgnoreCase))
            .ToArray();

    /// <summary>Test-only semantic component dependencies retained as separate evidence.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<ArchitectureComponentDependencyContext> TestComponentDependencies =>
        ArchitectureComponentDependencies
            .Where(dependency => dependency.Scope.Equals("Test", StringComparison.OrdinalIgnoreCase))
            .ToArray();

    /// <summary>Runtime integrations, distinct from compile-time/build dependency edges.</summary>
    public List<ArchitectureIntegrationContext> ApplicationIntegrations { get; set; } = [];

    /// <summary>
    /// Declared, resolved, or observed package/build dependencies. This inventory
    /// is separate from internal project-to-project architecture graph edges.
    /// </summary>
    public List<ArchitectureDependencyEvidence> DependencyEvidence { get; set; } = [];

    /// <summary>
    /// Framework and technology observations with project attribution and provenance.
    /// Existing string framework projections remain for compatibility.
    /// </summary>
    public List<FrameworkEvidence> FrameworkEvidence { get; set; } = [];

    /// <summary>
    /// Semantic-analysis attempts performed for this repository or its modules.
    /// An empty collection means no semantic run has been recorded; it does not
    /// imply that semantic analysis completed successfully.
    /// </summary>
    public List<SemanticAnalysisRun> SemanticAnalysisRuns { get; set; } = [];

    /// <summary>
    /// Snapshot-scoped, lossless index of relationship observations from the
    /// current semantic runs. Rebuilt by semantic relationship projection and
    /// excluded from serialization because the source records remain in
    /// <see cref="SemanticAnalysisRuns"/>.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public SemanticRelationshipEvidenceRegistry? RelationshipEvidenceRegistry { get; set; }

    /// <summary>
    /// Snapshot-scoped index of every semantic declaration occurrence. Rebuilt
    /// from <see cref="SemanticAnalysisRuns"/> and excluded from serialization;
    /// it preserves ambiguity and does not apply resolution eligibility policy.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public SemanticSymbolIndex? SemanticSymbolIndex { get; set; }

    /// <summary>Lossless classification evidence index derived from the current semantic declaration snapshot.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ArchitecturalClassificationEvidenceRegistry? ClassificationEvidenceRegistry { get; set; }

    /// <summary>
    /// Snapshot-scoped normalized view of native semantic relationship evidence.
    /// Derived from the relationship registry and symbol index; excluded from
    /// serialization because provider-native runs remain the source of truth.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public SemanticRelationshipNormalizationRegistry? SemanticRelationshipNormalizationRegistry { get; set; }

    /// <summary>Lossless server endpoint observations discovered for this project.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ServerApiEndpointDiscoveryRegistry? ServerApiEndpointDiscoveryRegistry { get; set; }

    /// <summary>Lossless outbound HTTP request observations; separate from server endpoint declarations.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ApiClientRequestDiscoveryRegistry? ApiClientRequestDiscoveryRegistry { get; set; }

    /// <summary>
    /// Derived static correlations between outbound requests and server endpoint candidates.
    /// These are not proof of runtime invocation or delivery.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ApiClientRequestEndpointMatchRegistry? ApiClientRequestEndpointMatchRegistry { get; set; }

    /// <summary>Source-level message publish/consume observations; not proof of delivery.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IntegrationEvidenceRegistry<MessageIntegrationEvidence>? MessageIntegrationEvidenceRegistry { get; set; }

    /// <summary>Source-level RPC call/endpoint observations; not proof of invocation.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IntegrationEvidenceRegistry<RpcIntegrationEvidence>? RpcIntegrationEvidenceRegistry { get; set; }

    /// <summary>Source-level data access and mapping observations; not proof of runtime I/O.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IntegrationEvidenceRegistry<DataAccessEvidence>? DataAccessEvidenceRegistry { get; set; }

    /// <summary>Cross-domain occurrence index over native integration evidence; source registries remain authoritative.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IntegrationEvidenceCatalog? IntegrationEvidenceCatalog { get; set; }

    /// <summary>Derived unified graph over existing architecture and integration evidence.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ArchitectureGraphProjection? ArchitectureGraphProjection { get; set; }


    /// <summary>
    /// Production-to-production relationships used to describe the deployed
    /// architecture. Test-project relationships are intentionally excluded.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<ArchitectureDependencyContext> ProductionDependencies =>
        Dependencies
            .Where(dependency =>
                string.Equals(
                    dependency.Scope,
                    "Production",
                    StringComparison.OrdinalIgnoreCase)
                && !IsTestScopedDependency(dependency))
            .ToArray();

    /// <summary>
    /// Relationships involving at least one test project or test-support module.
    /// These remain available for findings and the relationship ledger, but are
    /// not production architecture edges.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<ArchitectureDependencyContext> TestDependencies =>
        Dependencies
            .Where(dependency =>
                string.Equals(
                    dependency.Scope,
                    "Test",
                    StringComparison.OrdinalIgnoreCase)
                || IsTestScopedDependency(dependency))
            .ToArray();

    private bool IsTestScopedDependency(ArchitectureDependencyContext dependency) =>
        IsTestOrSupportModule(dependency.SourceProjectPath, dependency.Source)
        || IsTestOrSupportModule(dependency.TargetProjectPath, dependency.Target);

    private bool IsTestOrSupportModule(string projectPath, string moduleName)
    {
        ProjectModuleContext? module = null;

        if (!string.IsNullOrWhiteSpace(projectPath))
        {
            var normalizedPath = Path.GetFullPath(projectPath);
            var pathComparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

            module = Modules.FirstOrDefault(candidate =>
                !string.IsNullOrWhiteSpace(candidate.Path)
                && string.Equals(
                    Path.GetFullPath(candidate.Path),
                    normalizedPath,
                    pathComparison));
        }
        else
        {
            var matchingModules = Modules
                .Where(candidate => string.Equals(
                    candidate.Name,
                    moduleName,
                    StringComparison.OrdinalIgnoreCase))
                .Take(2)
                .ToArray();

            if (matchingModules.Length == 1)
                module = matchingModules[0];
        }

        return module is not null
            && (module.IsTestProject
                || module.IsTestSupport
                || string.Equals(module.Type, "Test", StringComparison.OrdinalIgnoreCase)
                || string.Equals(module.Type, "TestSupport", StringComparison.OrdinalIgnoreCase)
                || string.Equals(module.ProjectKind, "Test", StringComparison.OrdinalIgnoreCase)
                || string.Equals(module.ProjectKind, "TestSupport", StringComparison.OrdinalIgnoreCase));
    }



    // ===============================================================
    // 🧠 Detection Metadata
    // ===============================================================

    public double Confidence { get; set; }


    public string DetectorVersion { get; set; } = "1.4.0";


    public string DetectionStrategy { get; set; } = "Hybrid";


    public Dictionary<string, double> ConfidenceMap { get; set; }
        = new();


    public List<ArchitectureInferenceTrace> InferenceHistory { get; set; }
        = new();

    /// <summary>
    /// Discovery failures that prevented a subtree or file from being examined.
    /// These diagnostics are coverage-affecting and must not be interpreted as
    /// evidence that the excluded area is compliant.
    /// </summary>
    public List<AnalysisDiagnostic> DiscoveryDiagnostics { get; set; } = [];

    /// <summary>
    /// Counts excluded path entries by reason. An excluded directory is counted
    /// once as a subtree boundary; its descendants are not expanded into file counts.
    /// </summary>
    public Dictionary<string, int> ExcludedEntriesByReason { get; set; }
        = new(StringComparer.OrdinalIgnoreCase);



    // ===============================================================
    // 📊 Project Statistics
    // ===============================================================

    public int FileCount { get; set; }

    public int LinesOfCode { get; set; }

    public double AverageComplexity { get; set; }



    // ===============================================================
    // 🌍 Environment
    // ===============================================================

    public Dictionary<string, string> MetadataMap { get; set; }
        = new();


    public bool IsDockerized =>
        MetadataMap.TryGetValue("Dockerized", out var value)
        && value == "true";


    public bool UsesKubernetes =>
        MetadataMap.TryGetValue("Kubernetes", out var value)
        && value == "true";


    public bool IsDeployable =>
        IsDockerized || UsesKubernetes;



    // ===============================================================
    // Compatibility Helpers
    // ===============================================================

    public string? Layer =>
        Layers.Count == 1
            ? Layers[0].Name
            : null;



    public ProjectArchitectureContext()
    {
    }


    public ProjectArchitectureContext(
        string language,
        string? framework,
        double confidence)
    {
        Language = language;
        Framework = framework;
        Confidence = confidence;
    }



    public override string ToString()
    {
        return
            $"{Language}/{Framework ?? "Unknown"} " +
            $"({Confidence:P0}) " +
            $"[{ArchitectureStyle ?? "Unknown"}]";
    }



    public object ToSummaryDto() =>
        new
        {
            ProjectName,
            RootPath,
            Language,
            Framework,
            TargetRuntime,
            BuildSystem = BuildSystem.ToString(),

            Modules = ProductionModules.Count,
            TestProjects = TestModules.Count,
            TestSupportModules = TestSupportModules.Count,
            Layers = Layers.Select(x => x.Name),

            ArchitectureStyle,
            PatternsDetected,

            BoundaryCount = Boundaries.Count,
            DependencyCount = Dependencies.Count,
            ApplicationIntegrationCount = ApplicationIntegrations.Count,
            ProductionDependencyCount = ProductionDependencies.Count,
            TestDependencyCount = TestDependencies.Count,
            ArchitectureComponentCount = ArchitectureComponents.Count,
            ProductionArchitectureComponentCount = ProductionComponents.Count,
            TestArchitectureComponentCount = TestComponents.Count,
            ArchitectureComponentDependencyCount = ArchitectureComponentDependencies.Count,
            ArchitectureComponentInternalDependencyCount = ArchitectureComponentInternalDependencies.Count,
            ProductionComponentDependencyCount = ProductionComponentDependencies.Count,
            TestComponentDependencyCount = TestComponentDependencies.Count,
            ArchitecturalComponentCount = ArchitecturalComponents.Count,
            ArchitecturalComponentMembershipCount = ArchitecturalComponentMemberships.Count,
            ArchitectureClassificationDiagnosticCount = ArchitectureClassificationDiagnostics.Count,
            ArchitecturalComponentDependencyCount = ArchitecturalComponentDependencies.Count,
            ArchitectureComponentCycleCount = ArchitectureComponentCycles.Count,
            ArchitecturalComponentCycleCount = ArchitecturalComponentCycles.Count,
            ProductionArchitecturalComponentDependencyCount = ProductionArchitecturalComponentDependencies.Count,
            TestArchitecturalComponentDependencyCount = TestArchitecturalComponentDependencies.Count,
            InternalArchitecturalComponentDependencyCount = InternalArchitecturalComponentDependencies.Count,
            ArchitecturalDependencyProjectionDiagnosticCount = ArchitecturalDependencyProjectionDiagnostics.Count,
            DependencyEvidenceCount = DependencyEvidence.Count,
            FrameworkEvidenceCount = FrameworkEvidence.Count,
            SemanticAnalysisRunCount = SemanticAnalysisRuns.Count,
            CompletedSemanticAnalysisRunCount = SemanticAnalysisRuns.Count(
                run => run.IsComplete),

            Confidence,
            DetectionStrategy,
            DetectorVersion
        };
}