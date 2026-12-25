namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;
public sealed record MediatorContractDefinition
{
 public required string Language { get; init; }
 public required string Library { get; init; }
 public string? PackageId { get; init; }
 public string? VersionRange { get; init; }
 public required MediatorContractRole Role { get; init; }
 public MediatorMessageKind MessageKind { get; init; } = MediatorMessageKind.Unknown;
 public required string FullyQualifiedName { get; init; }
 public int GenericArity { get; init; }
 public int? HandledMessageTypeArgumentPosition { get; init; }
 public string? SourceNote { get; init; }
 public MediatorContractDefinitionSource Source { get; init; }
}