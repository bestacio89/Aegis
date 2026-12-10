# CI topology and change-impact governance

## Status

**Implemented policy.** The orchestrator and resolver are authoritative; this document records their dependency-aware mapping and validation boundaries.

## Objectives

- One top-level GitHub Actions run per pull request or integration-branch push.
- Preserve individual validation groups, matrix visibility, test output and artifacts.
- Select gates according to actual project, package and semantic-worker dependencies.
- Avoid rerunning packaged worker integration suites inside the general .NET test sweep.
- Publish one aggregate result that fails if a selected gate fails, is cancelled or is unexpectedly skipped.
- Retain conservative full validation for unknown changes and all integration-branch pushes.

## Topology

~~~mermaid
flowchart TB
    EVENT["PR / push / manual dispatch"] --> ORCH["Aegis CI orchestrator"]
    ORCH --> DIFF["Changed-file resolver"]
    DIFF --> PLAN["Dependency-aware validation plan"]
    PLAN --> NW["Non-WPF quality gates"]
    PLAN --> WPF["WPF build and ViewModel tests"]
    PLAN --> JAVA["Java / Eclipse JDT worker"]
    PLAN --> KT["Kotlin / K2 worker"]
    PLAN --> PY["Python / CPython worker"]
    PLAN --> PERF["Architecture performance baseline"]
    NW --> AGG["Required aggregate result"]
    WPF --> AGG
    JAVA --> AGG
    KT --> AGG
    PY --> AGG
    PERF --> AGG
~~~

The six validation groups are reusable workflows invoked through workflow_call. The orchestrator owns event triggers, change-impact resolution, conditional invocation, concurrency and aggregation.

## Change-impact policy

| Change area | Selected gates |
|---|---|
| Classification, evaluator, and ordinary architecture implementation | Non-WPF and WPF |
| Architecture semantic implementation | Non-WPF and WPF; add only the worker gates matching the changed adapter/orchestrator |
| Java semantic adapter, JDT worker, or Java-specific detector | Non-WPF and WPF for .NET host changes; Java for Java host/worker integration |
| Kotlin semantic adapter, K2 worker, or Kotlin/Gradle detector | Non-WPF and WPF for .NET host changes; Kotlin for Kotlin host/worker integration |
| Python semantic adapter or worker | Non-WPF and WPF for .NET host changes; Python for Python worker integration |
| Shared semantic model/contract or semantic enum | Non-WPF, WPF, Java, Kotlin and Python |
| Gradle build models and Android/JVM classpath contracts | Non-WPF, WPF, Java and Kotlin |
| Maven build models | Non-WPF, WPF and Java |
| Kotlin Multiplatform build models | Non-WPF, WPF and Kotlin |
| Shared JVM packaging action | WPF, Java and Kotlin |
| Java or Kotlin worker implementation | Its worker gate and WPF, because the WPF application packages the shared JVM worker artifact |
| Python worker or lifecycle harness | Python |
| WPF application or WPF tests | WPF |
| Installer-only source | Non-WPF |
| Other known WPF-referenced production source | Non-WPF and WPF |
| Other non-WPF tests | Non-WPF |
| Benchmark project | Non-WPF and Performance |
| Architecture discovery, graph projection, or graph roll-up hot paths | Non-WPF, WPF and Performance |
| Documentation-only files | No code gates |
| Workflow definitions, CI scripts, SDK/build configuration | Full validation |
| Unrecognized paths or unresolved diff | Full validation |

Shared semantic contracts are identified by their model/enum names rather than selecting all worker gates for every file under the shared architecture model directory. The mapping is intentionally conservative where a contract is consumed by all language adapters.

## Reusable workflow boundaries

- **Non-WPF** runs all non-WPF .NET test projects and builds all non-WPF production projects plus the benchmark project. It does not package JVM workers. Java and Kotlin end-to-end host tests are skipped here because no worker package is provisioned.
- **Java** verifies the JDT worker, private runtime and process lifecycle, then runs only the Java production-host integration test on Linux and Windows.
- **Kotlin** verifies K2 extraction and process behavior, then runs only the Kotlin production-host integration test on Linux and Windows.
- **Python** runs isolated worker tests and only the Python production-host integration test across its OS/Python-version matrix; its lifecycle proof remains separate.
- **WPF** packages the shared JVM artifact, builds the desktop application, and runs WPF ViewModel tests.
- **Performance** executes the BenchmarkDotNet workloads. The benchmark project is still compiled by Non-WPF; execution is selected only for benchmark changes or measured hot paths.

This separation prevents the general .NET test sweep from silently owning packaged-worker integration. Each worker gate now owns its host integration test and platform matrix.

## Conservative defaults

- An unrecognized path selects every gate.
- A diff that cannot be computed or has no usable changed paths selects every gate.
- Changes to workflow definitions, CI scripts, or global SDK/build configuration select every gate.
- Pushes to main and develop run all gates.
- Manual dispatch defaults to full validation; changed-only mode compares the selected commit with its first parent.
- Pull requests compare the merge base of the PR base and head commits.
- Documentation-only changes do not run code gates.

## Aggregate semantics

The aggregate job runs with always() and depends on the resolver plus every possible validation group.

- A selected gate must finish with success.
- A selected gate with failure, cancelled or skipped fails the aggregate.
- A gate not selected by the resolver is an expected skip.
- A resolver failure invalidates the plan and fails the aggregate.
- An empty selected-gate set is valid only when the resolver classifies the change as documentation-only.
- Matrix fail-fast remains disabled so independent platform evidence is collected even when one matrix leg fails.

The aggregate is the single stable status intended for branch protection. Required-check settings must be verified against the active branch-protection configuration before changing required checks.

## Permissions and execution safety

- The orchestrator and reusable workflows use read-only contents: read permissions.
- Change discovery reads Git metadata and path names only; it does not execute repository build scripts.
- Worker packaging and semantic worker execution remain inside their owning jobs.
- A single orchestrator concurrency group cancels superseded runs for the same PR or ref.
- Artifact upload steps retain if: always() so failure diagnostics remain available.

## Validation requirements

Resolver tests cover classification-only changes, evaluator changes, JavaScript-versus-Java discrimination, language-specific semantic adapters and tests, shared semantic contracts, shared classification models, worker-only changes, WPF-only changes, installer-only changes, shared JVM packaging, benchmark changes, measured hot paths, documentation-only changes, unknown-path fallback and explicit full-validation mode.

The workflow validation must prove that Java/Kotlin host integration is selected independently, runs only its own end-to-end test, and is not duplicated by the general non-WPF test sweep. Python integration must remain isolated to its worker workflow and retain its OS/Python-version matrix.

## Maintenance rule

When adding a language worker, validation group, shared contract, test project, packaging action, benchmark workload or build input:

1. Add its impact mapping.
2. Add positive and negative resolver tests.
3. Update this document's matrix.
4. Ensure the aggregate depends on the new gate.
5. Preserve full-validation fallback for anything not yet classified.
