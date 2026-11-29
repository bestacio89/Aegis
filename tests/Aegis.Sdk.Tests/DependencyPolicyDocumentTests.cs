using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Aegis.Shared.Architecture.Models.Policies.Dependency;
using Xunit;

namespace Aegis.Sdk.Tests;

public sealed class DependencyPolicyDocumentTests
{
    private static readonly JsonSerializerOptions StrictJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    [Theory]
    [InlineData("sources/Aegis.Cli/config/dependency.policy.json")]
    [InlineData("sources/Aegis.App.WPF/config/dependency.policy.json")]
    public void Standalone_dependency_policy_documents_match_the_typed_model(
        string relativePath)
    {
        using var document = JsonDocument.Parse(
            File.ReadAllText(ResolveRepositoryPath(relativePath)));

        var dependency = document.RootElement.GetProperty("Dependency");

        AssertDependencyPolicyMatchesModel(dependency);
        Assert.False(dependency.TryGetProperty("RequireLockFiles", out _));
    }

    [Theory]
    [InlineData("sources/Aegis.Cli/config/aegis.policy.json")]
    [InlineData("sources/Aegis.App.WPF/config/aegis.policy.json")]
    public void Aggregate_dependency_policy_sections_match_the_typed_model(
        string relativePath)
    {
        using var document = JsonDocument.Parse(
            File.ReadAllText(ResolveRepositoryPath(relativePath)));

        var dependency = document.RootElement
            .GetProperty("AegisArchitecturePolicy")
            .GetProperty("Dependency");

        AssertDependencyPolicyMatchesModel(dependency);
        Assert.False(dependency.TryGetProperty("RequireLockFiles", out _));
    }

    [Theory]
    [InlineData("sources/Aegis.Cli/config/repository.policy.json", false)]
    [InlineData("sources/Aegis.App.WPF/config/repository.policy.json", true)]
    public void Standalone_repository_policy_owns_lockfile_requirement(
        string relativePath,
        bool hasRepositorySection)
    {
        using var document = JsonDocument.Parse(
            File.ReadAllText(ResolveRepositoryPath(relativePath)));

        var repository = hasRepositorySection
            ? document.RootElement.GetProperty("Repository")
            : document.RootElement;

        Assert.True(repository.GetProperty("RequireDependencyLock").GetBoolean());
    }

    [Theory]
    [InlineData("sources/Aegis.Cli/config/aegis.policy.json")]
    [InlineData("sources/Aegis.App.WPF/config/aegis.policy.json")]
    public void Aggregate_repository_policy_owns_lockfile_requirement(
        string relativePath)
    {
        using var document = JsonDocument.Parse(
            File.ReadAllText(ResolveRepositoryPath(relativePath)));

        var repository = document.RootElement
            .GetProperty("AegisArchitecturePolicy")
            .GetProperty("Repository");

        Assert.True(repository.GetProperty("RequireDependencyLock").GetBoolean());
    }

    [Fact]
    public void Dependency_policy_exposes_only_settings_with_current_evaluator_consumers()
    {
        var propertyNames = typeof(DependencyPolicy)
            .GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Select(property => property.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            new[]
            {
                "CheckOutdatedPackages",
                "CheckUnusedReferences",
                "Enabled"
            },
            propertyNames);
    }

    private static void AssertDependencyPolicyMatchesModel(
        JsonElement dependency)
    {
        var expectedProperties = typeof(DependencyPolicy)
            .GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Select(property => property.Name)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var actualProperties = dependency
            .EnumerateObject()
            .Select(property => property.Name)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        Assert.Equal(expectedProperties, actualProperties);

        var policy = JsonSerializer.Deserialize<DependencyPolicy>(
            dependency.GetRawText(),
            StrictJsonOptions);

        Assert.NotNull(policy);
        Assert.True(policy.Enabled);
        Assert.True(policy.CheckOutdatedPackages);
        Assert.True(policy.CheckUnusedReferences);
    }

    private static string ResolveRepositoryPath(string relativePath)
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);

        while (current is not null)
        {
            var candidate = Path.Combine(current.FullName, relativePath);
            if (File.Exists(candidate))
                return candidate;

            current = current.Parent;
        }

        throw new FileNotFoundException(
            $"The checked-in repository file '{relativePath}' could not be located.");
    }
}
