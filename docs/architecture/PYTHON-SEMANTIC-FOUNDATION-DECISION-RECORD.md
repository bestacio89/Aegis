# PY-ADR-001 — Python first-class semantic analysis foundation

- **Status:** Accepted direction; implementation architecture gated by worker validation
- **Decision date:** 2026-12-03
- **Baseline:** `develop` at `040575f29d1ba9c27789e88a8575c5dbd071ad5c`
- **Scope:** Python language semantics, framework intelligence, evidence normalization and future extension boundaries
- **Related record:** [Architecture diagrams and decision records](ARCHITECTURE-DIAGRAMS-AND-DECISION-RECORDS.md)
- **Supersedes:** None

## 1. Context

Aegis recognizes `.py`, `setup.py`, `pyproject.toml` and `requirements.txt`; classifies Python build ownership as Pip or Poetry; discovers Python modules; and has Python-specific naming policy and specialized evaluator declarations. Existing dependency/framework discovery includes requirements-based FastAPI and Streamlit role detection. It does not currently have a general Python semantic adapter, worker, semantic project orchestrator or Python semantic CI workflow. The baseline repository contains no `.py` source or semantic fixture files.

The current architecture atlas correctly describes Python as discovery plus specialized evaluators, not as a language with semantic parity. That distinction remains in force until the Python provider is implemented and validated.

The approved strategic direction is to make Python a first-class language provider with the same evidence discipline as C#, Java, Kotlin and TypeScript. Python must not be reduced to AST-only inspection, and it must not rely on Pyright as its foundational semantic engine.

The language foundation must support Aegis-owned architectural reasoning across custom Python code and common framework patterns. Framework support is part of the built-in capability, not a prerequisite third-party plugin.

## 2. Decision

### 2.1 Accepted architectural direction

1. **CPython is the language-runtime foundation.** Use the official CPython implementation and its native language services as the authoritative source for Python grammar, parsing and compiler scope semantics.
2. **Aegis owns cross-file semantic resolution.** CPython supplies language-level parsing and compiler facts; Aegis resolves project/module ownership, imports, declarations, references, types, inheritance, call sites and architectural relationships into its shared semantic model.
3. **Python publishes only provider-neutral evidence.** CPython AST, symbol-table and runtime-specific objects remain inside the Python provider boundary. No Python-specific parser/runtime types cross into shared contracts or evaluators.
4. **Built-in framework analysis is required.** Framework analyzers enrich the common semantic model. They do not replace the language provider or create framework-specific evaluator forks.
5. **Advanced analysis plugins are a later extension.** The first implementation uses Aegis-owned built-in analyzers. A public or third-party plugin contract is not part of the initial Python foundation.
6. **Static analysis never executes target-project code.** Project modules, build backends, setup scripts, package hooks, application startup and framework registration code are never imported or executed during discovery or semantic analysis.
7. **Incomplete and dynamic evidence remains incomplete.** Ambiguity, unresolved imports, dynamic dispatch, monkey-patching and runtime-generated declarations are explicit outcomes. They are never promoted to resolved facts or clean compliance.

### 2.2 Recommended execution boundary — pending implementation proof

The recommended design is a **host-managed, isolated, one-shot CPython worker process per semantic module request**, using a host-deployed trusted analyzer entry point and a bounded JSON request/response protocol.

This is a target recommendation, not an implemented fact. The first worker spike must validate packaging, supported CPython versions, process startup cost, throughput, cancellation, process-tree termination, resource limits and cross-platform behavior before the implementation contract is frozen.

The worker must be launched from an absolute host-controlled interpreter path. It must not select an interpreter, worker script, environment variables or executable from the analyzed repository. The launch environment should be allow-listed and isolated from project Python configuration; isolated interpreter options such as `-I` and `-S` should be evaluated for the packaged worker.

A one-shot process is preferred initially because it gives each module request a fresh interpreter state and a simple failure boundary. A persistent worker or process pool is deferred until measurements demonstrate a material benefit and state isolation can be proven.

Embedding CPython inside the Aegis .NET process is not selected for the initial design. It increases native deployment and ABI coupling, makes interpreter lifecycle part of the host process, and weakens the failure boundary relative to the existing worker-based language providers. Reconsider embedding only if a measured requirement justifies those costs.

## 3. CPython capabilities and semantic limits

### 3.1 Native capabilities to use

The initial provider should use CPython's standard language services:

