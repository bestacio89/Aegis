# C# target-specific compilation reference resolution

## Decision

Roslyn compilations are scoped to one target framework. A project that targets multiple frameworks produces separate semantic runs; references from different target graphs are never combined.

The resolver reads only existing project metadata and restored NuGet assets. It does not evaluate MSBuild, invoke restore/build, execute targets/tasks, or run project-controlled scripts.

## Resolution inputs

1. Target framework monikers already recorded by module discovery.
2. Unconditional, literal `TargetFramework` / `TargetFrameworks` properties in the module-owned project file. Conditional properties and MSBuild expressions are not evaluated.
3. Existing `obj/project.assets.json` target groups, package library paths, package folders and compile asset declarations.
4. Installed .NET reference packs under the active .NET installation, including framework-reference packs declared by the restored project graph.

Package compile assets are resolved only beneath their corresponding paths in the declared NuGet package folders. Missing files, missing assets, missing reference packs, malformed assets and unsupported project-reference outputs remain unresolved coverage diagnostics.

## Project references

A project dependency appearing in the restored target graph is not treated as a resolved metadata reference merely because a project path or placeholder compile asset exists. The current resolver does not build referenced projects. Until an existing output can be identified with verified target compatibility and assembly identity, the dependency remains unresolved and the semantic run remains partial.

## Compiler configuration boundary

Reference resolution does not evaluate conditional MSBuild properties, imported props/targets, compiler command-line options, preprocessor symbols, nullable settings, implicit/global usings, analyzers, source generators, generated compiler inputs or configuration-specific output paths. The orchestrator emits `CSharpCompilerOptionsNotFullyEvaluated` for project-backed runs. Consequently, successful reference resolution is not reported as a complete authoritative compilation.

## Host runtime fallback

The adapter may use host trusted-platform assemblies only for source-only scopes with no declared project dependencies. A project-backed scope with an unknown target or missing target assets does not substitute host runtime assemblies for target framework references.

## Bounds and safety

- NuGet assets are limited to 32 MiB and JSON depth 64.
- Resolved metadata references are limited to 4,096 per target.
- Source discovery retains its existing 50,000-file bound.
- Package-relative paths are normalized and checked to remain beneath their declared package root.
- Project metadata is read as XML data only; no import, property function, target, task or script is evaluated.
- No package restore or project build is started.

## Validation matrix

- Distinct package compile assets for two target frameworks remain isolated.
- Missing `project.assets.json` produces partial coverage without attempting restore.
- Project-reference placeholder outputs remain unresolved.
- Existing C# symbol and relationship extraction tests remain unchanged and must pass.
- HeroService is the controlled regression target. Compare unresolved Roslyn diagnostics by type, namespace, project, dependency and source file before claiming that Franz.Common or another dependency accounts for a diagnostic cluster.

## Implementation status

The resolver and orchestration integration are under CI validation in the associated pull request. This document records the implemented boundary and its known limitations; it does not claim that all compiler inputs are resolved.
