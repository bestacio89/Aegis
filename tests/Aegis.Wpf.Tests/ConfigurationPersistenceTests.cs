using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Aegis.Wpf.Services.Configuration;
using Aegis.SDK.Services;
using System.Threading.Tasks;
using FluentAssertions;
using Xunit;

namespace Aegis.Wpf.Tests;

public sealed class ConfigurationPersistenceTests
{
    [Fact]
    public void Save_documents_validates_and_round_trips_the_typed_policy_document()
    {
        using var directory = new PolicyDirectory();
        directory.Write(
            "complexity.policy.json",
            """
            {
              "Complexity": {
                "MaxCyclomaticComplexity": 10,
                "MaxLinesPerMethod": 50
              }
            }
            """);

        var service = new ConfigurationDocumentService(directory.DirectoryPath);
        var document = GetDocument(service, "complexity.policy.json");
        SetSetting(document, "MaxCyclomaticComplexity", "14");

        service.SaveDocuments([document]);

        var persisted = JsonNode.Parse(File.ReadAllText(directory.FilePath("complexity.policy.json")));
        persisted!["Complexity"]!["MaxCyclomaticComplexity"]!.GetValue<int>()
            .Should().Be(14);

        var reloaded = GetDocument(service, "complexity.policy.json");
        reloaded.IsDirty.Should().BeFalse();
        reloaded.Settings.Single(setting => setting.Name == "MaxCyclomaticComplexity")
            .ValueText.Should().Be("14");
    }

    [Fact]
    public void Save_documents_rejects_unknown_policy_members_before_replacing_any_file()
    {
        using var directory = new PolicyDirectory();
        const string originalComplexity =
            """
            {
              "Complexity": {
                "MaxCyclomaticComplexity": 10,
                "MaxLinesPerMethod": 50
              }
            }
            """;
        const string originalMaintainability =
            """
            {
              "Maintainability": {
                "MinMaintainabilityIndex": 70,
                "UnexpectedThreshold": 99
              }
            }
            """;
        directory.Write("complexity.policy.json", originalComplexity);
        directory.Write("maintainability.policy.json", originalMaintainability);

        var service = new ConfigurationDocumentService(directory.DirectoryPath);
        var complexity = GetDocument(service, "complexity.policy.json");
        var maintainability = GetDocument(service, "maintainability.policy.json");

        SetSetting(complexity, "MaxCyclomaticComplexity", "15");
        SetSetting(maintainability, "MinMaintainabilityIndex", "75");

        var unexpectedSetting = maintainability.Settings.Single(setting =>
            setting.Name == "UnexpectedThreshold");
        unexpectedSetting.Error.Should().Contain("not a writable property path");
        unexpectedSetting.ValueText = "100";
        unexpectedSetting.HasError.Should().BeFalse();

        var valid = service.ValidateAll([complexity, maintainability], out var validationMessage);

        valid.Should().BeFalse();
        validationMessage.Should().Contain("UnexpectedThreshold");
        var act = () => service.SaveDocuments([complexity, maintainability]);
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*UnexpectedThreshold*");

        File.ReadAllText(directory.FilePath("complexity.policy.json"))
            .Should().Be(originalComplexity);
        File.ReadAllText(directory.FilePath("maintainability.policy.json"))
            .Should().Be(originalMaintainability);
        complexity.IsDirty.Should().BeTrue();
    }

    [Fact]
    public void Save_documents_detects_external_modification_and_preserves_the_external_file()
    {
        using var directory = new PolicyDirectory();
        directory.Write(
            "complexity.policy.json",
            """
            {
              "Complexity": {
                "MaxCyclomaticComplexity": 10,
                "MaxLinesPerMethod": 50
              }
            }
            """);

        var service = new ConfigurationDocumentService(directory.DirectoryPath);
        var document = GetDocument(service, "complexity.policy.json");
        SetSetting(document, "MaxCyclomaticComplexity", "14");

        const string externalContent =
            """
            {
              "Complexity": {
                "MaxCyclomaticComplexity": 22,
                "MaxLinesPerMethod": 50
              }
            }
            """;
        directory.Write("complexity.policy.json", externalContent);

        var act = () => service.SaveDocuments([document]);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*External modification detected*");
        File.ReadAllText(directory.FilePath("complexity.policy.json"))
            .Should().Be(externalContent);
        document.IsDirty.Should().BeTrue();
    }

    [Fact]
    public void Saving_an_unrelated_metadata_setting_preserves_a_null_string_property()
    {
        using var directory = new PolicyDirectory();
        directory.Write(
            "aegis.metadata.policy.json",
            """
            {
              "AegisPolicyMetadata": {
                "Name": null,
                "Version": "1.0"
              }
            }
            """);

        var service = new ConfigurationDocumentService(directory.DirectoryPath);
        var document = GetDocument(service, "aegis.metadata.policy.json");
        SetSetting(document, "Version", "2.0");

        service.SaveDocuments([document]);

        var persisted = JsonNode.Parse(File.ReadAllText(directory.FilePath("aegis.metadata.policy.json")));
        persisted!["AegisPolicyMetadata"]!.AsObject()
            .TryGetPropertyValue("Name", out var nameValue)
            .Should().BeTrue();
        nameValue.Should().BeNull();
        persisted["AegisPolicyMetadata"]!["Version"]!.GetValue<string>()
            .Should().Be("2.0");
    }