- `ast` for grammar-aware parsing, declaration/expression structure, decorators, annotations, imports, calls, class/function definitions, control flow and source locations.
- `symtable` for compiler-generated lexical scope and identifier classification. It complements AST traversal; it does not provide whole-project symbol resolution.
- `tokenize` where token-level distinctions or precise source spans are required.
- The parser/compiler interfaces in non-executing modes only. AST parsing and symbol-table generation must not execute a target module or invoke its imports.
- Standard-library metadata and syntax support only from the host-deployed CPython runtime. Do not import target packages to discover their behavior.

CPython is a complete language runtime, but it is not a whole-project static type checker. Parsing establishes syntax structure; symbol tables establish lexical scope facts. Neither alone resolves cross-module names, infers arbitrary types, proves dynamic dispatch, or establishes runtime call reachability. Aegis must implement those bounded project-level analyses itself.

### 3.2 Static facts Aegis must resolve

The Aegis-owned semantic layer must model:

- Workspace, module, package and source-root ownership.
- Absolute and relative imports, package initializers, namespace packages, aliases, re-exports and circular references.
- Class, Protocol, ABC, function, method, property, decorator, descriptor and module-level declarations.
- Containing declaration identity, lexical scope and member ownership.
- Type annotations, generic parameters, inheritance and explicit protocol/base relationships.
- Constructor calls, method calls, receiver types and call-site occurrences.
- Registration/composition-root declarations where their target types can be resolved.
- Source locations, provider identity, evidence provenance, resolution outcome and completeness.
- Production/test/generated-source separation.

Import resolution must be a static Aegis operation over discovered roots and declared dependency metadata. It must not invoke Python's runtime import machinery against project modules, execute `.pth` files, load custom import hooks, or trust arbitrary `sys.path` mutations.

The resolver must distinguish package declarations from resolved import targets. Lockfiles can establish resolved package versions when their format and scope are understood; dependency ranges in manifests establish declarations, not installed or resolved environments.

### 3.3 Explicit dynamic-language boundaries

The following must not be presented as statically resolved without independent, complete evidence:

- Dynamic imports, `__import__`, `importlib.import_module` with computed names and runtime import hooks.
- `eval`, `exec`, dynamically generated classes/functions and metaclass-driven declaration synthesis.
- Monkey-patching, descriptor behavior that changes member identity, dynamic `__getattr__`/`__getattribute__`, and runtime mutation of class/module namespaces.
- Computed `getattr`/attribute access where the receiver or member cannot be resolved.
- Decorator wrappers that obscure the original declaration or replace its callable identity.
- Runtime dependency-container contents and runtime dispatch targets.
- Type behavior dependent on unexecuted plugin loading, environment variables or runtime configuration.

The provider may emit a statically established declaration or call-site observation while marking its target or behavior unresolved. It must not infer that a runtime operation succeeds merely because its syntax parses.

Type annotations are declared evidence, not proof of runtime values. Forward references, string annotations, `Any`, incomplete stubs and conflicting declarations must preserve their actual resolution state. Explicit inheritance from a Protocol/ABC is stronger evidence than an inferred structural match; structural compatibility must not be claimed unless the required members and compatible signatures can be established.

## 4. Framework strategy

Framework analysis is a built-in part of Python first-class support. Framework-specific facts are extracted from syntax and declared dependency metadata, then normalized into Aegis-owned contracts. Framework detection must not import or initialize the framework or the target application.

### 4.1 Initial built-in coverage

| Framework | Initial architectural evidence |
|---|---|
| Django | Model declarations and relationships, URLconf patterns, function/class-based views, middleware declarations, app/configuration references and ORM access patterns |
| FastAPI | Path-operation decorators, router declarations and inclusion, dependency declarations, request/response models and statically identifiable endpoint call relationships |
| Flask | Route decorators, application/blueprint ownership, blueprint registration and view relationships |
| SQLAlchemy | Declarative mappings, mapped columns, ORM relationships, session/sessionmaker usage, persistence calls and repository-to-persistence dependencies |

The four frameworks above are the initial coverage set, not a claim of exhaustive support. Framework versions and API variants must be tracked by fixtures and compatibility tests. A detected dependency is framework declaration evidence; it does not prove that a given application component is wired or reachable at runtime.

### 4.2 Additional candidates

Starlette, Pydantic and Celery are candidates for subsequent built-in coverage. Their inclusion and order must be justified by observed repository demand and a bounded capability proposal. They are not prerequisites for the initial four-framework gate.

