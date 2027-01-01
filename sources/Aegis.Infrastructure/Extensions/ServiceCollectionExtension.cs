using Aegis.Infrastructure.Data;
using Aegis.Infrastructure.Persistence;
using Aegis.Infrastructure.Repositories;
using Aegis.Infrastructure.Repositories.Git;
using Aegis.Shared.Repositories;
using Franz.Common.DependencyInjection.Extensions;
using Franz.Common.EntityFramework.Extensions;
using Franz.Common.EntityFramework.Postgres.Extensions;
using Franz.Common.MultiTenancy;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Aegis.Infrastructure.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddAegisInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var provider = configuration["Database:Provider"];
        if (!string.Equals(provider, "Postgres", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Aegis requires Database:Provider 'Postgres'. Configured provider: '{provider ?? "<missing>"}'.");
        }

        services.Configure<MultiTenancyOptions>(
            configuration.GetSection("MultiTenancy"));
        services.Configure<LocalRepositoryDiscoveryOptions>(
            configuration.GetSection("RepositoryDiscovery"));

        services.AddPostgresDatabase<AegisDbContext>(configuration)
            .AddEntityRepositories<AegisDbContext>()
            .AddBehaviors();

        services.AddScoped<IReportRepository, ReportRepository>();
        services.AddScoped<IRepositoryRegistry, RepositoryRegistry>();
        services.AddSingleton<ILocalRepositoryDiscovery, GitCliLocalRepositoryDiscovery>();
        services.AddDependencies();

        return services;
    }
}
