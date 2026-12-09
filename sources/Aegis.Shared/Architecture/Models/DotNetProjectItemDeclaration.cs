using System.Collections.Immutable;

namespace Aegis.Shared.Architecture.Models;

/// <summary>
/// Preserves one MSBuild item declaration, including its operation and
/// metadata, without evaluating conditions or expanding item expressions.
/// </summary>
public sealed record DotNetProjectItemDeclaration
{
    public DotNetProjectItemDeclaration(
        string itemType,
        string? include,
        string? update,
        string? remove,
        string? condition,
        string sourceFile,
        IEnumerable<KeyValuePair<string, string>>? metadata = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(itemType);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceFile);

        ItemType = itemType.Trim();
        Include = include;
        Update = update;
        Remove = remove;
        Condition = condition;
        SourceFile = Path.GetFullPath(sourceFile);
        Metadata = metadata?.ToImmutableDictionary(
            pair => pair.Key,
            pair => pair.Value,
            StringComparer.OrdinalIgnoreCase)
            ?? ImmutableDictionary<string, string>.Empty.WithComparers(StringComparer.OrdinalIgnoreCase);
    }

    public string ItemType { get; }

    public string? Include { get; }

    public string? Update { get; }

    public string? Remove { get; }

    public string? Condition { get; }

    public string SourceFile { get; }

    public ImmutableDictionary<string, string> Metadata { get; }
}
