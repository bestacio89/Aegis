using Aegis.SDK.Extensions;
using Aegis.SDK.Services;
using Aegis.Shared.Architecture.Models.Policies;
using Aegis.Shared.Architecture.Models.Policies.Architecture;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.Threading.Tasks;
using Xunit;

namespace Aegis.Sdk.Tests;

public sealed class PolicyRegistrationTests
{
    [Fact]
    public void AddAegisPolicies_binds_root_architecture_document_to_aggregate_policy()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["EnforceLayerBoundaries"] = "true",
                ["AllowedDependencies:Api:0"] = "Application",
                ["DesignPatterns:EnforceCommandPattern"] = "true",
                ["DesignPatterns:EnforceStrategyPattern"] = "true",
                ["DesignPatterns:EnforceObserverPattern"] = "true"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddAegisPolicies(configuration);

        using var provider = services.BuildServiceProvider(validateScopes: true);
        using var scope = provider.CreateScope();
        var scopedServices = scope.ServiceProvider;

        var aggregatePolicy = scopedServices
            .GetRequiredService<IOptions<AegisArchitecturePolicy>>()
            .Value;
        var architecturePolicy = scopedServices
            .GetRequiredService<IOptions<ArchitecturePolicy>>()
            .Value;
        var designPatternPolicy = scopedServices
            .GetRequiredService<IOptions<DesignPatternPolicy>>()
            .Value;

        Assert.True(aggregatePolicy.Architecture.EnforceLayerBoundaries);
        Assert.Contains(
            "Application",
            aggregatePolicy.Architecture.AllowedDependencies["Api"]);
        Assert.True(aggregatePolicy.Architecture.DesignPatterns.EnforceCommandPattern);
        Assert.True(aggregatePolicy.Architecture.DesignPatterns.EnforceStrategyPattern);
        Assert.True(aggregatePolicy.Architecture.DesignPatterns.EnforceObserverPattern);

