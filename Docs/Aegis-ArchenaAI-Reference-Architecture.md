# Unified Aegis + ArchenaAI Reference Architecture

**Status:** Proposed target architecture  
**Scope:** Cross-product architecture reference  
**Products:** Aegis (independent architecture intelligence and governance) and ArchenaAI (governed engineering orchestration)  
**Audience:** Architects, engineering leads, implementation agents and maintainers

> This document describes the intended relationship and responsibility boundaries between Aegis and ArchenaAI. It is a target reference architecture, not a declaration that every depicted component or integration is already implemented. Existing capabilities must be distinguished from proposed extensions during implementation planning.

## 1. Architectural intent

Aegis and ArchenaAI are separate products with complementary responsibilities.

- **Aegis establishes evidence about a software system.** It analyses repositories, models architecture, evaluates constraints and produces findings with supporting evidence. It remains independently usable and does not require ArchenaAI.
- **ArchenaAI coordinates engineering work.** It plans, delegates, executes and governs work through specialized agents and capabilities. It consumes Aegis evidence but does not reproduce or override Aegis evaluators.
- **Human authorities retain decision rights.** Architectural direction and approval remain with the designated Architect. Official QA decisions remain with the designated QA Engineer or Lead. Business acceptance remains with the appropriate stakeholders.
- **The ArchenaAI runtime enforces authorization.** Agents may propose actions and perform actions permitted by policy, but they cannot grant themselves authority or silently expand their approved scope.

The central separation is:

1. **Evidence:** what can be established about the repository and its architecture.
2. **Reasoning and orchestration:** what should happen next and how engineering work is coordinated.
3. **Authority:** which actions and decisions are permitted, and who is accountable for them.

Aegis owns the first responsibility. ArchenaAI owns the second and enforces the third through its governance and execution model, while respecting the human authorities assigned to formal decisions.

## 2. Unified reference diagram

The following diagram is the shared reference for both repositories. It should remain structurally identical in each copy so that the two projects do not drift into contradictory architectural descriptions.

