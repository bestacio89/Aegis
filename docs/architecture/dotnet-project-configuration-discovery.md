# Canonical .NET Project Configuration Discovery (D1-C2)

## Purpose

Aegis discovers .NET project configuration as immutable evidence. It does not evaluate MSBuild and does not claim that XML declarations represent the effective build configuration.

The canonical registry is keyed by normalized project-file identity. Two `.csproj` files in the same directory remain two distinct projects.

## Discovery topology

```mermaid
flowchart TD
    A["Governed file inventory"] --> B["Enumerate every .csproj"]
    B --> C["Normalize project-file identity"]
    C --> D["Discover nearest Directory.Build.props"]
    D --> E["Parse bounded XML declarations"]
    E --> F["Traverse safe literal imports"]
    F --> G["Discover nearest Directory.Build.targets"]
    G --> H["Preserve provenance and condition chains"]
    H --> I["Create immutable project and target snapshots"]
    I --> J["Build canonical project-path registry"]
    J --> K["Attach registry to ProjectArchitectureContext"]
```

## Evidence lifecycle

```mermaid
flowchart LR
    A["XML declaration"] --> B["Declared"]
    C["Literal import path"] --> D{"Exists inside workspace?"}
    D -->|Yes| E["Resolved import path"]
    D -->|No| F["Unavailable + diagnostic"]
    G["Existing artifact"] --> H["Observed"]
    B -. "No implicit promotion" .-> H
    E -. "Path resolution only" .-> H
```

- **Declared** means the XML contains the declaration.
- **Resolved** means a literal import path was safely resolved to an existing file inside the governed workspace. It does not mean the import condition evaluated to true.
- **Observed** is reserved for evidence read from an existing artifact. D1-C2 does not manufacture observed values from XML.
- **Unavailable** means the value or traversal could not be established safely.

## Import and safety policy

- Parse XML as data only. DTD processing and external XML resolution are disabled.
- Never invoke MSBuild, restore, build, generators, targets, tasks, shell commands or project-controlled scripts.
- Expand only the known `$(MSBuildThisFileDirectory)` token. Other property/item/metadata expressions and wildcards remain unavailable.
- Preserve import expressions, source file, conditions and resolved path where applicable.
- Combine inherited import conditions with local property/item conditions; do not evaluate either.
- Reject traversal outside the governed workspace.
- Stop import cycles and enforce file-size, cumulative-byte, import-count, import-depth and project-count limits.
- Do not traverse reparse-point directories through the governed file inventory.
- The nearest governed `Directory.Build.props` and `Directory.Build.targets` are discovered independently. External ancestor files are not read.
- SDK implicit imports are not expanded. Their absence is a known coverage limitation, not an empty configuration claim.

## Current checkpoint boundary

D1-C2 creates the canonical registry and attaches it before module detection. D1-C3A/C3B migrate module, framework, dependency and unused-reference consumers to the shared project projection. D1-C4 migrates C# semantic target-framework resolution to the exact project snapshot in this registry; the semantic resolver no longer reparses `.csproj` XML. Multiple project identities in one module directory remain explicitly ambiguous when source ownership and the shared restore graph cannot be attributed safely.

The registry remains a declaration-evidence model, not an evaluated MSBuild project. Effective conditional compiler settings, SDK implicit imports, compiler command-line options, source generators and configuration-specific build outputs are not claimed. C# responsibility refinement is tracked separately in D1-D.


## C# compiler configuration projection (D1-C4A)

The Roslyn request consumes compiler properties from the canonical project snapshot selected by normalized `.csproj` identity. When a matching target snapshot exists, its raw declarations are compared with the canonical project declarations for each compiler property. The target view is not treated as an evaluated overlay: if its declaration set differs from the project-level set, that property remains unavailable. The orchestrator does not select a project by directory name or display name.

The supported declaration projection is:

