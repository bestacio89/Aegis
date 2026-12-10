# C# target-specific compilation reference resolution

## Decision

C# semantic target discovery consumes the canonical .NET project configuration registry attached to `ProjectArchitectureContext`. The semantic resolver does not parse `.csproj` XML or independently infer declared project properties.

Each semantic run is scoped to one target framework. Package compile assets and framework reference packs are resolved only from already-existing restore/runtime artifacts. The resolver does not evaluate MSBuild, invoke restore/build, execute targets/tasks, or run project-controlled scripts.

## Canonical configuration input

1. The module's exact `.csproj` identity is resolved through `DotNetProjectConfigurationRegistry`.
2. The shared `DotNetProjectConfigurationProjector` extracts only unambiguous, unconditional literal target-framework declarations from that project's immutable snapshot.
3. Snapshot diagnostics and incomplete evidence are propagated into each semantic target run.
4. `ProjectModuleContext.TargetFrameworks` is not treated as an independent source of truth by the semantic resolver.
5. If the registry has no matching project snapshot, the resolver records `CSharpProjectConfigurationUnavailable`; it does not fall back to reparsing the project file.

If multiple `.csproj` files share a module directory, the current source inventory cannot prove which project owns each source file, and the shared `obj/project.assets.json` cannot be attributed safely. The resolver emits `CSharpProjectOwnershipAmbiguous` and does not combine target graphs or reference sets.

## Observed compilation inputs

- Existing `obj/project.assets.json` target groups, package library paths, package folders and compile asset declarations.
- Installed .NET reference packs under the active .NET installation, including framework-reference packs declared by the restored project graph.
- Existing target assets may provide target-framework evidence only when the canonical project snapshot does not provide an unambiguous literal target. That fallback is explicitly diagnosed and remains incomplete.

Package compile assets are resolved only beneath their corresponding paths in the declared NuGet package folders. Missing files, missing assets, missing reference packs, malformed assets and unsupported project-reference outputs remain unresolved coverage diagnostics.

## Project references

A project dependency appearing in the restored target graph is not treated as a resolved metadata reference merely because a project path or placeholder compile asset exists. The current resolver does not build referenced projects. Until an existing output can be identified with verified target compatibility and assembly identity, the dependency remains unresolved and the semantic run remains partial.

## Compiler configuration boundary

The current Roslyn adapter still does not evaluate effective MSBuild compiler inputs, including conditional properties, imported SDK targets, compiler command-line options, preprocessor symbols, language version, nullable settings, implicit/global usings, analyzers, source generators, generated compiler inputs or configuration-specific output paths. The orchestrator emits one `CSharpCompilerOptionsNotFullyEvaluated` diagnostic per target-scoped project-backed semantic run. Consequently, successful reference resolution is not reported as a complete authoritative compilation.

## Host runtime fallback

The adapter may use host trusted-platform assemblies only for source-only scopes with no declared project dependencies. A project-backed scope with an unknown target or missing target assets does not substitute host runtime assemblies for target framework references.

## Bounds and safety

- NuGet assets are limited to 32 MiB and JSON depth 64.
- Resolved metadata references are limited to 4,096 per target.
- Source discovery retains its existing 50,000-file bound.
- Package-relative paths are normalized and checked to remain beneath their declared package root.
- Project configuration is consumed from the bounded canonical registry; this resolver performs no XML parsing.
- No package restore or project build is started.

## Validation matrix

- Canonical registry target frameworks take precedence over conflicting raw project-file contents.
- Distinct package compile assets for two target frameworks remain isolated.
- Missing `project.assets.json` produces partial coverage without attempting restore.
- Multiple project identities in one module directory are not merged.
- Project-reference placeholder outputs remain unresolved.
- Existing C# symbol and relationship extraction tests remain unchanged and must pass.
- The orchestrator emits exactly one compiler-configuration limitation diagnostic per project-backed source scope.
- HeroService remains a controlled regression target. Compare unresolved Roslyn diagnostics by type, namespace, project, dependency and source file before claiming that Franz.Common or another dependency accounts for a diagnostic cluster.

## Implementation status

D1-C4 migrates C# semantic target discovery to the canonical project configuration registry and makes ambiguous multi-project ownership explicit. Effective compiler-option evaluation remains a documented limitation and is not claimed by this checkpoint. GitHub Actions PR validation is the required acceptance gate.
