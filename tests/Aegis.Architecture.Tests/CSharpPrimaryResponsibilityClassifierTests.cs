using Aegis.Architecture.Analysis.Classification;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class CSharpPrimaryResponsibilityClassifierTests
{
    [Fact]
    public void Resolved_server_endpoint_evidence_establishes_api_responsibility()
    {
        var evidence = Evidence(
            new ArchitecturalClassificationEvidenceReference(
                ArchitecturalClassificationEvidenceKind.ApiEndpoint,
                "endpoint:1"));

        var claim = CSharpPrimaryResponsibilityClassifier.Infer(evidence);

        Assert.NotNull(claim);
        Assert.Equal("Api", claim.Value);
        Assert.Equal("csharp.primary.api-endpoint", claim.RuleId);
        Assert.Equal(
            new ArchitecturalClassificationEvidenceReference(
                ArchitecturalClassificationEvidenceKind.ApiEndpoint,
                "endpoint:1"),
            Assert.Single(claim.EvidenceReferences));
    }

    [Fact]
    public void Resolved_outbound_request_evidence_establishes_client_responsibility()
    {
        var evidence = Evidence(
            new ArchitecturalClassificationEvidenceReference(
                ArchitecturalClassificationEvidenceKind.ApiClientRequest,
                "request:1"));

        var claim = CSharpPrimaryResponsibilityClassifier.Infer(evidence);

        Assert.NotNull(claim);
        Assert.Equal("Client", claim.Value);
        Assert.Equal("csharp.primary.api-client-request", claim.RuleId);
    }

    [Fact]
    public void Resolved_data_access_evidence_establishes_infrastructure_responsibility()
    {
        var evidence = Evidence(
            new ArchitecturalClassificationEvidenceReference(
                ArchitecturalClassificationEvidenceKind.DataAccess,
                "data-access:1"));

        var claim = CSharpPrimaryResponsibilityClassifier.Infer(evidence);

        Assert.NotNull(claim);
        Assert.Equal("Infrastructure", claim.Value);
        Assert.Equal("csharp.primary.data-access", claim.RuleId);
    }

    [Fact]
    public void Conflicting_primary_evidence_kinds_remain_unclassified()
    {
        var evidence = Evidence(
            new ArchitecturalClassificationEvidenceReference(
                ArchitecturalClassificationEvidenceKind.ApiEndpoint,
                "endpoint:1"),
            new ArchitecturalClassificationEvidenceReference(
                ArchitecturalClassificationEvidenceKind.DataAccess,
                "data-access:1"));

        var claim = CSharpPrimaryResponsibilityClassifier.Infer(evidence);

        Assert.Null(claim);
    }

    [Fact]
    public void Missing_project_ownership_prevents_primary_responsibility_claim()
    {
        var evidence = Evidence(
            new ArchitecturalClassificationEvidenceReference(
                ArchitecturalClassificationEvidenceKind.ApiEndpoint,
                "endpoint:1"),
            ownership: CSharpProjectOwnershipStatus.Ambiguous);

        var claim = CSharpPrimaryResponsibilityClassifier.Infer(evidence);

        Assert.Null(claim);
    }

    [Fact]
    public void Declaration_only_evidence_does_not_infer_application_or_domain()
    {
        var evidence = Evidence(
            new ArchitecturalClassificationEvidenceReference(
                ArchitecturalClassificationEvidenceKind.Declaration,
                "declaration:1"));

        var claim = CSharpPrimaryResponsibilityClassifier.Infer(evidence);

        Assert.Null(claim);
    }

    [Fact]
    public void Duplicate_evidence_references_are_deduplicated_deterministically()
    {
        var reference = new ArchitecturalClassificationEvidenceReference(
            ArchitecturalClassificationEvidenceKind.ApiEndpoint,
            "endpoint:1");
        var evidence = Evidence(reference, reference);

        var claim = CSharpPrimaryResponsibilityClassifier.Infer(evidence);

        Assert.NotNull(claim);
        Assert.Single(claim.EvidenceReferences);
    }

    private static CSharpArchitecturalEvidenceSet Evidence(
        params ArchitecturalClassificationEvidenceReference[] references) =>
        Evidence(references, CSharpProjectOwnershipStatus.Resolved);

    private static CSharpArchitecturalEvidenceSet Evidence(
        ArchitecturalClassificationEvidenceReference[] references,
        CSharpProjectOwnershipStatus ownership) =>
        new()
        {
            CodeComponentId = "api-project",
            ProjectOwnershipStatus = ownership,
            ProjectPath = ownership == CSharpProjectOwnershipStatus.Resolved
                ? "/workspace/src/Api/Api.csproj"
                : null,
            SemanticCoverageComplete = true,
            EvidenceReferences = references
        };
}
