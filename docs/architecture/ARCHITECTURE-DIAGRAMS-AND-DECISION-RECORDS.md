# Architecture diagrams and decision records

This document is the visual index of significant Aegis architectural boundaries and changes. It is intended to preserve the reasoning and system shape that future Architecture Decision Records (ADRs) will need.

The diagrams distinguish **implemented architecture** from **approved target design**. A target diagram is not evidence that its components have already been implemented.

## Status and source of truth

- **Implemented** diagrams describe behavior and boundaries present in the repository at the referenced baseline.
- **Approved target** diagrams record an accepted architectural direction whose implementation is tracked by its own checkpoints.
- Detailed contracts, constraints, tests and limitations remain in the linked technical documents. This atlas is an entry point, not a replacement for those documents.
- When implementation changes, update the corresponding diagram in the same checkpoint that changes the architecture.

## 1. Policy configuration lifecycle — implemented

The configuration architecture separates persisted JSON, typed policy models, per-analysis snapshots and concurrent publication. An analysis receives one immutable-in-practice scoped snapshot; a save affects later scopes and does not mutate an analysis already in progress.

```mermaid
flowchart TB
    JSON["Policy JSON documents"] --> ROOT["IConfigurationRoot"]
    ROOT --> GATE["Singleton PolicyConfigurationGate<br/>SemaphoreSlim"]
    GATE --> FACTORY["Scoped policy factory"]
    FACTORY --> MONITOR["IOptionsMonitor&lt;T&gt;.CurrentValue"]
    MONITOR --> SNAPSHOT["Scoped AegisArchitecturePolicy snapshot"]
    SNAPSHOT --> ANALYSIS["Analysis scope / evaluators"]

    UI["WPF Configuration workspace"] --> EDIT["Typed setting editors<br/>scalar / enum / structured"]
    EDIT --> VALIDATE["Complete-document typed validation"]
    VALIDATE --> DIRTY["Dirty-document selection"]
    DIRTY --> GATE
    GATE --> STAGE["Fingerprint check + stage replacements<br/>and recovery copies"]
    STAGE --> REPLACE["Same-directory file replacement"]
    REPLACE --> COMMIT["Commit document fingerprints"]
    REPLACE --> ROLLBACK["Reverse-order rollback on failure"]
    ROLLBACK --> RECOVERY["Retain recovery artifacts<br/>if rollback cannot complete"]
```

### Decisions preserved

- The typed CLR policy models are the authoritative schema; JSON is persistence.
- Unknown members and non-writable paths are rejected rather than silently discarded.
- Structured editors preserve distinctions such as null versus explicit empty collections.
- Dirty documents are validated and staged before publication. External modifications are detected using SHA-256 fingerprints.
- Replacement is recoverable across multiple files, but it is **not** a crash-atomic multi-file transaction.
- A single SDK-owned gate serializes policy snapshot reload/binding with WPF batch publication/rollback. Existing scopes retain their captured snapshot.

**Detailed reference:** [Configuration Policy Lifecycle](../../Docs/Configuration-Policy-Lifecycle.md)

## 2. Analysis-scope isolation and policy publication — implemented

This diagram isolates the C1/C4 lifecycle guarantee: a new scope cannot capture policy values while a save batch is publishing or rolling back. Existing scopes do not reacquire the gate.

```mermaid
sequenceDiagram
    participant Save as WPF SaveDocuments
    participant Gate as PolicyConfigurationGate
    participant Files as Policy files
    participant Scope as New analysis scope
    participant Factory as Scoped policy factory
    participant Run as Existing analysis

    Run->>Run: Continue with captured policy snapshot
    Save->>Gate: Enter shared gate
    Gate-->>Save: Lease acquired
    Save->>Files: Validate, stage, replace
    Scope->>Gate: Enter shared gate
    Note over Scope,Gate: Waits while save owns the gate
    alt Save succeeds
        Save->>Files: Commit fingerprints
        Save->>Gate: Release
        Gate-->>Scope: Lease acquired
        Scope->>Factory: Reload and bind current values
        Factory-->>Scope: Capture one scoped snapshot
        Scope->>Gate: Release
    else Save fails
        Save->>Files: Roll back replaced files
        Save->>Gate: Release
        Gate-->>Scope: Lease acquired
        Scope->>Factory: Reload and bind resulting file state
        Factory-->>Scope: Capture one scoped snapshot
        Scope->>Gate: Release
    end
```

