---
status: accepted
date: 2026-12-01
feature: 277
supersedes: [0022]
---

# 0046 — Hold one loaded graph per exploration

Feature: docs/features/incremental-graph-expansion/

## Context

ADR 0022 keeps one frame per focus, each with its own one-hop records, and a Back stack of those frames. In a wide view, following a node must keep everything loaded and fly to it (B19), nothing is unloaded within a view (B8), and the loaded graph is capped (B10, Q10). A frame per focus would duplicate the same records many times and could not share them across follows. Loaded graph is released on a direction change, reload or leaving the explorer (B8), and a contribution save restarts from the focus (U15).

## Decision

The browser holds one **exploration** per open explorer: a direction, a generation, the snapshot id it was loaded under, and one loaded graph of nodes and relationships keyed by stable identity, with each node's expansion state (unexpanded, expanding, expanded, busy with a kept cursor, or failed). The Back stack holds lightweight entries of focus, direction, viewport and selection over that shared graph.

- **Follow** pushes the current entry, changes the focus and keeps the exploration.
- **Back** to an entry with the same direction and generation restores its focus, viewport and selection without fetching. Back to an entry from an earlier exploration starts a new exploration at its focus and direction, fits the view to the focus and says the view was reloaded.
- A **direction change**, **Reload** or **successful contribution save** discards the loaded graph and starts a new exploration at the current focus, as in B1.
- A response whose snapshot id differs from the exploration's, or a `staleCursor` on **Load more**, marks the exploration out of date and offers **Reload** (B12). Temporary failures pause expansion and offer retry without discarding anything.
- Nothing is stored beyond the open explorer (Q8). The route still encodes only the entry entity.

This supersedes ADR 0022's frame-per-focus model. Its in-browser, session-only state, request identity, and stale and retry rules carry over.

## Consequences

Memory is bounded by the cap rather than by Back history. Contributions made by others while the view fills are not detected, because one-hop requests carry no cursor; the loaded graph can mix records from before and after such a change until the next reload, direction change, own save, or `staleCursor` on **Load more**. The user accepted this at architect review, 1 December 2026. Follow and Back within one exploration are instant. Back across a direction change or reload costs a fresh load and an approximate viewport. ADR 0022's file is not edited, because the feature gate rejects edits to another feature's ADR ([#290](https://github.com/jamiemitchellconsultants/division-ontology/issues/290)); this ADR's `supersedes` records the replacement.

## Alternatives considered

- **Keep ADR 0022's frames, one per focus.** Duplicates records across follows and cannot keep a shared, growing view. Rejected.
- **Keep every exploration in Back history, including earlier directions.** Back would never reload, but memory would grow with each direction change beyond the cap. Rejected.
- **Persist the exploration in browser storage.** Out of scope (no saved views) and would keep stale state across sessions. Rejected.
