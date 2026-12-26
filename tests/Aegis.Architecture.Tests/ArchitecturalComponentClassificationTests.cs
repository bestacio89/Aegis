using System.Collections.Immutable;
using Aegis.Architecture.Analysis.Classification;
using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;
using Xunit;

namespace Aegis.Architecture.Tests;

public sealed class ArchitecturalComponentClassificationTests
{
    [Fact]
    public void Explicit_exact_mapping_overrides_convention_inference()
    {
        var context = CreateContext(
            CodeComponent("domain-package", "sample.domain", "Java"));

        var configuration = new ArchitectureMapConfiguration
        {
            Mappings =
            [
                Mapping("domain-exact", "core-domain", "Core Domain",
                    ArchitectureMappingMatchKind.Exact, "sample.domain")
            ]
        };

        ArchitecturalComponentClassifier.Classify(context, configuration);

        var membership = Assert.Single(context.ArchitecturalComponentMemberships);
        Assert.Equal("core-domain", membership.ArchitecturalComponentId);
        Assert.Equal(ArchitectureClassificationSource.ExplicitMapping, membership.ClassificationSource);
        Assert.Equal("domain-exact", membership.ClassificationRuleId);
        var component = Assert.Single(context.ArchitecturalComponents);
        Assert.Equal("Core Domain", component.Name);
        Assert.Equal(1, component.ClassificationConfidence.ClassifiedMembershipCount);
        Assert.Equal(1.0, component.ClassificationConfidence.MinimumConfidence);
        Assert.Equal(1.0, component.ClassificationConfidence.MaximumConfidence);
        Assert.Equal(1.0, component.ClassificationConfidence.MeanConfidence);
        Assert.Equal(1, component.ClassificationConfidence.MembershipsBySource[
            ArchitectureClassificationSource.ExplicitMapping]);
        Assert.Empty(context.ArchitectureClassificationDiagnostics);
    }

    [Fact]
    public void Prefix_mapping_uses_segment_boundaries_and_most_specific_match()
    {
        var context = CreateContext(
            CodeComponent("domain-package", "com.acme.domain.entity", "Java"),
            CodeComponent("domainish-package", "com.acme.domainish", "Java"));

        var configuration = new ArchitectureMapConfiguration
        {
            Mappings =
            [
                Mapping("root", "core", "Core", ArchitectureMappingMatchKind.Prefix, "com.acme"),
                Mapping("domain", "domain", "Domain", ArchitectureMappingMatchKind.Prefix, "com.acme.domain")
            ]
        };

        ArchitecturalComponentClassifier.Classify(context, configuration);

        var domainMembership = context.ArchitecturalComponentMemberships
            .Single(membership => membership.CodeComponentId == "domain-package");
        var domainishMembership = context.ArchitecturalComponentMemberships
            .Single(membership => membership.CodeComponentId == "domainish-package");

        Assert.Equal("domain", domainMembership.ArchitecturalComponentId);
        Assert.Equal("domain", domainMembership.ClassificationRuleId);
        Assert.Equal("core", domainishMembership.ArchitecturalComponentId);
        Assert.Equal("root", domainishMembership.ClassificationRuleId);
    }

    [Fact]
    public void Conflicting_equally_specific_explicit_mappings_remain_unclassified()
    {
        var context = CreateContext(
            CodeComponent("application-package", "sample.application", "Java"));

        var configuration = new ArchitectureMapConfiguration
        {
            Mappings =
            [
                Mapping("first", "application-a", "Application A",
                    ArchitectureMappingMatchKind.Exact, "sample.application"),
                Mapping("second", "application-b", "Application B",
                    ArchitectureMappingMatchKind.Exact, "sample.application")
            ]
        };

        ArchitecturalComponentClassifier.Classify(context, configuration);

        Assert.Empty(context.ArchitecturalComponents);
        var membership = Assert.Single(context.ArchitecturalComponentMemberships);
        Assert.Null(membership.ArchitecturalComponentId);
        Assert.Contains(context.ArchitectureClassificationDiagnostics,
            diagnostic => diagnostic.Code == "ArchitectureMapAmbiguousMatch");
    }

