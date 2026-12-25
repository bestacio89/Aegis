using Aegis.Architecture.Evaluators.DesignPatterns.Repository;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using FluentAssertions;
using Xunit;

namespace Aegis.Architecture.Tests.DesignPatterns.Repository;

public sealed class PythonRepositorySemanticResultProjectorTests
{
    [Fact]
    public void Build_projects_implementation_consumer_and_persistence_evidence_without_runtime_claims()
    {
        var implementation = CreateSymbol("OrderRepository", "sample.infrastructure.OrderRepository");
        var consumer = CreateSymbol("OrderService", "sample.application.OrderService");
        var contract = CreateSymbol("IOrderRepository", "sample.contracts.IOrderRepository");
        var identity = new SemanticTypeIdentity
        {
            Kind = SemanticTypeIdentityKind.NamedType,
            DefinitionName = "sample.contracts.IOrderRepository",
            GenericArity = 0,
            ResolutionStatus = SemanticEvidenceResolutionStatus.Resolved
        };
        var index = new PythonRepositoryContractIndex(
            [new PythonRepositoryContractMatch(implementation, contract, identity)],
            [],
            true)
        {
            Consumers = [new PythonRepositoryConsumerMatch(consumer, contract, identity)]
        };
        var persistence = new DataAccessEvidence
        {
            EvidenceId = "data-read",
            Language = "Python",
            Framework = "SQLAlchemy",
            ProviderId = "python-sqlalchemy",
            ModulePath = "/workspace/sample",
            SourceFile = "/workspace/sample/repository.py",
            StartLine = 18,
            StartColumn = 4,
            Operation = DataIntegrationOperation.Read,
            Technology = "SQLAlchemy",
            ResolutionStatus = IntegrationEvidenceResolutionStatus.Resolved,
            DeclarationEvidence = "session.execute(statement)"
        };

        var results = PythonRepositorySemanticResultProjector.Build(
            index,
            [persistence],
            "RepositoryPatternEvaluator",
            "/workspace/sample");

        results.Should().HaveCount(3);
        results.Should().ContainSingle(result =>
            result.Metrics.ContainsKey("ResolvedRepositoryImplementation")
            && result.Metadata["RuntimeSelectionEstablished"] == bool.FalseString);
        results.Should().ContainSingle(result =>
            result.Metrics.ContainsKey("DeclaredRepositoryConsumerDependency")
            && result.Metadata["DependencyInjectionEstablished"] == bool.FalseString);
        results.Should().ContainSingle(result =>
            result.Metrics.ContainsKey("PersistenceOperationResolved")
            && result.Metrics["PersistenceOperationResolved"] == 1d
            && result.Metadata["RepositoryImplementationAttribution"] == "NotEstablished");
        var mapping = new DataAccessEvidence
        {
            EvidenceId = "data-mapping",
            Language = "Python",
            Framework = "SQLAlchemy",
            ProviderId = "python-sqlalchemy",
            ModulePath = "/workspace/sample",
            SourceFile = "/workspace/sample/repository.py",
            StartLine = 19,
            StartColumn = 4,
            Operation = DataIntegrationOperation.Mapping,
            Technology = "SQLAlchemy",
            ResolutionStatus = IntegrationEvidenceResolutionStatus.Resolved,
            DeclarationEvidence = "mapping observation"
        };
        var nonPython = new DataAccessEvidence
        {
            EvidenceId = "java-read",
            Language = "Java",
            Framework = "Hibernate",
            ProviderId = "java-hibernate",
            ModulePath = "/workspace/sample",
            SourceFile = "/workspace/sample/Repository.java",
            StartLine = 20,
            StartColumn = 4,
            Operation = DataIntegrationOperation.Read,
            Technology = "Hibernate",
            ResolutionStatus = IntegrationEvidenceResolutionStatus.Resolved,
            DeclarationEvidence = "session.get(Order.class, id)"
        };
        var filteredResults = PythonRepositorySemanticResultProjector.Build(
            index,
            [persistence, mapping, nonPython],
            "RepositoryPatternEvaluator",
            "/workspace/sample");
        filteredResults.Should().HaveCount(3);

    }

    private static SemanticSymbol CreateSymbol(string name, string qualifiedName) =>
        new()
        {
            Id = $"python:{qualifiedName}",
            Kind = SemanticSymbolKind.Class,
            Name = name,
            QualifiedName = qualifiedName,
            Language = "Python",
            FilePath = "/workspace/sample/source.py",
            StartLine = 1,
            Origin = SemanticSymbolOrigin.Source,
            EvidenceResolutionStatus = SemanticEvidenceResolutionStatus.Resolved
        };
}
