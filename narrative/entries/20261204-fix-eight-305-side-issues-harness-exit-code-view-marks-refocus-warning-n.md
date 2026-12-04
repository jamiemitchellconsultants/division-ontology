---
date: 2026-12-04
slug: fix-eight-305-side-issues-harness-exit-code-view-marks-refocus-warning-n
title: "Fix eight #305 side issues: harness exit code, view marks, refocus warning, new marks, GraphExplorer state"
summary: "Fix all eight on one branch, one commit per issue, each test-first where behaviour changes. R66 is reversed: marks go with the arrangement. R68 now decides on held positions only."
kind: product
status: accepted
sequence: 2026-12-04T21:11:01.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/365; merge commit 9f6e3f5c1760319f61f18e556bdc59674db8bb32"
---

## Context

The #305 build accepted several limitations and parked them as side issues: view marks of deleted arrangements kept forever (R66), a Reload keep-or-adopt test that counted focus and direction changes (R68), a refocus warning that could name an outdated focus (R35), a "finish opening" status that could name a control that was not offered, a stale "(new)" label on off-screen nodes, a measurement harness that exited 0 when incomplete, a theoretical race in bUnit test reads, and shared mutable state in GraphExplorer. A review of the open side issues found that each had a clear fix that needed no owner decision.

## Decision

Fix all eight on one branch, one commit per issue, each test-first where behaviour changes. R66 is reversed: marks go with the arrangement. R68 now decides on held positions only. A failed non-arrangement read now keeps an unfinished arrangement for Reload, extending R57 beyond picks. An incomplete harness run gets its own exit code (2), so it is not confused with a fail or with the wrapper's credential retries. The GraphExplorer refactor keeps behaviour unchanged.

## Consequences

The view-marks table no longer grows with deleted arrangements. Readers no longer see a misleading refocus warning, a status that names a missing control, or stale "(new)" labels. CI or operators reading the harness exit code can tell an incomplete run from a pass. bUnit tests no longer read renderer-owned collections from the test thread. GraphExplorer's late-result guards now live in one place. Still open: #359 (large-graph centre and held-position drift) and #358 (the saver is named by subject ID).

---

AI-Fingerprint: sha256:52d1ffd95668

🤖 Generated with [Claude Code](https://claude.com/claude-code)
