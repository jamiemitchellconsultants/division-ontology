---
date: 2026-12-25
slug: docs-feature-plan-for-publishing-full-source-graphs-478
title: "docs(feature): plan for publishing full source graphs (#478)"
summary: "- Snapshots come second, straight after collection, because they carry the most risk. Fixture commits change once, in I1, so the recorded C4 results must then stay byte-identical through I2."
kind: product
status: accepted
sequence: 2026-12-25T17:44:44.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/495; merge commit 5d3225e081a62bc0e72956c92152bdee2fc5c635"
---

## Context

The architecture (ADRs 0065 to 0068) settles what to build. The plan had to choose an order that leaves the division working after every increment, and to prove that moving snapshots off source checkouts changes no result. Building the design in a scratch copy first showed several things that reading alone had missed.

## Decision

- Snapshots come second, straight after collection, because they carry the most risk. Fixture commits change once, in I1, so the recorded C4 results must then stay byte-identical through I2. A recording of today's demo snapshot is made before any other change, as a second proof.
- Carrying a stale source's graph is in I1, because otherwise the first stale source would lose its graph.
- The wording about what registering a source publishes ships in I1, with the first published graphs.
- Impact assessment's rule that cited page text never reaches `dist/` is narrowed: it may appear in `dist/graphs.nq` and in no other published file.
- An inspected file still needs its own source's checkout, slightly more often than ADR 0067 says (#494).
- A steward can still withdraw a retired registered source's usage consent.
- Each task runs its own tests. The full suite runs once at the end of each increment, and the increments are built one after the other in one run, as the user asked.

## Consequences

- The impact corpus is re-recorded once, in its own commit, with a script that proves only commits and digests changed.
- `oxigraph` becomes a development dependency, used only by tests.
- The C4 command line stops needing every source checkout (#477). That issue stays open until the build merges.
- The workspace smoke test already fails on `main`, before and without this feature. It is tracked in #493, and the plan has its own check of a running workspace.
