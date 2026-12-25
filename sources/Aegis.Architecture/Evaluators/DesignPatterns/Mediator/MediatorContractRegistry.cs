namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;
public sealed class MediatorContractRegistry
{
 private readonly MediatorContractDefinition[] _definitions;
 internal MediatorContractRegistry(IEnumerable<MediatorContractDefinition> definitions)
 {
  _definitions=definitions.OrderBy(x=>x.Language,StringComparer.Ordinal).ThenBy(x=>x.FullyQualifiedName,StringComparer.Ordinal).ThenBy(x=>x.GenericArity).ThenBy(x=>x.Library,StringComparer.Ordinal).ThenBy(x=>x.Role).ToArray();
 }
 public IReadOnlyList<MediatorContractDefinition> Definitions => _definitions;
 public IReadOnlyList<MediatorContractDefinition> FindExact(string language,string fullyQualifiedName,int genericArity) =>
  _definitions.Where(x=>string.Equals(x.Language,language,StringComparison.OrdinalIgnoreCase)&&string.Equals(x.FullyQualifiedName,fullyQualifiedName,StringComparison.Ordinal)&&x.GenericArity==genericArity).ToArray();
 public IReadOnlyList<MediatorContractDefinition> FindBySimpleName(string simpleName,string language) =>
  _definitions.Where(x=>string.Equals(x.Language,language,StringComparison.OrdinalIgnoreCase)&&string.Equals(x.FullyQualifiedName[(x.FullyQualifiedName.LastIndexOf('.')+1)..],simpleName,StringComparison.Ordinal)).ToArray();
}