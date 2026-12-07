namespace Aegis.Architecture.Analysis.Classification;

/// <summary>
/// Normalizes language-native architectural vocabulary into canonical roles.
/// This type classifies naming signals only; it does not establish semantic
/// resolution or promote unresolved evidence.
/// </summary>
internal static class ArchitecturalRoleTaxonomy
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Vocabulary =
        new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["C#"] = CreateVocabulary(),
            ["CSharp"] = CreateVocabulary(),
            ["Kotlin"] = CreateVocabulary(),
            ["TypeScript"] = CreateVocabulary(),
            ["JavaScript"] = CreateVocabulary(),
            ["Python"] = CreateVocabulary()
        };

    public static TaxonomyInference Infer(
        string language,
        IEnumerable<string?> identities)
    {
        if (!Vocabulary.TryGetValue(language, out var vocabulary))
            return TaxonomyInference.NotApplicable;

        var roles = identities
            .Where(identity => !string.IsNullOrWhiteSpace(identity))
            .SelectMany(identity => identity!.Split(
                ['.', '/', '\\', '-', '_'],
                StringSplitOptions.RemoveEmptyEntries))
            .Select(token => token.Trim())
            .Where(token => vocabulary.ContainsKey(token))
            .Select(token => vocabulary[token])
            .Distinct(StringComparer.Ordinal)
            .OrderBy(role => role, StringComparer.Ordinal)
            .ToArray();

        return roles.Length switch
        {
            0 => TaxonomyInference.NotApplicable,
            1 => new TaxonomyInference(roles[0], false, true, roles),
            _ => new TaxonomyInference(null, true, true, roles)
        };
    }

    private static IReadOnlyDictionary<string, string> CreateVocabulary()
    {
        var vocabulary = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        Add(vocabulary, "Domain", "domain", "aggregates", "valueobjects", "rules", "specifications", "events");
        Add(vocabulary, "Application", "application");
        Add(vocabulary, "Business", "business", "usecase", "usecases", "handler", "handlers", "workflow", "workflows");
        Add(vocabulary, "Services", "service", "services", "processor", "processors", "worker", "workers", "job", "jobs");
        Add(vocabulary, "Infrastructure", "infrastructure", "persistence", "database", "repository", "repositories", "orm", "messaging", "integration", "integrations");
        Add(vocabulary, "Presentation", "presentation", "rest", "graphql", "controller", "controllers", "frontend", "ui", "view", "views", "endpoint", "endpoints");
        Add(vocabulary, "Contracts", "contracts", "contract", "dto", "dtos", "request", "requests", "response", "responses", "command", "commands", "query", "queries");
        Add(vocabulary, "Api", "api");
        Add(vocabulary, "Client", "client", "clients");
        Add(vocabulary, "Consumer", "consumer", "consumers");
        Add(vocabulary, "Shared", "shared");
        Add(vocabulary, "Tests", "test", "tests");
        Add(vocabulary, "Library", "library");

        return vocabulary;
    }

    private static void Add(
        IDictionary<string, string> vocabulary,
        string role,
        params string[] aliases)
    {
        foreach (var alias in aliases)
            vocabulary.Add(alias, role);
    }

    internal sealed record TaxonomyInference(
        string? Role,
        bool IsAmbiguous,
        bool IsApplicable,
        IReadOnlyList<string> Roles)
    {
        public static TaxonomyInference NotApplicable { get; } = new(null, false, false, []);
    }
}