The gate protects publication consistency; it does not serialize the entire analysis and does not mutate snapshots already held by active scopes.

## 3. Typed configuration editing and persistence — implemented

The WPF configuration workspace is a typed editor over existing policy models, not a second schema system.

```mermaid
flowchart LR
    MODEL["Authoritative CLR policy model"] --> REFLECT["Resolved writable property metadata"]
    REFLECT --> KIND{"Property shape"}
    KIND --> BOOL["Boolean editor"]
    KIND --> ENUM["Enum selector"]
    KIND --> SCALAR["Typed scalar editor"]
    KIND --> STRUCT["Mapping / collection editor"]
    BOOL --> VALUE["Typed candidate value"]
    ENUM --> VALUE
    SCALAR --> VALUE
    STRUCT --> VALUE
    VALUE --> DOC["Reconstruct complete JSON document"]
    DOC --> STRICT["Strict typed deserialization<br/>unknown members rejected"]
    STRICT --> STAGE["Fingerprint and staged persistence"]
    STAGE --> RESULT["Save or rollback"]
```

### Decisions preserved

- UI control selection follows the resolved CLR type.
- Enum values are restricted to declared names; numeric overflow and malformed scalar values are rejected.
- Nested collections and mappings are edited as typed structures.
- Full-document validation occurs before file replacement.
- Invalid unrelated documents do not block saving a separate valid dirty document.

## 4. Semantic analysis pipeline — implemented foundation

Aegis uses language-specific analysis engines behind Aegis-owned contracts. Compiler and parser types remain inside their adapters/workers. The shared pipeline consumes normalized evidence and retains run scope, provenance, diagnostics and completeness.

```mermaid
flowchart TB
    DISC["Repository / build discovery"] --> MODULES["Build modules and source-set ownership"]
    MODULES --> REQUEST["SemanticAnalysisRequest"]
    REQUEST --> JAVA["Java adapter / Eclipse JDT worker"]
    REQUEST --> KOTLIN["Kotlin adapter / K2 worker"]
    REQUEST --> CS["C# project analyzer → Roslyn adapter"]
    CS --> CSC["Target-scoped CSharpCompilationContext"]
    CSC --> CPROV["ASP.NET · HttpClient · EF Core<br/>MassTransit · gRPC providers"]
    REQUEST --> TS["TypeScript / JavaScript adapters<br/>TypeScript compiler API worker<br/>module imports / exports"]
    REQUEST --> PY["Python discovery and specialized evaluators"]

    JAVA --> RUN["SemanticAnalysisRun"]
    KOTLIN --> RUN
    CS --> RUN
    CPROV --> SPECIAL["Specialized evidence providers"]
    TS --> SPECIAL
    PY --> RUN

    RUN --> SYMBOLS["Semantic symbols<br/>including source-file modules"]
    RUN --> RELS["Semantic relationships<br/>including module imports / exports"]
    RUN --> INTEGRATIONS["API / messaging integration evidence"]
    RUN --> DIAG["Diagnostics, capabilities and coverage"]
    SPECIAL --> INTEGRATIONS

    SYMBOLS --> REG["Occurrence-preserving registries"]
    RELS --> REG
    INTEGRATIONS --> REG
    REG --> PROJECT["Architecture component projection"]
    PROJECT --> GRAPH["Architecture graph / relationship ledger"]
```

### Current implementation qualification

- Java and Kotlin have general semantic adapters and worker-backed analysis.
- C# now has a general Roslyn semantic adapter and an internal shared compilation context. The target-aware provider overloads consume the same compilation and syntax trees; legacy entry points retain their existing standalone reference-discovery behavior.
- TypeScript/JavaScript now has separate language adapters over the pinned TypeScript compiler API worker. The worker constructs module-scoped compiler programs and emits normalized symbols, relationships, compiler diagnostics and supported API/messaging observations. Existing syntax-based providers remain the fallback for patterns not yet semantically bound.
- Python now has an initial production semantic adapter for module/package/class/function declarations and import relationships. PY-3-C is implemented in PR #75; framework, call/type and Mediator/Repository analysis remain later checkpoints.
- The diagram deliberately shows specialized providers separately from general semantic adapters. Their existence must not be interpreted as language-wide semantic parity.

