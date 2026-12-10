using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// Provider-neutral result of matching a constructed type against registered mediator contracts.
/// The constructed identity and handled-message identity remain structural evidence.
/// </summary>
public sealed record MediatorContractMatchResolution
{
    internal MediatorContractMatchResolution(
        MediatorContractMatchStatus status,
        SemanticTypeIdentity? constructedTypeIdentity,
        MediatorContractDefinition? definition,
        SemanticTypeIdentity? handledMessageTypeIdentity,
        IReadOnlyList<MediatorContractDefinition> candidates)
    {
        Status = status;
        ConstructedTypeIdentity = constructedTypeIdentity;
        Definition = definition;
        HandledMessageTypeIdentity = handledMessageTypeIdentity;
        Candidates = candidates;
    }

    public MediatorContractMatchStatus Status { get; }

    public SemanticTypeIdentity? ConstructedTypeIdentity { get; }

    public MediatorContractDefinition? Definition { get; }

    public SemanticTypeIdentity? HandledMessageTypeIdentity { get; }

    public IReadOnlyList<MediatorContractDefinition> Candidates { get; }
}
