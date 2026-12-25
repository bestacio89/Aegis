using System.Text.Json;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Xunit;

namespace Aegis.Shared.Tests;

public sealed class SemanticResolutionStatusContractTests
{
    [Fact]
    public void Existing_numeric_values_remain_stable_and_ambiguous_is_appended()
    {
        Assert.Equal(0, (int)SemanticResolutionStatus.NotApplicable);
        Assert.Equal(1, (int)SemanticResolutionStatus.Resolved);
        Assert.Equal(2, (int)SemanticResolutionStatus.PartiallyResolved);
        Assert.Equal(3, (int)SemanticResolutionStatus.Unresolved);
        Assert.Equal(4, (int)SemanticResolutionStatus.Ambiguous);
    }

    [Theory]
    [InlineData(SemanticResolutionStatus.NotApplicable)]
    [InlineData(SemanticResolutionStatus.Resolved)]
    [InlineData(SemanticResolutionStatus.PartiallyResolved)]
    [InlineData(SemanticResolutionStatus.Unresolved)]
    [InlineData(SemanticResolutionStatus.Ambiguous)]
    public void Resolution_status_round_trips_through_json(SemanticResolutionStatus status)
    {
        var relationship = new SemanticRelationship
        {
            Id = "relationship",
            ResolutionStatus = status
        };

        var json = JsonSerializer.Serialize(relationship);
        var deserialized = JsonSerializer.Deserialize<SemanticRelationship>(json);

        Assert.NotNull(deserialized);
        Assert.Equal(status, deserialized.ResolutionStatus);
    }

    [Fact]
    public void Ambiguous_relationship_remains_ambiguous_through_evidence_and_normalization_registries()
    {
        var projectPath = Path.Combine(Path.GetTempPath(), "aegis", "python-ambiguity");
        var source = new SemanticSymbol
        {
            Id = "source",
            QualifiedName = "sample.Consumer",
            Language = "Python",
            ProjectPath = projectPath,
            FilePath = Path.Combine(projectPath, "consumer.py"),
            Origin = SemanticSymbolOrigin.Source
        };
        var firstCandidate = new SemanticSymbol
        {
            Id = "candidate-a",
            QualifiedName = "sample.handlers.FirstHandler",
            Language = "Python",
            ProjectPath = projectPath,
            FilePath = Path.Combine(projectPath, "handlers.py"),
            Origin = SemanticSymbolOrigin.Source
        };
        var secondCandidate = new SemanticSymbol
        {
            Id = "candidate-b",
            QualifiedName = "sample.handlers.SecondHandler",
            Language = "Python",
            ProjectPath = projectPath,
            FilePath = Path.Combine(projectPath, "handlers.py"),
            Origin = SemanticSymbolOrigin.Source
        };
        var relationship = new SemanticRelationship
        {
            Id = "ambiguous-call",
            SourceSymbolId = source.Id,
            UnresolvedTarget = "sample.handlers.Handler.handle; candidates: FirstHandler.handle, SecondHandler.handle",
            Kind = SemanticRelationshipKind.Calls,
            ResolutionStatus = SemanticResolutionStatus.Ambiguous
        };
        var run = new SemanticAnalysisRun
        {
            RunId = "python-ambiguous-run",
            Language = "Python",
            EngineId = "python-fixture",
            ProjectPath = projectPath,
            Status = SemanticAnalysisStatus.Completed,
            Symbols = [source, firstCandidate, secondCandidate],
            Relationships = [relationship]
        };

        var relationshipRegistry = SemanticRelationshipEvidenceRegistry.Create([run]);
        var symbolIndex = SemanticSymbolIndex.Create([run]);
        var normalizedRegistry = SemanticRelationshipNormalizationRegistry.Create(
            relationshipRegistry,
            symbolIndex);

        var evidence = Assert.Single(relationshipRegistry.Evidence);
        var normalized = Assert.Single(normalizedRegistry.Evidence);

        Assert.Same(relationship, evidence.Relationship);
        Assert.Equal(SemanticResolutionStatus.Ambiguous, evidence.Relationship.ResolutionStatus);
        Assert.Equal(SemanticResolutionStatus.Ambiguous, normalized.ResolutionStatus);
        Assert.NotNull(normalized.Source);
        Assert.Null(normalized.Target);
        Assert.Null(normalized.TargetIdentity);
        Assert.Null(relationship.TargetSymbolId);
        Assert.Contains("FirstHandler.handle", relationship.UnresolvedTarget, StringComparison.Ordinal);
        Assert.Contains("SecondHandler.handle", relationship.UnresolvedTarget, StringComparison.Ordinal);
    }
}