```mermaid
flowchart TB

    %% =====================================================
    %% HUMAN AUTHORITIES
    %% =====================================================

    subgraph HUMAN["HUMAN AUTHORITIES"]
        ARCH["Software Architect<br/>Architectural direction and approval"]
        QA_AUTH["QA Engineer / Lead<br/>Official QA decisions"]
        BUSINESS["Business Stakeholders<br/>Business requirements and acceptance"]
    end

    %% =====================================================
    %% AEGIS
    %% =====================================================

    subgraph AEGIS["AEGIS — ARCHITECTURE INTELLIGENCE & GOVERNANCE"]
        direction TB

        A_REPO["Repository Intelligence<br/>Source discovery and semantic analysis"]

        A_MODEL["Architecture Model<br/>Components, layers, boundaries,<br/>dependencies and relationships"]

        A_RULES["Architecture Governance<br/>Policies, ADRs, constraints and rules"]

        A_EVALUATORS["Deterministic Evaluation Engine<br/>Architecture, quality, security,<br/>maintainability and framework evaluators"]

        A_IMPACT["Change & Impact Analysis<br/>Baseline vs PR revision<br/>Affected components and dependencies"]

        A_AGGREGATOR["Evidence Aggregation<br/>Findings, metrics, coverage,<br/>limitations and provenance"]

        A_REPORT["Existing AI-Consumable JSON Reports<br/>Machine-readable evaluation results"]

        A_INTERFACE["Aegis Interfaces<br/>Existing application + CLI / API integration"]

        A_REPO --> A_MODEL
        A_MODEL --> A_EVALUATORS
        A_RULES --> A_EVALUATORS
        A_IMPACT --> A_EVALUATORS
        A_EVALUATORS --> A_AGGREGATOR
        A_AGGREGATOR --> A_REPORT
        A_REPORT --> A_INTERFACE
    end

    %% =====================================================
    %% ARCHENAAI CONTROL PLANE
    %% =====================================================

    subgraph ARCHENAAI["ARCHENA AI — GOVERNED ENGINEERING ORCHESTRATION"]
        direction TB

        subgraph CONTROL["CONTROL PLANE"]
            OBJECTIVE["Engineering Objective"]
            PLANNING["Planning & Requirements"]
            CONTRACTS["Structured Engineering Contracts<br/>Scope, tasks, dependencies,<br/>acceptance criteria and risks"]
            GOVERNANCE["Governance & Authorization Policy"]
            COORDINATOR["Workflow Coordinator"]
            DECISIONS["Decision Package<br/>Evidence, findings, alternatives,<br/>risks and recommended actions"]
        end

        subgraph INTELLIGENCE["AGENT INTELLIGENCE"]
            BA["Business Analyst"]
            ARCH_AGENT["Architecture Agent"]
            QA_AGENT["QA Agent"]
            SPECIALISTS["Specialist Agents<br/>Backend, Frontend, Database,<br/>Security and other roles"]
        end

        subgraph EXECUTION["EXECUTION PLANE"]
            TASK_EXEC["Governed Task Execution"]
            CAPABILITIES["Capability Interfaces<br/>Repository, terminal, IDE,<br/>build, test and external tools"]
            LOCAL_GIT["Local Git Engine<br/>Branches, commits and diffs"]
            GIT_COORD["Git Lifecycle Coordinator"]
        end

        subgraph PROVIDERS["REMOTE GIT PROVIDERS"]
            GITHUB["GitHub Adapter"]
            AZURE["Azure DevOps Adapter"]
            PROVIDER_CAPS["Provider Capability Discovery<br/>Checks, reviews, PRs and policies"]
        end

        OBJECTIVE --> PLANNING
        PLANNING --> CONTRACTS
        CONTRACTS --> COORDINATOR
        COORDINATOR --> BA
        COORDINATOR --> ARCH_AGENT
        COORDINATOR --> QA_AGENT
        COORDINATOR --> SPECIALISTS

        SPECIALISTS --> TASK_EXEC
        TASK_EXEC --> CAPABILITIES
        CAPABILITIES --> LOCAL_GIT
        LOCAL_GIT --> GIT_COORD
        GIT_COORD --> GITHUB
        GIT_COORD --> AZURE

        GITHUB --> PROVIDER_CAPS
        AZURE --> PROVIDER_CAPS

        ARCH_AGENT --> DECISIONS
        QA_AGENT --> DECISIONS
        GOVERNANCE --> COORDINATOR
        GOVERNANCE --> TASK_EXEC
    end

    %% =====================================================
    %% INTEGRATION BOUNDARY
    %% =====================================================

    subgraph INTEGRATION["INTEGRATION BOUNDARY — VERSIONED CONTRACTS"]
        direction LR
        EVAL_REQUEST["Evaluation Request<br/>Repository + immutable revision<br/>Base/head + evaluation scope"]
        EVIDENCE_ADAPTER["Aegis Integration Adapter<br/>Report validation, schema handling<br/>and evidence normalization"]
        EVIDENCE["Existing Aegis JSON Evidence<br/>Findings, provenance and coverage"]
    end

    %% =====================================================
    %% EXTERNAL REPOSITORY AND CI
    %% =====================================================

    subgraph ENVIRONMENT["ENGINEERING ENVIRONMENT"]
        REPO["Source Repository<br/>Branches, commits and PR revisions"]
        CI["CI / Build Pipelines<br/>GitHub Actions / Azure Pipelines"]
        ARTIFACTS["Build Artifacts<br/>Test Results and Quality Evidence"]
    end

    %% =====================================================
    %% CROSS-PRODUCT INTEGRATION
    %% =====================================================

    REPO --> A_REPO
    REPO --> A_IMPACT
    PROVIDER_CAPS --> REPO

    GIT_COORD --> EVAL_REQUEST
    EVAL_REQUEST --> A_INTERFACE
    A_INTERFACE --> EVIDENCE
    EVIDENCE --> EVIDENCE_ADAPTER
    EVIDENCE_ADAPTER --> ARCH_AGENT
    EVIDENCE_ADAPTER --> QA_AGENT

    CI --> A_INTERFACE
    CI --> ARTIFACTS
    ARTIFACTS --> QA_AGENT

    %% =====================================================
    %% GOVERNED DECISION AND EXECUTION LOOP
    %% =====================================================

    ARCH_AGENT --> DECISIONS
    DECISIONS --> ARCH

    ARCH --> GOVERNANCE
    ARCH --> PLANNING

    BUSINESS --> BA
    BA --> PLANNING

    QA_AGENT --> QA_AUTH
    QA_AUTH --> GOVERNANCE

    DECISIONS --> COORDINATOR
    COORDINATOR --> TASK_EXEC

    TASK_EXEC --> REPO
    TASK_EXEC --> CI

    %% =====================================================
    %% RE-EVALUATION AND PR READINESS
    %% =====================================================

    REPO --> A_IMPACT
    A_REPORT --> EVIDENCE_ADAPTER

    PROVIDER_CAPS --> DECISIONS

    DECISIONS --> FINAL_REVIEW["PR Readiness Assessment"]
    FINAL_REVIEW --> ARCH

    ARCH --> MERGE_AUTH["Merge Authorization"]
    MERGE_AUTH --> GIT_COORD

    %% =====================================================
    %% STYLING
    %% =====================================================

    classDef aegis fill:#173B60,color:#FFFFFF,stroke:#3985C8,stroke-width:2px
    classDef archena fill:#174D3D,color:#FFFFFF,stroke:#269B75,stroke-width:2px
    classDef human fill:#604A20,color:#FFFFFF,stroke:#D69B36,stroke-width:2px
    classDef integration fill:#42336A,color:#FFFFFF,stroke:#9575CD,stroke-width:2px
    classDef environment fill:#343D49,color:#FFFFFF,stroke:#8293A7,stroke-width:1px

    class A_REPO,A_MODEL,A_RULES,A_EVALUATORS,A_IMPACT,A_AGGREGATOR,A_REPORT,A_INTERFACE aegis
    class OBJECTIVE,PLANNING,CONTRACTS,GOVERNANCE,COORDINATOR,DECISIONS,BA,ARCH_AGENT,QA_AGENT,SPECIALISTS,TASK_EXEC,CAPABILITIES,LOCAL_GIT,GIT_COORD,GITHUB,AZURE,PROVIDER_CAPS archena
    class ARCH,QA_AUTH,BUSINESS human
    class EVAL_REQUEST,EVIDENCE_ADAPTER,EVIDENCE integration
    class REPO,CI,ARTIFACTS,FINAL_REVIEW,MERGE_AUTH environment
```

