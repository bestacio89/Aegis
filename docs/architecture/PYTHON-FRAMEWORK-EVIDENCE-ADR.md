# PY-ADR-002 — Python framework evidence foundation

**Status:** Accepted; PY-4-A through PY-4-E implemented
**Implementation:** [PY-4-A PR #76](https://github.com/bestacio89/Aegis/pull/76) · [PY-4-B PR #77](https://github.com/bestacio89/Aegis/pull/77) · [PY-4-C PR #78](https://github.com/bestacio89/Aegis/pull/78) · [PY-4-E PR #80](https://github.com/bestacio89/Aegis/pull/80)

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


## PY-4-C — FastAPI framework semantics

**Status:** Implemented in PY-4-C

### Recognition boundary

FastAPI is classified only when a complete, unconditional source call is correlated with an exact FastAPI API import in the same lexical scope. Supported API families include application/router construction, dependency and security helpers, HTTP exceptions, request parameter helpers, and supported response constructors.

- A PyPI declaration or unused FastAPI import is not sufficient.
- Direct imports, aliases and module aliases are normalized to their exact canonical API names.
- Import bindings must be unique, precede the call, remain unconditional and have no observed binding mutation.
- Calls must be unconditional and have a source location; incomplete worker facts cannot establish framework identity.
- Test-only usage is retained as test-only evidence and does not promote the production module framework.
- FastAPI evidence coexists with Django evidence; the normalized framework identity becomes `Multi-Framework` when both are established.
- Route decorators such as `@app.get()` / `@router.get()` and `include_router()` are not used to infer FastAPI identity from receiver names. The current syntax facts do not prove the receiver's construction or object identity.
- Dynamic imports, computed registration, runtime router wiring and arbitrary application-object flow remain unresolved.

### Evidence interpretation

| Source observation | Permitted conclusion |
|---|---|
| FastAPI package declaration | Dependency declared |
| Exact imported FastAPI API, unused | Import observed; no framework identity |
| Exact imported API call with complete, unconditional and unmutated binding | FastAPI API usage observed with parser provenance; production identity only for production-owned source |
| Familiar receiver call such as `app.get()` without proven receiver construction | Syntax observed; no FastAPI identity |
| Test-owned FastAPI API call | Test-only framework evidence |
| Conditional, rebound, ambiguous or incomplete evidence | No production framework promotion |

### Boundaries

The analyzer consumes the execution-local worker artifact after semantic mapping, alongside the existing Django analyzer. It adds no worker protocol fields, parser-specific shared DTOs, package resolution, target-project execution or runtime inspection. Framework-specific interpretation remains host-owned.

 
## PY-4-D — Flask framework semantics

**Status:** Implemented in PY-4-D

### Recognition boundary

Flask is classified only when an exact imported Flask API is correlated with a complete, unconditional call, class-base or supported decorator fact in the same lexical scope. Supported API families include Flask and Blueprint construction, selected response/rendering/URL/file helpers, abort/flash helpers, and the imported `flask.views.MethodView` base.

- Package declarations and unused imports do not establish Flask.
- Direct imports, aliases and module aliases resolve only when unique, prior, unconditional and unmutated in the same lexical scope.
- Incomplete worker facts, conditional constructs and test-only usage cannot promote production framework identity.
- Flask evidence coexists with Django and FastAPI; multiple established frameworks produce `Multi-Framework`.
- Familiar receiver names such as `app.route()`, `blueprint.route()` and `app.add_url_rule()` are not used to infer Flask identity because receiver construction and object identity are not established.
- Request/session proxy access, extensions, dynamic registration and runtime application wiring remain outside this checkpoint.

No worker protocol fields, shared report DTOs, package resolution or target-project execution are added.


## PY-4-E — SQLAlchemy framework semantics

**Status:** Implemented in [PR #80](https://github.com/bestacio89/Aegis/pull/80)

### Recognition boundary

SQLAlchemy is classified only when an exact imported SQLAlchemy ORM/Core API is correlated with a complete, unconditional call or declarative class-base fact. Supported APIs cover engine/query construction, Core table/column/foreign-key constructs, declarative bases, mapped columns, ORM relationships, session factories/sessions, registries, selected mapping helpers and eager-loading helpers.

- Package declarations and unused imports do not establish SQLAlchemy.
- Direct imports, aliases and module aliases are normalized to canonical API names.
- A binding must be unique, prior, unconditional and unmutated in its lexical scope. Module-level bindings may be used in descendant class/function scopes only when no applicable rebinding is observed.
- Duplicate applicable aliases, late imports, conditional imports/calls and rebound bindings do not establish framework identity.
- Test-only usage is retained as test-only evidence and does not promote production framework identity.
- SQLAlchemy evidence coexists with Django, FastAPI and Flask; multiple established frameworks produce Multi-Framework.
- Receiver names such as session.add(), session.commit() and db.query() do not establish SQLAlchemy because receiver construction and object identity are not proven.
- Legacy Base inheritance after a declarative_base() assignment is not resolved by the current facts. Annotation-only Mapped[T] declarations are not recognized because annotation expressions are not emitted as framework syntax facts.

### Boundaries

The analyzer consumes the execution-local worker artifact after semantic mapping. It adds no worker protocol fields, parser-specific shared DTOs, package resolution, database connections, target-project imports or runtime inspection. Framework-specific interpretation remains host-owned.