| Canonical property | Provider option | Roslyn behavior |
| --- | --- | --- |
| `LangVersion` | `csharp.languageVersion` | Parse language version |
| `DefineConstants` | `csharp.defineConstants` | Apply valid preprocessor symbols |
| `Nullable` | `csharp.nullable` | Map enable/disable/warnings/annotations |
| `OutputType` | `csharp.outputType` | Map executable/library output kind |
| `ImplicitUsings` | `csharp.implicitUsings` | Retained as declared evidence only |

A property is projected only when the target and project declaration sets agree, and every declaration is unconditional, literal, and agrees on one value. Conditional declarations, expressions, conflicting values, and target-only differences remain unavailable; no declaration is promoted to an effective build setting.

The adapter uses conservative Roslyn defaults when a setting is unavailable: default language version, no preprocessor symbols, nullable disabled, and library output. These defaults are analysis fallbacks, not claims about the effective project configuration. Invalid supported values produce coverage-affecting diagnostics.

SDK implicit global usings are not synthesized from the `ImplicitUsings` flag. Their exact contents depend on SDK behavior and generated compiler inputs, which remain outside static discovery. Global usings and source-generator outputs are not executed or fabricated. The orchestrator retains one compiler-configuration coverage diagnostic to make these omissions explicit.

No MSBuild evaluation, restore, build, SDK import execution, source-generator execution, or project-controlled code execution is introduced.


## C# classification evidence lineage (D1-C4B)

C# responsibility classification does not treat the containing directory, primary manifest name, or inferred layer as a project identity.

~~~mermaid
flowchart TD
    A["Canonical .NET project registry"] --> B{"Exactly one project identity in directory?"}
    B -->|Yes| C["Unique project-scoped metadata"]
    B -->|No / unavailable| D["Ownership remains ambiguous or unavailable"]
    C --> E["Semantic C# observations"]
    D --> F["Directory-safe display identity only"]
    E --> G["C# responsibility taxonomy"]
    F --> G
    H["Project and source-folder layer hints"] -. "Context only; never resolve C# responsibility" .-> G
    I["Explicit architecture mapping"] --> G
    G --> J["Classified membership or explicit unresolved membership"]
    J --> K["Unified graph and WPF projection"]
~~~

- **Canonical project identity:** a C# project-specific responsibility is eligible only when one .csproj identity is established for the semantic run's directory. Multiple project files or multiple module records sharing a directory do not permit primary-project selection.
- **Declared module metadata:** test and test-support roles are not attributed to a C# code container when its directory maps to multiple module records or multiple .csproj declarations.
- **Semantic taxonomy:** C# taxonomy consumes the code-container's qualified and short identities. It does not use a directory-derived build-module name as a substitute for project identity.
- **Layer hints:** project-name and source-folder layer observations remain useful diagnostic context, but they cannot suppress a unique semantic taxonomy result or resolve conflicting C# taxonomy signals.
- **Uncertainty:** ambiguous ownership and conflicting taxonomy remain unclassified with coverage-affecting diagnostics. WPF remains a read-only projection of these decisions.
- **Provider isolation:** Java, Kotlin, Python and TypeScript classification paths retain their existing module-name and layer-hint behavior.

The semantic projection uses a neutral directory identity when canonical project ownership cannot be established. It does not select the first project/module record. No MSBuild evaluation, restore, build, source-generator execution or project-controlled script execution is introduced.


## Primary responsibility and secondary capability claim contract (D1-D1)

A classification membership can carry one primary responsibility and multiple secondary capability claims. These are separate claims rather than multiple competing values in the legacy aggregate `Role` field.

Each `ArchitecturalClassificationClaim` contains:

| Field | Meaning |
| --- | --- |
| `Value` | Stable responsibility or capability taxonomy value |
| `RuleId` | Stable classifier rule identity |
| `Confidence` | Independent evidence-derived confidence in this claim |
| `Explanation` | Human-readable rationale |
| `EvidenceIds` | References to semantic declaration occurrences in the snapshot-scoped evidence registry |

Evidence remains owned by `ArchitecturalClassificationEvidenceRegistry`; claims store references and do not duplicate semantic symbols or provider payloads. Confidence belongs to each claim and must not be inferred from the number of declarations alone.

