using Aegis.Shared.Architecture.Models;

namespace Aegis.Architecture.Evaluators.Naming.Policies;

public sealed class NamingConventionResolver
{
    public INamingConventionPolicy ResolveFileNameConvention(
        ProjectArchitectureContext context,
        string filePath)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        // Blazor JavaScript isolation files use the owning component's
        // PascalCase name, while declarations inside the module retain
        // the JavaScript naming convention resolved by Resolve(context).
        if (string.Equals(context.Framework, "Blazor", StringComparison.OrdinalIgnoreCase)
            && filePath.EndsWith(".razor.js", StringComparison.OrdinalIgnoreCase))
        {
            return new BlazorNamingConventionPolicy();
        }

        return Resolve(context);
    }

    public INamingConventionPolicy Resolve(ProjectArchitectureContext context)
    {
        return context switch
        {
            {
                Language: "TypeScript",
                Framework: "Angular"
            }
                => new AngularNamingConventionPolicy(),


            {
                Language: "TypeScript",
                Framework: "React"
            }
                => new ReactNamingConventionPolicy(),


            {
                Language: "C#",
                Framework: "Unity"
            }
                => new UnityNamingConventionPolicy(),


            {
                Language: "C#",
                Framework: "Blazor"
            }
                => new BlazorNamingConventionPolicy(),


            {
                Language: "C#",
                Framework: "Razor"
            }
                => new RazorNamingConventionPolicy(),


            {
                Language: "C#"
            }
                => new CSharpNamingConventionPolicy(),


            {
                Language: "Java"
            }
                => new JavaNamingConventionPolicy(),

            {
                Language: "Kotlin"
            }
                => new KotlinNamingConventionPolicy(),

            {
                Language: "JavaScript",
                Framework: "React"
            }
                => new ReactNamingConventionPolicy(),

            {
                Language: "JavaScript"
            }
                => new JavaScriptNamingConventionPolicy(),

            {
                Language: "TypeScript"
            }
                => new TypeScriptNamingConventionPolicy(),

            {
                Language: "Python"
            }
                => new PythonNamingConventionPolicy(),


            _
                => new DefaultNamingConventionPolicy()
        };
    }
}