### 4.3 Framework-neutral core patterns

Mediator and Repository analysis must work for custom Python code independently of framework detection.

**Mediator evidence** includes request/command/event contracts, handler declarations, explicit handler-to-contract relationships, registration call sites, dispatch invocations, receiver/member identity and consumer relationships.

**Repository evidence** includes abstract repository contracts, ABC/Protocol declarations, concrete implementations, ownership, persistence dependencies, registration evidence and consumer relationships.

A framework may add stronger evidence—for example, an ORM persistence operation or a framework registration—but it must not be required for the core pattern to exist. Names such as `*Repository`, `*Handler` or `*Mediator` are not sufficient proof.

## 5. Shared Aegis contracts and boundaries

The provider should reuse existing shared contracts before proposing new ones:

- `ISemanticAnalysisAdapter` and `ISemanticAnalysisProjectAnalyzer` for language/provider and project orchestration boundaries.
- `SemanticAnalysisRequest`, `SemanticAnalysisCoordinator` and `SemanticAnalysisPipeline` for scoped requests, provider selection and deterministic orchestration.
- `SemanticAnalysisRun` for engine identity/version, exercised capabilities, diagnostics, symbols, relationships, registrations and integration observations.
- `SemanticSymbol`, `SemanticRelationship` and `SemanticTypeIdentity` for normalized declarations, relationships and structural type identity.
- `SemanticSymbolIndex` and `SemanticRelationshipEvidenceRegistry` for occurrence-preserving indexing and provenance.
- Existing relationship kinds include imports, exports, inheritance, implementation, calls, references, registration, dynamic loading and member-level implementation.

PY-1-C completed the field-by-field capability mapping against the Python semantic fact corpus specification in PYTHON-SEMANTIC-FACT-CORPUS.md. The existing contracts represent the required declarations, ownership, imports/exports, calls, annotations, receiver identities, provenance and completeness. One concrete gap was identified: SemanticResolutionStatus had no relationship-level Ambiguous value. Endpoint ambiguity in SemanticRelationshipNormalizationRegistry is a separate condition and cannot represent multiple semantically viable targets selected by a provider resolver.

The approved minimal correction appends SemanticResolutionStatus.Ambiguous = 4, preserving the numeric values of NotApplicable, Resolved, PartiallyResolved and Unresolved. The relationship retains candidate context in its existing unresolved-target description and has no selected TargetSymbolId. The evidence and normalization registries preserve the status; they do not choose candidates or promote ambiguity to resolution. No new candidate-list DTO, Python-specific enum, annotation schema or parser type is introduced. Provider-specific details remain behind the adapter.

## 6. Worker security and lifecycle requirements

The worker is an execution boundary for Aegis-owned analysis code, not a sandbox that makes arbitrary target code safe. Target code is never intentionally executed.

Mandatory controls:

- Host-controlled, absolute interpreter and worker paths; versioned and reproducibly packaged runtime.
- No invocation of repository scripts, project interpreters, package managers, build backends, setup hooks or framework startup.
- No project module imports; no package installation or restore.
- Isolated interpreter environment; no inherited `PYTHONPATH`, `PYTHONHOME`, `PYTHONSTARTUP`, user-site packages or project-controlled startup hooks.
- Read-only access to explicitly discovered source/configuration inputs and required host runtime files; no unrestricted workspace writes.
- Network access disabled where supported by the host isolation mechanism.
- Bounded source count, file size, request/response bytes, CPU, memory, process lifetime and diagnostic output. Exact budgets are to be established by measurement, not guessed.
- Cancellation terminates the worker process tree. Worker crashes, malformed output, timeouts and resource-limit failures produce failed/incomplete semantic runs.
- Deterministic ordering, stable opaque symbol identities and no cross-request mutable interpreter state.
- One serialized worker request at a time until concurrency and memory budgets are measured and validated.

CPython audit hooks are not a security sandbox and must not be treated as one. Process isolation and operating-system controls provide defense in depth; the primary safety invariant remains that target-project code is not executed.

## 7. Evidence and resolution model

The Python provider must preserve the same distinction used throughout Aegis:

- **Declared:** facts explicitly present in source or build metadata, such as a dependency constraint, annotation, inheritance clause, decorator or registration expression.
- **Resolved:** facts for which Aegis establishes a unique, reachable target using complete source/module/dependency evidence.
- **Observed:** facts emitted by the provider with exact source provenance, whether resolved or not. An observation is not automatically a resolved relationship.

