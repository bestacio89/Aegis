using Aegis.Architecture.Evaluators.DesignPatterns.Mediator;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Aegis.Shared.Architecture.Models.Policies.Architecture;
using FluentAssertions;
using Xunit;

namespace Aegis.Architecture.Tests.DesignPatterns.Mediator;

public sealed class PythonMediatorContractIndexBuilderTests
{
    [Fact]
    public void Build_matches_exact_python_contract_and_resolves_handled_message_argument()
    {
        var run = CreateRun(
            "MediatorLib.IRequestHandler",
            "Sample.CreateOrder",
            SemanticEvidenceResolutionStatus.Resolved);
        var context = new ProjectArchitectureContext { SemanticAnalysisRuns = [run] };
        var registry = CreateRegistry(
            Entry("Python", "MediatorLib", "MediatorLib.IRequestHandler", "Handler", 1, 0));

        var index = PythonMediatorContractIndexBuilder.Build(context, registry);

        index.Status.Should().Be(MediatorContractIndexStatus.Complete);
        index.Handlers.Should().ContainSingle();
        index.Handlers[0].ImplementingSymbol.QualifiedName.Should().Be("Sample.CreateOrderHandler");
        index.Handlers[0].HandledMessageType.Should().Be("Sample.CreateOrder");
        index.Handlers[0].HandledMessageTypeIdentity.Should().NotBeNull();
        index.Handlers[0].HandledMessageTypeIdentity!.DefinitionName.Should().Be("Sample.CreateOrder");
        index.Handlers[0].ContractTypeIdentity.Should().Be("MediatorLib.IRequestHandler");
        index.DispatchCalls.Should().BeEmpty();
        index.RegistrationMatches.Should().BeEmpty();
    }



    [Fact]
    public void Build_preserves_nested_generic_handled_message_identity()
    {
        var run = CreateRun(
            "MediatorLib.IRequestHandler",
            "Sample.Envelope",
            SemanticEvidenceResolutionStatus.Resolved,
            nestedMessageArgument: true);
        var context = new ProjectArchitectureContext { SemanticAnalysisRuns = [run] };
        var registry = CreateRegistry(
            Entry("Python", "MediatorLib", "MediatorLib.IRequestHandler", "Handler", 1, 0));

        var index = PythonMediatorContractIndexBuilder.Build(context, registry);

        var handledMessage = index.Handlers.Should().ContainSingle().Subject.HandledMessageTypeIdentity;
        handledMessage.Should().NotBeNull();
        handledMessage!.DefinitionName.Should().Be("Sample.Envelope");
        handledMessage.GenericArity.Should().Be(1);
        handledMessage.TypeArguments.Should().ContainSingle()
            .Which.DefinitionName.Should().Be("Sample.CreateOrder");
    }

    [Fact]
    public void Build_matches_a_local_python_contract_without_external_package_provenance()
    {
        var run = CreateRun(
            "sample.contracts.IRequestHandler",
            "sample.messages.CreateOrder",
            SemanticEvidenceResolutionStatus.Resolved,
            contractOrigin: SemanticSymbolOrigin.Source);
        var context = new ProjectArchitectureContext { SemanticAnalysisRuns = [run] };
        var registry = CreateRegistry(
            Entry("Python", "Sample.Contracts", "sample.contracts.IRequestHandler", "Handler", 1, 0));

        var index = PythonMediatorContractIndexBuilder.Build(context, registry);

        index.Status.Should().Be(MediatorContractIndexStatus.Complete);
        index.Handlers.Should().ContainSingle();
        index.Handlers[0].HandledMessageType.Should().Be("sample.messages.CreateOrder");
    }

    [Fact]
    public void Build_does_not_match_csharp_policy_entries_for_python_relationships()
    {
        var run = CreateRun(
            "MediatorLib.IRequestHandler",
            "Sample.CreateOrder",
            SemanticEvidenceResolutionStatus.Resolved);
        var context = new ProjectArchitectureContext { SemanticAnalysisRuns = [run] };
        var registry = CreateRegistry(
            Entry("C#", "MediatorLib", "MediatorLib.IRequestHandler", "Handler", 1, 0));

        var index = PythonMediatorContractIndexBuilder.Build(context, registry);

        index.Status.Should().Be(MediatorContractIndexStatus.NotApplicable);
        index.Handlers.Should().BeEmpty();
    }

    [Fact]
    public void Build_preserves_multiple_exact_python_policy_matches_as_ambiguity()
    {
        var run = CreateRun(
            "MediatorLib.IRequestHandler",
            "Sample.CreateOrder",
            SemanticEvidenceResolutionStatus.Resolved);
        var context = new ProjectArchitectureContext { SemanticAnalysisRuns = [run] };
        var registry = CreateRegistry(
            Entry("Python", "MediatorLib.One", "MediatorLib.IRequestHandler", "Handler", 1, 0),
            Entry("Python", "MediatorLib.Two", "MediatorLib.IRequestHandler", "Handler", 1, 0));

        var index = PythonMediatorContractIndexBuilder.Build(context, registry);

        index.Status.Should().Be(MediatorContractIndexStatus.Incomplete);
        index.Handlers.Should().BeEmpty();
        index.AmbiguousContracts.Should().ContainSingle();
        index.AmbiguousContracts[0].Candidates.Should().HaveCount(2);
    }

