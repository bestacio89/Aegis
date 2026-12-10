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

        var relationship = run.Relationships.Should().ContainSingle(item =>
            item.Kind == SemanticRelationshipKind.Calls
            && item.ResolutionStatus == SemanticResolutionStatus.Resolved).Which;
        relationship.TargetSymbolId.Should().NotBeNull();
        relationship.CandidateTargetSymbolIds.Should().BeEmpty();
    }

    [Fact]
    public async Task AnalyzeAsync_Does_not_resolve_missing_base_types_as_architecture_edges()
    {
        using var workspace = new TemporaryCSharpWorkspace();
        workspace.Write("Derived.cs", """
            namespace Sample;
            public sealed class Derived : MissingBase { }
            """);

        var run = await _sut.AnalyzeAsync(CreateRequest(workspace));

        var relationship = run.Relationships.Should().ContainSingle(item =>
            item.Kind == SemanticRelationshipKind.Inherits).Which;
        relationship.TargetSymbolId.Should().BeNull();
        relationship.ResolutionStatus.Should().Be(SemanticResolutionStatus.Unresolved);
        relationship.TargetTypeIdentity.Should().NotBeNull();
        relationship.TargetTypeIdentity!.ResolutionStatus.Should().Be(SemanticEvidenceResolutionStatus.Unavailable);
        relationship.CandidateTargetSymbolIds.Should().BeEmpty();
    }

    [Fact]
    public async Task AnalyzeAsync_Preserves_ambiguous_overload_candidates_without_selecting_a_target()
    {
        using var workspace = new TemporaryCSharpWorkspace();
        workspace.Write("AmbiguousCalls.cs", """
            namespace Sample;

            public sealed class Worker
            {
                public void Run(string? value) { }
                public void Run(System.Uri? value) { }

                public void Execute() => Run(null);
            }
            """);

        var run = await _sut.AnalyzeAsync(CreateRequest(workspace));

        var executeId = run.Symbols.Single(symbol => symbol.Name == "Execute").Id;
        var relationship = run.Relationships.Should().ContainSingle(item =>
            item.Kind == SemanticRelationshipKind.Calls
            && item.SourceSymbolId == executeId).Which;
        relationship.TargetSymbolId.Should().BeNull();
        relationship.ResolutionStatus.Should().Be(SemanticResolutionStatus.Ambiguous);
        relationship.CandidateTargetSymbolIds.Should().HaveCount(2);
        relationship.CandidateTargetSymbolIds.Should().OnlyHaveUniqueItems();
        relationship.CandidateTargetSymbolIds.Should().BeInAscendingOrder(StringComparer.Ordinal);
        run.Symbols.Should().Contain(symbol => relationship.CandidateTargetSymbolIds.Contains(symbol.Id));
        run.Diagnostics.Should().Contain(diagnostic => diagnostic.Code == "Roslyn.CS0121");
    }

    [Fact]
    public async Task AnalyzeAsync_Emits_method_implementation_relationships_and_call_target_owners()
    {
        using var workspace = new TemporaryCSharpWorkspace();
        workspace.Write("Mediator.cs", """
            namespace Sample;

            public sealed class Request { }

            public sealed class Envelope<TMessage> { }

            public interface IRequestHandler<TRequest>
            {
                void Handle(TRequest request);
            }

            public sealed class RequestHandler : IRequestHandler<Envelope<Request>>
            {
                public void Handle(Envelope<Request> request) { }
            }

            public sealed class Caller
            {
                private readonly IRequestHandler<Envelope<Request>> _handler;

                public Caller(IRequestHandler<Envelope<Request>> handler) => _handler = handler;

                public void Dispatch(Envelope<Request> request) => _handler.Handle(request);
            }
            """);

        var run = await _sut.AnalyzeAsync(CreateRequest(workspace));

        var implementation = run.Relationships.Should().ContainSingle(relationship =>
            relationship.Kind == SemanticRelationshipKind.ImplementsMember
            && relationship.ResolutionStatus == SemanticResolutionStatus.Resolved
            && relationship.TargetSymbolId != null).Which;
        var implementationMethod = run.Symbols.Should().ContainSingle(symbol =>
            symbol.Id == implementation.SourceSymbolId).Which;
        var contractMethod = run.Symbols.Should().ContainSingle(symbol =>
            symbol.Id == implementation.TargetSymbolId).Which;

        implementationMethod.Name.Should().Be("Handle");
        contractMethod.Name.Should().Be("Handle");
        implementationMethod.ContainingSymbolId.Should().NotBeNull();
        contractMethod.ContainingSymbolId.Should().NotBeNull();
        run.Symbols.Should().Contain(symbol => symbol.Id == implementationMethod.ContainingSymbolId);
        run.Symbols.Should().Contain(symbol => symbol.Id == contractMethod.ContainingSymbolId);

        var call = run.Relationships.Should().ContainSingle(relationship =>
            relationship.Kind == SemanticRelationshipKind.Calls
            && relationship.ResolutionStatus == SemanticResolutionStatus.Resolved
            && relationship.TargetSymbolId == contractMethod.Id).Which;
        call.TargetSymbolId.Should().Be(contractMethod.Id);

        var implementsContract = run.Relationships.Should().ContainSingle(relationship =>
            relationship.Kind == SemanticRelationshipKind.Implements
            && relationship.SourceSymbolId == implementationMethod.ContainingSymbolId
            && relationship.TargetSymbolId == contractMethod.ContainingSymbolId).Which;
        implementsContract.TargetTypeIdentity.Should().NotBeNull();
        implementsContract.TargetTypeIdentity!.Kind.Should().Be(SemanticTypeIdentityKind.NamedType);
        implementsContract.TargetTypeIdentity.DefinitionName.Should().Be("Sample.IRequestHandler");
        implementsContract.TargetTypeIdentity.GenericArity.Should().Be(1);
        implementsContract.TargetTypeIdentity.TypeArguments.Should().ContainSingle();
        var contractArgument = implementsContract.TargetTypeIdentity.TypeArguments.Single();
        contractArgument.DefinitionName.Should().Be("Sample.Envelope");
        contractArgument.GenericArity.Should().Be(1);
        contractArgument.TypeArguments.Should().ContainSingle();
        contractArgument.TypeArguments.Single().DefinitionName.Should().Be("Sample.Request");

        call.ReceiverTypeIdentity.Should().NotBeNull();
        call.ReceiverTypeIdentity!.DefinitionName.Should().Be("Sample.IRequestHandler");
        call.ReceiverTypeIdentity.GenericArity.Should().Be(1);
        call.ReceiverTypeIdentity.TypeArguments.Should().ContainSingle();
        call.ReceiverTypeIdentity.TypeArguments.Single().DefinitionName.Should().Be("Sample.Envelope");
    }

    [Fact]
    public async Task AnalyzeAsync_Preserves_method_identity_across_types_overloads_and_interface_contracts()
    {
        using var workspace = new TemporaryCSharpWorkspace();
        workspace.Write("MethodIdentity.cs", """
            namespace Sample;

            public sealed class Request { }

            public interface IHandlerA
            {
                void Handle(Request request);
            }

            public interface IHandlerB
            {
                void Handle(Request request);
            }

            public sealed class RequestHandler : IHandlerA, IHandlerB
            {
                public void Handle(Request request) { }
            }

            public sealed class Other
            {
                public void Handle() { }
                public void Handle(int value) { }
            }

            public sealed class Caller
            {
                public void Run(RequestHandler handler, Other other, Request request)
                {
                    handler.Handle(request);
                    other.Handle();
                }
            }
            """);

        var run = await _sut.AnalyzeAsync(CreateRequest(workspace));

        var handleMethods = run.Symbols
            .Where(symbol => symbol.Name == "Handle")
            .ToArray();
        handleMethods.Should().HaveCount(5);
        handleMethods.Select(symbol => symbol.Id).Should().OnlyHaveUniqueItems();

        var implementationRelationships = run.Relationships
            .Where(relationship => relationship.Kind == SemanticRelationshipKind.ImplementsMember)
            .ToArray();
        implementationRelationships.Should().HaveCount(2);
        implementationRelationships.Select(relationship => relationship.TargetSymbolId)
            .Should().OnlyHaveUniqueItems();
        implementationRelationships.Select(relationship => relationship.SourceSymbolId)
            .Distinct(StringComparer.Ordinal)
            .Should().ContainSingle();

        var calls = run.Relationships
            .Where(relationship => relationship.Kind == SemanticRelationshipKind.Calls)
            .ToArray();
        calls.Should().HaveCount(2);
        calls.Select(relationship => relationship.TargetSymbolId)
            .Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task AnalyzeAsync_Extracts_compiler_resolved_generic_service_type_mappings()
    {
        using var workspace = new TemporaryCSharpWorkspace();
        workspace.Write("Registration.cs", """
            using Microsoft.Extensions.DependencyInjection;

            namespace Sample;

            public interface IRequest { }
            public sealed class Request : IRequest { }
            public sealed class RequestHandler { }

            public sealed class CompositionRoot
            {
                public void Configure(IServiceCollection services)
                {
                    services.AddTransient<IRequest, Request>();
                    services.AddSingleton<IRequest, Request>();
                }
            }
            """);

        var run = await _sut.AnalyzeAsync(CreateRequest(workspace));

        run.Status.Should().Be(SemanticAnalysisStatus.Completed);
        run.Capabilities.Should().Contain("registrations");
        run.Registrations.Should().HaveCount(2);
        run.Registrations.Should().OnlyContain(evidence =>
            evidence.Mechanism == SemanticRegistrationMechanism.ExplicitTypeMapping
            && evidence.ResolutionStatus == SemanticResolutionStatus.Resolved
            && evidence.RegisteredServiceTypeIdentity == "global::Sample.IRequest"
            && evidence.ImplementationTypeIdentity == "global::Sample.Request"
            && evidence.RegistrationOwnerSymbolId != null
            && evidence.Provenance.Single().Source == SemanticEvidenceSource.Compiler);
        run.Registrations.Select(evidence => evidence.RegistrationCallSiteId)
            .Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task AnalyzeAsync_Extracts_generic_self_registration_without_inventing_a_service_mapping()
    {
        using var workspace = new TemporaryCSharpWorkspace();
        workspace.Write("Registration.cs", """
            using Microsoft.Extensions.DependencyInjection;

            namespace Sample;

            public sealed class RequestHandler { }

            public sealed class CompositionRoot
            {
                public void Configure(IServiceCollection services)
                {
                    services.AddScoped<RequestHandler>();
                }
            }
            """);

        var run = await _sut.AnalyzeAsync(CreateRequest(workspace));

        var evidence = run.Registrations.Should().ContainSingle().Which;
        evidence.Mechanism.Should().Be(SemanticRegistrationMechanism.SelfRegistration);
        evidence.RegisteredServiceTypeIdentity.Should().Be("global::Sample.RequestHandler");
        evidence.ImplementationTypeIdentity.Should().Be("global::Sample.RequestHandler");
        evidence.ResolutionStatus.Should().Be(SemanticResolutionStatus.Resolved);
    }

    [Fact]
    public async Task AnalyzeAsync_Does_not_treat_unrelated_extension_methods_as_service_registrations()
    {
        using var workspace = new TemporaryCSharpWorkspace();
        workspace.Write("Registration.cs", """
            namespace Sample;

            public interface IRequest { }
            public sealed class Request : IRequest { }
            public sealed class ServiceCollection { }

            public static class CustomRegistrationExtensions
            {
                public static ServiceCollection AddTransient<TService, TImplementation>(
                    this ServiceCollection services) => services;
            }

            public sealed class CompositionRoot
            {
                public void Configure(ServiceCollection services)
                {
                    services.AddTransient<IRequest, Request>();
                }
            }
            """);

        var run = await _sut.AnalyzeAsync(CreateRequest(workspace));

        run.Registrations.Should().BeEmpty();
    }

    [Fact]
    public async Task AnalyzeAsync_Marks_registration_evidence_from_declared_test_source_roots()
    {
        using var workspace = new TemporaryCSharpWorkspace();
        var testRoot = Path.Combine(workspace.Root, "tests");
        Directory.CreateDirectory(testRoot);
        File.WriteAllText(Path.Combine(testRoot, "RegistrationTests.cs"), """
            using Microsoft.Extensions.DependencyInjection;

            namespace Sample.Tests;

            public sealed class TestService { }

            public sealed class TestCompositionRoot
            {
                public void Configure(IServiceCollection services)
                {
                    services.AddSingleton<TestService>();
                }
            }
            """);

        var request = new SemanticAnalysisRequest
        {
            Language = "C#",
            ProjectPath = workspace.Root,
            WorkspaceRoot = workspace.Root,
            ModuleName = "Fixture",
            BuildSystem = "DotNet",
            SourceFiles = [Path.Combine(testRoot, "RegistrationTests.cs")],
            SourceRoots = [testRoot],
            TestSourceRoots = [testRoot],
            ClasspathResolutionComplete = true
        };

        var run = await _sut.AnalyzeAsync(request);

        run.Registrations.Should().ContainSingle()
            .Which.IsTestCode.Should().BeTrue();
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

    [Fact]
    public async Task AnalyzeAsync_Emits_xml_documentation_association_for_declarations_after_attributes()
    {
        using var workspace = new TemporaryCSharpWorkspace();
        workspace.Write("Documentation.cs", """
            /// <summary>Service API documentation.</summary>
            [System.Obsolete]
            public class DocumentationFixture
            {
                /// <summary>Operation documentation.</summary>
                [System.Obsolete]
                public void DocumentedOperation() { }

                public void UndocumentedOperation() { }
            }
            """);

        var run = await _sut.AnalyzeAsync(CreateRequest(workspace));

        run.Status.Should().Be(SemanticAnalysisStatus.Completed);
        run.Capabilities.Should().Contain("documentation-evidence");
        var service = run.Symbols.Should().ContainSingle(symbol =>
            symbol.Name == "DocumentationFixture").Which;
        var documented = run.Symbols.Should().ContainSingle(symbol =>
            symbol.Name == "DocumentedOperation").Which;
        var undocumented = run.Symbols.Should().ContainSingle(symbol =>
            symbol.Name == "UndocumentedOperation").Which;

        run.DocumentationEvidence.Should().ContainSingle(evidence =>
            evidence.SymbolId == service.Id
            && evidence.AssociationStatus == SemanticDocumentationAssociationStatus.Documented
            && evidence.SyntaxKind == "XmlDocumentation");
        run.DocumentationEvidence.Should().ContainSingle(evidence =>
            evidence.SymbolId == documented.Id
            && evidence.AssociationStatus == SemanticDocumentationAssociationStatus.Documented);
        run.DocumentationEvidence.Should().ContainSingle(evidence =>
            evidence.SymbolId == undocumented.Id
            && evidence.AssociationStatus == SemanticDocumentationAssociationStatus.Undocumented);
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
