using System.Text.Json;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Xunit;

namespace Aegis.Shared.Tests;

public sealed class SemanticRegistrationEvidenceContractTests
{
    [Fact]
    public void Registration_mechanisms_are_distinct_and_have_conservative_default()
    {
        Assert.Equal(SemanticRegistrationMechanism.Unknown, default);
        Assert.NotEqual(
            SemanticRegistrationMechanism.ExplicitTypeMapping,
            SemanticRegistrationMechanism.AssemblyScanning);
        Assert.NotEqual(
            SemanticRegistrationMechanism.SelfRegistration,
            SemanticRegistrationMechanism.Factory);
    }

    [Fact]
    public void Explicit_registration_preserves_call_site_type_identities_and_provenance()
    {
        var evidence = new SemanticRegistrationEvidence
        {
            EvidenceId = "registration:42",
            RegistrationCallSiteId = "callsite:42",
            RegistrationOwnerSymbolId = "symbol:composition-root",
            RegisteredServiceTypeIdentity = "Example.Contracts.IRequestHandler<Example.ReadQuery,Example.ReadResult>",
            ImplementationTypeIdentity = "Example.Application.ReadQueryHandler",
            Mechanism = SemanticRegistrationMechanism.ExplicitTypeMapping,
            ResolutionStatus = SemanticResolutionStatus.Resolved,
            Provenance =
            [
                new SemanticEvidenceProvenance
                {
                    AnalyzerId = "roslyn-csharp",
                    Source = SemanticEvidenceSource.Compiler,
                    FilePath = "Composition/ServiceRegistration.cs",
                    StartLine = 27,
                    StartColumn = 9,
                    Confidence = 1
                }
            ]
        };

        Assert.Equal("callsite:42", evidence.RegistrationCallSiteId);
        Assert.Equal(
            "Example.Contracts.IRequestHandler<Example.ReadQuery,Example.ReadResult>",
            evidence.RegisteredServiceTypeIdentity);
        Assert.Equal("Example.Application.ReadQueryHandler", evidence.ImplementationTypeIdentity);
        Assert.Equal(SemanticResolutionStatus.Resolved, evidence.ResolutionStatus);
        Assert.Equal(27, Assert.Single(evidence.Provenance).StartLine);
    }

    [Fact]
    public void Assembly_scan_evidence_does_not_require_or_invent_individual_type_mappings()
    {
        var evidence = new SemanticRegistrationEvidence
        {
            EvidenceId = "registration:scan",
            RegistrationCallSiteId = "callsite:scan",
            Mechanism = SemanticRegistrationMechanism.AssemblyScanning,
            ResolutionStatus = SemanticResolutionStatus.Resolved
        };

        Assert.Null(evidence.RegisteredServiceTypeIdentity);
        Assert.Null(evidence.ImplementationTypeIdentity);
    }

    [Fact]
    public void Unresolved_factory_registration_preserves_unknown_implementation_and_test_scope()
    {
        var evidence = new SemanticRegistrationEvidence
        {
            EvidenceId = "registration:factory",
            RegistrationCallSiteId = "callsite:factory",
            RegisteredServiceTypeIdentity = "Example.Contracts.IClock",
            Mechanism = SemanticRegistrationMechanism.Factory,
            ResolutionStatus = SemanticResolutionStatus.PartiallyResolved,
            IsTestCode = true
        };

        Assert.Null(evidence.ImplementationTypeIdentity);
        Assert.Equal(SemanticResolutionStatus.PartiallyResolved, evidence.ResolutionStatus);
        Assert.True(evidence.IsTestCode);
    }

    [Fact]
    public void Semantic_run_owns_registration_evidence_as_a_separate_evidence_collection()
    {
        var evidence = new SemanticRegistrationEvidence
        {
            EvidenceId = "registration:self",
            RegistrationCallSiteId = "callsite:self",
            RegisteredServiceTypeIdentity = "Example.Application.Handler",
            ImplementationTypeIdentity = "Example.Application.Handler",
            Mechanism = SemanticRegistrationMechanism.SelfRegistration,
            ResolutionStatus = SemanticResolutionStatus.Resolved
        };

        var run = new SemanticAnalysisRun
        {
            Language = "C#",
            EngineId = "roslyn-csharp",
            Registrations = [evidence]
        };

        Assert.Same(evidence, Assert.Single(run.Registrations));
        Assert.Empty(run.Relationships);
    }

    [Fact]
    public void Registration_evidence_serializes_as_a_provider_neutral_contract()
    {
        var evidence = new SemanticRegistrationEvidence
        {
            EvidenceId = "registration:instance",
            RegistrationCallSiteId = "callsite:instance",
            Mechanism = SemanticRegistrationMechanism.Instance,
            ResolutionStatus = SemanticResolutionStatus.Unresolved
        };

        var json = JsonSerializer.SerializeToElement(evidence);

        Assert.Equal(
            (int)SemanticRegistrationMechanism.Instance,
            json.GetProperty("Mechanism").GetInt32());
        Assert.Equal(
            (int)SemanticResolutionStatus.Unresolved,
            json.GetProperty("ResolutionStatus").GetInt32());
        Assert.Equal("callsite:instance", json.GetProperty("RegistrationCallSiteId").GetString());
    }
}
