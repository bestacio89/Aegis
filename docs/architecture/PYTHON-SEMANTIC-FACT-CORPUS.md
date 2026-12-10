# Python Semantic Fact Corpus Specification

**Status:** Designed in PY-1-C; executable provider fixtures are deferred to the Python semantic adapter checkpoints.  
**Decision record:** PY-ADR-001 (PYTHON-SEMANTIC-FOUNDATION-DECISION-RECORD.md)

## 1. Purpose and boundaries

This document defines a provider-independent acceptance corpus for Python semantic analysis. It specifies source scenarios and the semantic facts Aegis must emit; it does not prescribe CPython AST traversal, worker protocol DTOs, parser implementation, or framework-specific adapter internals.

The corpus prevents three classes of governance error:

- **False positives:** names or syntax resemblance are promoted into architectural relationships without supporting evidence.
- **False certainty:** multiple viable targets are collapsed into one resolved target.
- **False negatives:** missing source, dependencies, stubs, or unsupported syntax are interpreted as proof that a declaration or relationship does not exist.

Each fixture must have deterministic source inputs, expected normalized symbols and relationships, expected evidence/provenance, and an explicit completeness outcome. Fixtures must not execute target-project code.

## 2. Fixture contract

Every executable fixture must define:

| Field | Requirement |
|---|---|
| Fixture ID | Stable, unique identifier grouped by capability |
| Source layout | Exact package/module files and configured source roots |
| Declared inputs | Relevant manifests, dependency declarations, stubs, and configuration files |
| Expected symbols | Semantic kind, declaration role, qualified identity, owner and source location |
| Expected relationships | Relationship kind, source identity, target identity or unresolved target description |
| Resolution | NotApplicable, Resolved, PartiallyResolved, Unresolved, or Ambiguous |
| Evidence | Provenance source, analyzer identity, file and source span where available |
| Completeness | Complete, partial, unsupported, or failed analysis outcome with diagnostics |
| Forbidden conclusions | Explicit statements the analyzer must not infer from the fixture |

Provider-specific IDs may differ only where the contract explicitly allows opaque identities. Semantic expectations and ordering must remain deterministic.

## 3. Resolution and evidence invariants

1. **Resolved** requires one unique, reachable target supported by complete relevant evidence.
2. **Ambiguous** requires at least two viable candidates and no selected TargetSymbolId. Candidate context is retained in the existing unresolved-target description until a concrete shared-contract need justifies a richer model.
3. **Unresolved** means no target was established; it must not be used to conceal known competing candidates.
4. **PartiallyResolved** represents a relationship whose target or required structure is only partly established.
5. **NotApplicable** is reserved for relationships for which target resolution does not apply.
6. Provider symbol-ID duplication that makes an endpoint occurrence ambiguous is distinct from semantic candidate ambiguity.
7. An observed call/import/decorator is not automatically a resolved relationship.
8. Declared dependency presence does not establish installed package resolution, framework wiring, route reachability, or runtime execution.
9. Completeness is independent from confidence. Missing inputs must propagate an incomplete scope.
10. A class name such as OrderRepository, Mediator, or Handler is never sufficient by itself to establish an architectural pattern.

## 4. Capability fixture matrix

### 4.1 Modules and imports

| Fixture | Source scenario | Required semantic result | Negative/boundary assertion |
|---|---|---|---|
| MOD-001 | Regular package with nested modules and package initializer | Correct package/module ownership | File names alone do not create package ownership |
| MOD-002 | Namespace package spanning two source roots | Both roots represented under the same namespace package | Do not invent a package initializer |
| MOD-003 | Same module name in two configured roots | Ambiguous module candidate where precedence cannot be established | Never choose by filesystem enumeration order |
| IMP-001 | Absolute import with a unique in-scope target | Resolved Imports relationship | External dependency declaration alone is not a source-module target |
| IMP-002 | Relative import across nested packages | Resolved target using package context | Do not resolve relative syntax without a known package owner |
| IMP-003 | Aliased import and imported-name use | Alias binding and target identity retained | Alias spelling is not a new declaration target |
| IMP-004 | Re-export through package initializer | Export and import chain retained | Do not infer export from an unrelated same-name declaration |
| IMP-005 | Circular module imports | Both modules and import edges retained | Cycles do not imply failed resolution when targets are unique |
| IMP-006 | Conflicting re-exports from multiple modules | Ambiguous target with candidate context | Do not select the first export encountered |
| IMP-007 | Missing imported module or source root | Unresolved relationship and partial completeness | Missing module is not proof that the import is unused |

