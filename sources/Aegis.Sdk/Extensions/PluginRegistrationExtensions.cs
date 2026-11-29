using System;
using System.IO;
using System.Linq;
using Aegis.Security.Bootstrap;
using Aegis.Shared.Architecture.Models.Policies;
using Aegis.Shared.Architecture.Models.Policies.Architecture;
using Aegis.Shared.Architecture.Models.Policies.BackEnd;
using Aegis.Shared.Architecture.Models.Policies.Dependency;
using Aegis.Shared.Architecture.Models.Policies.FrontEnd;
using Aegis.Shared.Architecture.Models.Policies.Infrastructure;
using Aegis.Shared.Architecture.Models.Policies.Naming;
using Aegis.Shared.Architecture.Models.Policies.Performance;
using Aegis.Shared.Architecture.Models.Policies.Persistence;
using Aegis.Shared.Contracts;
using Aegis.Sdk.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Aegis.SDK.Services;

namespace Aegis.SDK.Extensions;

/// <summary>
/// Registers Aegis plugins, report exporters, and typed policy configuration.
/// Policy files are loaded as independent documents and combined by their root sections.
/// </summary>
public static class PluginRegistrationExtensions
{
    private static readonly string[] PolicyFileNames =
    [
        "aegis.metadata.policy.json",
        "architecture.policy.json",
        "repository.policy.json",
        "security.policy.json",
        "security.runtime.json",
        "maintainability.policy.json",
        "dependency.policy.json",
        "naming.policy.json",
        "complexity.policy.json",
        "cohesion.policy.json",
        "coupling.policy.json",
        "apiconsistency.policy.json",
        "errorhandling.policy.json",
        "frontend.policy.json",
        "dependencygraph.policy.json",
        "node.policy.json",
        "circulardependency.policy.json",
        "configuration.policy.json",
        "logging.policy.json",
        "transaction.policy.json",
        "performance.policy.json",
        
    ];

