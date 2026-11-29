# Configuration Policy Lifecycle

Aegis policy documents remain JSON files, and the existing typed policy CLR models remain the authoritative schema. The Configuration workspace is an editor for those models; it does not introduce a parallel policy-definition format.

## Validation

Before a save is accepted, the workspace:

1. Validates each edited setting using its resolved CLR property type.
2. Rejects property paths that do not resolve to writable policy properties.
3. Reconstructs each complete candidate policy document.
4. Deserializes the candidate against the policy model with unknown-member rejection enabled.
5. Rejects unknown root sections and incompatible values before writing any file.

Dictionary keys remain data and are validated against the declared dictionary value type. They are not treated as policy model property names.

The current checked-in `dependency.policy.json` contains legacy settings that are not declared by `DependencyPolicy` (including `DisallowUnpinnedVersions` and `DetectVersionDriftAcrossProjects`). C4 reports these as schema errors and blocks saving that document rather than pretending those values are active. Other dirty policy documents can still be saved independently. Reconcile the dependency model, its actual evaluator consumers, and the persisted document in a separate policy-contract checkpoint.

JSON null is preserved as null when an unrelated setting is edited. It is not converted into the string literal "null".

## Save All and recovery

Save All validates every loaded document before persistence. For dirty documents it then:

1. Captures a SHA-256 fingerprint when the document is loaded and compares it with the current file to detect external edits.
2. Builds every candidate document and stages all replacement content and recovery copies in the destination directory.
3. Rechecks each source fingerprint immediately before replacing that file.
4. Replaces each file atomically on its filesystem using a same-directory replacement.
5. Marks documents clean only after every replacement and committed fingerprint succeeds.

If a replacement fails, already-replaced files are restored in reverse order from their staged copies. If restoration itself fails, the workspace reports the affected files and retains their recovery backups.

This is recoverable multi-file persistence, not a crash-atomic transaction across independent files. A process or machine failure between individual file replacements can still leave a partially updated set. The staged backups are retained only when rollback cannot complete; operators should preserve them until recovery is resolved.

If a file changes outside Aegis after it was loaded, Save All refuses to overwrite it. The in-memory edits remain dirty so the user can inspect or copy them before reloading the external version.

## Runtime activation

Policy providers are reloaded when a new analysis scope resolves its aggregate policy. Each analysis receives one scoped policy snapshot. Saving a policy affects the next analysis; it does not mutate policy objects already captured by an in-progress analysis.

A singleton SDK-owned `PolicyConfigurationGate` serializes the short reload-and-bind operation with the complete WPF batch publication/rollback operation. The DI policy factory is synchronous, so it enters the `SemaphoreSlim` synchronously; the critical section contains no analysis execution or other long-running work. A new analysis scope waits until the save batch either completes or rolls back, preventing it from observing a mixture of policy-file versions. Existing analysis scopes retain their already-captured snapshots and do not acquire the gate again.

The SDK and WPF regression tests verify both sides of this coordination boundary, in addition to the file-backed snapshot isolation tests.
