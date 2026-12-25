using Aegis.Architecture.RuleEngines;
using Aegis.Shared.Architecture.Models;
using Aegis.Shared.Architecture.Models.Policies;
using Aegis.Shared.Architecture.Models.Rules;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class RuleEngineEvidenceTests
{
    [Fact]
    public void EvaluateDetailed_preserves_metric_specific_source_evidence()
    {
        var fact = new ArchitectureEvaluatorResult("NamingEvaluator", "OrderService.cs")
        {
            File = "src/OrderService.cs",
            LineNumber = 18,
            Evidence = "public void createOrder() { }",
            Metrics = new Dictionary<string, double>
            {
                ["MethodNamingCompliance"] = 80
            },
            Metadata = new Dictionary<string, string>
            {
                ["EvaluationScope"] = "File",
                ["FilePath"] = "src/OrderService.cs",
                ["Evidence.MethodNamingCompliance"] =
                    "Line 18: Method 'createOrder' — public void createOrder() { }",
                ["EvidenceLine.MethodNamingCompliance"] = "18",
                ["CodeSnippet.MethodNamingCompliance"] =
                    "public void createOrder() { }"
            }
        };

        var outcome = CreateEngine().EvaluateDetailed(
            new ProjectArchitectureContext { Language = "C#" },
            [fact]);

        var finding = Assert.Single(
            outcome.Results,
            result => result.RuleId == "AEG-NAM-R3");

        Assert.Equal("src/OrderService.cs", finding.FilePath);
        Assert.Equal(18, finding.LineNumber);
        Assert.Equal("public void createOrder() { }", finding.CodeSnippet);
        Assert.Contains(
            "Line 18: Method 'createOrder'",
            Assert.Single(finding.Evidence));
        Assert.False(string.IsNullOrWhiteSpace(finding.Recommendation));
        Assert.Equal("NamingEvaluator", finding.DetectedBy);
    }

    [Fact]
    public void EvaluateDetailed_does_not_treat_a_symbol_target_as_a_source_file_path()
    {
        var fact = new ArchitectureEvaluatorResult("NamingEvaluator", "OrderService.CreateOrder")
        {
            Metrics = new Dictionary<string, double>
            {
                ["MethodNamingCompliance"] = 80
            },
            Metadata = new Dictionary<string, string>
            {
                ["EvaluationScope"] = "File"
            }
        };

        var outcome = CreateEngine().EvaluateDetailed(
            new ProjectArchitectureContext { Language = "C#" },
            [fact]);

        Assert.DoesNotContain(
            outcome.Results,
            result => result.RuleId == "AEG-NAM-R3");
        Assert.Contains(outcome.Evaluations, evaluation =>
            evaluation.RuleId == "AEG-NAM-R3"
            && evaluation.Status == RuleEvaluationStatus.InsufficientEvidence);
        Assert.Contains("AEG-NAM-R3", outcome.Stats.RulesNotEvaluated);
        Assert.Equal(1, outcome.Stats.EvaluationsInsufficientEvidence);
    }

    [Theory]
    [InlineData("AEG-NAM-R1", "TypesAnalyzed")]
    [InlineData("AEG-NAM-R2", "InterfacesAnalyzed")]
    [InlineData("AEG-NAM-R3", "MethodsAnalyzed")]
    [InlineData("AEG-NAM-R4", "VariablesAnalyzed")]
    [InlineData("AEG-NAM-R6", "DeclarationsAnalyzed")]
    [InlineData("AEG-NAM-R7", "ConstantsAnalyzed")]
    [InlineData("AEG-NAM-R8", "FieldsAnalyzed")]
    [InlineData("AEG-NAM-R9", "PropertiesAnalyzed")]
    public void Naming_rule_is_not_applicable_when_completed_file_has_no_relevant_declarations(
        string ruleId,
        string declarationCountKey)
    {
        var rule = new ArchitectureRuleDefinition
        {
            Id = ruleId,
            MetricKey = "NamingCompliance"
        };
        var fact = new ArchitectureEvaluatorResult("NamingEvaluator", "Empty.cs")
        {
            Metadata = new Dictionary<string, string>
            {
                ["EvaluationScope"] = "File",
                ["EvaluationStatus"] = "Evaluated",
                [declarationCountKey] = "0"
            }
        };

        var applicable = ArchitectureRuleMetricContracts.TryGetFactApplicability(
            rule,
            fact,
            out var reason);

        Assert.False(applicable);
        Assert.Contains("no declarations", reason.ToLowerInvariant());
    }

    [Fact]
    public void Naming_rule_does_not_infer_non_applicability_from_partial_semantic_evidence()
    {
        var rule = new ArchitectureRuleDefinition
        {
            Id = "AEG-NAM-R2",
            MetricKey = "InterfaceNamingCompliance"
        };
        var fact = new ArchitectureEvaluatorResult("NamingEvaluator", "Partial.cs")
        {
            Metadata = new Dictionary<string, string>
            {
                ["EvaluationScope"] = "File",
                ["EvaluationStatus"] = "PartiallyEvaluated",
                ["InterfacesAnalyzed"] = "0"
            }
        };

        var applicable = ArchitectureRuleMetricContracts.TryGetFactApplicability(
            rule,
            fact,
            out _);

        Assert.True(applicable);
    }

    [Fact]
    public void EvaluateDetailed_reports_insufficient_evidence_when_repository_interface_metric_is_withheld()
    {
        var fact = new ArchitectureEvaluatorResult(
            "RepositoryPatternEvaluator",
            "HeroRepository")
        {
            Metadata = new Dictionary<string, string>
            {
                ["EvaluationScope"] = "File",
                ["AnalysisComplete"] = bool.FalseString,
                ["MetricStatus.InterfaceAdherence"] = "InsufficientEvidence",
                ["MetricStatus.RepositoryComplianceScore"] = "InsufficientEvidence",
                ["InterfaceResolutionStatus"] = "Ambiguous",
                ["InterfaceResolutionReason"] =
                    "Multiple reachable interface declarations match the base type."
            }
        };

        var outcome = CreateEngine().EvaluateDetailed(
            new ProjectArchitectureContext { Language = "C#" },
            [fact]);

        Assert.DoesNotContain(
            outcome.Results,
            result => result.RuleId == "AEG-DES-REPO001");
        Assert.Contains(outcome.Evaluations, evaluation =>
            evaluation.RuleId == "AEG-DES-REPO001"
            && evaluation.Status == RuleEvaluationStatus.InsufficientEvidence);
        Assert.Contains("AEG-DES-REPO001", outcome.Stats.RulesNotEvaluated);
        Assert.Equal(1, outcome.Stats.EvaluationsInsufficientEvidence);
    }

    [Fact]
    public void EvaluateDetailed_does_not_infer_repository_insufficient_evidence_from_arbitrary_missing_metric()
    {
        var fact = new ArchitectureEvaluatorResult(
            "RepositoryPatternEvaluator",
            "HeroRepository")
        {
            Metadata = new Dictionary<string, string>
            {
                ["EvaluationScope"] = "File",
                ["AnalysisComplete"] = bool.TrueString
            }
        };

        var outcome = CreateEngine().EvaluateDetailed(
            new ProjectArchitectureContext { Language = "C#" },
            [fact]);

        Assert.DoesNotContain(
            outcome.Evaluations,
            evaluation => evaluation.RuleId == "AEG-DES-REPO001"
            && evaluation.Status == RuleEvaluationStatus.InsufficientEvidence);
        Assert.Equal(0, outcome.Stats.EvaluationsInsufficientEvidence);
    }

    [Fact]
    public void EvaluateDetailed_applies_field_and_property_naming_rules_across_languages()
    {
        var javaFieldFact = new ArchitectureEvaluatorResult("NamingEvaluator", "Service.java")
        {
            File = "src/Service.java",
            Metrics = new Dictionary<string, double>
            {
                ["FieldNamingCompliance"] = 50
            },
            Metadata = new Dictionary<string, string>
            {
                ["EvaluationScope"] = "File",
                ["FilePath"] = "src/Service.java",
                ["Language"] = "Java",
                ["EvaluationStatus"] = "Evaluated",
                ["FieldsAnalyzed"] = "1",
                ["Evidence.FieldNamingCompliance"] = "Field 'invalidField' violates the Java field naming convention.",
                ["EvidenceLine.FieldNamingCompliance"] = "1",
                ["CodeSnippet.FieldNamingCompliance"] = "public String invalidField;"
            }
        };
        var kotlinPropertyFact = new ArchitectureEvaluatorResult("NamingEvaluator", "Widget.kt")
        {
            File = "src/Widget.kt",
            Metrics = new Dictionary<string, double>
            {
                ["PropertyNamingCompliance"] = 50
            },
            Metadata = new Dictionary<string, string>
            {
                ["EvaluationScope"] = "File",
                ["FilePath"] = "src/Widget.kt",
                ["Language"] = "Kotlin",
                ["EvaluationStatus"] = "Evaluated",
                ["PropertiesAnalyzed"] = "1",
                ["Evidence.PropertyNamingCompliance"] = "Property 'display_name' violates the Kotlin property naming convention.",
                ["EvidenceLine.PropertyNamingCompliance"] = "1",
                ["CodeSnippet.PropertyNamingCompliance"] = "val display_name: String"
            }
        };

        var engine = CreateEngine();
        var javaOutcome = engine.EvaluateDetailed(
            new ProjectArchitectureContext { Language = "Java" },
            [javaFieldFact]);
        var kotlinOutcome = engine.EvaluateDetailed(
            new ProjectArchitectureContext { Language = "Kotlin" },
            [kotlinPropertyFact]);

        Assert.Contains(javaOutcome.Results, result => result.RuleId == "AEG-NAM-R8");
        Assert.Contains(kotlinOutcome.Results, result => result.RuleId == "AEG-NAM-R9");
    }

    private static RuleEngineCore CreateEngine() =>
        new(NullLogger<RuleEngineCore>.Instance, new AegisArchitecturePolicy());
}
