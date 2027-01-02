# Local Git Repository Discovery

## Purpose and scope

The local repository discovery capability supplies normalized repository metadata to Aegis so an architect can identify and select working trees for later architecture analysis.

The discovery adapter remains responsible only for locating and resolving local repository metadata. Durable registration is handled by the separate [persistent repository registry](GIT-REPOSITORY-REGISTRY.md). Neither capability adds a WPF repository explorer, starts analysis, or enforces Git hosting and pull-request policies.

Repository discovery is independent of the architecture evaluation pipeline. It does not reuse `FileDiscoveryService`, inspect project manifests to infer repository identity, or write repository metadata into analysis report entities.

## Architecture and responsibility boundaries

```mermaid
flowchart LR
    Consumer["Application consumer"] --> Contract["ILocalRepositoryDiscovery"]
    Contract --> Adapter["GitCliLocalRepositoryDiscovery"]
    Adapter --> Process["Bounded Git CLI process"]
    Process --> Git["Installed Git executable"]
    Adapter --> Result["RepositoryDiscoveryResult"]
    Result --> Consumer
```

- **Shared contract:** `Aegis.Shared.Repositories` contains `ILocalRepositoryDiscovery`, `DiscoveredRepository`, `RepositoryDiscoveryDiagnostic`, and `RepositoryDiscoveryResult`. These types contain normalized values only.
- **Infrastructure adapter:** `Aegis.Infrastructure.Repositories.Git.GitCliLocalRepositoryDiscovery` owns Git invocation, command output interpretation, filesystem traversal, and process lifetime.
- **Composition root:** `AddAegisInfrastructure` registers the adapter as a singleton and binds `RepositoryDiscovery` configuration to `LocalRepositoryDiscoveryOptions`.
- **Registry consumer:** The persistent `IRepositoryRegistry` implementation consumes `DiscoveredRepository` and stores a Git-independent inventory. It must not reference Git process or output-format types.
- **Future WPF consumer:** The repository explorer may consume the shared discovery and registry contracts. It must not reference EF entities or Git process/output-format types.

Git CLI is the selected implementation instead of LibGit2Sharp. Git itself is authoritative for worktree and common-directory semantics; using the installed executable avoids introducing native Git library packaging and compatibility dependencies.

## Discovery behavior

The consumer supplies one or more filesystem roots to `DiscoverAsync`. Each root is normalized to an absolute path, and duplicate roots are ignored using the operating-system path comparer.

For each existing root, the adapter:

1. Asks Git to resolve the repository containing the root. This also handles a configured root that is a subdirectory inside a working tree.
2. Traverses directories iteratively to locate nested repository markers.
3. Resolves each candidate through Git rather than inferring a repository root from a directory name.
4. Enumerates linked worktrees using Git's porcelain worktree listing.
5. Normalizes and deduplicates working trees while preserving each worktree as a separate discovery result.
6. Returns repositories in deterministic path order with non-fatal diagnostics for inaccessible or unresolved locations.

Nested repositories are retained as independent repositories. The parent repository does not absorb or replace a nested repository's identity.

Directory traversal does not follow symbolic links, junctions, or other reparse points. The `.git` metadata directory itself is not traversed. Traversal stops at the configured maximum depth and reports a diagnostic rather than silently claiming complete discovery.

Bare repositories are recognized by their Git metadata layout and then confirmed by Git. They are represented with `IsBare = true` and a null working-tree path; Aegis does not invent a working tree for a bare repository.

## Repository identity and worktrees

`DiscoveredRepository` exposes three distinct paths:

- `WorkingTreePath`: the absolute root of the checked-out working tree; null for a bare repository.
- `GitDirectoryPath`: the absolute per-worktree Git metadata directory returned by `git rev-parse --absolute-git-dir`.
- `CommonGitDirectoryPath`: the absolute common Git metadata directory resolved from `git rev-parse --git-common-dir`.

For an ordinary repository, the Git directory and common directory resolve to the same location. For a linked worktree, the per-worktree Git directory differs from the common directory and `IsLinkedWorktree` is true.

Each linked worktree is a distinct working-tree selection, even though several worktrees share one common Git directory. Consumers must not use the common directory as the path passed to architecture analysis; the selected working-tree path is the analysis input.

## Process and security controls

The adapter invokes Git directly through `ProcessStartInfo.ArgumentList`:

- No shell is started.
- Paths are passed as individual arguments, never concatenated into a command string.
- Only fixed, read-only commands are used: `rev-parse` and `worktree list`.
- No project build scripts, hooks, package scripts, or repository-provided executables are run.
- Inherited `GIT_*` environment variables are removed before the process starts so ambient variables cannot redirect repository or object resolution.
- Interactive terminal prompting and optional Git locks are disabled.
- Standard output and standard error are drained asynchronously and retained only up to the configured per-stream character limit.
- Each Git process has a timeout. Cancellation or timeout terminates the complete child process tree.
- The adapter owns no long-lived process handles or mutable repository state between calls.

A missing Git executable, command timeout, malformed metadata, inaccessible directory, or traversal limit is reported as a diagnostic. Discovery does not silently substitute a guessed repository root.

## Configuration

