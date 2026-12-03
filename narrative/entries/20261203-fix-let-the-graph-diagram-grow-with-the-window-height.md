---
date: 2026-12-03
slug: fix-let-the-graph-diagram-grow-with-the-window-height
title: "fix: let the graph diagram grow with the window height"
summary: "- Grow the diagram with the window and keep the stacked layout. - Rejected: moving Details into a column beside the diagram on wide windows. It would keep graph and details on screen together, but it is a larger layout change."
kind: product
status: accepted
sequence: 2026-12-03T04:37:17.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/314; merge commit 487e56713e668d6294d1964a48494e455bbe0b8a"
---

## Context

#304 was observed during the #277 deployed walkthrough. On a taller window the diagram stopped at 38rem, so extra vertical space went unused. The page has no inner scroll area: the diagram, Neighbours and Details are stacked and the page scrolls.

## Decision

- Grow the diagram with the window and keep the stacked layout.
- Rejected: moving Details into a column beside the diagram on wide windows. It would keep graph and details on screen together, but it is a larger layout change.
- Report expansion candidates on resize, because the expansion area is derived from the diagram's extent.

## Consequences

- Tall windows show more of the graph, and automatic expansion loads more nodes before it stops. The 1,500-node cap still bounds it.
- At 1,440 × 1,000, the size used for Q2 measurements, the diagram grows from 550 px to 584 px.
- On tall windows Details sits further down the page. A side-by-side layout remains open if that becomes a problem.

---

🤖 Generated with [Claude Code](https://claude.com/claude-code)

AI-Fingerprint: sha256:8f9976e6389f