### 4.2 Declarations and lexical ownership

| Fixture | Source scenario | Required semantic result | Negative/boundary assertion |
|---|---|---|---|
| DEC-001 | Classes, functions, async functions and nested declarations | Correct declaration roles and containing-symbol identity | Nested functions are not module-level declarations |
| DEC-002 | Instance, class and static methods | Distinct method ownership and declaration metadata | Same method name on unrelated classes does not unify identity |
| DEC-003 | Properties, getters/setters and descriptors | Property/accessor facts with source provenance | Do not claim runtime descriptor behavior from syntax alone |
| DEC-004 | Parameters, local variables and closures | Lexical scope and containing declaration | Local identifiers are not module exports |
| DEC-005 | Type aliases and generic declarations | TypeAlias and type-parameter identities | Alias spelling is not proof of runtime type identity |
| DEC-006 | Decorator stack and decorator factory | Decorator-use relationships with source order/provenance | Do not claim wrapper identity or runtime replacement |
| DEC-007 | Forward/string annotations and Any | Declared annotation evidence with conservative resolution | Annotation text is not proof of runtime values |

### 4.3 Type relationships and calls

| Fixture | Source scenario | Required semantic result | Negative/boundary assertion |
|---|---|---|---|
| TYP-001 | Explicit class inheritance | Resolved Inherits relationship | Same base-name text without a unique target remains unresolved/ambiguous |
| TYP-002 | Explicit ABC implementation | Explicit inheritance/implementation evidence | Do not infer concrete implementation from a class name |
| TYP-003 | Explicit Protocol inheritance | Protocol relationship with declared provenance | Do not infer structural conformance without member/signature evidence |
| TYP-004 | Generic base and parameterized annotations | Canonical structural type identity where supported | Unsupported type expressions remain incomplete, not flattened into false equality |
| TYP-005 | Missing or incomplete stub | Declared annotation plus incomplete resolution | Do not treat absent stub members as absent runtime members |
| CALL-001 | Constructor call with unique class target | Resolved Calls relationship to constructor/type target | Same-name class in unreachable module is not a candidate |
| CALL-002 | Instance method call with resolved receiver | Resolved call and receiver type identity | Method name alone cannot identify the target |
| CALL-003 | Class/static method call | Correct method ownership and call-site provenance | Do not conflate class and instance receiver semantics |
| CALL-004 | Receiver type unavailable | Observed call with unresolved target | Do not infer receiver from variable naming |
| CALL-005 | Multiple viable receiver/target candidates | Ambiguous relationship, no selected target | Never choose by source order or confidence heuristic |
| CALL-006 | Dynamic getattr with computed member name | Observation and explicit incomplete/unsupported result | Do not synthesize a resolved member edge |

### 4.4 Dynamic and incomplete behavior

| Fixture | Source scenario | Required semantic result | Negative/boundary assertion |
|---|---|---|---|
| DYN-001 | importlib.import_module with computed name | Dynamic loading observation; target unresolved | Do not execute import or claim target |
| DYN-002 | __import__ with constant name | Statically declared dynamic import; resolution only under explicit safe static policy | Never invoke runtime import machinery |
| DYN-003 | exec/eval | Dynamic behavior observation and incomplete affected scope | Do not parse/execute generated code as project declarations |
| DYN-004 | Monkey-patching module/class members | Mutation observation; affected member identity uncertain | Do not treat original declaration as the only runtime target |
| DYN-005 | Metaclass-generated declarations | Explicit metaclass use; generated members unsupported unless statically declared | Do not invent synthesized members |
| DYN-006 | Runtime descriptors or __getattr__ | Conservative member-resolution state | Do not assume ordinary attribute lookup |
| INC-001 | Syntax error in one module | Other modules may remain analyzable; run marked partial | Do not mark the entire project complete |
| INC-002 | Missing source root or dependency | Affected scope incomplete | Do not turn unavailable evidence into a negative finding |
| INC-003 | Unsupported Python syntax version | Unsupported/failed scope with diagnostic | Do not silently parse under a different grammar |
| INC-004 | Partial source discovery | Explicit coverage gap | Absence outside discovered roots is unknown |

