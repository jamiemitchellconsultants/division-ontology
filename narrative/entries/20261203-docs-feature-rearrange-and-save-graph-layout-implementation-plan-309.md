---
date: 2026-12-03
slug: docs-feature-rearrange-and-save-graph-layout-implementation-plan-309
title: "docs(feature): rearrange and save graph layout implementation plan (#309)"
summary: "- **Seven increments.** 1 move and hold (B1, B2, B4–B6); 2 Maximise (B25–B27); 3 save and open (B8–B10, B12, B14, B23); 4 share and defaults (B16–B19); 5 find views (B11, B13, B28); 6 changes since saving (B24, B30); 7 the P2 behaviours…"
kind: product
status: accepted
sequence: 2026-12-03T16:17:19.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/342; merge commit bb9f14ff28f1ca2cdf30eb3024f612287a2bfb98"
---

## Context

The vision, behaviours (B1–B30, with B21 retired, and Q1–Q9, with Q2 retired) and architecture (ADRs 0049–0052) for #305 are merged. They need splitting into increments that each deliver behaviours end to end and leave the explorer deployable. `feature-analyze` left three questions for the plan: how B29 detects a newly marked default, where Q1's first page draws from, and what a snapshot change partway through opening does.

## Decision

- **Seven increments.** 1 move and hold (B1, B2, B4–B6); 2 Maximise (B25–B27); 3 save and open (B8–B10, B12, B14, B23); 4 share and defaults (B16–B19); 5 find views (B11, B13, B28); 6 changes since saving (B24, B30); 7 the P2 behaviours (B3, B7, B15, B20, B22, B29). Every behaviour id is in exactly one increment.
- **Browser-only work ships first.** Moving entities is useful before anything can be saved.
- **Defaults before the view picker.** Shared arrangements and defaults (increment 4) come first, because B13's open order needs defaults to exist before it can be tested.
- **One migration with a stable schema.** `010_arrangements.sql` creates every table in increment 3, and the `arrangementSaved` event schema (centre and zoom, snapshot id, fingerprint) is fixed from increment 3, so later increments never change a deployed migration.
- **The three open questions.** A snapshot change between open pages is a `staleCursor` that marks the exploration out of date and offers **Reload**. B29 compares a `changed_at` column, updated by saves and default changes, with each reader's `seen_at`. Page order stays as ADR 0050 says, so Q1 is measured as specified.
- **Rejected:** a single save-and-open increment that included sharing (too large to review), and pulling B15 forward from P2.

## Consequences

- Until increment 7, opening another arrangement replaces unsaved positions without B15's warning. This is accepted.
- Each increment ends with a handoff and a stop. Increments 1, 2 and 7 are browser-only. Increments 3–6 add routes and regenerate `runtime/openapi/workspace-api.json`.
- New error codes: `arrangementNotFound` (404), `arrangementNameTaken` (409) and `arrangementNotAllowed` (403).

---

AI-Fingerprint: sha256:b221be6d1718

🤖 Generated with [Claude Code](https://claude.com/claude-code)
