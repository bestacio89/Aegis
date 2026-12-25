namespace Aegis.Shared.Architecture.Models.Policies.Architecture;

/// <summary>
/// Explicit policy identity for a Python repository abstraction. A declaration
/// is not classified as a repository contract from its name alone.
/// </summary>
public sealed record PythonRepositoryContractDefinition
{
    public required string FullyQualifiedName { get; init; }

    public int GenericArity { get; init; }
}
