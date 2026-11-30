namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

public sealed class MediatorContractIndex
{
    internal MediatorContractIndex(
        IReadOnlyList<MediatorContractMatch> messages,
        IReadOnlyList<MediatorContractMatch> handlers,
        IReadOnlyList<MediatorAmbiguousContract> ambiguousContracts,
        MediatorContractIndexStatus status)
    {
        Messages = messages;
        Handlers = handlers;
        AmbiguousContracts = ambiguousContracts;
        Status = status;
    }

    public IReadOnlyList<MediatorContractMatch> Messages { get; }

    public IReadOnlyList<MediatorContractMatch> Handlers { get; }

    public IReadOnlyList<MediatorAmbiguousContract> AmbiguousContracts { get; }

    public MediatorContractIndexStatus Status { get; }
}
