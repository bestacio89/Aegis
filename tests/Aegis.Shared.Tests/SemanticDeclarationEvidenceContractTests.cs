using System.Text.Json;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Xunit;

namespace Aegis.Shared.Tests;

public sealed class SemanticDeclarationEvidenceContractTests
{
    [Fact]
    public void Declaration_roles_distinguish_semantically_different_source_constructs()
    {
        Assert.NotEqual(SemanticDeclarationRole.Parameter, SemanticDeclarationRole.RecordComponent);
        Assert.NotEqual(SemanticDeclarationRole.Field, SemanticDeclarationRole.Constant);
        Assert.NotEqual(SemanticDeclarationRole.Property, SemanticDeclarationRole.Accessor);
        Assert.NotEqual(SemanticDeclarationRole.Function, SemanticDeclarationRole.Method);
    }

    [Fact]
    public void Default_accessibility_and_mutability_values_are_conservative()
    {
        Assert.Equal(SemanticAccessibility.Unknown, default(SemanticAccessibility));
        Assert.Equal(SemanticMutability.Unknown, default(SemanticMutability));
    }

    [Fact]
    public void Accessibility_and_mutability_preserve_unknown_and_non_applicable_states()
    {
        Assert.Equal(SemanticAccessibility.Unknown, new SemanticSymbol().EffectiveAccessibility);
        Assert.Equal(SemanticMutability.Unknown, new SemanticSymbol().Mutability);

        var symbol = new SemanticSymbol
        {
            DeclarationRole = SemanticDeclarationRole.Method,
            EffectiveAccessibility = SemanticAccessibility.NotApplicable,
            Mutability = SemanticMutability.NotApplicable
        };

        Assert.Equal(SemanticAccessibility.NotApplicable, symbol.EffectiveAccessibility);
        Assert.Equal(SemanticMutability.NotApplicable, symbol.Mutability);
    }

    [Fact]
    public void Evidence_resolution_is_independent_from_relationship_resolution()
    {
        var symbol = new SemanticSymbol
        {
            Id = "provider-symbol-1",
            EvidenceResolutionStatus = SemanticEvidenceResolutionStatus.Declared
        };
        var relationship = new SemanticRelationship
        {
            Id = "relationship-1",
            ResolutionStatus = SemanticResolutionStatus.Unresolved
        };

        Assert.Equal(SemanticEvidenceResolutionStatus.Declared, symbol.EvidenceResolutionStatus);
        Assert.Equal(SemanticResolutionStatus.Unresolved, relationship.ResolutionStatus);
    }

    [Fact]
    public void Semantic_annotations_are_serialized_as_provider_neutral_metadata()
    {
        var symbol = new SemanticSymbol
        {
            Id = "symbol-1",
            Language = "C#",
            DeclarationRole = SemanticDeclarationRole.RecordComponent,
            EffectiveAccessibility = SemanticAccessibility.Public,
            Mutability = SemanticMutability.ReadOnly,
            EvidenceResolutionStatus = SemanticEvidenceResolutionStatus.Resolved,
            SemanticAnnotations = new(StringComparer.Ordinal)
            {
                ["framework.aspnet.lifecycle"] = "true",
                ["language.record.component"] = "true"
            }
        };

        var json = JsonSerializer.SerializeToElement(symbol);

        Assert.Equal(
            nameof(SemanticDeclarationRole.RecordComponent),
            json.GetProperty("DeclarationRole").GetString());
        Assert.Equal(
            nameof(SemanticAccessibility.Public),
            json.GetProperty("EffectiveAccessibility").GetString());
        Assert.Equal(
            nameof(SemanticMutability.ReadOnly),
            json.GetProperty("Mutability").GetString());
        Assert.Equal(
            nameof(SemanticEvidenceResolutionStatus.Resolved),
            json.GetProperty("EvidenceResolutionStatus").GetString());
        Assert.Equal(
            "true",
            json.GetProperty("SemanticAnnotations")
                .GetProperty("framework.aspnet.lifecycle")
                .GetString());
    }

    [Fact]
    public void Existing_symbol_contract_remains_constructible_without_new_evidence()
    {
        var symbol = new SemanticSymbol
        {
            Id = "legacy-provider-symbol",
            Kind = SemanticSymbolKind.Class,
            Name = "Example",
            QualifiedName = "Sample.Example",
            Language = "C#",
            ProjectPath = "/workspace/sample",
            DeclarationKind = "Class",
            Visibility = "Public",
            IsPublic = true
        };

        Assert.Equal(SemanticDeclarationRole.Unknown, symbol.DeclarationRole);
        Assert.Equal(SemanticAccessibility.Unknown, symbol.EffectiveAccessibility);
        Assert.Equal(SemanticMutability.Unknown, symbol.Mutability);
        Assert.Equal(SemanticEvidenceResolutionStatus.Unavailable, symbol.EvidenceResolutionStatus);
        Assert.Empty(symbol.SemanticAnnotations);
    }
}
