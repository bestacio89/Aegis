namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

public sealed class MediatorContractIndex
{
    internal MediatorContractIndex(
        IReadOnlyList<MediatorContractMatch> messages,
        IReadOnlyList<MediatorContractMatch> handlers,
        IReadOnlyList<MediatorContractMatch> dispatchers,
        IReadOnlyList<MediatorContractMatch> pipelineStages,
        IReadOnlyList<MediatorAmbiguousContract> ambiguousContracts,
        IReadOnlyList<MediatorRegistrationMatch> registrationMatches,
        MediatorContractIndexStatus status)
    {
        Messages = messages;
        Handlers = handlers;
        Dispatchers = dispatchers;
        PipelineStages = pipelineStages;
        AmbiguousContracts = ambiguousContracts;
        RegistrationMatches = registrationMatches;
        Status = status;
    }

    public IReadOnlyList<MediatorContractMatch> Messages { get; }

    public IReadOnlyList<MediatorContractMatch> Handlers { get; }

    public IReadOnlyList<MediatorContractMatch> Dispatchers { get; }

    public IReadOnlyList<MediatorContractMatch> PipelineStages { get; }

    public IReadOnlyList<MediatorAmbiguousContract> AmbiguousContracts { get; }

    /// <summary>
    /// Source registration occurrences correlated to resolved handler contracts.
    /// Entries do not establish runtime resolution, dispatch, or execution.
    /// </summary>
    public IReadOnlyList<MediatorRegistrationMatch> RegistrationMatches { get; }

    public MediatorContractIndexStatus Status { get; }
}
