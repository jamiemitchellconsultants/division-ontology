---
status: accepted
date: 2026-12-03
feature: 305
---

# 0051 — Keep held positions in a layout memory for the open explorer

Feature: docs/features/rearrange-and-save-graph-layout/

## Context

ADR 0046 holds one loaded graph per exploration, and starts a new exploration on a direction change, **Reload**, a contribution save, or Back to an earlier exploration, which releases everything. The user decided that positions the reader has moved or restored must survive all of those (B6) and following and Back (B5), for as long as the explorer is open. **Undo reset** needs the positions from before a reset (B7).

## Decision

A layout memory in the browser holds held positions, keyed by published identity, for the life of the explorer page. It is separate from the exploration store and is not released when an exploration ends. A new exploration draws any returning held entity at its held position, and places other entities around them. Opening an arrangement replaces the memory's contents with its positions. **Reset layout** moves the contents aside for **Undo reset** until the next move, save or departure. Leaving the explorer page discards the memory.

This extends ADR 0046: the loaded graph is still released and fetched again per exploration, and only positions outlive it.

## Consequences

- A contribution save or direction change never loses layout work.
- After a direction change, held entities that the new direction does not reach take up no space until they return.
- Unsaved positions do not survive leaving the page. B15 warns before that happens.

## Alternatives considered

- **Keep positions in the exploration store.** They would be lost on every restart, which the user ruled out.
- **Persist the memory in browser storage.** Positions would survive leaving the page, but B6 limits them to the open explorer, and saved arrangements already cover keeping them.
