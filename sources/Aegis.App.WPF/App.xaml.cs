using Aegis.Architecture.Aggregation;
using Aegis.Architecture.Analysis.Semantics;
using Aegis.Architecture.Bootstrap;
using Aegis.Architecture.RuleEngines;
using Aegis.Architecture.Scoring;
using Aegis.Infrastructure.Aggregation;
using Aegis.Infrastructure.Data;
using Aegis.Infrastructure.Extensions;
using Aegis.Sdk;
using Aegis.SDK.Extensions;
using Aegis.Security.Bootstrap;
using Aegis.Security.Governance;
using Aegis.Wpf.Services.Security;
using Aegis.Wpf.Services.Configuration;
using Aegis.Wpf.ViewModels;
using Aegis.Wpf.ViewModels.Architecture;
using Aegis.Wpf.ViewModels.Configuration;
using Aegis.Wpf.Views.Architecture;
using Franz.Common.Logging.Extensions;
using Franz.Common.Mediator.Bootstrap;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Windows;

namespace Aegis.Wpf;

public partial class App : Application
{
    public static IHost Host { get; private set; } = default!;

    public App()
    {
        Host = CreateHost();
    }

    private static IHost CreateHost()
    {
        var configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("config/appsettings.json", optional: false, reloadOnChange: true)
            .AddEnvironmentVariables()
            .Build();

        return Microsoft.Extensions.Hosting.Host.CreateDefaultBuilder()
            .UseDesktopLog()
            .ConfigureAppConfiguration((context, config) =>
            {
                config.AddConfiguration(configuration);
            })
            .ConfigureServices((context, services) =>
            {
                services.AddAegisInfrastructure(context.Configuration);
                services.AddAegisPolicies(context.Configuration);
                services.AddAegisCore();
                services.Configure<PythonWorkerOptions>(context.Configuration.GetSection("PythonWorker"));
                services.AddScoped<AegisArchitectureAnalysisRunner>();
                services.AddSingleton<LayerAggregator>();
                services.AddAegisSecurity(context.Configuration);
                services.AddScoped<SecurityComplianceEngine>();
                services.AddAegisSecurityWorkspace();
                services.AddFranzMediatorStandard(new[] { typeof(AegisDbContext).Assembly });

                services.AddSingleton<MainViewModel>();
                services.AddSingleton<ConfigurationDocumentService>();
                services.AddSingleton<ConfigurationWorkspaceViewModel>();
                services.AddTransient<ArchitectureOverviewViewModel>();
                services.AddTransient<LayerDashboardViewModel>();
                services.AddTransient<SectionDashboardViewModel>();
                services.AddTransient<RuleDashboardViewModel>();
                services.AddTransient<ReportVisualizationViewModel>();
                services.AddSingleton<MainWindow>();
                services.AddTransient<ArchitectureOverviewView>();
                services.AddTransient<ReportVisualizationView>();
                services.AddTransient<LayerDashboardView>();
                services.AddTransient<SectionDashboardView>();
                services.AddTransient<RuleDashboardView>();
            })
            .Build();
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        await Host.StartAsync();

        using (var scope = Host.Services.CreateScope())
        {
            var services = scope.ServiceProvider;
            var appLogger = services.GetRequiredService<ILogger<App>>();

            try
            {
                var dbContext = services.GetRequiredService<AegisDbContext>();
                await dbContext.Database.MigrateAsync();
                appLogger.LogInformation("Aegis database schema is current.");
            }
            catch (Exception ex)
            {
                appLogger.LogCritical(ex, "Aegis database migration failed.");
                MessageBox.Show(
                    "A critical exception occurred while initializing the database. Application execution aborted.",
                    "Database Migration Failure",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                Shutdown(-1);
                return;
            }
        }

        var mainWindow = Host.Services.GetRequiredService<MainWindow>();
        mainWindow.Show();
        base.OnStartup(e);
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        await Host.StopAsync();
        Host.Dispose();
        base.OnExit(e);
    }
}