Configuration is bound from the `RepositoryDiscovery` section. Defaults are:

| Setting | Default | Meaning |
| --- | --- | --- |
| `GitExecutablePath` | `git` | Executable name or fully qualified path |
| `CommandTimeout` | 10 seconds | Maximum duration of one Git command |
| `MaximumOutputCharacters` | 65,536 | Retained characters per output stream |
| `MaximumDepth` | 64 | Maximum directory depth below each supplied root |

Example:

```json
{
  "RepositoryDiscovery": {
    "GitExecutablePath": "git",
    "CommandTimeout": "00:00:10",
    "MaximumOutputCharacters": 65536,
    "MaximumDepth": 64
  }
}
```

The consumer owns the configured discovery roots. This checkpoint deliberately does not persist or invent default roots.

## Diagnostics

Diagnostics are non-fatal unless the caller cancels the operation. Current diagnostic codes include:

| Code | Meaning |
| --- | --- |
| `repository.root-invalid` | A supplied root is empty or cannot be normalized |
| `repository.root-unavailable` | The supplied root does not exist or is inaccessible |
| `repository.not-found` | No repository was found beneath the supplied root |
| `repository.git-unavailable` | The Git executable could not be started |
| `repository.git-timeout` | A Git command exceeded its time limit |
| `repository.metadata-invalid` | Git could not resolve required repository metadata |
| `repository.working-tree-unresolved` | A non-bare repository's working-tree root could not be resolved |
| `repository.worktree-list-failed` | Git could not enumerate linked worktrees |
| `repository.directory-unavailable` | A directory could not be inspected |
| `repository.depth-limit` | Traversal reached the configured maximum depth |

The diagnostic path identifies the root or candidate directory associated with the issue. Diagnostic messages may include bounded Git stderr details; consumers should display them as diagnostic text, not execute or interpret them.

## Cancellation and failure handling

The caller's cancellation token is checked before work begins, between roots, during directory traversal, and before each Git process. Every Git process is supervised with a linked cancellation/timeout token. Cancellation and timeout both kill the process tree and drain redirected output before returning or propagating cancellation.

Caller cancellation propagates as `OperationCanceledException`; it is not converted into a repository diagnostic. A timeout is a diagnostic so other configured roots can still be inspected.

## Operational guidance

Git must be installed and available on the application process PATH, or `RepositoryDiscovery:GitExecutablePath` must point to the executable. Verify availability with `git --version` in the same user context that launches Aegis.

If discovery reports `repository.git-unavailable`, verify the executable path and process permissions. If it reports `repository.git-timeout`, inspect filesystem responsiveness and adjust `CommandTimeout` only when the environment justifies it. A depth-limit diagnostic means discovery was incomplete; increase `MaximumDepth` or narrow the supplied root deliberately.

Aegis does not require repository credentials for these local, read-only commands. Remote hosting authentication and governance are outside this capability.

## Validation coverage

The Infrastructure integration tests exercise:

- A normal working-tree repository and its resolved Git/common directories.
- Nested repositories retained independently from their parent.
- Linked worktrees retained as separate working trees with a shared common directory.
- Bare repositories with no fabricated working-tree path.
- Non-Git roots without guessed repository metadata.
- Missing Git executable diagnostics.
- Cancellation before process execution.
- Process timeout with process termination.
- Mid-command caller cancellation with process termination.
- Bounded stdout/stderr retention while the child streams are drained.
- Removal of hostile inherited `GIT_*` environment variables.

### Deterministic process fixture

The hardening tests use the test-only `Aegis.GitProcessFixture` executable as the configured Git executable. It implements controlled wait, output-overflow, and environment-inspection modes. This keeps timeout and cancellation tests independent of Git repository size, filesystem latency, and machine-specific Git configuration.

The fixture is built as a project dependency and copied beside the Infrastructure test assembly, including its .NET runtime metadata. It is not referenced by production projects and is not included in the application composition root. The fixture uses only explicit test coordination environment variables; the adapter's environment sanitization removes inherited `GIT_*` variables before process startup.

The fixture deliberately emits an unsuccessful exit code for the output-overflow scenario so the adapter must convert the bounded output into a diagnostic. Tests assert the diagnostic indicates truncation and remains bounded. The adapter continues draining both redirected streams after the retention limit is reached, preventing child-process pipe deadlocks.

The timeout and cancellation tests retain an operating-system process handle obtained from the fixture's ready handshake before triggering or awaiting termination. They await that exact process handle with a bounded `WaitForExitAsync` operation; they do not poll a PID and repeatedly open and dispose transient process handles. The timeout test gives the fixture a 15-second command budget and a separate 10-second startup-handshake budget so slower CI apphost startup cannot consume the command-timeout window before the fixture is observable. This removes PID-reuse ambiguity and makes process-exit synchronization explicit before temporary-directory cleanup. The process-environment test temporarily sets hostile `GIT_DIR`, `GIT_WORK_TREE`, and `GIT_INDEX_FILE` values in the test process and verifies none reach the child. Infrastructure test parallelization is disabled because environment variables are process-wide mutable state; the tests restore the values they change in a `finally` block.

These tests verify process supervision and environment isolation without changing the production discovery contract or invoking repository-provided scripts.
