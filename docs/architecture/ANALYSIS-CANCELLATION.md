# Analysis Cancellation

## Contract

An analysis session has one terminal outcome:

- `Completed`: all analysis stages and report finalization completed successfully.
- `CompletedWithWarnings`: reserved for successful completion with explicitly represented warnings.
- `Failed`: analysis terminated because of an unexpected execution error.
- `Cancelled`: the caller requested cancellation through the session's `CancellationToken`.

Cancellation is not a failure. The SDK represents it through `AegisAnalysisStatus.Cancelled` and `AegisAnalysisSessionResult.Cancelled()`. A cancelled result has no report or project context and must not be projected as a successful report.

## Ownership and propagation

The WPF `MainViewModel` owns the `CancellationTokenSource` for the active analysis operation. It:

1. Creates one source after acquiring the existing single-analysis semaphore.
2. Exposes `CancelAnalysisCommand` only while an analysis is active; the toolbar displays `Cancelling...` while cancellation propagates.
3. Starts the runner away from the WPF dispatcher so synchronous discovery cannot block the Cancel command, while preserving dispatcher-marshalled progress updates.
4. Passes the token to `AegisArchitectureAnalysisRunner.RunSessionAsync`.
5. Marks the UI as cancelling while cooperative cancellation and worker cleanup complete.
6. Disposes the source and releases the semaphore in the operation's `finally` block.

The runner propagates the token through policy loading, project-context discovery, semantic analysis, rule execution, persistence, and report comparison. Project-context discovery checks cancellation before traversal, at governed-file enumeration boundaries, and between major synchronous detector stages. Cancellation is translated to the explicit `Cancelled` session result only when the supplied token was actually requested; unrelated exceptions remain `Failed`.

## Worker lifecycle

Language workers receive the same cancellation token at their adapter boundary. The Java and Kotlin worker clients stop their supervised JVM process when an operation exits exceptionally; the process supervisor attempts graceful shutdown and then terminates the complete process tree if the worker does not exit within its bounded shutdown interval. Python and TypeScript worker clients terminate their per-operation process on cancellation.

The semantic pipeline owns its execution context with `await using`, ensuring execution-scoped compiler artifacts are disposed when cancellation unwinds the pipeline.

## UI and report integrity

The Cancel analysis action is enabled only during an active run and becomes non-executable once cancellation has been requested. The UI displays the cancellation state separately from failure. The main view model replaces the current report and refreshes dashboards only after a successful result, so a cancelled run does not overwrite the last successful in-memory report.

Cancellation remains cooperative: synchronous discovery or evaluator work that does not observe a token can only stop at the next cancellation check. New long-running stages and worker adapters must accept and propagate the caller's token rather than creating detached work.
