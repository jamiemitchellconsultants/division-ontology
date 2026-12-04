---
date: 2026-12-04
slug: shorten-graph-edge-labels-and-keep-entity-details-in-view
title: "Shorten graph edge labels and keep entity details in view"
summary: "The diagram shows the local name of a relationship (after the last `#`) and relies on the dashed line to mark workspace edges. The details panel sits beside the diagram on wide screens and directly under it on narrow ones."
kind: product
status: accepted
sequence: 2026-12-04T11:32:17.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/344; merge commit 73dba2f727c29a3e0b0032a3767d5369f8a416a8"
---

## Context

Using the graph explorer, relationship labels were full IRIs and crowded the diagram, and clicking a node appeared to do nothing because its details were drawn far below the diagram. Double-clicking followed the node but closed its details.

## Decision

The diagram shows the local name of a relationship (after the last `#`) and relies on the dashed line to mark workspace edges. The details panel sits beside the diagram on wide screens and directly under it on narrow ones. A diagram double-click follows the node and opens its details. Scrolling the page to the inspector on click was rejected because it moves the diagram out of view.

## Consequences

Edge labels lose their namespace and origin text on the diagram; both remain in the list and the inspector, so two relationships with the same local name from different namespaces look alike on the diagram. Opening details narrows the diagram on wide screens, and the details now come before the connection list in tab order. Follow from the list or inspector still closes the details.

---

AI-Fingerprint: sha256:b2c7c9a758ff

🤖 Generated with [Claude Code](https://claude.com/claude-code)