    [Fact]
    public void Module_mapping_classifies_csharp_project_container()
    {
        var context = new ProjectArchitectureContext
        {
            ProjectName = "sample",
            RootPath = "/workspace",
            ArchitectureComponents =
            [
                new ArchitectureComponentContext
                {
                    Id = "api-project",
                    Name = "Api",
                    QualifiedName = "Api",
                    Language = "C#",
                    ComponentKind = "Project",
                    BuildModuleName = "Api",
                    BuildModulePath = "/workspace/src/Api",
                    ProductionSymbolCount = 3
                }
            ]
        };

        var configuration = new ArchitectureMapConfiguration
        {
            Mappings =
            [
                Mapping("api-module", "presentation", "Presentation",
                    ArchitectureMappingMatchKind.Module, "Api")
            ]
        };

        ArchitecturalComponentClassifier.Classify(context, configuration);

        var membership = Assert.Single(context.ArchitecturalComponentMemberships);
        Assert.Equal("presentation", membership.ArchitecturalComponentId);
        Assert.Equal(ArchitectureClassificationSource.ExplicitMapping, membership.ClassificationSource);
    }

    [Fact]
    public void Java_package_convention_inference_classifies_known_roles_and_preserves_ambiguous_containers()
    {
        var context = CreateContext(
            CodeComponent("domain", "sample.domain", "Java"),
            CodeComponent("ordinary", "sample.services", "Java"),
            CodeComponent("conflict", "sample.domain.application", "Java"));

        ArchitecturalComponentClassifier.Classify(context);

        var domainMembership = context.ArchitecturalComponentMemberships
            .Single(item => item.CodeComponentId == "domain");
        Assert.Equal("Domain", context.ArchitecturalComponents
            .Single(component => component.Id == domainMembership.ArchitecturalComponentId).Role);
        Assert.StartsWith("convention:sample:java-package:", domainMembership.ArchitecturalComponentId);
        Assert.Equal("Services", context.ArchitecturalComponents
            .Single(component => component.Id == context.ArchitecturalComponentMemberships
                .Single(item => item.CodeComponentId == "ordinary").ArchitecturalComponentId).Role);
        Assert.Null(context.ArchitecturalComponentMemberships.Single(item => item.CodeComponentId == "conflict")
            .ArchitecturalComponentId);
        Assert.Contains(context.ArchitectureClassificationDiagnostics,
            diagnostic => diagnostic.Code == "ArchitectureClassificationConflictingConventions");
    }

    [Fact]
    public void Convention_inference_keeps_same_role_in_distinct_build_modules_separate()
    {
        var context = new ProjectArchitectureContext
        {
            ProjectName = "sample",
            RootPath = "/workspace",
            ArchitectureComponents =
            [
                new ArchitectureComponentContext
                {
                    Id = "sales-domain",
                    Name = "domain",
                    QualifiedName = "sales.domain",
                    Language = "Java",
                    ComponentKind = "Package",
                    BuildModuleName = "sales",
                    BuildModulePath = "/workspace/modules/sales",
                    ProductionSymbolCount = 2
                },
                new ArchitectureComponentContext
                {
                    Id = "inventory-domain",
                    Name = "domain",
                    QualifiedName = "inventory.domain",
                    Language = "Java",
                    ComponentKind = "Package",
                    BuildModuleName = "inventory",
                    BuildModulePath = "/workspace/modules/inventory",
                    ProductionSymbolCount = 3
                }
            ]
        };

        ArchitecturalComponentClassifier.Classify(context);

        Assert.Equal(2, context.ArchitecturalComponents.Count);
        Assert.Equal(2, context.ArchitecturalComponentMemberships
            .Select(membership => membership.ArchitecturalComponentId)
            .Distinct(StringComparer.Ordinal)
            .Count());
    }


