using Aegis.Architecture.Analysis.Semantics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class CSharpCompilationContextTests
{
    [Fact]
    public void Constructor_Preserves_exact_compilation_and_syntax_tree_instances()
    {
        var tree = CSharpSyntaxTree.ParseText("namespace Sample; public sealed class Item {}", path: "Item.cs");
        var compilation = CSharpCompilation.Create("Sample.Target", [tree], [],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var context = new CSharpCompilationContext(compilation, "net10.0");

        Assert.Same(compilation, context.Compilation);
        Assert.Equal("net10.0", context.TargetName);
        Assert.Single(context.SyntaxTrees);
        Assert.Same(tree, context.SyntaxTrees[0]);
        Assert.Same(compilation.GetSemanticModel(tree, ignoreAccessibility: true), context.GetSemanticModel(tree));
    }

    [Fact]
    public void Separate_target_contexts_Do_not_share_compilation_or_tree_ownership()
    {
        var net10Tree = CSharpSyntaxTree.ParseText("namespace Sample; public sealed class Item {}", path: "Item.cs");
        var net8Tree = CSharpSyntaxTree.ParseText("namespace Sample; public sealed class Item {}", path: "Item.cs");
        var net10 = new CSharpCompilationContext(CSharpCompilation.Create("Sample.net10", [net10Tree], [],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)), "net10.0");
        var net8 = new CSharpCompilationContext(CSharpCompilation.Create("Sample.net8", [net8Tree], [],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)), "net8.0");

        Assert.NotSame(net10.Compilation, net8.Compilation);
        Assert.NotSame(net10.SyntaxTrees[0], net8.SyntaxTrees[0]);
        Assert.Equal("net10.0", net10.TargetName);
        Assert.Equal("net8.0", net8.TargetName);
    }
}