## 3. Product ownership and boundaries

### 3.1 Aegis — independent architecture intelligence and governance

Aegis owns repository intelligence and deterministic evaluation. Its responsibilities include:

- Source discovery and semantic analysis.
- Architecture modelling: components, layers, boundaries, dependencies and relationships.
- Architecture governance inputs, including ADRs, policies, constraints and rules.
- Deterministic architecture, quality, security, maintainability and framework-aware evaluation.
- Change and impact analysis across repository revisions.
- Evidence aggregation, including findings, metrics, coverage, limitations and provenance.
- Production of its existing machine-readable, AI-consumable JSON reports.
- Exposing its capabilities through its existing application and future or existing CLI/API interfaces.

Aegis must remain useful without ArchenaAI. Its evaluators and governance logic must not become mutable agent-owned logic inside ArchenaAI. An external orchestrator may request evaluations and consume their reports, but it must not silently alter evaluator semantics or rewrite findings.

Aegis findings must retain their evidential character. A verified violation, a potential violation, insufficient evidence and a compliant result are materially different outcomes. Incomplete coverage or unsupported constructs must not be presented as proof of compliance.

### 3.2 ArchenaAI — governed engineering orchestration

ArchenaAI owns the engineering lifecycle and the coordination of agents and capabilities. Its responsibilities include:

- Engineering objectives, planning and requirements.
- Structured task contracts defining scope, dependencies, risks and acceptance criteria.
- Specialist-agent delegation and coordination.
- Architecture reasoning and evidence-backed proposals.
- Independent QA workflow coordination.
- Runtime policy evaluation and authorization enforcement.
- Governed repository and tool execution.
- Git lifecycle management across supported hosting providers.
- Build, test, PR-readiness and remediation workflows.
- Human decision checkpoints and auditability.

