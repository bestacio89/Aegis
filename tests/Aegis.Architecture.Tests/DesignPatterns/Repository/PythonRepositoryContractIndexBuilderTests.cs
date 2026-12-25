using Aegis.Architecture.Evaluators.DesignPatterns.Repository;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Aegis.Shared.Architecture.Models.Policies.Architecture;
using FluentAssertions;
using Xunit;

namespace Aegis.Architecture.Tests.DesignPatterns.Repository;

public sealed class PythonRepositoryContractIndexBuilderTests
{
    [Fact]
    public void Build_matches_only_an_exact_configured_python_contract_identity()
    {
        var run = CreateRun(
            "sample.contracts.IOrderRepository",
            SemanticEvidenceResolutionStatus.Resolved);
        var definitions = new[]
        {
            new PythonRepositoryContractDefinition
            {
                FullyQualifiedName = "sample.contracts.IOrderRepository",
                GenericArity = 0
            }
        };

        var index = PythonRepositoryContractIndexBuilder.Build([run], definitions);

        index.IsComplete.Should().BeTrue();
        index.Matches.Should().ContainSingle();
        index.Matches[0].Implementation.QualifiedName
            .Should().Be("sample.infrastructure.OrderStore");
        index.Matches[0].Contract.QualifiedName
            .Should().Be("sample.contracts.IOrderRepository");
    }

    [Fact]
    public void Build_does_not_infer_a_repository_contract_from_its_name()
    {
        var run = CreateRun(
            "sample.contracts.IOrderRepository",
            SemanticEvidenceResolutionStatus.Resolved);

        var index = PythonRepositoryContractIndexBuilder.Build(
            [run],
            Array.Empty<PythonRepositoryContractDefinition>());

        index.IsComplete.Should().BeFalse();
        index.Matches.Should().BeEmpty();
        index.Ambiguities.Should().BeEmpty();
    }

    [Fact]
    public void Build_preserves_multiple_matching_policy_definitions_as_ambiguity()
    {
        var run = CreateRun(
            "sample.contracts.IOrderRepository",
            SemanticEvidenceResolutionStatus.Resolved);
        var definition = new PythonRepositoryContractDefinition
        {
            FullyQualifiedName = "sample.contracts.IOrderRepository",
            GenericArity = 0
        };

        var index = PythonRepositoryContractIndexBuilder.Build(
            [run],
            [definition, definition with { }]);

        index.IsComplete.Should().BeFalse();
        index.Matches.Should().BeEmpty();
        index.Ambiguities.Should().ContainSingle();
        index.Ambiguities[0].Candidates.Should().HaveCount(2);
    }

    [Fact]
    public void Build_marks_unresolved_inheritance_as_incomplete()
    {
        var run = CreateRun(
            "sample.contracts.IOrderRepository",
            SemanticEvidenceResolutionStatus.Resolved,
            SemanticResolutionStatus.Unresolved);

        var index = PythonRepositoryContractIndexBuilder.Build(
            [run],
            [new PythonRepositoryContractDefinition
            {
                FullyQualifiedName = "sample.contracts.IOrderRepository",
                GenericArity = 0
            }]);

        index.IsComplete.Should().BeFalse();
    }

    [Fact]
    public void Build_rejects_unresolved_nested_generic_arguments()
    {
        var run = CreateRun(
            "sample.contracts.IRepository",
            SemanticEvidenceResolutionStatus.Resolved,
            nestedArgumentStatus: SemanticEvidenceResolutionStatus.Unavailable,
            hasNestedArgument: true);

        var index = PythonRepositoryContractIndexBuilder.Build(
            [run],
            [new PythonRepositoryContractDefinition
            {
                FullyQualifiedName = "sample.contracts.IRepository",
                GenericArity = 1
            }]);

        index.IsComplete.Should().BeFalse();
        index.Matches.Should().BeEmpty();
    }


    [Fact]
    public void Build_matches_resolved_constructor_annotation_to_configured_repository_consumer()
    {
        var run = CreateRun(
            "sample.contracts.IOrderRepository",
            SemanticEvidenceResolutionStatus.Resolved,
            relationshipKind: SemanticRelationshipKind.UsesAnnotation);
        var definition = new PythonRepositoryContractDefinition
        {
            FullyQualifiedName = "sample.contracts.IOrderRepository",
            GenericArity = 0
        };

        var index = PythonRepositoryContractIndexBuilder.Build([run], [definition]);

        index.IsComplete.Should().BeTrue();
        index.Consumers.Should().ContainSingle();
        index.Consumers[0].Consumer.QualifiedName.Should().Be("sample.infrastructure.OrderStore");
        index.Consumers[0].Contract.QualifiedName.Should().Be("sample.contracts.IOrderRepository");
        index.Matches.Should().BeEmpty();
    }

