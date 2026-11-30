using System;
using System.IO;
using System.Linq;
using Aegis.Architecture.Evaluators.DesignPatterns;
using Aegis.Architecture.Evaluators.DesignPatterns.Mediator;
using Aegis.Shared.Architecture.Models.Policies.Architecture;
using Xunit;

namespace Aegis.Architecture.Tests.DesignPatterns.Mediator;

public sealed class MediatorContractRegistryTests
{
    [Fact]
    public void Load_includes_verified_first_party_and_external_framework_contracts()
    {
        var registry = MediatorContractRegistryLoader.Load(new DesignPatternPolicy());

        Assert.Contains(registry.Definitions, definition =>
            definition.Library == "Franz.Common.Mediator"
            && definition.PackageId == "Franz.Common.Mediator"
            && definition.FullyQualifiedName == "Franz.Common.Mediator.Dispatchers.IDispatcher"
            && definition.Role == MediatorContractRole.Dispatcher);

        Assert.Contains(registry.Definitions, definition =>
            definition.Library == "MediatR"
            && definition.PackageId == "MediatR"
            && definition.FullyQualifiedName == "MediatR.IMediator"
            && definition.Role == MediatorContractRole.Dispatcher);

        Assert.Contains(registry.Definitions, definition =>
            definition.Library == "MediatR"
            && definition.PackageId == "MediatR.Contracts"
            && definition.FullyQualifiedName == "MediatR.IRequest"
            && definition.Role == MediatorContractRole.Message);
    }

    [Fact]
    public void Built_in_definitions_preserve_generic_arity_and_handled_message_position()
    {
        var registry = MediatorContractRegistryLoader.Load(new DesignPatternPolicy());

        var franzCommandHandler = Assert.Single(registry.FindExact(
            "C#", "Franz.Common.Mediator.Handlers.ICommandHandler", 2));
        Assert.Equal(0, franzCommandHandler.HandledMessageTypeArgumentPosition);

        var mediatRRequestHandler = Assert.Single(registry.FindExact(
            "C#", "MediatR.IRequestHandler", 2));
        Assert.Equal(0, mediatRRequestHandler.HandledMessageTypeArgumentPosition);

        var mediatRDispatcher = Assert.Single(registry.FindExact(
            "C#", "MediatR.IMediator", 0));
        Assert.Null(mediatRDispatcher.HandledMessageTypeArgumentPosition);
    }

    [Fact]
    public void Simple_name_lookup_preserves_distinct_framework_candidates()
    {
        var registry = MediatorContractRegistryLoader.Load(new DesignPatternPolicy());

        var candidates = registry.FindBySimpleName("INotificationHandler", "C#");

        Assert.Equal(2, candidates.Count);
        Assert.Equal(
            new[]
            {
                "Franz.Common.Mediator.Messages.INotificationHandler",
                "MediatR.INotificationHandler"
            },
            candidates.Select(candidate => candidate.FullyQualifiedName).OrderBy(name => name));
    }

    [Fact]
    public void Policy_defined_contract_uses_the_same_lookup_path_and_retains_provenance()
    {
        var policy = new DesignPatternPolicy();
        policy.MediatorContractEntries.Add(new MediatorContractPolicyEntry
        {
            Language = "C#",
            Library = "Company.InternalMediator",
            PackageId = "Company.InternalMediator",
            VersionRange = "[1.0.0,)",
            Role = "Dispatcher",
            FullyQualifiedName = "Company.Messaging.IRequestRouter",
            GenericArity = 0,
            SourceNote = "Team-owned mediator dispatcher."
        });

        var registry = MediatorContractRegistryLoader.Load(policy);
        var definition = Assert.Single(registry.FindExact(
            "C#", "Company.Messaging.IRequestRouter", 0));

        Assert.Equal("Company.InternalMediator", definition.Library);
        Assert.Equal(MediatorContractDefinitionSource.Policy, definition.Source);
        Assert.Equal("Company.InternalMediator", definition.PackageId);
    }

