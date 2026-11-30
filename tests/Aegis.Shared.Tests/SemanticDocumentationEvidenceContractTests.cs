using System.Text.Json;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Xunit;

namespace Aegis.Shared.Tests;

public sealed class SemanticDocumentationEvidenceContractTests
{
    [Fact]
    public void Documentation_evidence_defaults_to_unavailable_and_empty_run_collection()
    {
        Assert.Equal(
            SemanticDocumentationAssociationStatus.Unavailable,
            new SemanticDocumentationEvidence().AssociationStatus);
        Assert.Empty(new SemanticAnalysisRun().DocumentationEvidence);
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

        var restored = JsonSerializer.Deserialize<SemanticAnalysisRun>(JsonSerializer.Serialize(run));

        Assert.NotNull(restored);
        Assert.Collection(
            restored!.DocumentationEvidence,
            evidence => Assert.Equal(
                SemanticDocumentationAssociationStatus.Documented,
                evidence.AssociationStatus),
            evidence => Assert.Equal(
                SemanticDocumentationAssociationStatus.Undocumented,
                evidence.AssociationStatus));
        Assert.Contains("documentation-evidence", restored.Capabilities);
    }
}
