using Aegis.Shared.Architecture.Enums;
using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Analysis.Detectors;

/// <summary>
/// Resolves module responsibilities from explicit project metadata and detected
/// technologies. Names are used only as supporting evidence for shared libraries.
/// </summary>
internal static class ModuleRoleDetector
{
    private static readonly HashSet<string> SharedNameTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "shared",
        "common",
        "commons",
        "abstractions",
        "contracts"
    };

    private static readonly HashSet<string> FrontendFrameworks = new(StringComparer.OrdinalIgnoreCase)
    {
        "Angular",
        "React",
        "Vue",
        "Next.js",
        "Nuxt",
        "Blazor",
        "Streamlit",
        "Dash",
        "Gradio",
        "Panel",
        "Jetpack Compose",
        "Compose Multiplatform"
    };

    private static readonly HashSet<string> BackendFrameworks = new(StringComparer.OrdinalIgnoreCase)
    {
        "ASP.NET Core",
        "Express",
        "NestJS",
        "Fastify",
        "Koa",
        "Hapi",
        "Hono",
        "Spring Boot",
        "Quarkus",
        "Micronaut",
        "Ktor",
        "Django",
        "FastAPI",
        "Flask",
        "Starlette",
        "Sanic",
        "aiohttp",
        "Tornado"
    };

    public static void Analyze(IReadOnlyCollection<ProjectModuleContext> modules)
    {
        ArgumentNullException.ThrowIfNull(modules);

        foreach (var module in modules)
        {
            module.Roles.Clear();

            var dotNetProjectCount = module.ProjectFiles
                .Count(path => path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase));
            if (module.Languages.Contains("C#", StringComparer.OrdinalIgnoreCase)
                && dotNetProjectCount > 1)
            {
                AddRole(module, ProjectModuleRole.Unknown);
                continue;
            }

            if (module.IsTestProject
                || module.ProjectKind.Equals("Test", StringComparison.OrdinalIgnoreCase))
            {
                AddRole(module, ProjectModuleRole.Test);
                continue;
            }

            if (module.IsTestSupport
                || module.ProjectKind.Equals("TestSupport", StringComparison.OrdinalIgnoreCase))
            {
                AddRole(module, ProjectModuleRole.TestSupport);
                AddRole(module, ProjectModuleRole.Shared);
                continue;
            }

            var isJvmModule = module.ProjectKind.Equals("JavaProject", StringComparison.OrdinalIgnoreCase)
                || module.Languages.Any(language =>
                    language.Equals("Java", StringComparison.OrdinalIgnoreCase)
                    || language.Equals("Kotlin", StringComparison.OrdinalIgnoreCase));

            var hasJvmBackendFramework = isJvmModule
                && module.Frameworks.Any(framework =>
                    framework.Equals("Spring Boot", StringComparison.OrdinalIgnoreCase)
                    || framework.Equals("Quarkus", StringComparison.OrdinalIgnoreCase)
                    || framework.Equals("Micronaut", StringComparison.OrdinalIgnoreCase)
                    || framework.Equals("Ktor", StringComparison.OrdinalIgnoreCase));

            var hasJvmExecutablePlugin =
                module.MavenModel?.Plugins.Any(plugin =>
                    plugin.ArtifactId is "spring-boot-maven-plugin"
                        or "quarkus-maven-plugin"
                        or "micronaut-maven-plugin") == true
                || module.GradleBuildModel?.Plugins.Any(plugin =>
                    plugin.Id is "application"
                        or "org.springframework.boot"
                        or "io.quarkus"
                        or "io.micronaut.application") == true;

            if (isJvmModule && hasJvmBackendFramework)
            {
                if (string.Equals(module.Type, "Unknown", StringComparison.OrdinalIgnoreCase))
                {
                    module.Type = module.ProjectKind.Equals("WebApplication", StringComparison.OrdinalIgnoreCase)
                        ? "Api"
                        : "Application";
                }

                if (module.ProjectKind.Equals("JavaProject", StringComparison.OrdinalIgnoreCase))
                    module.ProjectKind = hasJvmExecutablePlugin
                        ? "Executable"
                        : "BackendApplication";
            }

            if (isJvmModule && hasJvmExecutablePlugin)
                module.IsExecutable = true;

            var isClient = module.ProjectKind.Equals("AndroidApplication", StringComparison.OrdinalIgnoreCase)
                || module.ProjectKind.Equals("ClientApplication", StringComparison.OrdinalIgnoreCase)
                || module.ProjectKind.Equals("UnityProject", StringComparison.OrdinalIgnoreCase);

            if (isClient)
            {
                module.Type = "Client";
                AddRole(module, ProjectModuleRole.Client);
            }

            // Client is an application role in its own right. It must not be
            // collapsed into the web Frontend or Backend roles merely because
            // it presents UI or uses web transport.
            var isFrontend = !isClient
                && (module.ProjectKind.Equals("FrontendApplication", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(module.Type, "Presentation", StringComparison.OrdinalIgnoreCase)
                    // Preserve existing Kotlin Multiplatform client-target semantics.
                    // Explicit ClientApplication projects are handled by isClient above.
                    || string.Equals(module.Type, "Client", StringComparison.OrdinalIgnoreCase)
                    || module.Frameworks.Any(FrontendFrameworks.Contains));
            var isBackend = !isClient
                && (module.ProjectKind.Equals("BackendApplication", StringComparison.OrdinalIgnoreCase)
                    || module.ProjectKind.Equals("WebApplication", StringComparison.OrdinalIgnoreCase)
                    || module.Type is "Api" or "Consumer"
                    || module.Frameworks.Any(BackendFrameworks.Contains)
                    || (module.IsWebProject && !isFrontend));

            if (module.ProjectKind.Equals("FullStackApplication", StringComparison.OrdinalIgnoreCase))
            {
                isFrontend = true;
                isBackend = true;
            }

            if (isBackend)
                AddRole(module, ProjectModuleRole.Backend);
            if (isFrontend)
                AddRole(module, ProjectModuleRole.Frontend);

            if (module.ProjectKind.Equals("DesktopApplication", StringComparison.OrdinalIgnoreCase))
                AddRole(module, ProjectModuleRole.Desktop);

            var isShared = string.Equals(module.Type, "Shared", StringComparison.OrdinalIgnoreCase)
                || string.Equals(module.Type, "Contracts", StringComparison.OrdinalIgnoreCase)
                || HasSharedNameEvidence(module.Name)
                || module.ProjectKind.Contains("Shared", StringComparison.OrdinalIgnoreCase);
            if (isShared)
            {
                AddRole(module, ProjectModuleRole.Shared);
                AddRole(module, ProjectModuleRole.Library);
            }

            var isLibrary = module.IsLibrary
                || module.Type is "Library" or "Infrastructure" or "Domain";
            if (isLibrary)
                AddRole(module, ProjectModuleRole.Library);

            if (module.IsExecutable
                || string.Equals(module.Type, "Application", StringComparison.OrdinalIgnoreCase))
                AddRole(module, ProjectModuleRole.Executable);

            if (module.Roles.Count == 0)
                AddRole(module, ProjectModuleRole.Unknown);
        }
    }

    private static bool HasSharedNameEvidence(string name) =>
        name.Split(['.', '-', '_', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Any(SharedNameTokens.Contains);

    private static void AddRole(ProjectModuleContext module, ProjectModuleRole role)
    {
        if (!module.Roles.Contains(role))
            module.Roles.Add(role);
    }
}
