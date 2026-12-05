# CI topology and change-impact governance

## Status

**Approved target design; implementation is tracked by the CI topology checkpoint.** This document records the intended orchestration boundary and its safety rules. The pull request and validated commit identify the implemented state.

## Objectives

- One top-level GitHub Actions run per pull request or integration-branch push.
- Preserve individual validation groups, matrix visibility, test output and artifacts.
- Execute only gates whose inputs may be affected by changed files.
- Publish one aggregate result that fails if a selected gate fails, is cancelled or is unexpectedly skipped.
- Retain conservative full validation for unknown changes and all integration-branch pushes.
- Reduce independent workflow-run notifications without suppressing actual gate failures.

## Topology

```mermaid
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
```

The six validation groups are reusable workflows invoked through `workflow_call`. They do not independently subscribe to pull-request or push events. The orchestrator owns event triggers, change-impact resolution, conditional invocation, concurrency and aggregation.

## Change-impact policy

| Change area | Selected gates |
|---|---|
| Java worker implementation | Java |
| Kotlin worker implementation | Kotlin |
| Python worker or lifecycle harness | Python |
| WPF application or WPF tests | WPF |
| General production source or non-WPF tests | Non-WPF and WPF |
| Architecture semantic implementation | Non-WPF, WPF, Python and performance; Java/Kotlin when shared semantic adapters or contracts are touched |
| Shared architecture test project | Non-WPF, Java, Kotlin and Python |
| Shared JVM packaging action | Non-WPF, WPF, Java and Kotlin |
| Benchmark project | Non-WPF and performance |
| Documentation-only files | No code gates |
| Workflow definitions, CI scripts, SDK/build configuration | Full validation |
| Unrecognized paths or unresolved diff | Full validation |

The resolver is authoritative. This matrix summarizes its mapping; every mapping change must update resolver tests and this document in the same checkpoint.

## Conservative defaults

- An unrecognized path selects every gate.
- A diff that cannot be computed or has no usable changed paths selects every gate.
- Pushes to `main` and `develop` run all gates.
- Manual dispatch defaults to full validation; changed-only mode compares the selected commit with its first parent.
- Pull requests compare the merge base of the PR base and head commits.
- Documentation-only changes do not run code gates. A dedicated documentation gate can be introduced when a repository-wide documentation validation contract exists.

## Reusable workflow boundaries

Each reusable workflow owns its existing execution details: operating systems, matrix dimensions, toolchain setup, test/build commands, timeouts, artifact names and diagnostic uploads. The orchestrator must not duplicate build or test commands.

## Aggregate semantics

The aggregate job runs with `always()` and depends on the resolver plus every possible validation group.

- A selected gate must finish with `success`.
- A selected gate with `failure`, `cancelled` or `skipped` fails the aggregate.
- A gate not selected by the resolver is an expected skip.
- A resolver failure invalidates the plan and fails the aggregate.
- An empty selected-gate set is valid only when the resolver classifies the change as documentation-only.
- Matrix `fail-fast` remains disabled so independent platform evidence is collected even when one matrix leg fails.

The aggregate is the single stable status intended for branch protection. Required-check settings must be migrated only after the active branch-protection configuration has been inspected. The GitHub integration used for this checkpoint cannot read that protected configuration; exact existing required-check names remain an operator verification item.

## Permissions and execution safety

- The orchestrator and reusable workflows use read-only `contents: read` permissions.
- Change discovery reads Git metadata and path names only; it does not execute repository build scripts.
- Worker packaging and semantic worker execution remain inside their existing jobs.
- A single orchestrator concurrency group cancels superseded runs for the same PR or ref.
- Artifact upload steps retain `if: always()` so failure diagnostics remain available.

## Notifications

The consolidation changes six independent event-triggered workflow runs into one top-level orchestrated run. Individual reusable workflow jobs and matrix legs remain visible. GitHub notification preferences still govern delivery; this topology reduces independent workflow-run notification sources but cannot override user notification settings.

A failed selected gate produces one failed aggregate in the orchestrator run while retaining the originating job's failure details.

## Validation requirements

Resolver tests cover worker-only changes, WPF-only changes, shared semantic contracts and implementation, shared architecture tests, shared JVM packaging, benchmark changes, documentation-only changes, unknown-path fallback and explicit full-validation mode.

The workflow migration must be validated on a PR with all selected gates green and a controlled failure-aggregation test. Required-check configuration must be reviewed before merging.

## Maintenance rule

When adding a language worker, validation group, shared contract, test project, packaging action or build input:

1. Add its impact mapping.
2. Add positive and negative resolver tests.
3. Update this document's matrix.
4. Ensure the aggregate depends on the new gate.
5. Preserve full-validation fallback for anything not yet classified.