Every semantic fact must carry source provenance where available. Completeness is independent from confidence. Ambiguous, missing, unsupported, dynamic or partially scanned evidence must remain visible and must not be converted into a negative finding.

Relationship resolution has five distinct states: NotApplicable, Resolved, PartiallyResolved, Unresolved and Ambiguous. Ambiguous means multiple viable targets remain and no target is selected. It is not equivalent to endpoint identity ambiguity (multiple provider symbol occurrences sharing one provider ID), and it must never be treated as a resolved relationship. Unresolved means no target was established; PartiallyResolved means only part of the relationship could be established. Evidence observation and scan completeness remain independent dimensions.

No evaluator may interpret an absent relationship as proof of absence when the relevant source scope or dependency graph is incomplete.

## 8. Validation corpus and acceptance gates

The provider-independent fixture specification is maintained in PYTHON-SEMANTIC-FACT-CORPUS.md. Executable fixtures and provider assertions are introduced with the Python semantic adapter; this design artifact does not claim that a worker or corpus runner exists. A shared Python semantic corpus is required before evaluator integration. It must include:

1. Positive cases: imports, aliases/re-exports, inheritance, explicit Protocol/ABC relationships, constructor/method calls, annotations, decorators and member ownership.
2. Negative cases: unrelated same-name classes/methods, unreachable modules, test-only declarations, dependency-only references and similarly named but unrelated patterns.
3. Ambiguous cases: duplicate module candidates, conflicting re-exports, multiple possible receivers, overloads and competing implementations.
4. Incomplete cases: missing dependencies, unresolved imports, partial source roots, syntax errors, unsupported Python syntax versions and missing stubs.
5. Dynamic cases: monkey-patching, dynamic imports, `getattr`, descriptors, metaclasses, `exec`, computed registrations and runtime-generated declarations.
6. Framework cases: each initial framework's positive, negative, ambiguous and incomplete evidence.
7. Architectural cases: custom Mediator and Repository patterns, framework-independent and framework-backed.
8. Security cases: a target module with import-time side effects, malicious startup files, hostile environment variables, symlinks/path escapes, oversized/deeply nested source, worker timeout, cancellation, crash and malformed protocol output.

Acceptance requires deterministic provider output for identical inputs, no target-code execution, explicit incomplete outcomes, no false positives in negative fixtures, no false certainty in ambiguous fixtures, and preservation of existing C#/Java/Kotlin/TypeScript behavior.

CI must include a dedicated Python semantic-worker validation workflow once the provider exists. The existing mandatory non-WPF, WPF, Java, Kotlin and performance workflows remain required on the exact PR head. Performance thresholds must be baselined before enforcement.

## 9. Delivery sequence and gates

| Checkpoint | Scope | Gate |
|---|---|---|
| PY-0 | Existing Python support inventory | Complete; baseline recorded |
| PY-1-B | CPython runtime and capability architecture assessment | This record; worker strategy remains subject to proof |
| PY-1-C | Shared contract capability mapping and semantic fact corpus design | Complete; relationship ambiguity represented explicitly; fixture specification recorded; no automatic DTO expansion |
| PY-2 | CPython worker packaging/lifecycle proof | Prove isolated execution, no target imports, budgets and cross-platform operation |
| PY-3 | Python project/module/import ownership and language semantic adapter | Deterministic declarations, imports, scopes and resolution outcomes |
| PY-4 | Built-in framework analysis: Django, FastAPI, Flask, SQLAlchemy | Framework facts normalize into shared contracts |
| PY-5 | Mediator and Repository semantic integration | Positive/negative/ambiguous/incomplete regression corpus |
| PY-6 | CI, performance, security and parity acceptance | All mandatory workflows green on exact final PR head |

The sequence may be refined only through recorded evidence and an explicit checkpoint decision. No implementation phase may claim semantic parity before its acceptance matrix passes.

## 10. Alternatives considered

| Alternative | Decision | Rationale |
|---|---|---|
| Pyright as the foundational engine | Rejected | Python support must be based on CPython language/runtime semantics and Aegis-owned evidence resolution, not delegated to an external type-checker as the semantic authority |
| AST-only provider | Rejected | AST alone does not establish lexical scope, cross-module resolution, type identity or call relationships |
| CPython embedded in the .NET host | Not selected for initial implementation | Native ABI/deployment coupling and shared process failure/lifecycle are less attractive than a supervised worker boundary |
| Runtime imports/introspection of target modules | Rejected | Executes arbitrary project code and makes results environment-dependent |
| Frameworks as optional third-party plugins | Rejected for core coverage | Basic framework support is required first-class product capability |
| Build-script or package-manager execution to resolve environments | Rejected during static discovery | Executes untrusted repository-controlled code and introduces non-determinism |
| Immediate public plugin API | Deferred | Adds compatibility, trust, lifecycle and versioning contracts before a concrete need is established |