ArchenaAI consumes Aegis reports as independent evidence. The Architecture Agent may interpret and reason about findings, challenge existing architecture and propose changes, but it must distinguish repository facts supported by Aegis from its own hypotheses and recommendations.

ArchenaAI must not declare an Aegis finding resolved merely because an agent claims to have fixed it. The relevant repository revision must be evaluated again, and the resulting evidence must be inspected.

## 4. Why Git belongs in both products — with different responsibilities

Git is relevant to both products because both need to understand repository change. That does **not** mean both products should own the same Git lifecycle implementation.

The architectural distinction is between **Git-aware evaluation** in Aegis and **Git lifecycle orchestration** in ArchenaAI.

### 4.1 Aegis: Git-aware analysis and change evaluation

Aegis needs Git context to establish what changed, what the evaluation is about, and how findings relate to a known repository state.

The relevant Aegis capabilities are:

- Identify and analyse immutable repository revisions.
- Compare a proposed revision with its baseline.
- Discover changed files and relevant surrounding context.
- Trace change impact through architectural components and dependency relationships.
- Evaluate the resulting state against architecture rules, ADRs and constraints.
- Associate findings with the exact revision and, where applicable, the base/head comparison.
- Preserve evaluator versions, evidence, coverage and provenance so that results can be interpreted and reproduced.

This is why Git belongs in Aegis: **architecture evaluation without reliable revision context cannot reliably answer whether a particular change introduced, removed or affected an architectural condition.**

Aegis should be able to evaluate a repository revision supplied by a developer, CI pipeline, PR integration or another orchestrator. It should not need to own the developer's branch strategy, commit creation, PR conversations, reviewer assignment or merge operations.

Aegis may use Git metadata and diff information, or integrate with repository/hosting APIs where necessary for evaluation. Those are analysis inputs and evaluation integrations, not ownership of the engineering workflow.

### 4.2 ArchenaAI: governed Git lifecycle management

ArchenaAI needs Git because its agents are expected to participate in the engineering lifecycle, not merely generate recommendations.

The orchestration platform must be able to coordinate and govern operations such as:

- Inspecting repository state and changes.
- Creating and managing working branches.
- Enforcing commit conventions and meaningful commit messages.
- Grouping changes into coherent commits.
- Publishing branches and creating or updating pull requests.
- Retrieving provider checks, review states and PR metadata.
- Coordinating remediation and subsequent evaluation.
- Preparing PR-readiness assessments.
- Performing merge-related operations only when the required policy and authorization conditions are satisfied.

This is why Git belongs in ArchenaAI: **the orchestration system needs a controlled mechanism to turn authorized engineering decisions into traceable repository changes and provider workflows.**

Git operations must be governed capabilities, not unrestricted shell access granted to an agent. The Control Plane and runtime policy determine which operations are permitted, on which repository and branch, under which task authorization and constraints.

### 4.3 Why this is not duplicated functionality

| Concern | Aegis | ArchenaAI |
|---|---|---|
| Read repository and revision metadata | Evaluation input | Workflow capability |
| Compare base and head | Analyses change impact | Coordinates the comparison request |
| Inspect changed files | Evaluates architectural consequences | Directs agent review and task scope |
| Create branches | Not an ownership responsibility | Owns lifecycle orchestration |
| Create commits | Not an ownership responsibility | Owns lifecycle orchestration |
| Enforce commit discipline | May evaluate repository evidence where relevant | Enforces workflow policy |
| Create and manage PRs | Consumes PR/revision context where integrated | Owns provider workflow |
| Evaluate architecture | Owns deterministic evaluation | Consumes Aegis evidence |
| Decide architectural direction | Does not authorize business/architectural decisions | Presents proposals for Architect decision |
| Authorize merge | Does not authorize merge | Enforces designated authorization and provider policy |

The intended flow is therefore:

