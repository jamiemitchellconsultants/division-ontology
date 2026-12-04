---
date: 2026-12-04
slug: fit-graph-labels-add-a-hop-limit-and-filter-explore-by-kind
title: "Fit graph labels, add a hop limit and filter Explore by kind"
summary: "The hop limit is the reader's setting, not part of a saved arrangement. It lives in the address (`hops`, 1–8, the same ceiling as a traversal's `maxDepth`), and having no value keeps the old unbounded expansion."
kind: product
status: accepted
sequence: 2026-12-04T20:25:33.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/363; merge commit df045d9b1969daeefaad83c16828286e7648e6e5"
---

## Context

The graph explorer expanded with no depth limit other than the visible area and the node-count cap, so neither a reader nor a link could ask for a bounded neighbourhood. Node labels spilled out of their fixed-size boxes. Explore listed the whole inventory with no way to narrow it.

## Decision

The hop limit is the reader's setting, not part of a saved arrangement. It lives in the address (`hops`, 1–8, the same ceiling as a traversal's `maxDepth`), and having no value keeps the old unbounded expansion. Explore filters by record kind (concept, node, relationship type, relationship), not by an entity's own `types`; the server applies the filter so paging stays correct. Labels are cut to fit fixed boxes rather than resizing the boxes, which would break the badge and hit-test geometry.

## Consequences

Lowering the hop count reloads the graph rather than hiding nodes in place. Saved arrangements do not record a hop count. Filtering by an entity's own types is still open if it is wanted later.

---

Closes #362

🤖 Generated with [Claude Code](https://claude.com/claude-code)

AI-Fingerprint: sha256:9f248ed40327
