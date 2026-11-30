using System.Text.Json;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using FluentAssertions;
using Xunit;

namespace Aegis.Shared.Tests;

public sealed class SemanticDocumentationEvidenceContractTests
{
    [Fact]
    public void Documentation_evidence_defaults_to_unavailable_and_empty_run_collection()
    {
        var evidence = new SemanticDocumentationEvidence();
        var run = new SemanticAnalysisRun();

        evidence.AssociationStatus.Should().Be(SemanticDocumentationAssociationStatus.Unavailable);
        run.DocumentationEvidence.Should().BeEmpty();
    }

    [Fact]
    public void Documentation_evidence_round_trips_with_run_provenance()
    {
        var run = new SemanticAnalysisRun
        {
            RunId = "documentation-run",
            Language = "C#",
            EngineId = "roslyn-csharp",
            ProjectPath = Path.GetTempPath(),
            Status = SemanticAnalysisStatus.Completed,
            Capabilities = ["symbols", "documentation-evidence"],
            DocumentationEvidence =
            [
                new SemanticDocumentationEvidence
                {
                    SymbolId = "symbol-1",
                    FilePath = Path.Combine(Path.GetTempPath(), "Service.cs"),
                    StartLine = 12,
                    StartColumn = 5,
                    AssociationStatus = SemanticDocumentationAssociationStatus.Documented,
                    SyntaxKind = "XmlDocumentation"
                },
                new SemanticDocumentationEvidence
                {
                    SymbolId = "symbol-2",
                    FilePath = Path.Combine(Path.GetTempPath(), "Service.cs"),
                    StartLine = 18,
                    StartColumn = 5,
                    AssociationStatus = SemanticDocumentationAssociationStatus.Undocumented,
                    SyntaxKind = "XmlDocumentation"
                }
            ]
        };

        var json = JsonSerializer.Serialize(run);
        var restored = JsonSerializer.Deserialize<SemanticAnalysisRun>(json);

        restored.Should().NotBeNull();
        restored!.DocumentationEvidence.Should().HaveCount(2);
        restored.DocumentationEvidence[0].AssociationStatus
            .Should().Be(SemanticDocumentationAssociationStatus.Documented);
        restored.DocumentationEvidence[1].AssociationStatus
            .Should().Be(SemanticDocumentationAssociationStatus.Undocumented);
        restored.Capabilities.Should().Contain("documentation-evidence");
    }

    [Fact]
    public void Documentation_evidence_states_remain_distinct()
    {
        Enum.GetValues<SemanticDocumentationAssociationStatus>()
            .Should().BeEquivalentTo(
            [
                SemanticDocumentationAssociationStatus.Unavailable,
                SemanticDocumentationAssociationStatus.Documented,
                SemanticDocumentationAssociationStatus.Undocumented,
                SemanticDocumentationAssociationStatus.Ambiguous
            ]);
    }
}