    public static IServiceCollection AddAegisPlugin<TPlugin>(this IServiceCollection services)
        where TPlugin : class, IPlugin
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddSingleton<IPlugin, TPlugin>();
        return services;
    }

    public static IServiceCollection AddAegisReportExporter<TExporter>(this IServiceCollection services)
        where TExporter : class, IReportExporter
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddSingleton<IReportExporter, TExporter>();
        return services;
    }

    /// <summary>
    /// Loads the split policy documents and optionally applies an additional
    /// configuration provider afterward, allowing environment/application values
    /// to override file-based policy values.
    /// </summary>
    public static IServiceCollection AddAegisPolicies(
        this IServiceCollection services,
        IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var policyConfiguration = BuildPolicyConfiguration(configuration);
        services.AddSingleton<PolicyConfigurationGate>();
        services.AddSingleton<IConfigurationRoot>(policyConfiguration);
        RegisterPolicyOptions(services, policyConfiguration);

        // Each analysis scope forces a synchronous read of the policy providers
        // before the options monitor creates the scope's aggregate snapshot.
        // The scoped options adapters below ensure every evaluator and the rule
        // engine consume that exact same policy object for the entire analysis.
        services.AddScoped<AegisArchitecturePolicy>(serviceProvider =>
        {
            var gate = serviceProvider.GetRequiredService<PolicyConfigurationGate>();
            using (gate.Enter())
            {
                serviceProvider.GetRequiredService<IConfigurationRoot>().Reload();
                return serviceProvider
                    .GetRequiredService<IOptionsMonitor<AegisArchitecturePolicy>>()
                    .CurrentValue;
            }
        });
        services.AddScoped<IOptions<AegisArchitecturePolicy>>(serviceProvider =>
            Options.Create(serviceProvider.GetRequiredService<AegisArchitecturePolicy>()));

        services.AddScoped<ArchitecturePolicy>(serviceProvider =>
            serviceProvider.GetRequiredService<AegisArchitecturePolicy>().Architecture);
        services.AddScoped<IOptions<ArchitecturePolicy>>(serviceProvider =>
            Options.Create(serviceProvider.GetRequiredService<ArchitecturePolicy>()));

        services.AddScoped<ApiConsistencyPolicy>(serviceProvider =>
            serviceProvider.GetRequiredService<AegisArchitecturePolicy>().ApiConsistency);
        services.AddScoped<IOptions<ApiConsistencyPolicy>>(serviceProvider =>
            Options.Create(serviceProvider.GetRequiredService<ApiConsistencyPolicy>()));

        return services;
    }

    private static void RegisterPolicyOptions(
        IServiceCollection services,
        IConfiguration configuration)
    {
        // Split policy documents are composed at their root sections. The
        // architecture document itself is the ArchitecturePolicy object, so
        // bind it from the root and then apply any legacy nested Architecture
        // section as an explicit override.
        services.Configure<AegisArchitecturePolicy>(configuration);
        services.Configure<AegisArchitecturePolicy>(
            configuration.GetSection("AegisPolicyMetadata"));

        services.Configure<ArchitecturePolicy>(configuration);
        services.Configure<ArchitecturePolicy>(
            configuration.GetSection("Architecture"));

        services.AddOptions<AegisArchitecturePolicy>()
            .Configure(policy =>
            {
                // Bind from the composed configuration rather than resolving
                // ArchitecturePolicy as a concrete DI service. The latter is
                // only registered as IOptions<ArchitecturePolicy> and would
                // make options construction fail at runtime.
                var architecture = new ArchitecturePolicy();
                configuration.Bind(architecture);
                configuration.GetSection("Architecture").Bind(architecture);
                policy.Architecture = architecture;
            });
        services.Configure<RepositoryPolicy>(configuration.GetSection("Repository"));
        services.Configure<SecurityPolicy>(configuration.GetSection("Security"));
        services.Configure<AegisSecurityOptions>(configuration.GetSection("AegisSecurity"));
        services.Configure<MaintainabilityPolicy>(configuration.GetSection("Maintainability"));
        services.Configure<DependencyPolicy>(configuration.GetSection("Dependency"));
        services.Configure<NamingPolicy>(configuration.GetSection("Naming"));
        services.Configure<ComplexityPolicy>(configuration.GetSection("Complexity"));
        services.Configure<CohesionPolicy>(configuration.GetSection("Cohesion"));
        services.Configure<CouplingPolicy>(configuration.GetSection("Coupling"));
        services.Configure<ApiConsistencyPolicy>(configuration.GetSection("ApiConsistency"));
        services.Configure<ErrorHandlingPolicy>(configuration.GetSection("ErrorHandling"));
        services.Configure<FrontendPolicy>(configuration.GetSection("Frontend"));
        services.Configure<DependencyGraphPolicy>(configuration.GetSection("DependencyGraph"));
        services.Configure<NodePolicy>(configuration.GetSection("Node"));
        services.Configure<CircularDependencyPolicy>(configuration.GetSection("CircularDependency"));
        services.Configure<ConfigurationPolicy>(configuration.GetSection("Configuration"));
        services.Configure<LoggingPolicy>(configuration.GetSection("Logging"));
        services.Configure<TransactionPolicy>(configuration.GetSection("Transaction"));
        services.Configure<PerformancePolicy>(configuration.GetSection("Performance"));
        services.Configure<DesignPatternPolicy>(configuration.GetSection("DesignPatterns"));
        services.Configure<DesignPatternPolicy>(configuration.GetSection("Architecture:DesignPatterns"));
    }

    private static IConfigurationRoot BuildPolicyConfiguration(IConfiguration? overrides)
    {
        var configurationDirectory = ResolveConfigurationDirectory();
        var builder = new ConfigurationBuilder();

        if (configurationDirectory is not null)
        {
            builder.SetBasePath(configurationDirectory);

            foreach (var fileName in PolicyFileNames)
            {
                // Individual policy documents are optional. A missing metadata
                // or domain-specific document must not disable every policy
                // file in the directory; typed policy defaults remain active.
                builder.AddJsonFile(fileName, optional: true, reloadOnChange: true);
            }
        }
        else if (overrides is null)
        {
            throw new DirectoryNotFoundException(
                "Aegis policy files were not found and no external configuration was supplied.");
        }

        if (overrides is not null)
        {
            builder.AddConfiguration(overrides);
        }

        return builder.Build();
    }

    /// <summary>
    /// In a source checkout, prefer the project's config directory so edits made
    /// by the WPF editor are the same files the policy providers monitor. In a
    /// published installation, use the copied config directory beside the app.
    /// </summary>
    private static string? ResolveConfigurationDirectory()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);

        while (current is not null)
        {
            var configDirectory = Path.Combine(current.FullName, "config");
            var hasProjectFile = Directory.Exists(configDirectory) &&
                (File.Exists(Path.Combine(current.FullName, "Aegis.Wpf.csproj")) ||
                 File.Exists(Path.Combine(current.FullName, "Aegis.Cli.csproj")));

            if (hasProjectFile
                && File.Exists(Path.Combine(configDirectory, "architecture.policy.json")))
            {
                return configDirectory;
            }

            current = current.Parent;
        }

        var outputConfigDirectory = Path.Combine(AppContext.BaseDirectory, "config");
        if (File.Exists(Path.Combine(outputConfigDirectory, "architecture.policy.json")))
        {
            return outputConfigDirectory;
        }

        return null;
    }
}
