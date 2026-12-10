using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Aegis.Architecture.Analysis.Semantics;

public static class TypeScriptSemanticAnalysisServiceCollectionExtensions
{
    public static IServiceCollection AddTypeScriptSemanticAnalysis(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.Configure<TypeScriptWorkerOptions>(_ => { });
        services.TryAddSingleton<ITypeScriptWorkerClient, TypeScriptWorkerClient>();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<ISemanticAnalysisAdapter, TypeScriptSemanticAnalysisAdapter>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<ISemanticAnalysisAdapter, JavaScriptSemanticAnalysisAdapter>());
        services.TryAddSingleton<TypeScriptSemanticAnalysisOrchestrator>();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<ISemanticAnalysisProjectAnalyzer, TypeScriptSemanticAnalysisOrchestrator>());
        services.TryAddSingleton<JavaScriptSemanticAnalysisOrchestrator>();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<ISemanticAnalysisProjectAnalyzer, JavaScriptSemanticAnalysisOrchestrator>());
        services.TryAddSingleton<SemanticAnalysisCoordinator>();
        services.TryAddSingleton<SemanticAnalysisPipeline>();

        return services;
    }
}
