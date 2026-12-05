# PY-ADR-002 — Python framework evidence foundation

**Status:** Accepted for PY-4-A
**Implementation:** [PR #76](https://github.com/bestacio89/Aegis/pull/76)

## Context

The PY-3 provider emits declarations and imports, but framework analysis needs additional syntax evidence and module-owned package declarations. Repository-wide keyword scans are not reliable: comments, documentation, string literals and unrelated identifiers can resemble framework usage.

The framework layer must remain downstream of the Python language provider. The worker must not import or execute the target project, install packages, evaluate build configuration or inspect runtime registries.

## Decision

1. Extend the isolated CPython worker protocol to version 3 with bounded, framework-neutral syntax facts for decorators, calls, attribute access and class bases.
2. Preserve protocol-v1 and protocol-v2 response and fact-budget behavior.
3. Mark syntax facts nested in control-flow or context-managed blocks as conditional observations without evaluating branch conditions.
4. Keep CPython AST and JSON protocol records behind the Python worker-client and adapter boundary; retain raw syntax facts only in a typed, execution-local artifact registry for same-run framework analysis, with no shared report DTO expansion.
5. Discover direct PyPI declarations statically from module-owned top-level requirements*.txt and PEP 621 dependency arrays in pyproject.toml.
6. Record dependency declarations through the existing ArchitectureDependencyEvidence contract with PyPI ecosystem, manifest provenance and Declared resolution status.
7. Preserve Production, Test and Optional:<group> scopes. Test/dev/lint declarations are test-only; non-test optional extras are not promoted to production.
8. Remove repository-wide Python framework keyword matching. Initial discovery records only the neutral Python baseline until framework-specific evidence is available.

## Evidence interpretation

| Input | Permitted conclusion |
|---|---|
| Package in requirements.txt or project.dependencies | Package declared |
| Package in a test/dev/lint manifest or group | Test dependency declared |
| Package in another optional group | Optional dependency declared |
| Decorator/call/attribute/class-base syntax fact | Syntax construct observed |
| Unique imported API and compatible construct resolved by Aegis | Framework relationship may be established by a later framework analyzer |
| Dynamic or computed expression | Incomplete/ambiguous; no runtime claim |

A package declaration alone does not establish framework usage, installation, activation or runtime reachability. Syntax facts alone do not prove registration or runtime behavior.

## Boundaries and limitations

- No package resolution, installation, include-file traversal or environment-marker evaluation.
- No execution of setup.py, build backends, project scripts, application startup or target modules.
- No general TOML interpreter; only static PEP 621 dependency arrays are read.
- No dynamic decorator evaluation, computed attribute resolution, runtime router registration or monkey-patching inference.
- Worker syntax facts are bounded by the existing per-file and aggregate fact budgets and remain syntax observations.
- Syntax artifacts are registered only after successful semantic mapping, keyed by module path in the current SemanticAnalysisExecutionContext, and cleared when that context is disposed.
- Manifest parsing is deliberately conservative; it does not claim full TOML or PEP 508 implementation and does not resolve packages.

## Consequences

The Python provider now supplies the minimum neutral syntax and package-declaration evidence needed for Django, FastAPI, Flask and SQLAlchemy analysis. Each framework analyzer remains a separate PY-4 checkpoint and must consume normalized evidence rather than adding framework-specific logic to the CPython worker.

## Transient evidence lifecycle

```mermaid
flowchart TD
    A["CPython worker result"] --> B["Python adapter mapping"]
    B --> C["Shared SemanticAnalysisRun"]
    B --> D["Execution-local typed artifact"]
    D --> E["Downstream framework analyzer"]
    F["SemanticAnalysisExecutionContext disposal"] --> G["Artifact registry cleared"]
```

The transient artifact exists only to pass bounded worker facts from the language provider to later analyzers in the same pipeline invocation. It is not serialized, persisted, or exposed as a Python-specific shared contract. A failed mapping does not publish an artifact.


## PY-4-B — Django framework semantics

**Status:** Implemented in PY-4-B

### Recognition boundary

Django is classified from source evidence only when a non-conditional import of an exact Django API is correlated with a compatible decorator, call or class-base observation in the same lexical scope. Supported API families include URL routing, ORM model bases, class-based views, application configuration, middleware, authentication decorators/mixins and admin model bases.

- A PyPI declaration or unused Django import is not sufficient.
- Aliased imports are mapped to their canonical Django API only when the alias is unique in the lexical scope and has no observed binding mutation.
- Conditional imports and conditional syntax constructs are not promoted to production framework evidence.
- Incomplete worker fact sets cannot establish framework identity.
- Test-only source retains test-only evidence and cannot promote the production module framework.
- Django REST Framework and dynamic/runtime registration are outside this checkpoint.

### Binding integrity

Protocol-v3 syntax observations include bounded binding-mutation facts for assignments, declarations, parameters, loop/with targets and exception aliases. This lets the framework analyzer reject potentially shadowed import bindings without evaluating Python or changing shared report contracts.
