---
date: 2026-12-03
slug: docs-feature-rearrange-and-save-graph-layout-architecture-308
title: "docs(feature): rearrange and save graph layout architecture (#308)"
summary: "- [ADR 0049](docs/adr/0049-keep-graph-arrangements-in-the-workspace-journal.md): arrangements are workspace journal events with rebuildable projections, so they come back after a rebuild (the user's choice)."
kind: product
status: accepted
sequence: 2026-12-03T15:04:46.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/336; merge commit 962aec96594ed97001a3d5386d3bc498052b614a"
---

## Context

The behaviours for #305 let readers drag entities, save personal arrangements, and let managers share them and mark defaults. Arrangements must survive rebuilds and graph changes, reopen quickly by entity, name or link, and keep moved positions across restarts. The explorer from #277 loads only by one-hop traversal, never moves a placed node, and releases everything on each new exploration. Nodes can't be dragged today.

## Decision

- [ADR 0049](docs/adr/0049-keep-graph-arrangements-in-the-workspace-journal.md): arrangements are workspace journal events with rebuildable projections, so they come back after a rebuild (the user's choice). A deleted arrangement leaves its earlier events in the journal. The "new or changed" view marks stay outside the journal.
- [ADR 0050](docs/adr/0050-open-an-arrangement-as-a-paged-saved-subgraph.md): a new open route resolves saved entities on the server in pages, nearest the focus first, with the relationships between them. On entry by entity, it runs at the same time as the usual first traversal. "Graph has changed" is set only when saved entities have gone or a relationship fingerprint over them differs. The user chose to ignore new snapshots and unrelated contributions.
- [ADR 0051](docs/adr/0051-keep-held-positions-in-a-layout-memory-for-the-open-explorer.md): a browser layout memory keeps held positions for the life of the explorer page, across explorations. It extends ADR 0046.
- [ADR 0052](docs/adr/0052-let-readers-move-placed-nodes-and-place-around-them.md): placed nodes become movable through one hold call. ADR 0047's placement goes around them unchanged, and shift-drag box-selects. It extends ADR 0047.
- Rejected: ordinary tables outside the journal, walking the graph to reach saved entities, storing saved relationships, flagging every new snapshot as a change, fcose and layout-utilities, and keeping positions in browser storage.

## Consequences

- Replay must support four new event types. Saving and the last open page each run a relationships-among-keys query over the saved set.
- Entities without arrangements open as fast as before. Q1 times only the first open page, so the outer entities of a large arrangement fill in afterwards.
- Unsaved positions still end when the explorer page closes, as B6 says, and B15's warning is P2.
- No earlier ADR is retired. 0051 and 0052 extend 0046 and 0047.

---

AI-Fingerprint: sha256:26bbb78783ab

🤖 Generated with [Claude Code](https://claude.com/claude-code)
