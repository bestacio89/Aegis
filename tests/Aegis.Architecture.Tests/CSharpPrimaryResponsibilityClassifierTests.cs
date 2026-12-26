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
        var claim = CSharpPrimaryResponsibilityClassifier.Infer(Evidence(
            new(ArchitecturalClassificationEvidenceKind.ApiEndpoint, "endpoint:1")));

        Assert.NotNull(claim);
        Assert.Equal("Api", claim.Value);
        Assert.Equal("csharp.primary.api-endpoint", claim.RuleId);
        Assert.Equal(new ArchitecturalClassificationEvidenceReference(
            ArchitecturalClassificationEvidenceKind.ApiEndpoint, "endpoint:1"),
            Assert.Single(claim.EvidenceReferences));
    }

    [Fact]
    public void Resolved_outbound_request_evidence_establishes_client_responsibility()
    {
        var claim = CSharpPrimaryResponsibilityClassifier.Infer(Evidence(
            new(ArchitecturalClassificationEvidenceKind.ApiClientRequest, "request:1")));

        Assert.NotNull(claim);
        Assert.Equal("Client", claim.Value);
        Assert.Equal("csharp.primary.api-client-request", claim.RuleId);
    }

    [Fact]
    public void Resolved_data_access_evidence_establishes_infrastructure_responsibility()
    {
        var claim = CSharpPrimaryResponsibilityClassifier.Infer(Evidence(
            new(ArchitecturalClassificationEvidenceKind.DataAccess, "data-access:1")));

        Assert.NotNull(claim);
        Assert.Equal("Infrastructure", claim.Value);
        Assert.Equal("csharp.primary.data-access", claim.RuleId);
    }

    [Fact]
    public void Conflicting_primary_evidence_kinds_remain_unclassified()
    {
        var claim = CSharpPrimaryResponsibilityClassifier.Infer(Evidence(
            new(ArchitecturalClassificationEvidenceKind.ApiEndpoint, "endpoint:1"),
            new(ArchitecturalClassificationEvidenceKind.DataAccess, "data-access:1")));

        Assert.Null(claim);
    }

    [Fact]
    public void Ambiguous_project_ownership_prevents_primary_responsibility_claim()
    {
        var claim = CSharpPrimaryResponsibilityClassifier.Infer(Evidence(
            CSharpProjectOwnershipStatus.Ambiguous,
            new(ArchitecturalClassificationEvidenceKind.ApiEndpoint, "endpoint:1")));

        Assert.Null(claim);
    }

    [Fact]
    public void Declaration_only_evidence_does_not_infer_application_or_domain()
    {
        var claim = CSharpPrimaryResponsibilityClassifier.Infer(Evidence(
            new(ArchitecturalClassificationEvidenceKind.Declaration, "declaration:1")));

        Assert.Null(claim);
    }

    [Fact]
    public void Duplicate_evidence_references_are_deduplicated_deterministically()
    {
        var reference = new ArchitecturalClassificationEvidenceReference(
            ArchitecturalClassificationEvidenceKind.ApiEndpoint, "endpoint:1");
        var claim = CSharpPrimaryResponsibilityClassifier.Infer(Evidence(reference, reference));

        Assert.NotNull(claim);
        Assert.Single(claim.EvidenceReferences);
    }

    private static CSharpArchitecturalEvidenceSet Evidence(
        params ArchitecturalClassificationEvidenceReference[] references) =>
        Evidence(CSharpProjectOwnershipStatus.Resolved, references);

    private static CSharpArchitecturalEvidenceSet Evidence(
        CSharpProjectOwnershipStatus ownership,
        params ArchitecturalClassificationEvidenceReference[] references) =>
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
