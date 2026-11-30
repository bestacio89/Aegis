namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

public sealed class MediatorContractIndex
{
    internal MediatorContractIndex(
        IReadOnlyList<MediatorContractMatch> messages,
        IReadOnlyList<MediatorContractMatch> handlers,
        IReadOnlyList<MediatorContractMatch> dispatchers,
        IReadOnlyList<MediatorContractMatch> pipelineStages,
        IReadOnlyList<MediatorAmbiguousContract> ambiguousContracts,
        MediatorContractIndexStatus status)
    {
        Messages = messages;
        Handlers = handlers;
        Dispatchers = dispatchers;
        PipelineStages = pipelineStages;
        AmbiguousContracts = ambiguousContracts;
        Status = status;
    }

    public IReadOnlyList<MediatorContractMatch> Messages { get; }

    public IReadOnlyList<MediatorContractMatch> Handlers { get; }

    public IReadOnlyList<MediatorContractMatch> Dispatchers { get; }

    public IReadOnlyList<MediatorContractMatch> PipelineStages { get; }

    public IReadOnlyList<MediatorAmbiguousContract> AmbiguousContracts { get; }

    public MediatorContractIndexStatus Status { get; }
}
