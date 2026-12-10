namespace Aegis.Architecture.Evaluators.DesignPatterns.Repository;

/// <summary>
/// Repository contract matches with explicit ambiguity and coverage state.
/// </summary>
public sealed record PythonRepositoryContractIndex(
    IReadOnlyList<PythonRepositoryContractMatch> Matches,
    IReadOnlyList<PythonRepositoryContractAmbiguity> Ambiguities,
    bool IsComplete)
{
    public IReadOnlyList<PythonRepositoryConsumerMatch> Consumers { get; init; } = [];
    public IReadOnlyList<PythonRepositoryConsumerAmbiguity> ConsumerAmbiguities { get; init; } = [];
}
