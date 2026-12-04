---
date: 2026-12-03
slug: docs-feature-rearrange-and-save-graph-layout-behaviours-307
title: "docs(feature): rearrange and save graph layout behaviours (#307)"
summary: "- An arrangement holds every entity drawn at save time, plus the viewport and direction. Entities are referenced by published identity, never copied, and never matched by label."
kind: product
status: accepted
sequence: 2026-12-03T14:03:59.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/333; merge commit 1062d5ec169796eced53e5572ef5396ab592e2e6"
---

## Context

The vision for #305 lets readers drag graph entities and save named arrangements, managers share arrangements and mark defaults, arrangements survive graph changes, and the graph fill the window. Its handoff left open several questions: what an arrangement holds, how it relates to direction, what opens when a reader has their own arrangement, how links to personal arrangements behave, and how dragged positions interact with #277's Follow, Back and restarts.

## Decision

- An arrangement holds every entity drawn at save time, plus the viewport and direction. Entities are referenced by published identity, never copied, and never matched by label.
- Opening an entity picks the reader's own most recently saved arrangement for it, then a manager's default, then automatic placement. An always-visible view picker shows and switches between the views for the current focus.
- Personal arrangements are unlisted but readable by link to any signed-in reader, who can copy them. Only `ManageKnowledgeGraph` users share arrangements, change shared ones and mark defaults.
- Held (dragged or restored) positions are never moved by expansion, and they survive Follow, Back and every restart for the life of the open explorer.
- Moving without dragging, by keyboard or by a select-then-place action, is P1 for WCAG 2.2 2.5.7.
- Rejected: opening the manager's default ahead of the reader's own arrangement; keeping personal arrangements private to their owner; discarding unsaved positions on restart.

## Consequences

- Readers keep their own picture of an entity even after a manager marks a default; B29 (P2) marks new or changed shared views in the picker.
- Two of the analyst's calls are deferred to the user phase's walkthroughs (U25, U26). Quick multi-select of related entities is parked as #332. Arrangement retention for departed readers is deferred to #53.
- Marking entities that are new to a reopened arrangement (B22) stays P2.
- Storage, and how saved entities are fetched without walking the graph, are for the architect.

---

AI-Fingerprint: sha256:4ce5048d6239

🤖 Generated with [Claude Code](https://claude.com/claude-code)
