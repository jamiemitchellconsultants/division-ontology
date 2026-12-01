---
date: 2026-12-01
slug: architect-structure-incremental-graph-expansion
title: "[Architect] Structure: incremental graph expansion"
summary: "- [ADR 0045](https://github.com/jamiemitchellconsultants/division-ontology/blob/feature/incremental-graph-expansion/architect/docs/adr/0045-drive-wide-expansion-from-the-browser-with-one-hop-traversal.md): the browser owns the expansion…"
kind: product
status: accepted
sequence: 2026-12-01T12:45:35.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/291; merge commit 26c4858d885d4022923ca1c23344b439b8cc401a"
---

## Context

The accepted behaviours (B1–B19 and Q1–Q10, with B5, B13, Q3 and Q4 retired by the amendment in PR #292) replace the explorer's one-hop, frame-per-focus view with a wide view that expands automatically to cover the expansion area, resumes on zoom-out and pan, caps busy nodes and the loaded graph, and keeps placed nodes still. The existing design (ADRs 0022 and 0023) assumed one hop per focus, a ring of slots around a single focus, and a Back frame per focus. The traversal API can walk several hops but cannot stop on screen area or cap each node at one page.

## Decision

- [ADR 0045](https://github.com/jamiemitchellconsultants/division-ontology/blob/feature/incremental-graph-expansion/architect/docs/adr/0045-drive-wide-expansion-from-the-browser-with-one-hop-traversal.md): the browser owns the expansion frontier and expands nodes inside the expansion area, nearest hop first, with the existing one-hop traversal and at most four requests in flight; a node is busy when its first page has a continuation. A batch endpoint is deferred to #289.
- [ADR 0046](https://github.com/jamiemitchellconsultants/division-ontology/blob/feature/incremental-graph-expansion/architect/docs/adr/0046-hold-one-loaded-graph-per-exploration.md) (supersedes 0022): one loaded graph per exploration, with Back entries of focus, direction, viewport and selection; follow keeps the graph, direction change, reload and save start a new exploration.
- [ADR 0047](https://github.com/jamiemitchellconsultants/division-ontology/blob/feature/incremental-graph-expansion/architect/docs/adr/0047-place-new-nodes-beside-placed-neighbours-without-moving-them.md) (supersedes 0023): keep the local Cytoscape module and HTML controls; place new nodes beside a placed neighbour, outward, never moving placed nodes; batch arrivals per frame; hide small labels; a "more to load" busy badge, with a relationship total tied to #289. The viewport-settled delay of 250 ms is advisory.
- [ADR 0048](https://github.com/jamiemitchellconsultants/division-ontology/blob/feature/incremental-graph-expansion/architect/docs/adr/0048-measure-graph-expansion-in-the-browser-acceptance-harness.md): browser metrics read by the Playwright graph regression suite, a generated large fixture over the cap, coverage sampling, and a false-click baseline measured once against the last pre-feature build.

ADRs 0022 and 0023 are left unedited because the feature gate rejects edits to another feature's ADR; the gap is parked as #290.

## Consequences

No server, store or infrastructure change; the feature ships in the existing web static assets, with the cap and concurrency in public web configuration. The API sees many more one-hop traversal calls per reader while the view fills. The developer replaces `GraphNeighbourhood` with an exploration store, adds an expansion scheduler, rewrites placement in `graph-diagram.mjs`, and extends the graph regression suite with the fixture generator and metrics.

🤖 Generated with [Claude Code](https://claude.com/claude-code)

AI-Fingerprint: sha256:fb08a1935541
