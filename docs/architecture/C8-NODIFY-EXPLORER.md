# C8 — Nodify-backed hierarchical system exploration

## Responsibility boundary

The System Topology view uses Nodify as a WPF canvas and interaction framework. Nodify does not own architecture semantics, classification, evidence, identity, layout policy, or governance decisions.

\`\`\`mermaid
flowchart TD
    A["Canonical Aegis architecture context"] --> B["System Landscape projection"]
    B --> C["ArchitectureExplorerProjectionBuilder"]
    C --> D["Immutable explorer hierarchy"]
    D --> E["ArchitectureExplorerLayout"]
    E --> F["Nodify WPF surface"]
    F --> G["Aegis-owned selection and breadcrumb navigation"]
    G --> H["Aegis architecture inspector"]
    I["Relationship Ledger"] -. "authoritative dependency evidence" .-> H
\`\`\`

The explorer is a presentation projection of the existing System Landscape. It does not create or reinterpret graph relationships.

## Supported hierarchy

The first integration exposes only structure already resolved by Aegis:

- Assessed project root.
- Logical components and their declared parent/child hierarchy.
- Code containers assigned through unique architectural membership.
- A separate unresolved-responsibility collection.
- Separate build-module and external-resource collections.

Build modules are build structure, not C4 Containers. External resources do not imply deployment placement or runtime reachability. No deployment/runtime level is presented until Aegis has evidence to support it.

## Identity and uncertainty

Every displayed source element retains its existing Aegis identity. Logical component nodes preserve their contributing component IDs; code-container nodes preserve their code-container IDs.

Unresolved responsibility remains explicit and independently navigable. A missing parent remains described as unresolved. The explorer does not manufacture ownership to make the hierarchy visually complete.

The Relationship Ledger remains authoritative for individual dependency relationships and their evidence occurrences. This first explorer intentionally renders no dependency or communication connectors.

## Deterministic layout

\`ArchitectureExplorerLayout\` sorts the currently visible sibling set by category, case-insensitive name, and ordinal identity. Positions are then assigned by a fixed three-column grid.

The layout is viewport-aware but deterministic: the available canvas width selects a bounded column count and card width, while available height distributes rows within bounded spacing. Identical hierarchy and viewport dimensions produce identical positions. Invalid transient measurements are ignored by the view model. The layout is independent of collection enumeration, UI selection, timing, and Nodify interaction state. Navigating into a node changes the visible level, not the underlying hierarchy or identity.

## Read-only interaction contract

The Nodify \`ItemContainer\` has \`IsDraggable=false\` and \`IsSelectable=false\`. Selection and navigation are handled by Aegis-owned WPF commands. The view creates no connectors, pending connections, or connection mutation commands.

Pan and zoom remain canvas navigation operations. They do not modify canonical architecture data or persist graph positions.

## Future C8 work

This checkpoint establishes the Nodify presentation boundary and first hierarchical navigation path. It does not yet claim full C4 conformance, semantic zoom, deployment topology, graph virtualization, or validated performance at large enterprise scale.

Subsequent C8 checkpoints must retain the same invariants:

1. Same canonical input produces the same explorer hierarchy and node ordering.
2. Collapsing, drilling down, or filtering never changes classification or evidence.
3. Unresolved and conflicting observations remain visible or explicitly counted.
4. Nodify types remain confined to the WPF presentation boundary.
5. The Relationship Ledger remains authoritative for dependency evidence.

## C8-A2 — enterprise system-map visual grammar

The explorer uses an explicit WPF presentation kind to select a visual treatment. This is not a canonical architecture classification and does not introduce new semantic evidence.

| Presentation kind | Visual distinction |
| --- | --- |
| System root | Prominent assessment identity and inventory summary in the view header |
| Logical component | Structural architecture card |
| Code container | Compact technical card with implementation and classification detail |
| Collection | Framed navigable group |
| Unresolved responsibility group and code container | Explicit warning surface and border treatment |
| Build module | Build-structure surface |
| External resource | Separate resource surface |

The visual grammar combines shape, border weight, spacing, category labels, and semantic theme tokens. Colour is supplementary and never the sole carrier of meaning. All colours are shared theme resources; the view contains no hard-coded application colours.

Presentation kind is assigned only from the existing System Landscape source collection. The explorer does not infer a C4 level, ownership, deployment placement, or runtime behavior. Node identity, child membership, contributing element IDs, and Relationship Ledger evidence remain unchanged.

The deterministic layout uses presentation kind as its first ordering key, followed by category, case-insensitive name, and ordinal identity. Identical input hierarchy and viewport dimensions therefore retain stable ordering and positions.
