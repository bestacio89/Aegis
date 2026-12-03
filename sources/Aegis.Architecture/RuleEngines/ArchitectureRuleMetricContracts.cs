
using Aegis.Architecture.Analysis;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Aegis.Shared.Architecture.Models.Policies;
using Aegis.Shared.Architecture.Models.Rules;

namespace Aegis.Architecture.RuleEngines;

/// <summary>
/// Explicit compatibility boundary between rule definitions and evaluator metrics.
///
/// A metric is resolved only when its key matches the rule's declared MetricKey.
/// Legacy aliases must not be added until their meaning, units, and scope have
/// been verified against the evaluator that produces them.
/// </summary>
internal static class ArchitectureRuleMetricContracts
{
    private enum FrontendScope
    {
        Angular,
        React,
        Razor,
        Blazor,
        CrossFramework
    }

    // A metric name alone is not sufficient proof that a rule's producer
    // measured the intended concept. These contracts bind rules to the evaluator
    // families that own their evidence. Multiple producers are allowed only
    // where they implement the same declared rule semantics.
    private static readonly IReadOnlyDictionary<string, string[]>
        RuleProducerContracts =
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
            {
                ["AEG-ARCH-R1"] = ["CircularDependencyEvaluator"],
                ["AEG-ARCH-R2"] = ["ArchitecturalEvaluator"],
                ["AEG-ARCH-R3"] = ["ArchitecturalEvaluator"],
                ["AEG-ARCH-R5"] = ["ArchitecturalEvaluator"],
                ["AEG-ARCH-R7"] = ["ApiConsistencyEvaluator"],
                ["AEG-ARCH-R8"] = ["GodClassEvaluator"],
                ["AEG-ARCH-R11"] = ["DocumentationEvaluator"],
                ["AEG-BACK-R2"] = ["ComplexityEvaluator"],
                ["AEG-BACK-R3"] = ["DependencyGraphEvaluator"],
                ["AEG-BACK-R5"] = ["MaintainabilityEvaluator"],

                ["AEG-DES-BLD001"] = ["BuilderPatternEvaluator"],
                ["AEG-DES-CMD001"] = ["CommandPatternEvaluator"],
                ["AEG-DES-MEDI001"] = ["MediatorApplicabilityEvidenceEvaluator"],
                ["AEG-DES-MEDI002"] = ["MediatorSemanticEvidenceEvaluator"],
                ["AEG-DES-DEC001"] = ["DecoratorPatternEvaluator"],
                ["AEG-DES-FAC001"] = ["FacadePatternEvaluator"],
                ["AEG-DES-FAC002"] = ["FacadePatternEvaluator"],
                ["AEG-DES-GOD001"] = ["GodClassEvaluator"],
                ["AEG-DES-OBS001"] = ["ObserverPatternEvaluator"],
                ["AEG-DES-REPO001"] = ["RepositoryPatternEvaluator"],
                ["AEG-DES-SING001"] = ["SingletonPatternEvaluator"],
                ["AEG-DES-STRAT001"] = ["StrategyPatternEvaluator"],
                ["AEG-DES-STRAT002"] = ["StrategyPatternEvaluator"],

                ["AEG-FRONT-R1"] = ["AngularEvaluator"],
                ["AEG-FRONT-R2"] = ["AngularEvaluator"],
                ["AEG-FRONT-R3"] = ["ReactEvaluator"],
                ["AEG-FRONT-R4"] = ["ReactEvaluator"],
                ["AEG-FRONT-R5"] = ["RazorEvaluator"],
                ["AEG-FRONT-R6"] = ["RazorEvaluator"],
                ["AEG-FRONT-R7"] = ["RazorEvaluator"],
                ["AEG-FRONT-R8"] = ["BlazorEvaluator"],
                ["AEG-FRONT-R9"] = ["BlazorEvaluator"],
                ["AEG-FRONT-R10"] = ["BlazorEvaluator"],
                ["AEG-FRONT-R11"] = ["RazorEvaluator", "ReactEvaluator"],

                ["AEG-INF-R1"] = ["ConfigurationEvaluator"],
                ["AEG-INF-R2"] = ["LoggingEvaluator"],
                ["AEG-INF-R3"] = ["RepositoryEvaluator"],

                ["AEG-NAM-R1"] = ["NamingEvaluator"],
                ["AEG-NAM-R2"] = ["NamingEvaluator"],
                ["AEG-NAM-R3"] = ["NamingEvaluator"],
                ["AEG-NAM-R4"] = ["NamingEvaluator"],
                ["AEG-NAM-R5"] = ["NamingEvaluator"],
                ["AEG-NAM-R6"] = ["NamingEvaluator"],
                ["AEG-NAM-R7"] = ["NamingEvaluator"],
                ["AEG-NAM-R8"] = ["NamingEvaluator"],
                ["AEG-NAM-R9"] = ["NamingEvaluator"],

                ["AEG-PERF-R1"] = ["PerformanceEvaluator"],
                ["AEG-PERF-R2"] = ["PerformanceEvaluator"],
                ["AEG-PERF-R4"] = ["PerformanceEvaluator"],

                ["AEG-TXN-R1"] = ["ArchitecturalTransactionEvaluator"],
            };

