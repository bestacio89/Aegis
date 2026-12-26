using System.Text.Json;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Xunit;

namespace Aegis.Shared.Tests;

public sealed class ArchitecturalClassificationClaimTests
{
    [Fact]
    public void Membership_round_trip_preserves_primary_responsibility_and_secondary_capability_claims()
    {
        var membership = new ArchitecturalComponentMembership
        {
            CodeComponentId = "csharp-project:/workspace/src/Orders",
            ArchitecturalComponentId = "orders-application",
            PrimaryResponsibility = new ArchitecturalClassificationClaim
            {
                Value = "Application",
                RuleId = "csharp.semantic.application-service",
                Confidence = 0.94,
                Explanation = "Resolved application handlers and orchestration relationships support this responsibility.",
                EvidenceIds = ["0:2", "0:5"],
                EvidenceReferences =
                [
                    new(ArchitecturalClassificationEvidenceKind.Declaration, "0:2"),
                    new(ArchitecturalClassificationEvidenceKind.Relationship, "0:0")
                ]
            },
            SecondaryCapabilities =
            [
                new ArchitecturalClassificationClaim
                {
                    Value = "Messaging",
                    RuleId = "csharp.semantic.message-consumer",
                    Confidence = 0.91,
                    Explanation = "Resolved message-consumer declarations support this capability.",
                    EvidenceIds = ["0:8"],
                    EvidenceReferences =
                    [
                        new(ArchitecturalClassificationEvidenceKind.MessageIntegration, "0:1")
                    ]
                },
                new ArchitecturalClassificationClaim
                {
                    Value = "Persistence",
                    RuleId = "csharp.semantic.repository-implementation",
                    Confidence = 0.87,
                    Explanation = "Resolved repository implementations support this capability.",
                    EvidenceIds = ["0:11", "0:12"],
                    EvidenceReferences =
                    [
                        new(ArchitecturalClassificationEvidenceKind.Declaration, "0:11"),
                        new(ArchitecturalClassificationEvidenceKind.Relationship, "0:4")
                    ]
                }
            ]
        };

        var json = JsonSerializer.Serialize(membership);
        var restored = JsonSerializer.Deserialize<ArchitecturalComponentMembership>(json);

        Assert.NotNull(restored);
        Assert.Equal("Application", restored.PrimaryResponsibility!.Value);
        Assert.Equal("csharp.semantic.application-service", restored.PrimaryResponsibility.RuleId);
        Assert.Equal(0.94, restored.PrimaryResponsibility.Confidence);
        Assert.Equal(["0:2", "0:5"], restored.PrimaryResponsibility.EvidenceIds);
        Assert.Collection(
            restored.PrimaryResponsibility.EvidenceReferences,
            reference =>
            {
                Assert.Equal(ArchitecturalClassificationEvidenceKind.Declaration, reference.Kind);
                Assert.Equal("0:2", reference.EvidenceId);
            },
            reference =>
            {
                Assert.Equal(ArchitecturalClassificationEvidenceKind.Relationship, reference.Kind);
                Assert.Equal("0:0", reference.EvidenceId);
            });
        Assert.Collection(
            restored.SecondaryCapabilities,
            messaging =>
            {
                Assert.Equal("Messaging", messaging.Value);
                Assert.Equal("csharp.semantic.message-consumer", messaging.RuleId);
                Assert.Equal(0.91, messaging.Confidence);
                Assert.Equal(["0:8"], messaging.EvidenceIds);
                var reference = Assert.Single(messaging.EvidenceReferences);
                Assert.Equal(ArchitecturalClassificationEvidenceKind.MessageIntegration, reference.Kind);
                Assert.Equal("0:1", reference.EvidenceId);
            },
            persistence =>
            {
                Assert.Equal("Persistence", persistence.Value);
                Assert.Equal("csharp.semantic.repository-implementation", persistence.RuleId);
                Assert.Equal(0.87, persistence.Confidence);
                Assert.Equal(["0:11", "0:12"], persistence.EvidenceIds);
                Assert.Collection(
                    persistence.EvidenceReferences,
                    declaration =>
                    {
                        Assert.Equal(ArchitecturalClassificationEvidenceKind.Declaration, declaration.Kind);
                        Assert.Equal("0:11", declaration.EvidenceId);
                    },
                    relationship =>
                    {
                        Assert.Equal(ArchitecturalClassificationEvidenceKind.Relationship, relationship.Kind);
                        Assert.Equal("0:4", relationship.EvidenceId);
                    });
            });
    }

    [Fact]
    public void Membership_defaults_to_no_primary_responsibility_and_no_secondary_capabilities()
    {
        var membership = new ArchitecturalComponentMembership();

        Assert.Null(membership.PrimaryResponsibility);
        Assert.Empty(membership.SecondaryCapabilities);
    }
}