    [Fact]
    public void Java_package_taxonomy_classifies_responsibilities_without_merging_package_identities()
    {
        var context = CreateContext(
            CodeComponent("domain-entities", "com.acme.domain.entities", "Java"),
            CodeComponent("contract-dto", "com.acme.orders.contracts.dto", "Java"),
            CodeComponent("application-handlers", "com.acme.orders.application.handlers", "Java"),
            CodeComponent("application-services", "com.acme.orders.application.services", "Java"),
            CodeComponent("technical-services", "com.acme.orders.services", "Java"),
            CodeComponent("persistence", "com.acme.orders.infrastructure.persistence", "Java"),
            CodeComponent("presentation", "com.acme.orders.presentation.api", "Java"));

        ArchitecturalComponentClassifier.Classify(context);

        var expectedRoles = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["domain-entities"] = "Domain",
            ["contract-dto"] = "Contracts",
            ["application-handlers"] = "Business",
            ["application-services"] = "Business",
            ["technical-services"] = "Services",
            ["persistence"] = "Infrastructure",
            ["presentation"] = "Presentation"
        };

        foreach (var expected in expectedRoles)
        {
            var membership = context.ArchitecturalComponentMemberships
                .Single(item => item.CodeComponentId == expected.Key);
            Assert.NotNull(membership.ArchitecturalComponentId);
            Assert.Equal(expected.Value, context.ArchitecturalComponents
                .Single(component => component.Id == membership.ArchitecturalComponentId).Role);
        }

