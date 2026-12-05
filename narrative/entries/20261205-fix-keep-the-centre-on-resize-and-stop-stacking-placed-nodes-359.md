---
date: 2026-12-05
slug: fix-keep-the-centre-on-resize-and-stop-stacking-placed-nodes-359
title: "fix: keep the centre on resize and stop stacking placed nodes (#359)"
summary: "We instrumented the measurements, reproduced both misses on `main`, and fixed both in the renderer. The resize handler no longer relies on Cytoscape's stored size, and placement's grid no longer splits one point across two cells."
kind: product
status: accepted
sequence: 2026-12-05T05:16:24.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/369; merge commit e7b5f65a64ca1b873e129f4ad7324b6f25cd111e"
---

## Context

At #305's user-phase acceptance on 4 December 2026, two intermittent misses on the large fixture were accepted as a known limitation, without knowing whether the build or the harness caused them. In Q3, a held entity came back away from its held position after a direction change. In Q8, the graph point at the centre moved after Restore or a resize while maximised.

## Decision

We instrumented the measurements, reproduced both misses on `main`, and fixed both in the renderer. The resize handler no longer relies on Cytoscape's stored size, and placement's grid no longer splits one point across two cells. We kept the coarse 140-unit placement grid rather than replacing it with exact collision checks. The fault was the rounding at cell edges, not the grid. The harness now treats as held only the nodes a drag actually moved.

## Consequences

The limitation accepted for #305 is withdrawn. Q3 and Q8 passed on all four large-fixture runs of this branch, against five failing runs out of nine on `main`. The grid still lets two nodes sit closer than a node's width when they fall either side of a cell edge, as it always has. It no longer puts two nodes on one point. The acceptance record in `docs/features/rearrange-and-save-graph-layout/05-acceptance.md` is left as it was written.

---

AI-Fingerprint: sha256:a5495389635b

🤖 Generated with [Claude Code](https://claude.com/claude-code)
