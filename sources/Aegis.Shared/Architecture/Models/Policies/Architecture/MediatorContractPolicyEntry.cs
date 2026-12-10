namespace Aegis.Shared.Architecture.Models.Policies.Architecture;
public sealed class MediatorContractPolicyEntry
{
 public string Language { get; set; } = string.Empty;
 public string Library { get; set; } = string.Empty;
 public string? PackageId { get; set; }
 public string? VersionRange { get; set; }
 public string Role { get; set; } = string.Empty;
 public string? MessageKind { get; set; }
 public string FullyQualifiedName { get; set; } = string.Empty;
 public int GenericArity { get; set; }
 public int? HandledMessageTypeArgumentPosition { get; set; }
 public string? SourceNote { get; set; }
}