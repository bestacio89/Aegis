using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Aegis.Architecture.Analysis.Semantics;

public static class CSharpSemanticAnalysisServiceCollectionExtensions
{
    public static IServiceCollection AddCSharpSemanticAnalysis(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<ISemanticAnalysisAdapter, CSharpSemanticAnalysisAdapter>());
        services.TryAddSingleton<CSharpSemanticAnalysisOrchestrator>();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<ISemanticAnalysisProjectAnalyzer, CSharpSemanticAnalysisOrchestrator>());
        services.TryAddSingleton<SemanticAnalysisCoordinator>();
        services.TryAddSingleton<SemanticAnalysisPipeline>();

        return services;
    }
}