### 4.5 Framework and architectural-pattern fixtures

Each framework fixture family must include positive, negative, ambiguous and incomplete variants. Dependency detection alone is not framework semantic support.

| Fixture family | Positive evidence | Required boundary |
|---|---|---|
| DJANGO | Model declarations/relations, URLconf, views, middleware and app configuration | No app registry initialization, project imports, or inferred route reachability |
| FASTAPI | Path-operation decorators, router inclusion, dependencies and request/response models | No assumption that a declared router is included or reachable unless the inclusion chain resolves |
| FLASK | Route decorators, blueprints, registration and view ownership | No runtime application factory execution |
| SQLALCHEMY | Declarative mappings, mapped columns, ORM relationships, sessions and persistence calls | No database connection, model import, or inferred persistence from dependency presence |
| MED-001 | Custom request/handler contracts, explicit handler-to-contract relationships, registration and dispatch | Names like Handler or Mediator alone are insufficient |
| MED-002 | Framework-backed mediator registration and dispatch with resolved targets | Framework dependency presence alone is insufficient |
| REP-001 | Custom ABC/Protocol repository contract and concrete implementation | Repository naming alone is insufficient |
| REP-002 | Repository implementation with explicit persistence dependency and consumer relationship | ORM package presence alone is insufficient |
| REP-003 | Multiple repository implementations or unresolved registration | Ambiguous/incomplete result; no arbitrary implementation selection |

## 5. Security and process fixtures

The worker validation suite must include non-executing source inputs designed to detect unsafe behavior:

- A module with import-time file, process, and network side effects; no side effect may occur.
- Hostile .pth, sitecustomize.py, usercustomize.py, PYTHONPATH, PYTHONHOME and PYTHONSTARTUP inputs; none may influence the host-controlled worker.
- Symlink and path traversal attempts outside declared source roots.
- Oversized files, deeply nested syntax, excessive file counts and oversized protocol messages.
- Worker timeout, cancellation, process-tree termination, crash, malformed JSON and unexpected standard output.
- Repeated identical requests to verify deterministic output and absence of cross-request mutable state.

These are acceptance scenarios for the worker/lifecycle checkpoint, not claims that process isolation or sandbox controls are already implemented.

## 6. Cross-language contract compatibility

The shared semantic contract change must preserve existing numeric values and serialized meaning for NotApplicable = 0, Resolved = 1, PartiallyResolved = 2, and Unresolved = 3. Ambiguous = 4 is appended. Existing C#, Java, Kotlin and TypeScript providers must not change behavior as a side effect of this contract extension.

All providers must retain the distinction between semantic target ambiguity and normalization endpoint ambiguity. The latter occurs when a provider ID maps to multiple symbol occurrences; the former occurs when a resolver identifies multiple viable semantic targets. Neither condition permits selection of an arbitrary target.

## 7. Implementation sequencing

- **PY-1-C:** This specification and the shared Ambiguous resolution state are the design/contract baseline.
- **PY-2:** Prove the host-managed CPython worker lifecycle and security boundary.
- **PY-3:** Implement module/import ownership and semantic facts, then turn the applicable module, import, declaration, type and call matrix into executable fixtures.
- **PY-4:** Add framework fixture families for Django, FastAPI, Flask and SQLAlchemy.
- **PY-5-A:** Extend the worker fact corpus with declaration-correlated parameters/annotations/decorators, structured call arguments and assignment observations. Execute positive, negative, conditional and fact-budget fixtures while preserving protocol v1–v3 compatibility.
- **PY-5-B:** Integrate Mediator semantics against positive, negative, ambiguous and incomplete fixtures.
- **PY-5-C:** Integrate Repository semantics against positive, negative, ambiguous and incomplete fixtures.
- **PY-6:** Run security, determinism, performance and cross-language regression acceptance on the exact final PR head.

No fixture family is considered complete until its positive, negative, ambiguous and incomplete boundaries are executable and passing.
