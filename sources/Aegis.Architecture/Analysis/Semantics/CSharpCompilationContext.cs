using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Aegis.Architecture.Analysis.Semantics;

/// <summary>
/// Immutable owner of one target-scoped Roslyn compilation and its exact syntax trees.
/// Target selection and reference resolution are performed by the caller.
/// </summary>
internal sealed class CSharpCompilationContext
{
    public CSharpCompilationContext(
        CSharpCompilation compilation,
        string? targetName = null)
    {
        ArgumentNullException.ThrowIfNull(compilation);
        Compilation = compilation;
        TargetName = targetName;
        SyntaxTrees = Array.AsReadOnly(compilation.SyntaxTrees.ToArray());
    }

    public CSharpCompilation Compilation { get; }

    public IReadOnlyList<SyntaxTree> SyntaxTrees { get; }

    public string? TargetName { get; }

    public SemanticModel GetSemanticModel(SyntaxTree syntaxTree) =>
        Compilation.GetSemanticModel(syntaxTree, ignoreAccessibility: true);
}
