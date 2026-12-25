namespace Aegis.Shared.Architecture.Models;

/// <summary>
/// Preserves one literal MSBuild property declaration without evaluating its
/// condition or expanding expressions.
/// </summary>
public sealed record DotNetProjectPropertyDeclaration
{
    public DotNetProjectPropertyDeclaration(
        string name,
        string value,
        string? condition,
        string sourceFile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(value);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceFile);

        Name = name.Trim();
        Value = value;
        Condition = condition;
        SourceFile = Path.GetFullPath(sourceFile);
    }

    public string Name { get; }

    public string Value { get; }

    public string? Condition { get; }

    public string SourceFile { get; }
}
