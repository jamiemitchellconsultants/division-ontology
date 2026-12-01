---
status: accepted
date: 2026-12-01
feature: 277
supersedes: [0023]
---

# 0047 — Place new nodes beside placed neighbours without moving them

Feature: docs/features/incremental-graph-expansion/

## Context

ADR 0023 renders the explorer with a local, pinned Cytoscape module behind a small Blazor interop, with native HTML controls for keyboard use, and places neighbours on expanding rings of stable slots around a single focus. A wide view grows outward over many hops: nodes already drawn must never move (B4, Q6), new hops arrive in small steps (B4), labels too small to read hide (B11), busy nodes carry a marker (B9), and the scheduler needs to know which loaded nodes lie inside the expansion area and when the reader has stopped moving (B6, B7, B18). Interaction must stay responsive up to the cap (Q2).

## Decision

Keep Cytoscape as a pinned local module behind the scoped interop, with Blazor owning API calls, selection and commands, and native HTML for the neighbour list, status and controls, as ADR 0023 decided. Replace its single-focus ring placement with deterministic **neighbour-anchored placement** in `graph-diagram.mjs`, and give the module the geometry the scheduler needs.

- **Placement.** A new node is placed beside its first already-placed neighbour, on a ring around that anchor, in the free slot nearest the direction pointing away from the anchor's own anchor, so the graph grows outward. Slots are checked against an occupancy grid so new nodes do not overlap. No layout ever moves a placed node, and no third-party layout extension is added.
- **Small steps.** Arriving nodes and edges are added in one `cy.batch()` per animation frame, up to a fixed number per frame.
- **Level of detail.** Labels use `min-zoomed-font-size` so they hide when too small to read. Edges without a parallel twin draw straight; parallel edges keep separate curves and hit targets.
- **Busy marker.** A busy node shows a "more to load" badge that dispatches the existing **Load more** for that node. Traversal responses carry no relationship totals, so no count is shown; a total belongs with the batch expansion endpoint ([#289](https://github.com/jamiemitchellconsultants/division-ontology/issues/289)), after which the badge can read "+N more".
- **Geometry for the scheduler.** After each placement batch and when the viewport settles (no viewport event for a short delay; 250 ms is advisory, not a requirement), the module reports to Blazor the ids of unexpanded nodes inside the expansion area, computed from `cy.extent()` grown by one view width and height on each side.
- **Measurement hooks.** The module records performance marks for first view and expansion stopped, and the longest gap between a pan or zoom input and the next drawn frame, for acceptance (ADR 0048).

The neighbour list continues to show the focus's direct connections only (B17).

## Consequences

Placement is deterministic, so regression tests can assert positions and Q6 can compare them directly. The graph grows like a tree from the focus and may be less compact than a force-directed layout; dense regions can look crowded at the edges of a hop. The interop gains two calls (area candidates, viewport settled) and a few display fields (busy, expansion state). ADR 0023's file is not edited, because the feature gate rejects edits to another feature's ADR ([#290](https://github.com/jamiemitchellconsultants/division-ontology/issues/290)); this ADR's `supersedes` records the replacement, and everything ADR 0023 decided other than placement stands.

## Alternatives considered

- **fcose or cola, run incrementally with fixed nodes.** More compact layouts, but a new pinned dependency, non-deterministic results, and a risk of moving nodes the reader is looking at. Rejected.
- **cytoscape-layout-utilities `placeNewNodes`.** Close to the chosen placement, but adds a dependency for logic the module can own in a few dozen lines, and its overlap handling is not guaranteed. Rejected.
- **The WebGL renderer.** Helps only at thousands of nodes, is still an experimental preview, and drops curved parallel edges. Rejected while the cap is 1,500.