## 11. Consequences and unresolved decisions

### Positive consequences

- Python becomes a first-class semantic provider without leaking parser/runtime types into Aegis contracts.
- The same semantic facts can drive core architecture evaluators and framework-aware evidence.
- The worker process gives a stronger failure and lifecycle boundary than in-process embedding.
- Dynamic-language uncertainty remains explicit, preserving Aegis's correctness-first governance model.
- Framework coverage is product-owned and testable, rather than dependent on optional plugin installation.

### Costs and limitations

- Aegis must own module/import/type/call resolution logic and its regression corpus.
- CPython minor-version compatibility and worker packaging become maintained product concerns.
- Dynamic Python behavior cannot be fully resolved statically; unsupported or ambiguous cases will remain incomplete.
- Framework APIs evolve and require explicit compatibility matrices.
- Process isolation and per-request startup introduce measurable overhead that must be benchmarked.

### Open decisions for later checkpoints

- Exact CPython minor-version support matrix and packaging strategy.
- Final worker launch/protocol contract and OS-level sandbox implementation.
- Source-root and import-resolution policy for namespace packages, stubs, typeshed and installed dependency metadata.
- Any shared-contract gaps discovered by PY-1-C.
- Exact framework versions and expanded framework priorities.
- Resource budgets derived from representative repository measurements.
- Future plugin trust, compatibility and isolation contract; explicitly out of initial scope.

## 12. External technical references

The decision uses official language/framework documentation as capability evidence:

