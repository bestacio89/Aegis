using System.Collections.Immutable;
using System.IO;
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
            new ArchitecturalClassificationEvidenceReference(ArchitecturalClassificationEvidenceKind.ApiEndpoint, "endpoint:1")));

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
            new ArchitecturalClassificationEvidenceReference(ArchitecturalClassificationEvidenceKind.ApiClientRequest, "request:1")));

        Assert.NotNull(claim);
        Assert.Equal("Client", claim.Value);
        Assert.Equal("csharp.primary.api-client-request", claim.RuleId);
    }

    [Fact]
    public void Resolved_data_access_evidence_establishes_infrastructure_responsibility()
    {
        var claim = CSharpPrimaryResponsibilityClassifier.Infer(Evidence(
            new ArchitecturalClassificationEvidenceReference(ArchitecturalClassificationEvidenceKind.DataAccess, "data-access:1")));

        Assert.NotNull(claim);
        Assert.Equal("Infrastructure", claim.Value);
        Assert.Equal("csharp.primary.data-access", claim.RuleId);
    }

    [Fact]
    public void Conflicting_primary_evidence_kinds_remain_unclassified()
    {
        var claim = CSharpPrimaryResponsibilityClassifier.Infer(Evidence(
            new ArchitecturalClassificationEvidenceReference(ArchitecturalClassificationEvidenceKind.ApiEndpoint, "endpoint:1"),
            new ArchitecturalClassificationEvidenceReference(ArchitecturalClassificationEvidenceKind.DataAccess, "data-access:1")));

        Assert.Null(claim);
    }

    [Fact]
    public void Ambiguous_project_ownership_prevents_primary_responsibility_claim()
    {
        var claim = CSharpPrimaryResponsibilityClassifier.Infer(EvidenceWithOwnership(
            CSharpProjectOwnershipStatus.Ambiguous,
            new ArchitecturalClassificationEvidenceReference(ArchitecturalClassificationEvidenceKind.ApiEndpoint, "endpoint:1")));

        Assert.Null(claim);
    }

    [Fact]
    public void Declaration_only_evidence_does_not_infer_application_or_domain()
    {
        var claim = CSharpPrimaryResponsibilityClassifier.Infer(Evidence(
            new ArchitecturalClassificationEvidenceReference(ArchitecturalClassificationEvidenceKind.Declaration, "declaration:1")));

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


    [Fact]
    public void Classifier_projects_resolved_endpoint_evidence_into_membership_primary_claim()
    {
        const string projectDirectory = "/workspace/src/Api";
        var projectPath = Path.Combine(projectDirectory, "Api.csproj");
        var component = new ArchitectureComponentContext
        {
            Id = "api-project",
            Name = "Api",
            QualifiedName = "Api",
            Language = "C#",
            ComponentKind = "Project",
            BuildModuleName = "Api",
            BuildModulePath = projectDirectory
        };
        var context = new ProjectArchitectureContext
        {
            RootPath = "/workspace",
            ArchitectureComponents = [component],
            DotNetProjectConfigurations = new DotNetProjectConfigurationRegistry(
                ImmutableArray.Create(new DotNetProjectConfigurationSnapshot(
                    projectPath,
                    "Microsoft.NET.Sdk.Web",
                    DotNetConfigurationEvidenceStatus.Resolved))),
            SemanticAnalysisRuns =
            [
                new SemanticAnalysisRun
                {
                    RunId = "api-semantic-run",
                    Language = "C#",
                    ProjectPath = projectDirectory,
                    Status = SemanticAnalysisStatus.Completed,
                    AnalyzedFileCount = 1
                }
            ],
            ServerApiEndpointDiscoveryRegistry = new ServerApiEndpointDiscoveryRegistry(
            [
                new ApiEndpointEvidence
                {
                    EvidenceId = "endpoint:api",
                    Language = "C#",
                    ModulePath = projectDirectory,
                    SourceFile = Path.Combine(projectDirectory, "Endpoints.cs"),
                    ResolutionStatus = ApiEndpointResolutionStatus.Resolved
                }
            ])
        };

        ArchitecturalComponentClassifier.Classify(context);

        var membership = Assert.Single(context.ArchitecturalComponentMemberships);
        Assert.Equal("Api", membership.PrimaryResponsibility?.Value);
        Assert.Equal("csharp.primary.api-endpoint", membership.PrimaryResponsibility?.RuleId);
        Assert.Equal(ArchitectureClassificationSource.Evidence, membership.ClassificationSource);
        Assert.Equal("Api", Assert.Single(context.ArchitecturalComponents).Role);
    }

    [Fact]
    public void Incomplete_semantic_coverage_prevents_primary_responsibility_claim()
    {
        var evidence = Evidence(
            new ArchitecturalClassificationEvidenceReference(ArchitecturalClassificationEvidenceKind.ApiEndpoint, "endpoint:1")) with
        {
            SemanticCoverageComplete = false
        };

        Assert.Null(CSharpPrimaryResponsibilityClassifier.Infer(evidence));
    }

    private static CSharpArchitecturalEvidenceSet Evidence(
        params ArchitecturalClassificationEvidenceReference[] references) =>
        EvidenceWithOwnership(CSharpProjectOwnershipStatus.Resolved, references);

    private static CSharpArchitecturalEvidenceSet EvidenceWithOwnership(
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