**Detailed references:**
- [Java semantic-engine evaluation](JAVA-SEMANTIC-ENGINE-EVALUATION.md)
- [Polyglot integration evidence](POLYGLOT-INTEGRATION-EVIDENCE.md)
- [Polyglot API contract matching](POLYGLOT-API-CONTRACT-MATCHING.md)
- [Architectural dependency intelligence](ARCHITECTURAL-DEPENDENCY-INTELLIGENCE.md)
- [Python semantic architecture and PY-3-C implementation](PYTHON-SEMANTIC-ARCHITECTURE.md)

## 5. Evidence domains and architecture projection — implemented

Build dependencies, native semantic relationships and runtime-integration declarations are distinct evidence domains. They may contribute to a common architecture view only through explicit normalization and projection.

```mermaid
flowchart TB
    BUILD["Build dependency evidence<br/>manifest / project references"]
    SEM["Native semantic relationships<br/>symbols / calls / inheritance"]
    API["API request and endpoint evidence"]
    MSG["Messaging evidence<br/>publish / consume"]
    RPC["RPC evidence<br/>call / endpoint"]
    DATA["Data access evidence<br/>read / write / mapping"]

    BUILD --> NORMAL["Domain-specific normalization<br/>and occurrence-preserving registries"]
    SEM --> NORMAL
    API --> NORMAL
    MSG --> NORMAL
    RPC --> NORMAL
    DATA --> NORMAL

    NORMAL --> MATCH["Explicit relationship matching<br/>with ambiguity retained"]
    MATCH --> PROJECTION["Architecture component projection"]
    PROJECTION --> GRAPH["Architecture graph and ledger"]

    COVERAGE["Diagnostics / completeness / provenance"] -.-> NORMAL
    COVERAGE -.-> MATCH
    COVERAGE -.-> PROJECTION
```

### Evidence rules

- A package reference is not proof of a source-level call.
- A message type match is not proof that a publisher reaches a consumer.
- A route candidate is not proof of runtime reachability or successful execution.
- A shared database name is not proof that two modules access the same data.
- Duplicate provider IDs remain separate occurrences; registry occurrence identity is used where references must be stable.
- Missing, unresolved, dynamic, unsupported or partial evidence is never promoted to a clean result.

**Detailed references:**
- [Polyglot integration evidence](POLYGLOT-INTEGRATION-EVIDENCE.md)
- [Polyglot API contract matching](POLYGLOT-API-CONTRACT-MATCHING.md)
- [Polyglot relationship evidence registry](POLYGLOT-RELATIONSHIP-EVIDENCE-REGISTRY.md)
- [Polyglot semantic symbol index](POLYGLOT-SEMANTIC-SYMBOL-INDEX.md)

## 6. Approved target — cross-language semantic parity

<blockquote>
**Status: approved design; initial Python semantic integration is implemented in PR #75, with final repository-wide CI validation tracked separately.** This is not a claim of full Python semantic parity.
</blockquote>

Each language uses its native compiler or semantic infrastructure while publishing equivalent Aegis-owned evidence. Capabilities are reported both as adapter support and as run-level exercised coverage.

```mermaid
flowchart TB
    DISC["Build-aware module and source-set discovery"] --> ADAPTERS

    subgraph ADAPTERS["Language-specific adapters"]
        CS["C# / Roslyn"]
        JAVA["Java / Eclipse JDT"]
        KT["Kotlin / K2"]
        TS["TypeScript + JavaScript / Compiler API"]
        PY["Python / CPython -I -S worker"]
    end

    ADAPTERS --> CONTRACT["Aegis semantic contracts"]
    CONTRACT --> COMMON["Symbols · relationships · diagnostics<br/>provenance · scope · coverage"]
    COMMON --> DOMAINS["API · messaging · RPC · data access<br/>and normalized dependency evidence"]
    DOMAINS --> MATCH["Cross-language relationship resolution"]
    MATCH --> GRAPH["Unified architecture graph"]
    GRAPH --> GOVERNANCE["Architecture and dependency governance"]

    LIMITS["Declared / resolved / observed distinctions<br/>partial coverage · ambiguity · unsupported constructs"] -.-> COMMON
    LIMITS -.-> MATCH
```

