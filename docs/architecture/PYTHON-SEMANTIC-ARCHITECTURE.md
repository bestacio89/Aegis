# Python Semantic Architecture — PY-3

**Status:** PY-3-A/B/C and PY-4-A/B/C/D are merged. PY-4-E SQLAlchemy semantics are implemented in PR #80.
**Decision record:** [PY-ADR-001](PYTHON-SEMANTIC-FOUNDATION-DECISION-RECORD.md)
**Foundation proof:** [PR #72 — CPython worker lifecycle](https://github.com/bestacio89/Aegis/pull/72)

This document records the approved boundaries, responsibilities, evidence rules and rejected alternatives. PY-3 declaration/import analysis is merged. PY-4-A adds framework-neutral syntax and declared package evidence; PY-4-B through PY-4-E implement the initial built-in framework analyzers.

## 1. End-to-end architecture

```mermaid
flowchart TD
    A["ProjectArchitectureContext"] --> B["PythonSemanticAnalysisOrchestrator"]
    B --> C["Host-controlled source discovery"]
    C --> D["Module and package ownership index"]
    D --> E["SemanticAnalysisRequest"]
    E --> F["PythonSemanticAnalysisAdapter"]
    F --> G["CPython worker client"]
    G --> H["Isolated one-shot CPython worker"]
    H --> I["AST + symtable + tokenize"]
    I --> J["Bounded provider-neutral language facts"]
    J --> F
    F --> K["Aegis-owned import and symbol resolver"]
    K --> L["SemanticAnalysisRun"]
    L --> M["SemanticAnalysisCoordinator"]
    M --> N["SemanticAnalysisPipeline"]
```

The host controls filesystem discovery, source ownership, process lifecycle and resolution. The worker receives source text and returns language facts. The worker is not an autonomous repository scanner and does not decide Aegis architecture semantics.

## 2. Trust and execution boundaries

```mermaid
flowchart LR
    subgraph Repository["Analyzed repository — untrusted input"]
        S["Python source files"]
        C["Declared project metadata"]
        X["Project scripts, hooks and modules"]
    end
    subgraph Host["Trusted Aegis host"]
        D["Static discovery and path validation"]
        R["Request budgets and source text"]
        P["Process supervision"]
        N["Semantic normalization and resolution"]
    end
    subgraph Worker["Trusted deployed analyzer"]
        W["CPython -I -S"]
        A["AST / symtable / tokenize"]
        O["Bounded JSON response"]
    end
    S --> D
    C --> D
    D --> R
    R --> P
    P --> W
    W --> A
    A --> O
    O --> N
    X -. "never execute / import" .-> P
```

The worker boundary is process isolation and lifecycle containment, not a complete OS sandbox. The primary safety invariant is that target-project code is never executed. Audit hooks are not treated as a sandbox.

## 3. PY-3 delivery sequence

```mermaid
flowchart TD
    A["PY-3-A: Project and module ownership"] --> G1{"Ownership and coverage tests pass?"}
    G1 -- "No" --> A
    G1 -- "Yes" --> B["PY-3-B: Declarations and import resolution"]
    B --> G2{"Resolution and ambiguity corpus passes?"}
    G2 -- "No" --> B
    G2 -- "Yes" --> C["PY-3-C: Production semantic adapter"]
    C --> G3{"Provider mapping and pipeline tests pass?"}
    G3 -- "No" --> C
    G3 -- "Yes" --> D["PY-3 complete; proceed to PY-4"]
```

### PY-3-A — Project and module ownership

- Deterministic enumeration of eligible Python source files.
- Module-owned source roots and workspace containment.
- Regular packages and namespace packages.
- Production, test and generated-source ownership.
- Explicit diagnostics for unreadable, missing, escaped or partially discovered scope.
- No import resolution or evaluator integration in this slice.

### PY-3-B — Declarations and import resolution

- AST and compiler-scope facts mapped to declaration ownership.
- Absolute and relative imports, aliases, package initializers, namespace packages and re-exports.
- Circular imports represented as graph edges, not treated as automatic failures.
- Multiple viable targets remain ambiguous; no first-match or filesystem-order selection.
- Dynamic imports and computed attributes remain observed/incomplete unless statically established.

### PY-3-C — Production semantic adapter

- Integrate the PY-2 worker through a host-side client.
- Map worker facts to existing provider-neutral semantic contracts.
- Resolve relationships in Aegis-owned host logic.
- Register through the existing coordinator and pipeline.
- Validate deterministic positive, negative, ambiguous and incomplete fixtures.

## 4. Evidence and resolution model

```mermaid
stateDiagram-v2
    [*] --> Unavailable
    Unavailable --> Declared: explicit source declaration
    Declared --> Observed: syntax/compiler fact emitted
    Observed --> Resolved: unique target + complete evidence
    Observed --> Ambiguous: multiple viable targets
    Observed --> Unavailable: required evidence missing
    Resolved --> [*]
    Ambiguous --> [*]
    Unavailable --> [*]
```

The diagram is conceptual: evidence observation and resolution are separate dimensions in the actual contracts. A fact can be observed while unresolved or ambiguous. Completeness is independent from confidence.

| State | Required interpretation |
|---|---|
| Declared | Explicit source or metadata declaration; target not necessarily known |
| Observed | A source construct was observed with provenance |
| Resolved | One unique, reachable target established from complete evidence |
| Ambiguous | Multiple viable targets; no selected target identity |
| Unavailable | Required evidence missing or unsupported |

Never convert incomplete discovery into a negative finding. Never treat a declared dependency as proof of installed package availability or runtime framework wiring.

## 5. Component responsibilities

| Component | Owns | Must not own |
|---|---|---|
| Python project orchestrator | Source discovery, module scope, request construction | Parser-specific facts or target execution |
| Python worker client | Process lifecycle, protocol, limits, cancellation | Project import resolution |
| CPython worker | AST, symbol tables, tokens, syntax facts | Repository crawling or architecture decisions |
| Python semantic adapter | Provider mapping and Aegis-owned semantic resolution | Shared-contract mutation or framework-specific evaluator policy |
| Framework analyzers (PY-4) | Framework-specific evidence enrichment | Language core contracts |
| Mediator/Repository integration (PY-5) | Pattern evidence over normalized relationships | Name-based heuristic claims |

## 6. Rejected and deferred alternatives

| Option | Decision | Reason |
|---|---|---|
| Pyright as semantic foundation | Rejected | Aegis owns evidence resolution and must not delegate semantic authority to a type checker |
| AST-only provider | Rejected | AST alone does not establish lexical scope or cross-module semantics |
| Import target project modules | Rejected | Executes arbitrary project code and makes results environment-dependent |
| Execute setup.py/build backends/package managers | Rejected | Untrusted code execution during static discovery |
| Let worker discover arbitrary repository paths | Rejected | Expands trust boundary and duplicates host ownership policy |
| Select first matching import candidate | Rejected | Creates nondeterministic false resolution |
| Embed CPython in the .NET host | Not selected | Native deployment/ABI coupling and shared process failure boundary |
| Framework-specific core contracts | Rejected | Pollutes provider-neutral semantic model |
| Public plugin API in PY-3 | Deferred | Premature compatibility, trust and lifecycle surface |
| Persistent worker pool | Deferred | Requires evidence for concurrency, memory bounds and state isolation |

## 7. Framework and pattern boundaries

The initial built-in framework scope is Django, FastAPI, Flask and SQLAlchemy, delivered in PY-4. PY-4-A supplies bounded syntax observations and module-owned package declarations. PY-4-B implements Django evidence and PY-4-C implements FastAPI evidence. Flask and SQLAlchemy are implemented in PY-4-D and PY-4-E respectively. Framework-specific analyzers enrich normalized evidence; they do not replace the language provider.

Mediator and Repository remain framework-neutral core patterns delivered in PY-5. Frameworks may strengthen evidence but are not prerequisites for identifying custom implementations.

## 8. Acceptance gates

- **PY-3-A:** stable module ownership, deterministic file ordering, path containment, source-set separation and explicit coverage diagnostics.
- **PY-3-B:** absolute/relative import resolution, aliases, re-exports, namespace packages, cycles, duplicate candidates and incomplete dependencies.
- **PY-3-C:** provider-neutral symbols/relationships, provenance, correct resolution states, coordinator registration and end-to-end corpus.
- **Cross-cutting:** no target execution; no false positives in negative fixtures; no false certainty in ambiguous fixtures; deterministic repeated output; existing C#/Java/Kotlin/TypeScript tests remain unchanged and green.

Performance thresholds are not selected from the PY-2 one-file probe. Representative repository measurements are required before thresholds are enforced.


## 9. PY-3-C production implementation record

**Implementation:** [PR #75](https://github.com/bestacio89/Aegis/pull/75)

### Host and worker lifecycle

- `PythonSemanticAnalysisOrchestrator` consumes the existing project context and `PythonModuleDiscovery` ownership scopes, then creates one semantic request per Python module.
- `PythonSemanticAnalysisAdapter` calls the internal `IPythonWorkerClient`; the production implementation is a one-shot `PythonWorkerClient`.
- The worker receives source text over stdin as protocol-v2 JSON. It uses CPython AST, compiler symbol tables and tokenization. It does not open source paths or import/execute repository code.
- The host uses absolute trusted interpreter/worker paths, `-I -S`, a restricted child environment, host-owned working directory, bounded streams, request timeout and process-tree termination. Requests are serialized; the client is asynchronously disposable.
- The worker script is copied into application output. WPF binds `PythonWorkerOptions.InterpreterPath` from `PythonWorker:InterpreterPath`; the default template deliberately does not choose an interpreter.

### Production/test import indexes

```mermaid
flowchart TD
    SCOPE["PythonModuleScope"] --> PROD["ProductionFiles"]
    SCOPE --> TEST["TestFiles"]
    SCOPE --> UNKNOWN["Unclassified / generated"]
    PROD --> PI["Production index"]
    PROD --> TI["Combined index"]
    TEST --> TI
    UNKNOWN --> COVERAGE["Coverage diagnostic / incomplete scope"]
    PI --> PIMP["Resolve production imports"]
    TI --> TIMP["Resolve test imports"]
    PIMP --> EVIDENCE["Normalized semantic relationships"]
    TIMP --> EVIDENCE
```

Production imports cannot resolve to test-only declarations. Test imports may resolve to production or test declarations. Unclassified ownership makes the relevant index incomplete; it is not silently assigned to production.

### Semantic mapping and evidence

| CPython fact | Aegis evidence |
|---|---|
| Module / regular or namespace package | Module / Package symbol |
| Class declaration | Class symbol |
| Function / async function | Method symbol with normalized declaration kind |
| Import / from-import | Imports relationship |
| Unique target with complete evidence | Resolved relationship with target symbol ID |
| Multiple viable targets | Ambiguous relationship without selected target ID |
| Missing or incomplete facts | Unresolved / unavailable evidence and partial run |
| Source location | Parser provenance; not part of stable identity |

The adapter retains production/test ownership, syntax diagnostics, parser completeness and deterministic IDs. It does not infer framework registrations, dynamic imports, runtime dispatch, call graphs or type graphs.

### Resource envelope and limitations

| Bound | Default |
|---|---:|
| Files per request | 10,000 |
| Source bytes per file | 8 MiB |
| Aggregate source bytes | 16 MiB |
| Request bytes | 16 MiB |
| Response bytes | 32 MiB |
| Standard error bytes | 64 KiB |
| Request timeout | 2 minutes |

These are explicit host/worker count, byte and time limits. PY-3-C does **not** claim a hard OS-level CPU or memory quota and does not constitute a complete sandbox. The safety invariant is that target-project code is never executed.

### Validation

The dedicated Python semantic workflow runs both the worker lifecycle harness and the real production client integration test on Windows/Linux with CPython 3.13/3.14. Adapter tests cover production/test resolution, unknown ownership, stable IDs under line shifts, worker configuration/path containment and DI registration. Existing WPF, non-WPF and architecture performance workflows remain required on the exact final PR head.

## 10. PY-4-A framework evidence foundation

**Implementation:** [PR #76](https://github.com/bestacio89/Aegis/pull/76)

### Framework-neutral syntax extraction

Protocol v3 adds bounded syntax observations for decorator applications, call expressions, attribute access and class base expressions. Facts retain source locations, lexical scope, bounded literal argument values and whether they occur inside a control-flow or context-managed block. Branch conditions are not evaluated.

The worker still performs syntax extraction only. It does not resolve framework identities, evaluate decorators, import target modules or infer runtime registration. Protocol-v1 and protocol-v2 response shapes and fact-budget behavior remain compatible.

### Dependency declarations

The host statically reads module-owned top-level requirements files matching requirements*.txt and PEP 621 dependency arrays in pyproject.toml. It records direct PyPI package declarations through the existing ArchitectureDependencyEvidence contract.

- Production, test and optional-extra scopes remain distinct.
- Test/dev/lint declarations are test-only; other optional groups remain optional.
- Declared constraints and manifest provenance are retained.
- No package resolution, installation, requirements include traversal or environment-marker evaluation occurs.
- Dependency declarations do not establish framework usage or activation.

### Transient syntax evidence lifecycle

```mermaid
flowchart TD
    W["Isolated CPython worker"] --> R["PythonWorkerAnalysisResult"]
    R --> A["Python semantic adapter"]
    A --> M["SemanticAnalysisRun"]
    A --> X["Python syntax artifact in execution context"]
    X --> F["Later Python framework analyzer"]
    E["Pipeline execution disposal"] --> C["Clear transient artifacts"]
```

The adapter registers the worker result only after successful semantic mapping. The artifact is keyed by normalized module path, is available only within the current SemanticAnalysisExecutionContext, and is cleared when that context is disposed. Raw Python worker records are not added to shared report DTOs or persisted report output.

### Dependency evidence parser limitations

The manifest reader is intentionally conservative and bounded. It recognizes the supported direct requirement forms and PEP 621 arrays; it does not implement a general TOML parser or full package resolver. Unsupported or dynamic declarations are not promoted into resolved dependency evidence. Inline TOML comments are excluded outside quoted strings, and optional-group classification uses complete delimiter-separated tokens.

### PY-4-A acceptance

- Protocol-v3 syntax facts are bounded by the existing per-file and aggregate fact budgets.
- Protocol-v1/v2 compatibility remains covered.
- Syntax facts survive the adapter boundary only as execution-local artifacts.
- Dependency declarations retain module ownership, scope, version constraints and provenance.
- Framework keyword scans no longer infer Python framework identity from arbitrary source text.
- No target project code, package manager, setup hook or application startup is executed.


## 11. PY-4-B Django framework semantics

Django recognition is a downstream Aegis analysis over execution-local Python worker artifacts. The worker remains framework-neutral and does not import, execute or resolve the target project.

A Django observation requires:
1. An exact, non-relative import from a supported Django API namespace.
2. A compatible call, decorator or class-base syntax fact.
3. Matching lexical scope and source order.
4. An unconditional import and unconditional syntax observation.
5. A complete worker fact set for the source file.
6. A unique import binding with no observed binding mutation in that scope.

Evidence records use parser provenance, exact source paths and line/column locations. Production and test source are classified independently. Test-only Django evidence is retained but does not alter production framework identity.

```mermaid
flowchart TD
    A["Python worker: imports + syntax + binding mutations"] --> B["Execution-local Python artifact"]
    B --> C["Django API import binding"]
    C --> D{"Unique, unconditional, not rebound?"}
    D -- No --> E["No framework conclusion"]
    D -- Yes --> F["Correlate call, decorator or class base"]
    F --> G{"Complete facts and production ownership?"}
    G -- No --> H["Test-only evidence or no promotion"]
    G -- Yes --> I["Django FrameworkEvidence"]
```

The initial scope covers URL routing, ORM model bases, class-based views, AppConfig, middleware, authentication decorators/mixins and admin model bases. Django REST Framework, dynamic registration, package installation and runtime behavior are excluded.


## 12. PY-4-C FastAPI framework evidence

FastAPI analysis runs after Python semantic mapping, consuming the execution-local syntax artifact alongside Django analysis. It correlates exact imported API names with complete, unconditional call facts in the same lexical scope.

```mermaid
flowchart TD
    A["Execution-local Python syntax artifact"] --> B["Exact import and alias index"]
    B --> C["Unconditional call facts"]
    C --> D{"Unique, prior, unmutated binding?"}
    D -- "No" --> E["No framework promotion"]
    D -- "Yes" --> F["Canonical FastAPI API"]
    F --> G["FrameworkEvidence + parser provenance"]
    G --> H["Production / test ownership"]
    H --> I["FastAPI or Multi-Framework"]
```

Supported evidence includes `FastAPI`, `APIRouter`, dependency/security helpers, HTTP exceptions, request parameter helpers and selected response constructors. Direct imports, aliases and module aliases are normalized to exact canonical API names.

The analyzer deliberately does not infer framework identity from `app.get()`, `router.get()` or `include_router()` receiver names. The current syntax provider does not establish that those receivers were constructed by FastAPI. This avoids turning a naming convention into semantic resolution.

Production and test evidence remain separate. Test-only calls retain test-only provenance and do not promote production framework identity. FastAPI and Django evidence coexist and produce `Multi-Framework` when both are established. Dependency declarations and unused imports remain declarations/observations, not framework identity.

 
## 13. PY-4-D Flask framework evidence

Flask analysis runs after Python semantic mapping and the existing Django/FastAPI analyzers, consuming the same execution-local syntax artifact. It correlates exact imported Flask API names with complete, unconditional call, class-base or supported decorator facts in the same lexical scope.

Supported evidence includes application and Blueprint construction, selected response/rendering/URL/file helpers, abort/flash helpers, and the imported `flask.views.MethodView` base. Direct imports, aliases and module aliases are normalized to canonical API names.

The analyzer requires a unique, prior, unconditional, unmutated import binding and complete source facts. Production and test ownership remain separate; test-only evidence is retained without promoting production framework identity. Flask coexists with Django and FastAPI and yields `Multi-Framework` when multiple frameworks are established.

The analyzer does not infer Flask from `app.route()`, `blueprint.route()`, `app.add_url_rule()`, request/session proxy names, extension packages, dynamic registration or runtime application wiring. Receiver construction and object identity are not established by the current worker facts. Package declarations and unused imports do not establish framework identity.

No worker protocol, shared report contract, package resolution or target-project execution changes are introduced.


## 14. PY-4-E SQLAlchemy framework evidence

**Implementation:** [PR #80 — Add conservative SQLAlchemy framework semantics](https://github.com/bestacio89/Aegis/pull/80)

SQLAlchemy analysis runs after Python semantic mapping and the Django, FastAPI and Flask analyzers. It consumes the same execution-local CPython syntax artifact and maps exact imported ORM/Core APIs to existing persistence framework evidence.

Supported observations include create_engine, select, text, Table, Column, ForeignKey, declarative_base, DeclarativeBase, mapped_column, relationship, sessionmaker, Session, scoped_session, registry, selected ORM property helpers and eager-loading helpers. Direct imports, aliases and module aliases are normalized to canonical API names.

Import bindings are applicable to their lexical scope and descendant scopes. This permits a module-level SQLAlchemy import to support a class-body mapped_column() or relationship() call while retaining conservative binding checks. Duplicate applicable bindings, conditional or late imports, and observed rebinding in an applicable scope are not promoted.

Production and test ownership remain separate. Test-only evidence is retained without promoting production framework identity. SQLAlchemy coexists with Django, FastAPI and Flask and yields Multi-Framework when multiple frameworks are established.

The analyzer does not infer SQLAlchemy from dependency declarations, unused imports, familiar receiver calls such as session.add() or session.commit(), or unresolved legacy declarative base names. Annotation-only Mapped[T] declarations were not recognized by the PY-4-E implementation. PY-5-A now exposes declaration-correlated annotation syntax, but SQLAlchemy-specific interpretation and resolution of those annotations remains outside PY-5-A and must not be inferred until a later checkpoint explicitly implements it. It does not connect to databases, import target modules, inspect runtime sessions or claim persistence behavior.

No worker protocol fields, shared report DTOs, package resolution or target-project execution are introduced.


## 15. PY-5-A structured semantic evidence

**Implementation checkpoint:** PY-5-A — Python worker protocol v4 and architecture documentation.

PY-5-A extends the isolated CPython syntax-fact protocol without moving semantic resolution or architecture classification into the worker. Protocol versions 1–3 retain their prior response shapes and capabilities. The host requests protocol v4 for production Python analysis.

Protocol v4 adds the following bounded observations:

| Fact | Captured information | Architectural use |
|---|---|---|
| `parameter` | Owning declaration identity, parameter name/kind, annotation expression, default presence and source location | Establish handler signatures and constructor dependency declarations |
| `returnAnnotation` | Owning declaration identity and return annotation expression | Correlate declared return contracts |
| `decorator` association | Decorated declaration identity and declaration kind | Correlate decorator syntax to the declaration it decorates |
| `callArgument` | Parent callee, positional/starred/keyword/keyword-expansion kind, keyword name and parent call location | Preserve complete call-site argument structure |
| `assignment` | Target expression, value expression, syntactic operator and source location | Support later host-side binding and dependency analysis |

All observations retain lexical scope, conditionality and source spans. The existing per-file and per-request fact budgets apply to the additional observations. Reaching a budget continues to mark the relevant file/run incomplete; the worker does not silently truncate facts and report completeness.

The worker remains a syntax extractor. It does not import target modules, execute expressions, resolve annotations, infer receiver types, select call targets, prove Protocol conformance, interpret dependency-injection registrations, or classify Mediator/Repository patterns. In particular, assignment facts are not resolved bindings; call arguments are not resolved message relationships; and parameter annotations are not resolved type identities.

The host adapter owns all subsequent resolution and promotion decisions. Existing provider-neutral semantic models remain the destination contract. No shared semantic DTO, report schema, evaluator behavior, or non-Python provider changes are part of PY-5-A.

The next checkpoints consume this evidence separately: PY-5-B correlates message/handler/dispatcher declarations and call sites; PY-5-C correlates repository contracts, implementations, persistence dependencies and consumers. Both must retain declared, observed, resolved, ambiguous and incomplete states rather than promoting names or syntax resemblance.

## 16. PY-5-B Python type binding and Mediator contract correlation

**Implementation checkpoint:** PY-5-B — declaration-correlated class inheritance and Python Mediator contract indexing.

### Python type binding

Protocol-v4 classBase facts carry the owning declaration identity and declaration kind. The host-side PythonInheritanceResolver consumes those facts after the existing module/import resolver has produced its project-owned resolutions.

- Local class bases are bound through lexical scope, preferring the nearest enclosing scope and then module scope.
- from-import bindings preserve the imported name and alias; module aliases are followed only when the target module and member declaration are unique.
- Generic base expressions are parsed structurally. A relationship is promoted only when its base and every represented type argument have unique identities.
- Resolved bases emit the shared Inherits relationship and SemanticTypeIdentity. Type identities include the owning module plus lexical declaration identity; Python inheritance is not rewritten as Implements.
- Static imports must be unconditional, applicable to the owning class's lexical scope, and earlier than the class header. Local declarations must also precede the class header. Worker binding-mutation facts are checked for shadowing, including assignments, parameters, loop/with targets, deletes, exception bindings and pattern captures. Function-local imports that shadow an outer module binding are also considered even when they appear after the class header. Unsupported expressions, duplicate declarations, conflicting imports, incomplete imports and unresolved generic arguments remain unresolved or ambiguous. A protocol-v4 class-base fact that cannot be correlated to one owning declaration affects run coverage; protocol-v3 facts without owner identity remain syntax-only for compatibility.

### External package provenance gate

An external from-import base is eligible only when all of the following hold:

1. Exactly one static import binding in the source file matches the base expression, including its alias.
2. The import resolver has conclusively established that the imported module is not a project-owned module; incomplete module discovery is not accepted as external proof.
3. A matching direct PyPI package declaration exists for the same Python module owner.
4. Production source uses a production dependency declaration. Test source may use production or test declarations; optional extras are not treated as production dependencies.
5. The normalized top-level import module and normalized distribution name match exactly.

The implementation uses PEP 503 normalization (lowercase and collapse runs of hyphen, underscore and period to one hyphen) for exact distribution-name comparison. It does not guess import-module/distribution-name mappings such as PIL to Pillow. Such cases remain unresolved until explicit mapping evidence exists. A manifest declaration proves package intent only; it does not prove installation, version resolution or runtime availability. No package is installed and no target code is imported or executed.

### Mediator contract correlation

PythonMediatorContractIndexBuilder is separate from the C# MediatorContractIndexBuilder. It consumes resolved Inherits relationships and their structural type identities, then matches exact Language == Python, fully qualified contract name and generic arity policy entries.

- Message, handler, dispatcher and pipeline roles are correlated only when exactly one policy definition matches.
- A configured handled-message generic argument is projected only when that argument is itself resolved. The index retains its full SemanticTypeIdentity, including nested generic arguments, alongside the legacy display-name projection.
- Conflicting policy definitions remain explicit ambiguity.
- Local project contracts can be matched through resolved local inheritance; external contracts can enter the graph only through the package provenance gate above.
- Python dispatch-call and registration correlation remain intentionally unavailable. Arbitrary send(), dispatch() or handle() calls are not promoted.
- The existing C# constructed-contract parser and C# call-correlation path remain unchanged. Mixed C#/Python projects combine their separate indexes without sharing provider-specific parsing.

### PY-5-B acceptance

- Tests cover local inheritance, project-owned from-import aliases, module aliases to nested class declarations, module-qualified generic arguments, external alias binding, missing and mismatched PyPI provenance, lexical-scope/source-order and binding-mutation rejection, exact Python policy matching, local contracts, C# policy exclusion, conflicting policy definitions, nested generic message identities and incomplete inheritance.
- External type binding requires unique static import evidence plus exact direct PyPI provenance and respects production/test ownership.
- Mediator policy matching is exact and language-qualified; C# definitions cannot match Python evidence.
- No runtime dispatch, handler registration, package installation, target execution or dynamic introspection is inferred.
- Existing C#/Java/Kotlin/TypeScript behavior and quality/performance gates remain required on the final PR head.


## 17. PY-5-C Python repository pattern semantics

Python repository analysis consumes the shared semantic model and the explicit `DesignPatternPolicy.PythonRepositoryContracts` catalog. Names such as `Repository`, `IRepository` or `Protocol` do not independently establish a repository contract.

### Contract and implementation classification

A repository implementation match requires:
- A Python semantic run with resolved evidence.
- A resolved `Inherits` relationship with unique source and target symbols.
- A resolved named target type identity, including recursively resolved generic arguments.
- Exact fully qualified contract identity and generic arity.
- Exactly one matching configured contract definition.
- A project-owned Python implementation symbol.

Duplicate policy definitions remain explicit ambiguity. Unresolved inheritance, duplicate symbol identities and unresolved nested generic arguments make the index incomplete. External contract declarations are not classified as project implementations. Structural Protocol conformance is not inferred from syntax resemblance.

### Consumer dependency evidence

The Python adapter correlates constructor parameter annotations from `__init__` declarations to class symbols and configured repository contracts. It reuses existing module ownership, lexical scope, import binding, shadowing and type-identity resolution.

Resolved dependencies are emitted as shared `UsesAnnotation` relationships. Only a uniquely resolved annotation matching one configured repository contract enters the consumer index. Unsupported or unresolved annotations remain unresolved evidence and reduce index completeness.

This establishes a declared static dependency only. It does not establish that the dependency is registered in a container, that a constructor is invoked, or that a particular implementation is selected at runtime. Arbitrary function parameters and method names are not promoted to repository consumers.

### Persistence API evidence

The evaluator projects Python data-access observations from the existing `DataAccessEvidenceRegistry`, restricted to read/write operations. It preserves provider, technology, source location and resolution status. These observations are reported independently from repository implementation matches: they are not attributed to a repository class unless a separate ownership correlation can establish that relationship.

Partially resolved, dynamic, unresolved and unsupported persistence observations remain distinguishable from resolved operations. Imports, package metadata and method names alone do not prove persistence access.

### Evaluator reporting and evidence limits

`RepositoryPatternEvaluator` now emits additive semantic facts for configured repository implementations, declared consumers and Python persistence operations. Its pre-existing lexical candidate aggregates retain their original denominator; semantic facts do not inflate repository-candidate compliance calculations.

The project summary exposes implementation, consumer, ambiguity, persistence-operation and semantic-index completeness metrics. The evaluator explicitly reports that dependency injection and runtime selection are not established by these observations. Existing C#/Java/TypeScript lexical evaluation and the C# semantic path remain unchanged.

### PY-5-C acceptance

- Exact configured contract identity and generic arity determine implementation and consumer matches.
- Constructor annotations must resolve through existing Python semantic binding and ownership evidence.
- Duplicate policy matches and unresolved relationships remain visible as ambiguity or incomplete evidence.
- Python read/write data-access observations retain their source provenance and resolution state.
- Evaluator aggregates keep lexical repository candidates separate from additional semantic facts.
- No structural Protocol conformance, DI registration, runtime construction, implementation selection, or execution of target code is inferred.
- Existing C#/Java/Kotlin/TypeScript behavior and quality/performance gates remain required on the final PR head.