        Assert.Equal(expectedRoles.Count, context.ArchitecturalComponents.Count);
        Assert.All(context.ArchitecturalComponents, component => Assert.Equal(1, component.CodeContainerCount));
        Assert.Equal(expectedRoles.Count, context.ArchitecturalComponents
            .Select(component => component.Id)
            .Distinct(StringComparer.Ordinal)
            .Count());
    }

    [Fact]
    public void Java_package_responsibility_uses_context_and_leaves_ambiguous_entities_unclassified()
    {
        var context = CreateContext(
            CodeComponent("domain-services", "com.acme.domain.services", "Java"),
            CodeComponent("infra-services", "com.acme.infrastructure.services", "Java"),
            CodeComponent("domain-entities", "com.acme.domain.entities", "Java"),
            CodeComponent("infra-entities", "com.acme.infrastructure.persistence.entities", "Java"),
            CodeComponent("application-commands", "com.acme.application.commands", "Java"),
            CodeComponent("application-handlers", "com.acme.application.handlers", "Java"),
            CodeComponent("bare-entities", "com.acme.entities", "Java"),
            CodeComponent("bare-adapters", "com.acme.adapters", "Java"),
            CodeComponent("conflicting", "com.acme.domain.infrastructure", "Java"));

        ArchitecturalComponentClassifier.Classify(context);

        Assert.Equal("Domain", GetRole(context, "domain-services"));
        Assert.Equal("Infrastructure", GetRole(context, "infra-services"));
        Assert.Equal("Domain", GetRole(context, "domain-entities"));
        Assert.Equal("Infrastructure", GetRole(context, "infra-entities"));
        Assert.Equal("Contracts", GetRole(context, "application-commands"));
        Assert.Equal("Business", GetRole(context, "application-handlers"));

        Assert.Null(GetMembership(context, "bare-entities").ArchitecturalComponentId);
        Assert.Null(GetMembership(context, "bare-adapters").ArchitecturalComponentId);
        Assert.Null(GetMembership(context, "conflicting").ArchitecturalComponentId);
    }

    [Fact]
    public void Java_package_classification_resolves_api_contracts_and_directional_adapters()
    {
        var context = CreateContext(
            CodeComponent("api-contracts", "com.acme.api.contracts", "Java"),
            CodeComponent("api-clients", "com.acme.api.clients", "Java"),
            CodeComponent("api-controllers", "com.acme.api.controllers", "Java"),
            CodeComponent("database-adapters", "com.acme.database.adapters", "Java"),
            CodeComponent("presentation-adapters", "com.acme.presentation.adapters", "Java"),
            CodeComponent("unqualified-adapters", "com.acme.adapters", "Java"));

        ArchitecturalComponentClassifier.Classify(context);

        Assert.Equal("Contracts", GetRole(context, "api-contracts"));
        Assert.Equal("Infrastructure", GetRole(context, "api-clients"));
        Assert.Equal("Presentation", GetRole(context, "api-controllers"));
        Assert.Equal("Infrastructure", GetRole(context, "database-adapters"));
        Assert.Equal("Presentation", GetRole(context, "presentation-adapters"));
        Assert.Null(GetMembership(context, "unqualified-adapters").ArchitecturalComponentId);
    }

    [Fact]
    public void Java_package_identity_remains_case_sensitive_when_classifying_same_role()
    {
        var context = CreateContext(
            CodeComponent("lower", "com.acme.domain", "Java"),
            CodeComponent("upper", "com.acme.Domain", "Java"));

        ArchitecturalComponentClassifier.Classify(context);

        Assert.Equal("Domain", GetRole(context, "lower"));
        Assert.Equal("Domain", GetRole(context, "upper"));
        Assert.NotEqual(
            GetMembership(context, "lower").ArchitecturalComponentId,
            GetMembership(context, "upper").ArchitecturalComponentId);
    }

    [Fact]
    public void Java_package_classification_ignores_build_module_names_and_scopes_identity_to_module()
    {
        var first = new ArchitectureComponentContext
        {
            Id = "first",
            Name = "orders",
            QualifiedName = "com.acme.orders",
            Language = "Java",
            ComponentKind = "Package",
            BuildModuleName = "domain",
            BuildModulePath = "/workspace/modules/first",
            ProductionSymbolCount = 3
        };
        var second = new ArchitectureComponentContext
        {
            Id = "second",
            Name = "orders",
            QualifiedName = "com.acme.orders",
            Language = "Java",
            ComponentKind = "Package",
            BuildModuleName = "domain",
            BuildModulePath = "/workspace/modules/second",
            ProductionSymbolCount = 3
        };
        var context = CreateContext(first, second);

        ArchitecturalComponentClassifier.Classify(context);

        Assert.All(context.ArchitecturalComponentMemberships,
            membership => Assert.Null(membership.ArchitecturalComponentId));
        Assert.Empty(context.ArchitecturalComponents);
    }

    [Theory]
    [InlineData("C#")]
    [InlineData("Java")]
    [InlineData("Kotlin")]
    [InlineData("TypeScript")]
    [InlineData("Python")]
    public void Declared_test_module_role_classifies_code_container_across_languages(string language)
    {
        var projectPath = "/workspace/ProjectUnderTest.csproj";
        var context = CreateContext(CodeComponent("test-project", "sample.project", language));
        if (language == "C#")
        {
            context.DotNetProjectConfigurations = new DotNetProjectConfigurationRegistry(
                ImmutableArray.Create(new DotNetProjectConfigurationSnapshot(
                    projectPath, "Microsoft.NET.Sdk", DotNetConfigurationEvidenceStatus.Resolved)));
        }
        context.Modules.Add(new ProjectModuleContext
        {
            Name = "ProjectUnderTest",
            Path = "/workspace",
            ProjectFile = language == "C#" ? projectPath : null,
            ProjectFiles = language == "C#" ? [projectPath] : [],
            ProjectKind = "Test",
            IsTestProject = true,
            Languages = [language],
            Roles = [ProjectModuleRole.Test]
        });

        ArchitecturalComponentClassifier.Classify(context);

        var membership = Assert.Single(context.ArchitecturalComponentMemberships);
        Assert.Equal("Tests", GetRole(context, "test-project"));
        Assert.Equal(ArchitectureClassificationSource.ModuleMetadata, membership.ClassificationSource);
        Assert.Equal("module-role:tests", membership.ClassificationRuleId);
        Assert.Equal(0.85, membership.Confidence);
        Assert.Empty(context.ArchitectureClassificationDiagnostics);
    }

    [Theory]
    [InlineData("C#")]
    [InlineData("Java")]
    [InlineData("Kotlin")]
    [InlineData("TypeScript")]
    [InlineData("Python")]
    public void Multiple_declared_test_modules_share_one_logical_tests_group(string language)
    {
        var first = CodeComponent(
            "unit-tests",
            "sample.unit.tests",
            language,
            "/workspace/tests/unit");
        var second = CodeComponent(
            "integration-tests",
            "sample.integration.tests",
            language,
            "/workspace/tests/integration");
        var unitProjectPath = "/workspace/tests/unit/UnitTests.csproj";
        var integrationProjectPath = "/workspace/tests/integration/IntegrationTests.csproj";
        var context = CreateContext(first, second);
        if (language == "C#")
        {
            context.DotNetProjectConfigurations = new DotNetProjectConfigurationRegistry(
                ImmutableArray.Create(
                    new DotNetProjectConfigurationSnapshot(
                        unitProjectPath, "Microsoft.NET.Sdk", DotNetConfigurationEvidenceStatus.Resolved),
                    new DotNetProjectConfigurationSnapshot(
                        integrationProjectPath, "Microsoft.NET.Sdk", DotNetConfigurationEvidenceStatus.Resolved)));
        }
        context.Modules.AddRange(
        [
            new ProjectModuleContext
            {
                Name = "UnitTests",
                Path = "/workspace/tests/unit",
                ProjectFile = language == "C#" ? unitProjectPath : null,
                ProjectFiles = language == "C#" ? [unitProjectPath] : [],
                ProjectKind = "Test",
                IsTestProject = true,
                Roles = [ProjectModuleRole.Test]
            },
            new ProjectModuleContext
            {
                Name = "IntegrationTests",
                Path = "/workspace/tests/integration",
                ProjectFile = language == "C#" ? integrationProjectPath : null,
                ProjectFiles = language == "C#" ? [integrationProjectPath] : [],
                ProjectKind = "Test",
                IsTestProject = true,
                Roles = [ProjectModuleRole.Test]
            }
        ]);

        ArchitecturalComponentClassifier.Classify(context);

        Assert.Equal(2, context.ArchitecturalComponentMemberships.Count);
        Assert.All(context.ArchitecturalComponentMemberships,
            membership => Assert.Equal("Tests", GetRole(context, membership.CodeComponentId)));
        Assert.Single(context.ArchitecturalComponents);
        Assert.Equal("Tests", context.ArchitecturalComponents[0].Name);
        Assert.Equal(
            context.ArchitecturalComponentMemberships[0].ArchitecturalComponentId,
            context.ArchitecturalComponentMemberships[1].ArchitecturalComponentId);
    }

    [Fact]
    public void Declared_test_support_module_is_not_collapsed_into_shared_or_production_library()
    {
        const string projectPath = "/workspace/TestingUtilities.csproj";
        var context = CreateContext(CodeComponent("test-support", "sample.utilities", "C#"));
        context.DotNetProjectConfigurations = new DotNetProjectConfigurationRegistry(
            ImmutableArray.Create(new DotNetProjectConfigurationSnapshot(
                projectPath, "Microsoft.NET.Sdk", DotNetConfigurationEvidenceStatus.Resolved)));
        context.Modules.Add(new ProjectModuleContext
        {
            Name = "TestingUtilities",
            Path = "/workspace",
            ProjectFile = projectPath,
            ProjectFiles = [projectPath],
            ProjectKind = "TestSupport",
            IsTestSupport = true,
            Languages = ["C#"],
            Roles = [ProjectModuleRole.TestSupport, ProjectModuleRole.Shared]
        });

        ArchitecturalComponentClassifier.Classify(context);

        var membership = Assert.Single(context.ArchitecturalComponentMemberships);
        Assert.Equal("TestSupport", GetRole(context, "test-support"));
        Assert.Equal("module-role:testsupport", membership.ClassificationRuleId);
        Assert.Equal("Test Support", context.ArchitecturalComponents.Single().Name);
    }

    [Fact]
    public void Csharp_name_only_does_not_establish_primary_responsibility()
    {
        var component = new ArchitectureComponentContext
        {
            Id = "mixed-source-project",
            Name = "Orders.Application",
            QualifiedName = "Orders.Application",
            Language = "C#",
            ComponentKind = "Project",
            BuildModuleName = "Orders.Application",
            BuildModulePath = "/workspace",
            SourceOwnerships = ["Production", "Test"],
            ProductionSymbolCount = 8,
            TestSymbolCount = 4
        };
        var context = CreateContext(component);
        context.Modules.Add(new ProjectModuleContext
        {
            Name = "Orders.Application",
            Path = "/workspace",
            ProjectKind = "BackendApplication",
            Roles = [ProjectModuleRole.Backend],
            IsTestProject = false,
            IsTestSupport = false
        });

        ArchitecturalComponentClassifier.Classify(context);

        var membership = Assert.Single(context.ArchitecturalComponentMemberships);
        Assert.Null(GetRole(context, "mixed-source-project"));
        Assert.Equal(4, component.TestSymbolCount);
        Assert.Equal(8, component.ProductionSymbolCount);
    }

    [Fact]
    public void Conflicting_test_and_test_support_module_metadata_remains_unclassified()
    {
        const string projectPath = "/workspace/ProjectTests.csproj";
        var context = CreateContext(CodeComponent("conflicting-test-module", "sample.project", "C#"));
        context.DotNetProjectConfigurations = new DotNetProjectConfigurationRegistry(
            ImmutableArray.Create(new DotNetProjectConfigurationSnapshot(
                projectPath, "Microsoft.NET.Sdk", DotNetConfigurationEvidenceStatus.Resolved)));
        context.Modules.Add(new ProjectModuleContext
        {
            Name = "ProjectTests",
            Path = "/workspace",
            ProjectFile = projectPath,
            ProjectFiles = [projectPath],
            Roles = [ProjectModuleRole.Test, ProjectModuleRole.TestSupport]
        });

        ArchitecturalComponentClassifier.Classify(context);

        var membership = Assert.Single(context.ArchitecturalComponentMemberships);
        Assert.Null(membership.ArchitecturalComponentId);
        Assert.Contains(context.ArchitectureClassificationDiagnostics,
            diagnostic => diagnostic.Code == "ArchitectureClassificationConflictingModuleRoles");
    }

    [Fact]
    public void Explicit_mapping_remains_authoritative_over_declared_test_module_role()
    {
        var component = new ArchitectureComponentContext
        {
            Id = "mapped-test-project",
            Name = "ProjectTests",
            QualifiedName = "ProjectTests",
            Language = "C#",
            ComponentKind = "Project",
            BuildModuleName = "ProjectTests",
            BuildModulePath = "/workspace",
            ProductionSymbolCount = 1
        };
        var context = CreateContext(component);
        context.Modules.Add(new ProjectModuleContext
        {
            Name = "ProjectTests",
            Path = "/workspace",
            IsTestProject = true,
            Roles = [ProjectModuleRole.Test]
        });

        var configuration = new ArchitectureMapConfiguration
        {
            Mappings =
            [
                Mapping("test-override", "quality-assurance", "Quality Assurance",
                    ArchitectureMappingMatchKind.Module, "ProjectTests")
            ]
        };

        ArchitecturalComponentClassifier.Classify(context, configuration);

        var membership = Assert.Single(context.ArchitecturalComponentMemberships);
        Assert.Equal("quality-assurance", membership.ArchitecturalComponentId);
        Assert.Equal(ArchitectureClassificationSource.ExplicitMapping, membership.ClassificationSource);
    }

    [Fact]
    public void Csharp_name_only_does_not_establish_domain_even_when_layer_hints_are_ambiguous()
    {
        var component = CodeComponent("domain-component", "sample.domain", "C#");
        var context = CreateContext(component);
        context.ArchitectureClassificationDiagnostics.Add(new ArchitectureClassificationDiagnostic
        {
            Code = "ModuleLayerHintsAmbiguous",
            Severity = "Warning",
            Message = "Project and folder hints conflict.",
            Language = "C#",
            ModulePath = "/workspace",
            AffectsCoverage = true
        });

        ArchitecturalComponentClassifier.Classify(context);

        Assert.Null(GetRole(context, "domain-component"));
        Assert.Equal(ArchitectureClassificationSource.Unclassified,
            GetMembership(context, "domain-component").ClassificationSource);
    }

    [Fact]
    public void Csharp_name_conflicts_do_not_establish_a_primary_responsibility()
    {
        var component = CodeComponent("conflicting-component", "sample.domain.application", "C#");
        var context = CreateContext(component);
        context.Modules.Add(new ProjectModuleContext
        {
            Name = "Domain",
            Path = "/workspace",
            Layers =
            [
                new ProjectLayerContext
                {
                    Name = "Domain",
                    Path = "/workspace",
                    Confidence = 0.85
                }
            ]
        });

        ArchitecturalComponentClassifier.Classify(context);

        Assert.Null(GetMembership(context, "conflicting-component").ArchitecturalComponentId);
        Assert.Contains(context.ArchitectureClassificationDiagnostics,
            diagnostic => diagnostic.Code == "ArchitectureClassificationProjectOwnershipUnavailable");
    }

    [Fact]
    public void Csharp_module_metadata_is_not_attributed_when_multiple_projects_share_a_directory()
    {
        var component = CodeComponent("ambiguous-project", "sample.misc", "C#");
        var context = CreateContext(component);
        context.Modules.AddRange(
        [
            new ProjectModuleContext
            {
                Name = "ProjectTests",
                Path = "/workspace",
                ProjectFile = "/workspace/ProjectTests.csproj",
                ProjectFiles = ["/workspace/ProjectTests.csproj"],
                ProjectKind = "Test",
                IsTestProject = true,
                Roles = [ProjectModuleRole.Test],
                Languages = ["C#"]
            },
            new ProjectModuleContext
            {
                Name = "Production",
                Path = "/workspace",
                ProjectFile = "/workspace/Production.csproj",
                ProjectFiles = ["/workspace/Production.csproj"],
                ProjectKind = "Library",
                IsLibrary = true,
                Roles = [ProjectModuleRole.Library],
                Languages = ["C#"]
            }
        ]);

        ArchitecturalComponentClassifier.Classify(context);

        Assert.Null(GetMembership(context, "ambiguous-project").ArchitecturalComponentId);
        Assert.DoesNotContain(context.ArchitecturalComponentMemberships,
            membership => membership.ClassificationSource == ArchitectureClassificationSource.ModuleMetadata);
    }

    private static ArchitecturalComponentMembership GetMembership(
        ProjectArchitectureContext context,
        string codeComponentId) =>
        context.ArchitecturalComponentMemberships.Single(item => item.CodeComponentId == codeComponentId);

    private static string? GetRole(ProjectArchitectureContext context, string codeComponentId)
    {
        var membership = GetMembership(context, codeComponentId);
        return context.ArchitecturalComponents
            .SingleOrDefault(component => component.Id == membership.ArchitecturalComponentId)?.Role;
    }

    [Fact]
    public async Task Configuration_loader_reads_versioned_json_without_executing_project_content()
    {
        var root = Path.Combine(Path.GetTempPath(), $"aegis-architecture-map-{Guid.NewGuid():N}");
        var configurationDirectory = Path.Combine(root, ".aegis");
        Directory.CreateDirectory(configurationDirectory);

        try
        {
            var path = Path.Combine(configurationDirectory, "architecture-map.json");
            await File.WriteAllTextAsync(path,
                """
                {
                  "schemaVersion": 1,
                  "mappings": [
                    {
                      "id": "domain-prefix",
                      "componentId": "domain",
                      "componentName": "Domain",
                      "matchKind": "prefix",
                      "value": "sample.domain"
                    }
                  ]
                }
                """);

            var result = await ArchitectureMapConfigurationLoader.LoadAsync(root);

            Assert.Equal(ArchitectureMapConfiguration.CurrentSchemaVersion, result.Configuration.SchemaVersion);
            Assert.Equal("domain-prefix", Assert.Single(result.Configuration.Mappings).Id);
            Assert.Empty(result.Diagnostics);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static ProjectArchitectureContext CreateContext(params ArchitectureComponentContext[] components) =>
        new()
        {
            ProjectName = "sample",
            RootPath = "/workspace",
            ArchitectureComponents = [.. components]
        };

    private static ArchitectureComponentContext CodeComponent(
        string id,
        string qualifiedName,
        string language,
        string buildModulePath = "/workspace") =>
        new()
        {
            Id = id,
            Name = qualifiedName.Split('.').Last(),
            QualifiedName = qualifiedName,
            Language = language,
            ComponentKind = "Package",
            BuildModuleName = "sample",
            BuildModulePath = buildModulePath,
            ProductionSymbolCount = 3
        };

    private static ArchitectureComponentMapping Mapping(
        string id,
        string componentId,
        string componentName,
        ArchitectureMappingMatchKind matchKind,
        string value) =>
        new()
        {
            Id = id,
            ComponentId = componentId,
            ComponentName = componentName,
            MatchKind = matchKind,
            Value = value
        };
}
