using System.IO;
using Aegis.Shared.Architecture.Models.Policies.Dependency;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Aegis.Sdk.Tests;

public sealed class DependencyPolicyDocumentTests
{
    [Fact]
    public void Cli_dependency_policy_document_binds_from_the_dependency_section()
    {
        var policyPath = FindCliDependencyPolicyPath();

        using var configuration = new ConfigurationBuilder()
            .AddJsonFile(policyPath, optional: false, reloadOnChange: false)
            .Build();

        var dependencySection = configuration.GetSection("Dependency");

        Assert.True(dependencySection.Exists());
        Assert.False(configuration.GetSection("Enabled").Exists());

        var policy = new DependencyPolicy();
        dependencySection.Bind(policy);

        Assert.True(policy.Enabled);
        Assert.True(policy.CheckOutdatedPackages);
        Assert.Equal(95, policy.MinDependencyFreshness);
        Assert.Equal(0, policy.MaxUnusedReferences);
        Assert.Equal(5, policy.MaxDependencyDepth);
    }

    private static string FindCliDependencyPolicyPath()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);

        while (current is not null)
        {
            var candidate = Path.Combine(
                current.FullName,
                "sources",
                "Aegis.Cli",
                "config",
                "dependency.policy.json");

            if (File.Exists(candidate))
                return candidate;

            current = current.Parent;
        }

        throw new FileNotFoundException(
            "The checked-in CLI dependency policy document could not be located.");
    }
}