    [Fact]
    public void Save_documents_rolls_back_replacements_when_a_later_policy_file_is_locked()
    {
        using var directory = new PolicyDirectory();
        const string originalComplexity =
            """
            {
              "Complexity": {
                "MaxCyclomaticComplexity": 10,
                "MaxLinesPerMethod": 50
              }
            }
            """;
        const string originalMaintainability =
            """
            {
              "Maintainability": {
                "MinMaintainabilityIndex": 70
              }
            }
            """;
        directory.Write("complexity.policy.json", originalComplexity);
        directory.Write("maintainability.policy.json", originalMaintainability);

        var service = new ConfigurationDocumentService(directory.DirectoryPath);
        var complexity = GetDocument(service, "complexity.policy.json");
        var maintainability = GetDocument(service, "maintainability.policy.json");
        SetSetting(complexity, "MaxCyclomaticComplexity", "15");
        SetSetting(maintainability, "MinMaintainabilityIndex", "75");

        using (var fileLock = new FileStream(
                   directory.FilePath("maintainability.policy.json"),
                   FileMode.Open,
                   FileAccess.Read,
                   FileShare.Read))
        {
            fileLock.CanRead.Should().BeTrue();
            var act = () => service.SaveDocuments([complexity, maintainability]);

            act.Should().Throw<IOException>()
                .WithMessage("*Replaced files were rolled back*");
        }

        File.ReadAllText(directory.FilePath("complexity.policy.json"))
            .Should().Be(originalComplexity);
        File.ReadAllText(directory.FilePath("maintainability.policy.json"))
            .Should().Be(originalMaintainability);
        complexity.IsDirty.Should().BeTrue();
        maintainability.IsDirty.Should().BeTrue();
        Directory.GetFiles(directory.DirectoryPath).Should().HaveCount(2);
    }


    [Fact]
    public async Task Save_documents_waits_for_the_shared_policy_configuration_gate()
    {
        using var directory = new PolicyDirectory();
        directory.Write(
            "complexity.policy.json",
            """
            {
              "Complexity": {
                "MaxCyclomaticComplexity": 10,
                "MaxLinesPerMethod": 50
              }
            }
            """);

        var gate = new PolicyConfigurationGate();
        var service = new ConfigurationDocumentService(directory.DirectoryPath, gate);
        var document = GetDocument(service, "complexity.policy.json");
        SetSetting(document, "MaxCyclomaticComplexity", "14");

        using var lease = gate.Enter();
        var saveStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var saveTask = Task.Run(() =>
        {
            saveStarted.SetResult();
            service.SaveDocuments([document]);
        });

        await saveStarted.Task;
        await Task.Delay(75);

        saveTask.IsCompleted.Should().BeFalse();

        lease.Dispose();
        await saveTask;

        document.IsDirty.Should().BeFalse();
        JsonNode.Parse(File.ReadAllText(directory.FilePath("complexity.policy.json")))!
            ["Complexity"]!["MaxCyclomaticComplexity"]!.GetValue<int>()
            .Should().Be(14);
    }

    [Fact]
    public void Checked_in_policy_documents_validate_against_their_authoritative_models()
    {
        var configurationDirectory = FindRepositoryConfigurationDirectory();
        var service = new ConfigurationDocumentService(configurationDirectory);
        var documents = service.LoadDocuments();

        documents.Should().HaveCount(21);
        documents.Should().OnlyContain(document => document.IsLoaded);

        var validComplexityDocument = documents.Single(document =>
            document.FileName == "complexity.policy.json");
        service.ValidateAll([validComplexityDocument], out var validMessage)
            .Should().BeTrue(validMessage);

        var dependencyDocument = documents.Single(document =>
            document.FileName == "dependency.policy.json");
        service.ValidateAll([dependencyDocument], out var dependencyMessage)
            .Should().BeFalse();
        dependencyMessage.Should().Contain("DisallowUnpinnedVersions");
        dependencyMessage.Should().Contain("DetectVersionDriftAcrossProjects");
    }

    private static string FindRepositoryConfigurationDirectory()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var candidate = Path.Combine(
                current.FullName,
                "sources",
                "Aegis.App.WPF",
                "config");

            if (File.Exists(Path.Combine(candidate, "architecture.policy.json")))
                return candidate;

            current = current.Parent;
        }

        throw new DirectoryNotFoundException(
            "The checked-in Aegis WPF policy configuration directory could not be located.");
    }

    private static ConfigurationDocument GetDocument(
        ConfigurationDocumentService service,
        string fileName) =>
        service.LoadDocuments().Single(document =>
            string.Equals(document.FileName, fileName, StringComparison.OrdinalIgnoreCase));

    private static void SetSetting(
        ConfigurationDocument document,
        string name,
        string value)
    {
        document.Settings.Single(setting =>
            string.Equals(setting.Name, name, StringComparison.OrdinalIgnoreCase)).ValueText = value;
    }

    private sealed class PolicyDirectory : IDisposable
    {
        public PolicyDirectory()
        {
            DirectoryPath = Path.Combine(
                Path.GetTempPath(),
                "Aegis.Configuration.Tests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(DirectoryPath);
        }

        public string DirectoryPath { get; }

        public string FilePath(string fileName) =>
            Path.Combine(DirectoryPath, fileName);

        public void Write(string fileName, string content) =>
            File.WriteAllText(FilePath(fileName), content);

        public void Dispose()
        {
            if (Directory.Exists(DirectoryPath))
                Directory.Delete(DirectoryPath, recursive: true);
        }
    }
}