1. ArchenaAI obtains repository and PR context through its Git lifecycle capability.
2. ArchenaAI requests an evaluation for the exact base and proposed revisions.
3. Aegis analyses the requested revision or change and produces its existing AI-consumable JSON report.
4. ArchenaAI validates and consumes that report through its integration boundary.
5. The Architecture Agent reasons over the evidence and prepares a decision package.
6. The designated human authority approves, rejects or requests revision of architectural direction.
7. Authorized engineering work is executed within its approved scope.
8. Aegis evaluates the resulting revision again.
9. ArchenaAI coordinates independent QA review, PR readiness and the authorized provider workflow.

Aegis is the evaluator; ArchenaAI is the lifecycle orchestrator. Each can evolve independently.

## 5. Git lifecycle architecture inside ArchenaAI

The Git capability should be provider-neutral at the domain boundary while remaining honest about provider differences.

The conceptual separation is:

- **Local Git engine:** repository-local operations such as status, diff, branch and commit management.
- **Git lifecycle coordinator:** workflow orchestration, policy checks, task correlation and lifecycle state.
- **Provider adapters:** remote hosting operations for GitHub and Azure DevOps.
- **Provider capability discovery:** explicit representation of which operations and metadata each provider supports.
- **Governance policy:** authorization, scope, commit discipline, branch rules and merge conditions.

GitHub and Azure DevOps must not be treated as interchangeable implementations with identical capabilities. The abstraction should expose common concepts where semantics genuinely align, and provider-specific capabilities where they do not. Unsupported operations must be reported honestly rather than simulated or silently degraded.

### 5.1 Commit discipline

Git lifecycle automation must preserve the established commit discipline:

- Commit subject format: `[Action] [Scope] Summary`.
- Commit body explains context, rationale, impact and relevant implementation decisions.
- Changes are grouped into coherent, reviewable commits.
- Commits remain within the approved task scope.
- Unrelated changes are not silently included.
- Squash or merge operations occur only after required checks and explicit authorization where policy requires it.

Automation should remove repetitive mechanical work, not weaken the quality of repository history or the authority model.

### 5.2 Authorization boundaries

An agent's ability to propose a Git operation does not imply permission to execute it.

The runtime must evaluate the requested operation against:

- The identity and role of the requesting agent.
- The active task and its approved scope.
- Repository, branch and target constraints.
- Applicable commit and review policies.
- Required checks and review states.
- The authorization required for the specific operation.

Branch creation or routine commits may be policy-authorized within an approved task. Scope expansion, architectural exceptions and merge operations requiring human approval must remain gated. The provider adapter executes only after the coordinator has established that the operation is authorized.

## 6. Aegis integration boundary

ArchenaAI should consume Aegis through its existing AI-consumable JSON reporting capability. The integration must begin by inspecting and reusing the actual report schema; it must not introduce a second report format merely to restate information Aegis already emits.

The integration adapter is responsible for the boundary concerns that are genuinely needed, such as:

- Invoking or connecting to the supported Aegis interface.
- Supplying repository identity, immutable revision and evaluation scope.
- Validating the returned report against the actual supported schema.
- Preserving report provenance and evaluator metadata.
- Making findings and limitations available to the appropriate agents.
- Handling unsupported schema versions and evaluation failures explicitly.

Any future schema evolution should be additive or versioned with a deliberate compatibility policy. The adapter must not discard evidence, invent confidence, reinterpret a potential finding as a verified violation, or convert missing coverage into a clean result.

The exact contract and adapter design should be based on the existing Aegis JSON report implementation, not assumptions made from this target diagram.

## 7. Governed engineering lifecycle

The combined workflow is intended to support a complete, evidence-driven PR lifecycle:

1. **Objective and planning:** ArchenaAI receives an engineering objective and produces structured requirements, tasks, risks and acceptance criteria.
2. **Repository and PR context:** the Git lifecycle coordinator identifies the relevant repository state, branch and immutable revisions.
3. **Architecture assessment:** the Architecture Agent requests Aegis evaluation and examines the resulting evidence.
4. **Decision package:** ArchenaAI presents the problem, supporting evidence, impact, alternatives and recommendation to the Architect.
5. **Authorization:** the Architect approves, rejects or requests revision of architectural direction. The runtime records and enforces the authorization.
6. **Implementation:** specialist agents execute only the authorized work, using governed capabilities and established commit discipline.
7. **Verification:** build and test workflows execute; Aegis evaluates the updated revision.
8. **Independent QA:** the QA Agent assists with evidence and review but must consult the QA Engineer or Lead for official QA decisions.
9. **PR readiness:** ArchenaAI consolidates architecture evidence, QA disposition, required provider checks and outstanding risks.
10. **Merge authorization:** merge-related actions are executed only when the applicable human authorization and repository policies are satisfied.

