---
date: 2026-12-04
slug: build-rearrange-and-save-graph-layout-305
title: "Build rearrange and save graph layout (#305)"
summary: "- **Default events (R29).** `arrangementDefaultMarked` and `arrangementDefaultCleared` are journalled with no aggregate, carrying the arrangement id, version and focus in the payload. Replay validates them strictly."
kind: product
status: accepted
sequence: 2026-12-04T15:02:58.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/346; merge commit 458adee09ce11f3e806992e12ac9b91cd5e3162b"
---

## Context

The architecture (ADRs 0049–0052) fixed the shape: arrangements as journal events with rebuildable projections, an open route that pages saved entities and reports a relationship-fingerprint change flag, and a browser layout memory. Building it raised decisions the plan didn't settle:
- **Default events:** the journal's unique (aggregate, revision) key collided with marking a default, which doesn't change an arrangement's version.
- **Fingerprint at the cap:** the Cypher fingerprint query timed out (30 s) for 5000 held entities with direction `both`.
- **Leaving with unsaved work:** B15 named several triggers but not how the explorer's own navigations, Reload and in-flight saves should interact with unsaved positions.

## Decision

- **Default events (R29).** `arrangementDefaultMarked` and `arrangementDefaultCleared` are journalled with no aggregate, carrying the arrangement id, version and focus in the payload. Replay validates them strictly. Bumping the version on every default change was rejected: an unrelated manager action would then refuse readers' saves.
- **Fingerprint (R55).** It is read with plain SQL over AGE's label tables in one join, instead of Cypher. Save now takes about 50 ms at the cap in every direction. ADR 0050's fallback, a fingerprint stored per held entity, was rejected because later increments may not add columns to the deployed migration. The fingerprint's definition is unchanged, so stored fingerprints still compare.
- **Leaving with unsaved work (R60, R63, R68, R69).**
  - One "leaving the current view" gate covers the picker, Automatic placement, Reset layout, in-app and Back/Forward navigation, and page unload. The explorer's own address changes bypass it, and follow and direction changes only mark the layout unsaved.
  - A successful save defines the view: held positions outside it are released.
  - A Reload that finds a newer version keeps unsaved moves and the opened version, so the next Save meets B20's conflict choice. A dialog on every Reload was rejected, because a contribution save reloads automatically.
  - One layout revision counter guards saves against later moves, resets and undos.
- **Reader view marks (R61, R65, R67).** Marks live outside the rebuildable projections and survive a rebuild. A reader's own changes mark the view seen for them.

## Consequences

- The fingerprint now depends on AGE's label-table layout: vertices and edges carry only string `key` and `scope` properties. An AGE upgrade that changes the layout would show up in the fingerprint and open tests.
- The fingerprint scans every snapshot's relationship rows, so its cost grows with catalog syncs. Acceptance should measure save and reopen with several activated snapshots.
- A reader whose arrangement was changed elsewhere keeps working on the older version until their next Save is refused. B20 then offers Save as, Open newer or Replace.
- Parked for later: a few rare edge cases recorded in the build ledger and handoffs, a theoretical race in some bUnit reads, and simplifying GraphExplorer's shared state, which has one focus target and an explicit view lifecycle.

---

🤖 Generated with [Claude Code](https://claude.com/claude-code)

AI-Fingerprint: sha256:6a991d44ee81
