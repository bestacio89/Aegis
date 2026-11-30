namespace Aegis.Architecture.Evaluators.Naming.Analysis;

/// <summary>Semantic naming projection plus diagnostics for excluded evidence.</summary>
public sealed record SemanticNamingProjection(
    IReadOnlyDictionary<string, IReadOnlyList<NamingDeclaration>> DeclarationsByFile,
    IReadOnlyList<NamingAnalysisDiagnostic> Diagnostics)
{
    public IReadOnlyList<NamingDeclaration> ForFile(string filePath) =>
        DeclarationsByFile.TryGetValue(Path.GetFullPath(filePath), out var declarations)
            ? declarations
            : Array.Empty<NamingDeclaration>();
}