    [Fact]
    public void Build_preserves_ambiguous_consumer_contract_policy_matches()
    {
        var run = CreateRun(
            "sample.contracts.IOrderRepository",
            SemanticEvidenceResolutionStatus.Resolved,
            relationshipKind: SemanticRelationshipKind.UsesAnnotation);
        var definition = new PythonRepositoryContractDefinition
        {
            FullyQualifiedName = "sample.contracts.IOrderRepository",
            GenericArity = 0
        };

        var index = PythonRepositoryContractIndexBuilder.Build([run], [definition, definition with { }]);

        index.IsComplete.Should().BeFalse();
        index.Consumers.Should().BeEmpty();
        index.ConsumerAmbiguities.Should().ContainSingle().Which.Candidates.Should().HaveCount(2);
    }


    [Fact]
    public void Build_excludes_test_only_repository_consumer_relationships_from_production_index()
    {
        var run = CreateRun(
            "sample.contracts.IOrderRepository",
            SemanticEvidenceResolutionStatus.Resolved,
            relationshipKind: SemanticRelationshipKind.UsesAnnotation,
            isTestCode: true);
        var definition = new PythonRepositoryContractDefinition
        {
            FullyQualifiedName = "sample.contracts.IOrderRepository",
            GenericArity = 0
        };

        var index = PythonRepositoryContractIndexBuilder.Build([run], [definition]);

        index.IsComplete.Should().BeTrue();
        index.Consumers.Should().BeEmpty();
    }


    [Fact]
    public void Build_marks_unresolved_constructor_annotation_as_incomplete()
    {
        var run = CreateRun(
            "sample.contracts.IOrderRepository",
            SemanticEvidenceResolutionStatus.Resolved,
            relationshipStatus: SemanticResolutionStatus.Unresolved,
            relationshipKind: SemanticRelationshipKind.UsesAnnotation);
        var definition = new PythonRepositoryContractDefinition
        {
            FullyQualifiedName = "sample.contracts.IOrderRepository",
            GenericArity = 0
        };

        var index = PythonRepositoryContractIndexBuilder.Build([run], [definition]);

        index.IsComplete.Should().BeFalse();
        index.Consumers.Should().BeEmpty();
    }

    private static SemanticAnalysisRun CreateRun(
        string contractName,
        SemanticEvidenceResolutionStatus typeStatus,
        SemanticResolutionStatus relationshipStatus = SemanticResolutionStatus.Resolved,
        SemanticEvidenceResolutionStatus nestedArgumentStatus = SemanticEvidenceResolutionStatus.Resolved,
        bool hasNestedArgument = false,
        SemanticRelationshipKind relationshipKind = SemanticRelationshipKind.Inherits,
        bool isTestCode = false)
    {
        var implementation = new SemanticSymbol
        {
            Id = "implementation",
            Kind = SemanticSymbolKind.Class,
            Name = "OrderStore",
            QualifiedName = "sample.infrastructure.OrderStore",
            Language = "Python",
            ProjectPath = "/workspace/sample",
            OwningProjectPath = "/workspace/sample",
            Origin = SemanticSymbolOrigin.Source,
            IsTestCode = isTestCode
        };
        var contract = new SemanticSymbol
        {
            Id = "contract",
            Kind = SemanticSymbolKind.Class,
            Name = "IOrderRepository",
            QualifiedName = contractName,
            Language = "Python",
            ProjectPath = "/workspace/sample",
            OwningProjectPath = "/workspace/sample",
            Origin = SemanticSymbolOrigin.Source,
            IsTestCode = isTestCode
        };

        return new SemanticAnalysisRun
        {
            RunId = "python-run",
            Language = "Python",
            EngineId = "cpython-ast-symtable-tokenize",
            ProjectPath = "/workspace/sample",
            Status = SemanticAnalysisStatus.Completed,
            Symbols = [implementation, contract],
            Relationships =
            [
                new SemanticRelationship
                {
                    Id = "inherits",
                    SourceSymbolId = implementation.Id,
                    TargetSymbolId = contract.Id,
                    Kind = relationshipKind,
                    ResolutionStatus = relationshipStatus,
                    IsTestCode = isTestCode,
                    TargetTypeIdentity = new SemanticTypeIdentity
                    {
                        Kind = SemanticTypeIdentityKind.NamedType,
                        DefinitionName = contractName,
                        GenericArity = hasNestedArgument ? 1 : 0,
                        TypeArguments = hasNestedArgument
                            ?
                            [
                                new SemanticTypeIdentity
                                {
                                    Kind = SemanticTypeIdentityKind.NamedType,
                                    DefinitionName = "sample.models.Order",
                                    ResolutionStatus = nestedArgumentStatus
                                }
                            ]
                            : [],
                        ResolutionStatus = typeStatus
                    }
                }
            ]
        };
    }
}
