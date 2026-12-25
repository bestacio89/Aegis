using Aegis.Shared.Architecture.Enums;

namespace Aegis.Shared.Architecture.Models;

/// <summary>
/// One provider-neutral observation of a service registration declaration.
/// This is source evidence, not a claim about runtime container contents.
/// </summary>
public sealed class SemanticRegistrationEvidence
{
    /// <summary>Provider-generated identity for this registration occurrence within its run.</summary>
    public string EvidenceId { get; init; } = string.Empty;

    /// <summary>
    /// Opaque identity for the exact registration call-site or declaration.
    /// It is not necessarily a method or type symbol identity.
    /// </summary>
    public string RegistrationCallSiteId { get; init; } = string.Empty;

    /// <summary>Containing method, initializer, or composition-root symbol when resolved.</summary>
    public string? RegistrationOwnerSymbolId { get; init; }

    /// <summary>Canonical provider-neutral identity of the registered service type, when known.</summary>
    public string? RegisteredServiceTypeIdentity { get; init; }

    /// <summary>Canonical provider-neutral identity of the implementation type, when known.</summary>
    public string? ImplementationTypeIdentity { get; init; }

    public SemanticRegistrationMechanism Mechanism { get; init; }

    public SemanticResolutionStatus ResolutionStatus { get; init; }

    /// <summary>True only when the provider identifies this occurrence as test code.</summary>
    public bool IsTestCode { get; init; }

    public List<SemanticEvidenceProvenance> Provenance { get; init; } = [];
}
