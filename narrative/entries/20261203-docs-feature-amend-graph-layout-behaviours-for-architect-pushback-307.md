---
date: 2026-12-03
slug: docs-feature-amend-graph-layout-behaviours-for-architect-pushback-307
title: "docs(feature): amend graph layout behaviours for architect pushback (#307)"
summary: "- The notice appears only when the arrangement's own entities change: a saved entity is no longer available, or a relationship a saved entity has in the arrangement's direction is added or removed, including a link to a newly published…"
kind: product
status: accepted
sequence: 2026-12-03T15:35:09.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/338; merge commit 8b25e31e49524be5e3464c5e3b797bbfe3a78cd6"
---

## Context

The architecture (ADR 0050) narrowed when "the graph has changed" appears, after the user chose at architect review to ignore new snapshots, which every catalog sync creates. That left B21, B8 and the vision's Outcome 4 measure out of line with what would be built. Separately, a viewport saved as "zoom and pan" can't be restored faithfully at another window size, or when maximised.

## Decision

- The notice appears only when the arrangement's own entities change: a saved entity is no longer available, or a relationship a saved entity has in the arrangement's direction is added or removed, including a link to a newly published neighbour (B30, U31). This is the user's choice. It keeps the vision's Outcome 4 measure as written, so the vision isn't reopened.
- New snapshots that leave those entities alone, annotations, changes elsewhere, and label or description changes don't trigger it. The reader sees only the notice and the count of saved entities no longer available (U33).
- A saved viewport is the graph point at the centre and the zoom, restored the same way at any window size (U32, Q9).
- Rejected: counting only relationships between saved entities, which would have required amending the vision; and listing the affected entities in the notice.

## Consequences

- ADR 0050's relationship fingerprint must widen from relationships between saved entities to every relationship a saved entity has in the arrangement's direction. The architect revisits ADR 0049 (what a save records), ADR 0050 (the change flag), and the traceability rows for B8, B21→B30 and Q2→Q9.
- Arrangements centred on a busy hub may show the notice often. That's accepted for now.
- A renamed saved entity raises no notice.

---

AI-Fingerprint: sha256:b0f1a19a0604

🤖 Generated with [Claude Code](https://claude.com/claude-code)
