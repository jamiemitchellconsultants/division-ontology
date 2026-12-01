---
date: 2026-12-01
slug: po-vision-incremental-graph-expansion
title: "[PO] Vision: incremental graph expansion"
summary: "The explorer will open from a search result on the chosen entity with at least its one-hop neighbours, then expand further hops automatically and progressively until the loaded graph covers about nine times the visible area at the current…"
kind: product
status: accepted
sequence: 2026-12-01T11:05:18.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/284; merge commit 303b075fdbac21878cbdcb74f30b9ebc034cdc45"
---

## Context

The knowledge graph explorer opens on one entity and its direct neighbours, so readers navigate door to door: click a neighbour, look, click the next, backtrack when wrong. Business and technical stakeholders want to see an entity in its wider landscape on open and spot what they are looking for by eye.

## Decision

The explorer will open from a search result on the chosen entity with at least its one-hop neighbours, then expand further hops automatically and progressively until the loaded graph covers about nine times the visible area at the current zoom; zooming out loads more. Time to first view is reported from testing without a target. This revises the Knowledge Graph Explorer vision's exclusion of a whole-division map: the whole division is still not loaded up front, but the one-hop view gives way to a viewport-driven one. Deep links, a default landing entity, saved layouts, and changes to details, contributions, direction choice and the keyboard neighbour list are out of scope.

## Consequences

The analyst defines the expansion, stopping and zoom behaviours and how false clicks are counted in acceptance. The architect revisits the one-hop ring layout and the one-hop request pattern in ADRs 0022 and 0023, using the server's existing multi-hop traversal. Acceptance needs new timing instrumentation in the graph regression suite.

🤖 Generated with [Claude Code](https://claude.com/claude-code)

AI-Fingerprint: sha256:feab70f64337