        Assert.True(architecturePolicy.EnforceLayerBoundaries);
        Assert.True(designPatternPolicy.EnforceCommandPattern);
        Assert.True(designPatternPolicy.EnforceStrategyPattern);
        Assert.True(designPatternPolicy.EnforceObserverPattern);
    }
    [Fact]
    public void AddAegisPolicies_loads_the_policy_directory_when_optional_documents_are_missing()
    {
        var configurationDirectory = Path.Combine(AppContext.BaseDirectory, "config");
        var architecturePath = Path.Combine(configurationDirectory, "architecture.policy.json");
        var directoryExisted = Directory.Exists(configurationDirectory);
        var previousArchitectureDocument = File.Exists(architecturePath)
            ? File.ReadAllText(architecturePath)
            : null;

        try
        {
            Directory.CreateDirectory(configurationDirectory);
            File.WriteAllText(
                architecturePath,
                """
                {
                  "EnforceLayerBoundaries": true,
                  "DesignPatterns": {
                    "EnforceCommandPattern": true
                  }
                }
                """);

            var services = new ServiceCollection();
            services.AddAegisPolicies();

            using var provider = services.BuildServiceProvider(validateScopes: true);
            using var scope = provider.CreateScope();
            var policy = scope.ServiceProvider
                .GetRequiredService<IOptions<AegisArchitecturePolicy>>()
                .Value;

            Assert.True(policy.Architecture.EnforceLayerBoundaries);
            Assert.True(policy.Architecture.DesignPatterns.EnforceCommandPattern);
        }
        finally
        {
            if (previousArchitectureDocument is null)
            {
                if (File.Exists(architecturePath))
                    File.Delete(architecturePath);
            }
            else
            {
                File.WriteAllText(architecturePath, previousArchitectureDocument);
            }

            if (!directoryExisted
                && Directory.Exists(configurationDirectory)
                && !Directory.EnumerateFileSystemEntries(configurationDirectory).Any())
            {
                Directory.Delete(configurationDirectory);
            }
        }
    }


    [Fact]
    public void AddAegisPolicies_creates_one_snapshot_per_scope_and_reloads_between_scopes()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection()
            .Build();
        var state = new MutablePolicyState { MaxComplexity = 12 };

        var services = new ServiceCollection();
        services.AddAegisPolicies(configuration);
        services.Configure<AegisArchitecturePolicy>(policy =>
            policy.Complexity.MaxCyclomaticComplexity = state.MaxComplexity);

        using var provider = services.BuildServiceProvider(validateScopes: true);

        using var firstScope = provider.CreateScope();
        var firstServices = firstScope.ServiceProvider;
        var firstPolicy = firstServices.GetRequiredService<AegisArchitecturePolicy>();

        Assert.Same(firstPolicy, firstServices.GetRequiredService<IOptions<AegisArchitecturePolicy>>().Value);
        Assert.Same(firstPolicy.Architecture, firstServices.GetRequiredService<ArchitecturePolicy>());
        Assert.Same(firstPolicy.ApiConsistency, firstServices.GetRequiredService<ApiConsistencyPolicy>());
        Assert.Equal(12, firstPolicy.Complexity.MaxCyclomaticComplexity);

        state.MaxComplexity = 21;

        var policyWithinExistingScope = firstServices.GetRequiredService<AegisArchitecturePolicy>();
        Assert.Same(firstPolicy, policyWithinExistingScope);
        Assert.Equal(12, policyWithinExistingScope.Complexity.MaxCyclomaticComplexity);

        using var secondScope = provider.CreateScope();
        var secondServices = secondScope.ServiceProvider;
        var secondPolicy = secondServices.GetRequiredService<AegisArchitecturePolicy>();

        Assert.NotSame(firstPolicy, secondPolicy);
        Assert.Equal(21, secondPolicy.Complexity.MaxCyclomaticComplexity);
        Assert.Same(secondPolicy, secondServices.GetRequiredService<IOptions<AegisArchitecturePolicy>>().Value);
        Assert.Same(secondPolicy.Architecture, secondServices.GetRequiredService<ArchitecturePolicy>());
        Assert.Same(secondPolicy.ApiConsistency, secondServices.GetRequiredService<ApiConsistencyPolicy>());
    }

    [Fact]
    public void AddAegisPolicies_reads_updated_json_for_the_next_scope_without_mutating_the_current_snapshot()
    {
        var configurationDirectory = Path.Combine(AppContext.BaseDirectory, "config");
        var architecturePath = Path.Combine(configurationDirectory, "architecture.policy.json");
        var complexityPath = Path.Combine(configurationDirectory, "complexity.policy.json");
        var directoryExisted = Directory.Exists(configurationDirectory);
        var previousArchitectureDocument = File.Exists(architecturePath)
            ? File.ReadAllText(architecturePath)
            : null;
        var previousComplexityDocument = File.Exists(complexityPath)
            ? File.ReadAllText(complexityPath)
            : null;

        try
        {
            Directory.CreateDirectory(configurationDirectory);
            File.WriteAllText(architecturePath, "{}");
            File.WriteAllText(
                complexityPath,
                """
                {
                  "Complexity": {
                    "MaxCyclomaticComplexity": 12
                  }
                }
                """);

            var services = new ServiceCollection();
            services.AddAegisPolicies();

            using var provider = services.BuildServiceProvider(validateScopes: true);
            using var firstScope = provider.CreateScope();
            var firstPolicy = firstScope.ServiceProvider
                .GetRequiredService<AegisArchitecturePolicy>();

            Assert.Equal(12, firstPolicy.Complexity.MaxCyclomaticComplexity);

            File.WriteAllText(
                complexityPath,
                """
                {
                  "Complexity": {
                    "MaxCyclomaticComplexity": 21
                  }
                }
                """);

            using var secondScope = provider.CreateScope();
            var secondPolicy = secondScope.ServiceProvider
                .GetRequiredService<AegisArchitecturePolicy>();

            Assert.Equal(21, secondPolicy.Complexity.MaxCyclomaticComplexity);
            Assert.Equal(12, firstPolicy.Complexity.MaxCyclomaticComplexity);
            Assert.NotSame(firstPolicy, secondPolicy);
        }
        finally
        {
            RestoreFile(architecturePath, previousArchitectureDocument);
            RestoreFile(complexityPath, previousComplexityDocument);

            if (!directoryExisted
                && Directory.Exists(configurationDirectory)
                && !Directory.EnumerateFileSystemEntries(configurationDirectory).Any())
            {
                Directory.Delete(configurationDirectory);
            }
        }
    }


    [Fact]
    public async Task Policy_snapshot_waits_until_a_policy_publication_critical_section_finishes()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection()
            .Build();
        var services = new ServiceCollection();
        services.AddAegisPolicies(configuration);

        using var provider = services.BuildServiceProvider(validateScopes: true);
        using var scope = provider.CreateScope();
        var gate = provider.GetRequiredService<PolicyConfigurationGate>();
        using var lease = gate.Enter();

        var resolutionStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var snapshotTask = Task.Run(() =>
        {
            resolutionStarted.SetResult();
            return scope.ServiceProvider.GetRequiredService<AegisArchitecturePolicy>();
        });

        await resolutionStarted.Task;
        await Task.Delay(75);

        Assert.False(snapshotTask.IsCompleted);

        lease.Dispose();
        var snapshot = await snapshotTask;

        Assert.NotNull(snapshot);
    }

    private static void RestoreFile(string path, string? content)
    {
        if (content is null)
        {
            if (File.Exists(path))
                File.Delete(path);

            return;
        }

        File.WriteAllText(path, content);
    }

    private sealed class MutablePolicyState
    {
        public int MaxComplexity { get; set; }
    }

}
