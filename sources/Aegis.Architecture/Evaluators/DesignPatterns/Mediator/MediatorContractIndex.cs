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
        IReadOnlyList<MediatorDispatchCallMatch> dispatchCalls,
        IReadOnlyList<MediatorDirectHandlerCallMatch> directHandlerCalls,
        MediatorContractIndexStatus status,
        int semanticCallCorrelationUnavailableCount = 0,
        int semanticCallCorrelationAmbiguousCount = 0)
    {
        Messages = messages;
        Handlers = handlers;
        Dispatchers = dispatchers;
        PipelineStages = pipelineStages;
        AmbiguousContracts = ambiguousContracts;
        RegistrationMatches = registrationMatches;
        DispatchCalls = dispatchCalls;
        DirectHandlerCalls = directHandlerCalls;
        Status = status;
        SemanticCallCorrelationUnavailableCount = semanticCallCorrelationUnavailableCount;
        SemanticCallCorrelationAmbiguousCount = semanticCallCorrelationAmbiguousCount;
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

    /// <summary>
    /// Resolved source call sites whose target method belongs to a registered dispatcher
    /// contract or a compiler-confirmed implementation of one. This is not runtime proof.
    /// </summary>
    public IReadOnlyList<MediatorDispatchCallMatch> DispatchCalls { get; }

    /// <summary>
    /// Resolved source call sites that directly invoke a registered handler contract member
    /// or its compiler-confirmed concrete implementation. This is not runtime execution proof.
    /// </summary>
    public IReadOnlyList<MediatorDirectHandlerCallMatch> DirectHandlerCalls { get; }

    /// <summary>Call occurrences whose mediator relationship could not be established.</summary>
    public int SemanticCallCorrelationUnavailableCount { get; }

    /// <summary>Call occurrences with multiple viable mediator contract correlations.</summary>
    public int SemanticCallCorrelationAmbiguousCount { get; }

    public MediatorContractIndexStatus Status { get; }
}
