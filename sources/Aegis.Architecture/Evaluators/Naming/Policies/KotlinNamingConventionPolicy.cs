using System.Text.RegularExpressions;

namespace Aegis.Architecture.Evaluators.Naming.Policies;

/// <summary>Kotlin naming rules: PascalCase types and camelCase callable/value declarations.</summary>
public sealed class KotlinNamingConventionPolicy : INamingConventionPolicy
{
    public bool IsValidTypeName(string name) =>
        Regex.IsMatch(name, @"^[A-Z][A-Za-z0-9]*$", RegexOptions.CultureInvariant);

    public bool IsValidInterfaceName(string name) => IsValidTypeName(name);

    public bool IsValidMethodName(string name) =>
        Regex.IsMatch(name, @"^[a-z][A-Za-z0-9]*$", RegexOptions.CultureInvariant);

    public bool IsValidVariableName(string name) =>
        Regex.IsMatch(name, @"^[a-z][A-Za-z0-9]*$", RegexOptions.CultureInvariant);

    public bool IsValidConstantName(string name) =>
        Regex.IsMatch(name, @"^[A-Z][A-Z0-9_]*$", RegexOptions.CultureInvariant);

    public bool IsValidFileName(string name) =>
        Regex.IsMatch(name, @"^[A-Z][A-Za-z0-9]*$", RegexOptions.CultureInvariant);
}