    [Fact]
    public void Build_marks_unresolved_inheritance_as_incomplete()
    {
        var run = CreateRun(
            "MediatorLib.IRequestHandler",
            "Sample.CreateOrder",
            SemanticEvidenceResolutionStatus.Resolved,
            SemanticResolutionStatus.Unresolved);
        var context = new ProjectArchitectureContext { SemanticAnalysisRuns = [run] };

        var index = PythonMediatorContractIndexBuilder.Build(context, CreateRegistry());

        index.Status.Should().Be(MediatorContractIndexStatus.Incomplete);
    }

    private static SemanticAnalysisRun CreateRun(
        string contractName,
        string messageName,
        SemanticEvidenceResolutionStatus argumentStatus,
        SemanticResolutionStatus relationshipStatus = SemanticResolutionStatus.Resolved,
        SemanticSymbolOrigin contractOrigin = SemanticSymbolOrigin.External,
        bool nestedMessageArgument = false)
    {
        var implementation = new SemanticSymbol
        {
            Id = "implementation",
            Kind = SemanticSymbolKind.Class,
            Name = "CreateOrderHandler",
            QualifiedName = "Sample.CreateOrderHandler",
            Language = "Python",
            ProjectPath = Path.GetTempPath(),
            OwningProjectPath = Path.GetTempPath(),
            Origin = SemanticSymbolOrigin.Source,
            DeclarationRole = SemanticDeclarationRole.Class,
            EvidenceResolutionStatus = SemanticEvidenceResolutionStatus.Declared
        };
        var contract = new SemanticSymbol
        {
            Id = "contract",
            Kind = SemanticSymbolKind.Class,
            Name = "IRequestHandler",
            QualifiedName = contractName,
            Language = "Python",
            ProjectPath = contractOrigin == SemanticSymbolOrigin.Source ? Path.GetTempPath() : string.Empty,
            OwningProjectPath = contractOrigin == SemanticSymbolOrigin.Source ? Path.GetTempPath() : null,
            Origin = contractOrigin,
            EvidenceResolutionStatus = SemanticEvidenceResolutionStatus.Resolved
        };
        return new SemanticAnalysisRun
        {
            RunId = "python-run",
            Language = "Python",
            EngineId = "cpython-ast-symtable-tokenize",
            ProjectPath = Path.GetTempPath(),
            Status = SemanticAnalysisStatus.Completed,
            Symbols = [implementation, contract],
            Relationships =
            [
                new SemanticRelationship
                {
                    Id = "inherits",
                    SourceSymbolId = implementation.Id,
                    TargetSymbolId = contract.Id,
                    TargetTypeIdentity = new SemanticTypeIdentity
                    {
                        Kind = SemanticTypeIdentityKind.NamedType,
                        DefinitionName = contractName,
                        GenericArity = 1,
                        TypeArguments =
                        [
                            new SemanticTypeIdentity
                            {
                                Kind = SemanticTypeIdentityKind.NamedType,
                                DefinitionName = messageName,
                                GenericArity = nestedMessageArgument ? 1 : 0,
                                TypeArguments = nestedMessageArgument
                                    ?
                                    [
                                        new SemanticTypeIdentity
                                        {
                                            Kind = SemanticTypeIdentityKind.NamedType,
                                            DefinitionName = "Sample.CreateOrder",
                                            ResolutionStatus = SemanticEvidenceResolutionStatus.Resolved
                                        }
                                    ]
                                    : [],
                                ResolutionStatus = argumentStatus
                            }
                        ],
                        ResolutionStatus = SemanticEvidenceResolutionStatus.Resolved
                    },
                    Kind = SemanticRelationshipKind.Inherits,
                    ResolutionStatus = relationshipStatus
                }
            ]
        };
    }

    private static MediatorContractRegistry CreateRegistry(params MediatorContractPolicyEntry[] entries) =>
        MediatorContractRegistryLoader.Load(new DesignPatternPolicy
        {
            MediatorContractEntries = entries.ToList()
        });

    private static MediatorContractPolicyEntry Entry(
        string language,
        string library,
        string fullyQualifiedName,
        string role,
        int arity,
        int? handledArgument) =>
        new()
        {
            Language = language,
            Library = library,
            Role = role,
            FullyQualifiedName = fullyQualifiedName,
            GenericArity = arity,
            HandledMessageTypeArgumentPosition = handledArgument
        };
}
