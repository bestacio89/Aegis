using Aegis.Architecture.Analysis.Semantics;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using FluentAssertions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class CSharpSemanticAnalysisAdapterTests
{
    private readonly CSharpSemanticAnalysisAdapter _sut = new();

    [Fact]
    public async Task AnalyzeAsync_Produces_source_symbols_and_resolved_relationships()
    {
        using var workspace = new TemporaryCSharpWorkspace();
        workspace.Write("Contracts.cs", """
            namespace Sample.Contracts;
            using System;
            public interface IClock { DateTimeOffset Now { get; } }
            """);
        workspace.Write("Clock.cs", """
            namespace Sample.Domain;
            using System;
            using Sample.Contracts;
            public sealed class Clock : IClock
            {
                public const int Precision = 7;
                private readonly object _gate = new();
                public DateTimeOffset Now => DateTimeOffset.UtcNow;
                public DateTimeOffset Read() => Now;
            }
            public struct Coordinates { }
            file class FileLocal { }
            """);

        var run = await _sut.AnalyzeAsync(CreateRequest(workspace));

        run.Status.Should().Be(SemanticAnalysisStatus.Completed);
        run.Capabilities.Should().Contain(new[] { "symbols", "relationships", "compiler-diagnostics" });
        run.Symbols.Should().Contain(symbol =>
            symbol.Name == "Clock"
            && symbol.Kind == SemanticSymbolKind.Class
            && symbol.Origin == SemanticSymbolOrigin.Source);
        run.Symbols.Should().Contain(symbol =>
            symbol.Name == "IClock"
            && symbol.Kind == SemanticSymbolKind.Interface
            && symbol.DeclarationRole == SemanticDeclarationRole.Interface
            && symbol.EffectiveAccessibility == SemanticAccessibility.Public
            && symbol.EvidenceResolutionStatus == SemanticEvidenceResolutionStatus.Resolved
            && symbol.Mutability == SemanticMutability.NotApplicable);
        run.Symbols.Should().Contain(symbol =>
            symbol.Name == "Now"
            && symbol.DeclarationRole == SemanticDeclarationRole.Property
            && symbol.Mutability == SemanticMutability.ReadOnly
            && symbol.EvidenceResolutionStatus == SemanticEvidenceResolutionStatus.Resolved);
        run.Symbols.Should().Contain(symbol =>
            symbol.Name == "Precision"
            && symbol.DeclarationRole == SemanticDeclarationRole.Constant
            && symbol.Mutability == SemanticMutability.Constant);
        run.Symbols.Should().Contain(symbol =>
            symbol.Name == "_gate"
            && symbol.DeclarationRole == SemanticDeclarationRole.Field
            && symbol.Mutability == SemanticMutability.ReadOnly
            && symbol.EffectiveAccessibility == SemanticAccessibility.Private);
        run.Symbols.Should().Contain(symbol =>
            symbol.Name == "Coordinates"
            && symbol.DeclarationRole == SemanticDeclarationRole.Type);
        run.Symbols.Should().Contain(symbol =>
            symbol.Name == "FileLocal"
            && symbol.EffectiveAccessibility == SemanticAccessibility.File);
        run.Relationships.Should().Contain(relationship =>
            relationship.Kind == SemanticRelationshipKind.Implements
            && relationship.ResolutionStatus == SemanticResolutionStatus.Resolved
            && relationship.TargetSymbolId != null);
        run.AnalyzedFileCount.Should().Be(2);
        run.Diagnostics.Should().NotContain(diagnostic => diagnostic.AffectsCoverage);
    }

    [Fact]
    public async Task AnalyzeAsync_Records_resolved_method_calls()
    {
        using var workspace = new TemporaryCSharpWorkspace();
        workspace.Write("Service.cs", """
            namespace Sample;
            public sealed class Worker
            {
                public void Execute() => Run();
                private void Run() { }
            }
            """);

        var run = await _sut.AnalyzeAsync(CreateRequest(workspace));

        run.Relationships.Should().Contain(relationship =>
            relationship.Kind == SemanticRelationshipKind.Calls
            && relationship.ResolutionStatus == SemanticResolutionStatus.Resolved);
    }

    [Fact]
    public async Task AnalyzeAsync_Preserves_incomplete_classpath_as_partial_coverage()
    {
        using var workspace = new TemporaryCSharpWorkspace();
        workspace.Write("Service.cs", """
            namespace Sample;
            public sealed class Worker { }
            """);

        var run = await _sut.AnalyzeAsync(new SemanticAnalysisRequest
        {
            Language = "C#",
            ProjectPath = workspace.Root,
            WorkspaceRoot = workspace.Root,
            ModuleName = "Fixture",
            BuildSystem = "DotNet",
            SourceRoots = [workspace.Root],
            SourceFiles = workspace.SourceFiles,
            HasDeclaredDependencies = true,
            ClasspathResolutionComplete = false
        });

        run.Status.Should().Be(SemanticAnalysisStatus.PartiallyCompleted);
        run.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == "CSharpCompilationReferencesIncomplete"
            && diagnostic.AffectsCoverage);
    }

    [Fact]
    public void CanAnalyze_Requires_csharp_language_project_source_and_source_root()
    {
        var request = new SemanticAnalysisRequest
        {
            Language = "Java",
            ProjectPath = Path.GetTempPath(),
            SourceFiles = ["Example.cs"],
            SourceRoots = [Path.GetTempPath()]
        };

        _sut.CanAnalyze(request).Should().BeFalse();
    }

    private static SemanticAnalysisRequest CreateRequest(TemporaryCSharpWorkspace workspace) =>
        new()
        {
            Language = "C#",
            ProjectPath = workspace.Root,
            WorkspaceRoot = workspace.Root,
            ModuleName = "Fixture",
            BuildSystem = "DotNet",
            SourceRoots = [workspace.Root],
            SourceFiles = workspace.SourceFiles,
            ClasspathResolutionComplete = true
        };

    private sealed class TemporaryCSharpWorkspace : IDisposable
    {
        private readonly string _root = Path.Combine(
            Path.GetTempPath(),
            "aegis-csharp-semantic-tests",
            Guid.NewGuid().ToString("N"));

        public string Root => _root;

        public IReadOnlyList<string> SourceFiles =>
            Directory.Exists(_root)
                ? Directory.GetFiles(_root, "*.cs", SearchOption.TopDirectoryOnly)
                : Array.Empty<string>();

        public TemporaryCSharpWorkspace() => Directory.CreateDirectory(_root);

        public void Write(string fileName, string content) =>
            File.WriteAllText(Path.Combine(_root, fileName), content);

        public void Dispose()
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
    }
}
