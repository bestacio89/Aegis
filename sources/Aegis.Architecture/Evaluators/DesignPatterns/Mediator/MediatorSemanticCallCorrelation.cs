using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// Correlation of one provider-native call occurrence with a mediator contract.
/// A match describes static compiler evidence, not runtime dispatch or execution.
/// </summary>
public sealed record MediatorSemanticCallCorrelation(
    MediatorSemanticCallCorrelationStatus Status,
    SemanticRelationshipEvidence Evidence,
    SemanticSymbol? Caller,
    SemanticSymbol? TargetMethod,
    MediatorContractMatchResolution ContractMatch,
    SemanticSymbol? ContractMember,
    bool IsImplementationCall);