    [Fact]
    public void Exact_identity_collisions_are_retained_as_ambiguous_candidates()
    {
        var policy = new DesignPatternPolicy();
        policy.MediatorContractEntries.Add(new MediatorContractPolicyEntry
        {
            Language = "C#",
            Library = "Company.MediatorA",
            PackageId = "Company.MediatorA",
            Role = "Dispatcher",
            FullyQualifiedName = "Company.Messaging.IDispatcher",
            GenericArity = 0,
            SourceNote = "First implementation."
        });
        policy.MediatorContractEntries.Add(new MediatorContractPolicyEntry
        {
            Language = "C#",
            Library = "Company.MediatorB",
            PackageId = "Company.MediatorB",
            Role = "Message",
            FullyQualifiedName = "Company.Messaging.IDispatcher",
            GenericArity = 0,
            SourceNote = "Conflicting declaration."
        });

        var registry = MediatorContractRegistryLoader.Load(policy);

        Assert.Equal(2, registry.FindExact(
            "C#", "Company.Messaging.IDispatcher", 0).Count);
    }

    [Fact]
    public void Duplicate_identical_policy_definitions_are_rejected()
    {
        var entry = new MediatorContractPolicyEntry
        {
            Language = "C#",
            Library = "Company.Mediator",
            PackageId = "Company.Mediator",
            Role = "Dispatcher",
            FullyQualifiedName = "Company.Messaging.IDispatcher",
            GenericArity = 0,
            SourceNote = "Team-owned dispatcher."
        };
        var policy = new DesignPatternPolicy();
        policy.MediatorContractEntries.Add(entry);
        policy.MediatorContractEntries.Add(new MediatorContractPolicyEntry
        {
            Language = entry.Language,
            Library = entry.Library,
            PackageId = entry.PackageId,
            Role = entry.Role,
            FullyQualifiedName = entry.FullyQualifiedName,
            GenericArity = entry.GenericArity,
            SourceNote = entry.SourceNote
        });

        Assert.Throws<InvalidOperationException>(
            () => MediatorContractRegistryLoader.Load(policy));
    }

    [Fact]
    public void Registry_order_is_deterministic()
    {
        var first = MediatorContractRegistryLoader.Load(new DesignPatternPolicy());
        var second = MediatorContractRegistryLoader.Load(new DesignPatternPolicy());

        Assert.Equal(
            first.Definitions.Select(Describe),
            second.Definitions.Select(Describe));
    }

    [Fact]
    public void Mediator_evaluator_contains_no_framework_specific_library_identifiers()
    {
        var registry = MediatorContractRegistryLoader.Load(new DesignPatternPolicy());
        var sourcePath = Path.Combine(
            FindRepositoryRoot(),
            "sources",
            "Aegis.Architecture",
            "Evaluators",
            "DesignPatterns",
            "MediatorPatternEvaluator.cs");
        var source = File.ReadAllText(sourcePath);

        var libraryIdentifiers = registry.Definitions
            .Select(definition => definition.Library)
            .Distinct(StringComparer.Ordinal);

        foreach (var libraryIdentifier in libraryIdentifiers)
            Assert.DoesNotContain(libraryIdentifier, source, StringComparison.Ordinal);
    }

    private static string Describe(MediatorContractDefinition definition) =>
        string.Join("|",
            definition.Language,
            definition.Library,
            definition.PackageId,
            definition.VersionRange,
            definition.Role,
            definition.MessageKind,
            definition.FullyQualifiedName,
            definition.GenericArity,
            definition.HandledMessageTypeArgumentPosition,
            definition.SourceNote,
            definition.Source);

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "sources"))
                && Directory.Exists(Path.Combine(directory.FullName, "tests")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException(
            "Could not locate the Aegis repository root for mediator registry tests.");
    }
}
