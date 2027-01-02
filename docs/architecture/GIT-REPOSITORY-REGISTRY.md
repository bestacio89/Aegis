# Persistent Local Repository Registry

## Purpose and scope

The repository registry persists the local repository inventory discovered by the Git CLI adapter. It gives the application a durable, Git-independent view of repositories selected by the architect.

This checkpoint adds persistence only. It does not introduce configured discovery roots, automatic startup scanning, a WPF explorer, analysis handoff, repository deletion, or Git hosting/PR enforcement.

## Responsibility boundaries

```mermaid
flowchart LR
    Discovery["ILocalRepositoryDiscovery"] --> Found["DiscoveredRepository"]
    Found --> Contract["IRepositoryRegistry"]
    Contract --> Adapter["RepositoryRegistry"]
    Adapter --> Db["AegisDbContext"]
    Db --> Table[("Repositories")]
    Contract --> Snapshot["RegisteredRepository"]
```

- **Shared contract:** `Aegis.Shared.Repositories` owns `IRepositoryRegistry`, `RegisteredRepository`, and `RepositoryRegistryStatus`. No EF Core or Git process types cross this boundary.
- **Infrastructure implementation:** `RepositoryRegistry` owns canonical identity resolution, persistence, and entity-to-contract mapping.
- **Persistence:** `RepositoryEntity` and the `Repositories` table are independent of `ReportEntity`, `RuleResultEntity`, and analysis-session lifecycle.
- **Composition:** `AddAegisInfrastructure` registers the registry as scoped to the DbContext lifetime. Git discovery remains a stateless singleton.

## Identity rules

The registry derives identity only from local filesystem metadata:

| Repository kind | Identity path | Registration behavior |
| --- | --- | --- |
| Normal working tree | Canonical working-tree path | One registration per working tree |
| Linked worktree | Its own canonical working-tree path | Separate registration, even when common Git directory is shared |
| Bare repository | Canonical Git directory path | One registration; working-tree path remains null |

Paths are made absolute and trailing directory separators are removed without changing filesystem root paths. On Windows, identity hashing is case-insensitive; on case-sensitive platforms, path case is preserved.

The full canonical path is stored as text. A SHA-256 hash of the platform-normalized identity is stored in a fixed-length column and protected by a unique database index. This avoids indexing potentially long filesystem paths while preserving the original identity for diagnostics and inspection.

Remote URLs and common Git directories are not identity keys. Remote URLs can change or be absent, and a common Git directory is intentionally shared by linked worktrees.

A non-bare repository without a resolved working-tree path is rejected. A bare repository with a working-tree path is also rejected; contradictory discovery metadata must not be persisted.

## Registration and lifecycle

`RegisterOrUpdateAsync` is idempotent:

1. Resolve the canonical identity and fixed-length identity key.
2. Load an existing record by its unique key.
3. Insert a new record or update the metadata and last-discovered timestamp.
4. Set the status to `Active`.
5. Preserve `FirstDiscoveredAt` when refreshing or reactivating a record.

The database unique index is the concurrency authority. If two independent contexts race to insert the same identity, the losing insert recovers only from PostgreSQL unique-violation SQLSTATE `23505`, detaches its failed Added entity, reloads the winning row, and applies the discovery update. Other provider/database failures are not treated as races; if no row with that identity exists, the original persistence exception is propagated.

`MarkStaleAsync` is an explicit operation. It changes a known record to `Stale` and never deletes it. Rediscovery of the same identity reactivates that record.

The registry does not infer that a repository moved merely because a different path appears. A moved repository is registered as a new identity; the old record remains until explicitly marked stale. Git does not provide a universal immutable local repository identifier that would make path relocation correlation reliable.

The registry does not automatically mark unseen records stale. Current discovery results do not prove that every configured root was fully inspected; inaccessible directories, traversal limits, and partial failures can make an apparently absent repository merely unobserved. Root-scoped completeness and reconciliation belong to a later checkpoint.

## Persistence schema

The `Repositories` table contains:

- `IdentityKey`: unique SHA-256 identity key.
- `IdentityPath`: canonical identity path.
- `WorkingTreePath`: nullable for bare repositories.
- `GitDirectoryPath` and `CommonGitDirectoryPath`: distinct Git metadata locations.
- `IsBare` and `IsLinkedWorktree`: repository-kind metadata.
- `Status`: string-converted `Active` or `Stale`.
- `FirstDiscoveredAt` and `LastDiscoveredAt`: UTC discovery timestamps.
- Franz.Common entity audit and soft-delete fields.

Indexes:

- Unique `IdentityKey`.
- `Status, LastDiscoveredAt` for lifecycle/inventory queries.

The migration creates only the new `Repositories` table and indexes. It does not alter or backfill analysis records.

## Operational and failure behavior

- Cancellation is propagated to EF Core async operations.
- Unique-key collisions are recovered only when the competing row can be reloaded.
- Unrelated database failures propagate unchanged.
- Missing IDs passed to `MarkStaleAsync` return `false`.
- Stale records remain queryable through `GetAllAsync`; no automatic deletion or cleanup is performed.
- Registry operations are scoped to a DbContext and must not be invoked concurrently on the same scoped instance.

## Validation

Infrastructure tests cover:

- First registration and idempotent refresh.
- Preservation of first-discovered timestamps.
- Separate linked-worktree registrations sharing a common Git directory.
- Bare-repository identity and null working-tree path.
- Explicit stale transition and reactivation on rediscovery.
- Unknown registration IDs.
- Rejection of contradictory non-bare metadata.
- Relational persistence using an isolated in-memory SQLite provider.

Production uses PostgreSQL only. The PostgreSQL migration must be applied and rolled back against the local Aegis database before the checkpoint is considered operationally complete. SQLite is test-only and does not replace PostgreSQL migration validation.
