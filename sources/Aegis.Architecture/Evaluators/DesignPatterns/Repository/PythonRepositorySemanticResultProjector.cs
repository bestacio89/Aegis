using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Evaluators.DesignPatterns.Repository;

/// <summary>
/// Projects resolved repository contract, declared consumer, and Python data-access
/// evidence into evaluator facts without inferring runtime composition.
/// </summary>
public static class PythonRepositorySemanticResultProjector
{
    public static IReadOnlyList<ArchitectureEvaluatorResult> Build(
        PythonRepositoryContractIndex index,
        IReadOnlyList<DataAccessEvidence> persistenceEvidence,
        string evaluatorName,
        string projectPath)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(persistenceEvidence);
        ArgumentException.ThrowIfNullOrWhiteSpace(evaluatorName);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectPath);

        var results = new List<ArchitectureEvaluatorResult>();

        foreach (var match in index.Matches)
        {
            var result = CreateResult(evaluatorName, match.Implementation, projectPath);
            result.RelatedPattern = "Repository";
            result.Metrics["ResolvedRepositoryImplementation"] = 1d;
            result.Metadata["SemanticEvidenceKind"] = "ResolvedInheritance";
            result.Metadata["RepositoryContractIdentity"] = match.ContractTypeIdentity.DefinitionName ?? string.Empty;
            result.Metadata["RepositoryContractGenericArity"] =
                match.ContractTypeIdentity.GenericArity.ToString(System.Globalization.CultureInfo.InvariantCulture);
            result.Metadata["DependencyInjectionEstablished"] = bool.FalseString;
            result.Metadata["RuntimeSelectionEstablished"] = bool.FalseString;
            results.Add(result);
        }

        foreach (var consumer in index.Consumers)
        {
            var result = CreateResult(evaluatorName, consumer.Consumer, projectPath);
            result.RelatedPattern = "Repository";
            result.Metrics["DeclaredRepositoryConsumerDependency"] = 1d;
            result.Metadata["SemanticEvidenceKind"] = "ConstructorParameterAnnotation";
            result.Metadata["RepositoryContractIdentity"] = consumer.ContractTypeIdentity.DefinitionName ?? string.Empty;
            result.Metadata["RepositoryContractGenericArity"] =
                consumer.ContractTypeIdentity.GenericArity.ToString(System.Globalization.CultureInfo.InvariantCulture);
            result.Metadata["DependencyInjectionEstablished"] = bool.FalseString;
            result.Metadata["RuntimeSelectionEstablished"] = bool.FalseString;
            results.Add(result);
        }

        foreach (var evidence in persistenceEvidence.Where(evidence =>
                     StringComparer.OrdinalIgnoreCase.Equals(evidence.Language, "Python")
                     && (evidence.Operation is DataIntegrationOperation.Read or DataIntegrationOperation.Write)))
        {
            var result = new ArchitectureEvaluatorResult(
                evaluatorName,
                evidence.DataObjectIdentity ?? evidence.Technology)
            {
                Category = "DataAccess",
                Language = "Python",
                File = evidence.SourceFile,
                LineNumber = evidence.StartLine,
                Evidence = evidence.DeclarationEvidence
            };
            result.Metrics["PersistenceOperationObserved"] = 1d;
            result.Metrics["PersistenceOperationResolved"] =
                evidence.ResolutionStatus == IntegrationEvidenceResolutionStatus.Resolved ? 1d : 0d;
            result.Metadata["SemanticEvidenceKind"] = "PythonDataAccess";
            result.Metadata["PersistenceOperation"] = evidence.Operation.ToString();
            result.Metadata["PersistenceTechnology"] = evidence.Technology;
            result.Metadata["PersistenceResolutionStatus"] = evidence.ResolutionStatus.ToString();
            result.Metadata["RepositoryImplementationAttribution"] = "NotEstablished";
            result.Metadata["ModulePath"] = evidence.ModulePath;
            results.Add(result);
        }

        return results.AsReadOnly();
    }

    private static ArchitectureEvaluatorResult CreateResult(
        string evaluatorName,
        SemanticSymbol symbol,
        string projectPath)
    {
        var result = new ArchitectureEvaluatorResult(evaluatorName, symbol.QualifiedName)
        {
            Category = "DesignPatterns",
            Language = "Python",
            File = symbol.FilePath,
            LineNumber = symbol.StartLine,
            RelatedPattern = "Repository",
            Evidence = symbol.Id,
            ProjectName = Path.GetFileName(projectPath)
        };
        result.Metadata["FilePath"] = symbol.FilePath ?? string.Empty;
        result.Metadata["SemanticSymbolId"] = symbol.Id;
        result.Metadata["SemanticEvidenceResolution"] = symbol.EvidenceResolutionStatus.ToString();
        return result;
    }
}