### Approved implementation sequence

1. D1-B2 — C# / Roslyn general semantic adapter.
2. D1-B3 — TypeScript / JavaScript semantic adapter.
3. D1-B4 — Python semantic adapter (PY-3-A/B merged; PY-3-C implemented in PR #75).
4. D1-B5 — Java/Kotlin capability and dependency-evidence parity.
5. D1-B6 — cross-language relationship and integration resolution.
6. D1-B7 — end-to-end polyglot validation.

The Java adapter is a reference baseline, not a ceiling. Known Java limitations—such as incomplete external classpath closure—must not be copied as permanent constraints.

**Current parity PRs:** C# project-level orchestration routes discovered C# modules through the existing Roslyn adapter and shared semantic pipeline. TypeScript/JavaScript module import/export relationships are emitted from compiler module resolution. Python PR #75 adds the production CPython worker client, declaration/import adapter and pipeline registration. Python framework analysis, call/type resolution and Mediator/Repository integration remain deferred; this PR does not claim full cross-language parity.

## 7. ADR extraction guide

When a formal ADR is created, use the relevant diagram and linked technical documents as evidence, then record:

1. **Context:** the architectural pressure, observed failure mode or missing capability.
2. **Decision:** the selected boundary, contract or lifecycle.
3. **Alternatives:** credible alternatives considered and why they were rejected.
4. **Consequences:** operational, performance, compatibility and maintenance consequences.
5. **Evidence:** exact source files, tests, CI runs and accepted limitations.
6. **Status:** proposed, accepted, superseded or deprecated, with the implementation checkpoint and commit.

Do not retroactively label a proposed target as implemented. Preserve the distinction between the decision date, implementation date and validation evidence.


## 6. TypeScript / JavaScript semantic analysis — implemented foundation

TypeScript and JavaScript share the TypeScript compiler engine but remain separate Aegis language identities. Each npm module and declared compiler configuration is analysed in its own request. The worker is host-deployed; it never invokes package scripts, project builds or restore commands.

```mermaid
flowchart TB
    MODULE["Discovered npm module ownership"] --> ENUM["Bounded source/config discovery"]
    ENUM --> TS["tsconfig.json scopes"]
    ENUM --> JS["jsconfig.json scopes"]
    TS --> REQUEST["SemanticAnalysisRequest"]
    JS --> REQUEST
    REQUEST --> ADAPTER["TypeScript / JavaScript adapters"]
    ADAPTER --> NODE["Host-controlled Node.js worker"]
    NODE --> CONFIG["Static compiler configuration parsing"]
    CONFIG --> SCOPE["Independent production / test evidence scopes"]
    SCOPE --> PROGRAM["TypeScript Program + TypeChecker"]
    PROGRAM --> SYMBOLS["Normalized symbols"]
    PROGRAM --> RELS["Resolved calls / inheritance / implementations"]
    PROGRAM --> DIAG["Compiler and configuration diagnostics"]
    SYMBOLS --> RUN["SemanticAnalysisRun"]
    RELS --> RUN
    DIAG --> RUN
    RUN --> PIPELINE["Shared SemanticAnalysisPipeline"]
    PIPELINE --> GRAPH["Architecture component projection"]
```

### Decisions preserved

- TypeScript and JavaScript use distinct adapter IDs, language identities and source-extension scopes while sharing one pinned compiler engine.
- Each discovered `tsconfig.json` or `jsconfig.json` is an independent compiler scope. Production and test declarations are emitted in separate source-set runs; compiler inputs remain available for cross-scope binding without promoting excluded declarations as first-class evidence. Project references are not built; no target build scripts execute.
- A missing compiler configuration is an inferred analysis and remains partial. Compiler errors, unavailable workers, timeouts and malformed responses cannot become clean results.
- Source discovery is bounded, excludes generated/build/dependency directories and respects nested npm module ownership.
- Worker requests and responses have byte limits, request timeouts, a 1 GiB Node heap cap, serialized worker concurrency, process-tree termination and host-controlled executable/worker paths. Hosts can configure `AEGIS_NODE_EXECUTABLE` and `AEGIS_TYPESCRIPT_WORKER_PATH`; otherwise the resolver searches only the host application's deployed output.
- Compiler/parser types remain inside the Node worker. Only language-neutral Aegis semantic contracts cross the process boundary.
- Compiler-bound API evidence currently covers NestJS controller routes, Axios requests and explicitly imported Fetch implementations. Messaging evidence covers NestJS MessagePattern/EventPattern, KafkaJS producer/consumer calls and AMQP channel operations. Existing syntax providers remain active for additional Express, Fetch and client patterns; same-occurrence endpoint observations are reconciled before API matching.
- RPC and data-access semantic producers are not claimed by this checkpoint. They remain separate parity work using their existing shared evidence contracts.
- TypeScript project references are not built. A configuration that declares them is explicitly partial because referenced compiler outputs are not generated or assumed. Missing dependencies, unresolved imports, inaccessible paths, inferred configuration and worker failures likewise preserve incomplete coverage.

**Implementation reference:** D1-B3 on Dependency governance PR #41.


## 6. C# target-specific compilation inputs — implemented with explicit partial-coverage boundary

Each C# target framework receives its own Roslyn compilation. Existing NuGet restore metadata and installed framework reference packs are read as data; unresolved project outputs and unevaluated compiler settings remain visible as coverage diagnostics.

```mermaid
flowchart TB
    MOD["C# module + literal target frameworks"] --> TARGET["One target-scoped request per TFM"]
    TARGET --> ASSETS["Existing obj/project.assets.json"]
    TARGET --> PACK["Installed .NET reference packs"]
    ASSETS --> COMPILE["Package compile assets"]
    ASSETS --> PROJECT["Project-reference compile entries"]
    PACK --> REFS["Target-compatible framework references"]
    COMPILE --> REFS
    PROJECT --> UNRESOLVED["Unresolved until existing output identity and TFM are verified"]
    REFS --> ROSLYN["Roslyn compilation"]
    UNKNOWN["Conditional MSBuild properties / generated inputs / global usings / compiler options"] -.-> PARTIAL["Coverage remains partial"]
    UNRESOLVED --> PARTIAL
    ROSLYN --> PARTIAL
    PARTIAL --> RUN["SemanticAnalysisRun with target name and diagnostics"]
```

**Detailed decision and limitations:** [C# compilation reference resolution](CSHARP-COMPILATION-REFERENCE-RESOLUTION.md)


## 8. Python first-class semantic support — initial production integration

<blockquote>
**Status: PY-3-A and PY-3-B are merged; PY-3-C is implemented in PR #75 and undergoing final repository-wide CI validation.** This is an initial declaration/import semantic provider, not full Python language or framework parity.
</blockquote>

The production path is host-owned. Aegis discovers source files and ownership, supplies source text to a trusted one-shot CPython worker, then performs module/import resolution in the .NET host. The worker does not crawl the repository, open project files, import target modules or execute target code.

```mermaid
flowchart TB
    CONTEXT["ProjectArchitectureContext"] --> DISCOVERY["PythonModuleDiscovery"]
    DISCOVERY --> SCOPE["PythonModuleScope<br/>production / test / generated / unclassified"]
    SCOPE --> ORCH["PythonSemanticAnalysisOrchestrator"]
    ORCH --> REQUEST["SemanticAnalysisRequest"]
    REQUEST --> ADAPTER["PythonSemanticAnalysisAdapter"]
    ADAPTER --> CLIENT["PythonWorkerClient<br/>serialized, bounded process lifecycle"]
    CLIENT --> WORKER["CPython -I -S<br/>host-deployed worker"]
    WORKER --> FACTS["AST / symtable / tokenize facts"]
    FACTS --> ADAPTER
    ADAPTER --> PROD["Production module index"]
    ADAPTER --> TEST["Production + test module index"]
    PROD --> RESOLVE["Aegis-owned import resolution"]
    TEST --> RESOLVE
    RESOLVE --> RUN["SemanticAnalysisRun"]
    RUN --> PIPELINE["SemanticAnalysisCoordinator / Pipeline"]
```

### Production/test resolution boundary

```mermaid
flowchart LR
    FACTS["Declarations and imports"] --> SPLIT{"Source ownership"}
    SPLIT -->|"Production import"| P["Production index<br/>production modules only"]
    SPLIT -->|"Test import"| T["Combined index<br/>production + test modules"]
    P --> RESOLUTION["Unique / ambiguous / unavailable"]
    T --> RESOLUTION
    RESOLUTION --> OUTPUT["Resolved target only when unique<br/>and supported by complete evidence"]
```

### Decisions preserved

- The host owns filesystem discovery, source-root/module ownership, source-set classification, path validation and process supervision. Unclassified files remain coverage evidence and are not promoted to production.
- The worker receives source text only. It runs with absolute host-configured interpreter and worker paths, `-I -S`, a restricted environment and a host-owned working directory. The child `PATH` contains only the trusted interpreter directory; the analyzed repository's scripts, imports, build backends, package managers and startup hooks are never invoked.
- The worker uses protocol v2 and CPython AST, symbol tables and tokenization. The host validates protocol version, request identity, engine identity, response paths, duplicate paths, file counts and bounded output.
- Worker requests are serialized with a `SemaphoreSlim(1, 1)`. Cancellation and timeout terminate the process tree.
- Default budgets are 10,000 files, 8 MiB per source file, 16 MiB aggregate source, 16 MiB request, 32 MiB response, 64 KiB stderr and a two-minute request timeout. Host options may lower these values but cannot exceed the worker's hard request/source/file/response limits. These are byte/count/time bounds, not hard CPU or memory quotas.
- WPF hosts bind `PythonWorkerOptions.InterpreterPath` from `PythonWorker:InterpreterPath`. The shipped template is intentionally empty; an operator must configure an absolute trusted CPython executable. The worker script is packaged with the architecture application output.
- Production imports resolve only against production modules. Test imports resolve against production plus test modules. Generated and unclassified files are not included as semantic declarations.
- Modules/packages map to module/package symbols; classes map to class symbols; functions and async functions map to method symbols with normalized declaration-kind metadata; imports map to import relationships.
- Unique, complete targets receive a target identity. Ambiguous and unresolved imports do not receive a selected target identity. Incomplete worker facts or ownership keep the run partial/unavailable.
- Symbol and relationship IDs are independent of source line/column positions; source coordinates remain provenance.
- No shared semantic DTO or enum expansion was required. Framework analysis remains PY-4; Mediator/Repository integration remains PY-5; no public plugin API is introduced.

**Implementation and validation reference:** [PR #75 — Implement Python production semantic analysis integration](https://github.com/bestacio89/Aegis/pull/75). The dedicated Python workflow validates the production worker client and lifecycle on Windows/Linux with CPython 3.13/3.14. Full WPF, non-WPF and architecture performance gates remain mandatory on the exact final PR head.


## 9. CI orchestration and change-impact governance — approved target

Aegis CI uses one event-owning orchestrator that conditionally invokes reusable validation workflows. The orchestrator computes a conservative change-impact plan and publishes one aggregate result. Individual gates retain their own execution boundaries, matrix jobs, diagnostics and artifacts.

```mermaid
flowchart TB
    EVENT["Pull request / push / manual dispatch"] --> ORCHESTRATOR["Aegis CI orchestrator"]
    ORCHESTRATOR --> RESOLVER["Changed-file impact resolver"]
    RESOLVER --> PLAN["Validation plan"]
    PLAN --> DOTNET["Non-WPF quality gates"]
    PLAN --> WPF["WPF build and ViewModel tests"]
    PLAN --> JAVA["Java / JDT worker"]
    PLAN --> KOTLIN["Kotlin / K2 worker"]
    PLAN --> PYTHON["Python / CPython worker"]
    PLAN --> PERF["Architecture performance"]
    DOTNET --> AGGREGATE["Mandatory aggregate result"]
    WPF --> AGGREGATE
    JAVA --> AGGREGATE
    KOTLIN --> AGGREGATE
    PYTHON --> AGGREGATE
    PERF --> AGGREGATE
```

**Status:** Approved target; implementation is tracked separately. This diagram is not evidence that the migration is complete until reusable-workflow execution and validation are green.

**Detailed design:** [CI topology and change-impact governance](CI-TOPOLOGY-AND-CHANGE-IMPACT.md).