The existing membership-level `Confidence`, `ClassificationRuleId`, `Explanation`, and `EvidenceIds` remain available for compatibility with existing classification consumers. The new claim properties are additive. An absent primary responsibility means that no primary responsibility has been established; an empty secondary-capability collection means that no secondary capability has been established. Neither state asserts that the project has no architectural responsibility or capability.

D1-D1 establishes the shared persistence contract only. The C# classifier does not populate these claims in this checkpoint. Deterministic evidence precedence, confidence derivation, responsibility selection and capability detection are implemented in subsequent D1-D checkpoints. Existing non-C# classification and WPF projections remain unchanged until those consumers are deliberately migrated.

## D1-D2A — C# semantic evidence ownership and aggregation

C# classification consumes semantic evidence only after the code container is joined to one canonical project-file identity. The semantic run's project path and the code container's build-module path are directory-scoped; the canonical registry remains keyed by the individual `.csproj` path. The join is therefore accepted only when exactly one canonical project snapshot has the same normalized project directory. A missing project match is unavailable; multiple project files in the directory are ambiguous. Neither case is resolved by project name, file ordering, or an arbitrary primary project.

The evidence aggregator retains declaration and relationship observations independently from the subset eligible to support positive classification claims:

- Declaration evidence is eligible only when its run completed, its declaration resolution is `Resolved`, its origin is project source or generated source, and its indexed owner path agrees with the canonical project directory.
- Relationship evidence is eligible only when its run completed, the relationship resolution is `Resolved`, its source declaration is uniquely resolved within the code container, and its target declaration identity is unique within that run and resolved.
- Duplicate provider IDs do not become unique merely because one occurrence is selected. Ambiguous endpoints remain observations, not authoritative relationships.
- Partial, failed, unsupported, or skipped-file runs remain visible in raw evidence but cannot produce authoritative references.
- Semantic coverage is complete only when at least one matching C# run exists and every matching run completed without skipped files. Project-configuration coverage is reported separately.

Classification claims now support typed evidence references. A reference identifies its owning source (declaration, relationship, project configuration, API endpoint/client request, registration, or message integration) and the source-scoped occurrence identifier. Legacy `EvidenceIds` remain available for declaration compatibility; relationship identifiers must not be inserted into that untyped collection.

D1-D2A establishes evidence ownership and aggregation only. It does not infer primary responsibilities, capabilities, or calibrated probabilities. Non-C# providers and WPF projections remain unchanged. No MSBuild evaluation, restore, build, source-generator execution, or project-controlled script execution is introduced.


## D1-D2B — Deterministic C# primary responsibility

C# primary responsibility is inferred only after the code container is joined to exactly one canonical .NET project snapshot and semantic coverage is complete. The classifier consumes typed, project-owned evidence references from the canonical C# evidence aggregator. It does not interpret names, package presence, output type, or unresolved observations as proof of responsibility.

The initial evidence rules are deliberately narrow:

- Resolved server endpoint declarations establish `Api`.
- Resolved outbound HTTP request declarations establish `Client`.
- Resolved source-level data-access observations establish `Infrastructure`.
- Message publish/consume observations remain capability evidence and do not establish the primary responsibility.
- Declaration-only evidence does not establish `Application` or `Domain`; those roles require stronger, separately specified semantic rules.

Evidence for more than one supported primary role is a conflict and remains unclassified. Missing or ambiguous canonical project ownership and incomplete semantic coverage also prevent a claim. Evidence references are deduplicated and sorted deterministically while retaining their owning registry kind. Endpoint, request, and data-access evidence is eligible only when its resolution state is `Resolved`, its language is C#, its module path matches the canonical project directory, and its source file is within that directory.

Confidence values are deterministic rule weights, not calibrated probabilities. Semantic declaration/relationship coverage and project-configuration completeness remain separately represented; incomplete semantic runs are not promoted to complete semantic evidence. Non-C# classification and WPF projections remain unchanged.
