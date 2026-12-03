---
status: accepted
date: 2026-12-03
feature: 305
---

# 0049 — Keep graph arrangements in the workspace journal

Feature: docs/features/rearrange-and-save-graph-layout/

## Context

A saved arrangement must survive restarts, deployments and new published snapshots until someone deletes it (Q7). Every save, rename, delete and default change must record who did it and when (Q6). The workspace journal is the authoritative, replayable record (ADR 0008), and saved assessments already live in it (ADR 0033). The user chose that arrangements should come back after a rebuild from the journal, and accepted that a deleted arrangement leaves a record in the journal that only operators can see.

## Decision

Arrangement changes are journal events, committed in the same transaction as their projections:

- `arrangementSaved` carries the whole arrangement: id, version, name, scope (personal or shared), owner, focus key, direction, viewport (the graph point at the centre of the view and the zoom, so it can be restored at any window size), the held positions keyed by published identity, the active snapshot id at save, and the relationship fingerprint (ADR 0050).
- `arrangementDeleted` carries the id and version.
- `arrangementDefaultMarked` and `arrangementDefaultCleared` carry the focus key and the arrangement id.

Every event carries the validated actor and the time. The projections `arrangements` and `arrangement_defaults` are rebuilt by replay, like the assessment projections. Indexes enforce unique names, ignoring case, per owner among personal arrangements and across shared ones, and at most one default per focus key. Saves check the expected version.

Reader view marks for B29 are not journalled. They live in a table outside the rebuildable projections.

## Consequences

- Arrangements come back after a rebuild, with their attribution.
- The journal grows by one whole arrangement per save. That is bounded by the loaded-graph cap's worth of positions, at most tens of kilobytes.
- Deleting an arrangement hides it everywhere, but the journal keeps its earlier events. Erasing them would need a journal redaction process, which does not exist.
- Replay must support the four new event types from their first schema version onwards.
- A rebuild clears reader view marks, so every shared view shows as new once afterwards.

## Alternatives considered

- **Ordinary tables outside the journal.** A delete would erase the arrangement completely, but a rebuild from the journal would lose every arrangement, and backup is not yet defined (#53). The user preferred surviving a rebuild.
- **Store only changed positions per save.** Smaller events, but replay and conflict handling get harder, and saves are infrequent.