    private static readonly IReadOnlyDictionary<string, (string Producer, string CandidateMetric, string UnreadableMetric, string AnalyzedMetric, string DiscoveredMetric)>
        CandidateApplicabilityContracts =
            new Dictionary<string, (string, string, string, string, string)>(StringComparer.OrdinalIgnoreCase)
            {
                ["AEG-DES-BLD001"] = ("BuilderPatternEvaluator", "BuilderCandidateCount", "UnreadableFileCount", "AnalyzedFileCount", "DiscoveredFileCount"),
                ["AEG-DES-BLD002"] = ("BuilderPatternEvaluator", "BuilderCandidateCount", "UnreadableFileCount", "AnalyzedFileCount", "DiscoveredFileCount"),
                ["AEG-DES-CMD001"] = ("CommandPatternEvaluator", "CommandCount", "UnreadableFileCount", "AnalyzedFileCount", "DiscoveredFileCount"),
                ["AEG-DES-CMD002"] = ("CommandPatternEvaluator", "CommandCount", "UnreadableFileCount", "AnalyzedFileCount", "DiscoveredFileCount"),
                ["AEG-DES-DEC001"] = ("DecoratorPatternEvaluator", "DecoratorCandidateCount", "UnreadableFiles", "AnalyzedFiles", "DiscoveredFiles"),
                ["AEG-DES-DEC002"] = ("DecoratorPatternEvaluator", "DecoratorCandidateCount", "UnreadableFiles", "AnalyzedFiles", "DiscoveredFiles"),
                ["AEG-DES-FAC001"] = ("FacadePatternEvaluator", "FacadeCandidateCount", "UnreadableFiles", "AnalyzedFiles", "DiscoveredFiles"),
                ["AEG-DES-FAC002"] = ("FacadePatternEvaluator", "FacadeCandidateCount", "UnreadableFiles", "AnalyzedFiles", "DiscoveredFiles"),
                ["AEG-DES-FACR001"] = ("FactoryPatternEvaluator", "FactoryCount", "UnreadableFiles", "AnalyzedFiles", "DiscoveredFiles"),
                ["AEG-DES-FACR002"] = ("FactoryPatternEvaluator", "FactoryCount", "UnreadableFiles", "AnalyzedFiles", "DiscoveredFiles"),
                ["AEG-DES-GOD001"] = ("GodClassEvaluator", "ClassCount", "UnreadableFiles", "AnalyzedFiles", "DiscoveredFiles"),
                ["AEG-DES-OBS001"] = ("ObserverPatternEvaluator", "ObserverCandidateCount", "UnreadableFiles", "AnalyzedFiles", "DiscoveredFiles"),
                ["AEG-DES-OBS002"] = ("ObserverPatternEvaluator", "ObserverCandidateCount", "UnreadableFiles", "AnalyzedFiles", "DiscoveredFiles"),
                ["AEG-DES-REPO001"] = ("RepositoryPatternEvaluator", "RepositoryCount", "UnreadableFiles", "AnalyzedFiles", "DiscoveredFiles"),
                ["AEG-DES-REPO002"] = ("RepositoryPatternEvaluator", "RepositoryCount", "UnreadableFiles", "AnalyzedFiles", "DiscoveredFiles"),
                ["AEG-DES-SING001"] = ("SingletonPatternEvaluator", "SingletonCount", "UnreadableFiles", "AnalyzedFiles", "DiscoveredFiles"),
                ["AEG-DES-SING002"] = ("SingletonPatternEvaluator", "SingletonCount", "UnreadableFiles", "AnalyzedFiles", "DiscoveredFiles"),
                ["AEG-DES-STRAT001"] = ("StrategyPatternEvaluator", "StrategyCount", "UnreadableFiles", "AnalyzedFiles", "DiscoveredFiles"),
                ["AEG-DES-STRAT002"] = ("StrategyPatternEvaluator", "StrategyCount", "UnreadableFiles", "AnalyzedFiles", "DiscoveredFiles")
            };