- [CPython AST](https://docs.python.org/3.14/library/ast.html) — syntax tree structure and parse behavior.
- [CPython symbol tables](https://docs.python.org/3.15/library/symtable.html) — compiler-generated lexical scope information.
- [CPython importlib](https://docs.python.org/3.14/library/importlib.html) — import system and package metadata APIs; runtime import execution is not used for target discovery.
- [Embedding Python](https://docs.python.org/3/extending/embedding.html) — native embedding and interpreter lifecycle considerations.
- [CPython audit hooks](https://docs.python.org/3/library/sys.html#sys.addaudithook) — explicitly not a sandbox.
- [Django application registry](https://docs.djangoproject.com/en/6.0/ref/applications/) and [URL dispatcher](https://docs.djangoproject.com/en/6.0/topics/http/urls/).
- [FastAPI path operations](https://fastapi.tiangolo.com/tutorial/first-steps/) and [dependency injection](https://fastapi.tiangolo.com/tutorial/dependencies/).
- [Flask routes](https://flask.palletsprojects.com/en/stable/quickstart/) and [blueprints](https://flask.palletsprojects.com/en/stable/blueprints/).
- [SQLAlchemy ORM mappings](https://docs.sqlalchemy.org/en/20/orm/declarative_config.html) and [session lifecycle](https://docs.sqlalchemy.org/en/20/orm/session_basics.html).

---

**Record maintenance:** Update this record whenever a Python checkpoint changes an accepted boundary, runtime strategy, supported capability, framework scope or validation gate. Record the implementation PR and commit separately from the decision date. Update the architecture atlas in the same checkpoint when the diagram or implementation status changes.


## 13. PY-2 implementation checkpoint

- **Implementation status:** Prototype and host lifecycle harness added; production semantic integration remains deferred.
- **Worker model:** One trusted CPython process per request. Protocol version 1 accepts one JSON request and emits one JSON response before exit.
- **Native services exercised:** CPython AST parsing, compiler symbol tables and tokenization. The worker reports syntax-incomplete files explicitly and does not open source paths.
- **Isolation controls exercised:** The .NET host supplies absolute interpreter and worker paths, an explicit environment allow-list, and the isolated interpreter flags `-I -S`. Hostile project-local `sitecustomize.py`, `.pth`, and module files are present during the probe; analyzed source is supplied as text and is never imported.
- **Resource controls:** Request bytes, source bytes, file count and response bytes are bounded. The harness observes startup/analysis latency, peak worker working set, sequential request throughput, timeout handling and process-tree termination.
- **Runtime matrix:** CPython 3.13 and 3.14 on Windows and Ubuntu.
- **Observed matrix (initial one-file probe):**

  | Runtime / OS | First end-to-end request | Peak worker working set | Timeout termination | Process-tree termination |
  |---|---:|---:|---:|---:|
  | CPython 3.13.18 / Ubuntu 26.04 | 918 ms | 13.30 MB | 560 ms | 274 ms |
  | CPython 3.13.17 / Windows 10.0.26100 | 701 ms | 14.53 MB | 678 ms | 260 ms |
  | CPython 3.14.10 / Ubuntu 26.04 | 71 ms | 13.18 MB | 542 ms | 292 ms |
  | CPython 3.14.10 / Windows 10.0.26100 | 2,626 ms | 14.67 MB | 1,014 ms | 261 ms |

  These are single CI-run observations on a tiny fixture, not a statistically meaningful benchmark. The large end-to-end variance is evidence that runner noise/cold-start effects need to be isolated before choosing a supported runtime or setting performance thresholds. The reported working set is a process peak sampled while the worker is alive; it is not a memory limit.
- **Limitations:** This proves the worker process lifecycle and non-execution invariant for the tested cases. It is not an OS sandbox, does not establish hard CPU/memory enforcement, and does not select the final production runtime packaging strategy.
- **Next gate:** Require all four lifecycle matrix jobs and the existing Aegis quality workflows to pass on the exact final PR head. Run representative multi-file and repeated/concurrent request benchmarks with controlled warm/cold conditions before freezing a production launch contract.

The implementation and validation record is tracked in [PR #72](https://github.com/bestacio89/Aegis/pull/72). The final supported runtime matrix and packaging strategy remain unresolved until the cross-platform evidence is reviewed.


## 14. PY-3 approved semantic adapter architecture

- **Status:** Approved for implementation on 2026-12-03.
- **Scope:** Python project/module/import ownership and provider-neutral semantic extraction.
- **Implementation sequence:** PY-3-A project/module ownership; PY-3-B declaration/import resolution; PY-3-C production adapter and pipeline integration.
- **Shared contracts:** Reuse `ISemanticAnalysisAdapter`, `ISemanticAnalysisProjectAnalyzer`, `SemanticAnalysisRequest`, `SemanticAnalysisRun`, `SemanticSymbol`, `SemanticRelationship`, `SemanticTypeIdentity`, and the existing coordinator/pipeline. No shared DTO or enum expansion is approved by this design.
- **Host responsibility:** Discover and validate repository-owned source files, source roots, package/module ownership, production/test/generated scope and declared dependency metadata. The host owns filesystem access and path policy.
- **Worker responsibility:** Parse only source text supplied by the host. Use CPython AST, compiler symbol tables and tokenization. Return bounded, versioned language facts; do not discover arbitrary project files, open project paths, import project modules or execute target code.
- **Resolution responsibility:** Aegis owns deterministic module/import/symbol resolution over discovered source and declared metadata. A unique target requires complete, reachable evidence. Multiple viable targets remain ambiguous and have no selected target identity.
- **Evidence invariants:** Declared, observed, resolved, ambiguous and unavailable remain distinct. Scan completeness is independent of confidence. Dynamic imports, computed attributes, monkey-patching, metaclass-generated members and runtime dispatch are not promoted to resolved facts without independent evidence.
- **Framework boundary:** Django, FastAPI, Flask and SQLAlchemy remain PY-4. Mediator and Repository integration remains PY-5. No framework-specific concepts enter the language-neutral provider contracts.
- **Security boundary:** No target project imports, build scripts, package managers, build backends, setup hooks or framework startup. Host-controlled interpreter/worker paths and the PY-2 bounded process protocol remain mandatory.
- **Implementation gates:** PY-3-A must prove deterministic source ownership and coverage diagnostics; PY-3-B must prove import/declaration resolution including ambiguity and cycles; PY-3-C must prove provider mapping and pipeline integration against positive, negative, ambiguous and incomplete fixtures. Existing language behavior must remain unchanged.
- **Deferred decisions:** Runtime packaging finalization, hard OS resource enforcement, framework version matrices, advanced plugins and runtime behavior simulation remain outside PY-3.

The approved architecture and decision diagrams are maintained in [PYTHON-SEMANTIC-ARCHITECTURE.md](PYTHON-SEMANTIC-ARCHITECTURE.md).
