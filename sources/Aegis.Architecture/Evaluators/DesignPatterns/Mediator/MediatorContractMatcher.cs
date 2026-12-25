using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Evaluators.DesignPatterns.Mediator;

/// <summary>
/// Matches provider-neutral constructed type identities to language-qualified mediator contract definitions.
/// This component does not resolve symbols, correlate calls, or infer identity from display strings.
/// </summary>
public static class MediatorContractMatcher
{
    public static MediatorContractMatchResolution Match(
        string language,
        SemanticTypeIdentity? constructedTypeIdentity,
        MediatorContractRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        if (string.IsNullOrWhiteSpace(language)
            || !IsCompleteConstructedIdentity(constructedTypeIdentity))
        {
            return Create(MediatorContractMatchStatus.Unavailable, constructedTypeIdentity);
        }

        var candidates = registry.FindExact(
            language,
            constructedTypeIdentity!.DefinitionName!,
            constructedTypeIdentity.GenericArity);

        if (candidates.Count == 0)
        {
            return Create(MediatorContractMatchStatus.NoMatch, constructedTypeIdentity);
        }

        if (candidates.Count > 1)
        {
            return new MediatorContractMatchResolution(
                MediatorContractMatchStatus.Ambiguous,
                constructedTypeIdentity,
                null,
                null,
                Array.AsReadOnly(candidates.ToArray()));
        }

        var definition = candidates[0];
        SemanticTypeIdentity? handledMessageTypeIdentity = null;
        if (definition.HandledMessageTypeArgumentPosition is int argumentPosition)
        {
            if (argumentPosition < 0 || argumentPosition >= constructedTypeIdentity.TypeArguments.Count)
            {
                return Create(MediatorContractMatchStatus.Unavailable, constructedTypeIdentity);
            }

            handledMessageTypeIdentity = constructedTypeIdentity.TypeArguments[argumentPosition];
        }

        return new MediatorContractMatchResolution(
            MediatorContractMatchStatus.Matched,
            constructedTypeIdentity,
            definition,
            handledMessageTypeIdentity,
            Array.AsReadOnly(candidates.ToArray()));
    }

    private static bool IsCompleteConstructedIdentity(SemanticTypeIdentity? identity)
    {
        if (identity is null
            || identity.Kind != SemanticTypeIdentityKind.NamedType
            || identity.ResolutionStatus != SemanticEvidenceResolutionStatus.Resolved
            || string.IsNullOrWhiteSpace(identity.DefinitionName)
            || identity.GenericArity < 0
            || identity.TypeArguments.Count != identity.GenericArity)
        {
            return false;
        }

        return identity.TypeArguments.All(IsCompleteTypeArgument);
    }

    private static bool IsCompleteTypeArgument(SemanticTypeIdentity identity)
    {
        if (identity.ResolutionStatus != SemanticEvidenceResolutionStatus.Resolved)
            return false;

        return identity.Kind switch
        {
            SemanticTypeIdentityKind.NamedType =>
                !string.IsNullOrWhiteSpace(identity.DefinitionName)
                && identity.GenericArity >= 0
                && identity.TypeArguments.Count == identity.GenericArity
                && identity.TypeArguments.All(IsCompleteTypeArgument),
            SemanticTypeIdentityKind.TypeParameter =>
                !string.IsNullOrWhiteSpace(identity.SymbolIdentity),
            SemanticTypeIdentityKind.Array =>
                identity.ArrayRank > 0
                && identity.TypeArguments.Count == 1
                && IsCompleteTypeArgument(identity.TypeArguments[0]),
            SemanticTypeIdentityKind.Pointer =>
                identity.TypeArguments.Count == 1
                && IsCompleteTypeArgument(identity.TypeArguments[0]),
            SemanticTypeIdentityKind.Dynamic => identity.TypeArguments.Count == 0,
            _ => false
        };
    }

    private static MediatorContractMatchResolution Create(
        MediatorContractMatchStatus status,
        SemanticTypeIdentity? identity) =>
        new(status, identity, null, null, Array.Empty<MediatorContractDefinition>());
}