    private static readonly IReadOnlyDictionary<string, string>
        UnsupportedRuleProducerContracts =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["AEG-BACK-R4"] =
                    "ErrorHandlingEvaluator currently measures catch/except blocks without recognized logging or rethrowing indicators. This is not operation-level error-handling coverage and can misclassify legitimate fallback handling; retain as diagnostic until semantic handling analysis exists.",
                ["AEG-DES-ADM001"] =
                    "AnemicDomainModelEvaluator currently emits lexical state-to-method heuristics and explicitly does not establish domain-model role or behavior semantics. Keep the metric diagnostic-only until candidate identification and behavior analysis are compiler-backed.",
                ["AEG-DES-CIRC001"] =
                    "No dedicated pattern-circular-reference producer exists yet; CircularDependencyEvaluator measures module dependency cycles and is not a semantic substitute.",
                ["AEG-DES-OVER001"] =
                    "No dedicated pattern-overuse producer exists yet; repeated pattern detections must not be treated as overuse without an explicit policy and denominator.",
                ["AEG-ARCH-R4"] = "The current architecture producer does not emit a validated cross-domain leakage metric; forbidden references and layer violations are not semantic substitutes.",
                ["AEG-ARCH-R6"] = "No file-scope controller business-logic density producer is registered yet.",
                ["AEG-ARCH-R9"] = "The current cohesion evaluator emits structural counts and ratios, not a validated layer-cohesion index.",
                ["AEG-ARCH-R10"] = "The security evaluator emits evidence counts but no calibrated SecurityComplianceIndex; a score must not be invented from heterogeneous findings.",
                ["AEG-ARCH-R12"] = "NodeEvaluator does not currently emit a file-scope NodeCouplingIndex.",
                ["AEG-BACK-R1"] = "CohesionEvaluator emits member and method/field ratios, not a validated cohesion index.",
                ["AEG-DEPS-R1"] = "PackageVersionEvaluator does not perform registry-backed outdated-version comparisons, so OutdatedPackageRatio is unavailable.",
                ["AEG-DEPS-R2"] = "PackageVersionEvaluator does not produce a validated dependency-freshness metric.",
                ["AEG-DEPS-R3"] = "UnusedReferenceEvaluator does not establish actual code usage; a manifest parse is not proof that a reference is unused.",
                ["AEG-DEPS-R4"] = "PackageVersionEvaluator does not emit a comparable major-version drift metric.",
                ["AEG-DES-DEC002"] = "DecoratorPatternEvaluator does not currently measure decorator self-reference; structural delegation signals are not a substitute.",
                ["AEG-DES-REPO002"] = "RepositoryPatternEvaluator currently emits external transport indicators, not a dedicated RepositoryIOOperationCount. The rule requires operation-level evidence of prohibited file/network I/O inside repository implementations.",
                ["AEG-DES-FACR001"] = "FactoryPatternEvaluator's composite score penalizes instantiation and concrete return expressions inside factory implementations, where construction is expected. Without signature and type resolution it cannot distinguish a correct factory returning an abstraction from a direct construction leak; keep diagnostic-only until semantic factory-boundary analysis exists.",
                ["AEG-DES-BLD002"] = "BuilderPatternEvaluator treats internal mutation without a fluent return as a mutability violation. Builder implementations commonly mutate internal state while being configured; this heuristic does not prove externally exposed mutable state, so keep diagnostic-only until member accessibility and object-state semantics are resolved.",
                ["AEG-DES-FACR002"] = "FactoryPatternEvaluator measures instantiation inside factory candidates, where construction is expected; it does not measure direct construction outside a factory boundary.",
                ["AEG-DES-CMD002"] = "CommandPatternEvaluator pairs command and handler names but does not measure handler overloads.",
                ["AEG-DES-OBS002"] = "ObserverPatternEvaluator does not emit a file-scope observer coupling index.",
                ["AEG-DES-SING002"] = "SingletonPatternEvaluator does not currently measure global-state usage.",
                ["AEG-PERF-R3"] = "No runtime allocation profiler is integrated; static lexical analysis cannot claim a memory allocation rate.",
                ["AEG-TXN-R2"] = "ArchitecturalTransactionEvaluator does not emit a dedicated data-access hygiene index.",
                ["AEG-TXN-R3"] = "ArchitecturalTransactionEvaluator does not measure connection-pool abuse.",
                ["AEG-TXN-R4"] = "ArchitecturalTransactionEvaluator does not prove uncommitted transactions from its current static evidence."
            };

    private static readonly IReadOnlyDictionary<string, FrontendScope>
        FrontendRuleScopes =
            new Dictionary<string, FrontendScope>(
                StringComparer.OrdinalIgnoreCase)
            {
                ["AEG-FRONT-R1"] = FrontendScope.Angular,
                ["AEG-FRONT-R2"] = FrontendScope.Angular,

                ["AEG-FRONT-R3"] = FrontendScope.React,
                ["AEG-FRONT-R4"] = FrontendScope.React,

                ["AEG-FRONT-R5"] = FrontendScope.Razor,
                ["AEG-FRONT-R6"] = FrontendScope.Razor,
                ["AEG-FRONT-R7"] = FrontendScope.Razor,

                ["AEG-FRONT-R8"] = FrontendScope.Blazor,
                ["AEG-FRONT-R9"] = FrontendScope.Blazor,
                ["AEG-FRONT-R10"] = FrontendScope.Blazor,

                // Applies to supported frontend technologies generally.
                ["AEG-FRONT-R11"] = FrontendScope.CrossFramework
            };

    private static readonly IReadOnlyDictionary<string, Func<AegisArchitecturePolicy, bool>>
        RulePolicyEnablementContracts =
            new Dictionary<string, Func<AegisArchitecturePolicy, bool>>(
                StringComparer.OrdinalIgnoreCase)
            {
                ["AEG-ARCH-R1"] = policy => policy.CircularDependency.Enabled,
                ["AEG-ARCH-R2"] = policy => policy.Architecture.EnforceLayerBoundaries,
                ["AEG-ARCH-R3"] = policy => policy.Architecture.EnforceLayerBoundaries,
                ["AEG-ARCH-R5"] = policy => policy.Architecture.EnforceLayerBoundaries,
                ["AEG-ARCH-R8"] = policy => policy.Architecture.DesignPatterns.DetectGodClasses,
                ["AEG-ARCH-R10"] = policy => policy.Security.Enabled,

                ["AEG-BACK-R5"] = policy =>
                    policy.Maintainability.MinMaintainabilityIndex > 0,

                ["AEG-DES-BLD001"] = policy => policy.Architecture.DesignPatterns.EnforceBuilderPattern,
                ["AEG-DES-BLD002"] = policy =>
                    policy.Architecture.DesignPatterns.EnforceBuilderPattern
                    && policy.Architecture.DesignPatterns.SuggestImmutability,
                ["AEG-DES-CMD001"] = policy => policy.Architecture.DesignPatterns.EnforceCommandPattern,
                ["AEG-DES-CMD002"] = policy => policy.Architecture.DesignPatterns.EnforceCommandPattern,
                ["AEG-DES-DEC001"] = policy => policy.Architecture.DesignPatterns.EnforceDecoratorPattern,
                ["AEG-DES-DEC002"] = policy => policy.Architecture.DesignPatterns.EnforceDecoratorPattern,
                ["AEG-DES-FAC001"] = policy => policy.Architecture.DesignPatterns.EnforceFacadePattern,
                ["AEG-DES-FAC002"] = policy => policy.Architecture.DesignPatterns.EnforceFacadePattern,
                ["AEG-DES-FACR001"] = policy => policy.Architecture.DesignPatterns.EnforceFactoryPattern,
                ["AEG-DES-FACR002"] = policy => policy.Architecture.DesignPatterns.EnforceFactoryPattern,
                ["AEG-DES-MEDI001"] = policy => policy.Architecture.DesignPatterns.EnforceMediatorPattern,
                ["AEG-DES-MEDI002"] = policy => policy.Architecture.DesignPatterns.EnforceMediatorPattern,
                ["AEG-DES-ADM001"] = policy => policy.Architecture.DesignPatterns.DetectAnemicDomainModels,
                ["AEG-DES-CIRC001"] = policy => policy.Architecture.DesignPatterns.DetectCircularDependencies,
                ["AEG-DES-GOD001"] = policy => policy.Architecture.DesignPatterns.DetectGodClasses,
                ["AEG-DES-OBS001"] = policy =>
                    policy.Architecture.DesignPatterns.EnforceObserverPattern
                    && policy.Architecture.DesignPatterns.DetectLeakingSubscriptions,
                ["AEG-DES-OBS002"] = policy => policy.Architecture.DesignPatterns.EnforceObserverPattern,
                ["AEG-DES-REPO001"] = policy => policy.Architecture.DesignPatterns.EnforceRepositoryPattern,
                ["AEG-DES-REPO002"] = policy => policy.Architecture.DesignPatterns.EnforceRepositoryPattern,
                ["AEG-DES-SING001"] = policy => policy.Architecture.DesignPatterns.EnforceSingletonPattern,
                ["AEG-DES-SING002"] = policy => policy.Architecture.DesignPatterns.EnforceSingletonPattern,
                ["AEG-DES-STRAT001"] = policy =>
                    policy.Architecture.DesignPatterns.EnforceStrategyPattern
                    && policy.Architecture.DesignPatterns.DetectConditionalStrategySwitch,
                ["AEG-DES-STRAT002"] = policy => policy.Architecture.DesignPatterns.EnforceStrategyPattern,

                ["AEG-INF-R1"] = policy => policy.Configuration.Enabled,
                ["AEG-INF-R2"] = policy => policy.Logging.Enabled,

                ["AEG-DEPS-R1"] = policy => policy.Dependency.Enabled && policy.Dependency.CheckOutdatedPackages,
                ["AEG-DEPS-R2"] = policy => policy.Dependency.Enabled && policy.Dependency.CheckOutdatedPackages,
                ["AEG-DEPS-R3"] = policy => policy.Dependency.Enabled && policy.Dependency.CheckUnusedReferences,
                ["AEG-DEPS-R4"] = policy => policy.Dependency.Enabled && policy.Dependency.CheckOutdatedPackages,

                ["AEG-FRONT-R1"] = policy => policy.Frontend.Enabled,
                ["AEG-FRONT-R2"] = policy => policy.Frontend.Enabled,
                ["AEG-FRONT-R3"] = policy => policy.Frontend.Enabled,
                ["AEG-FRONT-R4"] = policy => policy.Frontend.Enabled,
                ["AEG-FRONT-R5"] = policy => policy.Frontend.Enabled,
                ["AEG-FRONT-R6"] = policy => policy.Frontend.Enabled,
                ["AEG-FRONT-R7"] = policy => policy.Frontend.Enabled,
                ["AEG-FRONT-R8"] = policy => policy.Frontend.Enabled,
                ["AEG-FRONT-R9"] = policy => policy.Frontend.Enabled,
                ["AEG-FRONT-R10"] = policy => policy.Frontend.Enabled,
                ["AEG-FRONT-R11"] = policy => policy.Frontend.Enabled,

                ["AEG-NAM-R1"] = policy => policy.Naming.Enabled,
                ["AEG-NAM-R2"] = policy => policy.Naming.Enabled,
                ["AEG-NAM-R3"] = policy => policy.Naming.Enabled,
                ["AEG-NAM-R4"] = policy => policy.Naming.Enabled,
                ["AEG-NAM-R5"] = policy => policy.Naming.Enabled,
                ["AEG-NAM-R6"] = policy => policy.Naming.Enabled,
                ["AEG-NAM-R7"] = policy => policy.Naming.Enabled,
                ["AEG-NAM-R8"] = policy => policy.Naming.Enabled,
                ["AEG-NAM-R9"] = policy => policy.Naming.Enabled,

                ["AEG-PERF-R1"] = policy => policy.Performance.Enabled,
                ["AEG-PERF-R2"] = policy => policy.Performance.Enabled,
                ["AEG-PERF-R3"] = policy => policy.Performance.Enabled,
                ["AEG-PERF-R4"] = policy => policy.Performance.Enabled,

                ["AEG-TXN-R1"] = policy => policy.Transaction.Enabled,
                ["AEG-TXN-R2"] = policy => policy.Transaction.Enabled,
                ["AEG-TXN-R3"] = policy => policy.Transaction.Enabled,
                ["AEG-TXN-R4"] = policy => policy.Transaction.Enabled
            };

    public static string? GetProducerContractDisposition(string ruleId)
    {
        if (RuleProducerContracts.ContainsKey(ruleId))
            return null;

        if (UnsupportedRuleProducerContracts.TryGetValue(ruleId, out var reason))
            return reason;

        return $"No producer-to-rule contract is registered for rule '{ruleId}'.";
    }

    public static bool TryGetPolicyApplicability(
        string ruleId,
        AegisArchitecturePolicy policy,
        out string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ruleId);
        ArgumentNullException.ThrowIfNull(policy);

        reason = string.Empty;

        if (!RulePolicyEnablementContracts.TryGetValue(ruleId, out var isEnabled)
            || isEnabled(policy))
        {
            return true;
        }

        reason =
            $"Rule '{ruleId}' is disabled by the active policy and was excluded " +
            "from applicability and evaluation coverage.";

        return false;
    }

    public static bool IsDeclaredProducer(string ruleId, string producerName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ruleId);
        ArgumentException.ThrowIfNullOrWhiteSpace(producerName);

        return RuleProducerContracts.TryGetValue(ruleId, out var producers)
            && producers.Contains(producerName, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Recognizes narrowly declared incomplete evidence for MEDI001 and
    /// Repository abstraction adherence. An absent producer or arbitrary
    /// missing metric is never sufficient to establish this disposition.
    /// </summary>
    public static bool TryGetExplicitIncompleteMetricEvidence(
        ArchitectureRuleDefinition rule,
        ArchitectureEvaluatorResult fact,
        out string reason)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(fact);

        reason = string.Empty;

        if (string.Equals(rule.Id, "AEG-DES-REPO001", StringComparison.OrdinalIgnoreCase))
        {
            var resolutionStatus = fact.Metadata?.GetValueOrDefault("InterfaceResolutionStatus");
            var hasIncompleteResolutionStatus =
                string.Equals(resolutionStatus, "BaseClass", StringComparison.OrdinalIgnoreCase)
                || string.Equals(resolutionStatus, "Ambiguous", StringComparison.OrdinalIgnoreCase)
                || string.Equals(resolutionStatus, "DeclaredInUnreachableProject", StringComparison.OrdinalIgnoreCase)
                || string.Equals(resolutionStatus, "Unresolved", StringComparison.OrdinalIgnoreCase);

            if (rule.Scope != RuleEvaluationScope.File
                || !string.Equals(rule.MetricKey, "InterfaceAdherence", StringComparison.Ordinal)
                || !IsDeclaredProducer(rule.Id, fact.Source)
                || !string.Equals(
                    fact.Metadata?.GetValueOrDefault("EvaluationScope"),
                    "File",
                    StringComparison.OrdinalIgnoreCase)
                || !string.Equals(
                    fact.Metadata?.GetValueOrDefault("AnalysisComplete"),
                    bool.FalseString,
                    StringComparison.OrdinalIgnoreCase)
                || !string.Equals(
                    fact.Metadata?.GetValueOrDefault("MetricStatus.InterfaceAdherence"),
                    "InsufficientEvidence",
                    StringComparison.OrdinalIgnoreCase)
                || !string.Equals(
                    fact.Metadata?.GetValueOrDefault("MetricStatus.RepositoryComplianceScore"),
                    "InsufficientEvidence",
                    StringComparison.OrdinalIgnoreCase)
                || !hasIncompleteResolutionStatus)
            {
                return false;
            }

            reason = fact.Metadata?.GetValueOrDefault("InterfaceResolutionReason")
                ?? "Repository interface adherence was withheld because the declared base-type relationship could not be resolved with sufficient evidence.";

            return true;
        }

        if (!string.Equals(rule.Id, "AEG-DES-MEDI001", StringComparison.OrdinalIgnoreCase)
            || rule.Scope != RuleEvaluationScope.Project
            || !IsDeclaredProducer(rule.Id, fact.Source)
            || !string.Equals(fact.Metadata?.GetValueOrDefault("EvaluationScope"), "Project", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(fact.Metadata?.GetValueOrDefault("ProjectionStatus"), "Incomplete", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(fact.Metadata?.GetValueOrDefault("AnalysisComplete"), bool.FalseString, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(fact.Metadata?.GetValueOrDefault("MetricStatus.MediatorApplicabilityCandidateCount"), "InsufficientEvidence", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(fact.Metadata?.GetValueOrDefault("RuntimeExecutionEstablished"), bool.FalseString, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        reason = fact.Metadata?.GetValueOrDefault("CandidateProjectionReason")
            ?? "MEDI001 withheld its candidate count because production semantic evidence is incomplete.";

        return true;
    }

    /// <summary>
    /// Marks candidate-dependent pattern rules not applicable only when every
    /// relevant project summary proves that the candidate population is empty
    /// and source analysis was complete enough to support that conclusion.
    /// </summary>
    public static bool TryGetNoCandidateDisposition(
        string ruleId,
        IReadOnlyCollection<ArchitectureEvaluatorResult> facts,
        ProjectArchitectureContext context,
        out string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ruleId);
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(context);

        reason = string.Empty;

        if (!CandidateApplicabilityContracts.TryGetValue(ruleId, out var contract)
            || context.DiscoveryDiagnostics.Any(diagnostic => diagnostic.AffectsCoverage))
        {
            return false;
        }

        var summaries = facts
            .Where(fact =>
                string.Equals(
                    fact.Source,
                    contract.Producer,
                    StringComparison.OrdinalIgnoreCase)
                && string.Equals(
                    fact.Metadata?.GetValueOrDefault("EvaluationScope"),
                    "Project",
                    StringComparison.OrdinalIgnoreCase)
                && TryGetMetric(fact.Metrics, contract.CandidateMetric, out _))
            .ToList();

        if (summaries.Count == 0)
            return false;

        // A zero-candidate summary is conclusive only when every discovered
        // project scope produced one. Missing summaries may indicate an
        // evaluator that did not run or a scope that failed before evidence
        // collection; neither proves that the repository has no candidates.
        var expectedScopeCount = context.Modules.Count > 0
            ? context.Modules.Count
            : 1;

        if (summaries.Count != expectedScopeCount)
            return false;

        var summaryScopes = summaries
            .Select(summary => !string.IsNullOrWhiteSpace(summary.ProjectName)
                ? summary.ProjectName
                : summary.Target ?? string.Empty)
            .Where(scope => !string.IsNullOrWhiteSpace(scope))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

        if (summaryScopes != summaries.Count)
            return false;

        var rule = ArchitectureRuleRegistry.All.FirstOrDefault(candidate =>
            string.Equals(
                candidate.Id,
                ruleId,
                StringComparison.OrdinalIgnoreCase));

        // A file-level candidate fact contradicts a zero-candidate summary.
        // Preserve the rule as inconclusive rather than hiding the inconsistency.
        if (rule is not null && facts.Any(fact =>
                string.Equals(
                    fact.Source,
                    contract.Producer,
                    StringComparison.OrdinalIgnoreCase)
                && string.Equals(
                    fact.Metadata?.GetValueOrDefault("EvaluationScope"),
                    "File",
                    StringComparison.OrdinalIgnoreCase)
                && TryResolveMetric(rule, fact.Metrics, out _, out _)))
        {
            return false;
        }

        foreach (var summary in summaries)
        {
            if (!TryGetMetric(summary.Metrics, contract.CandidateMetric, out var candidates)
                || candidates > 0
                || !TryGetMetric(summary.Metrics, contract.UnreadableMetric, out var unreadable)
                || unreadable > 0
                || !TryGetMetric(summary.Metrics, contract.AnalyzedMetric, out var analyzed)
                || !TryGetMetric(summary.Metrics, contract.DiscoveredMetric, out var discovered)
                || !double.IsFinite(candidates)
                || !double.IsFinite(unreadable)
                || !double.IsFinite(analyzed)
                || !double.IsFinite(discovered)
                || analyzed != discovered)
            {
                return false;
            }

            var status = summary.Metadata?.GetValueOrDefault("AnalysisStatus");
            if (string.Equals(
                    summary.Metadata?.GetValueOrDefault("AnalysisComplete"),
                    "false",
                    StringComparison.OrdinalIgnoreCase)
                || status is not null
                    && (status.Equals("Incomplete", StringComparison.OrdinalIgnoreCase)
                        || status.Equals("Partial", StringComparison.OrdinalIgnoreCase)
                        || status.Equals("CompletedWithDiagnostics", StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }
        }

        reason =
            $"Rule '{ruleId}' is not applicable because {contract.Producer} " +
            $"found no applicable candidates in {summaries.Count} fully readable project scope(s).";

        return true;
    }

    /// <summary>
    /// Recognizes a completed documentation scan in which no project scope
    /// contains public declarations to document. This is an applicability
    /// outcome, not a zero-percent documentation score.
    /// </summary>
    public static bool TryGetExplicitNoApplicableDisposition(
        string ruleId,
        IReadOnlyCollection<ArchitectureEvaluatorResult> facts,
        ProjectArchitectureContext context,
        out string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ruleId);
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(context);

        reason = string.Empty;

        if (!string.Equals(
                ruleId,
                "AEG-ARCH-R11",
                StringComparison.OrdinalIgnoreCase)
            || context.DiscoveryDiagnostics.Any(diagnostic => diagnostic.AffectsCoverage))
        {
            return false;
        }

        var documentationFacts = facts
            .Where(fact =>
                string.Equals(
                    fact.Source,
                    "DocumentationEvaluator",
                    StringComparison.OrdinalIgnoreCase)
                && string.Equals(
                    fact.Metadata?.GetValueOrDefault("EvaluationScope"),
                    "Project",
                    StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (documentationFacts.Count == 0
            || documentationFacts.Any(fact =>
                TryGetMetric(fact.Metrics, "DocumentationCoverage", out _)
                || !string.Equals(
                    fact.Metadata?.GetValueOrDefault("EvaluatorExecutionStatus"),
                    "NoApplicableDeclarations",
                    StringComparison.OrdinalIgnoreCase)
                || !string.Equals(
                    fact.Metadata?.GetValueOrDefault("AnalysisComplete"),
                    "true",
                    StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        reason =
            "Documentation coverage is not applicable because every completed " +
            "documentation scope contained no eligible public declarations.";

        return true;
    }

    private static bool TryGetMetric(
        IReadOnlyDictionary<string, double> metrics,
        string metricName,
        out double value)
    {
        if (metrics.TryGetValue(metricName, out value))
            return true;

        var matches = metrics
            .Where(pair => string.Equals(
                pair.Key,
                metricName,
                StringComparison.OrdinalIgnoreCase))
            .Take(2)
            .ToArray();

        if (matches.Length == 1)
        {
            value = matches[0].Value;
            return true;
        }

        value = default;
        return false;
    }

    private sealed record MetricSemanticsContract(string MetricKey, string Unit, ComparisonOperator Operator, double MinimumValue, double MinimumThreshold, double? MaximumThreshold);

    private static readonly IReadOnlyDictionary<string, MetricSemanticsContract> MetricSemanticsContracts =
        new Dictionary<string, MetricSemanticsContract>(StringComparer.OrdinalIgnoreCase)
        {
            ["AEG-DES-FAC002"] = new("PublicSurfaceRatio", "RatioOfConfiguredMaximum", ComparisonOperator.GreaterThan, 0.0, 0.0, 1.0),
            ["AEG-DES-GOD001"] = new("GodClassSeverity", "MinimumOfLineAndMethodLimitRatios", ComparisonOperator.GreaterThan, 0.0, 1.0, null),
            ["AEG-DES-MEDI001"] = new("MediatorApplicabilityCandidateCount", "DistinctProductionSourceMethodCoordinationCandidateCount", ComparisonOperator.GreaterThan, 0.0, 0.0, null),
            ["AEG-DES-MEDI002"] = new("MediatorDirectCallCount", "ResolvedProductionSourceCallSiteCount", ComparisonOperator.GreaterThan, 1.0, 0.0, null)
        };

    public static bool TryValidateMetricContract(ArchitectureRuleDefinition rule, ArchitectureEvaluatorResult fact, double value, double threshold, out string reason)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(fact);
        reason = string.Empty;
        if (!MetricSemanticsContracts.TryGetValue(rule.Id, out var contract)) return true;
        if (!string.Equals(rule.MetricKey, contract.MetricKey, StringComparison.Ordinal))
        {
            reason = $"Rule '{rule.Id}' declares metric '{rule.MetricKey}', but its verified contract requires '{contract.MetricKey}'.";
            return false;
        }
        if (rule.Operator != contract.Operator)
        {
            reason = $"Rule '{rule.Id}' must use comparison operator '{contract.Operator}' for metric '{contract.MetricKey}', but declared '{rule.Operator}'.";
            return false;
        }
        var unitKey = $"MetricUnit.{contract.MetricKey}";
        var actualUnit = fact.Metadata?.GetValueOrDefault(unitKey);
        if (!string.Equals(actualUnit, contract.Unit, StringComparison.Ordinal))
        {
            reason = $"Rule '{rule.Id}' requires metric unit '{contract.Unit}' in metadata '{unitKey}', but the fact declared '{actualUnit ?? "missing"}'.";
            return false;
        }
        if (!double.IsFinite(value) || value < contract.MinimumValue)
        {
            reason = $"Metric '{contract.MetricKey}' must be finite and at least {contract.MinimumValue}; observed value was {value}.";
            return false;
        }
        if (!double.IsFinite(threshold) || threshold < contract.MinimumThreshold || (contract.MaximumThreshold.HasValue && threshold > contract.MaximumThreshold.Value))
        {
            reason = contract.MaximumThreshold.HasValue
                ? $"Threshold {threshold} is outside the verified scale [{contract.MinimumThreshold}, {contract.MaximumThreshold.Value}] for metric '{contract.MetricKey}' ({contract.Unit})."
                : $"Threshold {threshold} must be at least {contract.MinimumThreshold} for metric '{contract.MetricKey}' ({contract.Unit}).";
            return false;
        }
        return true;
    }

    /// <summary>
    /// Resolves a rule's declared metric key.
    ///
    /// Matching is case-insensitive, but no semantic aliases are inferred.
    /// If multiple metric keys differ only by casing, resolution fails as
    /// ambiguous rather than choosing an arbitrary measurement.
    /// </summary>
    public static bool TryResolveMetric(
        ArchitectureRuleDefinition rule,
        IReadOnlyDictionary<string, double> metrics,
        out string metricKey,
        out double value)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(metrics);

        metricKey = string.Empty;
        value = default;

        if (string.IsNullOrWhiteSpace(rule.MetricKey))
            return false;

        // Prefer the exact declared spelling when the dictionary supports it.
        if (metrics.TryGetValue(rule.MetricKey, out var exactValue))
        {
            metricKey = rule.MetricKey;
            value = exactValue;
            return true;
        }

        // Support case-insensitive key matching without allowing ambiguity.
        var matches = metrics
            .Where(pair => string.Equals(
                pair.Key,
                rule.MetricKey,
                StringComparison.OrdinalIgnoreCase))
            .Take(2)
            .ToArray();

        if (matches.Length != 1)
            return false;

        metricKey = matches[0].Key;
        value = matches[0].Value;
        return true;
    }

    /// <summary>
    /// Determines whether a rule is compatible with the detected repository
    /// context, including language-specific, architectural-layer, and frontend
    /// framework applicability.
    ///
    /// Unknown or incomplete technology discovery is not treated as proof
    /// that a rule is inapplicable.
    /// </summary>
    public static bool TryGetApplicability(
        ArchitectureRuleDefinition rule,
        ProjectArchitectureContext context,
        out string reason)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(context);

        reason = string.Empty;

        if (IsLayerBoundaryRule(rule.Id)
            && ArchitectureLayerApplicability.IsMultiProjectWithoutLayerBoundaryModel(context))
        {
            reason =
                $"Rule '{rule.Id}' is not applicable because the repository is " +
                "classified as a multi-project mixed/library system without a " +
                "sufficiently distinct architectural layer model. At least two " +
                "recognized roles are required before enforcing layer-boundary rules.";

            return false;
        }

        if (!FrontendRuleScopes.TryGetValue(rule.Id, out var targetScope))
            return true;

        var detectedFrameworks = new List<string>();

        if (!string.IsNullOrWhiteSpace(context.Framework))
            detectedFrameworks.Add(context.Framework);

        if (context.DetectedFrameworks is not null)
        {
            detectedFrameworks.AddRange(
                context.DetectedFrameworks.Where(
                    framework => !string.IsNullOrWhiteSpace(framework)));
        }

        var detectedFamilies = detectedFrameworks
            .Select(ResolveFrontendFamily)
            .Where(family => family.HasValue)
            .Select(family => family!.Value)
            .Distinct()
            .ToArray();

        // The repository context aggregates framework evidence discovered
        // from project scopes. In a multi-module repository, retain each
        // detected family independently; do not make every frontend ruleset
        // eligible merely because the repository contains multiple modules.
        // Individual facts are still checked against their own framework below.
        var frontendDiscoveryComplete =
            context.FrontendFrameworkDiscoveryComplete
            && !context.DiscoveryDiagnostics.Any(diagnostic => diagnostic.AffectsCoverage);

        if (detectedFamilies.Length == 0)
        {
            if (!frontendDiscoveryComplete)
                return true;

            reason =
                $"Rule '{rule.Id}' is not applicable because frontend framework " +
                "discovery completed without identifying a supported frontend family.";

            return false;
        }

        // R11 is the shared complexity rule for React and Razor files. A
        // negative family decision is safe only after complete discovery.
        if (targetScope == FrontendScope.CrossFramework)
        {
            if (detectedFamilies.Any(family =>
                    family is FrontendScope.Razor or FrontendScope.React))
            {
                return true;
            }

            if (!frontendDiscoveryComplete)
                return true;

            reason =
                $"Rule '{rule.Id}' is not applicable because complete frontend " +
                "discovery found no React or Razor files for the shared complexity rule.";

            return false;
        }

        var targetFamily = targetScope switch
        {
            FrontendScope.Angular => FrontendScope.Angular,
            FrontendScope.React => FrontendScope.React,
            FrontendScope.Razor => FrontendScope.Razor,
            FrontendScope.Blazor => FrontendScope.Blazor,
            _ => throw new InvalidOperationException(
                $"Unsupported frontend scope '{targetScope}'.")
        };

        if (detectedFamilies.Contains(targetFamily))
            return true;

        if (!frontendDiscoveryComplete)
            return true;

        reason =
            $"Rule '{rule.Id}' targets frontend family '{targetFamily}', " +
            $"but complete discovery found only [{string.Join(", ", detectedFamilies)}].";

        return false;
    }

    /// <summary>
    /// Enforces frontend family applicability at the fact boundary. Project
    /// context can describe a mixed repository, so it must not authorize a
    /// React metric to satisfy a Blazor rule (or vice versa).
    /// </summary>
    public static bool TryGetFactApplicability(
        ArchitectureRuleDefinition rule,
        ArchitectureEvaluatorResult fact,
        out string reason)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(fact);

        reason = string.Empty;

        if (UnsupportedRuleProducerContracts.TryGetValue(rule.Id, out var unsupportedReason))
        {
            reason = $"Rule '{rule.Id}' is explicitly unsupported: {unsupportedReason}";
            return false;
        }

        if (!RuleProducerContracts.TryGetValue(rule.Id, out var allowedProducers))
        {
            reason = $"Rule '{rule.Id}' has no producer contract; metric evidence is not eligible.";
            return false;
        }

        if (!allowedProducers.Contains(fact.Source, StringComparer.OrdinalIgnoreCase))
        {
            reason =
                $"Rule '{rule.Id}' requires evidence from [{string.Join(", ", allowedProducers)}], " +
                $"but fact producer '{fact.Source}' is not a declared producer for this rule.";
            return false;
        }

        if (string.Equals(rule.Id, "AEG-DES-MEDI002", StringComparison.OrdinalIgnoreCase))
        {
            var metadata = fact.Metadata;
            if (metadata is null
                || !string.Equals(metadata.GetValueOrDefault("ProjectionStatus"), "Complete", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(metadata.GetValueOrDefault("SemanticIndexStatus"), "Complete", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(metadata.GetValueOrDefault("SemanticEvidenceLevel"), "Observed", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(metadata.GetValueOrDefault("MediatorSourceOwnership"), "Production", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(metadata.GetValueOrDefault("RuntimeExecutionEstablished"), bool.FalseString, StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(metadata.GetValueOrDefault("DirectHandlerEvidenceIds"))
                || !fact.Metrics.TryGetValue(rule.MetricKey, out var directCallCount)
                || !double.IsFinite(directCallCount)
                || directCallCount < 1)
            {
                reason =
                    $"Rule '{rule.Id}' requires complete, unambiguous, production-owned semantic direct-handler call-site evidence; diagnostic, test, unknown-ownership, incomplete, and empty observations are not eligible.";
                return false;
            }
        }

        var declarationCountKey = GetNamingDeclarationCountKey(rule.Id);
        if (declarationCountKey is not null
            && fact.Metadata is not null
            && fact.Metadata.TryGetValue("EvaluationStatus", out var evaluationStatus)
            && (evaluationStatus is "Evaluated" or "NoDeclarations")
            && fact.Metadata.TryGetValue(declarationCountKey, out var countText)
            && int.TryParse(countText, out var declarationCount)
            && declarationCount == 0)
        {
            reason = $"Rule '{rule.Id}' is not applicable because this file contains no declarations of the required kind.";
            return false;
        }

        if (!FrontendRuleScopes.TryGetValue(rule.Id, out var targetScope))
            return true;

        var framework = fact.Metadata?.GetValueOrDefault("Framework");

        if (string.IsNullOrWhiteSpace(framework))
        {
            reason =
                $"Rule '{rule.Id}' requires file-level frontend framework " +
                "evidence, but the evaluator fact does not declare Framework metadata.";

            return false;
        }

        var family = ResolveFrontendFamily(framework);

        if (!family.HasValue)
        {
            reason =
                $"Rule '{rule.Id}' cannot establish frontend applicability " +
                $"from unrecognized framework metadata '{framework}'.";

            return false;
        }

        var applies = targetScope switch
        {
            FrontendScope.CrossFramework => family.Value is FrontendScope.Razor or FrontendScope.React,
            _ => family.Value == targetScope
        };

        if (applies)
            return true;

        reason = targetScope == FrontendScope.CrossFramework
            ? $"Rule '{rule.Id}' is a Razor fallback and does not apply to " +
              $"file framework '{framework}'."
            : $"Rule '{rule.Id}' targets frontend family '{targetScope}', " +
              $"but this fact belongs to '{family.Value}'.";

        return false;
    }

    private static bool IsLayerBoundaryRule(string ruleId) =>
        ruleId.Equals("AEG-ARCH-R2", StringComparison.OrdinalIgnoreCase)
        || ruleId.Equals("AEG-ARCH-R3", StringComparison.OrdinalIgnoreCase)
        || ruleId.Equals("AEG-ARCH-R5", StringComparison.OrdinalIgnoreCase);

    private static string? GetNamingDeclarationCountKey(string ruleId) =>
        ruleId.ToUpperInvariant() switch
        {
            "AEG-NAM-R1" => "TypesAnalyzed",
            "AEG-NAM-R2" => "InterfacesAnalyzed",
            "AEG-NAM-R3" => "MethodsAnalyzed",
            "AEG-NAM-R4" => "VariablesAnalyzed",
            "AEG-NAM-R6" => "DeclarationsAnalyzed",
            "AEG-NAM-R7" => "ConstantsAnalyzed",
            "AEG-NAM-R8" => "FieldsAnalyzed",
            "AEG-NAM-R9" => "PropertiesAnalyzed",
            _ => null
        };

    private static FrontendScope? ResolveFrontendFamily(string framework)
    {
        if (framework.Contains(
                "Angular",
                StringComparison.OrdinalIgnoreCase))
        {
            return FrontendScope.Angular;
        }

        if (framework.Contains(
                "React",
                StringComparison.OrdinalIgnoreCase))
        {
            return FrontendScope.React;
        }

        if (framework.Contains(
                "Blazor",
                StringComparison.OrdinalIgnoreCase))
        {
            return FrontendScope.Blazor;
        }

        if (framework.Contains(
                "Razor",
                StringComparison.OrdinalIgnoreCase) ||
            framework.Contains(
                "MVC",
                StringComparison.OrdinalIgnoreCase) ||
            framework.Contains(
                "Razor Pages",
                StringComparison.OrdinalIgnoreCase))
        {
            return FrontendScope.Razor;
        }

        return null;
    }
}
