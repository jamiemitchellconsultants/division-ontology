---
date: 2026-12-03
slug: docs-feature-vision-for-rearranging-and-saving-graph-layouts
title: "docs(feature): vision for rearranging and saving graph layouts"
summary: "Readers can drag entities to rearrange the graph and save named arrangements for themselves. Workspace managers can also share arrangements and mark one as the default for an entity. Arrangements reopen by focus entity, by name or by link."
kind: product
status: accepted
sequence: 2026-12-03T05:47:41.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/312; merge commit fcd9c690d68fbaaaa5cddeb7325c3ae237e69119"
---

## Context

The graph explorer places every entity automatically. The placement does not know which relationships matter, so significant ones get lost, and nobody can keep an arrangement or hand it to someone else. Feature #277 ruled out saving or sharing a view's layout.

## Decision

Readers can drag entities to rearrange the graph and save named arrangements for themselves. Workspace managers can also share arrangements and mark one as the default for an entity. Arrangements reopen by focus entity, by name or by link. Saved positions are kept when the graph changes, new entities are placed around them, and the reader is told. A **Maximise** control lets the graph fill the browser window. Styling, version history, unauthenticated links, image export and browser fullscreen are out of scope.

## Consequences

The analyst defines the behaviours next. Points left open for them: copying a shared arrangement to edit, resetting to automatic placement, and what a link to a personal arrangement does for someone else. A per-entity default arrangement has no direct precedent in the tools reviewed. #304, the fixed-height scroll area in the normal page layout, stays a separate fix.

🤖 Generated with [Claude Code](https://claude.com/claude-code)

AI-Fingerprint: sha256:d490d93e588c
