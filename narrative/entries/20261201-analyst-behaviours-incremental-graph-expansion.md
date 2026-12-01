---
date: 2026-12-01
slug: analyst-behaviours-incremental-graph-expansion
title: "[Analyst] Behaviours: incremental graph expansion"
summary: "Seventeen behaviours (B1–B17) and eight quality attributes (Q1–Q8)."
kind: product
status: accepted
sequence: 2026-12-01T11:19:42.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/287; merge commit eacfe17e390fffdaae0cf9f0c9e5ee6bbe7fd0b7"
---

## Context

The accepted vision replaces the explorer's door-to-door, one-hop view with a wide view that expands automatically to fill about nine times the visible area. The analyst had to pin down what that area means, what triggers more loading, how busy nodes and failures behave, what following a node does, and how false clicks are measured.

## Decision

Seventeen behaviours (B1–B17) and eight quality attributes (Q1–Q8). The expansion area is the three-by-three block of view-sized areas centred on the view; it fills nearest hops first, with no hop limit, and grows when the reader zooms out or pans. Nothing loaded is unloaded within a view; a loaded-graph cap of 1,500 nodes stops growth. Busy nodes load their first page with a "+N more" marker. Following a node flies to it and keeps what is loaded. False clicks are counted as follows plus Back presses beyond the shortest path and reported against the door-to-door explorer, with no target. The user decided that the 1,500-node cap (U11) and the 500 ms responsiveness limit (U12) may be changed by any later phase without raising pushback. No new shared ontology terms are introduced.

## Consequences

The architect must change the one-hop request pattern and ring layout from the explorer's ADRs 0022 and 0023, work around any traversal depth limit, and choose a stable incremental layout. Acceptance needs a reference large fixture that reaches the cap, timing instrumentation, and a fixed false-click task set run against both explorers.

🤖 Generated with [Claude Code](https://claude.com/claude-code)

AI-Fingerprint: sha256:18c8354564e2
