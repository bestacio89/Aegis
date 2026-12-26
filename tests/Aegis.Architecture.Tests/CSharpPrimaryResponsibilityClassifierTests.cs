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


    [Fact]
    public void Classifier_projects_resolved_endpoint_evidence_into_membership_primary_claim()
    {
        var projectPath = "/workspace/src/Api/Api.csproj";
        var projectDirectory = "/workspace/src/Api";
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
    public void Aggregator_rejects_unresolved_and_out_of_project_endpoint_observations()
    {
        var projectPath = "/workspace/src/Api/Api.csproj";
        var projectDirectory = "/workspace/src/Api";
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
            ServerApiEndpointDiscoveryRegistry = new ServerApiEndpointDiscoveryRegistry(
            [
                new ApiEndpointEvidence
                {
                    EvidenceId = "endpoint:unresolved",
                    Language = "C#",
                    ModulePath = projectDirectory,
                    SourceFile = Path.Combine(projectDirectory, "Dynamic.cs"),
                    ResolutionStatus = ApiEndpointResolutionStatus.Dynamic
                },
                new ApiEndpointEvidence
                {
                    EvidenceId = "endpoint:external",
                    Language = "C#",
                    ModulePath = projectDirectory,
                    SourceFile = "/workspace/other/External.cs",
                    ResolutionStatus = ApiEndpointResolutionStatus.Resolved
                }
            ])
        };

        var evidence = CSharpArchitecturalEvidenceAggregator.Aggregate(context, component);

        Assert.Empty(evidence.EvidenceReferences);
        Assert.Null(CSharpPrimaryResponsibilityClassifier.Infer(evidence));
    }


    [Fact]
    public void Aggregator_projects_only_resolved_project_owned_client_and_data_access_evidence()
    {
        var projectDirectory = "/workspace/src/Api";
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
                    Path.Combine(projectDirectory, "Api.csproj"),
                    "Microsoft.NET.Sdk",
                    DotNetConfigurationEvidenceStatus.Resolved))),
            ApiClientRequestDiscoveryRegistry = new ApiClientRequestDiscoveryRegistry(
            [
                new ApiClientRequestEvidence
                {
                    EvidenceId = "request:resolved",
                    Language = "C#",
                    ModulePath = projectDirectory,
                    SourceFile = Path.Combine(projectDirectory, "ApiClient.cs"),
                    ResolutionStatus = ApiClientRequestResolutionStatus.Resolved
                },
                new ApiClientRequestEvidence
                {
                    EvidenceId = "request:dynamic",
                    Language = "C#",
                    ModulePath = projectDirectory,
                    SourceFile = Path.Combine(projectDirectory, "DynamicClient.cs"),
                    ResolutionStatus = ApiClientRequestResolutionStatus.Dynamic
                }
            ]),
            DataAccessEvidenceRegistry = new IntegrationEvidenceRegistry<DataAccessEvidence>(
            [
                new DataAccessEvidence
                {
                    EvidenceId = "data-access:resolved",
                    Language = "C#",
                    ModulePath = projectDirectory,
                    SourceFile = Path.Combine(projectDirectory, "Repository.cs"),
                    ResolutionStatus = IntegrationEvidenceResolutionStatus.Resolved
                }
            ])
        };

        var evidence = CSharpArchitecturalEvidenceAggregator.Aggregate(context, component);

        Assert.Contains(evidence.EvidenceReferences, reference =>
            reference.Kind == ArchitecturalClassificationEvidenceKind.ApiClientRequest
            && reference.EvidenceId == "request:resolved");
        Assert.DoesNotContain(evidence.EvidenceReferences, reference =>
            reference.EvidenceId == "request:dynamic");
        Assert.Contains(evidence.EvidenceReferences, reference =>
            reference.Kind == ArchitecturalClassificationEvidenceKind.DataAccess
            && reference.EvidenceId == "data-access:resolved");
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
