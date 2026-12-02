---
date: 2026-12-02
slug: build-incremental-graph-expansion-277
title: "Build incremental graph expansion (#277)"
summary: "- Scale the threshold by the device pixel ratio, so labels hide at the same zoom (0.5 and below) on standard and high-density screens. The plan's value of 8 still applies at a pixel ratio of 1."
kind: product
status: accepted
sequence: 2026-12-02T16:27:55.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/298; merge commit 467cd5080dd484551881084ab4b7359f1eb4e7a4"
---

## Context

B11 asks for labels to hide when they are too small to read, while nodes stay selectable and the neighbour list stays the text route. The plan set `min-zoomed-font-size: 8` and assumed it compares font size × zoom. The pinned Cytoscape 3.35.0 compares the threshold against font size × 2^ceil(log2(zoom × devicePixelRatio)), in device pixels. With a fixed 8, a high-density screen would keep drawing labels of about 3 CSS pixels down to zoom 0.25.

Browser case E11 also showed that a node could not be clicked when zoomed far out, for two reasons:
- Cytoscape gives edges an 8-screen-pixel hit tolerance, which covers a node about 10 × 4 px.
- It caches the canvas's page position until the window scrolls or resizes, so when the expansion status line changed the page layout, clicks landed about 35 px off.

## Decision

- Scale the threshold by the device pixel ratio, so labels hide at the same zoom (0.5 and below) on standard and high-density screens. The plan's value of 8 still applies at a pixel ratio of 1. Drawing labels ourselves for an exact CSS-pixel threshold was rejected: it would add rendering code for a P2 behaviour.
- A tap inside a node's box selects that node even when Cytoscape's hit test returns an edge.
- Clear Cytoscape's cached container position before each pointer press or wheel event, using its renderer's `invalidateContainerClientCoordsCache`. This is a renderer method on the pinned version, called defensively. Calling `cy.resize()` was rejected because it forces a redraw on every press.

## Consequences

- Because of Cytoscape's power-of-two steps, labels between about 5.5 and 8 CSS pixels are still drawn. The threshold works in steps, not as a continuous cut-off.
- Clicks on the diagram now hit the right element after any layout change above it, at every zoom. This affects selection and the false-click measure, not only B11.
- `invalidateContainerClientCoordsCache` is a renderer method rather than documented core API. If a future Cytoscape upgrade removes it, the optional call does nothing and the offset bug returns. E11 would catch that.
- The intermittent E19 failure (#297) remains open and predates this increment.

---

🤖 Generated with [Claude Code](https://claude.com/claude-code)

AI-Fingerprint: sha256:2852b87bd952
