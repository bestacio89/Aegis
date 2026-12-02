using Aegis.Architecture.Evaluators.DesignPatterns.Mediator;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Aegis.Shared.Architecture.Models.Policies.Architecture;
using FluentAssertions;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class MediatorContractMatcherTests
{
    [Fact]
    public void Match_returns_exact_language_qualified_generic_contract_and_structural_message_identity()
    {
        var registry = CreateRegistry();
        var messageType = Named("sample.Order");
        var contractType = Named("org.example.IRequestHandler", 1, messageType);

        var result = MediatorContractMatcher.Match("Java", contractType, registry);

        result.Status.Should().Be(MediatorContractMatchStatus.Matched);
        result.Definition.Should().NotBeNull();
        result.Definition!.FullyQualifiedName.Should().Be("org.example.IRequestHandler");
        result.HandledMessageTypeIdentity.Should().Be(messageType);
        result.ConstructedTypeIdentity.Should().Be(contractType);
    }

    [Fact]
    public void Match_distinguishes_constructed_arguments_for_the_same_contract_definition()
    {
        var registry = CreateRegistry();
        var order = MediatorContractMatcher.Match("Java", Named("org.example.IRequestHandler", 1, Named("sample.Order")), registry);
        var invoice = MediatorContractMatcher.Match("Java", Named("org.example.IRequestHandler", 1, Named("sample.Invoice")), registry);

        order.Status.Should().Be(MediatorContractMatchStatus.Matched);
        invoice.Status.Should().Be(MediatorContractMatchStatus.Matched);
        order.ConstructedTypeIdentity.Should().NotBeEquivalentTo(invoice.ConstructedTypeIdentity);
        order.HandledMessageTypeIdentity!.DefinitionName.Should().Be("sample.Order");
        invoice.HandledMessageTypeIdentity!.DefinitionName.Should().Be("sample.Invoice");
    }

    [Fact]
    public void Match_preserves_nested_constructed_message_identity()
    {
        var nested = Named("sample.Box", 1, Named("sample.Order"));
        var result = MediatorContractMatcher.Match(
            "Java",
            Named("org.example.IRequestHandler", 1, nested),
            CreateRegistry());

        result.Status.Should().Be(MediatorContractMatchStatus.Matched);
        result.HandledMessageTypeIdentity.Should().Be(nested);
        result.HandledMessageTypeIdentity!.TypeArguments[0].DefinitionName.Should().Be("sample.Order");
    }

    [Fact]
    public void Match_preserves_resolved_type_parameter_identity()
    {
        var parameter = new SemanticTypeIdentity
        {
            Kind = SemanticTypeIdentityKind.TypeParameter,
            DefinitionName = "TMessage",
            SymbolIdentity = "java:type-parameter:sample.Handler:TMessage",
            ResolutionStatus = SemanticEvidenceResolutionStatus.Resolved
        };

        var result = MediatorContractMatcher.Match(
            "Java",
            Named("org.example.IRequestHandler", 1, parameter),
            CreateRegistry());

        result.Status.Should().Be(MediatorContractMatchStatus.Matched);
        result.HandledMessageTypeIdentity.Should().Be(parameter);
    }

    [Fact]
    public void Match_returns_unavailable_for_unresolved_or_malformed_constructed_identity()
    {
        var registry = CreateRegistry();
        var unresolvedArgument = new SemanticTypeIdentity
        {
            Kind = SemanticTypeIdentityKind.Unknown,
            ResolutionStatus = SemanticEvidenceResolutionStatus.Unavailable
        };

        var unresolved = MediatorContractMatcher.Match(
            "Java",
            Named("org.example.IRequestHandler", 1, unresolvedArgument),
            registry);
        var rawGeneric = MediatorContractMatcher.Match(
            "Java",
            Named("org.example.IRequestHandler", 1),
            registry);

        unresolved.Status.Should().Be(MediatorContractMatchStatus.Unavailable);
        rawGeneric.Status.Should().Be(MediatorContractMatchStatus.Unavailable);
        unresolved.Definition.Should().BeNull();
        rawGeneric.Definition.Should().BeNull();
    }

    [Fact]
    public void Match_does_not_match_same_qualified_name_in_a_different_language()
    {
        var result = MediatorContractMatcher.Match(
            "Kotlin",
            Named("org.example.IRequestHandler", 1, Named("sample.Order")),
            CreateRegistry());

        result.Status.Should().Be(MediatorContractMatchStatus.NoMatch);
    }

    [Fact]
    public void Match_returns_ambiguous_when_multiple_registered_definitions_match_exact_identity()
    {
        var policy = new DesignPatternPolicy();
        policy.MediatorContractEntries.Add(Entry("Library.One"));
        policy.MediatorContractEntries.Add(Entry("Library.Two"));
        var registry = MediatorContractRegistryLoader.Load(policy);

        var result = MediatorContractMatcher.Match(
            "Java",
            Named("org.example.IRequestHandler", 1, Named("sample.Order")),
            registry);

        result.Status.Should().Be(MediatorContractMatchStatus.Ambiguous);
        result.Candidates.Should().HaveCount(2);
        result.Definition.Should().BeNull();
    }

    private static MediatorContractRegistry CreateRegistry()
    {
        var policy = new DesignPatternPolicy();
        policy.MediatorContractEntries.Add(Entry("Library.One"));
        return MediatorContractRegistryLoader.Load(policy);
    }

    private static MediatorContractPolicyEntry Entry(string library) => new()
    {
        Language = "Java",
        Library = library,
        Role = "Handler",
        FullyQualifiedName = "org.example.IRequestHandler",
        GenericArity = 1,
        HandledMessageTypeArgumentPosition = 0
    };

    private static SemanticTypeIdentity Named(
        string definitionName,
        int genericArity = 0,
        params SemanticTypeIdentity[] arguments) => new()
    {
        Kind = SemanticTypeIdentityKind.NamedType,
        DefinitionName = definitionName,
        GenericArity = genericArity,
        TypeArguments = arguments,
        ResolutionStatus = SemanticEvidenceResolutionStatus.Resolved
    };
}
