using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Aegis.Architecture.Analysis.Semantics;

public static class PythonSemanticAnalysisServiceCollectionExtensions
{
    public static IServiceCollection AddPythonSemanticAnalysis(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.Configure<PythonWorkerOptions>(_ => { });
        services.TryAddSingleton<IPythonWorkerClient, PythonWorkerClient>();
        services.TryAddSingleton<PythonModuleDiscovery>();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<ISemanticAnalysisAdapter, PythonSemanticAnalysisAdapter>());
        services.TryAddSingleton<SemanticAnalysisCoordinator>();
        services.TryAddSingleton<PythonSemanticAnalysisOrchestrator>();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<ISemanticAnalysisProjectAnalyzer, PythonSemanticAnalysisOrchestrator>());
        services.TryAddSingleton<SemanticAnalysisPipeline>();

        return services;
    }
}
