namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// Normalized identity for a constructed C# interface type as emitted by Roslyn.
/// This parser is intentionally scoped to the C# mediator adapter boundary.
/// </summary>
internal sealed record CSharpConstructedContractIdentity(
    string DefinitionName,
    IReadOnlyList<string> TypeArguments)
{
    public int GenericArity => TypeArguments.Count;

    public static bool TryParse(string? qualifiedTypeName, out CSharpConstructedContractIdentity identity)
    {
        identity = null!;
        if (string.IsNullOrWhiteSpace(qualifiedTypeName))
            return false;

        var value = qualifiedTypeName.Trim();
        var openingBracket = value.IndexOf('<');
        if (openingBracket < 0)
        {
            if (value.Contains('>'))
                return false;

            var definitionName = NormalizeDefinitionName(value);
            if (definitionName.Length == 0)
                return false;

            identity = new CSharpConstructedContractIdentity(definitionName, Array.Empty<string>());
            return true;
        }

        if (!value.EndsWith('>'))
            return false;

        var definition = NormalizeDefinitionName(value[..openingBracket]);
        if (definition.Length == 0)
            return false;

        var argumentsText = value[(openingBracket + 1)..^1];
        if (!TrySplitTypeArguments(argumentsText, out var arguments))
            return false;

        identity = new CSharpConstructedContractIdentity(definition, Array.AsReadOnly(arguments));
        return true;
    }

    private static string NormalizeDefinitionName(string value)
    {
        var normalized = value.Trim();
        return normalized.StartsWith("global::", StringComparison.Ordinal)
            ? normalized["global::".Length..]
            : normalized;
    }

    private static bool TrySplitTypeArguments(string argumentsText, out string[] arguments)
    {
        var result = new List<string>();
        var depth = 0;
        var start = 0;

        for (var index = 0; index < argumentsText.Length; index++)
        {
            switch (argumentsText[index])
            {
                case '<':
                    depth++;
                    break;
                case '>':
                    depth--;
                    if (depth < 0)
                    {
                        arguments = [];
                        return false;
                    }
                    break;
                case ',' when depth == 0:
                    if (!AddArgument(argumentsText, start, index, result))
                    {
                        arguments = [];
                        return false;
                    }
                    start = index + 1;
                    break;
            }
        }

        if (depth != 0 || !AddArgument(argumentsText, start, argumentsText.Length, result))
        {
            arguments = [];
            return false;
        }

        arguments = result.ToArray();
        return true;
    }

    private static bool AddArgument(string value, int start, int end, ICollection<string> arguments)
    {
        var argument = value[start..end].Trim();
        if (argument.Length == 0)
            return false;

        arguments.Add(argument);
        return true;
    }
}