Aegis evaluation, automated tests, agent recommendations and provider checks are inputs to the decision. None independently grants architectural, QA or merge authority.

## 8. Evidence, uncertainty and re-evaluation

The architecture must preserve the distinction between deterministic evaluation and absolute correctness.

- Aegis findings are evidence produced by specific evaluators under a known analysis scope.
- Coverage and unsupported areas must remain visible.
- Potential findings must not be presented as confirmed violations.
- An absent finding is not proof of compliance if the relevant construct was not analysed.
- Reports must be associated with the revision they describe.
- A remediation claim must be followed by evaluation of the resulting revision.
- Cached evaluation results must be invalidated or re-evaluated when relevant repository content, evaluator versions, rules or analysis configuration changes.

ArchenaAI agents may explain, challenge or propose action based on the evidence. They may not alter the evidence record or silently override Aegis findings.

## 9. Implementation status and roadmap

This document defines the target architecture. It does not assert that every proposed integration is implemented.

The roadmap should be tracked independently in each product, with cross-product milestones agreed at the integration boundary.

### Aegis workstream

1. Complete and validate evaluator capabilities and correctness gaps.
2. Review the existing JSON report schema against integration needs; extend only where a demonstrated gap exists.
3. Establish reliable revision-aware and baseline/head evaluation.
4. Provide a stable standalone CLI interface over existing evaluation capabilities.
5. Integrate with CI and hosting context where required for analysis.
6. Validate reproducibility, coverage, provenance and uncertainty semantics.

### ArchenaAI workstream

1. Preserve and mature the existing Control Plane, Execution Plane, structured task contracts and runtime authorization model.
2. Implement the Aegis integration adapter against the existing JSON report contract.
3. Introduce the provider-neutral Git lifecycle domain and coordinator.
4. Implement the local Git engine and GitHub/Azure DevOps adapters with explicit capability discovery.
5. Enforce commit discipline, branch constraints and operation-specific authorization.
6. Integrate evidence-backed Architecture Agent decisions and independent QA authority checkpoints.
7. Demonstrate the complete PR lifecycle, including remediation, re-evaluation and governed PR readiness.

### Cross-product acceptance criteria

- Aegis remains independently usable without ArchenaAI.
- ArchenaAI consumes Aegis's existing reports without duplicating its evaluator logic.
- Every evaluation is tied to an identifiable repository revision and declared scope.
- Findings retain their evidence, provenance, coverage and uncertainty.
- GitHub and Azure DevOps operations are performed through explicit provider adapters.
- Provider capability differences are represented rather than hidden.
- Git operations are authorized by ArchenaAI policy and task scope.
- Commit history follows the established commit discipline.
- Architectural decisions remain with the Architect.
- Official QA decisions remain with the designated QA authority.
- Aegis re-evaluates the resulting revision before findings are considered resolved.
- Merge operations remain subject to required checks, repository policy and authorization.

## 10. Architectural decision summary

The combined design deliberately avoids turning Aegis into an ArchenaAI internal library or turning ArchenaAI into a second architecture evaluator.

**Aegis answers:** What can we establish about this repository and the proposed change?

**ArchenaAI answers:** Given the evidence, requirements and constraints, what engineering work should happen, who should perform it, and which actions are authorized?

**The designated human authorities answer:** Is the proposed direction acceptable, and which decisions are approved?

Git is present in both products because repository change is central to both evaluation and execution. Its responsibilities are not duplicated: Aegis uses Git context to evaluate changes; ArchenaAI governs and orchestrates the Git lifecycle.

This separation preserves independent product value while enabling a tightly integrated, evidence-driven engineering workflow.
