using Aegis.Architecture.Analysis.Semantics;
using Aegis.Shared.Architecture.Models;
using FluentAssertions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class CSharpCompilerConfigurationTests
{
    private readonly CSharpSemanticAnalysisAdapter _sut = new();

    [Fact]
    public async Task AnalyzeAsync_uses_canonical_preprocessor_constants()
    {
        using var workspace = new TemporaryWorkspace();
        workspace.Write("Feature.cs", """
            #if FEATURE_SWITCH
            public sealed class FeatureEnabled { }
            #else
            public sealed class FeatureDisabled { }
            #endif
            """);

        var run = await _sut.AnalyzeAsync(CreateRequest(workspace, new Dictionary<string, string>
        {
            ["csharp.defineConstants"] = "FEATURE_SWITCH;SECOND_SWITCH"
        }));

        run.Symbols.Should().ContainSingle(symbol => symbol.Name == "FeatureEnabled");
        run.Symbols.Should().NotContain(symbol => symbol.Name == "FeatureDisabled");
    }

    [Fact]
    public async Task AnalyzeAsync_applies_the_declared_language_version()
    {
        using var workspace = new TemporaryWorkspace();
        workspace.Write("RequiredMember.cs", """
            public sealed class RequiredMemberFixture
            {
                public required string Name { get; init; }
            }
            """);

        var run = await _sut.AnalyzeAsync(CreateRequest(workspace, new Dictionary<string, string>
        {
            ["csharp.languageVersion"] = "10.0"
        }));

        run.Diagnostics.Should().Contain(diagnostic => diagnostic.Code == "Roslyn.CS8936");
    }

    [Theory]
    [InlineData("disable", true)]
    [InlineData("warnings", true)]
    [InlineData("enable", false)]
    [InlineData("annotations", false)]
    public async Task AnalyzeAsync_maps_nullable_context_modes(
        string nullableMode,
        bool expectsAnnotationContextWarning)
    {
        using var workspace = new TemporaryWorkspace();
        workspace.Write("Nullable.cs", """
            public sealed class NullableFixture
            {
                public string? Name { get; set; }
            }
            """);

        var run = await _sut.AnalyzeAsync(CreateRequest(workspace, new Dictionary<string, string>
        {
            ["csharp.nullable"] = nullableMode
        }));

        run.Diagnostics.Any(diagnostic => diagnostic.Code == "Roslyn.CS8632")
            .Should().Be(expectsAnnotationContextWarning);
    }

    [Fact]
    public async Task AnalyzeAsync_maps_executable_output_type_to_console_application()
    {
        using var workspace = new TemporaryWorkspace();
        workspace.Write("Program.cs", "public sealed class Program { }");

        var run = await _sut.AnalyzeAsync(CreateRequest(workspace, new Dictionary<string, string>
        {
            ["csharp.outputType"] = "Exe"
        }));

        run.Diagnostics.Should().Contain(diagnostic => diagnostic.Code == "Roslyn.CS5001");
    }

    [Fact]
    public async Task AnalyzeAsync_does_not_fabricate_sdk_implicit_global_usings()
    {
        using var workspace = new TemporaryWorkspace();
        workspace.Write("ImplicitUsing.cs", """
            public sealed class ImplicitUsingFixture
            {
                public DateTime Timestamp { get; }
            }
            """);

        var run = await _sut.AnalyzeAsync(CreateRequest(workspace, new Dictionary<string, string>
        {
            ["csharp.implicitUsings"] = "enable"
        }));

        run.Diagnostics.Should().Contain(diagnostic => diagnostic.Code == "Roslyn.CS0246");
    }

    private static SemanticAnalysisRequest CreateRequest(
        TemporaryWorkspace workspace,
        IReadOnlyDictionary<string, string> providerOptions) =>
        new()
        {
            Language = "C#",
            ProjectPath = workspace.Root,
            WorkspaceRoot = workspace.Root,
            ModuleName = "CompilerConfigurationFixture",
            BuildSystem = "DotNet",
            SourceRoots = [workspace.Root],
            SourceFiles = workspace.SourceFiles,
            ProviderOptions = providerOptions,
            ClasspathResolutionComplete = true
        };

    private sealed class TemporaryWorkspace : IDisposable
    {
        public string Root { get; } = Path.Combine(
            Path.GetTempPath(),
            "aegis-csharp-compiler-configuration",
            Guid.NewGuid().ToString("N"));

        public IReadOnlyList<string> SourceFiles =>
            Directory.Exists(Root)
                ? Directory.GetFiles(Root, "*.cs", SearchOption.TopDirectoryOnly)
                : Array.Empty<string>();

        public TemporaryWorkspace() => Directory.CreateDirectory(Root);

        public void Write(string fileName, string content) =>
            File.WriteAllText(Path.Combine(Root, fileName), content);

        public void Dispose()
        {
            if (Directory.Exists(Root))
                Directory.Delete(Root, recursive: true);
        }
    }
}
