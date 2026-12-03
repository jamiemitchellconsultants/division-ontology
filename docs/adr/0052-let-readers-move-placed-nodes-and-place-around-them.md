---
status: accepted
date: 2026-12-03
feature: 305
---

# 0052 — Let readers move placed nodes, and place new ones around them

Feature: docs/features/rearrange-and-save-graph-layout/

## Context

ADR 0047 places each new node beside a placed neighbour, checked against an occupancy grid, and never moves a placed node. Nodes are not grabbable today. Readers must now drag nodes, move them by keyboard and by **Move** then click (B1, B4, WCAG 2.5.7), and select and move several at once (B3). Expansion must never move a held node (B2, Q3), and restored arrangements must place new entities around saved ones (B14, B21). The vision's research names Cytoscape's preset layout, locking, and the fcose and layout-utilities add-ons as options.

## Decision

Nodes become grabbable. Every way of moving a node ends in one hold call. It sets the node's position, marks it held, records it in the layout memory (ADR 0051) and moves its cell in the occupancy grid. Restored positions are applied with Cytoscape's preset layout. Held nodes count as placed nodes, so ADR 0047's placement already goes around them, unchanged. Box selection is shift-drag on empty canvas, and plain drag on empty canvas still pans. Keyboard moves use the arrow keys on the selected node, with shift for a larger step.

This extends ADR 0047, whose placement rule stands: automatic placement never moves a placed node.

## Consequences

- No new browser dependency, and no change to the pinned Cytoscape module.
- Only the reader moves a drawn node, which keeps #277's stability measure (Q6 there) true.
- A moved node can leave its neighbours far away. The reader is expected to move those too.

## Alternatives considered

- **fcose or layout-utilities to place new nodes around fixed ones.** They would give better incremental layouts, but they add dependencies and can move unfixed nodes, which conflicts with ADR 0047's never-move rule.
- **Lock held nodes and run a built-in layout on the rest.** That moves the reader's unheld nodes on every batch, which #277 forbids.
