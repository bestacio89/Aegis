using Aegis.Infrastructure.Data;
using Franz.Common.EntityFramework.Postgres.Extensions;
using Franz.Common.Mediator.Dispatchers;
using Franz.Common.MultiTenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Aegis.Infrastructure.Data;

public sealed class ApplicationDbContextFactory : IDesignTimeDbContextFactory<AegisDbContext>
{
    public AegisDbContext CreateDbContext(string[] args)
    {
        var configurationDirectory = ResolveConfigurationDirectory();
        var configuration = new ConfigurationBuilder()
            .SetBasePath(configurationDirectory)
            .AddJsonFile("appsettings.json", optional: false)
            .AddJsonFile("appsettings.Development.json", optional: true)
            .AddEnvironmentVariables()
            .Build();

        var provider = configuration["Database:Provider"];
        if (!string.Equals(provider, "Postgres", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Aegis design-time migrations require Database:Provider 'Postgres'. Configured provider: '{provider ?? "<missing>"}'.");
        }

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<IDispatcher, FranzDispatcher>();
        services.Configure<MultiTenancyOptions>(
            configuration.GetSection("MultiTenancy"));
        services.AddPostgresDatabase<AegisDbContext>(configuration);

        return services.BuildServiceProvider()
            .GetRequiredService<AegisDbContext>();
    }

    private static string ResolveConfigurationDirectory()
    {
        var outputDirectory = Path.Combine(AppContext.BaseDirectory, "config");
        if (File.Exists(Path.Combine(outputDirectory, "appsettings.json")))
            return outputDirectory;

        var developmentDirectory = Path.GetFullPath(
            Path.Combine(Directory.GetCurrentDirectory(), "../Aegis.App.WPF/config"));
        if (File.Exists(Path.Combine(developmentDirectory, "appsettings.json")))
            return developmentDirectory;

        throw new FileNotFoundException(
            "Unable to locate Aegis config/appsettings.json for design-time database configuration.");
    }
}
